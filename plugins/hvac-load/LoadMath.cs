using KaifaTools.Kit;

namespace KaifaTools.HvacLoad;

/// <summary>冷热负荷估算。不碰 Revit。</summary>
internal static class LoadMath
{
    public sealed class Rule { public string[] Keys = Array.Empty<string>(); public double Cool, Heat, Density, Fresh; }
    public const string Default = "办公|会议|OFFICE = 120 70 0.12 30\n商业|商铺|营业|超市 = 180 80 0.3 20\n餐厅|食堂 = 220 100 0.5 25\n教室|培训 = 160 80 0.5 28\n病房|诊室 = 110 80 0.12 40\n客房|卧室|宿舍 = 90 65 0.08 30\n客厅|起居 = 100 65 0.08 30\n大堂|门厅 = 140 90 0.15 10\n走廊|走道 = 60 40 0.02 10\n* = 100 60 0.1 30";
    /// <summary>每行「关键字|关键字 = 冷指标 热指标 人员密度 新风量」，* 是其他房间。</summary>
    public static List<Rule> Parse(IEnumerable<string> lines)
    {
        var r = new List<Rule>();
        foreach (var l in lines)
        {
            int i = l.IndexOf('='); var v = i < 0 ? Array.Empty<string>() : l.Substring(i + 1).Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); var d = new double[4];
            if (i <= 0 || v.Length < 4 || !Enumerable.Range(0, 4).All(k => Csv.Num(v[k], out d[k]))) throw new KitException($"指标表这行看不懂：{l}\n应写成「关键字|关键字 = 冷 W/m² 热 W/m² 人/m² 新风 m³/(h·人)」。");
            r.Add(new Rule { Keys = l.Substring(0, i).Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(), Cool = d[0], Heat = d[1], Density = d[2], Fresh = d[3] });
        }
        return r;
    }
    public static Rule? Find(IList<Rule> t, string name) => t.FirstOrDefault(r => r.Keys.Any(k => k != "*" && name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) ?? t.FirstOrDefault(r => r.Keys.Contains("*"));

    /// <summary>围护结构基本耗热量 W：Q = K·F·(tn − tw)·a。</summary>
    public static double Loss(double k, double f, double dt, double a = 1) => k * f * dt * a;
    /// <summary>冷风渗透耗热量 W：Q = 0.28·cp·ρ·n·V·Δt（换气次数法，cp = 1.01，ρ 随室外温度）。</summary>
    public static double Infiltration(double n, double v, double dt, double tout) => 0.28 * 1.01 * (353 / (273 + tout)) * n * v * dt;
    /// <summary>朝向附加：北、东北、西北 0–10%，东、西 −5%，东南、西南 −10–15%，南 −15–30%（取中间值）。az 是外法线方位角，北为 0，顺时针，度。</summary>
    public static double Orient(double az) { az = (az % 360 + 360) % 360; int s = (int)Math.Round(az / 45) % 8; return new[] { 0.05, 0.05, -0.05, -0.12, -0.2, -0.12, -0.05, 0.05 }[s]; }
}
