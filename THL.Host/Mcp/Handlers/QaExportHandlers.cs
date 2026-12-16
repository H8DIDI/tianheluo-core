#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class QaExportHandlers
    {
        public static JToken GetWarnings(Document doc, JObject p)
        {
            int limit = Math.Max(1, Math.Min(500, p.Value<int?>("limit") ?? 100));
            var warnings = doc.GetWarnings();
            var grouped = new Dictionary<string, int>();
            var items = new JArray();

            foreach (var w in warnings)
            {
                string desc = w.GetDescriptionText() ?? "";
                grouped[desc] = grouped.TryGetValue(desc, out int c) ? c + 1 : 1;
                if (items.Count < limit)
                {
                    var fids = new JArray();
                    foreach (var eid in w.GetFailingElements()) fids.Add(Compat.IdVal(eid));
                    items.Add(new JObject
                    {
                        ["description"] = desc,
                        ["severity"] = w.GetSeverity().ToString(),
                        ["failingElementIds"] = fids
                    });
                }
            }

            var summary = new JArray();
            foreach (var kv in grouped.OrderByDescending(x => x.Value))
                summary.Add(new JObject { ["description"] = kv.Key, ["count"] = kv.Value });

            return new JObject
            {
                ["totalWarnings"] = warnings.Count,
                ["summary"] = summary,
                ["warnings"] = items
            };
        }

        public static JToken AuditPurgeableElements(Document doc, JObject p)
        {
            var purgeGuid = new Guid("e8c63650-70b7-435a-9010-ec97660c1bda");
            var pa = PerformanceAdviser.GetPerformanceAdviser();
            PerformanceAdviserRuleId ruleId = null;
            foreach (var rid in pa.GetAllRuleIds())
            {
                if (rid.Guid == purgeGuid) { ruleId = rid; break; }
            }
            if (ruleId == null)
                return new JObject { ["purgeableCount"] = 0, ["elementIds"] = new JArray() };

            var msgs = pa.ExecuteRules(doc, new List<PerformanceAdviserRuleId> { ruleId });
            var ids = new JArray();
            foreach (var m in msgs)
            {
                foreach (var eid in m.GetFailingElements())
                    ids.Add(Compat.IdVal(eid));
            }
            return new JObject { ["purgeableCount"] = ids.Count, ["elementIds"] = new JArray(ids.Take(500)) };
        }

        public static JToken ExportViewImage(Document doc, JObject p)
        {
            View view = p["viewId"] != null
                ? doc.GetElement(Compat.NewId(p.Value<long>("viewId"))) as View
                : doc.ActiveView;
            if (view == null) throw new InvalidOperationException("找不到可导出的视图。");

            string outDir = p.Value<string>("outputDir");
            if (string.IsNullOrWhiteSpace(outDir))
                outDir = Path.Combine(Path.GetTempPath(), "thl-mcp-exports");
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            string safeName = string.Join("_", (p.Value<string>("filePrefix") ?? view.Name).Split(Path.GetInvalidFileNameChars()));
            string basePath = Path.Combine(outDir, safeName);
            int pixelSize = Math.Max(400, Math.Min(4096, p.Value<int?>("pixelSize") ?? 1600));

            var opts = new ImageExportOptions
            {
                FilePath = basePath,
                ExportRange = ExportRange.SetOfViews,
                ZoomType = ZoomFitType.FitToPage,
                PixelSize = pixelSize,
                HLRandWFViewsFileType = ImageFileType.PNG,
                ShadowViewsFileType = ImageFileType.PNG,
                ImageResolution = ImageResolution.DPI_150
            };
            opts.SetViewsAndSheets(new List<ElementId> { view.Id });

            var before = new HashSet<string>(Directory.GetFiles(outDir, "*.png"), StringComparer.OrdinalIgnoreCase);
            doc.ExportImage(opts);
            var after = Directory.GetFiles(outDir, "*.png");
            string created = after.FirstOrDefault(f => !before.Contains(f))
                ?? after.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).FirstOrDefault()
                ?? (basePath + ".png");

            return new JObject
            {
                ["viewId"] = Compat.IdVal(view.Id),
                ["viewName"] = view.Name,
                ["imagePath"] = created,
                ["exists"] = File.Exists(created)
            };
        }

        public static JToken ExportCadOrPdf(Document doc, JObject p)
        {
            string format = (p.Value<string>("format") ?? "dwg").ToLowerInvariant();
            string outDir = p.Value<string>("outputDir");
            if (string.IsNullOrWhiteSpace(outDir))
                outDir = Path.Combine(Path.GetTempPath(), "thl-mcp-exports");
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            var viewIds = new List<ElementId>();
            if (p["viewIds"] is JArray arr && arr.Count > 0)
            {
                foreach (var t in arr) viewIds.Add(Compat.NewId(t.Value<long>()));
            }
            else if (doc.ActiveView != null)
            {
                viewIds.Add(doc.ActiveView.Id);
            }
            if (viewIds.Count == 0) throw new InvalidOperationException("没有指定要导出的视图。");

            string prefix = p.Value<string>("filePrefix") ?? "export";
            bool ok = false;

            if (format == "dwg")
            {
                var dwgOpts = new DWGExportOptions { MergedViews = true, SharedCoords = false };
                ok = doc.Export(outDir, prefix, viewIds, dwgOpts);
            }
            else if (format == "ifc")
            {
                var ifcOpts = new IFCExportOptions();
                using (var tx = new Transaction(doc, "THL MCP - 导出 IFC"))
                {
                    tx.Start();
                    Compat.MakeSilent(tx);
                    ok = doc.Export(outDir, prefix + ".ifc", ifcOpts);
                    tx.Commit();
                }
            }
            else if (format == "pdf")
            {
#if NETFRAMEWORK
                // PDFExportOptions 是 2022 新增：2018~2021 没有这个类型，按运行时反射调用
                var pdfType = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.PDFExportOptions");
                if (pdfType == null)
                    throw new InvalidOperationException("原生 PDF 导出仅支持 Revit 2022 及以上版本；当前版本支持 DWG / IFC / PNG 导出。");
                var pdfOpts = Activator.CreateInstance(pdfType);
                pdfType.GetProperty("FileName").SetValue(pdfOpts, prefix);
                pdfType.GetProperty("Combine").SetValue(pdfOpts, p.Value<bool?>("combine") ?? true);
                var exp = typeof(Document).GetMethod("Export", new[] { typeof(string), typeof(IList<ElementId>), pdfType });
                ok = (bool)exp.Invoke(doc, new object[] { outDir, viewIds, pdfOpts });
#else
                var pdfOpts = new PDFExportOptions
                {
                    FileName = prefix,
                    Combine = p.Value<bool?>("combine") ?? true
                };
                ok = doc.Export(outDir, viewIds, pdfOpts);
#endif
            }
            else
            {
                throw new InvalidOperationException("不支持的导出格式：" + format + "（支持 dwg/pdf/ifc）");
            }

            return new JObject
            {
                ["format"] = format,
                ["outputDir"] = outDir,
                ["viewCount"] = viewIds.Count,
                ["exported"] = ok
            };
        }
    }
}
