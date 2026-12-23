using Autodesk.Revit.DB;
using KaifaTools.FormPanel;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>给墙、柱、梁、板的模板面配标准板，出规格清单，可生成板块。</summary>
public class FormPanelCommand : KitCommand
{
    protected override string Title => "模板配板"; private const string Tag = "THL配模";
    private sealed class F { public Element E = null!; public string Part = ""; public XYZ O = XYZ.Zero, U = XYZ.BasisX, V = XYZ.BasisZ, N = XYZ.BasisY; public List<PanelMath.Panel> P = new List<PanelMath.Panel>(); }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "每个面单独配板。和别的构件贴着的部分没有扣掉，阴角阳角件另计。", "给选中的墙、柱、梁、板配板", "删除生成过的板块"); if (m < 0) return; if (m == 1) { int k = 0; c.Tx(Title, () => k = K.DeleteMarked(d, Tag)); c.Done($"删了 {k} 个。"); return; }
        var es = c.SelectedOrPick(e => e is Floor || e is Wall { WallType: { Kind: WallKind.Basic } } || e.Is(BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming), "墙、柱、梁或楼板");
        var a = new Ask(Title, $"{es.Count} 个构件。先用标准尺寸拼，拼不满的列成非标板。", "form-panel").Choice("sys", "体系", new[] { "铝合金模板", "木胶合板（整张裁）", "自己填尺寸" }).Text("w", "标准宽 mm（选「自己填尺寸」时用）", "400 350 300 250 200 150 100").Text("h", "标准长 mm（选「自己填尺寸」时用）", "2700 1200 900 600 300").Bool("side", "墙、柱、梁的侧面", true).Bool("bot", "梁底、板底", true).Num("t", "模板厚 mm", 65, 5, 200).Bool("draw", "生成板块（常规模型）", true);
        double[] Wd() => PanelMath.Sizes(a.I("sys") switch { 0 => "400 350 300 250 200 150 100", 1 => "915 457", _ => a.S("w") }); double[] Ht() => PanelMath.Sizes(a.I("sys") switch { 0 => "2700 2400 1200 900 600 300", 1 => "1830 915", _ => a.S("h") }); a.Preview(_ => Demo(Wd(), Ht(), a.N("t"))); if (!a.Show()) return; var wide = Wd(); var tall = Ht(); var fs = new List<F>(); var bad = new List<string>();
        foreach (var e in es)
        {
            var pf = K.Solids(e, null, ViewDetailLevel.Coarse).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.Area > 0.2).ToList(); XYZ? dir = e is Wall w && w.Location is LocationCurve { Curve: Line wl } ? wl.Direction : e.Is(BuiltInCategory.OST_StructuralFraming) && e.Location is LocationCurve { Curve: Line bl } ? bl.Direction : null; if (e is Wall && dir is null) { bad.Add(K.Label(e) + "：弧形墙不支持"); continue; } bool any = false;
            foreach (var f in pf)
            {
                XYZ n = f.FaceNormal; bool down = n.Z < -0.99, side = Math.Abs(n.Z) < 0.05; if (down && (e is Wall || e.Is(BuiltInCategory.OST_StructuralColumns)) || !(down && a.B("bot") || side && a.B("side") && e is not Floor)) continue; if (dir != null && side && Math.Abs(n.DotProduct(dir)) > 0.5) continue;      // 端头不配
                XYZ u = down ? (dir ?? Long(f)) : n.CrossProduct(XYZ.BasisZ).Negate().Normalize(), v = down ? n.CrossProduct(u) : XYZ.BasisZ; XYZ o = f.Origin; var ls = f.EdgeLoops.Cast<EdgeArray>().Select(l => (IList<P2>)Geo.Clean(K.Points(K.Chains(l.Cast<Edge>().Select(x => x.AsCurve())).OrderByDescending(x => x.Count).First()).Select(p => new P2((p - o).DotProduct(u) * K.Mm, (p - o).DotProduct(v) * K.Mm)).ToList(), 1)).Where(l => l.Count > 2).OrderByDescending(l => Math.Abs(Geo.Area(l))).ToList(); if (ls.Count == 0) continue;
                // 梁侧、梁底长边水平放板，其余竖放
                bool lay = e.Is(BuiltInCategory.OST_StructuralFraming) || e is Floor; var t = lay ? PanelMath.Tile(ls.Select(l => (IList<P2>)l.Select(p => new P2(p.Y, p.X)).ToList()).ToList(), wide, tall) : PanelMath.Tile(ls, wide, tall); fs.Add(new F { E = e, Part = down ? "底面" : "侧面", O = o, U = lay ? v : u, V = lay ? u : v, N = n, P = t }); any = true;
            }
            if (!any) bad.Add(K.Label(e) + "：没有能配板的平面");
        }
        if (fs.Count == 0) throw new KitException("没有能配板的面。\n" + string.Join("\n", bad.Take(5))); var all = fs.SelectMany(f => f.P.Select(p => (F: f, P: p))).ToList(); double ar = all.Sum(x => x.P.W * x.P.H) / 1e6, st = all.Where(x => x.P.Std).Sum(x => x.P.W * x.P.H) / 1e6; string Kind(PanelMath.Panel p) => p.Cut ? "要裁或开口" : p.Std ? "标准板" : "非标板";
        var rows = all.GroupBy(x => (K: Kind(x.P), W: Math.Round(Math.Min(x.P.W, x.P.H)), H: Math.Round(Math.Max(x.P.W, x.P.H)))).OrderBy(g => g.Key.K == "标准板" ? 0 : g.Key.K == "非标板" ? 1 : 2).ThenByDescending(g => g.Key.W * g.Key.H).Select(g => new object[] { g.Key.K, $"{g.Key.W:0}×{g.Key.H:0}", g.Count(), Math.Round(g.Sum(x => x.P.W * x.P.H) / 1e6, 2) }).ToList();
        string s = $"{fs.Count} 个面，{all.Count} 块板，{ar:0.0} m²，标准板占 {st / ar * 100:0}%。" + (bad.Count > 0 ? "\n没处理：" + string.Join("；", bad.Take(3)) : ""); var heads = new[] { "种类", "规格 mm", "块数", "面积 m²" };
        if (a.B("draw")) { if (all.Count > 8000) throw new KitException($"有 {all.Count} 块板，太多了，请分批选。"); if (Sheet.Pick(Title, s, heads, rows, "生成板块") is null) return; c.Tx(Title, () => { var mt = new[] { BarRvt.Mat(d, "THL 标准板", Scene.Steel), BarRvt.Mat(d, "THL 非标板", Scene.Accent), BarRvt.Mat(d, "THL 要裁的板", 0xC0392B) }; foreach (var f in fs) { double t = K.Ft(a.N("t")); var gs = f.P.Select(p => { XYZ q = f.O + f.U * K.Ft(p.X + 1) + f.V * K.Ft(p.Y + 1); double w = K.Ft(Math.Max(3, p.W - 2)), h = K.Ft(Math.Max(3, p.H - 2)); return (GeometryObject)GeometryCreationUtilities.CreateExtrusionGeometry(new[] { K.Loop(new[] { q, q + f.U * w, q + f.U * w + f.V * h, q + f.V * h }) }, f.N, t, new SolidOptions(mt[p.Cut ? 2 : p.Std ? 0 : 1], ElementId.InvalidElementId)); }).ToList(); K.Shape(d, gs, "模板 " + f.Part, $"{Tag} {f.E.Id.V()} {f.Part}"); } }); }
        else Sheet.View(Title, s, heads, rows);
        if (c.SaveFile("Excel|*.xlsx", "模板配板清单.xlsx") is { } fn) Xlsx.Write(fn, ("规格汇总", heads, rows), ("逐面", new[] { "构件 ID", "构件", "部位", "种类", "规格 mm", "块数" }, fs.SelectMany(f => f.P.GroupBy(p => (Kind(p), $"{Math.Min(p.W, p.H):0}×{Math.Max(p.W, p.H):0}")).Select(g => new object[] { f.E.Id.V(), K.TypeName(f.E), f.Part, g.Key.Item1, g.Key.Item2, g.Count() }))));
    }
    private static XYZ Long(PlanarFace f) => f.EdgeLoops.Cast<EdgeArray>().SelectMany(l => l.Cast<Edge>()).Select(e => e.AsCurve()).OfType<Line>().OrderByDescending(l => l.Length).Select(l => l.Direction).FirstOrDefault() ?? XYZ.BasisX;
    private static Scene Demo(double[] w, double[] h, double t)
    { var s = new Scene(); var l = new List<IList<P2>> { new[] { new P2(0, 0), new P2(4300, 0), new P2(4300, 2900), new P2(0, 2900) }, new[] { new P2(1500, 900), new P2(3000, 900), new P2(3000, 2400), new P2(1500, 2400) } }; var ps = PanelMath.Tile(l, w, h); foreach (var p in ps) s.Box(p.Cut ? 0xC0392B : p.Std ? Scene.Steel : Scene.Accent, p.X + 4, 0, p.Y + 4, p.X + p.W - 4, t, p.Y + p.H - 4); s.Note = $"示意：4.3×2.9 m 带窗的墙面，{ps.Count} 块。蓝灰标准板，橙色非标，红色要裁。"; return s; }
}
