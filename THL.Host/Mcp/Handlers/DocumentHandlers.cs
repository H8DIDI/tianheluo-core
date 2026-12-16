#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class DocumentHandlers
    {
        public static JToken GetProjectOverview(UIApplication app, JObject p)
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document;
            if (doc == null) throw new InvalidOperationException("当前 Revit 没有打开任何文档。");

            var pi = doc.ProjectInformation;
            var openDocs = new JArray();
            foreach (Document d in app.Application.Documents)
            {
                if (d.IsLinked) continue;
                openDocs.Add(new JObject
                {
                    ["title"] = d.Title,
                    ["path"] = d.PathName ?? "",
                    ["isFamily"] = d.IsFamilyDocument,
                    ["isActive"] = d.Equals(doc)
                });
            }

            var activeView = doc.ActiveView;
            return new JObject
            {
                ["revitVersion"] = app.Application.VersionNumber,
                ["revitBuild"] = app.Application.VersionBuild,
                ["title"] = doc.Title,
                ["path"] = doc.PathName ?? "",
                ["isFamilyDocument"] = doc.IsFamilyDocument,
                ["isWorkshared"] = doc.IsWorkshared,
                ["isReadOnly"] = doc.IsReadOnly,
                ["projectInfo"] = pi != null ? new JObject
                {
                    ["name"] = pi.Name ?? "",
                    ["number"] = pi.Number ?? "",
                    ["clientName"] = pi.ClientName ?? "",
                    ["address"] = pi.Address ?? "",
                    ["buildingName"] = pi.BuildingName ?? "",
                    ["status"] = pi.Status ?? "",
                    ["organizationName"] = pi.OrganizationName ?? ""
                } : null,
                ["activeView"] = activeView != null ? new JObject
                {
                    ["id"] = Compat.IdVal(activeView.Id),
                    ["name"] = activeView.Name,
                    ["viewType"] = activeView.ViewType.ToString(),
                    ["scale"] = activeView.Scale
                } : null,
                ["openDocuments"] = openDocs
            };
        }

        public static JToken ListLevels(Document doc, JObject p)
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            var arr = new JArray();
            foreach (var l in levels)
            {
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(l.Id),
                    ["name"] = l.Name,
                    ["elevation_mm"] = Math.Round(Compat.FtToMm(l.Elevation), 3),
                    ["projectElevation_mm"] = Math.Round(Compat.FtToMm(l.ProjectElevation), 3)
                });
            }
            return new JObject { ["count"] = arr.Count, ["levels"] = arr };
        }

        public static JToken ListGrids(Document doc, JObject p)
        {
            var grids = new FilteredElementCollector(doc)
                .OfClass(typeof(Grid))
                .Cast<Grid>()
                .OrderBy(g => g.Name)
                .ToList();

            var arr = new JArray();
            foreach (var g in grids)
            {
                var c = g.Curve;
                var obj = new JObject
                {
                    ["id"] = Compat.IdVal(g.Id),
                    ["name"] = g.Name,
                    ["isCurved"] = g.IsCurved
                };
                if (c != null)
                {
                    obj["start_mm"] = Compat.XyzToMmJson(c.GetEndPoint(0));
                    obj["end_mm"] = Compat.XyzToMmJson(c.GetEndPoint(1));
                }
                arr.Add(obj);
            }
            return new JObject { ["count"] = arr.Count, ["grids"] = arr };
        }

        public static JToken ListLinks(Document doc, JObject p)
        {
            var rvtLinks = new JArray();
            foreach (RevitLinkInstance li in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)))
            {
                var ldoc = li.GetLinkDocument();
                rvtLinks.Add(new JObject
                {
                    ["id"] = Compat.IdVal(li.Id),
                    ["name"] = li.Name,
                    ["loaded"] = ldoc != null,
                    ["linkTitle"] = ldoc?.Title ?? "",
                    ["linkPath"] = ldoc?.PathName ?? ""
                });
            }

            var cadLinks = new JArray();
            foreach (ImportInstance imp in new FilteredElementCollector(doc).OfClass(typeof(ImportInstance)))
            {
                var typeElem = doc.GetElement(imp.GetTypeId());
                cadLinks.Add(new JObject
                {
                    ["id"] = Compat.IdVal(imp.Id),
                    ["name"] = typeElem?.Name ?? imp.Name,
                    ["isLinked"] = imp.IsLinked,
                    ["pinned"] = imp.Pinned,
                    ["ownerViewId"] = Compat.IdVal(imp.OwnerViewId),
                    ["bbox_mm"] = Compat.BBoxToMmJson(imp.get_BoundingBox(null))
                });
            }

            return new JObject
            {
                ["revitLinks"] = rvtLinks,
                ["cadImportsAndLinks"] = cadLinks
            };
        }

        public static JToken ListWorksetsPhasesOptions(Document doc, JObject p)
        {
            var phases = new JArray();
            foreach (Phase ph in doc.Phases)
            {
                phases.Add(new JObject
                {
                    ["id"] = Compat.IdVal(ph.Id),
                    ["name"] = ph.Name
                });
            }

            var worksets = new JArray();
            if (doc.IsWorkshared)
            {
                foreach (Workset ws in new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset))
                {
                    worksets.Add(new JObject
                    {
                        ["id"] = ws.Id.IntegerValue /* WorksetId，不是 ElementId */,
                        ["name"] = ws.Name,
                        ["isOpen"] = ws.IsOpen,
                        ["owner"] = ws.Owner ?? ""
                    });
                }
            }

            var options = new JArray();
            foreach (DesignOption opt in new FilteredElementCollector(doc).OfClass(typeof(DesignOption)))
            {
                options.Add(new JObject
                {
                    ["id"] = Compat.IdVal(opt.Id),
                    ["name"] = opt.Name,
                    ["isPrimary"] = opt.IsPrimary
                });
            }

            return new JObject
            {
                ["isWorkshared"] = doc.IsWorkshared,
                ["phases"] = phases,
                ["worksets"] = worksets,
                ["designOptions"] = options
            };
        }

        public static JToken SaveDocument(Document doc, JObject p)
        {
            string saveAsPath = p.Value<string>("saveAsPath");
            if (!string.IsNullOrWhiteSpace(saveAsPath))
            {
                var opts = new SaveAsOptions { OverwriteExistingFile = p.Value<bool?>("overwrite") ?? true };
                doc.SaveAs(saveAsPath, opts);
                return new JObject { ["saved"] = true, ["path"] = saveAsPath };
            }
            if (string.IsNullOrEmpty(doc.PathName))
                throw new InvalidOperationException("当前文档尚未保存过路径，请传入 saveAsPath 参数指定 .rvt 路径。");
            doc.Save();
            return new JObject { ["saved"] = true, ["path"] = doc.PathName };
        }

        public static JToken SetActiveView(UIApplication app, JObject p)
        {
            var uidoc = app.ActiveUIDocument;
            var doc = uidoc?.Document ?? throw new InvalidOperationException("没有活动文档。");
            View target = null;
            if (p["viewId"] != null)
            {
                target = doc.GetElement(Compat.NewId(p.Value<long>("viewId"))) as View;
            }
            else if (!string.IsNullOrWhiteSpace(p.Value<string>("viewName")))
            {
                string vn = p.Value<string>("viewName").Trim();
                target = new FilteredElementCollector(doc)
                    .OfClass(typeof(View))
                    .Cast<View>()
                    .FirstOrDefault(v => !v.IsTemplate && string.Equals(v.Name, vn, StringComparison.OrdinalIgnoreCase));
            }
            if (target == null) throw new InvalidOperationException("找不到目标视图。");
            uidoc.ActiveView = target;
            return new JObject
            {
                ["activeViewId"] = Compat.IdVal(target.Id),
                ["activeViewName"] = target.Name,
                ["viewType"] = target.ViewType.ToString()
            };
        }
    }
}
