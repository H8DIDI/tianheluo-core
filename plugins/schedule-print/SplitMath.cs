namespace KaifaTools.SchedulePrint;

/// <summary>分好段的明细表在图纸上怎么排。</summary>
internal static class SplitMath
{
    /// <summary>一张图放几列：宽度 w、列距 g、可用宽度 W。</summary>
    public static int Columns(double w, double g, double W) => Math.Max(1, (int)Math.Floor((W + g) / (w + g) + 1e-9));
}
