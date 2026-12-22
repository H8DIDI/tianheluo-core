using KaifaTools.Kit;

namespace KaifaTools.SlabSlope;

internal static class SlopeMath
{
    /// <summary>用直线裁多边形，留下满足 (p-o)·n ≤ 0 的部分。</summary>
    public static List<P2> Clip(IList<P2> poly, P2 o, P2 n)
    {
        var r = new List<P2>(); for (int i = 0; i < poly.Count; i++) { P2 a = poly[i], b = poly[(i + 1) % poly.Count]; double da = (a - o).Dot(n), db = (b - o).Dot(n); if (da <= 1e-9) r.Add(a); if (da < -1e-9 && db > 1e-9 || da > 1e-9 && db < -1e-9) r.Add(a + (b - a) * (da / (da - db))); } return r;
    }

    /// <summary>每个地漏管最近的一片，返回分水点（各片的角点，去重）。</summary>
    public static List<P2> Ridge(IList<P2> outer, IList<P2> drains, double tol)
    {
        var res = new List<P2>();
        for (int i = 0; i < drains.Count; i++)
        {
            var c = outer.ToList(); for (int j = 0; j < drains.Count && c.Count > 2; j++) if (j != i) c = Clip(c, (drains[i] + drains[j]) * 0.5, drains[j] - drains[i]);
            foreach (var p in c) if (res.All(q => (q - p).Len > tol)) res.Add(p);
        }
        return res;
    }
    public static double Near(P2 p, IEnumerable<P2> drains) => drains.Min(d => (d - p).Len);
}
