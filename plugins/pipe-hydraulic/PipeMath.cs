using KaifaTools.Kit;

namespace KaifaTools.PipeHydraulic;

/// <summary>给水、排水、燃气管的流量、流速、阻力公式。不碰 Revit。</summary>
internal static class PipeMath
{
    // 《建筑给水排水设计标准》GB 50015-2019 附录 B：U0(%) → αc
    private static readonly double[] U0s = { 1, 1.5, 2, 2.5, 3, 3.5, 4, 4.5, 5, 6, 7, 8 }, Ac = { 0.00323, 0.00697, 0.01097, 0.01512, 0.01939, 0.02374, 0.02816, 0.03263, 0.03715, 0.04629, 0.05555, 0.06489 };
    public static double AlphaC(double u0)
    {
        if (u0 <= U0s[0]) return Ac[0]; int n = U0s.Length; if (u0 >= U0s[n - 1]) return Ac[n - 1];
        int i = 1; while (U0s[i] < u0) i++;
        return Ac[i - 1] + (Ac[i] - Ac[i - 1]) * (u0 - U0s[i - 1]) / (U0s[i] - U0s[i - 1]);
    }
    /// <summary>住宅设计秒流量 L/s，GB 50015 3.7.5：U = (1+αc(Ng-1)^0.49)/√Ng，q = 0.2·U·Ng。u0 是平均出流概率 %。</summary>
    public static double Home(double ng, double u0) => ng <= 0 ? 0 : 0.2 * ng * Math.Min(1, ng <= 1 ? 1 : (1 + AlphaC(u0) * Math.Pow(ng - 1, 0.49)) / Math.Sqrt(ng));
    /// <summary>公共建筑设计秒流量 L/s，GB 50015 3.7.6：q = 0.2·α·√Ng；不小于最大一个用水器具，也不大于全部器具额定流量之和。</summary>
    public static double Public(double ng, double alpha, double maxOne) => ng <= 0 ? 0 : Math.Min(Math.Max(0.2 * alpha * Math.Sqrt(ng), maxOne), Math.Max(0.2 * ng, maxOne));
    /// <summary>生活排水设计秒流量 L/s，GB 50015 4.5.2：qp = 0.12·α·√Np + qmax，不大于全部器具流量之和。</summary>
    public static double Drain(double np, double alpha, double qmax, double sum) => np <= 0 ? 0 : Math.Min(0.12 * alpha * Math.Sqrt(np) + qmax, sum);

    public static double V(double qLs, double dMm) => dMm <= 0 ? 0 : qLs / 1000 / (Math.PI * dMm * dMm / 4e6);
    /// <summary>海澄-威廉单位阻力 kPa/m，GB 50015 3.7.14：i = 105·Ch^-1.85·dj^-4.87·qg^1.85（dj 用 m，qg 用 m³/s）。</summary>
    public static double Hazen(double qLs, double dMm, double c) => qLs <= 0 || dMm <= 0 ? 0 : 105 * Math.Pow(c, -1.85) * Math.Pow(dMm / 1000, -4.87) * Math.Pow(qLs / 1000, 1.85);
    /// <summary>给水管流速上限 m/s，GB 50015 3.7.13。</summary>
    public static double VMax(double dn) => dn <= 20 ? 1.0 : dn <= 40 ? 1.2 : dn <= 70 ? 1.5 : 1.8;

    /// <summary>圆管非满流（曼宁公式）：fill 是充满度 h/D，slope 是坡度。返回流量 L/s 和流速 m/s。</summary>
    public static (double Q, double V) Manning(double dMm, double fill, double slope, double n)
    {
        double d = dMm / 1000, t = 2 * Math.Acos(1 - 2 * Math.Min(Math.Max(fill, 1e-6), 1)), a = d * d / 8 * (t - Math.Sin(t)), r = a / (d * t / 2), v = Math.Pow(r, 2.0 / 3) * Math.Sqrt(slope) / n;
        return (a * v * 1000, v);
    }

    /// <summary>低压燃气管单位长度阻力 Pa/m，GB 50028-2006 6.2.6：ΔP/l = 6.26×10⁷·λ·Q²/d⁵·ρ·T/T0。q 是 m³/h，d 是内径 mm，nu 是运动粘度 m²/s，k 是当量粗糙度 mm。</summary>
    public static double Gas(double q, double d, double rho, double nu, double k, double tempC)
    {
        if (q <= 0 || d <= 0) return 0;
        double v = q / 3600 / (Math.PI * d * d / 4e6), re = v * d / 1000 / nu;
        double lam = re < 2100 ? 64 / re : re < 3500 ? 0.03 + (re - 2100) / (65 * re - 1e5) : 0.11 * Math.Pow(k / d + 68 / re, 0.25);
        return 6.26e7 * lam * q * q / Math.Pow(d, 5) * rho * (tempC + 273) / 273;
    }

    /// <summary>器具表：每行「关键字|关键字 = 数 数 …」。</summary>
    public static List<(string[] Keys, double[] V)> Table(IEnumerable<string> lines, int cols)
    {
        var r = new List<(string[], double[])>();
        foreach (var l in lines)
        {
            int i = l.IndexOf('='); var v = i < 0 ? Array.Empty<string>() : l.Substring(i + 1).Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); var d = new double[cols];
            if (i <= 0 || v.Length < cols) throw new KitException($"表里这行看不懂：{l}\n应写成「关键字|关键字 = " + string.Join(" ", Enumerable.Repeat("数", cols)) + "」。");
            for (int k = 0; k < cols; k++) if (!Csv.Num(v[k], out d[k])) throw new KitException($"表里这行的数字不对：{l}");
            r.Add((l.Substring(0, i).Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(), d));
        }
        return r;
    }
    public static double[]? Find(List<(string[] Keys, double[] V)> t, string name) { foreach (var (k, v) in t) if (k.Any(x => name.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) return v; return null; }

    /// <summary>从小到大挑第一个满足条件的管径；都不满足给最大的并标不合格。</summary>
    public static (T Size, bool Ok) Pick<T>(IList<T> sizes, Func<T, bool> ok) { foreach (var s in sizes) if (ok(s)) return (s, true); return (sizes[sizes.Count - 1], false); }
}
