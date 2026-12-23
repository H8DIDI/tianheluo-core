using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;
using KaifaTools.SprinklerCalc;

namespace KaifaTools.Commands;

/// <summary>按最不利作用面积开启喷头，算喷淋管网各段流量、流速、压力和起点所需压力。</summary>
public class SprinklerCalcCommand : KitCommand
{
    protected override string Title => "喷淋管网水力计算";
    private const string Note = "只算枝状管网，正式图纸要由消防给排水专业按 GB 50084 复核。";
    private static readonly (string N, double D, double A)[] Risk = { ("轻危险级（4 L/min·m²，160 m²）", 4, 160), ("中危险级 I 级（6，160 m²）", 6, 160), ("中危险级 II 级（8，160 m²）", 8, 160), ("严重危险级 I 级（12，260 m²）", 12, 260), ("严重危险级 II 级（16，260 m²）", 16, 260) };

    internal override void Run(Ctx c)
    {
        bool End(Element e) => e.Is(BuiltInCategory.OST_Sprinklers); var root = (Pipe)c.PickOne(e => e is Pipe, "点选配水干管的起点（靠近水流指示器或立管的那根）"); var t = NetTree.Build(root, End); var heads0 = t.Nodes.Where(n => End(n.E)).ToList(); if (heads0.Count == 0) throw new KitException("从这根管出发没有找到喷头。请检查喷头是不是真的接上了。");
        var a = new Ask(Title, $"找到 {heads0.Count} 个喷头、{t.Nodes.Count(n => n.E is Pipe)} 段管。" + (t.Loops > 0 ? $"\n有 {t.Loops} 处环路，按断开成枝状计算，结果偏保守。" : "") + "\n" + Note, "sprinkler-calc").Choice("risk", "火灾危险等级", Risk.Select(r => r.N).ToArray(), 2).Num("k", "喷头流量系数 K", 80, 20, 500).Num("p", "最不利点喷头工作压力 MPa", 0.05, 0.03, 1.2, "不应小于 0.05").Num("s", "单个喷头保护面积 m²", 11.5, 1, 40).Num("n", "开启喷头数（0 = 作用面积 ÷ 保护面积）", 0, 0, 1000).Num("c", "海澄-威廉系数 Ch", 120, 80, 160, "镀锌钢管 120，铜管、不锈钢管 140，涂覆钢管、氯化聚氯乙烯管 150").Num("va", "起点前阀组、水流指示器等损失 MPa", 0.06, 0, 1).Num("vm", "流速上限 m/s", 5, 1, 10, "宜不大于 5，必须超过时不应大于 10"); if (!a.Show()) return; var rk = Risk[a.I("risk")]; int want = a.N("n") > 0 ? (int)a.N("n") : (int)Math.Ceiling(rk.A / a.N("s"));
        var ix = new Dictionary<NetTree.Node, int>(); var ns = new List<SpkMath.Node>(); var dist = new Dictionary<NetTree.Node, double>();
        foreach (var n in t.Nodes)
        {
            var bb = n.E.get_BoundingBox(null); double z = (n.E.Location is LocationPoint lp ? lp.Point.Z : bb is null ? 0 : (bb.Min.Z + bb.Max.Z) / 2) * U.M, d = 0, l = 0, eq = 0; if (n.E is Pipe p) { d = p.Num(BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM, p.Diameter) * K.Mm; l = p.Num(BuiltInParameter.CURVE_ELEM_LENGTH) * U.M; }
            else if (Mep.Fitting(n.E) && n.Up != null) { d = Up(n); var (el, te) = SpkMath.Equiv(d); int k = Mep.Ends(n.E).Count; if (k == 2) eq = n.E is FamilyInstance { MEPModel: Autodesk.Revit.DB.Mechanical.MechanicalFitting { PartType: PartType.Elbow } } ? el : 0; else if (k > 2 && n.Down.Count > 0 && Turn(n)) eq = te; }
            ix[n] = ns.Count; ns.Add(new SpkMath.Node { Up = n.Up is null ? -1 : ix[n.Up], D = d, L = l, Eq = eq, Z = z, Head = End(n.E) }); dist[n] = l + eq + (n.Up is null ? 0 : dist[n.Up]);
        }
        var far = heads0.OrderByDescending(n => dist[n]).First(); XYZ o = ((LocationPoint)far.E.Location).Point;
        // 作用面积：以最不利喷头为角，向起点方向取离它最近的一片，沿配水支管方向的长边取 1.2√A
        var br = far; while (br.Up != null && !(br.E is Pipe pp && Math.Abs(Mep.Ln(pp).Direction.Z) < 0.3)) br = br.Up; XYZ dir = br.E is Pipe bp ? Mep.Ln(bp).Direction.Flat() : XYZ.BasisX; dir = dir.GetLength() < 1e-6 ? XYZ.BasisX : dir.Normalize(); XYZ side = dir.Left(); double longer = 1.44;
        var open = heads0.OrderBy(n => { var v = ((LocationPoint)n.E.Location).Point - o; return Math.Max(Math.Abs(v.DotProduct(dir)), Math.Abs(v.DotProduct(side)) * longer) + Math.Abs(v.Z) * 1000; }).Take(want).ToList(); foreach (var n in open) ns[ix[n]].Open = true;
        double p0 = SpkMath.Solve(ns, a.N("p"), a.N("k"), a.N("c")), q = ns[0].Q, den = q / (open.Count * a.N("s")); var pipes = t.Nodes.Where(n => n.E is Pipe).ToList(); int fast = pipes.Count(n => SpkMath.V(ns[ix[n]].Q, ns[ix[n]].D) > a.N("vm"));
        var rows = pipes.Where(n => ns[ix[n]].Q > 0.01).Select(n => { var x = ns[ix[n]]; double v = SpkMath.V(x.Q, x.D); return new object[] { n.E.Id.V(), "管", Math.Round(((Pipe)n.E).Diameter * K.Mm), Math.Round(x.D, 1), Math.Round(x.L, 2), Math.Round(x.Q, 1), Math.Round(x.Q / 60, 2), Math.Round(v, 2), Math.Round(SpkMath.I(x.Q, x.D, a.N("c")), 3), Math.Round(x.P, 4), v > 10 ? "超过 10 m/s" : v > a.N("vm") ? "偏快" : "合适" }; }).Concat(open.Select(n => { var x = ns[ix[n]]; return new object[] { n.E.Id.V(), "喷头", "", "", "", Math.Round(SpkMath.Head(a.N("k"), x.P), 1), Math.Round(SpkMath.Head(a.N("k"), x.P) / 60, 2), "", "", Math.Round(x.P, 4), n == far ? "最不利点" : "开启" }; })).ToList(); var ids = rows.Select(r => EidCompat.MakeEid((long)r[0])).ToList();
        string s = $"开启 {open.Count} 个喷头" + (open.Count < want ? $"（应开 {want} 个，管网里不够）" : "") + $"，设计流量 {q / 60:0.0} L/s，起点需要 {p0 + a.N("va"):0.000} MPa（管网 {p0:0.000} + 阀组等 {a.N("va"):0.000}），不含水源到起点的高差和损失。\n作用面积内平均喷水强度 {den:0.0} L/(min·m²)，要求 {rk.D}，" + (den >= rk.D ? "满足。" : "不满足，要提高压力或减小间距。") + $" {fast} 段流速超过 {a.N("vm")} m/s。\n" + Note;
        Sheet.View(Title, s, new[] { "构件 ID", "种类", "公称直径", "内径 mm", "长度 m", "流量 L/min", "流量 L/s", "流速 m/s", "单位损失 kPa/m", "末端压力 MPa", "判断" }, rows, i => c.Select(new[] { ids[i] })); c.Select(open.Select(n => n.E.Id));
    }

    private static double Up(NetTree.Node n) { for (var x = n.Up; x != null; x = x.Up) if (x.E is Pipe p) return p.Num(BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM, p.Diameter) * K.Mm; return 100; }
    /// <summary>水在三通四通里是不是主要拐弯走：进口方向和下游任一管方向不平行就按侧向算（偏保守）。</summary>
    private static bool Turn(NetTree.Node n) { var u = n.Up?.E as Pipe; return u != null && n.Down.Any(d => d.E is Pipe p && Math.Abs(Mep.Ln(p).Direction.DotProduct(Mep.Ln(u).Direction)) < 0.9); }
}
