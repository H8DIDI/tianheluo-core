using KaifaTools.Kit;

namespace KaifaTools.TopoFit;

/// <summary>一块平整场地：轮廓和设计标高（单位一致即可）。</summary>
internal sealed class Pad { public List<P2> Loop = new List<P2>(); public double Z; }

/// <summary>场地平整的纯计算，不碰 Revit。</summary>
internal static class GradeMath
{
    /// <summary>
    /// 放坡后的地面高度：场地里面是设计标高，外面按 1:n 与原地面相接。
    /// n 是水平比垂直，挖方、填方可以不同。
    /// </summary>
    public static double Z(P2 p, double old, IList<Pad> pads, double cut, double fill)
    {
        double best = double.MaxValue, z = old;
        foreach (var a in pads)
        {
            if (Geo.Inside(p, a.Loop)) return a.Z;
            double d = Geo.Dist(p, a.Loop);
            if (d < best) { best = d; z = Math.Min(Math.Max(old, a.Z - d / fill), a.Z + d / cut); }
        }
        return z;
    }

    /// <summary>把轮廓加密到每段不超过 step。</summary>
    public static List<P2> Dense(IList<P2> loop, double step)
    {
        var r = new List<P2>();
        for (int i = 0; i < loop.Count; i++)
        {
            P2 a = loop[i], b = loop[(i + 1) % loop.Count]; int n = Math.Max(1, (int)Math.Ceiling((b - a).Len / step - 1e-6));
            for (int k = 0; k < n; k++) r.Add(a + (b - a) * ((double)k / n));
        }
        return r;
    }

    /// <summary>新地形的点：原有的点改高度，再补上场地边线和坡脚（坡顶）线。</summary>
    public static List<(P2 P, double Z)> Points(IList<(P2 P, double Z)> old, Func<P2, double?> ground, IList<Pad> pads, double cut, double fill, double step)
    {
        var res = new List<(P2 P, double Z)>(); var seen = new HashSet<(long, long)>(); double tol = step / 20;
        void Add(P2 p, double z) { if (seen.Add(((long)Math.Round(p.X / tol), (long)Math.Round(p.Y / tol)))) res.Add((p, z)); }
        foreach (var a in pads)
        {
            var q = Dense(a.Loop, step); double sign = Geo.Area(a.Loop) >= 0 ? -1 : 1;
            foreach (var p in q) Add(p, a.Z);
            for (int i = 0; i < q.Count; i++)
            {
                P2 u = (q[i] - q[(i + q.Count - 1) % q.Count]).Unit(), v = (q[(i + 1) % q.Count] - q[i]).Unit(), n = ((u.Left + v.Left) * sign).Unit();
                if (n.Len < 0.5) continue;
                if (Toe(q[i], n, a.Z, ground, cut, fill, step / 4) is not { } t) continue;
                // 落在别的场地里，或者离别的场地更近，就由那一块来定
                if (pads.Any(b => b != a && (Geo.Inside(t.P, b.Loop) || Geo.Dist(t.P, b.Loop) < Geo.Dist(t.P, a.Loop)))) continue;
                Add(t.P, t.Z);
            }
        }
        foreach (var (p, z) in old) Add(p, Z(p, z, pads, cut, fill));
        return res;
    }

    /// <summary>从场地边往外走，找到放坡和原地面相交的地方。走出地形还没相交就返回 null。</summary>
    public static (P2 P, double Z)? Toe(P2 p, P2 dir, double z, Func<P2, double?> ground, double cut, double fill, double step)
    {
        if (ground(p) is not { } g0 || Math.Abs(g0 - z) < 1e-9) return null;
        bool up = g0 > z; double k = up ? 1 / cut : -1 / fill, last = 0;
        for (int i = 1; i <= 4000; i++)
        {
            double s = i * step; if (ground(p + dir * s) is not { } g) return null;
            double diff = z + k * s - g;
            if (up ? diff < 0 : diff > 0) { last = s; continue; }
            double lo = last, hi = s;
            for (int j = 0; j < 30; j++) { double m = (lo + hi) / 2; if (ground(p + dir * m) is not { } gm) return null; double e = z + k * m - gm; if (up ? e < 0 : e > 0) lo = m; else hi = m; }
            return (p + dir * hi, z + k * hi);
        }
        return null;
    }

    /// <summary>两个地面之间的挖方、填方体积（网格取中点）。</summary>
    public static (double Cut, double Fill) Volume(Func<P2, double?> old, Func<P2, double?> now, P2 min, P2 max, double cell)
    {
        double c = 0, f = 0;
        for (double x = min.X + cell / 2; x < max.X; x += cell)
            for (double y = min.Y + cell / 2; y < max.Y; y += cell)
                if (old(new P2(x, y)) is { } a && now(new P2(x, y)) is { } b) { if (a > b) c += a - b; else f += b - a; }
        return (c * cell * cell, f * cell * cell);
    }
}
