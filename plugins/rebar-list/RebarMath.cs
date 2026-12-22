using KaifaTools.Kit;

namespace KaifaTools.RebarList;

internal static class RebarMath
{
    /// <summary>同一种钢筋的判断键：各段长度和折角按 step 取整，正着反着读都一样。pts 是三维折线点（毫米）。</summary>
    public static string Key(double dia, IList<(double X, double Y, double Z)> p, double step)
    {
        var len = new List<long>(); var ang = new List<long>();
        for (int i = 1; i < p.Count; i++) len.Add((long)Math.Round(Dist(p[i], p[i - 1]) / Math.Max(step, 0.1)));
        for (int i = 1; i < p.Count - 1; i++) { var u = Sub(p[i], p[i - 1]); var v = Sub(p[i + 1], p[i]); double c = (u.X * v.X + u.Y * v.Y + u.Z * v.Z) / Math.Max(1e-9, Len(u) * Len(v)); ang.Add((long)Math.Round(Math.Acos(Math.Max(-1, Math.Min(1, c))) * 180 / Math.PI)); }
        string f = string.Join(",", len) + "/" + string.Join(",", ang), b = string.Join(",", Enumerable.Reverse(len)) + "/" + string.Join(",", Enumerable.Reverse(ang));
        return $"{dia:0.#}|{(string.CompareOrdinal(f, b) <= 0 ? f : b)}";
    }
    public static double Dist((double X, double Y, double Z) a, (double X, double Y, double Z) b) => Len(Sub(a, b));
    private static (double X, double Y, double Z) Sub((double X, double Y, double Z) a, (double X, double Y, double Z) b) => (a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    private static double Len((double X, double Y, double Z) a) => Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);

    /// <summary>把三维折线摊到它自己的平面上：最长的一段放平。</summary>
    public static List<P2> Flat(IList<(double X, double Y, double Z)> p)
    {
        int k = Enumerable.Range(1, p.Count - 1).OrderByDescending(i => Dist(p[i], p[i - 1])).First(); var u = Sub(p[k], p[k - 1]); double lu = Len(u); u = (u.X / lu, u.Y / lu, u.Z / lu);
        double D((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z; var best = (X: 0.0, Y: 0.0, Z: 0.0);
        foreach (var q in p) { var w = Sub(q, p[k]); double t = D(w, u); w = (w.X - u.X * t, w.Y - u.Y * t, w.Z - u.Z * t); if (Len(w) > Len(best) + 1e-6) best = w; }
        double lv = Len(best); if (lv > 1e-6) best = (best.X / lv, best.Y / lv, best.Z / lv); return p.Select(q => { var w = Sub(q, p[k - 1]); return new P2(D(w, u), D(w, best)); }).ToList();
    }

    /// <summary>缩放到 w×h 的框里居中，太扁的形状保证弯折看得见。</summary>
    public static List<P2> Fit(IList<P2> p, double w, double h)
    {
        double x0 = p.Min(q => q.X), x1 = p.Max(q => q.X), y0 = p.Min(q => q.Y), y1 = p.Max(q => q.Y), kx = x1 - x0 > 1e-6 ? w / (x1 - x0) : 1, ky = y1 - y0 > 1e-6 ? h / (y1 - y0) : 1, k = Math.Min(kx, ky); double sx = Math.Min(kx, k * 1.0), sy = y1 - y0 > 1e-6 ? Math.Max(k, Math.Min(ky, h * 0.35 / (y1 - y0))) : k;
        return p.Select(q => new P2((q.X - (x0 + x1) / 2) * sx, (q.Y - (y0 + y1) / 2) * sy)).ToList();
    }
}
