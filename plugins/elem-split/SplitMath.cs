namespace KaifaTools.ElemSplit;

internal static class SplitMath
{
    /// <summary>[a,b] 被若干切点切开；离端点或上一个切点太近（小于 min）的切点不要。</summary>
    public static List<(double A, double B)> Cut(double a, double b, IEnumerable<double> cuts, double min)
    {
        var r = new List<(double, double)>(); double s = a;
        foreach (double c in cuts.OrderBy(x => x)) if (c - s >= min && b - c >= min) { r.Add((s, c)); s = c; }
        r.Add((s, b));
        return r;
    }
    /// <summary>[a,b] 扣掉若干区间后剩下的段，短于 min 的丢掉。</summary>
    public static List<(double A, double B)> Remove(double a, double b, IEnumerable<(double A, double B)> gaps, double min)
    {
        var r = new List<(double, double)>(); double s = a;
        foreach (var (x, y) in gaps.OrderBy(g => g.A)) { if (x > s) { if (Math.Min(x, b) - s >= min) r.Add((s, Math.Min(x, b))); } s = Math.Max(s, y); if (s >= b) break; }
        if (b - s >= min) r.Add((s, b));
        return r;
    }
}
