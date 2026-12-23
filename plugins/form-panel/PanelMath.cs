using KaifaTools.Kit;

namespace KaifaTools.FormPanel;

/// <summary>模板配板：把一条边分成标准宽度，剩下的归非标；再在矩形面上排板。</summary>
internal static class PanelMath
{
    public static double[] Sizes(string s) { var r = s.Split(new[] { ' ', ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries).Select(x => Csv.Num(x, out double v) && v > 0 ? v : throw new KitException($"标准尺寸「{x}」看不懂。")).Distinct().OrderByDescending(x => x).ToArray(); return r.Length > 0 ? r : throw new KitException("标准尺寸不能空着。"); }

    /// <summary>用标准尺寸拼出 len：先让非标余量最小，再让块数最少。返回各块尺寸（大的在前），最后一块可能是非标，step 是取整模数。</summary>
    public static List<double> Fit(double len, double[] std, double step = 5)
    {
        int n = (int)Math.Floor(len / step + 1e-6); if (n <= 0) return new List<double> { len }; var u = std.Select(s => (int)Math.Round(s / step)).Where(x => x > 0).Distinct().OrderByDescending(x => x).ToArray(); int big = u[0], pre = Math.Max(0, (n - 4 * big) / big), m = n - pre * big;      // 长的先铺满最大的，剩下一段求最优
        var best = new int[m + 1]; var from = new int[m + 1]; for (int i = 1; i <= m; i++) { best[i] = int.MaxValue; foreach (int s in u) if (s <= i && best[i - s] != int.MaxValue && best[i - s] + 1 < best[i]) { best[i] = best[i - s] + 1; from[i] = s; } }
        int k = m; while (k > 0 && best[k] == int.MaxValue) k--; var r = Enumerable.Repeat(big * step, pre).ToList(); for (int i = k; i > 0; i -= from[i]) r.Add(from[i] * step); r = r.OrderByDescending(x => x).ToList(); double rest = len - r.Sum(); if (rest > 0.5) r.Add(rest); return r;
    }

    internal readonly struct Panel { public readonly double X, Y, W, H; public readonly bool Std, Cut; public Panel(double x, double y, double w, double h, bool std, bool cut) { X = x; Y = y; W = w; H = h; Std = std; Cut = cut; } }
    /// <summary>面的轮廓（局部坐标，外轮廓加洞）铺板。wide 沿 X 的标准宽，tall 沿 Y 的标准长。落在洞里的不要，压着边界的标为要裁。</summary>
    public static List<Panel> Tile(IList<IList<P2>> loops, double[] wide, double[] tall)
    {
        double x0 = loops[0].Min(p => p.X), x1 = loops[0].Max(p => p.X), y0 = loops[0].Min(p => p.Y), y1 = loops[0].Max(p => p.Y); var r = new List<Panel>(); var ws = Fit(x1 - x0, wide); var hs = Fit(y1 - y0, tall); double x = x0;
        foreach (double w in ws) { double y = y0; foreach (double h in hs) { int inN = 0; const int N = 6; for (int i = 0; i < N; i++) for (int j = 0; j < N; j++) if (Geo.Inside(new P2(x + w * (i + 0.5) / N, y + h * (j + 0.5) / N), loops)) inN++; if (inN > 0) { bool std = wide.Any(s => Math.Abs(s - w) < 0.6) && tall.Any(s => Math.Abs(s - h) < 0.6); r.Add(new Panel(x, y, w, h, std, inN < N * N)); } y += h; } x += w; }
        return r;
    }
}
