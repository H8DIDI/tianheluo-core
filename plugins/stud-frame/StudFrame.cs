using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.StudFrame;

namespace KaifaTools.Commands;

/// <summary>隔墙竖龙骨、天地龙骨、穿心龙骨和吊顶主次龙骨、吊杆，按间距布置成实体并出下料长度表。</summary>
public class StudFrameCommand : KitCommand
{
    protected override string Title => "龙骨布置";
    private const string Tag = "THL龙骨"; private Ctx _c = null!; private Document _d = null!;
    private sealed class Bar { public string Kind = ""; public string Size = ""; public double Len; public Solid S = null!; }

    internal override void Run(Ctx c) { _c = c; _d = c.Doc; int m = Menu.Show(Title, "给什么布龙骨？重复运行会先删掉上次给同一构件布的。", "隔墙（避开门窗洞口）", "吊顶（主龙骨、次龙骨、吊杆）", "删除选中墙、吊顶上的龙骨"); if (m == 0) Walls(); else if (m == 1) Ceil(); else if (m == 2) { var es = c.SelectedOrPick(e => e is Wall or Ceiling, "墙、吊顶"); int n = 0; c.Tx(Title, () => { foreach (var e in es) n += K.DeleteMarked(_d, Mark(e)); }); c.Done($"删了 {n} 组龙骨。"); } }
    private static readonly Clip[] Clips =
    {
        new Clip("隔墙布龙骨", "选直墙，填间距，门窗洞口自动避开。", (s, t) =>
        {
            s.Frame(Stage.Gray, 20, 18, 190, 90); s.Frame(Stage.Ink, 110, 56, 40, 52);
            float k = Stage.Ease(t, 0.35f, 0.8f);
            foreach (var x in new[] { 24, 52, 80, 106, 154, 180, 204 }) if (k > 0) s.Box(Stage.Blue, x, 108 - 90 * k, 4, 90 * k);
            if (k > 0.9f) s.Box(Stage.Blue, 110, 50, 40, 4);
            s.Text("下料长度表", 244, 62, Stage.Mute, 10); s.Done(t);
        }),
        new Clip("吊顶布龙骨", "选平吊顶，主龙骨、次龙骨、吊杆一次布好。", (s, t) =>
        {
            s.Frame(Stage.Ink, 40, 18, 200, 92);
            for (int i = 0; i < 6; i++) if (t > 0.2f + i * 0.06f) s.Box(Stage.Gray, 56 + i * 33, 20, 4, 88);
            for (int i = 0; i < 3; i++) if (t > 0.6f + i * 0.07f) s.Box(Stage.Blue, 42, 36 + i * 28, 196, 5);
            s.Done(t);
        }),
    };

    private static string Mark(Element e) => $"{Tag} {e.Id.V()}（";

    /// <summary>方盒：中心线 a→b，u 是截面宽方向。cu 为真时做成 U 形薄壁。</summary>
    private static Solid Box(XYZ a, XYZ b, XYZ u, double w, double h, double t, bool cu)
    {
        XYZ d = (b - a).Normalize(), v = d.CrossProduct(u).Normalize(); XYZ P(double x, double y) => a + u * x + v * y;
        var pts = cu && t * 2 < Math.Min(w, h) ? new[] { P(-w / 2, -h / 2), P(w / 2, -h / 2), P(w / 2, h / 2), P(w / 2 - t, h / 2), P(w / 2 - t, -h / 2 + t), P(-w / 2 + t, -h / 2 + t), P(-w / 2 + t, h / 2), P(-w / 2, h / 2) } : new[] { P(-w / 2, -h / 2), P(w / 2, -h / 2), P(w / 2, h / 2), P(-w / 2, h / 2) };
        return K.Prism(pts, d, a.DistanceTo(b));
    }

    private void Finish(List<(Element E, List<Bar> B)> got, List<string> fail)
    {
        _c.Tx(Title, () => { foreach (var g in got) { K.DeleteMarked(_d, Mark(g.E)); foreach (var k in g.B.GroupBy(b => b.Kind)) K.Shape(_d, k.Select(b => (GeometryObject)b.S).ToList(), k.Key, $"{Mark(g.E)}{k.Key} {k.Count()} 根）"); } });
        var rows = got.SelectMany(g => g.B).GroupBy(b => (b.Kind, b.Size, L: Math.Round(b.Len * K.Mm))).OrderBy(g => g.Key.Kind).ThenByDescending(g => g.Key.L).Select(g => new object[] { g.Key.Kind, g.Key.Size, g.Key.L, g.Count(), Math.Round(g.Key.L * g.Count() / 1000, 2) }).ToList();
        Sheet.View(Title, $"布了 {got.Count} 个构件、{got.Sum(g => g.B.Count)} 根，下面是下料长度表。" + (fail.Count > 0 ? "没做成：" + string.Join("；", fail.Take(5)) : "") + " 不满意可以 Ctrl+Z 撤销。", new[] { "名称", "规格 mm", "单根长 mm", "根数", "合计 m" }, rows);
    }

    private void Walls()
    {
        var ws = _c.SelectedOrPick(e => e is Wall w && w.WallType.Kind == WallKind.Basic && w.Location is LocationCurve { Curve: Line }, "直墙").Cast<Wall>().ToList();
        var a = new Ask(Title, $"{ws.Count} 道墙。龙骨布在墙厚中间，只按间距排，规格和间距要按你们的做法填。", "stud-frame-wall").Num("w", "竖龙骨宽（沿墙厚）mm", 75, 10).Num("f", "竖龙骨翼缘（沿墙长）mm", 45, 5).Num("t", "壁厚 mm", 0.6, 0.3).Num("s", "竖龙骨间距 mm", 400, 100).Num("th", "天地龙骨翼缘高 mm", 40, 5).Num("br", "穿心龙骨竖向间距 mm（0 表示不要）", 1200, 0).Bool("solid", "画成实心方料（木龙骨，或想让模型轻一些）", false).Preview(x => StudPreview.Wall(x.N("w"), x.N("f"), x.N("t"), x.N("s"), x.N("th"), x.N("br"), x.B("solid"))); a.OkText = "布置龙骨"; if (!a.Help(Clips).Show()) return;
        double W = K.Ft(a.N("w")), F = K.Ft(a.N("f")), T = K.Ft(a.N("t")), H = K.Ft(a.N("th")); bool cu = !a.B("solid"); var got = new List<(Element, List<Bar>)>(); var fail = new List<string>(); string z1 = $"{a.N("w"):0.#}×{a.N("f"):0.#}×{a.N("t"):0.##}", z2 = $"{a.N("w"):0.#}×{a.N("th"):0.#}×{a.N("t"):0.##}";
        foreach (var w in ws)
            try
            {
                if (W > w.Width + 1e-6) throw new KitException("龙骨比墙还宽"); var l = (Line)((LocationCurve)w.Location).Curve; XYZ u = l.Direction, n = w.Orientation; var bb = w.get_BoundingBox(null); double zb = bb.Min.Z, zt = bb.Max.Z, len = l.Length;
                double mid = 0; var side = HostObjectUtils.GetSideFaces(w, ShellLayerType.Exterior).Select(r => w.GetGeometryObjectFromReference(r) as PlanarFace).FirstOrDefault(f => f != null); if (side != null) mid = (side.Origin - l.GetEndPoint(0)).DotProduct(n) - w.Width / 2; XYZ o = l.GetEndPoint(0).At(0) + n * mid;
                var holes = new List<(double A, double B, double Z0, double Z1)>();
                foreach (var id in w.FindInserts(true, false, true, true))
                {
                    var e = _d.GetElement(id); if (e.get_BoundingBox(null) is not { } b) continue; double x0, x1, y0 = b.Min.Z, y1 = b.Max.Z;
                    if (e is FamilyInstance fi && fi.Location is LocationPoint p && K.LenMm(fi, "粗略宽度", "宽度", "Rough Width", "Width") is { } ow && K.LenMm(fi, "粗略高度", "高度", "Rough Height", "Height") is { } oh) { double c0 = (p.Point - o).DotProduct(u); x0 = c0 - K.Ft(ow) / 2; x1 = c0 + K.Ft(ow) / 2; y0 = ((Level)_d.GetElement(fi.LevelId)).ProjectElevation + fi.Num(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM); y1 = y0 + K.Ft(oh); }
                    else { var cs = new[] { b.Min, b.Max, new XYZ(b.Min.X, b.Max.Y, 0), new XYZ(b.Max.X, b.Min.Y, 0) }.Select(q => (q - o).DotProduct(u)).ToList(); x0 = cs.Min(); x1 = cs.Max(); }
                    if (x1 > 0 && x0 < len) holes.Add((x0, x1, Math.Max(y0, zb), Math.Min(y1, zt)));
                }
                var bars = new List<Bar>(); XYZ P(double x, double z) => o + u * x + XYZ.BasisZ * z; void Add(string k, string s, XYZ p, XYZ q, XYZ wd, double ww, double hh) { if (p.DistanceTo(q) > K.Ft(20)) bars.Add(new Bar { Kind = k, Size = s, Len = p.DistanceTo(q), S = Box(p, q, wd, ww, hh, T, cu) }); }
                foreach (var (p, q) in StudMath.Minus(0, len, holes.Where(h => h.Z0 < zb + 0.05).Select(h => (h.A, h.B)), K.Ft(50))) Add("地龙骨", z2, P(p, zb + H / 2), P(q, zb + H / 2), n, W, H);
                foreach (var (p, q) in StudMath.Minus(0, len, holes.Where(h => h.Z1 > zt - 0.05).Select(h => (h.A, h.B)), K.Ft(50))) Add("天龙骨", z2, P(p, zt - H / 2), P(q, zt - H / 2), n.Negate(), W, H);
                foreach (var (x, _) in StudMath.Studs(len, K.Ft(a.N("s")), F, holes.Select(h => (h.A, h.B)).ToList())) foreach (var (p, q) in StudMath.Minus(zb + T, zt - T, holes.Where(h => x > h.A && x < h.B).Select(h => (h.Z0, h.Z1)), K.Ft(50))) Add("竖龙骨", z1, P(x, p), P(x, q), n, W, F);
                foreach (var h in holes) foreach (double z in new[] { h.Z0 - H / 2, h.Z1 + H / 2 }) if (z > zb + H && z < zt - H) Add("洞口横龙骨", z2, P(Math.Max(0, h.A), z), P(Math.Min(len, h.B), z), n, W, H);
                if (a.N("br") > 0) for (double z = zb + K.Ft(a.N("br")); z < zt - K.Ft(200); z += K.Ft(a.N("br"))) foreach (var (p, q) in StudMath.Minus(0, len, holes.Where(h => z > h.Z0 && z < h.Z1).Select(h => (h.A, h.B)), K.Ft(50))) Add("穿心龙骨", "38×12", P(p, z), P(q, z), n, K.Ft(38), K.Ft(12));
                got.Add((w, bars));
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { fail.Add(K.Label(w) + " " + ex.Message.Split('\n')[0]); }
        if (got.Count == 0) throw new KitException("没有布成。\n" + string.Join("\n", fail.Take(5))); Finish(got, fail);
    }

    private void Ceil()
    {
        var cs = _c.SelectedOrPick(e => e is Ceiling, "吊顶"); var a = new Ask(Title, $"{cs.Count} 块吊顶。次龙骨贴在面板背面，主龙骨在次龙骨上面，和次龙骨垂直。只处理平吊顶。", "stud-frame-ceil").Num("s2", "次龙骨间距 mm", 400, 100).Num("w2", "次龙骨宽 mm", 50, 5).Num("h2", "次龙骨高 mm", 19, 5).Num("s1", "主龙骨间距 mm", 1000, 200).Num("w1", "主龙骨宽 mm", 15, 5).Num("h1", "主龙骨高 mm", 50, 5).Num("e1", "主龙骨离边 mm", 200, 0).Num("sr", "吊杆间距 mm（0 表示不要）", 1000, 0).Num("rod", "吊杆长 mm（到结构底，找不到板时用）", 500, 50).Num("dr", "吊杆直径 mm", 8, 4).Choice("dir", "次龙骨方向", new[] { "平行长边", "平行短边" }).Preview(x => StudPreview.Ceil(x.N("s2"), x.N("w2"), x.N("h2"), x.N("s1"), x.N("w1"), x.N("h1"), x.N("e1"), x.N("sr"), x.N("rod"), x.N("dr"), x.I("dir") == 0)); a.OkText = "布置龙骨"; if (!a.Help(Clips).Show()) return;
        var got = new List<(Element, List<Bar>)>(); var fail = new List<string>(); var slabs = _c.Cat(BuiltInCategory.OST_Floors).Select(e => (B: e.get_BoundingBox(null), E: e)).Where(x => x.B != null).ToList();
        foreach (var c in cs)
            try
            {
                var top = K.Solids(c).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.FaceNormal.Z > 0.9999).OrderByDescending(f => f.Area).FirstOrDefault() ?? throw new KitException("不是平吊顶，或者是没有厚度的基本吊顶"); double z = top.Origin.Z;
                var loops = top.GetEdgesAsCurveLoops().Select(l => Geo.Clean(K.Points(l).Select(p => new P2(p.X, p.Y)).ToList(), K.Ft(1))).ToList(); var outer = loops.OrderByDescending(l => Math.Abs(Geo.Area(l))).First(); int li = Enumerable.Range(0, outer.Count).OrderByDescending(i => (outer[(i + 1) % outer.Count] - outer[i]).Len).First(); P2 u = (outer[(li + 1) % outer.Count] - outer[li]).Unit(); if (a.I("dir") == 1) u = u.Left; P2 v = u.Left;
                var bars = new List<Bar>(); XYZ X(P2 p, double zz) => new XYZ(p.X, p.Y, zz);
                List<(P2, P2)> Cut(P2 d, P2 n, double s)      // 直线 {p·n = s} 落在轮廓里的段
                {
                    var t = new List<double>(); foreach (var l in loops) for (int i = 0; i < l.Count; i++) { P2 p = l[i], q = l[(i + 1) % l.Count]; double a0 = p.Dot(n) - s, b0 = q.Dot(n) - s; if (a0 < 0 != b0 < 0) t.Add((p + (q - p) * (a0 / (a0 - b0))).Dot(d)); } t.Sort(); var r = new List<(P2, P2)>(); for (int i = 0; i + 1 < t.Count; i += 2) if (t[i + 1] - t[i] > K.Ft(100)) r.Add((n * s + d * t[i], n * s + d * t[i + 1])); return r;
                }
                double w2 = K.Ft(a.N("w2")), h2 = K.Ft(a.N("h2")), w1 = K.Ft(a.N("w1")), h1 = K.Ft(a.N("h1")), v0 = outer.Min(p => p.Dot(v)), v1 = outer.Max(p => p.Dot(v)), u0 = outer.Min(p => p.Dot(u)), u1 = outer.Max(p => p.Dot(u));
                for (double s = v0 + w2 / 2 + 1e-4; s < v1 - w2 / 2; s += K.Ft(a.N("s2"))) foreach (var (p, q) in Cut(u, v, s)) bars.Add(new Bar { Kind = "次龙骨", Size = $"{a.N("w2"):0.#}×{a.N("h2"):0.#}", Len = (q - p).Len, S = Box(X(p, z + h2 / 2), X(q, z + h2 / 2), X(v, 0), w2, h2, 0, false) });
                double roof = slabs.Where(x => x.B.Min.Z > z + 0.1 && x.B.Min.X < X(Geo.Centroid(outer), 0).X && x.B.Max.X > X(Geo.Centroid(outer), 0).X && x.B.Min.Y < Geo.Centroid(outer).Y && x.B.Max.Y > Geo.Centroid(outer).Y).Select(x => x.B.Min.Z).DefaultIfEmpty(double.NaN).Min();
                foreach (double s in Geo.Divide(u0 + K.Ft(a.N("e1")), Math.Max(u0 + K.Ft(a.N("e1")) + 0.01, u1 - K.Ft(a.N("e1"))), K.Ft(a.N("s1")))) foreach (var (p, q) in Cut(v, u, s))
                {
                    double zc = z + h2 + h1 / 2; bars.Add(new Bar { Kind = "主龙骨", Size = $"{a.N("w1"):0.#}×{a.N("h1"):0.#}", Len = (q - p).Len, S = Box(X(p, zc), X(q, zc), X(u, 0), w1, h1, 0, false) }); if (a.N("sr") <= 0) continue; double zt = z + h2 + h1, L = double.IsNaN(roof) || roof - zt < K.Ft(20) ? K.Ft(a.N("rod")) : roof - zt, m = Math.Min(K.Ft(a.N("e1")), (q - p).Len / 3), dr = K.Ft(a.N("dr"));
                    foreach (double k in Geo.Divide(m, (q - p).Len - m, K.Ft(a.N("sr")))) { P2 g = p + (q - p).Unit() * k; bars.Add(new Bar { Kind = "吊杆", Size = $"φ{a.N("dr"):0.#}", Len = L, S = Rod(X(g, zt), dr / 2, L) }); }
                }
                got.Add((c, bars));
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { fail.Add(K.Label(c) + " " + ex.Message.Split('\n')[0]); }
        if (got.Count == 0) throw new KitException("没有布成。\n" + string.Join("\n", fail.Take(5))); Finish(got, fail);
    }
    private static Solid Rod(XYZ p, double r, double len) { var l = new CurveLoop(); l.Append(Arc.Create(p, r, 0, Math.PI, XYZ.BasisX, XYZ.BasisY)); l.Append(Arc.Create(p, r, Math.PI, Math.PI * 2, XYZ.BasisX, XYZ.BasisY)); return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { l }, XYZ.BasisZ, len); }
}
