using KaifaTools.Kit;

namespace KaifaTools.DuctSize;

/// <summary>风管流速、沿程阻力和选尺寸。不碰 Revit。</summary>
internal static class DuctMath
{
    /// <summary>GB 50243 矩形风管常用边长 mm。</summary>
    public static readonly double[] Sides = { 120, 160, 200, 250, 320, 400, 500, 630, 800, 1000, 1250, 1600, 2000, 2500, 3000, 3500, 4000 };
    public static readonly double[] Dias = { 100, 120, 140, 160, 180, 200, 220, 250, 280, 320, 360, 400, 450, 500, 560, 630, 700, 800, 900, 1000, 1120, 1250, 1400, 1600, 1800, 2000 };
    public const double Rho = 1.2, Nu = 15.06e-6;      // 20 ℃ 标准空气

    public static double Area(double w, double h, bool round) => round ? Math.PI * w * w / 4e6 : w * h / 1e6;
    public static double V(double m3h, double w, double h, bool round) => w <= 0 ? 0 : m3h / 3600 / Area(w, h, round);
    /// <summary>流速当量直径 mm：矩形 2ab/(a+b)。</summary>
    public static double De(double w, double h, bool round) => round ? w : 2 * w * h / (w + h);
    /// <summary>单位长度摩擦阻力 Pa/m：Rm = λ/De·ρv²/2，λ = 0.11(K/De + 68/Re)^0.25。k 是粗糙度 mm。</summary>
    public static double Rm(double m3h, double w, double h, bool round, double k)
    {
        double v = V(m3h, w, h, round), d = De(w, h, round); if (v <= 0) return 0;
        double re = v * d / 1000 / Nu, lam = re < 2300 ? 64 / re : 0.11 * Math.Pow(k / d + 68 / re, 0.25);
        return lam / (d / 1000) * Rho * v * v / 2;
    }
    public static double Dynamic(double v) => Rho * v * v / 2;

    /// <summary>选圆管直径。</summary>
    public static double Round(double q, double vmax, double rmax, double k) => Dias.Where(d => V(q, d, d, true) <= vmax && Rm(q, d, d, true, k) <= rmax).DefaultIfEmpty(Dias[Dias.Length - 1]).First();
    /// <summary>选矩形尺寸：高度不超过 maxH，宽高比不超过 ratio，截面最小优先，其次更接近方形。</summary>
    public static (double W, double H) Rect(double q, double vmax, double rmax, double k, double maxH, double ratio)
    {
        var ok = (from h in Sides where h <= maxH + 0.5 from w in Sides where w >= h && w / h <= ratio + 1e-6 && V(q, w, h, false) <= vmax && Rm(q, w, h, false, k) <= rmax orderby w * h, w / h select (w, h)).ToList();
        if (ok.Count > 0) return ok[0];
        double hh = Sides.Where(s => s <= maxH + 0.5).DefaultIfEmpty(Sides[0]).Last(); return (Sides.Where(s => s / hh <= ratio + 1e-6).Last(), hh);
    }
}
