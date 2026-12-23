using KaifaTools.Kit;

namespace KaifaTools.ArchMaker;

/// <summary>拱券拱石分块，mm。X 沿跨度（中心 0），Y 是高度（起拱线 0）。</summary>
internal static class ArchMath
{
    public static readonly string[] Kinds = { "半圆拱", "平圆弧拱（按矢高）", "尖拱（两圆心）", "椭圆拱", "平拱（楔形砖）" };
    internal sealed class Set { public int Kind; public double Span = 2000, Rise = 600, T = 300, Gap = 10, Key = 0; public int N = 15; }
    internal readonly struct Stone { public readonly List<P2> Pts; public readonly bool Key; public Stone(List<P2> p, bool k) { Pts = p; Key = k; } }

    /// <summary>内弧线上按弧长均分的点（密化），连同外法线。</summary>
    private static List<(P2 P, P2 N)> Curve(Set s)
    {
        double a = s.Span / 2, f = s.Kind == 0 ? a : s.Rise; var l = new List<(P2, P2)>(); const int M = 720; if (f <= 0) throw new KitException("矢高要大于 0。");
        if (s.Kind <= 1) { double R = (a * a + f * f) / (2 * f), cy = f - R, h = f > R ? Math.PI - Math.Asin(Math.Min(1, a / R)) : Math.Asin(Math.Min(1, a / R)); for (int i = 0; i <= M; i++) { double t = -h + 2 * h * i / M; var n = new P2(Math.Sin(t), Math.Cos(t)); l.Add((new P2(R * n.X, cy + R * n.Y), n)); } }
        else if (s.Kind == 2) { if (f < a) throw new KitException("尖拱的矢高不能小于半跨。"); double R = (a * a + f * f) / (2 * a), cx = R - a, e = Math.Acos(cx / R); for (int i = 0; i <= M / 2; i++) { double t = e * i / (M / 2.0); var n = new P2(-Math.Cos(t), Math.Sin(t)); l.Add((new P2(cx + R * n.X, R * n.Y), n)); } for (int i = M / 2; i >= 0; i--) { var (p, n) = l[i]; if (i == M / 2) { l[i] = (p, new P2(0, 1)); continue; } l.Add((new P2(-p.X, p.Y), new P2(-n.X, n.Y))); } }
        else for (int i = 0; i <= M; i++) { double t = Math.PI - Math.PI * i / M; l.Add((new P2(a * Math.Cos(t), f * Math.Sin(t)), new P2(Math.Cos(t) / a, Math.Sin(t) / f).Unit())); }
        return l;
    }

    public static List<Stone> Make(Set s)
    {
        int n = s.N % 2 == 0 ? s.N + 1 : s.N; var res = new List<Stone>(); if (s.T <= 0 || n < 3) throw new KitException("拱厚要大于 0，块数至少 3。");
        if (s.Kind == 4)
        {   // 平拱：下平上平，砖缝都指向跨中下方的一点（两端倾斜约 60°）
            double a = s.Span / 2, c = a * Math.Tan(Math.PI / 3), w = s.Span / n; for (int i = 0; i < n; i++) { double x0 = -a + i * w + s.Gap / 2, x1 = x0 + w - s.Gap, k = (c + s.T) / c; res.Add(new Stone(new List<P2> { new P2(x0, 0), new P2(x1, 0), new P2(x1 * k, s.T + (i == n / 2 ? s.Key : 0)), new P2(x0 * k, s.T + (i == n / 2 ? s.Key : 0)) }, i == n / 2)); } return res;
        }
        var cv = Curve(s); var len = new List<double> { 0 }; for (int i = 1; i < cv.Count; i++) len.Add(len[i - 1] + (cv[i].P - cv[i - 1].P).Len); double L = len[len.Count - 1]; if (L / n - s.Gap < 20) throw new KitException("块数太多，拱石太薄。");
        (P2 P, P2 N) At(double d) { int j = 1; while (j < len.Count - 1 && len[j] < d) j++; double t = Math.Max(0, Math.Min(1, (d - len[j - 1]) / (len[j] - len[j - 1]))); return (cv[j - 1].P + (cv[j].P - cv[j - 1].P) * t, (cv[j - 1].N + (cv[j].N - cv[j - 1].N) * t).Unit()); }
        for (int i = 0; i < n; i++)
        {
            double d0 = L * i / n + (i > 0 ? s.Gap / 2 : 0), d1 = L * (i + 1) / n - (i < n - 1 ? s.Gap / 2 : 0); bool key = i == n / 2; double t = s.T + (key ? s.Key : 0); int k = Math.Max(2, (int)Math.Ceiling((d1 - d0) / 60)); if (k % 2 == 1) k++; var q = Enumerable.Range(0, k + 1).Select(j => At(d0 + (d1 - d0) * j / k)).ToList(); var pts = q.Select(x => x.P).ToList(); pts.AddRange(Enumerable.Reverse(q).Select(x => x.P + x.N * t)); if (Geo.Area(pts) < 0) pts.Reverse(); res.Add(new Stone(Geo.Clean(pts, 0.5), key));
        }
        return res;
    }
}
