namespace KaifaTools.StairRebar;

/// <summary>梯板里的一排钢筋：沿坡度方向从 S0 到 S1，离板底 H（中心），沿宽度排开。单位随输入。</summary>
internal sealed class Layer { public string Name = ""; public double S0, S1, H; public bool Main; public double From, To; }

internal static class StairRebarMath
{
    /// <summary>
    /// 梯板配筋布置。len 斜长，t 板厚（垂直于板底），cov 保护层，dm 主筋直径，dd 分布筋直径，la 上部筋伸进支座、lb 下部筋伸进支座，
    /// ratio 上部筋从支座伸出的长度占斜长的比例；ratio≥0.5 时上部通长。Main 为主筋（From/To 不用），否则是分布筋，从 From 排到 To。
    /// </summary>
    public static List<Layer> Lay(double len, double t, double cov, double dm, double dd, double la, double lb, double ratio)
    {
        if (t < 2 * cov + 2 * dm + 2 * dd) throw new Kit.KitException("梯板太薄，放不下两层钢筋。");
        double hb = cov + dm / 2, ht = t - cov - dm / 2; var r = new List<Layer> { new Layer { Name = "下部纵筋", Main = true, S0 = -lb, S1 = len + lb, H = hb }, new Layer { Name = "下部分布筋", H = hb + dm / 2 + dd / 2, From = 0, To = len } };
        double g = ht - dm / 2 - dd / 2;
        if (ratio >= 0.5) { r.Add(new Layer { Name = "上部通长筋", Main = true, S0 = -la, S1 = len + la, H = ht }); r.Add(new Layer { Name = "上部分布筋", H = g, From = 0, To = len }); }
        else if (ratio > 0) { r.Add(new Layer { Name = "下端支座上部筋", Main = true, S0 = -la, S1 = len * ratio, H = ht }); r.Add(new Layer { Name = "下端上部分布筋", H = g, From = 0, To = len * ratio }); r.Add(new Layer { Name = "上端支座上部筋", Main = true, S0 = len * (1 - ratio), S1 = len + la, H = ht }); r.Add(new Layer { Name = "上端上部分布筋", H = g, From = len * (1 - ratio), To = len }); }
        return r;
    }
    /// <summary>净长 l 上按不超过 s 排，返回根数。</summary>
    public static int Count(double l, double s) => (int)Math.Ceiling(l / s - 1e-6) + 1;
}
