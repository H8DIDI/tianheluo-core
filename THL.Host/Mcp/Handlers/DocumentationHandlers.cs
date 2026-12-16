#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class DocumentationHandlers
    {
        public static JToken ListViews(Document doc, JObject p)
        {
            string viewTypeFilter = p.Value<string>("viewType");
            string nameContains = p.Value<string>("nameContains");
            bool includeTemplates = p.Value<bool?>("includeTemplates") ?? false;

            var arr = new JArray();
            foreach (View v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().OrderBy(x => x.ViewType.ToString()).ThenBy(x => x.Name))
            {
                if (!includeTemplates && v.IsTemplate) continue;
                if (!string.IsNullOrWhiteSpace(viewTypeFilter) &&
                    !string.Equals(v.ViewType.ToString(), viewTypeFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(nameContains) &&
                    v.Name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(v.Id),
                    ["name"] = v.Name,
                    ["viewType"] = v.ViewType.ToString(),
                    ["scale"] = v.Scale,
                    ["isTemplate"] = v.IsTemplate,
                    ["level"] = v.GenLevel?.Name ?? ""
                });
            }
            return new JObject { ["count"] = arr.Count, ["views"] = arr };
        }

        public static JToken CreateView(Document doc, JObject p)
        {
            string kind = (p.Value<string>("kind") ?? "3d").ToLowerInvariant();
            string name = p.Value<string>("name");
            int? scale = p.Value<int?>("scale");
            View created = null;

            using (var tx = new Transaction(doc, "THL MCP - 创建视图"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var vfts = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
                if (kind == "3d" || kind == "three_d")
                {
                    var vft = vfts.FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional)
                        ?? throw new InvalidOperationException("缺少三维视图类型。");
                    var v3d = View3D.CreateIsometric(doc, vft.Id);
                    if (p["sectionBoxMin_mm"] != null && p["sectionBoxMax_mm"] != null)
                    {
                        var bb = new BoundingBoxXYZ
                        {
                            Min = Compat.ParseXyzMm(p["sectionBoxMin_mm"]),
                            Max = Compat.ParseXyzMm(p["sectionBoxMax_mm"])
                        };
                        v3d.SetSectionBox(bb);
                    }
                    created = v3d;
                }
                else if (kind == "floorplan" || kind == "plan")
                {
                    var vft = vfts.FirstOrDefault(x => x.ViewFamily == ViewFamily.FloorPlan)
                        ?? throw new InvalidOperationException("缺少楼层平面视图类型。");
                    string lvName = p.Value<string>("levelName");
                    var lv = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                        .FirstOrDefault(l => string.IsNullOrWhiteSpace(lvName) || string.Equals(l.Name, lvName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidOperationException("找不到目标标高。");
                    created = ViewPlan.Create(doc, vft.Id, lv.Id);
                }
                else if (kind == "drafting")
                {
                    var vft = vfts.FirstOrDefault(x => x.ViewFamily == ViewFamily.Drafting)
                        ?? throw new InvalidOperationException("缺少绘图视图类型。");
                    created = ViewDrafting.Create(doc, vft.Id);
                }
                else if (kind == "duplicate" && p["sourceViewId"] != null)
                {
                    var src = doc.GetElement(Compat.NewId(p.Value<long>("sourceViewId"))) as View
                        ?? throw new InvalidOperationException("找不到源视图。");
                    var dupId = src.Duplicate(ViewDuplicateOption.WithDetailing);
                    created = doc.GetElement(dupId) as View;
                }
                else
                {
                    throw new InvalidOperationException("不支持的视图 kind: " + kind + "（支持 3d/floorplan/drafting/duplicate）");
                }

                if (created != null)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        try { created.Name = name; } catch { }
                    }
                    if (scale.HasValue && scale.Value > 0)
                    {
                        try { created.Scale = scale.Value; } catch { }
                    }
                }
                tx.Commit();
            }

            return new JObject
            {
                ["id"] = Compat.IdVal(created.Id),
                ["name"] = created.Name,
                ["viewType"] = created.ViewType.ToString(),
                ["scale"] = created.Scale
            };
        }

        public static JToken SetViewOverrides(Document doc, JObject p)
        {
            var view = p["viewId"] != null
                ? doc.GetElement(Compat.NewId(p.Value<long>("viewId"))) as View
                : doc.ActiveView;
            if (view == null) throw new InvalidOperationException("找不到目标视图。");

            var ids = (p["elementIds"] as JArray ?? new JArray()).Select(t => Compat.NewId(t.Value<long>())).ToList();
            string mode = (p.Value<string>("mode") ?? "color").ToLowerInvariant();

            using (var tx = new Transaction(doc, "THL MCP - 视图图形覆盖"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                if (mode == "hide")
                {
                    if (ids.Count > 0) view.HideElements(ids);
                }
                else if (mode == "unhide")
                {
                    if (ids.Count > 0) view.UnhideElements(ids);
                }
                else if (mode == "isolate")
                {
                    if (ids.Count > 0) view.IsolateElementsTemporary(ids);
                }
                else if (mode == "reset_temp")
                {
                    view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
                }
                else if (mode == "reset_override")
                {
                    var empty = new OverrideGraphicSettings();
                    foreach (var id in ids) view.SetElementOverrides(id, empty);
                }
                else
                {
                    var ogs = new OverrideGraphicSettings();
                    Color color = null;
                    if (p["r"] != null && p["g"] != null && p["b"] != null)
                        color = new Color((byte)p.Value<int>("r"), (byte)p.Value<int>("g"), (byte)p.Value<int>("b"));
                    int trans = p.Value<int?>("transparency") ?? -1;
                    var solidPat = Compat.FindSolidFillPatternId(doc);
                    Compat.SetOverrideSolidColor(ogs, solidPat, color, trans);
                    foreach (var id in ids) view.SetElementOverrides(id, ogs);
                }
                tx.Commit();
            }
            return new JObject { ["viewId"] = Compat.IdVal(view.Id), ["mode"] = mode, ["count"] = ids.Count };
        }

        public static JToken ListSheets(Document doc, JObject p)
        {
            string filter = p.Value<string>("nameContains");
            bool includeCenters = p.Value<bool?>("includeViewportCenters") ?? false;
            int limit = Math.Max(1, Math.Min(1000, p.Value<int?>("limit") ?? 200));
            var arr = new JArray();
            int total = 0;

            foreach (ViewSheet sh in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().OrderBy(s => s.SheetNumber))
            {
                if (!string.IsNullOrWhiteSpace(filter) &&
                    sh.SheetNumber.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    sh.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                total++;
                if (arr.Count >= limit) continue;

                var vps = new JArray();
                foreach (var vpid in sh.GetAllViewports())
                {
                    var vp = doc.GetElement(vpid) as Viewport;
                    var v = vp != null ? doc.GetElement(vp.ViewId) as View : null;
                    if (vp != null)
                    {
                        var vpObj = new JObject
                        {
                            ["viewportId"] = Compat.IdVal(vpid),
                            ["viewId"] = Compat.IdVal(vp.ViewId),
                            ["viewName"] = v?.Name ?? ""
                        };
                        // 注意：仅在显式请求且单张/少量图纸时才调用 GetBoxCenter()，避免触发数百张未打开图纸的全量图形重建
                        if (includeCenters)
                        {
                            try { vpObj["center_mm"] = Compat.XyzToMmJson(vp.GetBoxCenter()); } catch { }
                        }
                        vps.Add(vpObj);
                    }
                }
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(sh.Id),
                    ["sheetNumber"] = sh.SheetNumber,
                    ["sheetName"] = sh.Name,
                    ["viewportCount"] = vps.Count,
                    ["viewports"] = vps
                });
            }
            return new JObject { ["total"] = total, ["returned"] = arr.Count, ["sheets"] = arr };
        }

        public static JToken CreateSheetAndPlaceViews(Document doc, JObject p)
        {
            string sheetNum = p.Value<string>("sheetNumber") ?? ("A-" + DateTime.Now.ToString("HHmmss"));
            string sheetName = p.Value<string>("sheetName") ?? "未命名图纸";
            string tbContains = p.Value<string>("titleBlockContains");
            var placements = p["viewPlacements"] as JArray ?? new JArray();

            ViewSheet sheet;
            var placed = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 创建图纸并排布视口"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var tbs = new FilteredElementCollector(doc)
                    .OfCategory(BuiltInCategory.OST_TitleBlocks)
                    .WhereElementIsElementType()
                    .Cast<FamilySymbol>()
                    .ToList();
                var tb = (!string.IsNullOrWhiteSpace(tbContains)
                    ? tbs.FirstOrDefault(t => (t.FamilyName + " " + t.Name).IndexOf(tbContains, StringComparison.OrdinalIgnoreCase) >= 0)
                    : null) ?? tbs.FirstOrDefault();

                sheet = ViewSheet.Create(doc, tb != null ? tb.Id : ElementId.InvalidElementId);
                try { sheet.SheetNumber = sheetNum; } catch { }
                try { sheet.Name = sheetName; } catch { }

                foreach (JObject vpItem in placements.OfType<JObject>())
                {
                    var vid = Compat.NewId(vpItem.Value<long>("viewId"));
                    var pt = Compat.ParseXyzMm(vpItem["center_mm"]);
                    if (Viewport.CanAddViewToSheet(doc, sheet.Id, vid))
                    {
                        var vp = Viewport.Create(doc, sheet.Id, vid, pt);
                        placed.Add(new JObject { ["viewportId"] = Compat.IdVal(vp.Id), ["viewId"] = Compat.IdVal(vid) });
                    }
                }
                tx.Commit();
            }

            return new JObject
            {
                ["sheetId"] = Compat.IdVal(sheet.Id),
                ["sheetNumber"] = sheet.SheetNumber,
                ["sheetName"] = sheet.Name,
                ["placedViewports"] = placed
            };
        }

        public static JToken ListSchedules(Document doc, JObject p)
        {
            var arr = new JArray();
            foreach (ViewSchedule vs in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().OrderBy(s => s.Name))
            {
                if (vs.IsTitleblockRevisionSchedule) continue;
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(vs.Id),
                    ["name"] = vs.Name
                });
            }
            return new JObject { ["count"] = arr.Count, ["schedules"] = arr };
        }

        public static JToken ReadSchedule(Document doc, JObject p)
        {
            ViewSchedule vs = null;
            if (p["scheduleId"] != null)
                vs = doc.GetElement(Compat.NewId(p.Value<long>("scheduleId"))) as ViewSchedule;
            else if (!string.IsNullOrWhiteSpace(p.Value<string>("scheduleName")))
            {
                string sn = p.Value<string>("scheduleName");
                vs = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
                    .FirstOrDefault(s => string.Equals(s.Name, sn, StringComparison.OrdinalIgnoreCase));
            }
            if (vs == null) throw new InvalidOperationException("找不到指定明细表。");

            var td = vs.GetTableData();
            var body = td.GetSectionData(SectionType.Body);
            int rows = body.NumberOfRows;
            int cols = body.NumberOfColumns;
            int maxRows = Math.Min(rows, p.Value<int?>("maxRows") ?? 500);

            var data = new JArray();
            for (int r = 0; r < maxRows; r++)
            {
                var rowArr = new JArray();
                for (int c = 0; c < cols; c++)
                    rowArr.Add(vs.GetCellText(SectionType.Body, r, c) ?? "");
                data.Add(rowArr);
            }
            return new JObject
            {
                ["scheduleId"] = Compat.IdVal(vs.Id),
                ["name"] = vs.Name,
                ["totalRows"] = rows,
                ["columns"] = cols,
                ["rows"] = data
            };
        }

        public static JToken AnnotateElements(Document doc, JObject p)
        {
            var view = p["viewId"] != null
                ? doc.GetElement(Compat.NewId(p.Value<long>("viewId"))) as View
                : doc.ActiveView;
            if (view == null) throw new InvalidOperationException("没有可用视图。");

            string kind = (p.Value<string>("kind") ?? "tag").ToLowerInvariant();
            var createdIds = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 创建注释 (" + kind + ")"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                if (kind == "tag")
                {
                    bool addLeader = p.Value<bool?>("addLeader") ?? false;
                    var ids = (p["elementIds"] as JArray ?? new JArray()).Select(t => Compat.NewId(t.Value<long>())).ToList();
                    foreach (var eid in ids)
                    {
                        var el = doc.GetElement(eid);
                        if (el == null) continue;
                        var bb = el.get_BoundingBox(view) ?? el.get_BoundingBox(null);
                        if (bb == null) continue;
                        var mid = 0.5 * (bb.Min + bb.Max);
                        try
                        {
                            var tag = IndependentTag.Create(doc, view.Id, new Reference(el), addLeader, TagMode.TM_ADDBY_CATEGORY, TagOrientation.Horizontal, mid);
                            if (tag != null) createdIds.Add(Compat.IdVal(tag.Id));
                        }
                        catch { }
                    }
                }
                else if (kind == "text")
                {
                    var tnt = new FilteredElementCollector(doc).OfClass(typeof(TextNoteType)).FirstOrDefault() as TextNoteType
                        ?? throw new InvalidOperationException("找不到文字注释类型。");
                    var notes = p["notes"] as JArray ?? new JArray();
                    foreach (JObject n in notes.OfType<JObject>())
                    {
                        var pt = Compat.ParseXyzMm(n["location_mm"]);
                        string txt = n.Value<string>("text") ?? "";
                        if (string.IsNullOrEmpty(txt)) continue;
                        var tn = TextNote.Create(doc, view.Id, pt, txt, tnt.Id);
                        createdIds.Add(Compat.IdVal(tn.Id));
                    }
                }
                else if (kind == "detail_lines")
                {
                    var lines = p["lines"] as JArray ?? new JArray();
                    foreach (JObject ln in lines.OfType<JObject>())
                    {
                        var p0 = Compat.ParseXyzMm(ln["start_mm"]);
                        var p1 = Compat.ParseXyzMm(ln["end_mm"]);
                        if (p0.DistanceTo(p1) > doc.Application.ShortCurveTolerance * 1.5)
                        {
                            var dc = doc.Create.NewDetailCurve(view, Line.CreateBound(p0, p1));
                            createdIds.Add(Compat.IdVal(dc.Id));
                        }
                    }
                }
                else
                {
                    throw new InvalidOperationException("不支持的注释类型 kind: " + kind + "（支持 tag/text/detail_lines）");
                }
                tx.Commit();
            }
            return new JObject { ["kind"] = kind, ["createdCount"] = createdIds.Count, ["createdIds"] = createdIds };
        }
    }
}
