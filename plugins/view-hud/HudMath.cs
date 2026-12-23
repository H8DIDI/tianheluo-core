using KaifaTools.Kit;

namespace KaifaTools.ViewHud;

/// <summary>轴线和当前可见范围的边在哪里相交。坐标是视图平面里的。</summary>
internal static class HudMath
{
    /// <summary>直线段裁到矩形里，返回两端；不经过就是 null。</summary>
    public static (P2 A, P2 B)? Clip(P2 a, P2 b, P2 lo, P2 hi) { double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y; foreach (var (p, q) in new[] { (-dx, a.X - lo.X), (dx, hi.X - a.X), (-dy, a.Y - lo.Y), (dy, hi.Y - a.Y) }) { if (Math.Abs(p) < 1e-12) { if (q < 0) return null; continue; } double r = q / p; if (p < 0) t0 = Math.Max(t0, r); else t1 = Math.Min(t1, r); if (t0 > t1) return null; } return (new P2(a.X + dx * t0, a.Y + dy * t0), new P2(a.X + dx * t1, a.Y + dy * t1)); }
    /// <summary>点离哪两条轴线最近，写成「1/A 东 1200 北 300」用的数据：带正负的垂直距离。</summary>
    public static double Side(P2 p, P2 a, P2 b) { var u = (b - a).Unit(); return (p - a).Dot(u.Left); }
}
