using System.Text.RegularExpressions;

namespace KaifaTools.InsulBatch;

/// <summary>一条保温规则：系统名含 Key（* 表示全部），管径不超过 Max 毫米，用 Thick 毫米厚。</summary>
internal sealed class Rule { public string Key = ""; public double Max, Thick; }

internal static class InsulRules
{
    /// <summary>每行「系统关键字, 最大管径, 厚度」；最大管径写 * 或空表示不限。</summary>
    public static List<Rule> Parse(IEnumerable<string> lines)
    {
        var r = new List<Rule>(); foreach (var l in lines.Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")))
        { var p = Regex.Split(l, @"\s*[,，\t]\s*"); if (p.Length != 3 || !D(p[2], out double t) || t <= 0) throw new Kit.KitException($"看不懂这行规则：{l}\n写法：系统关键字, 最大管径, 厚度"); double m = double.MaxValue; if (p[1] != "" && p[1] != "*" && !D(p[1], out m)) throw new Kit.KitException($"管径不是数字：{l}"); r.Add(new Rule { Key = p[0], Max = m, Thick = t }); } return r;
    }
    private static bool D(string s, out double v) => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
    /// <summary>从上往下第一条系统对得上、管径装得下的规则。</summary>
    public static Rule? Find(IEnumerable<Rule> rules, string system, double size) => rules.FirstOrDefault(r => (r.Key == "*" || system.IndexOf(r.Key, StringComparison.OrdinalIgnoreCase) >= 0) && size <= r.Max + 0.5);
}
