using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.StructCheck;

namespace KaifaTools.Commands;

/// <summary>混凝土梁、柱、板的截面初估：跨高比、受弯受剪配筋、轴压比。</summary>
public class StructCheckCommand : KitCommand
{
    protected override string Title => "梁板柱截面初估";
    private const string Note = "只做单构件手算级别的初估，没有整体分析、地震组合、裂缝和挠度验算，不能作为设计依据，必须由注册结构工程师用计算软件复核。";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, Note, "梁：跨高比、纵筋、箍筋", "柱：受荷面积、轴压比、建议截面", "板：跨厚比、配筋"); if (m < 0) return; if (m == 0) Beam(c); else if (m == 1) Column(c); else Slab(c);
    }

    private static (double B, double H)? Section(FamilyInstance f)
    {
        double? b = K.LenMm(f, "b", "B", "宽度", "Width", "截面宽度", "梁宽", "柱宽"), h = K.LenMm(f, "h", "H", "高度", "Height", "截面高度", "梁高", "柱高", "d", "深度", "Depth"); if (b != null && h != null) return (b.Value, h.Value);
        double? d = K.LenMm(f, "直径", "Diameter", "D"); return d is null ? null : (d.Value * 0.886, d.Value * 0.886);      // 圆柱换算成等面积方柱
    }

    private void Beam(Ctx c)
    {
        var es = c.SelectedOrPick(e => e is FamilyInstance f && e.Is(BuiltInCategory.OST_StructuralFraming) && f.Location is LocationCurve, "梁").Cast<FamilyInstance>().ToList();
        var a = new Ask(Title, $"{es.Count} 根梁。线荷载按「面荷载 × 受荷宽度 + 梁自重 + 梁上墙重」算。\n" + Note, "struct-beam").Num("g", "楼面恒载 kN/m²（含板自重）", 5, 0, 50).Num("q", "楼面活载 kN/m²", 2.5, 0, 50, "按 GB 55001 / GB 50009 取").Num("w", "受荷宽度 mm", 3000, 0, 20000, "单向板传来的取两侧板跨各一半").Num("wall", "梁上墙重 kN/m", 0, 0, 100).Choice("s", "支座", new[] { "两端简支（qL²/8）", "连续梁或框架梁（按 qL²/10）", "悬挑（qL²/2）" }, 1).Choice("cg", "混凝土", RcMath.Grades, 2).Choice("fy", "纵筋", new[] { "HRB400（360）", "HRB500（435）" }).Num("as", "钢筋重心到边 mm", 45, 25, 120).Num("cov", "箍筋内净边距 mm（保护层 + 箍筋）", 30, 15, 80); if (!a.Show()) return;
        int g = a.I("cg"); double fy = a.I("fy") == 0 ? 360 : 435; var rows = new List<object[]>(); var ok = new List<Element>();
        foreach (var f in es)
        {
            if (Section(f) is not { } s) { rows.Add(new object[] { f.Id.V(), K.TypeName(f), "读不到截面宽高" }); ok.Add(f); continue; } double L = f.Num(BuiltInParameter.STRUCTURAL_FRAME_CUT_LENGTH, ((LocationCurve)f.Location).Curve.Length) * K.Mm, b = s.B, h = s.H, h0 = h - a.N("as");
            double gk = a.N("g") * a.N("w") / 1000 + 25 * b * h / 1e6 * 1.05 + a.N("wall"), qd = 1.3 * gk + 1.5 * a.N("q") * a.N("w") / 1000, k = new[] { 8.0, 10, 2 }[a.I("s")], M = qd * L * L / k, V = qd * L * (a.I("s") == 2 ? 1 : 0.5) * (a.I("s") == 1 ? 1.1 : 1);
            double ratio = L / h, lim = new[] { 12.0, 18, 6 }[a.I("s")]; var asv = RcMath.As(M, b, h0, g, fy); double min = RcMath.RhoMin(g, fy) * b * h, vs = RcMath.AsvS(V, b, h0, g, 360); var why = new List<string>(); if (ratio > lim) why.Add($"跨高比大于 {lim}"); if (asv is null) why.Add("超筋，要加大截面"); if (V > RcMath.VMax(b, h0, g)) why.Add("剪压比超限，要加大截面"); double need = Math.Max(asv ?? 0, min), rho = need / (b * h0) * 100; if (rho > 2) why.Add("配筋率超过 2%");
            rows.Add(new object[] { f.Id.V(), K.TypeName(f), $"{b:0}×{h:0}", Math.Round(L), Math.Round(ratio, 1), Math.Round(qd, 1), Math.Round(M / 1e6, 1), Math.Round(V / 1e3, 1), asv is null ? "" : Math.Round(need), asv is null ? "" : RcMath.Bars(need, b, a.N("cov")), vs <= 0 ? "按构造" : $"{vs:0.000}", why.Count == 0 ? "合适" : string.Join("；", why) }); ok.Add(f);
        }
        Sheet.View(Title, $"{rows.Count(r => (string)r[r.Length - 1] != "合适")} 根需要留意。跨中（悬挑为支座）按单筋截面算，支座负筋要另外算。\n" + Note, new[] { "构件 ID", "类型", "截面", "跨度 mm", "跨高比", "设计线荷载 kN/m", "弯矩 kN·m", "剪力 kN", "纵筋 mm²", "参考配筋", "箍筋 Asv/s", "判断" }, rows.Select(Pad(12)).ToList(), i => c.Select(new[] { ok[i].Id }));
    }

    private void Column(Ctx c)
    {
        var d = c.Doc; var es = c.SelectedOrPick(e => e is FamilyInstance && e.Is(BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns), "同一层的柱").Cast<FamilyInstance>().Where(f => f.Location is LocationPoint).ToList(); if (es.Count == 0) throw new KitException("没有选到竖直的柱。"); var pts = es.Select(f => ((LocationPoint)f.Location).Point).ToList();
        var a = new Ask(Title, $"{es.Count} 根柱。受荷面积按「离哪根柱近就算哪根」划分，请把同一层相邻的柱都选上，边柱以外不计。\n" + Note, "struct-col").Num("n", "柱以上的层数（含本层顶）", 6, 1, 100).Num("q", "每层设计荷载 kN/m²", 15, 1, 100, "框架 12–14，框剪、剪力墙 14–16，已含分项系数").Num("sp", "没有邻柱一侧按几 mm", 1000, 0, 10000, "边柱外侧的楼板宽度").Num("mu", "轴压比限值", 0.75, 0.3, 1.05, "GB 50011 表 6.3.6：框架一级 0.65、二级 0.75、三级 0.85、四级 0.90").Num("se", "地震和偏心放大系数", 1.1, 1, 1.6).Choice("cg", "混凝土", RcMath.Grades, 4); if (!a.Show()) return; int g = a.I("cg"); var area = Tributary(pts.Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList(), a.N("sp"));
        var rows = es.Select((f, i) => { var s = Section(f); double A = area[i] / 1e6, N = A * a.N("n") * a.N("q") * a.N("se"); if (s is not { } z) return new object[] { f.Id.V(), K.TypeName(f), "读不到截面", Math.Round(A, 1), Math.Round(N) }; double mu = RcMath.Mu(N * 1000, z.B * z.H, g), side = Math.Ceiling(Math.Sqrt(N * 1000 / (RcMath.Fc(g) * a.N("mu"))) / 50) * 50; return new object[] { f.Id.V(), K.TypeName(f), $"{z.B:0}×{z.H:0}", Math.Round(A, 1), Math.Round(N), Math.Round(mu, 2), a.N("mu"), $"{Math.Max(side, 300):0}×{Math.Max(side, 300):0}", mu <= a.N("mu") ? "合适" : "超限" }; }).ToList();
        Sheet.View(Title, $"{rows.Count(r => r.Length == 9 && (string)r[8] == "超限")} 根柱轴压比超限。\n" + Note, new[] { "构件 ID", "类型", "截面", "受荷面积 m²", "轴力 kN", "轴压比", "限值", "方柱建议", "判断" }, rows.Select(Pad(9)).ToList(), i => c.Select(new[] { es[i].Id }));
    }

    /// <summary>按最近柱划分的受荷面积 mm²，外侧多算 margin 宽。用 200 mm 左右的网格数。</summary>
    internal static double[] Tributary(IList<P2> p, double margin)
    {
        double x0 = p.Min(q => q.X) - margin, x1 = p.Max(q => q.X) + margin, y0 = p.Min(q => q.Y) - margin, y1 = p.Max(q => q.Y) + margin, st = Math.Max(100, Math.Sqrt(Math.Max((x1 - x0) * (y1 - y0), 1) / 40000)); var r = new double[p.Count]; int nx = Math.Max(1, (int)Math.Ceiling((x1 - x0) / st)), ny = Math.Max(1, (int)Math.Ceiling((y1 - y0) / st)); double dx = (x1 - x0) / nx, dy = (y1 - y0) / ny;
        for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) { var q = new P2(x0 + (i + 0.5) * dx, y0 + (j + 0.5) * dy); int b = 0; double bd = double.MaxValue; for (int k = 0; k < p.Count; k++) { double dd = (p[k].X - q.X) * (p[k].X - q.X) + (p[k].Y - q.Y) * (p[k].Y - q.Y); if (dd < bd) { bd = dd; b = k; } } r[b] += dx * dy; }
        return r;
    }

    private void Slab(Ctx c)
    {
        var es = c.SelectedOrPick(e => e is Floor, "楼板"); var a = new Ask(Title, $"{es.Count} 块楼板。跨度填短边净跨，按 1 m 宽板带算。\n" + Note, "struct-slab").Num("l", "短跨 mm", 3600, 300, 20000).Num("ll", "长跨 mm", 6000, 300, 50000).Num("g", "面层吊顶恒载 kN/m²", 1.5, 0, 30).Num("q", "活载 kN/m²", 2.5, 0, 50).Choice("s", "支座", new[] { "四边简支或单跨", "连续" }, 1).Choice("cg", "混凝土", RcMath.Grades, 2).Num("as", "钢筋重心到边 mm", 20, 10, 60); if (!a.Show()) return; int g = a.I("cg"); double L = a.N("l"), l2 = Math.Max(a.N("ll"), L); bool two = l2 / L <= 2; var rows = new List<object[]>();
        foreach (var e in es.Cast<Floor>())
        {
            double t = e.Num(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM) * K.Mm, h0 = t - a.N("as"), q = 1.3 * (a.N("g") + 25 * t / 1000) + 1.5 * a.N("q"), k4 = Math.Pow(l2 / L, 4), qx = two ? q * k4 / (1 + k4) : q, M = qx * L * L / (a.I("s") == 0 ? 8 : 11) / 1e6; if (h0 <= 0) continue; var s = RcMath.As(M * 1e6, 1000, h0, g, 360); double need = Math.Max(s ?? 0, Math.Max(0.0015, 0.45 * RcMath.Ft(g) / 360) * 1000 * t), lim = two ? 40 : 30; string bar = "放不下"; foreach (var (dia, sp) in new[] { (8, 200), (8, 150), (10, 200), (10, 150), (12, 200), (10, 100), (12, 150), (12, 100), (14, 100), (16, 100) }) if (Math.PI * dia * dia / 4 * 1000 / sp >= need) { bar = $"C{dia}@{sp}"; break; }
            rows.Add(new object[] { e.Id.V(), K.TypeName(e), Math.Round(t), Math.Round(L / t, 1), two ? "双向" : "单向", Math.Round(q, 2), Math.Round(M, 2), Math.Round(need), bar, s is null ? "超筋，要加厚" : L / t > lim ? $"跨厚比大于 {lim}" : t < 80 ? "小于 80 mm" : "合适" });
        }
        Sheet.View(Title, "短跨跨中配筋。双向板按两个方向挠度相等分配荷载，比查表偏保守。\n" + Note, new[] { "构件 ID", "类型", "板厚 mm", "跨厚比", "受力", "设计荷载 kN/m²", "弯矩 kN·m/m", "配筋 mm²/m", "参考配筋", "判断" }, rows);
    }
    private static Func<object[], object[]> Pad(int n) => r => r.Length >= n ? r : r.Concat(Enumerable.Repeat((object)"", n - r.Length - 1)).Concat(new object[] { r.Length > 2 && r[2] is string s && s.StartsWith("读不到", StringComparison.Ordinal) ? s : "" }).ToArray();
}
