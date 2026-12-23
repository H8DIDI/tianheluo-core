using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using KaifaTools.ElecCalc;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按回路算计算电流、断路器、电缆截面、电压降和末端故障灵敏度，可写回回路参数。</summary>
public class ElecCalcCommand : KitCommand
{
    protected override string Title => "回路负荷与电缆选型";
    private const string Note = "按 GB 50054 的思路做初选，没有做短路分断能力、上下级配合和谐波校验，正式图纸要由电气专业复核。";
    private sealed class L { public ElectricalSystem S = null!; public double P, I, In, Len; public bool Three; public ElecMath.Pick C = null!; }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var all = c.All<ElectricalSystem>().Where(s => s.SystemType == ElectricalSystemType.PowerCircuit).ToList(); if (all.Count == 0) throw new KitException("项目里没有电力回路。请先在 Revit 里把设备连成回路。");
        var pn = all.Select(s => s.BaseEquipment?.Name ?? "（没接配电箱）").Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList(); var ps = new[] { "（不写）" }.Concat(K.TextParams(all)).ToList();
        var a = new Ask(Title, $"{all.Count} 个电力回路。" + Note, "elec-calc").Checks("pn", "配电箱", pn, true, 6).Num("cos", "功率因数 cosφ", 0.85, 0.3, 1).Num("kx", "需要系数 Kx", 1, 0.05, 1, "末端单个设备回路用 1").Num("mg", "断路器额定电流 ≥ 计算电流 ×", 1.1, 1, 2).Num("inmin", "断路器最小额定 A", 16, 6, 100).Choice("lay", "导线和敷设", new[] { "铜芯 PVC 穿管（BV）", "铜芯交联电缆桥架敷设（YJV）" }).Num("kt", "载流量修正系数", 0.8, 0.1, 1.2, "环境温度、多回路并列的综合修正").Memo("tb", "自定义载流量表：截面 单相 A 三相 A（空着用内置表）", "", 5).Num("smin", "最小截面 mm²", 2.5, 1, 50).Num("du", "允许电压降 %", 3, 0.5, 10).Num("trip", "断路器瞬动倍数（0 = 不校灵敏度）", 10, 0, 20, "C 曲线 10，D 曲线 20，B 曲线 5；只对接地故障靠断路器切断的回路有意义").Num("ex", "长度另加 m（箱内和垂直段）", 3, 0).Bool("wr", "把断路器额定电流写进回路的「额定值」", false).Combo("p", "把电缆规格写进回路参数", ps, ps[0]); if (!a.Show()) return;
        var t = ElecMath.Table(a.Lines("tb").Length > 0 ? a.Lines("tb") : (a.I("lay") == 0 ? ElecMath.Pvc : ElecMath.Xlpe).Split('\n')); double rho = a.I("lay") == 0 ? 0.0220 : 0.0234; var keep = new HashSet<string>(a.L("pn").Select(i => pn[i])); var ls = new List<L>(); int none = 0;
        foreach (var s in all.Where(s => keep.Contains(s.BaseEquipment?.Name ?? "（没接配电箱）")))
        {
            double va = s.Num(BuiltInParameter.RBS_ELEC_APPARENT_LOAD) * U.Watt, w = s.Num(BuiltInParameter.RBS_ELEC_TRUE_LOAD) * U.Watt; double p = (w > 0 ? w : va * a.N("cos")) * a.N("kx"); if (p <= 0) { none++; continue; } int poles = s.get_Parameter(BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES)?.AsInteger() ?? 1; var x = new L { S = s, P = p, Three = poles >= 3, Len = Len(s) + a.N("ex") };
            x.I = ElecMath.Ijs(p, x.Three, a.N("cos")); x.In = Math.Max(ElecMath.Breaker(x.I, a.N("mg")), a.N("inmin")); x.C = ElecMath.Choose(t, x.I, x.In, x.Len, x.Three, a.N("cos"), a.N("kt"), a.N("du"), rho, a.N("trip"), a.N("smin")); ls.Add(x);
        }
        if (ls.Count == 0) throw new KitException("选中的回路都读不到负荷。请检查设备族的「视在负荷」有没有填。"); ls = ls.OrderBy(x => x.S.BaseEquipment?.Name ?? "", StringComparer.CurrentCulture).ThenBy(x => x.S.CircuitNumber.Length).ThenBy(x => x.S.CircuitNumber, StringComparer.Ordinal).ToList();
        string Cable(L x) { double pe = x.C.S <= 16 ? x.C.S : x.C.S <= 35 ? 16 : t.Select(q => q.S).Where(q => q >= x.C.S / 2 - 0.1).DefaultIfEmpty(x.C.S).First(); string f(double v) => v.ToString("0.##"); return a.I("lay") == 0 ? x.Three ? pe == x.C.S ? $"BV-5×{f(x.C.S)}" : $"BV-4×{f(x.C.S)}+1×{f(pe)}" : pe == x.C.S ? $"BV-3×{f(x.C.S)}" : $"BV-2×{f(x.C.S)}+1×{f(pe)}" : x.Three ? pe == x.C.S ? $"YJV-0.6/1kV-5×{f(x.C.S)}" : $"YJV-0.6/1kV-4×{f(x.C.S)}+1×{f(pe)}" : $"YJV-0.6/1kV-3×{f(x.C.S)}"; }
        var heads = new[] { "配电箱", "回路", "负荷名称", "相数", "有功 kW", "计算电流 A", "断路器 A", "电缆", "载流量 A", "长度 m", "电压降 %", "末端故障电流 A", "截面由什么定", "判断" };
        var rows = ls.Select(x => new object[] { x.S.BaseEquipment?.Name ?? "", x.S.CircuitNumber, x.S.LoadName, x.Three ? "三相" : "单相", Math.Round(x.P / 1000, 2), Math.Round(x.I, 1), x.In, Cable(x), Math.Round(x.C.Iz, 1), Math.Round(x.Len, 1), Math.Round(x.C.Du, 2), Math.Round(Math.Min(x.C.Id, 1e6)), x.C.Why, x.C.Ok ? "合适" : "最大截面也不够" }).ToList(); string intro = $"算了 {ls.Count} 个回路" + (none > 0 ? $"，{none} 个读不到负荷" : "") + $"，{ls.Count(x => !x.C.Ok)} 个用最大截面仍不满足。电缆用 Kx 折算后的电流。\n" + Note;
        if (!a.B("wr") && a.S("p") == ps[0]) { Sheet.View(Title, intro, heads, rows, i => c.Select(new[] { ls[i].S.Id })); return; }
        var pick = Sheet.Pick(Title, intro + "\n勾选要写回的回路。", heads, rows, "写回", i => ls[i].C.Ok); if (pick is null) return; (int Ok, List<string> Fail) r = default;
        c.Tx(Title, () => r = c.Each(pick.Select(i => ls[i]), x => $"{x.S.BaseEquipment?.Name} {x.S.CircuitNumber}", x => { if (a.B("wr") && !x.S.Set(BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM, x.In)) throw new KitException("额定值写不进去"); if (a.S("p") != ps[0] && x.S.LookupParameter(a.S("p"))?.Set(Cable(x)) != true) throw new KitException("参数写不进去"); })); c.Done($"写回了 {r.Ok} 个回路。", r.Fail);
    }

    /// <summary>回路长度 m：先用 Revit 算的，没有就取配电箱到最远设备的折线距离。</summary>
    private static double Len(ElectricalSystem s)
    {
        if (s.Num(BuiltInParameter.RBS_ELEC_CIRCUIT_LENGTH_PARAM) is > 0 and var l) return l * U.M; var o = (s.BaseEquipment?.Location as LocationPoint)?.Point; if (o is null) return 0;
        return s.Elements.Cast<Element>().Select(e => (e.Location as LocationPoint)?.Point).Where(p => p != null).Select(p => (Math.Abs(p!.X - o.X) + Math.Abs(p.Y - o.Y) + Math.Abs(p.Z - o.Z)) * U.M).DefaultIfEmpty(0).Max();
    }
}
