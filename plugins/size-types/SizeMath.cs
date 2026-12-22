using System.Text.RegularExpressions;

namespace KaifaTools.SizeTypes;

internal static class SizeMath
{
    /// <summary>每行一个尺寸：「300x600」「300*600*900」「200」；也认「b=200~400/50」这种「200~400/50 x 500~700/50」的范围写法，展开成全部组合。</summary>
    public static List<double[]> Parse(string text, int dims)
    {
        var res = new List<double[]>();
        foreach (var line in Regex.Split(text, @"[\r\n;；]+").Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var parts = Regex.Split(line, @"\s*[x×X*]\s*"); if (parts.Length != dims) throw new Kit.KitException($"「{line}」要写成 {dims} 个数，例如 {string.Join("x", Enumerable.Range(0, dims).Select(i => 300 * (i + 1)))}。"); var combos = new List<List<double>> { new List<double>() };
            foreach (var p in parts) { var vs = Expand(p, line); combos = combos.SelectMany(c => vs.Select(v => c.Concat(new[] { v }).ToList())).ToList(); if (combos.Count > 2000) throw new Kit.KitException("组合太多，请拆开做。"); }
            res.AddRange(combos.Select(c => c.ToArray()));
        }
        return res.GroupBy(r => string.Join("x", r)).Select(g => g.First()).ToList();
    }
    private static List<double> Expand(string p, string line)
    {
        double N(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); var m = Regex.Match(p, @"^(\d+(?:\.\d+)?)(?:\s*[~～-]\s*(\d+(?:\.\d+)?)\s*/\s*(\d+(?:\.\d+)?))?$"); if (!m.Success) throw new Kit.KitException($"看不懂「{line}」里的「{p}」。"); double a = N(m.Groups[1].Value); if (a <= 0) throw new Kit.KitException("尺寸要大于 0。"); if (!m.Groups[2].Success) return new List<double> { a };
        double b = N(m.Groups[2].Value), s = N(m.Groups[3].Value); if (s <= 0 || b < a) throw new Kit.KitException($"「{p}」的范围不对。"); var r = new List<double>(); for (double v = a; v <= b + 1e-6; v += s) r.Add(Math.Round(v, 3)); return r;
    }
    public static string Name(string pattern, double[] v) { string s = pattern; for (int i = 0; i < v.Length; i++) s = s.Replace("{" + (i + 1) + "}", v[i].ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)); return s; }
}
