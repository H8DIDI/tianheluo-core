using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.BankBuild;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>沿线建多孔排管或品字形管束，可带混凝土包封和间隔支架位置。</summary>
public class BankBuildCommand : KitCommand
{
    protected override string Title => "多孔排管建模";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; var es = c.SelectedOrPick(e => e is CurveElement && K.CurveOf(e) is { IsBound: true }, "路径线（模型线、详图线）"); var chains = K.Chains(es.Select(e => K.CurveOf(e)!)); var ts = c.Types<ConduitType>().Cast<ElementType>().Concat(c.Types<PipeType>()).ToList(); if (ts.Count == 0) throw new KitException("项目里没有线管或管道类型。"); var sys = c.Types<PipingSystemType>().ToList(); var lv = c.Levels(); var mats = c.All<Material>().OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); int m0 = Math.Max(0, mats.FindIndex(x => x.Name.Contains("混凝土")));
        var a = new Ask(Title, $"{chains.Count} 条路径。路径线是管束的平面中线，圆弧按弦折成直段。", "bank-build").Choice("t", "管类型", ts.Select(t => (t is ConduitType ? "线管 " : "管道 ") + K.TypeName(t)).ToList()).Num("dn", "公称直径 mm", 150, 5).Choice("how", "排布", new[] { "行 × 列", "品字形（三根一组）" }).Num("rows", "行数（层数）", 2, 1, 20).Num("cols", "列数（品字形时是组数）", 3, 1, 30).Num("sx", "左右中心距 mm（品字形是管心距）", 200, 5).Num("sy", "上下中心距 mm（品字形是组心距）", 200, 5).Choice("z", "高程", new[] { "底排管中心按下面的标高", "用路径线自己的高度" }).Choice("lv", "标高", lv.Select(l => l.Name).ToList(), Math.Max(0, lv.FindIndex(l => l.Id == c.Level().Id))).Num("off", "底排管中心偏移 mm", -1000)
            .Bool("fit", "转角处加弯头", true).Bool("env", "做混凝土包封", true).Num("cov", "包封每边保护层 mm", 80, 0).Choice("mat", "包封材质", mats.Select(x => x.Name).ToList(), m0).Num("sp", "间隔支架间距 mm（0 表示不要，用薄板示意）", 0, 0).Preview(x => BankPreview.Make(x.I("how") == 0, x.N("dn"), (int)x.N("rows"), (int)x.N("cols"), x.N("sx"), x.N("sy"), x.B("env"), x.N("cov"), x.N("sp"))); if (!a.Show()) return;
        var t0 = ts[a.I("t")]; bool pipe = t0 is PipeType; if (pipe && sys.Count == 0) throw new KitException("项目里没有管道系统类型。"); double s0 = a.N("sx"); var pos = a.I("how") == 0 ? BankMath.Grid((int)a.N("rows"), (int)a.N("cols"), s0, a.N("sy")) : BankMath.Trefoil((int)a.N("cols"), s0, a.N("sy")); if (pos.Count * chains.Sum(x => x.Count) > 3000) throw new KitException("管段太多（超过 3000 段），请分开做。"); var L = lv[a.I("lv")]; int made = 0, noFit = 0; double tot = 0, vol = 0; string tag = "THL排管包封 " + DateTime.Now.ToString("MMddHHmmss"); int no = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(chains, _ => $"第 {++no} 条路径", ch =>
        {
            var p = new List<XYZ>(); foreach (var x in ch) { int n = x is Line ? 1 : x is Arc ar ? Math.Max(1, (int)Math.Ceiling(ar.Length / ar.Radius / (Math.PI / 8))) : 8; for (int i = p.Count == 0 ? 0 : 1; i <= n; i++) p.Add(x.Evaluate((double)i / n, true)); } if (a.I("z") == 0) p = p.Select(q => q.At(L.ProjectElevation + K.Ft(a.N("off")))).ToList(); var flat = p.Select(q => new P2(q.X, q.Y)).ToList(); for (int i = 1; i < flat.Count; i++) if ((flat[i] - flat[i - 1]).Len < K.Ft(10)) throw new KitException("路径里有竖直或过短的一段"); double od = a.N("dn");
            foreach (var o in pos)
            {
                var line = Shift(flat, K.Ft(o.X)); MEPCurve? prev = null; for (int i = 1; i < line.Count; i++)
                {
                    XYZ q0 = new XYZ(line[i - 1].X, line[i - 1].Y, p[i - 1].Z + K.Ft(o.Y)), q1 = new XYZ(line[i].X, line[i].Y, p[i].Z + K.Ft(o.Y)); MEPCurve m = pipe ? Pipe.Create(d, sys[0].Id, t0.Id, L.Id, q0, q1) : Conduit.Create(d, t0.Id, q0, q1, L.Id); m.Set(pipe ? BuiltInParameter.RBS_PIPE_DIAMETER_PARAM : BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, K.Ft(a.N("dn"))); made++; tot += q0.DistanceTo(q1) * 0.3048; if (prev is null) { d.Regenerate(); od = Mep.Size(m).W * K.Mm; }
                    if (prev != null && a.B("fit")) { d.Regenerate(); using var st = new SubTransaction(d); st.Start(); try { Mep.Join(Mep.Near(prev, q0), Mep.Near(m, q0)); st.Commit(); } catch (Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); noFit++; } } prev = m;
                }
            }
            if (od >= Math.Min(s0, a.I("how") == 0 && a.N("rows") > 1 ? a.N("sy") : s0)) throw new KitException($"管外径 {od:0} mm 比中心距还大，会互相压住"); var b = BankMath.Box(pos, od, a.N("cov")); List<P2> Rc(double e) => new List<P2> { new P2(K.Ft(b.L + e), K.Ft(b.B + e)), new P2(K.Ft(b.R - e), K.Ft(b.B + e)), new P2(K.Ft(b.R - e), K.Ft(b.T - e)), new P2(K.Ft(b.L + e), K.Ft(b.T - e)) }; double len = 0; for (int i = 1; i < p.Count; i++) len += p[i].DistanceTo(p[i - 1]) * 0.3048;
            if (a.B("env")) { double v = ((b.R - b.L) * (b.T - b.B) - pos.Count * Math.PI * od * od / 4) / 1e6 * len; vol += v; K.Shape(d, MeshBuilder.Sweep(p, new[] { Rc(0) }, false, mats.Count > 0 ? mats[a.I("mat")].Id : null), "排管包封", $"{tag}（{b.R - b.L:0}×{b.T - b.B:0}，长 {len:0.00} m，混凝土 {v:0.00} m³）", BuiltInCategory.OST_StructuralFoundation); }
            if (a.N("sp") > 0) { var g = new List<GeometryObject>(); double e = a.N("cov") * 0.5, half = K.Ft(25); for (int i = 1; i < p.Count; i++) { XYZ u = (p[i] - p[i - 1]).Normalize(); double l = p[i].DistanceTo(p[i - 1]); for (double t = Math.Min(K.Ft(a.N("sp")) / 2, l / 2); t < l; t += K.Ft(a.N("sp"))) if (t > half && t < l - half) { XYZ q = p[i - 1] + u * t; g.AddRange(MeshBuilder.Sweep(new[] { q - u * half, q + u * half }, new[] { Rc(e) })); } } if (g.Count > 0) K.Shape(d, g, "排管间隔支架", $"{tag} 支架（{g.Count} 处，间距 {a.N("sp"):0} mm）"); }
        }));
        c.Done($"建了 {r.Ok} 条排管，每条 {pos.Count} 孔，{made} 段管，单孔合计 {tot:0.0} m。" + (vol > 0 ? $"\n包封混凝土约 {vol:0.00} m³（已扣管孔）。" : "") + (noFit > 0 ? $"\n有 {noFit} 个转角的弯头没接上，请检查管件配置和弯曲半径。" : ""), r.Fail);
    }
    /// <summary>平面折线往走向右侧平移 x，保持竖向顶点一一对应（不去共线点）。</summary>
    private static List<P2> Shift(List<P2> l, double x) => l.Select((p, i) => { P2 a = i > 0 ? (l[i] - l[i - 1]).Unit() : (l[1] - l[0]).Unit(), b = i < l.Count - 1 ? (l[i + 1] - l[i]).Unit() : a, ra = a.Left * -1, rb = b.Left * -1; double k = 1 + ra.Dot(rb); if (k < 0.1) throw new KitException("路径里有接近掉头的急弯"); return p + (ra + rb) * (x / k); }).ToList();
}
