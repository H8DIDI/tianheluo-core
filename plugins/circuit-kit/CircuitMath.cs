using KaifaTools.Kit;

namespace KaifaTools.CircuitKit;

internal static class CircuitMath
{
    /// <summary>从 start 出发，每次去最近的一个，返回访问顺序（下标）。</summary>
    public static List<int> Chain(P2 start, IList<P2> pts)
    {
        var rest = Enumerable.Range(0, pts.Count).ToList(); var res = new List<int>(); P2 at = start;
        while (rest.Count > 0) { int i = rest.OrderBy(k => (pts[k] - at).Len).First(); rest.Remove(i); res.Add(i); at = pts[i]; }
        return res;
    }

    /// <summary>「A×3、B×2」：按数量从多到少，同数量按名称。</summary>
    public static string Count(IEnumerable<string> names) =>
        string.Join("、", names.GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}×{g.Count()}"));

    /// <summary>按位置蛇形排好后，每 n 个一组。</summary>
    public static List<List<int>> Split(IList<P2> pts, int n, double band)
    {
        var rows = Enumerable.Range(0, pts.Count).GroupBy(i => (long)Math.Floor(pts[i].Y / band)).OrderByDescending(g => g.Key).ToList();
        var ord = rows.SelectMany((g, k) => k % 2 == 0 ? g.OrderBy(i => pts[i].X) : g.OrderByDescending(i => pts[i].X)).ToList();
        return ord.Select((v, i) => (v, i)).GroupBy(x => x.i / n).Select(g => g.Select(x => x.v).ToList()).ToList();
    }

    /// <summary>圆弧导线的中间点：弦中点往左偏 k 倍弦长。</summary>
    public static P2 Mid(P2 a, P2 b, double k) => (a + b) * 0.5 + (b - a).Left * k;
}
