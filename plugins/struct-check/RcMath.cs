namespace KaifaTools.StructCheck;

/// <summary>混凝土梁板柱初估，矩形截面。单位 N、mm。不碰 Revit。</summary>
internal static class RcMath
{
    public static readonly string[] Grades = { "C20", "C25", "C30", "C35", "C40", "C45", "C50", "C55", "C60" };
    private static readonly double[] FcT = { 9.6, 11.9, 14.3, 16.7, 19.1, 21.1, 23.1, 25.3, 27.5 }, FtT = { 1.10, 1.27, 1.43, 1.57, 1.71, 1.80, 1.89, 1.96, 2.04 };
    public static double Fc(int g) => FcT[g];
    public static double Ft(int g) => FtT[g];
    public static double A1(int g) => g <= 6 ? 1 : g == 7 ? 0.99 : 0.98;
    public static double B1(int g) => g <= 6 ? 0.8 : g == 7 ? 0.79 : 0.78;
    public static double Bc(int g) => g <= 6 ? 1 : 1 - (g - 6) * 5 / 30.0 * 0.2;      // C50 → 1.0，C80 → 0.8
    /// <summary>相对界限受压区高度，GB 50010-2010 6.2.7。</summary>
    public static double Xib(int g, double fy) { double ecu = Math.Min(0.0033, 0.0033 - (20 + g * 5 - 50) * 1e-5); return B1(g) / (1 + fy / (2e5 * ecu)); }

    /// <summary>单筋矩形截面受弯配筋 mm²，GB 50010 6.2.10；超筋返回 null。M 是 N·mm。</summary>
    public static double? As(double m, double b, double h0, int g, double fy)
    {
        double al = m / (A1(g) * Fc(g) * b * h0 * h0); if (al >= 0.5) return null; double xi = 1 - Math.Sqrt(1 - 2 * al); return xi > Xib(g, fy) ? null : A1(g) * Fc(g) * b * h0 * xi / fy;
    }
    /// <summary>受拉钢筋最小配筋率：max(0.2%, 0.45 ft/fy)。</summary>
    public static double RhoMin(int g, double fy) => Math.Max(0.002, 0.45 * Ft(g) / fy);
    /// <summary>截面限制，GB 50010 6.3.1（hw/b ≤ 4）：V ≤ 0.25·βc·fc·b·h0。</summary>
    public static double VMax(double b, double h0, int g) => 0.25 * Bc(g) * Fc(g) * b * h0;
    /// <summary>箍筋 Asv/s（mm²/mm），GB 50010 6.3.4：V ≤ 0.7·ft·b·h0 + fyv·Asv/s·h0，且不小于最小配箍率 0.24ft/fyv。</summary>
    public static double AsvS(double v, double b, double h0, int g, double fyv) => Math.Max(Math.Max(0, (v - 0.7 * Ft(g) * b * h0) / (fyv * h0)), v > 0.7 * Ft(g) * b * h0 ? 0.24 * Ft(g) / fyv * b : 0);
    /// <summary>挑一排或两排钢筋：根数和直径，净距不小于 max(25, d)。</summary>
    public static string Bars(double area, double b, double cover)
    {
        foreach (int d in new[] { 14, 16, 18, 20, 22, 25, 28, 32 })
        {
            double one = Math.PI * d * d / 4; int n = Math.Max(2, (int)Math.Ceiling(area / one)), row = (int)Math.Floor((b - 2 * cover + Math.Max(25, d)) / (d + Math.Max(25, d)));
            if (n <= row) return $"{n}C{d}"; if (d >= 25 && n <= 2 * row) return $"{n}C{d}（两排）";
        }
        return "放不下";
    }
    /// <summary>轴压比 μ = N/(fc·A)。</summary>
    public static double Mu(double n, double area, int g) => n / (Fc(g) * area);
}
