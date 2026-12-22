namespace KaifaTools.StudFrame;

internal static class StudMath
{
    /// <summary>
    /// 竖龙骨中心位置：两端各一根、每个洞口两边各一根，其余从起点按间距排；离必放位置太近的省掉。
    /// 返回 (位置, 被哪个洞口打断，-1 表示通长)。
    /// </summary>
    public static List<(double X, int Hole)> Studs(double len, double step, double w, IList<(double A, double B)> holes)
    {
        var must = new List<double> { w / 2, len - w / 2 };
        foreach (var h in holes) { must.Add(h.A - w / 2); must.Add(h.B + w / 2); }
        must = must.Where(x => x >= w / 2 - 1e-6 && x <= len - w / 2 + 1e-6).OrderBy(x => x).ToList();
        for (int i = must.Count - 1; i > 0; i--) if (must[i] - must[i - 1] < w * 0.9) must.RemoveAt(i == must.Count - 1 ? i - 1 : i);
        var all = new List<double>(must); for (double x = step; x < len - w; x += step) if (must.All(m => Math.Abs(m - x) > w * 1.2)) all.Add(x);
        return all.OrderBy(x => x).Select(x => { int k = -1; for (int i = 0; i < holes.Count; i++) if (x > holes[i].A && x < holes[i].B) k = i; return (x, k); }).ToList();
    }

    /// <summary>区间 [a,b] 去掉若干洞后剩下的段。</summary>
    public static List<(double A, double B)> Minus(double a, double b, IEnumerable<(double A, double B)> holes, double min)
    {
        var r = new List<(double, double)>(); double p = a; foreach (var h in holes.OrderBy(h => h.A)) { if (h.B <= p) continue; if (h.A >= b) break; if (h.A - p > min) r.Add((p, h.A)); p = Math.Max(p, h.B); } if (b - p > min) r.Add((p, b)); return r;
    }
}
