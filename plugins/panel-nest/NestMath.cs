namespace KaifaTools.PanelNest;

/// <summary>矩形板材排料：一刀切（每次切到头），可旋转。长度 mm。</summary>
internal static class NestMath
{
    internal sealed class Part { public string Name = ""; public double W, H; public bool Turn = true; }
    internal readonly struct Put { public readonly int I; public readonly double X, Y, W, H; public readonly bool Turned; public Put(int i, double x, double y, double w, double h, bool t) { I = i; X = x; Y = y; W = w; H = h; Turned = t; } }
    internal sealed class Board { public double W, H; public List<Put> Puts = new List<Put>(); public List<(double X, double Y, double W, double H)> Free = new List<(double, double, double, double)>(); public double Used => Puts.Sum(p => p.W * p.H) / (W * H); }

    /// <summary>几种排序和切法都试一遍，取用板最少、最后一张最空的方案。放不进整板的返回在 left。</summary>
    public static (List<Board> Boards, List<int> Left) Run(IList<Part> parts, double w, double h, double kerf, double trim)
    {
        double bw = w - 2 * trim, bh = h - 2 * trim; var left = Enumerable.Range(0, parts.Count).Where(i => !Fits(parts[i], bw, bh)).ToList(); var ok = Enumerable.Range(0, parts.Count).Except(left).ToList(); List<Board>? best = null;
        var orders = new Func<Part, double>[] { p => p.W * p.H, p => Math.Max(p.W, p.H) * 1e5 + Math.Min(p.W, p.H), p => p.H * 1e5 + p.W, p => p.W * 1e5 + p.H, p => p.W + p.H }; int cnt = parts.Count > 1500 ? 2 : orders.Length;
        foreach (var o in orders.Take(cnt)) foreach (bool longCut in new[] { true, false }) { var b = Try(parts, ok.OrderByDescending(i => o(parts[i])).ToList(), w, h, kerf, trim, longCut); if (best is null || b.Count < best.Count || b.Count == best.Count && b.Count > 0 && b.Min(x => x.Used) < best.Min(x => x.Used) - 1e-9) best = b; }
        return (best ?? new List<Board>(), left);
    }
    private static bool Fits(Part p, double w, double h) => p.W <= w + 0.01 && p.H <= h + 0.01 || p.Turn && p.H <= w + 0.01 && p.W <= h + 0.01;
    private static List<Board> Try(IList<Part> ps, List<int> order, double w, double h, double kerf, double trim, bool longCut)
    {
        var r = new List<Board>(); foreach (int i in order)
        {
            var p = ps[i]; Board? bb = null; int bf = -1; bool bt = false; double bs = double.MaxValue;
            foreach (var b in r) for (int f = 0; f < b.Free.Count; f++) for (int t = 0; t < (p.Turn ? 2 : 1); t++) { double pw = t == 0 ? p.W : p.H, ph = t == 0 ? p.H : p.W; var q = b.Free[f]; if (pw > q.W + 0.01 || ph > q.H + 0.01) continue; double s = Math.Min(q.W - pw, q.H - ph) + (q.W * q.H - pw * ph) * 1e-7; if (s < bs) { bs = s; bb = b; bf = f; bt = t == 1; } }
            if (bb is null) { bb = new Board { W = w, H = h }; bb.Free.Add((trim, trim, w - 2 * trim, h - 2 * trim)); r.Add(bb); bf = 0; bt = !(p.W <= w - 2 * trim + 0.01 && p.H <= h - 2 * trim + 0.01); }
            var fr = bb.Free[bf]; bb.Free.RemoveAt(bf); double W = bt ? p.H : p.W, H = bt ? p.W : p.H; bb.Puts.Add(new Put(i, fr.X, fr.Y, W, H, bt)); double rw = fr.W - W - kerf, rh = fr.H - H - kerf; bool vert = longCut ? rw * fr.H >= rh * fr.W : rw * fr.H < rh * fr.W;
            if (vert) { if (rw > 1) bb.Free.Add((fr.X + W + kerf, fr.Y, rw, fr.H)); if (rh > 1) bb.Free.Add((fr.X, fr.Y + H + kerf, W, rh)); } else { if (rh > 1) bb.Free.Add((fr.X, fr.Y + H + kerf, fr.W, rh)); if (rw > 1) bb.Free.Add((fr.X + W + kerf, fr.Y, rw, H)); }
        }
        return r;
    }
}
