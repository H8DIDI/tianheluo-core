using KaifaTools.Kit;

namespace KaifaTools.SteelDetail;

/// <summary>工字形截面尺寸：高 H、宽 B、腹板厚 Tw、翼缘厚 Tf，Yc 是截面高度中心，Xc 是腹板中心。</summary>
internal sealed class ISec { public double H, B, Tw, Tf, Xc, Yc; }

internal static class SteelMath
{
    /// <summary>从截面轮廓（x 横向, y 高度方向）认出工字形；不是工字形返回 null。</summary>
    public static ISec? Read(IList<P2> p)
    {
        double x0 = p.Min(q => q.X), x1 = p.Max(q => q.X), y0 = p.Min(q => q.Y), y1 = p.Max(q => q.Y), h = y1 - y0, b = x1 - x0; var mid = Cross(p, y0 + h * 0.5, true); if (mid.Count != 2) return null; double tw = mid[1] - mid[0], xc = (mid[0] + mid[1]) / 2; if (tw > b * 0.5 || Math.Abs(xc - (x0 + x1) / 2) > b * 0.02) return null;
        var side = Cross(p, xc + (x1 - xc + tw / 2) * 0.55, false); if (side.Count != 4) return null; double tf = side[1] - side[0]; return tf > h * 0.3 ? null : new ISec { H = h, B = b, Tw = tw, Tf = tf, Xc = xc, Yc = (y0 + y1) / 2 };
    }
    /// <summary>轮廓和水平线 y=v（或竖线 x=v）的交点坐标，从小到大。</summary>
    public static List<double> Cross(IList<P2> p, double v, bool hor)
    {
        var r = new List<double>(); for (int i = 0; i < p.Count; i++) { P2 a = p[i], b = p[(i + 1) % p.Count]; double s = hor ? a.Y : a.X, t = hor ? b.Y : b.X; if (s > v == t > v) continue; double k = (v - s) / (t - s); r.Add(hor ? a.X + (b.X - a.X) * k : a.Y + (b.Y - a.Y) * k); } r.Sort(); return r;
    }
    /// <summary>一侧的加劲肋（右侧为正），内角按 r 切斜角；gap 是离翼缘边的退让。half 为半高肋（只到中间）。</summary>
    public static List<P2> Rib(ISec s, bool right, double gap, double r, bool half)
    {
        double a = s.Tw / 2, e = s.B / 2 - gap, y0 = half ? 0 : -(s.H / 2 - s.Tf), y1 = s.H / 2 - s.Tf; if (e - a <= r || y1 - y0 <= 2 * r) throw new KitException("截面太小，放不下加劲肋"); var l = new List<P2>(); void A(double x, double y) => l.Add(new P2(s.Xc + (right ? x : -x), s.Yc + y));
        if (r > 0 && !half) { A(a + r, y0); } else A(a, y0); A(e, y0); A(e, y1); if (r > 0) { A(a + r, y1); A(a, y1 - r); } else A(a, y1); if (r > 0 && !half) A(a, y0 + r); if (Geo.Area(l) < 0) l.Reverse(); return l;
    }
    /// <summary>端板螺栓孔位：两列 gauge，rows 行均布在上下边距 edge 之间。</summary>
    public static List<P2> Holes(double cx, double cy, double h, double gauge, int rows, double edge) => rows < 1 ? new List<P2>() : Enumerable.Range(0, rows).SelectMany(i => { double y = rows == 1 ? cy : cy - h / 2 + edge + (h - 2 * edge) * i / (rows - 1); return new[] { new P2(cx - gauge / 2, y), new P2(cx + gauge / 2, y) }; }).ToList();
}
