using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.ParkingGen;

namespace KaifaTools.Commands;

/// <summary>在一圈边界里自动排车位，避开柱和墙，编号，出数量。</summary>
public class ParkingGenCommand : KitCommand
{
    protected override string Title => "车位自动排布";
    private static readonly double[] Ang = { 90, 60, 45, 30, 0 };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not ViewPlan) throw new KitException("请先打开一个平面视图。"); var es = c.SelectedOrPick(e => e is CurveElement or Floor, "停车范围：一圈闭合线，或者一块楼板"); var lv = c.Level(); List<List<P2>> loops;
        if (es.OfType<Floor>().FirstOrDefault() is { } fl) { var face = K.Solids(fl).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(x => x.FaceNormal.Z > 0.9).OrderByDescending(x => x.Area).FirstOrDefault() ?? throw new KitException("这块楼板没有平的顶面。"); loops = face.GetEdgesAsCurveLoops().Select(l => l.SelectMany(q => q.Tessellate().Skip(1)).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList()).ToList(); }
        else loops = K.Chains(es.Select(e => K.CurveOf(e)!)).Select(K.Points).Where(p => p.Count > 3 && p[0].DistanceTo(p[p.Count - 1]) < K.Ft(5)).Select(p => p.Skip(1).Select(q => new P2(q.X * K.Mm, q.Y * K.Mm)).ToList()).ToList(); if (loops.Count == 0) throw new KitException("线没有围成一圈。"); loops = loops.OrderByDescending(l => Math.Abs(Geo.Area(l))).ToList(); var bound = Geo.Clean(loops[0], 1);
        var syms = c.Symbols(BuiltInCategory.OST_Parking); var a = new Ask(Title, $"范围 {Math.Abs(Geo.Area(bound)) / 1e6:0} m²。会试各条边的方向和不同的起点，取车位最多的排法。", "parking-gen").Choice("an", "停车角度", new[] { "90° 垂直", "60° 斜列", "45° 斜列", "30° 斜列", "0° 平行" }).Num("w", "车位宽 mm", 2400, 1800, 6000).Num("l", "车位长 mm", 5300, 2000, 20000).Num("ai", "车道宽 mm", 5500, 2500, 15000, "垂直停车一般 5500，斜列单行可以更小").Num("mg", "离边界 mm", 200, 0, 5000).Num("st", "试排步距 mm", 500, 50, 3000, "越小越细，也越慢").Bool("col", "避开柱和墙（含链接）", true).Num("gap", "离柱、墙 mm", 0, 0, 1000).Family(c, "out", "画成（详图线或车位族）", syms, new[] { BuiltInCategory.OST_Parking }, new[] { "详图线" }, 0, s => s.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased, "请选「基于标高」的停车场族。").Text("no", "编号前缀（留空不编号）", "").Num("n0", "起始编号", 1, 0, 100000);
        var ob = Obstacles(c, lv); IList<IList<P2>> Holes() => loops.Skip(1).Select(x => (IList<P2>)x).Concat(a.B("col") ? ob.Select(o => (IList<P2>)(a.N("gap") > 0 ? Geo.Offset(o, a.N("gap")) : o)) : Array.Empty<IList<P2>>()).Where(h => h.Any(p => Geo.Inside(p, bound)) || bound.Any(p => Geo.Inside(p, h)) || Near(h, bound)).ToList();
        ParkMath.Result Do() => ParkMath.Best(bound, Holes(), new ParkMath.Set { Angle = Ang[a.I("an")], W = a.N("w"), L = a.N("l"), Aisle = a.N("ai"), Margin = a.N("mg"), Step = Math.Max(a.N("st"), 50) });
        a.Preview(_ => { var r = Do(); var s = new Scene { View = "top" }; P2 o = Geo.Centroid(bound); s.Slab(0xE3E3E0, bound.Select(p => p - o).ToList(), -100, 0); foreach (var q in r.Cars.Take(1500)) { P2 m = Geo.Centroid(q); s.Slab(Scene.Glass, q.Select(p => m + (p - m) * 0.94 - o).ToList(), 0, 80); } foreach (var h in Holes().Take(400)) s.Slab(Scene.Concrete, h.Select(p => p - o).ToList(), 0, 1500); s.Note = $"{r.Cars.Count} 个车位，平均每个 {Math.Abs(Geo.Area(bound)) / 1e6 / Math.Max(1, r.Cars.Count):0.#} m²。没有留出入口和消防通道。"; return s; });
        if (!a.Show()) return; var res = Do(); if (res.Cars.Count == 0) throw new KitException("一个也排不下，把车位或车道改小试试。"); var cars = res.Cars.OrderByDescending(q => Math.Round(Geo.Centroid(q).Rot(-res.Turn).Y / 1000)).ThenBy(q => Geo.Centroid(q).Rot(-res.Turn).X).ToList(); double z = c.View.SketchPlane?.GetPlane().Origin.Z ?? lv.ProjectElevation; XYZ P(P2 p) => new XYZ(K.Ft(p.X), K.Ft(p.Y), z); int k = (int)a.N("n0"); string pre = a.S("no").Trim(); bool num = pre.Length > 0;
        c.Tx(Title, () =>
        {
            var tt = d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType); var done = new HashSet<string>(); FamilySymbol? sym = a.I("out") > 0 ? syms[a.I("out") - 1] : null; if (sym != null) K.Use(sym);
            foreach (var q in cars)
            {
                P2 m = Geo.Centroid(q), dir = (q[1] - q[0]).Unit(); if (Ang[a.I("an")] < 1) dir = new P2(-dir.Y, dir.X); string tag = num ? $"{pre}{k++:000}" : "";
                if (sym != null) { var fi = d.Create.NewFamilyInstance(P(m).At(lv.ProjectElevation), sym, lv, StructuralType.NonStructural); double ang = Math.Atan2(dir.Y, dir.X) - Math.PI / 2; if (Math.Abs(ang) > 1e-6) ElementTransformUtils.RotateElement(d, fi.Id, Line.CreateUnbound(P(m), XYZ.BasisZ), ang); d.Regenerate(); if (fi.get_BoundingBox(null) is { } bb) { var mid = (bb.Min + bb.Max) / 2; ElementTransformUtils.MoveElement(d, fi.Id, new XYZ(K.Ft(m.X) - mid.X, K.Ft(m.Y) - mid.Y, 0)); } if (num) fi.Set(BuiltInParameter.ALL_MODEL_MARK, tag); }
                else for (int i = 0; i < 4; i++) { P2 p = q[i], r = q[(i + 1) % 4]; string key = string.Join("|", new[] { p, r }.Select(v => $"{Math.Round(v.X / 5)},{Math.Round(v.Y / 5)}").OrderBy(v => v, StringComparer.Ordinal)); if (done.Add(key)) d.Create.NewDetailCurve(c.View, Line.CreateBound(P(p), P(r))); }
                if (num) TextNote.Create(d, c.View.Id, P(m), tag, new TextNoteOptions(tt) { HorizontalAlignment = HorizontalTextAlignment.Center });
            }
        });
        c.Done($"排了 {cars.Count} 个车位。出入口、消防通道、无障碍和充电车位的比例要自己核对。");
    }

    private static bool Near(IList<P2> h, IList<P2> b) => h.Any(p => Geo.Dist(p, b) < 1);
    private static List<List<P2>> Obstacles(Ctx c, Level lv)
    {
        var l = new List<List<P2>>(); double z = lv.ProjectElevation + K.Ft(1000); void One(Document d, Transform t) { foreach (var b in new[] { BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls }) foreach (var e in new FilteredElementCollector(d).OfCategory(b).WhereElementIsNotElementType()) { var bb = e.get_BoundingBox(null); if (bb is null || t.OfPoint(bb.Min).Z > z || t.OfPoint(bb.Max).Z < z) continue; foreach (var s in K.Solids(e, t)) { var f = s.Faces.Cast<Face>().OfType<PlanarFace>().Where(x => x.FaceNormal.Z < -0.9).OrderByDescending(x => x.Area).FirstOrDefault(); if (f != null) { var q = f.GetEdgesAsCurveLoops().Select(x => x.SelectMany(y => y.Tessellate().Skip(1)).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList()).OrderByDescending(x => Math.Abs(Geo.Area(x))).First(); if (Geo.Area(q) < 0) q.Reverse(); l.Add(Geo.Clean(q, 1)); } } } }
        One(c.Doc, Transform.Identity); foreach (var k in c.Links()) One(k.Doc, k.T); return l;
    }
}
