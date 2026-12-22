using KaifaTools.Kit;

namespace KaifaTools.SweepBuild;

/// <summary>常用断面，单位 mm。原点在净空底面中线（挡墙、散水等在靠线一侧的地面处），x 向右、y 向上。第一条环是外轮廓，其余是孔。</summary>
internal static class Sections
{
    private static List<P2> Rect(double x0, double y0, double x1, double y1) => new List<P2> { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) };

    /// <summary>箱涵、管廊：cells 是各孔净宽；haunch 是内侧倒角。</summary>
    public static List<List<P2>> Box(IList<double> cells, double h, double top, double bottom, double side, double mid, double haunch, double cushion)
    {
        double w = cells.Sum() + mid * (cells.Count - 1), x = -w / 2; var r = new List<List<P2>> { Rect(-w / 2 - side, -bottom - cushion, w / 2 + side, h + top) }; if (cushion > 0) r[0] = Rect(-w / 2 - side, -bottom, w / 2 + side, h + top);
        foreach (double c in cells)
        {
            double k = Math.Min(haunch, Math.Min(c, h) / 2.5), a = x, b = x + c; x = b + mid;
            r.Add(k < 1 ? Rect(a, 0, b, h) : new List<P2> { new P2(a + k, 0), new P2(b - k, 0), new P2(b, k), new P2(b, h - k), new P2(b - k, h), new P2(a + k, h), new P2(a, h - k), new P2(a, k) });
        }
        return r;
    }

    /// <summary>直墙半圆拱隧道：净宽 b、直墙高 hw，拱是圆弧，矢高 f。</summary>
    public static List<List<P2>> Arch(double b, double hw, double f, double t, double bottom, int n = 24)
    {
        List<P2> Loop(double e, double y0)
        {
            double w = b / 2 + e, rise = f + e, rad = (w * w + rise * rise) / (2 * rise), cy = hw + rise - rad, a0 = Math.Atan2(hw - cy, w); var l = new List<P2> { new P2(-w, y0), new P2(w, y0) };
            for (int i = 0; i <= n; i++) { double a = a0 + (Math.PI - 2 * a0) * i / n; l.Add(new P2(rad * Math.Cos(a), cy + rad * Math.Sin(a))); } return Geo.Clean(l, 0.01);
        }
        return new List<List<P2>> { Loop(t, -bottom), Loop(0, 0) };
    }

    /// <summary>圆形（隧道、圆管、顶管），内径 d，壁厚 t，原点在内底。</summary>
    public static List<List<P2>> Ring(double d, double t, int n = 36) { List<P2> C(double r) => Enumerable.Range(0, n).Select(i => new P2(r * Math.Cos(2 * Math.PI * i / n), d / 2 + r * Math.Sin(2 * Math.PI * i / n))).ToList(); return new List<List<P2>> { C(d / 2 + t), C(d / 2) }; }

    /// <summary>重力式挡墙：原点在墙前地面，墙在线的右侧；埋深 e，墙面直立，背坡 1:m（每高 1 宽 m）。</summary>
    public static List<List<P2>> Gravity(double h, double e, double top, double m) => new List<List<P2>> { new List<P2> { new P2(0, -e), new P2(top + (h + e) * m, -e), new P2(top, h), new P2(0, h) } };

    /// <summary>悬臂式挡墙：墙趾 toe、墙踵 heel、底板厚 b、墙身上下厚 t1/t2。</summary>
    public static List<List<P2>> Cantilever(double h, double e, double toe, double heel, double b, double t1, double t2) => new List<List<P2>> { new List<P2> { new P2(-toe, -e), new P2(t2 + heel, -e), new P2(t2 + heel, -e + b), new P2(t2, -e + b), new P2(t1, h), new P2(0, h), new P2(0, -e + b), new P2(-toe, -e + b) } };

    /// <summary>散水：宽 w、坡度 i%、厚 t，从线往右倾斜。</summary>
    public static List<List<P2>> Apron(double w, double i, double t) { double d = w * i / 100; return new List<List<P2>> { new List<P2> { new P2(0, -t), new P2(w, -t - d), new P2(w, -d), new P2(0, 0) } }; }

    /// <summary>U 形排水沟，净宽 w、净深 d，壁厚 t，底厚 b，原点在沟顶中线。</summary>
    public static List<List<P2>> Ditch(double w, double d, double t, double b) => new List<List<P2>> { new List<P2> { new P2(-w / 2 - t, -d - b), new P2(w / 2 + t, -d - b), new P2(w / 2 + t, 0), new P2(w / 2, 0), new P2(w / 2, -d), new P2(-w / 2, -d), new P2(-w / 2, 0), new P2(-w / 2 - t, 0) } };

    /// <summary>梯形明渠衬砌：底宽 w、深 d、边坡 1:m、厚 t。</summary>
    public static List<List<P2>> Canal(double w, double d, double m, double t) { double s = t * Math.Sqrt(1 + m * m); return new List<List<P2>> { new List<P2> { new P2(-w / 2 - d * m - s, 0), new P2(-w / 2 - s + t * m, -d - t), new P2(w / 2 + s - t * m, -d - t), new P2(w / 2 + d * m + s, 0), new P2(w / 2 + d * m, 0), new P2(w / 2, -d), new P2(-w / 2, -d), new P2(-w / 2 - d * m, 0) } }; }

    /// <summary>路缘石：宽 w、总高 h、露出 up、倒角 c；原点在路面。</summary>
    public static List<List<P2>> Kerb(double w, double h, double up, double c) => new List<List<P2>> { new List<P2> { new P2(0, up - h), new P2(w, up - h), new P2(w, up), new P2(c, up), new P2(0, up - c) } };

    /// <summary>断面净面积 mm²。</summary>
    public static double Net(List<List<P2>> s) => Math.Abs(Geo.Area(s[0])) - s.Skip(1).Sum(l => Math.Abs(Geo.Area(l)));

    /// <summary>把折线按长度分段：每段长 seg，段间缝 gap；返回每段的点（起点、经过的折点、终点）里程区间。</summary>
    public static List<(double A, double B)> Split(double len, double seg, double gap) { var r = new List<(double, double)>(); if (seg <= 0 || seg >= len) { r.Add((0, len)); return r; } for (double a = 0; a < len - 1e-6; a += seg + gap) r.Add((a, Math.Min(len, a + seg))); if (r.Count > 1 && r[r.Count - 1].Item2 - r[r.Count - 1].Item1 < seg * 0.1) { var l = r[r.Count - 1]; r.RemoveAt(r.Count - 1); r[r.Count - 1] = (r[r.Count - 1].Item1, l.Item2); } return r; }
}
