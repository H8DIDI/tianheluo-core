#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    internal static class ModelingHandlers
    {
        private static Level FindLevel(Document doc, string levelName, long? levelId)
        {
            if (levelId.HasValue)
            {
                var lv = doc.GetElement(Compat.NewId(levelId.Value)) as Level;
                if (lv != null) return lv;
            }
            var all = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            if (!string.IsNullOrWhiteSpace(levelName))
            {
                var hit = all.FirstOrDefault(l => string.Equals(l.Name, levelName, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            return all.FirstOrDefault() ?? throw new InvalidOperationException("项目中找不到任何标高。");
        }

        public static JToken CreateLevels(Document doc, JObject p)
        {
            var items = p["levels"] as JArray ?? throw new InvalidOperationException("缺少 levels 数组。");
            var created = new JArray();
            using (var tx = new Transaction(doc, "THL MCP - 批量创建标高"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var existing = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().ToList();
                var floorPlanVft = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(v => v.ViewFamily == ViewFamily.FloorPlan);
                bool createPlans = p.Value<bool?>("createFloorPlans") ?? false;

                foreach (JObject item in items.OfType<JObject>())
                {
                    string name = item.Value<string>("name");
                    double elevMm = item.Value<double>("elevation_mm");
                    double elevFt = Compat.MmToFt(elevMm);

                    var dup = existing.FirstOrDefault(l => Math.Abs(l.Elevation - elevFt) < Compat.MmToFt(5.0));
                    Level lv;
                    if (dup != null)
                    {
                        lv = dup;
                        if (!string.IsNullOrWhiteSpace(name) && lv.Name != name)
                        {
                            try { lv.Name = name; } catch { }
                        }
                    }
                    else
                    {
                        lv = Level.Create(doc, elevFt);
                        if (!string.IsNullOrWhiteSpace(name))
                        {
                            try { lv.Name = name; } catch { }
                        }
                        existing.Add(lv);
                    }

                    if (createPlans && floorPlanVft != null)
                    {
                        try { ViewPlan.Create(doc, floorPlanVft.Id, lv.Id); } catch { }
                    }
                    created.Add(new JObject { ["id"] = Compat.IdVal(lv.Id), ["name"] = lv.Name, ["elevation_mm"] = elevMm });
                }
                tx.Commit();
            }
            return new JObject { ["count"] = created.Count, ["levels"] = created };
        }

        public static JToken CreateGrids(Document doc, JObject p)
        {
            var items = p["grids"] as JArray ?? throw new InvalidOperationException("缺少 grids 数组。");
            var created = new JArray();
            using (var tx = new Transaction(doc, "THL MCP - 批量创建轴网"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                foreach (JObject item in items.OfType<JObject>())
                {
                    var p0 = Compat.ParseXyzMm(item["start_mm"] ?? item["start"]);
                    var p1 = Compat.ParseXyzMm(item["end_mm"] ?? item["end"]);
                    var g = Grid.Create(doc, Line.CreateBound(p0, p1));
                    string name = item.Value<string>("name");
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        try { g.Name = name; } catch { }
                    }
                    created.Add(new JObject { ["id"] = Compat.IdVal(g.Id), ["name"] = g.Name });
                }
                tx.Commit();
            }
            return new JObject { ["count"] = created.Count, ["grids"] = created };
        }

        public static JToken CreateWalls(Document doc, JObject p)
        {
            var items = p["walls"] as JArray ?? throw new InvalidOperationException("缺少 walls 数组。");
            var created = new JArray();
            var errors = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 批量创建墙体"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var allWallTypes = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().ToList();
                var baseBasicType = allWallTypes.FirstOrDefault(w => w.Kind == WallKind.Basic) ?? allWallTypes.FirstOrDefault();

                foreach (JObject item in items.OfType<JObject>())
                {
                    try
                    {
                        var p0 = Compat.ParseXyzMm(item["start_mm"] ?? item["start"]);
                        var p1 = Compat.ParseXyzMm(item["end_mm"] ?? item["end"]);
                        if (p0.DistanceTo(p1) < doc.Application.ShortCurveTolerance * 1.5) continue;

                        var level = FindLevel(doc, item.Value<string>("levelName"), item.Value<long?>("levelId"));
                        double heightMm = item.Value<double?>("height_mm") ?? 3000.0;
                        double baseOffsetMm = item.Value<double?>("baseOffset_mm") ?? 0.0;
                        bool structural = item.Value<bool?>("structural") ?? false;
                        string typeName = item.Value<string>("wallTypeName");
                        double? thicknessMm = item.Value<double?>("thickness_mm");

                        WallType wt = null;
                        if (!string.IsNullOrWhiteSpace(typeName))
                            wt = allWallTypes.FirstOrDefault(w => string.Equals(w.Name, typeName, StringComparison.OrdinalIgnoreCase));

                        if (wt == null && thicknessMm.HasValue && thicknessMm.Value > 10.0)
                        {
                            double targetFt = Compat.MmToFt(thicknessMm.Value);
                            wt = allWallTypes.FirstOrDefault(w => w.Kind == WallKind.Basic && Math.Abs(w.Width - targetFt) < Compat.MmToFt(2.0));
                            if (wt == null && baseBasicType != null)
                            {
                                string newName = $"THL_墙_{Math.Round(thicknessMm.Value)}mm";
                                wt = allWallTypes.FirstOrDefault(w => w.Name == newName);
                                if (wt == null)
                                {
                                    wt = baseBasicType.Duplicate(newName) as WallType;
                                    allWallTypes.Add(wt);
                                    // 改成单层（厚度=目标厚度，材质沿用原结构层）：把其它层宽度设成 0 会报「层宽度无效」
                                    var cs = wt.GetCompoundStructure();
                                    if (cs != null && cs.LayerCount > 0)
                                    {
                                        var layers = cs.GetLayers();
                                        var core = layers.FirstOrDefault(l => l.Function == MaterialFunctionAssignment.Structure) ?? layers[0];
                                        var single = CompoundStructure.CreateSingleLayerCompoundStructure(MaterialFunctionAssignment.Structure, targetFt, core.MaterialId);
                                        wt.SetCompoundStructure(single);
                                    }
                                }
                            }
                        }
                        wt ??= baseBasicType;

                        var line = Line.CreateBound(new XYZ(p0.X, p0.Y, level.Elevation), new XYZ(p1.X, p1.Y, level.Elevation));
                        var wall = Wall.Create(doc, line, wt.Id, level.Id, Compat.MmToFt(heightMm), Compat.MmToFt(baseOffsetMm), false, structural);
                        created.Add(new JObject { ["id"] = Compat.IdVal(wall.Id), ["type"] = wt.Name, ["level"] = level.Name });
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex.Message);
                    }
                }
                tx.Commit();
            }
            return new JObject { ["createdCount"] = created.Count, ["walls"] = created, ["errors"] = errors };
        }

        public static JToken CreateFloors(Document doc, JObject p)
        {
            var items = p["floors"] as JArray ?? throw new InvalidOperationException("缺少 floors 数组。");
            var created = new JArray();
            var errors = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 批量创建楼板"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var floorTypes = new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>().ToList();
                var defaultFt = floorTypes.FirstOrDefault();

                foreach (JObject item in items.OfType<JObject>())
                {
                    try
                    {
                        var level = FindLevel(doc, item.Value<string>("levelName"), item.Value<long?>("levelId"));
                        string ftName = item.Value<string>("floorTypeName");
                        var ft = (!string.IsNullOrWhiteSpace(ftName)
                            ? floorTypes.FirstOrDefault(x => string.Equals(x.Name, ftName, StringComparison.OrdinalIgnoreCase))
                            : null) ?? defaultFt;

                        var boundary = (item["boundary_mm"] ?? item["points"]) as JArray;
                        if (boundary == null || boundary.Count < 3) continue;

                        var pts = boundary.Select(t => Compat.ParseXyzMm(t, Compat.FtToMm(level.Elevation))).ToList();
                        var loop = new CurveLoop();
                        for (int i = 0; i < pts.Count; i++)
                        {
                            var a = pts[i];
                            var b = pts[(i + 1) % pts.Count];
                            loop.Append(Line.CreateBound(new XYZ(a.X, a.Y, level.Elevation), new XYZ(b.X, b.Y, level.Elevation)));
                        }

                        var loops = new List<CurveLoop> { loop };
                        if (item["openings_mm"] is JArray openings)
                        {
                            foreach (JArray op in openings.OfType<JArray>())
                            {
                                if (op.Count < 3) continue;
                                var opts = op.Select(t => Compat.ParseXyzMm(t, Compat.FtToMm(level.Elevation))).ToList();
                                var oloop = new CurveLoop();
                                for (int i = 0; i < opts.Count; i++)
                                {
                                    var a = opts[i];
                                    var b = opts[(i + 1) % opts.Count];
                                    oloop.Append(Line.CreateBound(new XYZ(a.X, a.Y, level.Elevation), new XYZ(b.X, b.Y, level.Elevation)));
                                }
                                loops.Add(oloop);
                            }
                        }

                        Floor floor;
#if NETFRAMEWORK
                        // Floor.Create 是 2022 新增，NewFloor 在 2023 起删除：按运行时版本反射选择
                        var fcreate = typeof(Floor).GetMethod("Create", new[] { typeof(Document), typeof(IList<CurveLoop>), typeof(ElementId), typeof(ElementId) });
                        if (fcreate != null)
                            floor = (Floor)fcreate.Invoke(null, new object[] { doc, loops, ft.Id, level.Id });
                        else
                        {
                            var ca = new CurveArray();
                            foreach (Curve c in loop) ca.Append(c);
                            // 2023 起 NewFloor 已删除，也用反射调用，保证对着 2023/2024 接口也能编译
                            var nf = doc.Create.GetType().GetMethod("NewFloor", new[] { typeof(CurveArray), typeof(FloorType), typeof(Level), typeof(bool) });
                            floor = (Floor)nf.Invoke(doc.Create, new object[] { ca, ft, level, false });
                        }
#else
                        floor = Floor.Create(doc, loops, ft.Id, level.Id);
#endif
                        double offsetMm = item.Value<double?>("heightOffset_mm") ?? 0.0;
                        if (Math.Abs(offsetMm) > 1e-3)
                        {
                            var po = floor.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                            if (po != null && !po.IsReadOnly) po.Set(Compat.MmToFt(offsetMm));
                        }
                        created.Add(new JObject { ["id"] = Compat.IdVal(floor.Id), ["type"] = ft.Name, ["level"] = level.Name });
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex.Message);
                    }
                }
                tx.Commit();
            }
            return new JObject { ["createdCount"] = created.Count, ["floors"] = created, ["errors"] = errors };
        }

        public static JToken PlaceFamilyInstances(Document doc, JObject p)
        {
            var items = p["instances"] as JArray ?? throw new InvalidOperationException("缺少 instances 数组。");
            var created = new JArray();
            var errors = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 批量放置族实例"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var symbols = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().ToList();

                foreach (JObject item in items.OfType<JObject>())
                {
                    try
                    {
                        FamilySymbol sym = null;
                        if (item["typeId"] != null)
                            sym = doc.GetElement(Compat.NewId(item.Value<long>("typeId"))) as FamilySymbol;
                        if (sym == null)
                        {
                            string famName = item.Value<string>("familyName");
                            string typeName = item.Value<string>("typeName");
                            sym = symbols.FirstOrDefault(s =>
                                (string.IsNullOrWhiteSpace(famName) || s.Family.Name.IndexOf(famName, StringComparison.OrdinalIgnoreCase) >= 0) &&
                                (string.IsNullOrWhiteSpace(typeName) || s.Name.IndexOf(typeName, StringComparison.OrdinalIgnoreCase) >= 0));
                        }
                        if (sym == null) throw new InvalidOperationException("找不到匹配的 FamilySymbol。");
                        if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }

                        var level = FindLevel(doc, item.Value<string>("levelName"), item.Value<long?>("levelId"));
                        var loc = Compat.ParseXyzMm(item["location_mm"], Compat.FtToMm(level.Elevation));
                        string structKind = (item.Value<string>("structuralType") ?? "NonStructural").ToLowerInvariant();
                        StructuralType st = structKind == "column" ? StructuralType.Column
                            : structKind == "beam" ? StructuralType.Beam
                            : structKind == "footing" ? StructuralType.Footing
                            : StructuralType.NonStructural;

                        FamilyInstance fi;
                        if (item["hostId"] != null)
                        {
                            var host = doc.GetElement(Compat.NewId(item.Value<long>("hostId")));
                            if (host == null) throw new InvalidOperationException("找不到宿主构件 hostId。");
                            fi = doc.Create.NewFamilyInstance(loc, sym, host, level, st);
                        }
                        else if (item["end_mm"] != null && st == StructuralType.Beam)
                        {
                            var end = Compat.ParseXyzMm(item["end_mm"], Compat.FtToMm(level.Elevation));
                            fi = doc.Create.NewFamilyInstance(Line.CreateBound(loc, end), sym, level, StructuralType.Beam);
                        }
                        else
                        {
                            fi = doc.Create.NewFamilyInstance(loc, sym, level, st);
                        }

                        double rotDeg = item.Value<double?>("rotation_deg") ?? 0.0;
                        if (Math.Abs(rotDeg) > 1e-4)
                        {
                            var axis = Line.CreateBound(loc, loc + XYZ.BasisZ);
                            ElementTransformUtils.RotateElement(doc, fi.Id, axis, rotDeg * Math.PI / 180.0);
                        }

                        if (item["parameters"] is JObject pMap)
                        {
                            foreach (var prop in pMap.Properties())
                                Compat.SetParameterValue(doc, fi.LookupParameter(prop.Name), prop.Value, out _);
                        }

                        created.Add(new JObject { ["id"] = Compat.IdVal(fi.Id), ["family"] = sym.Family.Name, ["type"] = sym.Name });
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex.Message);
                    }
                }
                tx.Commit();
            }
            return new JObject { ["createdCount"] = created.Count, ["instances"] = created, ["errors"] = errors };
        }

        public static JToken CreateMepCurves(Document doc, JObject p)
        {
            var items = p["curves"] as JArray ?? throw new InvalidOperationException("缺少 curves 数组。");
            var created = new JArray();
            var errors = new JArray();

            using (var tx = new Transaction(doc, "THL MCP - 批量创建机电管线"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                var pipeType = new FilteredElementCollector(doc).OfClass(typeof(PipeType)).FirstOrDefault() as PipeType;
                var pipeSys = new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).FirstOrDefault() as PipingSystemType;
                var ductType = new FilteredElementCollector(doc).OfClass(typeof(DuctType)).FirstOrDefault() as DuctType;
                var ductSys = new FilteredElementCollector(doc).OfClass(typeof(MechanicalSystemType)).FirstOrDefault() as MechanicalSystemType;
                var trayType = new FilteredElementCollector(doc).OfClass(typeof(CableTrayType)).FirstOrDefault() as CableTrayType;
                var condType = new FilteredElementCollector(doc).OfClass(typeof(ConduitType)).FirstOrDefault() as ConduitType;

                foreach (JObject item in items.OfType<JObject>())
                {
                    try
                    {
                        string kind = (item.Value<string>("kind") ?? "pipe").ToLowerInvariant();
                        var level = FindLevel(doc, item.Value<string>("levelName"), item.Value<long?>("levelId"));
                        var p0 = Compat.ParseXyzMm(item["start_mm"], Compat.FtToMm(level.Elevation));
                        var p1 = Compat.ParseXyzMm(item["end_mm"], Compat.FtToMm(level.Elevation));
                        MEPCurve mc = null;

                        if (kind == "pipe")
                        {
                            if (pipeType == null || pipeSys == null) throw new InvalidOperationException("项目中缺少管道类型或管道系统类型。");
                            var sysName = item.Value<string>("systemTypeName");
                            var useSys = (!string.IsNullOrWhiteSpace(sysName)
                                ? new FilteredElementCollector(doc).OfClass(typeof(PipingSystemType)).Cast<PipingSystemType>()
                                    .FirstOrDefault(s => s.Name.IndexOf(sysName, StringComparison.OrdinalIgnoreCase) >= 0)
                                : null) ?? pipeSys;
                            var pipe = Pipe.Create(doc, useSys.Id, pipeType.Id, level.Id, p0, p1);
                            if (item["diameter_mm"] != null)
                            {
                                var pd = pipe.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
                                if (pd != null && !pd.IsReadOnly) pd.Set(Compat.MmToFt(item.Value<double>("diameter_mm")));
                            }
                            mc = pipe;
                        }
                        else if (kind == "duct")
                        {
                            if (ductType == null || ductSys == null) throw new InvalidOperationException("项目中缺少风管类型或风管系统类型。");
                            var duct = Duct.Create(doc, ductSys.Id, ductType.Id, level.Id, p0, p1);
                            if (item["width_mm"] != null)
                            {
                                var pw = duct.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
                                if (pw != null && !pw.IsReadOnly) pw.Set(Compat.MmToFt(item.Value<double>("width_mm")));
                            }
                            if (item["height_mm"] != null)
                            {
                                var ph = duct.get_Parameter(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM);
                                if (ph != null && !ph.IsReadOnly) ph.Set(Compat.MmToFt(item.Value<double>("height_mm")));
                            }
                            if (item["diameter_mm"] != null)
                            {
                                var pd = duct.get_Parameter(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
                                if (pd != null && !pd.IsReadOnly) pd.Set(Compat.MmToFt(item.Value<double>("diameter_mm")));
                            }
                            mc = duct;
                        }
                        else if (kind == "cabletray" || kind == "tray")
                        {
                            if (trayType == null) throw new InvalidOperationException("项目中缺少电缆桥架类型。");
                            var tray = CableTray.Create(doc, trayType.Id, p0, p1, level.Id);
                            if (item["width_mm"] != null)
                                tray.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM)?.Set(Compat.MmToFt(item.Value<double>("width_mm")));
                            if (item["height_mm"] != null)
                                tray.get_Parameter(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)?.Set(Compat.MmToFt(item.Value<double>("height_mm")));
                            mc = tray;
                        }
                        else if (kind == "conduit")
                        {
                            if (condType == null) throw new InvalidOperationException("项目中缺少线管类型。");
                            var cond = Conduit.Create(doc, condType.Id, p0, p1, level.Id);
                            if (item["diameter_mm"] != null)
                                cond.get_Parameter(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM)?.Set(Compat.MmToFt(item.Value<double>("diameter_mm")));
                            mc = cond;
                        }
                        if (mc != null)
                            created.Add(new JObject { ["id"] = Compat.IdVal(mc.Id), ["kind"] = kind });
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex.Message);
                    }
                }
                tx.Commit();
            }
            return new JObject { ["createdCount"] = created.Count, ["curves"] = created, ["errors"] = errors };
        }

        public static JToken CreateRooms(Document doc, JObject p)
        {
            var items = p["rooms"] as JArray ?? throw new InvalidOperationException("缺少 rooms 数组。");
            var created = new JArray();
            using (var tx = new Transaction(doc, "THL MCP - 批量创建房间"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                foreach (JObject item in items.OfType<JObject>())
                {
                    var level = FindLevel(doc, item.Value<string>("levelName"), item.Value<long?>("levelId"));
                    var locTok = item["location_mm"] ?? item["location"];
                    XYZ pt = locTok != null
                        ? Compat.ParseXyzMm(locTok)
                        : new XYZ(Compat.MmToFt(item.Value<double?>("x_mm") ?? 0), Compat.MmToFt(item.Value<double?>("y_mm") ?? 0), 0);
                    var rm = doc.Create.NewRoom(level, new UV(pt.X, pt.Y));
                    if (!string.IsNullOrWhiteSpace(item.Value<string>("name"))) rm.Name = item.Value<string>("name");
                    if (!string.IsNullOrWhiteSpace(item.Value<string>("number"))) rm.Number = item.Value<string>("number");
                    created.Add(new JObject { ["id"] = Compat.IdVal(rm.Id), ["name"] = rm.Name, ["number"] = rm.Number });
                }
                tx.Commit();
            }
            return new JObject { ["count"] = created.Count, ["rooms"] = created };
        }

        public static JToken EditElements(Document doc, JObject p)
        {
            string op = (p.Value<string>("operation") ?? p.Value<string>("action") ?? "").ToLowerInvariant();
            var idsArr = p["elementIds"] as JArray ?? new JArray();
            var ids = idsArr.Select(t => Compat.NewId(t.Value<long>())).Where(id => doc.GetElement(id) != null).ToList();
            if (ids.Count == 0) throw new InvalidOperationException("没有找到有效的 elementIds。");

            var outIds = new JArray();
            using (var tx = new Transaction(doc, "THL MCP - 编辑构件 (" + op + ")"))
            {
                tx.Start();
                Compat.MakeSilent(tx);
                switch (op)
                {
                    case "move":
                        ElementTransformUtils.MoveElements(doc, ids, Compat.ParseXyzMm(p["translation_mm"]));
                        foreach (var id in ids) outIds.Add(Compat.IdVal(id));
                        break;
                    case "copy":
                        var copied = ElementTransformUtils.CopyElements(doc, ids, Compat.ParseXyzMm(p["translation_mm"]));
                        foreach (var id in copied) outIds.Add(Compat.IdVal(id));
                        break;
                    case "rotate":
                        var origin = Compat.ParseXyzMm(p["axisOrigin_mm"]);
                        var axis = Line.CreateBound(origin, origin + XYZ.BasisZ);
                        double rad = (p.Value<double?>("angle_deg") ?? 90.0) * Math.PI / 180.0;
                        ElementTransformUtils.RotateElements(doc, ids, axis, rad);
                        foreach (var id in ids) outIds.Add(Compat.IdVal(id));
                        break;
                    case "delete":
                        var deleted = doc.Delete(ids);
                        foreach (var id in deleted) outIds.Add(Compat.IdVal(id));
                        break;
                    case "pin":
                    case "unpin":
                        foreach (var id in ids)
                        {
                            var el = doc.GetElement(id);
                            if (el != null) el.Pinned = (op == "pin");
                            outIds.Add(Compat.IdVal(id));
                        }
                        break;
                    case "join":
                    case "unjoin":
                        if (ids.Count >= 2)
                        {
                            var e1 = doc.GetElement(ids[0]);
                            var e2 = doc.GetElement(ids[1]);
                            if (op == "join") JoinGeometryUtils.JoinGeometry(doc, e1, e2);
                            else JoinGeometryUtils.UnjoinGeometry(doc, e1, e2);
                            outIds.Add(Compat.IdVal(ids[0]));
                            outIds.Add(Compat.IdVal(ids[1]));
                        }
                        break;
                    default:
                        throw new InvalidOperationException("不支持的 operation: " + op + "（支持 move/copy/rotate/delete/pin/unpin/join/unjoin）");
                }
                tx.Commit();
            }
            return new JObject { ["operation"] = op, ["affectedCount"] = outIds.Count, ["affectedIds"] = outIds };
        }
    }
}
