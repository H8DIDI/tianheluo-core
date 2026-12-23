using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using KaifaTools.DuctSize;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>累加风口风量，算每段风管的流速和阻力，给出建议尺寸，并估算最不利环路的阻力。</summary>
public class DuctSizeCommand : KitCommand
{
    protected override string Title => "风管尺寸与阻力计算";
    private const string Note = "结果只供初步设计参考，正式图纸要由暖通专业复核。";
    private sealed class Seg { public Duct D = null!; public NetTree.Node N = null!; public double Q, W, H, V, R, L, Bw, Bh; public bool Round, Ok; public string Size => Round ? $"φ{W:0}" : $"{W:0}×{H:0}"; public string Best => Round ? $"φ{Bw:0}" : $"{Bw:0}×{Bh:0}"; }

    internal override void Run(Ctx c)
    {
        bool End(Element e) => e.Is(BuiltInCategory.OST_DuctTerminal);
        var root = (Duct)c.PickOne(e => e is Duct && Mep.Straight(e), "点选离风机最近的那根风管（起点）"); var t = NetTree.Build(root, End); var ends = t.Nodes.Where(n => End(n.E)).ToList();
        if (ends.Count == 0) throw new KitException("从这根风管出发没有找到风口。请检查风口是不是真的接上了。");
        double Flow(Element e) => End(e) ? e.Num(BuiltInParameter.RBS_DUCT_FLOW_PARAM) * U.FlowM3h : 0; int zero = ends.Count(n => Flow(n.E) <= 0);
        var a = new Ask(Title, $"找到 {ends.Count} 个风口，合计 {ends.Sum(n => Flow(n.E)):0} m³/h。" + (zero > 0 ? $"其中 {zero} 个没填风量，用下面的默认值。" : "") + (t.Loops > 0 ? $"\n有 {t.Loops} 处环路，按断开成枝状计算。" : "") + "\n" + Note, "duct-size")
            .Num("def", "没填风量的风口按 m³/h", 300, 0).Num("vm", "干管流速上限 m/s", 8, 1, 25, "GB 50736：一般空调干管 5–8，防排烟金属风管不大于 20").Num("vb", "支管流速上限 m/s", 5, 1, 25, "只带一个风口的管算支管").Num("rm", "单位摩阻上限 Pa/m", 1.0, 0.1, 20, "低速风管常用 0.8–1.5").Num("k", "粗糙度 mm", 0.15, 0.01, 5, "镀锌钢板 0.15，酚醛或玻镁复合约 0.2–1").Num("mh", "风管最大高度 mm", 500, 100, 4000).Num("ra", "最大宽高比", 4, 1, 10).Num("ze", "弯头局部阻力系数 ζ", 0.3, 0).Num("zt", "三通、接头 ζ", 0.5, 0).Num("zo", "变径等其他管件 ζ", 0.1, 0).Num("za", "阀门、消声器等附件每个 Pa", 15, 0).Num("zd", "风口阻力 Pa", 25, 0).Num("sf", "总阻力余量 %", 10, 0, 50);
        if (!a.Show()) return; double k = a.N("k"); var qn = t.Sum(e => End(e) ? Flow(e) is > 0 and var f ? f : a.N("def") : 0); var cnt = t.Sum(e => End(e) ? 1 : 0); var segs = new List<Seg>();
        foreach (var n in t.Nodes) if (n.E is Duct d)
            {
                var (w, h, rd) = Mep.Size(d); var s = new Seg { D = d, N = n, Q = qn[n], W = w * K.Mm, H = h * K.Mm, Round = rd, L = d.Num(BuiltInParameter.CURVE_ELEM_LENGTH) * U.M }; double vmax = cnt[n] <= 1 ? a.N("vb") : a.N("vm");
                s.V = DuctMath.V(s.Q, s.W, s.H, rd); s.R = DuctMath.Rm(s.Q, s.W, s.H, rd, k); s.Ok = s.V <= vmax + 1e-6 && s.R <= a.N("rm") + 1e-6; if (rd) s.Bw = s.Bh = DuctMath.Round(s.Q, vmax, a.N("rm"), k); else (s.Bw, s.Bh) = DuctMath.Rect(s.Q, vmax, a.N("rm"), k, a.N("mh"), a.N("ra")); segs.Add(s);
            }
        var by = segs.ToDictionary(s => s.N); double UpV(NetTree.Node n) { for (var x = n.Up; x != null; x = x.Up) if (by.TryGetValue(x, out var s)) return s.V; return 0; }
        double Loss(NetTree.Node n)
        {
            if (by.TryGetValue(n, out var s)) return s.R * s.L; if (End(n.E)) return a.N("zd"); if (Mep.Accessory(n.E)) return a.N("za"); if (!Mep.Fitting(n.E)) return 0;
            var pt = (n.E as FamilyInstance)?.MEPModel is MechanicalFitting mf ? mf.PartType : PartType.Undefined; double z = pt == PartType.Elbow ? a.N("ze") : pt is PartType.Tee or PartType.Cross or PartType.TapAdjustable or PartType.TapPerpendicular or PartType.Wye ? a.N("zt") : a.N("zo"); return z * DuctMath.Dynamic(UpV(n));
        }
        var ww = t.Worst(Loss, End)!.Value; int bad = segs.Count(s => !s.Ok && s.Q > 0);
        var heads = new[] { "构件 ID", "系统", "现在尺寸", "风量 m³/h", "长度 m", "流速 m/s", "单位摩阻 Pa/m", "判断", "建议尺寸" }; var rows = segs.Select(s => new object[] { s.D.Id.V(), Mep.SystemName(s.D), s.Size, Math.Round(s.Q), Math.Round(s.L, 2), Math.Round(s.V, 2), Math.Round(s.R, 3), s.Q <= 0 ? "没有风口" : s.Ok ? "合适" : "偏小", s.Q <= 0 ? "" : s.Best }).ToList();
        var pick = Sheet.Pick(Title, $"最不利风口是 {K.Label(ww.End.E)}，从起点到它的阻力约 {ww.Loss * (1 + a.N("sf") / 100):0} Pa（含 {a.N("sf"):0}% 余量，不含机组和起点以前的部分）。\n{segs.Count} 段风管，{bad} 段超过流速或摩阻上限。勾选要改成建议尺寸的，默认只勾偏小的。\n" + Note, heads, rows, "改尺寸", i => !segs[i].Ok && segs[i].Q > 0); if (pick is null) return;
        var todo = pick.Select(i => segs[i]).Where(s => s.Q > 0 && s.Size != s.Best).ToList(); if (todo.Count == 0) { c.Say("勾选的尺寸都不用改。"); return; }
        (int Ok, List<string> Fail) r = default; c.Tx(Title, () => r = c.Each(todo, s => K.Label(s.D), s => { bool ok = s.Round ? s.D.Set(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, K.Ft(s.Bw)) : s.D.Set(BuiltInParameter.RBS_CURVE_WIDTH_PARAM, K.Ft(s.Bw)) & s.D.Set(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, K.Ft(s.Bh)); if (!ok) throw new KitException("尺寸改不了"); })); c.Done($"改了 {r.Ok} 段风管。管件会跟着变，改完请看一下连接处，再算一遍核对。", r.Fail);
    }
}
