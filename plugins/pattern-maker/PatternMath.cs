using KaifaTools.Kit;

namespace KaifaTools.PatternMaker;

/// <summary>一族平行虚线：角度（弧度）、起点、行距、每行错开、实线虚线长度（空表示实线）。</summary>
internal sealed class Row { public double Angle, X, Y, Offset, Shift; public double[] Seg = Array.Empty<double>(); }

/// <summary>面砖排法 → 填充图案网格。长度单位随输入。</summary>
internal static class PatternMath
{
    private const double H = Math.PI / 2;
    private static Row R(double ang, double x, double y, double off, double shift, params double[] seg) => new Row { Angle = ang, X = x, Y = y, Offset = off, Shift = shift, Seg = seg };

    /// <summary>行列砖，每 k 行错缝循环一次；k=1 通缝，2 是工字，3 是三一错缝。</summary>
    public static List<Row> Brick(double w, double h, int k)
    {
        var r = new List<Row> { R(0, 0, 0, h, 0) }; if (k <= 1) { r.Add(R(H, 0, 0, w, 0)); return r; }
        for (int i = 0; i < k; i++) r.Add(R(H, i * w / k, i * h, w, 0, h, (k - 1) * h)); return r;
    }

    /// <summary>人字铺：砖宽 b，长是宽的 m 倍（整数）。</summary>
    public static List<Row> Herringbone(double b, int m) => new List<Row> { R(0, -b, 0, b, b, (m + 1) * b, (m - 1) * b), R(H, 0, -2 * m * b, b, -b, (m + 1) * b, (m - 1) * b) };

    /// <summary>正六边形，边长 s。</summary>
    public static List<Row> Hex(double s) => Enumerable.Range(0, 3).Select(i => { double a = i * Math.PI / 3; var p = new P2(-s / 2, -Math.Sqrt(3) / 2 * s).Rot(a); return R(a, p.X, p.Y, Math.Sqrt(3) / 2 * s, 1.5 * s, s, 2 * s); }).ToList();

    /// <summary>整体转一个角度（斜铺）。</summary>
    public static List<Row> Turn(List<Row> rows, double ang) { foreach (var r in rows) { var p = new P2(r.X, r.Y).Rot(ang); r.X = p.X; r.Y = p.Y; r.Angle += ang; } return rows; }

    /// <summary>一个 w×h 重复单元里的线段 → 网格。斜线要能在 9 个单元内对上才行，对不上返回 null。</summary>
    public static Row? Segment(P2 a, P2 b, double w, double h, double tol)
    {
        P2 d = b - a; if (d.X < -1e-9 || Math.Abs(d.X) < 1e-9 && d.Y < 0) { (a, b) = (b, a); d = b - a; } double len = d.Len; if (len < tol) return null;
        for (int n = 1; n <= 9; n++)
            for (int p = 0; p <= n; p++)
                foreach (int q in new[] { n - p, p - n })
                {
                    if (Gcd(p, Math.Abs(q)) != 1 || p == 0 && q < 0) continue; var g = new P2(p * w, q * h); double L = g.Len;
                    if (Math.Abs(d.Unit().Cross(g.Unit())) * len > tol) continue;
                    // 找相邻一行的格点 (u,v)：p·v − q·u = 1
                    for (int u = -10; u <= 10; u++) for (int v = -10; v <= 10; v++) if (p * v - q * u == 1)
                    {
                        double ang = Math.Atan2(g.Y, g.X), sh = new P2(u * w, v * h).Dot(g.Unit()); sh -= Math.Floor(sh / L) * L; if (len > L - tol) return R(ang, a.X, a.Y, w * h / L, 0);
                        return R(ang, a.X, a.Y, w * h / L, sh, len, L - len);
                    }
                }
        return null;
    }
    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    /// <summary>点是否落在这族虚线上（预览和测试用）。</summary>
    public static bool On(Row r, P2 q, double tol)
    {
        var o = new P2(r.X, r.Y); var u = new P2(Math.Cos(r.Angle), Math.Sin(r.Angle)); double n = (q - o).Dot(u.Left), k = Math.Round(n / r.Offset); if (Math.Abs(n - k * r.Offset) > tol) return false; if (r.Seg.Length == 0) return true;
        double L = r.Seg.Sum(), t = (q - o).Dot(u) - k * r.Shift; t -= Math.Floor(t / L) * L; return t <= r.Seg[0] + tol || t >= L - tol;
    }
}
