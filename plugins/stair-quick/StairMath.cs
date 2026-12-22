namespace KaifaTools.StairQuick;

internal static class StairMath
{
    /// <summary>总踢面数：层高除以最大踢面高，向上取整；双跑要求偶数时补 1。</summary>
    public static int Risers(double height, double maxRiser, bool even) { int n = Math.Max(2, (int)Math.Ceiling(height / maxRiser - 1e-6)); return even && n % 2 == 1 ? n + 1 : n; }

    /// <summary>用步距公式 2 倍踢面加踏面核对，返回提示文字；没问题返回空。</summary>
    public static string Check(double riser, double tread)
    {
        double s = 2 * riser + tread; return s < 560 || s > 640 ? $"2×踢面＋踏面＝{s:0}，不在常用的 560–640 之间，走起来可能不舒服。" : "";
    }
}
