using Autodesk.Revit.DB;
using KaifaTools.FormShore;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>给选中的楼板、梁搭满堂支架，验算面板、木方、立杆，出材料量。</summary>
public class FormShoreCommand : KitCommand
{
    protected override string Title => "模板支架"; private const string Tag = "THL支架";
    private const string Note = "验算是按 JGJ 162 和 JGJ 130 的手算，没有算整体抗倾覆和楼面承载力。支模高度 5 m、跨度 10 m、荷载 10 kN/m² 及以上属于危大工程，专项方案要由专业人员编制和审核。";
    private static int Col(string k) => k switch { "托梁" => Scene.Wood, "剪刀撑" => 0xC0392B, "水平杆" => Scene.Rebar2, _ => Scene.Steel };
    private sealed class Zone { public Element E = null!; public List<IList<P2>> L = new List<IList<P2>>(); public double T, Z1, Z0; public P2 Dir; public bool Beam; }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, Note, "给选中的楼板或梁搭支架", "删除生成过的支架"); if (m < 0) return; if (m == 1) { int k = 0; c.Tx(Title, () => k = K.DeleteMarked(d, Tag)); c.Done($"删了 {k} 个。"); return; }
        var es = c.SelectedOrPick(e => e is Floor || e.Is(BuiltInCategory.OST_StructuralFraming) && e.Location is LocationCurve { Curve: Line }, "楼板或直梁"); var bad = new List<string>(); var floors = c.Cat(BuiltInCategory.OST_Floors).Concat(c.Cat(BuiltInCategory.OST_StructuralFoundation)).Select(f => (f.Id, B: f.get_BoundingBox(null))).Where(x => x.B != null).ToList(); var zs = new List<Zone>();
        foreach (var e in es)
        {
            var z = new Zone { E = e, Beam = e is not Floor }; var so = K.Solids(e, null, ViewDetailLevel.Coarse); if (so.Count == 0) { bad.Add(K.Label(e) + "：没有实体"); continue; }
            var low = so.SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.FaceNormal.Z < -0.99).OrderByDescending(f => f.Area).FirstOrDefault(); if (low is null) { bad.Add(K.Label(e) + "：底面不是水平面"); continue; } z.Z1 = low.Origin.Z * K.Mm;
            foreach (var lp in low.EdgeLoops.Cast<EdgeArray>()) { var pts = K.Points(K.Chains(lp.Cast<Edge>().Select(x => x.AsCurve())).OrderByDescending(x => x.Sum(q => q.Length)).First()); z.L.Add(Geo.Clean(pts.Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList(), 1)); } z.L = z.L.OrderByDescending(l => Math.Abs(Geo.Area(l))).ToList();
            if (z.Beam) { z.Dir = new P2(((Line)((LocationCurve)e.Location).Curve).Direction.X, ((Line)((LocationCurve)e.Location).Curve).Direction.Y); z.T = so.Max(s => { var b = s.GetBoundingBox(); return b.Transform.OfPoint(b.Max).Z; }) * K.Mm - z.Z1; z.L = new List<IList<P2>> { Grow(z.L[0], z.Dir) }; } else { var q = z.L[0]; int k = Enumerable.Range(0, q.Count).OrderByDescending(i => (q[(i + 1) % q.Count] - q[i]).Len).First(); z.Dir = q[(k + 1) % q.Count] - q[k]; z.T = e.Num(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM, 0.4) * K.Mm; }
            P2 cen = Geo.Centroid(z.L[0]); double cx = cen.X / K.Mm, cy = cen.Y / K.Mm, zt = z.Z1 / K.Mm; z.Z0 = floors.Where(f => f.Id != e.Id && f.B!.Max.Z < zt - 1.5 && f.B.Min.X < cx && f.B.Max.X > cx && f.B.Min.Y < cy && f.B.Max.Y > cy).Select(f => f.B!.Max.Z * K.Mm).DefaultIfEmpty(double.NaN).Max(); if (double.IsNaN(z.Z0)) z.Z0 = (c.Levels().Where(l => l.ProjectElevation < zt - 1.5).Select(l => (double?)l.ProjectElevation).Max() ?? zt - K.Ft(3000)) * K.Mm; zs.Add(z);
        }
        if (zs.Count == 0) throw new KitException("没有能搭支架的构件。\n" + string.Join("\n", bad.Take(5)));
        var a = new Ask(Title, $"{zs.Count} 个构件，支架底取下面一层楼板顶面，没有楼板时取下面的标高。\n" + Note, "form-shore").Num("la", "板下立杆纵距 mm", 900, 300, 1500).Num("lb", "板下立杆横距 mm", 900, 300, 1500).Num("bla", "梁下立杆沿梁方向间距 mm", 600, 200, 1200).Num("blb", "梁下立杆横向间距 mm", 450, 200, 1200).Num("st", "步距 mm", 1500, 600, 1800).Num("arm", "立杆伸出顶层水平杆 mm", 300, 0, 650, "JGJ 130 不应超过 500，盘扣架 650").Num("edge", "边立杆离板边 mm", 250, 0, 600).Num("dia", "立杆外径 mm", 48.3, 30, 100).Num("t", "立杆壁厚 mm", 3.6, 2, 8).Num("q", "施工活荷载 kN/m²", 2.5, 1, 10).Num("ply", "面板厚 mm", 15, 9, 30).Num("js", "木方间距 mm", 200, 50, 500).Num("jb", "木方宽 mm", 50, 30, 200).Num("jh", "木方高 mm", 90, 40, 200);
        ShoreMath.Set S(Zone z) => new ShoreMath.Set { La = a.N(z.Beam ? "bla" : "la"), Lb = a.N(z.Beam ? "blb" : "lb"), H = a.N("st"), Arm = a.N("arm"), Joist = a.N("js"), Dia = a.N("dia"), Thick = a.N("t"), Edge = z.Beam ? 100 : a.N("edge") };
        a.Preview(_ => { var z = zs[0]; return ShoreMath.Make(z.L, z.Z0, z.Z1, S(z), z.Dir).Show(Col, $"预览第一个构件，支架高 {(z.Z1 - z.Z0) / 1000:0.00} m。"); }); if (!a.Show()) return;
        var all = new List<(Zone Z, BarList L)>(); foreach (var z in zs) try { all.Add((z, ShoreMath.Make(z.L, z.Z0, z.Z1, S(z), z.Dir))); } catch (KitException ex) { bad.Add(K.Label(z.E) + "：" + ex.Message); } if (all.Count == 0) throw new KitException("都没排成。\n" + string.Join("\n", bad.Take(5))); if (all.Sum(x => x.L.Count) > 25000) throw new KitException("杆件太多，请分批选。");
        double A = Math.PI * (Math.Pow(a.N("dia"), 2) - Math.Pow(a.N("dia") - 2 * a.N("t"), 2)) / 4, kg = A * 7.85e-3; int ng = 0; var rows = all.Select(x => { var s = S(x.Z); double hh = (x.Z.Z1 - x.Z.Z0) / 1000; var ck = ShoreMath.Check(s, x.Z.T, a.N("q"), a.N("ply"), a.N("jb"), a.N("jh"), hh, s.La, s.Lb); var no = ck.Where(y => y.Value > y.Limit).ToList(); if (no.Count > 0) ng++; double load = 1.3 * (25.1 * x.Z.T / 1000 + 0.3) + 1.5 * a.N("q"); return new object[] { x.Z.E.Id.V(), x.Z.Beam ? "梁" : "板", x.Z.E.Name, Math.Round(x.Z.T), Math.Round(hh, 2), x.L.Count(b => b.Kind == "立杆"), Math.Round(x.L.Where(b => b.H <= 0).Sum(b => b.Len) / 1000, 1), Math.Round(ck.First(y => y.Item == "立杆轴力").Value, 2), no.Count == 0 ? "满足" : string.Join("；", no.Select(y => $"{y.Item} {y.Value:0.##} 超过 {y.Limit:0.##}")), hh >= 8 || load >= 15 ? "超过一定规模的危大工程" : hh >= 5 || load >= 10 ? "危大工程" : "" }; }).ToList();
        double len = all.Sum(x => x.L.Where(b => b.H <= 0).Sum(b => b.Len)) / 1000; if (Sheet.Pick(Title, (ng == 0 ? "验算都满足。" : $"{ng} 个构件有不满足的项，建议调小间距。") + $"钢管约 {len:0} m，{len * kg / 1000:0.00} t。" + (bad.Count > 0 ? "\n没排成：" + string.Join("；", bad.Take(3)) : "") + "\n" + Note, new[] { "构件 ID", "种类", "类型", "厚或高 mm", "支架高 m", "立杆数", "钢管 m", "立杆轴力 kN", "验算", "规模提示" }, rows, "生成") is { } pick)
        { c.Tx(Title, () => { string t = Tag + DateTime.Now.ToString("HHmmss"); foreach (int i in pick) BarRvt.Build(d, all[i].L, "支架", t + "-" + all[i].Z.E.Id.V(), BuiltInCategory.OST_GenericModel, Col); }); c.Done($"给 {pick.Count} 个构件搭了支架。梁和板的支架各排各的，交接处的重叠请人工调整。", bad); }
    }

    /// <summary>梁底加宽 300，立杆落在梁两侧。</summary>
    private static List<P2> Grow(IList<P2> q, P2 dir) { P2 u = dir.Unit(), v = u.Left, o = Geo.Centroid(q); double x0 = q.Min(p => (p - o).Dot(u)), x1 = q.Max(p => (p - o).Dot(u)), y0 = q.Min(p => (p - o).Dot(v)) - 400, y1 = q.Max(p => (p - o).Dot(v)) + 400; return new List<P2> { o + u * x0 + v * y0, o + u * x1 + v * y0, o + u * x1 + v * y1, o + u * x0 + v * y1 }; }
}
