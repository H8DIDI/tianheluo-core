using KaifaTools.Kit;

namespace KaifaTools.Coverage;

/// <summary>一个探测点：位置、朝向（弧度）、视角（弧度，2π 为全向）、最近和最远距离。</summary>
internal sealed class Eye { public P2 At; public double Dir, Fov = Math.PI * 2, Near, Far; }

internal static class CoverMath
{
    /// <summary>可见范围多边形。walls 是挡视线的线段；全向时返回一圈，扇形时含起点。</summary>
    public static List<P2> See(Eye e, IList<(P2 A, P2 B)> walls, double step = Math.PI / 60)
    {
        bool all = e.Fov >= Math.PI * 2 - 1e-6; double a0 = all ? 0 : e.Dir - e.Fov / 2, span = all ? Math.PI * 2 : e.Fov; var near = walls.Where(w => Geo.Dist(e.At, w.A, w.B, out _) < e.Far).ToList(); var ts = new List<double>(); int n = Math.Max(2, (int)Math.Ceiling(span / step)); for (int i = 0; i <= n; i++) ts.Add(span * i / n);
        foreach (var w in near) foreach (var p in new[] { w.A, w.B }) { double t = Math.Atan2(p.Y - e.At.Y, p.X - e.At.X) - a0; t -= Math.Floor(t / (Math.PI * 2)) * Math.PI * 2; foreach (double d in new[] { -1e-5, 1e-5 }) if (t + d > 0 && t + d < span) ts.Add(t + d); }
        var r = new List<P2>(); if (!all) r.Add(e.At); foreach (double t in ts.OrderBy(x => x)) { if (all && t > span - 1e-9) continue; double a = a0 + t; var u = new P2(Math.Cos(a), Math.Sin(a)); r.Add(e.At + u * Ray(e.At, u, near, e.Far)); } return Simplify(r, e.Far * 1e-4);
    }
    public static double Ray(P2 o, P2 u, IList<(P2 A, P2 B)> walls, double far) { double m = far; foreach (var w in walls) if (Geo.Hit(o, u, w.A, w.B - w.A, out double s, out double t) && s > 1e-9 && s < m && t >= -1e-9 && t <= 1 + 1e-9) m = s; return m; }
    /// <summary>这个点能不能被看到。</summary>
    public static bool Sees(Eye e, P2 p, IList<(P2 A, P2 B)> walls) { P2 d = p - e.At; double l = d.Len; if (l > e.Far || l < e.Near) return false; if (l < 1e-9) return true; if (e.Fov < Math.PI * 2 - 1e-6) { double t = Math.Atan2(d.Y, d.X) - e.Dir; t -= Math.Round(t / (Math.PI * 2)) * Math.PI * 2; if (Math.Abs(t) > e.Fov / 2 + 1e-9) return false; } return Ray(e.At, d * (1 / l), walls, l * 2) >= l - 1e-9; }
    /// <summary>去掉挨得太近的点和共线点，免得填充区域边太短。</summary>
    private static List<P2> Simplify(List<P2> p, double tol) { var r = new List<P2>(); foreach (var q in p) if (r.Count == 0 || (q - r[r.Count - 1]).Len > tol) r.Add(q); while (r.Count > 1 && (r[0] - r[r.Count - 1]).Len <= tol) r.RemoveAt(r.Count - 1); for (bool go = true; go && r.Count > 3;) { go = false; for (int i = 0; i < r.Count; i++) { P2 a = r[(i + r.Count - 1) % r.Count], b = r[(i + 1) % r.Count]; if (Geo.Dist(r[i], a, b, out _) < tol * 0.01) { r.RemoveAt(i); go = true; break; } } } return r; }
}
