namespace KaifaTools.TruckLoad;

/// <summary>装车：长方体按层码放，控制总重、总高、层数。mm、kg。</summary>
internal static class LoadMath
{
    internal sealed class Box { public string Name = ""; public double L, W, H, Kg; public int Order; }
    internal readonly struct Put { public readonly int I, Layer; public readonly double X, Y, Z, L, W; public Put(int i, int layer, double x, double y, double z, double l, double w) { I = i; Layer = layer; X = x; Y = y; Z = z; L = l; W = w; } }
    internal sealed class Truck { public List<Put> Puts = new List<Put>(); public double Kg, Top; public int Layers; public double Balance; internal double LayerH; internal List<(double X, double Y, double L, double W)> Free = new List<(double, double, double, double)>(); internal double LayerZ; }

    /// <summary>按安装顺序的倒序装（后装的先上车）；同一顺序里重的、大的先放。上层构件不超出下层码放的范围由人工确认。</summary>
    public static (List<Truck> T, List<int> Left) Run(IList<Box> bs, double len, double wid, double high, double maxKg, int maxLayer, double gap, double pad)
    {
        var res = new List<Truck>(); var left = new List<int>(); foreach (int i in Enumerable.Range(0, bs.Count).OrderByDescending(i => bs[i].Order).ThenByDescending(i => Math.Round(bs[i].L * bs[i].W / 1e6, 1)).ThenByDescending(i => bs[i].Kg))
        {
            var b = bs[i]; if (b.Kg > maxKg || b.H + pad > high || !(b.L <= len && b.W <= wid || b.W <= len && b.L <= wid)) { left.Add(i); continue; } if (res.Count > 0 && Place(res[res.Count - 1], b, i, len, wid, high, maxKg, maxLayer, gap, pad)) continue; bool ok = false; if (b.Order == 0) foreach (var t in res) if (Place(t, b, i, len, wid, high, maxKg, maxLayer, gap, pad)) { ok = true; break; } if (ok) continue; var n = new Truck(); New(n, len, wid, 0); res.Add(n); Place(n, b, i, len, wid, high, maxKg, maxLayer, gap, pad);
        }
        foreach (var t in res) t.Balance = t.Kg > 0 ? t.Puts.Sum(p => bs[p.I].Kg * (p.X + p.L / 2)) / t.Kg / len : 0.5; return (res, left);
    }
    private static void New(Truck t, double l, double w, double z) { t.Layers++; t.LayerZ = z; t.LayerH = 0; t.Free = new List<(double, double, double, double)> { (0, 0, l, w) }; }
    private static bool Place(Truck t, Box b, int i, double len, double wid, double high, double maxKg, int maxLayer, double gap, double pad)
    {
        if (t.Kg + b.Kg > maxKg) return false; for (int pass = 0; pass < 2; pass++)
        {
            int bf = -1; bool turn = false; double best = double.MaxValue; if (t.LayerZ + pad + b.H <= high) for (int f = 0; f < t.Free.Count; f++) for (int k = 0; k < 2; k++) { double l = k == 0 ? b.L : b.W, w = k == 0 ? b.W : b.L; var q = t.Free[f]; if (l > q.L + 0.01 || w > q.W + 0.01) continue; double s = q.X * 1e-3 + (q.W - w) + (k == 1 && b.L > b.W * 1.5 ? 1e5 : 0); if (s < best) { best = s; bf = f; turn = k == 1; } }
            if (bf >= 0) { var q = t.Free[bf]; t.Free.RemoveAt(bf); double l = turn ? b.W : b.L, w = turn ? b.L : b.W; t.Puts.Add(new Put(i, t.Layers, q.X, q.Y, t.LayerZ + pad, l, w)); t.Kg += b.Kg; t.LayerH = Math.Max(t.LayerH, pad + b.H); t.Top = Math.Max(t.Top, t.LayerZ + pad + b.H); double rl = q.L - l - gap, rw = q.W - w - gap; if (rl > 1) t.Free.Add((q.X + l + gap, q.Y, rl, q.W)); if (rw > 1) t.Free.Add((q.X, q.Y + w + gap, l, rw)); return true; }
            if (pass == 1 || t.Layers >= maxLayer || t.LayerH <= 0 || t.LayerZ + t.LayerH + pad + b.H > high) return false; New(t, len, wid, t.LayerZ + t.LayerH);
        }
        return false;
    }
}
