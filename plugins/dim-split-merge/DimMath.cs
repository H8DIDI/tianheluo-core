// 尺寸拆分合并的纯计算：不引用 Revit，离线测试在 tests/GapToolsTest。所有位置都是沿尺寸线方向的一维坐标（英尺）。
namespace KaifaTools.DimSplitMerge;

/// <summary>尺寸的一段：起止位置和手填的文字。</summary>
internal sealed class Seg
{
    public double A, B;
    public string[] Texts = Array.Empty<string>();      // 前缀、后缀、上方、下方、替换
    public double Length => B - A;
}

internal static class DimMath
{
    public const double Tol = 1e-4;      // 约 0.03 mm

    /// <summary>连续尺寸各段首尾相接，取出全部界线位置（从小到大）。</summary>
    public static List<double> Marks(IEnumerable<Seg> segs)
    {
        var all = segs.SelectMany(s => new[] { s.A, s.B }).OrderBy(x => x).ToList();
        var res = new List<double>();
        foreach (double x in all) if (res.Count == 0 || x - res[res.Count - 1] > Tol) res.Add(x);
        return res;
    }

    /// <summary>
    /// 求每个参照在尺寸线上的位置。Revit 给的参照顺序不一定和段的顺序一致，所以拿第 0 个参照分别和其它参照试标一次，
    /// mids[i] 是第 0 个与第 i+1 个参照之间尺寸段的中点；marks 是原尺寸的全部界线位置。
    /// p0 + Σ(2·mid − p0) = Σmarks，解出 p0，其余随之确定。对不上返回 null。
    /// </summary>
    public static double[]? Solve(IList<double> mids, IList<double> marks)
    {
        int n = mids.Count;
        if (marks.Count != n + 1 || n < 2) return null;
        double p0 = (2 * mids.Sum() - marks.Sum()) / (n - 1);
        var p = new double[n + 1];
        p[0] = p0;
        for (int i = 0; i < n; i++) p[i + 1] = 2 * mids[i] - p0;
        var left = marks.ToList();
        foreach (double x in p)
        {
            int k = left.FindIndex(m => Math.Abs(m - x) < Tol * 5);
            if (k < 0) return null;
            left.RemoveAt(k);
        }
        return p;
    }

    /// <summary>离点击位置最近的中间界线（两头的不算）。只有一段时返回 -1。</summary>
    public static int NearestInner(IList<double> marks, double x)
    {
        int best = -1;
        for (int i = 1; i < marks.Count - 1; i++) if (best < 0 || Math.Abs(marks[i] - x) < Math.Abs(marks[best] - x)) best = i;
        return best;
    }

    /// <summary>新尺寸的段和预期的界线是否一致。</summary>
    public static bool SameMarks(IList<double> got, IList<double> want) =>
        got.Count == want.Count && got.Zip(want, (a, b) => Math.Abs(a - b) < Tol * 5).All(x => x);

    /// <summary>找和 [a,b] 完全重合的原尺寸段，用来带文字过去。</summary>
    public static Seg? Match(IEnumerable<Seg> segs, double a, double b) =>
        segs.FirstOrDefault(s => Math.Abs(s.A - a) < Tol * 5 && Math.Abs(s.B - b) < Tol * 5);
}
