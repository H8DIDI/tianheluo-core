using KaifaTools.Kit;

namespace KaifaTools.ElecCalc;

/// <summary>低压配电回路计算：计算电流、断路器、电缆截面、电压降、接地故障灵敏度。不碰 Revit。</summary>
internal static class ElecMath
{
    public static readonly double[] In = { 6, 10, 16, 20, 25, 32, 40, 50, 63, 80, 100, 125, 160, 200, 225, 250, 315, 400, 500, 630, 800, 1000, 1250, 1600 };
    // GB/T 16895.6（IEC 60364-5-52）铜芯，30 ℃：PVC 穿管 B1，两根 / 三根负荷导体；XLPE 多芯电缆 E（桥架、空气中）三根负荷导体
    public const string Pvc = "1.5 17.5 15.5\n2.5 24 21\n4 32 28\n6 41 36\n10 57 50\n16 76 68\n25 101 89\n35 125 110\n50 151 134\n70 192 171\n95 232 207\n120 269 239";
    public const string Xlpe = "1.5 26 23\n2.5 36 32\n4 49 42\n6 63 54\n10 86 75\n16 115 100\n25 149 127\n35 185 158\n50 225 192\n70 289 246\n95 352 298\n120 410 346\n150 473 399\n185 542 456\n240 641 538\n300 741 621";

    /// <summary>计算电流 A。单相 I = P/(U·cosφ)，三相 I = P/(√3·U·cosφ)。p 是有功 W。</summary>
    public static double Ijs(double p, bool three, double cos) => p / ((three ? Math.Sqrt(3) * 380 : 220) * cos);
    public static double Breaker(double ijs, double margin) => In.Where(x => x >= ijs * margin - 1e-9).DefaultIfEmpty(In[In.Length - 1]).First();
    public static List<(double S, double I1, double I3)> Table(IEnumerable<string> lines)
    {
        var r = new List<(double, double, double)>();
        foreach (var l in lines) { var p = l.Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 3 || !Csv.Num(p[0], out double s) || !Csv.Num(p[1], out double a) || !Csv.Num(p[2], out double b)) throw new KitException($"载流量表这行看不懂：{l}"); r.Add((s, a, b)); }
        return r.OrderBy(x => x.Item1).ToList();
    }
    /// <summary>电压降 %：单相 ΔU = 2·I·L·(R0·cosφ+X0·sinφ)/220，三相 ΔU = √3·I·L·(R0·cosφ+X0·sinφ)/380。L 是 m；rho 是工作温度下电阻率 Ω·mm²/m，X0 取 0.08 Ω/km。</summary>
    public static double Drop(double i, double lenM, double s, bool three, double cos, double rho)
    {
        double sin = Math.Sqrt(Math.Max(0, 1 - cos * cos)), z = rho / s * cos + 0.08e-3 * sin;
        return (three ? Math.Sqrt(3) * i * lenM * z / 380 : 2 * i * lenM * z / 220) * 100;
    }
    /// <summary>TN 系统线路末端接地故障电流 A（简化法）：Id = 0.8·U0·S / (1.5·ρ20·(1+m)·L)，m 是相线与保护线截面比。1.5 是温升系数，只用于截面不大于 120 mm² 的线路。</summary>
    public static double Fault(double lenM, double s, double m) => lenM <= 0 ? double.PositiveInfinity : 0.8 * 220 * s / (1.5 * 0.0184 * (1 + m) * lenM);

    /// <summary>电缆规格文字：保护线截面按相线取（≤16 相同，≤35 取 16，再大取一半）。</summary>
    public static string Cable(List<(double S, double I1, double I3)> t, double s, bool three, bool bv)
    {
        double pe = s <= 16 ? s : s <= 35 ? 16 : t.Select(q => q.S).Where(q => q >= s / 2 - 0.1).DefaultIfEmpty(s).First(); string f(double v) => v.ToString("0.##"); string h = bv ? "BV-" : "YJV-0.6/1kV-";
        return h + (three ? pe == s ? $"5×{f(s)}" : $"4×{f(s)}+1×{f(pe)}" : pe == s || !bv ? $"3×{f(s)}" : $"2×{f(s)}+1×{f(pe)}");
    }

    public sealed class Pick { public double S, Iz, Du, Id; public string Why = ""; public bool Ok; }
    /// <summary>选截面：载流量×修正 ≥ 断路器额定电流，压降不超限，末端故障电流 ≥ 1.3×瞬动电流。</summary>
    public static Pick Choose(List<(double S, double I1, double I3)> t, double ijs, double inn, double lenM, bool three, double cos, double kt, double duMax, double rho, double trip, double minS)
    {
        Pick? last = null;
        foreach (var (s, i1, i3) in t.Where(x => x.S >= minS - 1e-9))
        {
            var p = new Pick { S = s, Iz = (three ? i3 : i1) * kt, Du = Drop(ijs, lenM, s, three, cos, rho), Id = Fault(lenM, s, s <= 16 ? 1 : s <= 35 ? s / 16 : 2) };
            bool a = p.Iz >= inn - 1e-9, b = p.Du <= duMax + 1e-9, f = trip <= 0 || p.Id >= 1.3 * trip * inn; if (a && b && f) { p.Ok = true; p.Why = last?.Why ?? "载流量"; return p; }
            p.Why = !a ? "载流量" : !b ? "电压降" : "故障灵敏度"; last = p;
        }
        return last ?? throw new KitException("载流量表里没有不小于最小截面的行。");
    }
}
