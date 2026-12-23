using KaifaTools.Kit;

namespace KaifaTools.EgressCheck;

/// <summary>疏散人数、疏散宽度和无障碍回转空间。不碰 Revit。</summary>
internal static class EgressMath
{
    // GB 50016 5.5.21：百人最小疏散净宽 m/百人（建筑层数 1–2 层、3 层、≥4 层；耐火等级一、二级）
    public static double Per100(int floors) => floors <= 2 ? 0.65 : floors == 3 ? 0.75 : 1.0;
    public static double Need(double people, double per100, double min) => Math.Max(people * per100 / 100, min);
    public const string Density = "办公 = 0.11\n会议 = 0.4\n商业|商铺|营业 = 0.43\n餐厅|餐饮 = 0.77\n教室 = 0.72\n阅览 = 0.5\n展厅|展览 = 0.75\n歌舞|KTV|放映 = 1.0\n客房|卧室 = 0.08\n健身 = 0.2\n走廊|走道|楼梯|卫生间|厕所|机房|电梯|管井|库房|储藏 = 0\n* = 0.1";

    /// <summary>多边形里能放下的最大圆：先按网格找，再在最好的点附近加密。返回圆心和半径。</summary>
    public static (P2 C, double R) Circle(IList<List<P2>> loops)
    {
        var all = loops.SelectMany(l => l).ToList(); double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y), st = Math.Max(x1 - x0, y1 - y0) / 30; var best = (C: new P2(x0, y0), R: -1.0);
        double D(P2 q) { if (!Geo.Inside(q, loops)) return -1; double m = double.MaxValue; foreach (var l in loops) for (int i = 0; i < l.Count; i++) { P2 a = l[i], b = l[(i + 1) % l.Count], v = b - a; double t = v.Dot(v) < 1e-12 ? 0 : Math.Max(0, Math.Min(1, (q - a).Dot(v) / v.Dot(v))); m = Math.Min(m, (q - (a + v * t)).Len); } return m; }
        for (double x = x0 + st / 2; x < x1; x += st) for (double y = y0 + st / 2; y < y1; y += st) { var q = new P2(x, y); double r = D(q); if (r > best.R) best = (q, r); }
        for (int k = 0; k < 6; k++) { st /= 2; var o = best.C; for (int i = -2; i <= 2; i++) for (int j = -2; j <= 2; j++) { var q = new P2(o.X + i * st, o.Y + j * st); double r = D(q); if (r > best.R) best = (q, r); } }
        return best;
    }
}
