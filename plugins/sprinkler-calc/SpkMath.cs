namespace KaifaTools.SprinklerCalc;

/// <summary>喷淋管网水力计算（枝状）。不碰 Revit。压力 MPa，流量 L/min，管径 mm，长度和高差 m。</summary>
internal static class SpkMath
{
    public sealed class Node { public int Up = -1; public double D, L, Eq, Z; public bool Head, Open; public double Q, Loss, P; }
    /// <summary>喷头流量 L/min，GB 50084-2017 9.1.1：q = K·√(10P)。</summary>
    public static double Head(double k, double p) => p <= 0 ? 0 : k * Math.Sqrt(10 * p);
    /// <summary>每米管道水头损失 kPa/m，GB 50084-2017 9.2.2：i = 6.05·q^1.85/(Ch^1.85·dj^4.87)×10⁷。</summary>
    public static double I(double q, double d, double c) => q <= 0 || d <= 0 ? 0 : 6.05e7 * Math.Pow(q, 1.85) / (Math.Pow(c, 1.85) * Math.Pow(d, 4.87));
    public static double V(double q, double d) => d <= 0 ? 0 : q / 60000 / (Math.PI * d * d / 4e6);

    /// <summary>给定起点压力，求稳定流动。节点按从起点往外的顺序排。</summary>
    public static void Flow(IList<Node> n, double p0, double k, double c)
    {
        for (int it = 0; it < 80; it++)
        {
            double diff = 0;
            foreach (var x in n) x.Q = 0;
            for (int i = n.Count - 1; i >= 0; i--) { if (n[i].Open) n[i].Q += Head(k, n[i].P); if (n[i].Up >= 0) n[n[i].Up].Q += n[i].Q; }
            for (int i = 0; i < n.Count; i++)
            {
                var x = n[i]; x.Loss = I(x.Q, x.D, c) * (x.L + x.Eq) / 1000; double up = x.Up < 0 ? p0 : n[x.Up].P, zu = x.Up < 0 ? x.Z : n[x.Up].Z;
                double p = Math.Max(0, up - x.Loss - 0.00981 * (x.Z - zu)), np = it == 0 ? p : (x.P + p) / 2; diff = Math.Max(diff, Math.Abs(np - x.P)); x.P = np;
            }
            if (it > 3 && diff < 1e-7) break;
        }
    }

    /// <summary>找起点压力，使开启的喷头里压力最低的那个刚好等于 pmin。返回起点压力。</summary>
    public static double Solve(IList<Node> n, double pmin, double k, double c)
    {
        double Min(double p0) { foreach (var x in n) x.P = p0; Flow(n, p0, k, c); return n.Where(x => x.Open).Min(x => x.P); }
        double lo = pmin, hi = Math.Max(0.2, pmin * 2); while (Min(hi) < pmin && hi < 50) hi *= 1.6;
        for (int i = 0; i < 50; i++) { double m = (lo + hi) / 2; if (Min(m) < pmin) lo = m; else hi = m; }
        Min(hi); return hi;
    }

    /// <summary>管件当量长度 m（镀锌钢管，C=120）：GB 50084-2017 附录 C 的弯头和三通。dn → 90°弯头、三通或四通侧向。</summary>
    public static (double Elbow, double Tee) Equiv(double dn)
    {
        double[] s = { 25, 32, 40, 50, 65, 80, 100, 125, 150, 200 }, e = { 0.6, 0.9, 1.2, 1.5, 1.8, 2.1, 3.0, 3.7, 4.3, 5.5 }, t = { 1.5, 1.8, 2.4, 3.0, 3.7, 4.6, 6.1, 7.6, 9.1, 10.7 };
        int i = 0; while (i < s.Length - 1 && s[i] < dn - 3) i++; return (e[i], t[i]);
    }
}
