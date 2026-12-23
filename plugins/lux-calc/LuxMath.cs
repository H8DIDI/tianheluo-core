using KaifaTools.Kit;

namespace KaifaTools.LuxCalc;

/// <summary>利用系数法照度计算。不碰 Revit。</summary>
internal static class LuxMath
{
    public const string UTable = "0.6 0.32\n0.8 0.39\n1.0 0.45\n1.25 0.51\n1.5 0.55\n2.0 0.61\n2.5 0.65\n3.0 0.68\n4.0 0.71\n5.0 0.73";
    public const string Std = "办公|会议|OFFICE = 300\n教室|阅览 = 300\n设计|绘图 = 500\n诊室|手术 = 300\n商业|营业|超市 = 300\n餐厅 = 200\n厨房 = 200\n客厅|起居 = 100\n卧室 = 75\n大堂|门厅 = 200\n走廊|走道|楼梯 = 75\n卫生间|厕所 = 100\n机房|配电 = 200\n车库 = 50\n* = 200";

    /// <summary>室形指数 RI = L·W / (h·(L+W))；不规则房间用 2·面积 / (h·周长)。</summary>
    public static double Ri(double area, double perim, double h) => h <= 0 || perim <= 0 ? 0 : 2 * area / (h * perim);
    public static List<(double Ri, double U)> Parse(IEnumerable<string> lines)
    {
        var r = new List<(double, double)>();
        foreach (var l in lines) { var p = l.Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2 || !Csv.Num(p[0], out double a) || !Csv.Num(p[1], out double b)) throw new KitException($"利用系数表这行看不懂：{l}"); r.Add((a, b)); }
        return r.Count > 0 ? r.OrderBy(x => x.Item1).ToList() : throw new KitException("利用系数表是空的。");
    }
    public static double Util(List<(double Ri, double U)> t, double ri)
    {
        if (ri <= t[0].Ri) return t[0].U; if (ri >= t[t.Count - 1].Ri) return t[t.Count - 1].U; int i = 1; while (t[i].Ri < ri) i++;
        return t[i - 1].U + (t[i].U - t[i - 1].U) * (ri - t[i - 1].Ri) / (t[i].Ri - t[i - 1].Ri);
    }
    /// <summary>平均照度 lx：E = N·Φ·U·K / A。flux 是全部灯的总光通量。</summary>
    public static double E(double flux, double u, double k, double area) => area <= 0 ? 0 : flux * u * k / area;
    public static int Need(double e, double flux1, double u, double k, double area) => (int)Math.Ceiling(e * area / (flux1 * u * k) - 1e-9);
    /// <summary>n 盏灯在 w×h 的矩形里排成行列，间距尽量均匀；返回行列数。</summary>
    public static (int Nx, int Ny) Grid(int n, double w, double h)
    {
        var best = (1, Math.Max(1, n)); double score = 1e99;
        for (int x = 1; x <= n; x++) { int y = (int)Math.Ceiling(n / (double)x); double s = (x * y - n) * 0.35 + Math.Abs(Math.Log(w / x / (h / y))); if (s < score) { score = s; best = (x, y); } }
        return best;
    }
}
