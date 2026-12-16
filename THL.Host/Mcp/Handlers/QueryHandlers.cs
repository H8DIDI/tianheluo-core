#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class QueryHandlers
    {
        public static JToken QueryElements(Document doc, JObject p)
        {
            string category = p.Value<string>("category");
            string familyContains = p.Value<string>("familyContains");
            string typeContains = p.Value<string>("typeContains");
            string levelName = p.Value<string>("levelName");
            bool viewOnly = p.Value<bool?>("activeViewOnly") ?? false;
            long? viewId = p.Value<long?>("viewId");
            int limit = Math.Max(1, Math.Min(2000, p.Value<int?>("limit") ?? 200));
            bool includeParams = p.Value<bool?>("includeParameters") ?? false;
            bool includeGeom = p.Value<bool?>("includeGeometry") ?? true;
            var paramFilter = p["parameterFilter"] as JObject; // {"参数名": "包含文本"}

            FilteredElementCollector col;
            if (viewId.HasValue)
                col = new FilteredElementCollector(doc, Compat.NewId(viewId.Value));
            else if (viewOnly && doc.ActiveView != null)
                col = new FilteredElementCollector(doc, doc.ActiveView.Id);
            else
                col = new FilteredElementCollector(doc);

            col = col.WhereElementIsNotElementType();

            BuiltInCategory? bic = Compat.ResolveBuiltInCategory(category);
            if (bic.HasValue)
                col = col.OfCategory(bic.Value);

            var items = new JArray();
            int totalMatched = 0;

            foreach (Element e in col)
            {
                if (e.Category == null) continue;
                if (!bic.HasValue && !string.IsNullOrWhiteSpace(category))
                {
                    if (e.Category.Name.IndexOf(category, StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                }

                Element typeElem = doc.GetElement(e.GetTypeId());
                string famName = (e as FamilyInstance)?.Symbol?.Family?.Name ?? (typeElem as ElementType)?.FamilyName ?? "";
                string typeName = typeElem?.Name ?? e.Name ?? "";

                if (!string.IsNullOrWhiteSpace(familyContains) &&
                    famName.IndexOf(familyContains, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (!string.IsNullOrWhiteSpace(typeContains) &&
                    typeName.IndexOf(typeContains, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                string lvl = GetElementLevelName(doc, e);
                if (!string.IsNullOrWhiteSpace(levelName) &&
                    !string.Equals(lvl, levelName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (paramFilter != null && paramFilter.Count > 0)
                {
                    bool pass = true;
                    foreach (var prop in paramFilter.Properties())
                    {
                        var pr = e.LookupParameter(prop.Name) ?? typeElem?.LookupParameter(prop.Name);
                        string actual = Compat.GetParamValueString(pr);
                        string expected = prop.Value?.ToString() ?? "";
                        if (actual.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            pass = false;
                            break;
                        }
                    }
                    if (!pass) continue;
                }

                totalMatched++;
                if (items.Count >= limit) continue;

                var obj = new JObject
                {
                    ["id"] = Compat.IdVal(e.Id),
                    ["uniqueId"] = e.UniqueId,
                    ["category"] = e.Category.Name,
                    ["family"] = famName,
                    ["type"] = typeName,
                    ["name"] = e.Name ?? "",
                    ["level"] = lvl
                };

                if (includeGeom)
                {
                    obj["location"] = ExtractLocationJson(e);
                    obj["bbox_mm"] = Compat.BBoxToMmJson(e.get_BoundingBox(null));
                }

                if (includeParams)
                {
                    obj["parameters"] = ExtractAllParams(e);
                }
                items.Add(obj);
            }

            return new JObject
            {
                ["totalMatched"] = totalMatched,
                ["returned"] = items.Count,
                ["truncated"] = totalMatched > items.Count,
                ["elements"] = items
            };
        }

        public static JToken GetElementDetails(Document doc, JObject p)
        {
            var idsToken = p["elementIds"] as JArray;
            var idList = new List<long>();
            if (idsToken != null)
            {
                foreach (var t in idsToken) idList.Add(t.Value<long>());
            }
            else if (p["elementId"] != null)
            {
                idList.Add(p.Value<long>("elementId"));
            }

            var arr = new JArray();
            foreach (long idVal in idList.Take(100))
            {
                var e = doc.GetElement(Compat.NewId(idVal));
                if (e == null) continue;
                var typeElem = doc.GetElement(e.GetTypeId());

                var obj = new JObject
                {
                    ["id"] = Compat.IdVal(e.Id),
                    ["uniqueId"] = e.UniqueId,
                    ["className"] = e.GetType().Name,
                    ["category"] = e.Category?.Name ?? "",
                    ["name"] = e.Name ?? "",
                    ["typeId"] = Compat.IdVal(e.GetTypeId()),
                    ["typeName"] = typeElem?.Name ?? "",
                    ["familyName"] = (e as FamilyInstance)?.Symbol?.Family?.Name ?? (typeElem as ElementType)?.FamilyName ?? "",
                    ["level"] = GetElementLevelName(doc, e),
                    ["pinned"] = e.Pinned,
                    ["location"] = ExtractLocationJson(e),
                    ["bbox_mm"] = Compat.BBoxToMmJson(e.get_BoundingBox(null)),
                    ["instanceParameters"] = ExtractAllParams(e),
                    ["typeParameters"] = typeElem != null ? ExtractAllParams(typeElem) : new JObject(),
                    ["materials"] = ExtractMaterialsJson(doc, e)
                };

                if (e is FamilyInstance fi)
                {
                    if (fi.Host != null) obj["hostId"] = Compat.IdVal(fi.Host.Id);
                    try { obj["facingOrientation"] = Compat.XyzToMmJson(fi.FacingOrientation); } catch { }
                    try { obj["handOrientation"] = Compat.XyzToMmJson(fi.HandOrientation); } catch { }
                }

                var conns = ExtractConnectorsJson(e);
                if (conns.Count > 0) obj["connectors"] = conns;

                arr.Add(obj);
            }
            return new JObject { ["count"] = arr.Count, ["elements"] = arr };
        }

        public static JToken GetSelection(UIApplication app, JObject p)
        {
            var uidoc = app.ActiveUIDocument ?? throw new InvalidOperationException("没有活动文档。");
            var ids = uidoc.Selection.GetElementIds();
            var arr = new JArray();
            foreach (var eid in ids)
            {
                var e = uidoc.Document.GetElement(eid);
                if (e == null) continue;
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(eid),
                    ["category"] = e.Category?.Name ?? "",
                    ["name"] = e.Name ?? ""
                });
            }
            return new JObject { ["count"] = arr.Count, ["elements"] = arr };
        }

        public static JToken SetSelection(UIApplication app, JObject p)
        {
            var uidoc = app.ActiveUIDocument ?? throw new InvalidOperationException("没有活动文档。");
            var arr = p["elementIds"] as JArray ?? new JArray();
            var list = new List<ElementId>();
            foreach (var t in arr) list.Add(Compat.NewId(t.Value<long>()));
            uidoc.Selection.SetElementIds(list);
            if (p.Value<bool?>("zoomToFit") == true && list.Count > 0)
            {
                try { uidoc.ShowElements(list); } catch { }
            }
            return new JObject { ["selectedCount"] = list.Count };
        }

        public static JToken ListCategories(Document doc, JObject p)
        {
            var counts = new Dictionary<string, int>();
            foreach (Element e in new FilteredElementCollector(doc).WhereElementIsNotElementType())
            {
                if (e.Category == null) continue;
                string cn = e.Category.Name;
                counts[cn] = counts.TryGetValue(cn, out int c) ? c + 1 : 1;
            }
            var arr = new JArray();
            foreach (var kv in counts.OrderByDescending(k => k.Value))
            {
                arr.Add(new JObject { ["category"] = kv.Key, ["count"] = kv.Value });
            }
            return new JObject { ["totalCategories"] = arr.Count, ["categories"] = arr };
        }

        public static JToken ListFamilyTypes(Document doc, JObject p)
        {
            string category = p.Value<string>("category");
            string nameContains = p.Value<string>("nameContains");
            int limit = Math.Max(1, Math.Min(1000, p.Value<int?>("limit") ?? 200));

            var col = new FilteredElementCollector(doc).WhereElementIsElementType();
            BuiltInCategory? bic = Compat.ResolveBuiltInCategory(category);
            if (bic.HasValue) col = col.OfCategory(bic.Value);

            var arr = new JArray();
            int total = 0;
            foreach (ElementType et in col.OfType<ElementType>())
            {
                if (et.Category == null) continue;
                if (!bic.HasValue && !string.IsNullOrWhiteSpace(category) &&
                    et.Category.Name.IndexOf(category, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                string full = (et.FamilyName ?? "") + " : " + (et.Name ?? "");
                if (!string.IsNullOrWhiteSpace(nameContains) &&
                    full.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                total++;
                if (arr.Count >= limit) continue;
                arr.Add(new JObject
                {
                    ["id"] = Compat.IdVal(et.Id),
                    ["category"] = et.Category.Name,
                    ["familyName"] = et.FamilyName ?? "",
                    ["typeName"] = et.Name ?? ""
                });
            }
            return new JObject { ["total"] = total, ["returned"] = arr.Count, ["types"] = arr };
        }

        public static JToken TraceMepNetwork(Document doc, JObject p)
        {
            long seedId = p.Value<long>("elementId");
            int maxDepth = Math.Max(1, Math.Min(500, p.Value<int?>("maxNodes") ?? 150));
            var seed = doc.GetElement(Compat.NewId(seedId));
            if (seed == null) throw new InvalidOperationException("找不到指定的 MEP 构件 ID: " + seedId);

            var visited = new HashSet<long> { seedId };
            var queue = new Queue<Element>();
            queue.Enqueue(seed);
            var nodes = new JArray();

            while (queue.Count > 0 && nodes.Count < maxDepth)
            {
                var cur = queue.Dequeue();
                nodes.Add(new JObject
                {
                    ["id"] = Compat.IdVal(cur.Id),
                    ["category"] = cur.Category?.Name ?? "",
                    ["name"] = cur.Name ?? "",
                    ["location"] = ExtractLocationJson(cur)
                });

                var cm = GetConnectorManager(cur);
                if (cm == null) continue;
                foreach (Connector c in cm.Connectors)
                {
                    foreach (Connector r in c.AllRefs)
                    {
                        var owner = r.Owner;
                        if (owner == null || owner is MEPSystem) continue;
                        long oid = Compat.IdVal(owner.Id);
                        if (visited.Add(oid)) queue.Enqueue(owner);
                    }
                }
            }
            return new JObject { ["seedId"] = seedId, ["nodeCount"] = nodes.Count, ["nodes"] = nodes };
        }

        public static JToken ModelStatistics(Document doc, JObject p)
        {
            int elemCount = new FilteredElementCollector(doc).WhereElementIsNotElementType().GetElementCount();
            int typeCount = new FilteredElementCollector(doc).WhereElementIsElementType().GetElementCount();
            int famCount = new FilteredElementCollector(doc).OfClass(typeof(Family)).GetElementCount();
            int viewCount = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Count(v => !v.IsTemplate);
            int sheetCount = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).GetElementCount();
            int schedCount = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).GetElementCount();
            int warnCount = doc.GetWarnings().Count;

            return new JObject
            {
                ["instances"] = elemCount,
                ["types"] = typeCount,
                ["families"] = famCount,
                ["views"] = viewCount,
                ["sheets"] = sheetCount,
                ["schedules"] = schedCount,
                ["warnings"] = warnCount
            };
        }

        internal static string GetElementLevelName(Document doc, Element e)
        {
            try
            {
                if (e.LevelId != null && e.LevelId != ElementId.InvalidElementId)
                {
                    var lv = doc.GetElement(e.LevelId) as Level;
                    if (lv != null) return lv.Name;
                }
                foreach (var bip in new[]
                {
                    BuiltInParameter.WALL_BASE_CONSTRAINT,
                    BuiltInParameter.FAMILY_LEVEL_PARAM,
                    BuiltInParameter.SCHEDULE_LEVEL_PARAM,
                    BuiltInParameter.RBS_START_LEVEL_PARAM
                })
                {
                    var p = e.get_Parameter(bip);
                    if (p != null && p.HasValue)
                    {
                        var s = p.AsValueString();
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
            }
            catch { }
            return "";
        }

        internal static JObject ExtractLocationJson(Element e)
        {
            if (e.Location is LocationPoint lp && lp.Point != null)
            {
                var o = new JObject
                {
                    ["kind"] = "point",
                    ["point_mm"] = Compat.XyzToMmJson(lp.Point),
                };
                // 房间、空间等的定位点不支持 Rotation，读取会抛异常
                try { o["rotation_deg"] = Math.Round(lp.Rotation * 180.0 / Math.PI, 3); } catch { }
                return o;
            }
            if (e.Location is LocationCurve lc && lc.Curve != null)
            {
                return new JObject
                {
                    ["kind"] = "curve",
                    ["curveType"] = lc.Curve.GetType().Name,
                    ["start_mm"] = Compat.XyzToMmJson(lc.Curve.GetEndPoint(0)),
                    ["end_mm"] = Compat.XyzToMmJson(lc.Curve.GetEndPoint(1)),
                    ["length_mm"] = Math.Round(Compat.FtToMm(lc.Curve.Length), 3)
                };
            }
            return null;
        }

        internal static JObject ExtractAllParams(Element e)
        {
            var obj = new JObject();
            foreach (Parameter p in e.Parameters)
            {
                string name = p?.Definition?.Name;
                if (string.IsNullOrEmpty(name)) continue;
                if (obj[name] == null)
                    obj[name] = Compat.GetParamValueString(p);
            }
            return obj;
        }

        private static JArray ExtractMaterialsJson(Document doc, Element e)
        {
            var arr = new JArray();
            try
            {
                foreach (var mid in e.GetMaterialIds(false))
                {
                    var m = doc.GetElement(mid) as Material;
                    if (m == null) continue;
                    arr.Add(new JObject
                    {
                        ["id"] = Compat.IdVal(mid),
                        ["name"] = m.Name,
                        ["area_m2"] = Math.Round(e.GetMaterialArea(mid, false) * Compat.FT2_M2, 4),
                        ["volume_m3"] = Math.Round(e.GetMaterialVolume(mid) * Compat.FT3_M3, 4)
                    });
                }
            }
            catch { }
            return arr;
        }

        private static ConnectorManager GetConnectorManager(Element e)
        {
            if (e is MEPCurve mc) return mc.ConnectorManager;
            if (e is FamilyInstance fi) return fi.MEPModel?.ConnectorManager;
            return null;
        }

        private static JArray ExtractConnectorsJson(Element e)
        {
            var arr = new JArray();
            var cm = GetConnectorManager(e);
            if (cm == null) return arr;
            foreach (Connector c in cm.Connectors)
            {
                var co = new JObject
                {
                    ["origin_mm"] = Compat.XyzToMmJson(c.Origin),
                    ["isConnected"] = c.IsConnected,
                    ["domain"] = c.Domain.ToString()
                };
                try { if (c.Shape == ConnectorProfileType.Round) co["radius_mm"] = Math.Round(Compat.FtToMm(c.Radius), 2); } catch { }
                try { if (c.Shape == ConnectorProfileType.Rectangular) { co["width_mm"] = Math.Round(Compat.FtToMm(c.Width), 2); co["height_mm"] = Math.Round(Compat.FtToMm(c.Height), 2); } } catch { }
                arr.Add(co);
            }
            return arr;
        }
    }
}
