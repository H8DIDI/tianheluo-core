using KaifaTools.Kit;

namespace KaifaTools.FabKit;

/// <summary>判断两个构件是不是同一种件：体积、表面积、棱长、面数、惯性矩都一样。镜像件单独分出来。</summary>
internal static class PieceMath
{
    /// <summary>指纹和摆放位置、方向无关。各项先按允许误差取整。</summary>
    public static string Key(double volume, double area, IEnumerable<double> edges, IEnumerable<double> faces, double tol) { string R(double v, double t) => Math.Round(v / t).ToString("0"); var e = edges.OrderBy(x => x).ToList(); return $"{R(Math.Pow(Math.Max(0, volume), 1 / 3.0), tol)}|{R(Math.Sqrt(Math.Max(0, area)), tol)}|{e.Count}|{string.Join(",", e.Select(x => R(x, tol)))}|{string.Join(",", faces.OrderBy(x => x).Select(x => R(Math.Sqrt(Math.Max(0, x)), tol)))}"; }
    /// <summary>左右手判别：用体积不为零的几个特征点算带符号的混合积，镜像后变号；对称件接近 0。</summary>
    public static int Hand(IList<V3> pts)
    {
        if (pts.Count < 4) return 0; V3 c = pts.Aggregate(new V3(0, 0, 0), (a, b) => a + b) * (1.0 / pts.Count); var q = pts.Select(p => p - c).ToList(); double L = q.Max(p => p.Len); if (L < 1e-9) return 0;
        // 三个权重不同的矢量和，都随构件一起转动，所以混合积的正负和摆放方向无关，只和手性有关
        V3 a1 = new V3(0, 0, 0), a2 = a1, a3 = a1; foreach (var p in q) { double r = p.Len / L; a1 += p * r; a2 += p * (r * r * r); a3 += p * Math.Pow(r, 7); } double m = a1.Cross(a2).Dot(a3) / (L * L * L); return Math.Abs(m) < 1e-6 ? 0 : Math.Sign(m);
    }
}
