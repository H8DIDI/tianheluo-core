using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using KaifaTools.ElecCalc;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按回路算计算电流、断路器、电缆截面、电压降和末端故障灵敏度，可写回回路参数。</summary>
public class ElecCalcCommand : KitCommand
{
    protected override string Title => "回路负荷与电缆选型";
    private const string NoPanel = "（没接配电箱）", No = "（不写）";

    internal override void Run(Ctx c)
    {
        // 回路数据只读一遍，后面改参数都不用再问 Revit
        var all = c.All<ElectricalSystem>().Where(s => s.SystemType == ElectricalSystemType.PowerCircuit).ToList();
        if (all.Count == 0) throw new KitException("项目里没有电力回路。请先在 Revit 里把设备连成回路。");
        var data = all.Select(s => new Circuit
        {
            Id = s.Id.V(), Panel = s.BaseEquipment?.Name ?? NoPanel, No = s.CircuitNumber ?? "", Load = s.LoadName ?? "",
            Va = s.Num(BuiltInParameter.RBS_ELEC_APPARENT_LOAD) * U.Watt, W = s.Num(BuiltInParameter.RBS_ELEC_TRUE_LOAD) * U.Watt,
            Three = (s.get_Parameter(BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES)?.AsInteger() ?? 1) >= 3, Len = Len(s)
        }).OrderBy(x => x.Panel, StringComparer.CurrentCulture).ThenBy(x => x.No.Length).ThenBy(x => x.No, StringComparer.Ordinal).ToList();

        using var b = ElecBoard.Make(Title, data, new[] { No }.Concat(K.TextParams(all)).ToList());
        b.Open = r => c.Select(new[] { EidCompat.MakeEid((long)r.Tag!) });
        b.Main("先勾选回路", rows =>
        {
            bool rate = b.B("wr"); string p = b.S("p"); if (p == No) p = "";
            if (!rate && p.Length == 0) throw new KitException("先在左边选要写什么：断路器额定值，或者把电缆规格写进哪个参数。");
            (int Ok, List<string> Fail) r = default;
            c.Tx(Title, () => r = c.Each(rows, x => $"{x.Group} {x.V[1]}", x =>
            {
                var s = (ElectricalSystem)c.Doc.GetElement(EidCompat.MakeEid((long)x.Tag!));
                if (rate && !s.Set(BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM, (double)x.V[6]!)) throw new KitException("额定值写不进去");
                if (p.Length > 0 && s.LookupParameter(p)?.Set((string)x.V[7]!) != true) throw new KitException($"「{p}」写不进去");
            }));
            return $"写回了 {r.Ok} 个回路，可以 Ctrl+Z 撤销。" + (r.Fail.Count > 0 ? $"{r.Fail.Count} 个没写成：" + string.Join("；", r.Fail.Take(3)) : "");
        }, rows => $"写回 {rows.Count} 个回路");
        b.Show(Owner.Me);
    }

    /// <summary>回路长度 m：先用 Revit 算的，没有就取配电箱到最远设备的折线距离。</summary>
    private static double Len(ElectricalSystem s)
    {
        if (s.Num(BuiltInParameter.RBS_ELEC_CIRCUIT_LENGTH_PARAM) is > 0 and var l) return l * U.M; var o = (s.BaseEquipment?.Location as LocationPoint)?.Point; if (o is null) return 0;
        return s.Elements.Cast<Element>().Select(e => (e.Location as LocationPoint)?.Point).Where(p => p != null).Select(p => (Math.Abs(p!.X - o.X) + Math.Abs(p.Y - o.Y) + Math.Abs(p.Z - o.Z)) * U.M).DefaultIfEmpty(0).Max();
    }
}
