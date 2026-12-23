namespace KaifaTools.LiveWatch;

/// <summary>「类别或系统关键字 = 名称」这样的规则，按先后取第一条对得上的。</summary>
internal static class WatchRules
{
    public static List<(string[] Keys, string To)> Parse(string text) { var r = new List<(string[], string)>(); foreach (var l in text.Split('\n')) { var s = l.Trim(); if (s.Length == 0 || s[0] == '#') continue; int i = s.LastIndexOf('='); if (i < 1 || i == s.Length - 1) throw new KaifaTools.Kit.KitException("这行规则要写成 关键字=名称：" + s); var k = s.Substring(0, i).Split('+').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(); if (k.Length > 0) r.Add((k, s.Substring(i + 1).Trim())); } return r; }
    /// <summary>规则里用 + 连接的几个词都要在描述里出现。</summary>
    public static string? Match(IEnumerable<(string[] Keys, string To)> rules, string text) { foreach (var (k, t) in rules) if (k.All(x => text.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0)) return t; return null; }
}
