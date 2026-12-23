namespace KaifaTools.UnitPlan;

/// <summary>户型命名和面积分摊。</summary>
internal static class UnitMath
{
    internal sealed class Room { public string Unit = "", Name = ""; public double Area; }
    private static bool Has(string s, string keys) => keys.Split('|').Any(s.Contains);
    /// <summary>房间属于：0 室，1 厅，2 厨，3 卫，4 阳台，5 其他。</summary>
    public static int Kind(string n) => Has(n, "阳台|露台|飞机位") ? 4 : Has(n, "卫|厕|盥洗|浴") ? 3 : Has(n, "厨") ? 2 : Has(n, "厅|起居") ? 1 : Has(n, "卧|书房|儿童房|老人房|保姆|佣人|客房|次卧|主卧") ? 0 : 5;
    public static string Label(IEnumerable<string> names) { var k = new int[6]; foreach (var n in names) k[Kind(n)]++; return $"{k[0]}室{k[1]}厅{k[2]}厨{k[3]}卫"; }
    /// <summary>套内（阳台按系数）、分摊公摊（按套内比例）、建筑面积。share 是要分摊的公共面积。</summary>
    public static List<(string Unit, string Label, double Inner, double Balcony, double Share, double Build, double Rate)> Sum(IEnumerable<Room> rs, double balcony, double wall, double share)
    {
        var u = rs.GroupBy(r => r.Unit).Select(g => (g.Key, L: Label(g.Select(r => r.Name)), In: g.Where(r => Kind(r.Name) != 4).Sum(r => r.Area) * (1 + wall), Ba: g.Where(r => Kind(r.Name) == 4).Sum(r => r.Area) * balcony)).ToList(); double t = u.Sum(x => x.In + x.Ba);
        return u.Select(x => { double s = t > 0 ? share * (x.In + x.Ba) / t : 0, b = x.In + x.Ba + s; return (x.Key, x.L, x.In, x.Ba, s, b, b > 0 ? (x.In + x.Ba) / b : 0); }).ToList();
    }
}
