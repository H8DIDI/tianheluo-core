using KaifaTools.Kit;

namespace KaifaTools.CloudTools;

/// <summary>点云的纯计算，不碰 Revit。</summary>
internal static class CloudMath
{
    /// <summary>
    /// 从每格最低点里去掉房子、树、车：一格如果比周围某一格高出「坡度×距离+容差」，就不当地面。
    /// 从近到远看 reach 圈，能去掉宽度在 2×reach 格以内的东西。
    /// </summary>
    public static List<(int X, int Y, double Z)> GroundCells(IDictionary<(int, int), double> low, double cell, double slope, double tol, int reach)
    {
        var r = new List<(int, int, double)>();
        foreach (var kv in low)
        {
            var (x, y) = kv.Key; bool ok = true;
            for (int i = -reach; i <= reach && ok; i++)
                for (int j = -reach; j <= reach && ok; j++)
                    if ((i != 0 || j != 0) && low.TryGetValue((x + i, y + j), out double z) && kv.Value - z > slope * cell * Math.Sqrt(i * i + j * j) + tol) ok = false;
            if (ok) r.Add((x, y, kv.Value));
        }
        return r;
    }

    /// <summary>一组偏差（正负都有）的统计：平均、标准差、最小、最大、在容差内的比例。</summary>
    public static (double Mean, double Sd, double Min, double Max, double In) Stat(IList<double> d, double tol)
    {
        double m = d.Average(), v = d.Sum(x => (x - m) * (x - m)) / d.Count;
        var s = d.OrderBy(x => x).ToList(); int k = (int)(s.Count * 0.01);      // 去掉头尾 1%，免得几个飞点把最大值带偏
        return (m, Math.Sqrt(v), s[k], s[s.Count - 1 - k], d.Count(x => Math.Abs(x) <= tol) / (double)d.Count);
    }
}
