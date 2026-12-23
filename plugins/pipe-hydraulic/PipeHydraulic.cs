using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;
using KaifaTools.PipeHydraulic;

namespace KaifaTools.Commands;

/// <summary>从起点管往末端累加当量，算每段给水、排水、燃气管的流量、流速、阻力，并给出建议管径。</summary>
public class PipeHydraulicCommand : KitCommand
{
    protected override string Title => "水管燃气管水力计算";
    private const string Supply = "洗脸盆|洗手盆|面盆 = 0.75 0.15\n坐便|蹲便|大便器|马桶 = 0.5 0.1\n小便 = 0.5 0.1\n淋浴 = 0.75 0.15\n浴盆|浴缸 = 1.2 0.24\n洗涤|水槽|菜盆|拖布 = 1.0 0.2\n洗衣机 = 1.0 0.2";
    private const string Waste = "洗脸盆|面盆 = 0.75 0.25\n洗手盆 = 0.3 0.1\n坐便|蹲便|大便器|马桶 = 4.5 1.5\n小便 = 0.3 0.1\n淋浴 = 0.45 0.15\n浴盆|浴缸 = 3.0 1.0\n洗涤|水槽|菜盆|拖布 = 1.0 0.33\n洗衣机 = 1.5 0.5";
    private const string Note = "结果只供初步设计参考，正式图纸要由给排水或燃气专业复核。";
    private sealed class Seg { public Pipe P = null!; public NetTree.Node N = null!; public double Units, Q, V, I, L, Dn, Di, Best; public bool Ok; }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "选离水源（或排出口、燃气表）最近的那根管当起点，插件沿连接关系找到全部末端，逐段累加当量。\n" + Note, "生活给水：设计秒流量、流速、水头损失", "生活排水：横管充满度和流速、立管流量", "低压燃气：小时流量和压力损失"); if (m < 0) return;
        bool End(Element e) => e is FamilyInstance && !Mep.Fitting(e) && !Mep.Accessory(e) && !e.Is(BuiltInCategory.OST_MechanicalEquipment) || m == 2 && e.Is(BuiltInCategory.OST_MechanicalEquipment);
        var root = (Pipe)c.PickOne(e => e is Pipe, m == 1 ? "点选排出管（离室外最近的那根）" : "点选起点管（离源头最近的那根）"); var t = NetTree.Build(root, End);
        var ends = t.Nodes.Where(n => End(n.E)).ToList(); if (ends.Count == 0) throw new KitException("从这根管出发没有找到用水或用气的末端。请检查管线是不是真的接上了（可用「机电连续性检查」）。");
        var names = ends.Select(n => K.TypeName(n.E)).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList(); string intro = $"找到 {ends.Count} 个末端、{t.Nodes.Count(n => n.E is Pipe)} 段管：" + string.Join("、", names.Take(6)) + (names.Count > 6 ? "…" : "") + (t.Loops > 0 ? $"\n管网里有 {t.Loops} 处环路，按断开成枝状计算，环状管网的结果不准。" : "") + "\n" + Note;
        var a = new Ask(Title, intro, "pipe-hydraulic-" + m);
        if (m == 0) a.Choice("way", "建筑类型", new[] { "住宅（概率法）", "公共建筑（α·√Ng）" }).Num("u0", "住宅：平均出流概率 U0 %", 2.5, 1, 8, "按 GB 50015-2019 式 3.7.5-1 由定额、人数、小时变化系数算出").Num("al", "公共建筑：系数 α", 1.5, 0.5, 5, "幼儿园 1.2，办公、商场 1.5，学校 1.8，医院 2.0，宾馆 2.5，会展、公厕 3.0").Num("ch", "海澄-威廉系数 Ch", 140, 60, 160, "塑料、内衬塑管 140，铜、不锈钢 130，衬水泥铸铁 130，普通钢管、铸铁 100").Num("k", "局部损失按沿程的 %", 25, 0, 100).Memo("tb", "器具表：关键字 = 当量 额定流量 L/s", Supply, 7);
        else if (m == 1) a.Num("al", "系数 α", 1.5, 1, 3, "住宅、宿舍、宾馆、医院等 1.5；公共盥洗室和厕所 2.0–2.5").Num("n", "粗糙系数 n", 0.009, 0.005, 0.03, "塑料管 0.009，铸铁 0.013，混凝土 0.013–0.014").Num("h", "最大充满度 h/D", 0.5, 0.1, 1).Num("mins", "最小坡度（模型里更平时按它算）", 0.004, 0.0005, 0.1).Memo("tb", "器具表：关键字 = 当量 排水流量 L/s", Waste, 8);
        else a.Num("def", "表里没写到的器具流量 m³/h", 0.7, 0).Num("k0", "同时工作系数 k", 1, 0.01, 1, "整个管网用一个数；户数多时按 GB 50028 附录 F 取").Num("rho", "燃气密度 kg/m³", 0.75, 0.1, 3).Num("nu", "运动粘度 ×10⁻⁶ m²/s", 14.3, 1, 60).Num("ks", "管壁粗糙度 mm", 0.2, 0.001, 1, "钢管 0.2，聚乙烯管 0.01").Num("tc", "设计温度 ℃", 15, -20, 50).Num("lim", "允许总压降 Pa", 200, 10).Num("k", "局部阻力按沿程的 %", 10, 0, 100).Memo("tb", "器具表：关键字 = 流量 m³/h", "双眼灶|燃气灶 = 0.7\n热水器 = 1.7\n壁挂炉 = 2.5", 4);
        if (!a.Show()) return;
        var tb = PipeMath.Table(a.Lines("tb"), m == 2 ? 1 : 2); var miss = new HashSet<string>();
        double[] Val(Element e) { if (!End(e)) return new double[2]; string n = K.TypeName(e); var v = PipeMath.Find(tb, n); if (v is null) { miss.Add(n); return m == 2 ? new[] { a.N("def"), 0 } : new double[2]; } return v.Length == 2 ? v : new[] { v[0], 0 }; }
        var un = t.Sum(e => Val(e)[0]); var sum = t.Sum(e => Val(e)[1]); var one = new Dictionary<NetTree.Node, double>(); foreach (var n in Enumerable.Reverse(t.Nodes)) one[n] = Math.Max(Val(n.E)[1], n.Down.Select(d => one[d]).DefaultIfEmpty(0).Max());
        var sizes = new Dictionary<long, List<(double Dn, double Di)>>(); var segs = new List<Seg>();
        foreach (var n in t.Nodes) if (n.E is Pipe p)
            {
                var s = new Seg { P = p, N = n, Units = un[n], L = p.Num(BuiltInParameter.CURVE_ELEM_LENGTH) * U.M, Dn = p.Diameter * K.Mm, Di = p.Num(BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM, p.Diameter) * K.Mm };
                s.Q = m == 0 ? a.I("way") == 0 ? PipeMath.Home(s.Units, a.N("u0")) : PipeMath.Public(s.Units, a.N("al"), one[n]) : m == 1 ? PipeMath.Drain(s.Units, a.N("al"), one[n], sum[n]) : s.Units * a.N("k0");
                var list = Sizes(p, sizes); if (list.Count == 0) list = new List<(double, double)> { (s.Dn, s.Di) }; bool flat = Math.Abs(Mep.Ln(p).Direction.Z) < 0.7; double slope = m == 1 ? Math.Max(a.N("mins"), Slope(p)) : 0;
                if (m == 0) { s.V = PipeMath.V(s.Q, s.Di); s.I = PipeMath.Hazen(s.Q, s.Di, a.N("ch")); s.Ok = s.V <= PipeMath.VMax(s.Dn) + 1e-6; s.Best = PipeMath.Pick(list, z => PipeMath.V(s.Q, z.Di) <= PipeMath.VMax(z.Dn)).Size.Dn; }
                else if (m == 1) { var (cap, v) = PipeMath.Manning(s.Di, a.N("h"), slope, a.N("n")); s.V = flat ? v : PipeMath.V(s.Q, s.Di); s.I = flat ? slope : 0; double min = one[n] >= 1.4 ? 100 : 50; s.Ok = !flat || s.Q <= cap && s.Dn >= min; s.Best = flat ? PipeMath.Pick(list, z => z.Dn >= min && PipeMath.Manning(z.Di, a.N("h"), slope, a.N("n")).Q >= s.Q).Size.Dn : s.Dn; }
                else { s.V = PipeMath.V(s.Q / 3.6, s.Di); s.I = PipeMath.Gas(s.Q, s.Di, a.N("rho"), a.N("nu") * 1e-6, a.N("ks"), a.N("tc")); s.Best = s.Dn; }
                segs.Add(s);
            }
        var by = segs.ToDictionary(s => s.N); double kk = m == 1 ? 0 : 1 + a.N("k") / 100; double Loss(NetTree.Node n) => by.TryGetValue(n, out var s) ? s.I * s.L * kk : 0; var w = m == 1 ? null : t.Worst(Loss, End);
        if (m == 2 && w is { } g) { double len = NetTree.Path(g.End).Where(by.ContainsKey).Sum(n => by[n].L); foreach (var s in segs) { double lim = a.N("lim") / Math.Max(len * kk, 0.1); s.Ok = s.I <= lim * 1.0001; s.Best = PipeMath.Pick(Sizes(s.P, sizes), z => PipeMath.Gas(s.Q, z.Di, a.N("rho"), a.N("nu") * 1e-6, a.N("ks"), a.N("tc")) <= lim).Size.Dn; } }
        var heads = new[] { "构件 ID", "系统", "公称直径", "内径 mm", "长度 m", m == 2 ? "流量合计 m³/h" : "当量", m == 2 ? "计算流量 m³/h" : "流量 L/s", "流速 m/s", m == 0 ? "单位阻力 kPa/m" : m == 1 ? "计算坡度" : "单位阻力 Pa/m", "判断", "建议管径" };
        object[] Row(Seg s) => new object[] { s.P.Id.V(), Mep.SystemName(s.P), Math.Round(s.Dn), Math.Round(s.Di, 1), Math.Round(s.L, 2), Math.Round(s.Units, 2), Math.Round(s.Q, 3), Math.Round(s.V, 2), Math.Round(s.I, 4), s.Units <= 0 ? "没有末端" : s.Ok ? "合适" : "偏小", s.Units <= 0 ? "" : Math.Round(s.Best) };
        var sb = new StringBuilder(); if (w is { } ww) sb.Append(m == 0 ? $"最不利末端是 {K.Label(ww.End.E)}，从起点到它的水头损失约 {ww.Loss:0.0} kPa（{ww.Loss / 9.81:0.00} m），不含水表、几何高差和末端所需压力。" : $"最不利末端是 {K.Label(ww.End.E)}，总压降约 {ww.Loss:0} Pa，允许 {a.N("lim"):0} Pa。");
        int bad = segs.Count(s => s.Units > 0 && !s.Ok); sb.Append($"\n{segs.Count} 段管，{bad} 段偏小。勾选要改成建议管径的，默认只勾偏小的。"); if (miss.Count > 0) sb.Append("\n这些末端没对上器具表，" + (m == 2 ? "按默认流量算：" : "没有计入：") + string.Join("、", miss.Take(5))); sb.Append("\n" + Note);
        var pick = Sheet.Pick(Title, sb.ToString(), heads, segs.Select(Row).ToList(), "改管径", i => segs[i].Units > 0 && !segs[i].Ok && segs[i].Best > segs[i].Dn); if (pick is null) return;
        var todo = pick.Select(i => segs[i]).Where(s => s.Units > 0 && Math.Abs(s.Best - s.Dn) > 0.5).ToList(); if (todo.Count == 0) { c.Say("勾选的管径都不用改。"); return; }
        (int Ok, List<string> Fail) r = default; c.Tx(Title, () => r = c.Each(todo, s => K.Label(s.P), s => { if (!s.P.Set(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, K.Ft(s.Best))) throw new KitException("管径改不了"); })); c.Done($"改了 {r.Ok} 段管径。管件会跟着变，改完请看一下连接处，再算一遍核对。", r.Fail);
    }

    /// <summary>模型里的坡度（绝对值）。</summary>
    private static double Slope(Pipe p) { var d = Mep.Ln(p).Direction; double h = Math.Sqrt(d.X * d.X + d.Y * d.Y); return h < 1e-6 ? 0 : Math.Abs(d.Z) / h; }

    /// <summary>这种管材在项目里有的公称直径和内径，从小到大。</summary>
    private static List<(double Dn, double Di)> Sizes(Pipe p, Dictionary<long, List<(double, double)>> cache)
    {
        var id = p.get_Parameter(BuiltInParameter.RBS_PIPE_SEGMENT_PARAM)?.AsElementId() ?? ElementId.InvalidElementId; if (cache.TryGetValue(id.V(), out var l)) return l;
        l = p.Document.GetElement(id) is Segment s ? s.GetSizes().Select(z => (z.NominalDiameter * K.Mm, z.InnerDiameter * K.Mm)).OrderBy(z => z.Item1).ToList() : new List<(double, double)>(); return cache[id.V()] = l;
    }
}
