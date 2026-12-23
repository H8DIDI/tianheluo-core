namespace KaifaTools.PrecastSplit;

/// <summary>一条边按最大宽度拆块，中间留接缝。</summary>
internal static class SplitMath
{
    /// <summary>总长 len，块宽不超过 max，块间留 gap。even 等分；否则先放整块，最后一块小于 min 时和前一块平分。返回每块的起止。</summary>
    public static List<(double A, double B)> Cut(double len, double max, double min, double gap, bool even, double mod)
    {
        var r = new List<(double, double)>(); if (len <= max + 0.5) { r.Add((0, len)); return r; } int n = (int)Math.Ceiling((len + gap - 0.5) / (max + gap)); var w = new double[n]; double net = len - (n - 1) * gap;
        if (even) { double e = net / n; if (mod > 0) e = Math.Floor(e / mod + 1e-9) * mod; for (int i = 0; i < n; i++) w[i] = e; w[n - 1] = net - e * (n - 1); if (w[n - 1] > max + 0.5) for (int i = 0; i < n; i++) w[i] = net / n; }
        else { for (int i = 0; i < n - 1; i++) w[i] = max; w[n - 1] = net - max * (n - 1); if (w[n - 1] < min) { double t = (w[n - 1] + max) / 2; w[n - 2] = w[n - 1] = t; } }
        double x = 0; foreach (double v in w) { r.Add((x, x + v)); x += v + gap; } return r;
    }
}
