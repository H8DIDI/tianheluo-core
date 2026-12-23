using KaifaTools.Kit;

namespace KaifaTools.AnnoClash;

/// <summary>可旋转的矩形文字框两两压叠检查（分离轴）。</summary>
internal static class BoxMath
{
    internal readonly struct Box { public readonly P2 C, U; public readonly double W, H; public Box(P2 c, P2 u, double w, double h) { C = c; U = u; W = w; H = h; } public double R => Math.Sqrt(W * W + H * H) / 2; }
    /// <summary>压叠深度，≤0 表示没压到。</summary>
    public static double Depth(Box a, Box b)
    {
        if ((a.C - b.C).Len > a.R + b.R) return 0; double m = double.MaxValue; foreach (var ax in new[] { a.U, a.U.Left, b.U, b.U.Left }) { double Half(Box x) => Math.Abs(ax.Dot(x.U)) * x.W / 2 + Math.Abs(ax.Dot(x.U.Left)) * x.H / 2; double d = Half(a) + Half(b) - Math.Abs(ax.Dot(a.C - b.C)); if (d <= 0) return 0; m = Math.Min(m, d); } return m;
    }
    /// <summary>用网格分桶，返回压叠超过 tol 的对子。</summary>
    public static List<(int A, int B, double D)> Pairs(IList<Box> l, double tol)
    {
        var r = new List<(int, int, double)>(); if (l.Count < 2) return r; double s = Math.Max(1e-6, l.Select(x => 2 * x.R).OrderBy(x => x).ElementAt(l.Count * 9 / 10)); var g = new Dictionary<(int, int), List<int>>(); var seen = new HashSet<(int, int)>(); for (int i = 0; i < l.Count; i++) { int x0 = (int)Math.Floor((l[i].C.X - l[i].R) / s), x1 = (int)Math.Floor((l[i].C.X + l[i].R) / s), y0 = (int)Math.Floor((l[i].C.Y - l[i].R) / s), y1 = (int)Math.Floor((l[i].C.Y + l[i].R) / s); for (int x = x0; x <= x1; x++) for (int y = y0; y <= y1; y++) { if (!g.TryGetValue((x, y), out var q)) g[(x, y)] = q = new List<int>(); foreach (int j in q) if (seen.Add((j, i))) { double d = Depth(l[j], l[i]); if (d > tol) r.Add((j, i, d)); } q.Add(i); } } return r.OrderByDescending(x => x.Item3).ToList();
    }
}
