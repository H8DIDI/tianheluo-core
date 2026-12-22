using KaifaTools.Kit;

namespace KaifaTools.BankBuild;

internal static class BankMath
{
    /// <summary>行列排布：各管中心（向右, 向上），整体左右居中，底排中心高 0。</summary>
    public static List<P2> Grid(int rows, int cols, double sx, double sy) => Enumerable.Range(0, rows).SelectMany(r => Enumerable.Range(0, cols).Select(c => new P2((c - (cols - 1) / 2.0) * sx, r * sy))).ToList();
    /// <summary>品字形：每组三根互相距离 s，n 组并排，组心距 g。</summary>
    public static List<P2> Trefoil(int n, double s, double g) => Enumerable.Range(0, n).SelectMany(i => { double x = (i - (n - 1) / 2.0) * g; return new[] { new P2(x - s / 2, 0), new P2(x + s / 2, 0), new P2(x, s * Math.Sqrt(3) / 2) }; }).ToList();
    /// <summary>外包尺寸：左、下、右、上，每边加 cover。</summary>
    public static (double L, double B, double R, double T) Box(IList<P2> c, double od, double cover) => (c.Min(p => p.X) - od / 2 - cover, c.Min(p => p.Y) - od / 2 - cover, c.Max(p => p.X) + od / 2 + cover, c.Max(p => p.Y) + od / 2 + cover);
}
