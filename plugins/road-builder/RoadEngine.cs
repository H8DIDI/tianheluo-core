using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.DB.Structure;

namespace RoadBuilder
{
    /// <summary>Revit 侧实现：全部用原生楼板（Floor）——车行道/人行道/路缘石/垫层/标线；路灯/树 = 族实例。</summary>
    public static class RoadEngine
    {
        public const double FT = 1.0 / 0.3048;
        public const string TAG = "THL_ROAD";
        public const double MARK_T = 0.006;    // 标线薄楼板厚 6mm

        public class MatDef
        {
            public string Key, Name;
            public byte R, G, B;
        }

        public static readonly MatDef[] MAT_DEFS =
        {
            new MatDef { Key = "pave",   Name = "道路-沥青路面",       R = 45,  G = 45,  B = 48  },
            new MatDef { Key = "curb",   Name = "道路-路缘石",         R = 205, G = 205, B = 200 },
            new MatDef { Key = "walk",   Name = "道路-人行道",         R = 150, G = 150, B = 145 },
            new MatDef { Key = "base",   Name = "道路-水泥稳定碎石垫层", R = 175, G = 160, B = 130 },
            new MatDef { Key = "bike",   Name = "道路-非机动车道",     R = 150, G = 60,  B = 55  },
            new MatDef { Key = "white",  Name = "道路-白色标线",       R = 245, G = 245, B = 245 },
            new MatDef { Key = "yellow", Name = "道路-黄色标线",       R = 240, G = 190, B = 0   },
        };

        public static XYZ Xyz(V2 p, double z)
        {
            return new XYZ(p.X * FT, p.Y * FT, z);
        }

        public static XYZ XyzM(double x, double y, double z)
        {
            return new XYZ(x * FT, y * FT, z);
        }

        public static CurveLoop CurveLoopOf(OutlineLoop loop, double z)
        {
            var cl = new CurveLoop();
            foreach (var s in loop.Segs)
            {
                if (!s.IsArc)
                    cl.Append(Line.CreateBound(Xyz(s.A, z), Xyz(s.B, z)));
                else
                    cl.Append(Arc.Create(Xyz(s.A, z), Xyz(s.B, z), Xyz(s.M, z)));
            }
            return cl;
        }

        public static CurveLoop PolyLoop(List<V2> pts, double z)
        {
            var cl = new CurveLoop();
            int n = pts.Count;
            for (int i = 0; i < n; i++)
                cl.Append(Line.CreateBound(Xyz(pts[i], z), Xyz(pts[(i + 1) % n], z)));
            return cl;
        }

        public static double LoopSignedArea(CurveLoop cl)
        {
            var pts = new List<XYZ>();
            foreach (Curve c in cl)
            {
                IList<XYZ> tp = c.Tessellate();
                for (int i = 0; i < tp.Count - 1; i++) pts.Add(tp[i]);
            }
            double s = 0.0;
            int n = pts.Count;
            for (int i = 0; i < n; i++)
            {
                XYZ a = pts[i], b = pts[(i + 1) % n];
                s += a.X * b.Y - b.X * a.Y;
            }
            return s / 2.0;
        }

        /// <summary>把 CurveLoop 规整成 CCW（正面积）或 CW（负面积）。</summary>
        public static CurveLoop OrientLoop(CurveLoop cl, bool ccw)
        {
            double a = LoopSignedArea(cl);
            if ((a > 0) == ccw) return cl;
            var list = new List<Curve>();
            foreach (Curve c in cl) list.Add(c);
            var rev = new CurveLoop();
            for (int i = list.Count - 1; i >= 0; i--) rev.Append(list[i].CreateReversed());
            return rev;
        }

        public static Solid Extrude(IList<CurveLoop> loops, double z0, double z1, ElementId mat)
        {
            var opt = new SolidOptions(mat, ElementId.InvalidElementId);
            return GeometryCreationUtilities.CreateExtrusionGeometry(loops, XYZ.BasisZ, z1 - z0, opt);
        }

        public static List<Solid> LayerSolids(List<LoopPair> loopsList, double z0, double z1, ElementId mat)
        {
            var outp = new List<Solid>();
            foreach (var lp in loopsList)
            {
                var cls = new List<CurveLoop>();
                cls.Add(CurveLoopOf(lp.Outer, z0));
                foreach (var h in lp.Holes) cls.Add(CurveLoopOf(h, z0));
                try { outp.Add(Extrude(cls, z0, z1, mat)); }
                catch (Exception ex) { RoadStore.Diag("拉伸失败：" + ex.Message); }
            }
            return outp;
        }

        public static List<Solid> Subtract(List<Solid> solids, List<Solid> cutters)
        {
            var outp = new List<Solid>();
            foreach (var s in solids)
            {
                Solid r = s;
                foreach (var c in cutters)
                {
                    try { r = BooleanOperationsUtils.ExecuteBooleanOperation(r, c, BooleanOperationsType.Difference); }
                    catch { }
                }
                if (r != null && r.Volume > 1e-9) outp.Add(r);
            }
            return outp;
        }

        public static DirectShape MakeShape(Document doc, ElementId cat, List<Solid> solids, string name, string gid)
        {
            if (solids == null || solids.Count == 0) return null;
            var ds = DirectShape.CreateElement(doc, cat);
            ds.ApplicationId = "Tianheluo";
            ds.ApplicationDataId = TAG + "|" + gid;
            var geoms = new List<GeometryObject>();
            foreach (var s in solids) geoms.Add(s);
            ds.SetShape(geoms);
            try { ds.SetName(name); } catch { }
            return ds;
        }

        public static ElementId RoadCategory(Document doc)
        {
            foreach (string nm in new[] { "OST_Roads", "OST_Site", "OST_GenericModel" })
            {
                try
                {
                    var bic = (BuiltInCategory)Enum.Parse(typeof(BuiltInCategory), nm);
                    var cid = new ElementId(bic);
                    if (DirectShape.IsValidCategoryId(cid, doc)) return cid;
                }
                catch { }
            }
            return new ElementId(BuiltInCategory.OST_GenericModel);
        }

        // ============================== 分组标记（隐藏存储，不写「注释」参数） ==============================
        private static readonly Guid GroupSchemaGuid = new Guid("7C4E1A62-3B9D-4F58-9E21-6A0D5C8B4F17");
        private const string GroupSchemaName = "ActionPai_RoadBuilder_Group";
        private const string GroupField = "gid";

        private static Schema GetGroupSchema()
        {
            Schema sc = null;
            try { sc = Schema.Lookup(GroupSchemaGuid); } catch { }
            if (sc != null) return sc;
            try
            {
                var sb = new SchemaBuilder(GroupSchemaGuid);
                sb.SetSchemaName(GroupSchemaName);
                sb.SetReadAccessLevel(AccessLevel.Public);
                sb.SetWriteAccessLevel(AccessLevel.Public);
                sb.AddSimpleField(GroupField, typeof(string));
                sc = sb.Finish();
            }
            catch (Exception ex) { RoadStore.Diag("创建组标记结构失败：" + ex.Message); }
            return sc;
        }

        public static string GidOf(Element e)
        {
            if (e == null) return null;
            string key = TAG + "|";
            try
            {
                var ds = e as DirectShape;
                if (ds != null && (ds.ApplicationDataId ?? "").StartsWith(key))
                    return ds.ApplicationDataId.Substring(key.Length);
            }
            catch { }
            try
            {
                var sc = Schema.Lookup(GroupSchemaGuid);
                if (sc != null)
                {
                    var ent = e.GetEntity(sc);
                    if (ent != null && ent.IsValid())
                    {
                        string g = ent.Get<string>(GroupField);
                        if (!string.IsNullOrEmpty(g)) return g;
                    }
                }
            }
            catch { }
            // 兼容旧版：以前把 gid 写在「注释」里（THL_ROAD|gid）
            try
            {
                var cm = e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
                string s = cm != null ? (cm.AsString() ?? "") : "";
                if (s.StartsWith(key)) return s.Substring(key.Length);
            }
            catch { }
            return null;
        }

        private static void SetGid(Element e, string gid)
        {
            if (e == null || string.IsNullOrEmpty(gid)) return;
            try
            {
                var sc = GetGroupSchema();
                if (sc == null) return;
                var ent = new Entity(sc);
                ent.Set<string>(GroupField, gid);
                e.SetEntity(ent);
            }
            catch (Exception ex) { RoadStore.Diag("写组标记失败：" + ex.Message); }
        }

        public static ElementId GetMaterial(Document doc, string key, Dictionary<string, ElementId> cache)
        {
            ElementId cached;
            if (cache.TryGetValue(key, out cached)) return cached;
            string name = null;
            byte r = 0, g = 0, b = 0;
            foreach (var md in MAT_DEFS)
            {
                if (md.Key == key) { name = md.Name; r = md.R; g = md.G; b = md.B; break; }
            }
            ElementId mid = ElementId.InvalidElementId;
            Material found = null, legacy = null;
            foreach (var m in new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>())
            {
                if (m.Name == name) { found = m; break; }
                if (legacy == null && name != null && m.Name == "THL" + name) legacy = m;
            }
            if (found == null && legacy != null)
            {
                // 兼容旧项目：把带 THL 前缀的旧材质改回新名，避免重复材质
                try { legacy.Name = name; found = legacy; }
                catch { legacy = null; }
            }
            if (found != null) mid = found.Id;
            if (mid == ElementId.InvalidElementId && name != null)
            {
                try
                {
                    mid = Material.Create(doc, name);
                    var mat = doc.GetElement(mid) as Material;
                    if (mat != null) mat.Color = new Color(r, g, b);
                }
                catch { mid = ElementId.InvalidElementId; }
            }
            cache[key] = mid;
            return mid;
        }

        // ============================== 楼板类型 / 墙类型 ==============================
        public static ElementId GetOrCreateFloorType(Document doc, string name, double thicknessFt, ElementId matId)
        {
            foreach (var ft in new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>())
                if (ft.Name == name) return ft.Id;

            FloorType tpl = null;
            try { tpl = doc.GetElement(ThlFloorCompat.DefaultFloorType(doc)) as FloorType; } catch { }
            if (tpl == null)
            {
                foreach (var ft in new FilteredElementCollector(doc).OfClass(typeof(FloorType)).Cast<FloorType>())
                {
                    var cs0 = ft.GetCompoundStructure();
                    if (cs0 != null && cs0.LayerCount == 1) { tpl = ft; break; }
                }
            }
            if (tpl == null) return ElementId.InvalidElementId;
            ElementType dup = tpl.Duplicate(name);
            var nft = dup as FloorType;
            if (nft == null) return ElementId.InvalidElementId;
            var cs = nft.GetCompoundStructure();
            if (cs != null && cs.LayerCount > 0)
            {
                try
                {
                    cs.SetLayerWidth(0, thicknessFt);
                    if (matId != ElementId.InvalidElementId) cs.SetMaterialId(0, matId);
                    nft.SetCompoundStructure(cs);
                }
                catch (Exception ex) { RoadStore.Diag("设置楼板类型失败(" + name + ")：" + ex.Message); }
            }
            return nft.Id;
        }

        private static string Mm(double meters)
        {
            return Math.Round(meters * 1000.0).ToString("0");
        }

        // ============================== 楼板创建 ==============================
        /// <summary>profiles 每项 = 一块楼板的轮廓（第一条外环 + 洞口）。返回创建数量。</summary>
        public static int CreateFloors(Document doc, Level level, string typeName, double thicknessM, ElementId matId,
            List<List<CurveLoop>> profiles, double zTop, string gid, List<string> probs)
        {
            if (profiles == null || profiles.Count == 0) return 0;
            string nm = typeName + "_" + Mm(thicknessM) + "mm";
            ElementId ftId = GetOrCreateFloorType(doc, nm, thicknessM * FT, matId);
            if (ftId == ElementId.InvalidElementId)
            {
                if (probs != null) probs.Add(typeName + "：找不到可用的楼板类型");
                return 0;
            }
            int made = 0;
            foreach (var loops in profiles)
            {
                if (loops == null || loops.Count == 0) continue;
                try
                {
                    Floor fl = ThlFloorCompat.Create(doc, loops, ftId, level.Id);
                    if (fl == null) continue;
                    var hp = fl.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                    if (hp != null && !hp.IsReadOnly) hp.Set(zTop - level.Elevation);
                    SetGid(fl, gid);
                    made++;
                }
                catch (Exception ex)
                {
                    if (probs != null) probs.Add(typeName + "：" + ex.Message);
                    RoadStore.Diag("楼板失败(" + typeName + ")：" + ex.Message);
                }
            }
            return made;
        }

        private class Bound2
        {
            public OutlineLoop Loop;
            public List<V2> Pts;
            public bool IsHole;
        }

        private static List<Bound2> BoundsOf(List<LoopPair> region)
        {
            var outp = new List<Bound2>();
            if (region == null) return outp;
            foreach (var lp in region)
            {
                var o = new Bound2 { Loop = lp.Outer, Pts = Geo.LoopPoints(lp.Outer, 8), IsHole = false };
                if (o.Pts.Count >= 3) outp.Add(o);
                foreach (var h in lp.Holes)
                {
                    var b = new Bound2 { Loop = h, Pts = Geo.LoopPoints(h, 8), IsHole = true };
                    if (b.Pts.Count >= 3) outp.Add(b);
                }
            }
            return outp;
        }

        private static double MinDist(List<V2> a, List<V2> b)
        {
            double best = double.MaxValue;
            foreach (var p in a)
                foreach (var q in b)
                {
                    double d = Geo.Dist(p, q);
                    if (d < best) best = d;
                }
            return best;
        }

        private static CurveLoop CurveLoopOriented(OutlineLoop loop, double z, bool ccw)
        {
            var pts = Geo.LoopPoints(loop, 8);
            double a = Geo.PolygonArea(pts);
            if ((a > 0) != ccw) loop = Geo.ReverseLoop(loop);
            return CurveLoopOf(loop, z);
        }

        /// <summary>
        /// 环带楼板：outerReg（外区域）减去 innerReg（内区域），按“边界最近配对”生成若干环形楼板。
        /// 适用于中心线模式：人行道 = walk 区域 − curb 区域（或车行道区域）。
        /// </summary>
        public static List<List<CurveLoop>> BandProfiles(List<LoopPair> outerReg, List<LoopPair> innerReg, double z)
        {
            var outp = new List<List<CurveLoop>>();
            var A = BoundsOf(outerReg);
            var B = BoundsOf(innerReg);
            if (A.Count == 0 || B.Count == 0) return outp;
            foreach (var a in A)
            {
                Bound2 bestB = null;
                double bestD = double.MaxValue;
                foreach (var b in B)
                {
                    double d = MinDist(a.Pts, b.Pts);
                    if (d < bestD) { bestD = d; bestB = b; }
                }
                if (bestB == null) continue;
                bool bInA = Geo.PointInPolygon(bestB.Pts[0], a.Pts);
                bool aInB = Geo.PointInPolygon(a.Pts[0], bestB.Pts);
                Bound2 outer, hole;
                if (bInA && !aInB) { outer = a; hole = bestB; }
                else if (aInB && !bInA) { outer = bestB; hole = a; }
                else continue;
                var loops = new List<CurveLoop>();
                loops.Add(CurveLoopOriented(outer.Loop, z, true));
                loops.Add(CurveLoopOriented(hole.Loop, z, false));
                outp.Add(loops);
            }
            return outp;
        }

        public static List<List<CurveLoop>> RegionProfiles(List<LoopPair> region, double z)
        {
            var outp = new List<List<CurveLoop>>();
            if (region == null) return outp;
            foreach (var lp in region)
            {
                var loops = new List<CurveLoop>();
                loops.Add(CurveLoopOriented(lp.Outer, z, true));
                foreach (var h in lp.Holes) loops.Add(CurveLoopOriented(h, z, false));
                outp.Add(loops);
            }
            return outp;
        }

        // ============================== 标线薄楼板 ==============================
        public static List<V2> CleanPoly(List<V2> poly)
        {
            var outp = new List<V2>();
            if (poly == null) return outp;
            foreach (var p in poly)
            {
                if (outp.Count == 0 || Geo.Dist(outp[outp.Count - 1], p) > 0.002) outp.Add(p);
            }
            while (outp.Count > 1 && Geo.Dist(outp[0], outp[outp.Count - 1]) <= 0.002) outp.RemoveAt(outp.Count - 1);
            return outp;
        }

        /// <summary>标线楼板类型：按标线种类分别建类型（斑马线/停止线/箭头/网格各自独立）。</summary>
        public static ElementId MarkFloorType(Document doc, MarkPoly mk, Dictionary<string, ElementId> mats, Dictionary<string, ElementId> cache)
        {
            string key, name, col;
            switch ((mk.Kind ?? "").ToLowerInvariant())
            {
                case "yellow": key = "yellow"; name = "道路-黄色标线"; col = "yellow"; break;
                case "grid": key = "grid"; name = "道路-黄色标线_禁停网格"; col = "yellow"; break;
                case "whiteedge": key = "whiteEdge"; name = "道路-白色边线"; col = "white"; break;
                case "zebra": key = "zebra"; name = "道路-白色标线_斑马线"; col = "white"; break;
                case "stop": key = "stop"; name = "道路-白色标线_停止线"; col = "white"; break;
                case "arrow": key = "arrow"; name = "道路-白色标线_箭头"; col = "white"; break;
                default:
                    key = "white"; name = "道路-白色标线";
                    col = mk.Color == "yellow" ? "yellow" : "white";
                    break;
            }
            ElementId id;
            if (cache.TryGetValue(key, out id)) return id;
            id = GetOrCreateFloorType(doc, name, MARK_T, GetMaterial(doc, col, mats));
            cache[key] = id;
            return id;
        }

        /// <summary>标线 = 6mm 薄楼板（顶面 zBase + 6mm），每片标线一块楼板。</summary>
        public static int AddMarkFloors(Document doc, Level level, List<MarkPoly> marks, double zBase, string gid,
            Dictionary<string, ElementId> mats, List<string> probs)
        {
            int made = 0;
            double zPlane = level.Elevation;
            double zTop = zBase + MARK_T;
            var cache = new Dictionary<string, ElementId>();
            foreach (var mk in marks)
            {
                if (mk == null) continue;
                List<V2> poly = mk.Poly;
                if (poly == null && mk.Line != null && mk.Line.Count >= 2 && mk.Width > 0)
                    poly = Geo.StripPolygon(mk.Line, mk.Width, 0.0);
                var pts = CleanPoly(poly);
                if (pts.Count < 3) continue;
                if (Math.Abs(Geo.PolygonArea(pts)) < 1e-5) continue;
                ElementId ftId = MarkFloorType(doc, mk, mats, cache);
                if (ftId == ElementId.InvalidElementId)
                {
                    if (probs != null) probs.Add("标线：找不到可用的楼板类型模板");
                    continue;
                }
                try
                {
                    var cl = new CurveLoop();
                    for (int i = 0; i < pts.Count; i++)
                        cl.Append(Line.CreateBound(Xyz(pts[i], zPlane), Xyz(pts[(i + 1) % pts.Count], zPlane)));
                    cl = OrientLoop(cl, true);
                    Floor fl = ThlFloorCompat.Create(doc, new List<CurveLoop> { cl }, ftId, level.Id);
                    if (fl == null) continue;
                    var hp = fl.get_Parameter(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM);
                    if (hp != null && !hp.IsReadOnly) hp.Set(zTop - zPlane);
                    SetGid(fl, gid);
                    made++;
                }
                catch (Exception ex)
                {
                    if (probs != null) probs.Add("标线：" + ex.Message);
                    RoadStore.Diag("标线楼板失败：" + ex.Message);
                }
            }
            return made;
        }

        /// <summary>标线中心线抽稀：去掉冗余共线点（容差 tol 米），不改变拐弯走向。</summary>
        public static List<V2> SimplifyLine(List<V2> pts, double tol)
        {
            var outp = new List<V2>();
            if (pts == null || pts.Count == 0) return outp;
            var src = new List<V2>();
            foreach (var p in pts)
                if (src.Count == 0 || Geo.Dist(src[src.Count - 1], p) > 1e-4) src.Add(p);
            if (src.Count <= 2) return src;
            outp.Add(src[0]);
            int i = 0;
            while (i < src.Count - 1)
            {
                int best = i + 1;
                for (int j = i + 2; j < src.Count; j++)
                {
                    V2 a = src[i], b = src[j];
                    V2 ab = b - a;
                    double len = Geo.Len(ab);
                    if (len < 1e-9) break;
                    bool ok = true;
                    for (int k = i + 1; k < j; k++)
                    {
                        V2 ap = src[k] - a;
                        double dev = Math.Abs(Geo.Cross(ab, ap)) / len;
                        double tt = Geo.Dot(ap, ab) / (len * len);
                        if (dev > tol || tt < -1e-9 || tt > 1.0 + 1e-9) { ok = false; break; }
                    }
                    if (!ok) break;
                    best = j;
                }
                i = best;
                if (Geo.Dist(outp[outp.Count - 1], src[i]) > 1e-9) outp.Add(src[i]);
            }
            return outp;
        }

        // ============================== 主流程：中心线模式 ==============================
        public static int BuildRoad(Document doc, RoadPlan plan, RoadParams p, Level level, string gid, out List<string> probs, bool includeMarks = true)
        {
            double z = level.Elevation + p.Elev * FT;
            double paveT = p.PaveT * FT;
            double curbH = p.CurbH * FT;
            double baseT = p.BaseT * FT;
            var mats = new Dictionary<string, ElementId>();
            int made = 0;
            var probsLocal = new List<string>();
            probs = probsLocal;
            var lay = plan.Layers;
            double zPlane = level.Elevation;

            // ① 车行道 = 楼板（顶面 z）
            var carProf = RegionProfiles(lay["carriage"], zPlane);
            made += CreateFloors(doc, level, "道路-车行道", p.PaveT,
                GetMaterial(doc, "pave", mats), carProf, z, gid, probsLocal);

            // ② 人行道 = 楼板带（walk 区域 − curb/车行道 区域；端头平齐；顶面 z + curbH）
            if (lay.ContainsKey("walk") && plan.Bands != null && plan.Bands.ContainsKey("walk"))
            {
                double walkThick = p.CurbH > 0 ? (p.CurbH + p.PaveT) : p.PaveT;
                double walkTop = z + (p.Curb ? curbH : 0.0);
                made += CreateFloors(doc, level, "道路-人行道", walkThick,
                    GetMaterial(doc, "walk", mats), RegionProfiles(plan.Bands["walk"], zPlane), walkTop, gid, probsLocal);
            }

            // ③ 垫层 = 楼板（最外区域，顶面 z - paveT）
            if (p.Base)
            {
                List<LoopPair> outer = lay.ContainsKey("walk") ? lay["walk"] : (lay.ContainsKey("curb") && p.Curb ? lay["curb"] : lay["carriage"]);
                var baseProf = RegionProfiles(outer, zPlane);
                made += CreateFloors(doc, level, "道路-垫层", p.BaseT,
                    GetMaterial(doc, "base", mats), baseProf, z - paveT, gid, probsLocal);
            }

            // ④ 路缘石 = 楼板带（端头平齐；顶面 z + curbH，厚 curbH）
            if (p.Curb && plan.Bands != null && plan.Bands.ContainsKey("curb"))
            {
                made += CreateFloors(doc, level, "道路-路缘石", p.CurbH,
                    GetMaterial(doc, "curb", mats), RegionProfiles(plan.Bands["curb"], zPlane), z + p.CurbH * FT, gid, probsLocal);
            }

            // ⑤ 标线 = 6mm 薄楼板（不再用墙）——默认由调用方单独事务创建
            if (includeMarks && p.Marks && plan.Marks != null && plan.Marks.Count > 0)
                made += AddMarkFloors(doc, level, plan.Marks, z, gid, mats, probsLocal);

            return made;
        }

        public static int DeleteGroup(Document doc, string gid)
        {
            var ids = new HashSet<ElementId>();
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>())
                if (GidOf(e) == gid) ids.Add(e.Id);
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(Floor)).Cast<Floor>())
                if (GidOf(e) == gid) ids.Add(e.Id);
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>())
                if (GidOf(e) == gid) ids.Add(e.Id);
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>())
                if (GidOf(e) == gid) ids.Add(e.Id);
            if (ids.Count > 0) doc.Delete(ids.ToList());
            return ids.Count;
        }

        public static int PlaceFamily(Document doc, FamilySymbol sym, Level level, List<Placed> pts, double z, string gid)
        {
            int ok = 0;
            if (sym == null) return 0;
            if (!sym.IsActive)
            {
                try { sym.Activate(); doc.Regenerate(); } catch { }
            }
            foreach (var item in pts)
            {
                try
                {
                    var fi = doc.Create.NewFamilyInstance(Xyz(item.Pt, z), sym, level, StructuralType.NonStructural);
                    var off = fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)
                              ?? fi.get_Parameter(BuiltInParameter.INSTANCE_ELEVATION_PARAM);
                    if (off != null && !off.IsReadOnly) off.Set(z - level.Elevation);
                    double ang = Math.Atan2(item.Face.Y, item.Face.X) - Math.PI / 2.0;
                    if (Math.Abs(ang) > 1e-6)
                    {
                        var axis = Line.CreateBound(Xyz(item.Pt, z), Xyz(item.Pt, z + 1));
                        ElementTransformUtils.RotateElement(doc, fi.Id, axis, ang);
                    }
                    SetGid(fi, gid);
                    ok++;
                }
                catch (Exception ex) { RoadStore.Diag("放族失败：" + ex.Message); }
            }
            return ok;
        }

        // ---------------- 闭合轮廓工具 ----------------
        /// <summary>CurveLoop 向外偏移 d 英尺（自动判断方向：外偏后周长变长）。</summary>
        public static CurveLoop OffsetLoop(CurveLoop loop, double d)
        {
            var a = CurveLoop.CreateViaOffset(loop, d, XYZ.BasisZ);
            var b = CurveLoop.CreateViaOffset(loop, -d, XYZ.BasisZ);
            return a.GetExactLength() >= b.GetExactLength() ? a : b;
        }

        /// <summary>inner 外偏 innerD~outerD 之间的环带实体（旧布尔辅助，保留）。</summary>
        public static Solid Ring(CurveLoop inner, double outerD, double innerD, double z0, double z1, ElementId mat)
        {
            CurveLoop o = outerD <= 0 ? inner : OffsetLoop(inner, outerD);
            Solid so = Extrude(new List<CurveLoop> { o }, z0, z1, mat);
            CurveLoop ci = innerD <= 0 ? inner : OffsetLoop(inner, innerD);
            Solid si = Extrude(new List<CurveLoop> { ci }, z0 - 0.01, z1 + 0.01, mat);
            return BooleanOperationsUtils.ExecuteBooleanOperation(so, si, BooleanOperationsType.Difference);
        }
    }
}
