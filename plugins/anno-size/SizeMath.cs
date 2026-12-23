namespace KaifaTools.AnnoSize;

/// <summary>把字高归到给定的几档。</summary>
internal static class SizeMath
{
    /// <summary>就近归档；小于最小字高的先提到最小。差得一样时取大的。</summary>
    public static double Snap(double mm, IList<double> set, double min) { double v = Math.Max(mm, min); var ok = set.Where(x => x >= min - 1e-6).OrderBy(x => Math.Round(Math.Abs(x - v), 6)).ThenByDescending(x => x).ToList(); return ok.Count > 0 ? ok[0] : v; }
}
