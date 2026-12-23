using KaifaTools.Kit;

namespace KaifaTools.TowerCrane;

/// <summary>塔吊：起重性能、覆盖和群塔关系。长度 m，重量 t。</summary>
internal static class CraneMath
{
    /// <summary>性能表每行「幅度 m 起重量 t」，按幅度线性插值；小于第一行取第一行，超过臂长为 0。</summary>
    public static List<(double R, double T)> Table(IEnumerable<string> lines)
    {
        var l = new List<(double, double)>(); foreach (var s in lines) { var p = s.Split(new[] { ' ', '\t', ',', '，', '=' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length < 2 || !Csv.Num(p[0], out double r) || !Csv.Num(p[1], out double t) || r <= 0 || t <= 0) throw new KitException($"起重性能表这行看不懂：{s}"); l.Add((r, t)); }
        if (l.Count < 2) throw new KitException("起重性能表至少要两行。"); return l.OrderBy(x => x.Item1).ToList();
    }
    public static double Cap(IList<(double R, double T)> t, double r) { if (r <= t[0].R) return t[0].T; for (int i = 1; i < t.Count; i++) if (r <= t[i].R + 1e-9) return t[i - 1].T + (t[i].T - t[i - 1].T) * (r - t[i - 1].R) / (t[i].R - t[i - 1].R); return 0; }

    /// <summary>两台塔吊的关系（JGJ 196-2010 3.0.3、GB 5144）：塔身距离不小于低塔臂长 + 2 m；高塔最低部件和低塔最高部件垂直距离不小于 2 m。</summary>
    public static string Pair(double dist, double r1, double h1, double r2, double h2, double head)
    {
        bool first = h1 <= h2; double low = Math.Min(h1, h2), high = Math.Max(h1, h2), rLow = first ? r1 : r2; if (dist >= r1 + r2) return "不重叠"; if (dist < rLow + 2) return $"塔身太近，低塔臂端离高塔塔身只有 {dist - rLow:0.0} m，要不小于 2 m"; if (high - low < head + 2) return $"覆盖重叠，高差 {high - low:0.0} m 不够，要不小于 {head + 2:0.0} m"; return "覆盖重叠，高差够，吊装时要防碰撞";
    }

    /// <summary>塔吊外形示意，mm。</summary>
    public static BarList Shape(double x, double y, double z0, double hook, double reach, double tail, double head, double ang, double baseW)
    {
        var l = new BarList(); double w = 1800, top = z0 + hook * 1000, c = Math.Cos(ang), s = Math.Sin(ang); V3 P(double a, double b, double z) => new V3(x + a * c - b * s, y + a * s + b * c, z);
        l.Box("塔吊基础", x - baseW / 2, y - baseW / 2, z0 - 1400, x + baseW / 2, y + baseW / 2, z0); foreach (var (i, j) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }) l.Bar("塔身", P(i * w / 2, j * w / 2, z0), P(i * w / 2, j * w / 2, top), 140, 140); int n = Math.Max(1, (int)(hook * 1000 / 2800)); double st = hook * 1000 / n;
        var q = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }; for (int k = 0; k < n; k++) for (int e = 0; e < 4; e++) { var a = q[e]; var b = q[(e + 1) % 4]; bool f = (k + e) % 2 == 0; l.Rod("塔身", P((f ? a : b).Item1 * w / 2, (f ? a : b).Item2 * w / 2, z0 + k * st), P((f ? b : a).Item1 * w / 2, (f ? b : a).Item2 * w / 2, z0 + (k + 1) * st), 70); }
        double r = reach * 1000, t = tail * 1000, hh = head * 1000; foreach (int j in new[] { -1, 1 }) l.Bar("起重臂", P(-t, j * 600, top + 200), P(r, j * 600, top + 200), 120, 120); l.Bar("起重臂", P(0, 0, top + 1300), P(r, 0, top + 1300), 120, 120); int m = Math.Max(2, (int)(r / 2500)); for (int k = 0; k < m; k++) { double a = r * k / m, b = r * (k + 1) / m; foreach (int j in new[] { -1, 1 }) l.Rod("起重臂", k % 2 == 0 ? P(a, j * 600, top + 200) : P(a, 0, top + 1300), k % 2 == 0 ? P(b, 0, top + 1300) : P(b, j * 600, top + 200), 60); }
        l.Bar("塔帽", P(0, 0, top), P(0, 0, top + hh), 500, 500); l.Rod("拉杆", P(0, 0, top + hh), P(r * 0.65, 0, top + 1300), 60); l.Rod("拉杆", P(0, 0, top + hh), P(-t * 0.85, 0, top + 250), 60); l.Bar("平衡重", P(-t, 0, top - 1600), P(-t + 1500, 0, top - 1600), 1400, 2600); return l;
    }
}
