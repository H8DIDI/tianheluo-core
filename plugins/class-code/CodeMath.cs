using KaifaTools.Kit;

namespace KaifaTools.ClassCode;

/// <summary>编码表和按名字找最像的编码。</summary>
internal static class CodeMath
{
    internal sealed class Item { public string Code = "", Name = "", Uri = "", Source = ""; }
    /// <summary>第一列编码、第二列名称；表头可有可无。</summary>
    public static List<Item> Read(List<string[]> rows, string source) { var l = rows.Where(r => r.Length >= 2 && r[0].Trim().Length > 0 && r[1].Trim().Length > 0).Select(r => new Item { Code = r[0].Trim(), Name = r[1].Trim(), Source = source }).ToList(); if (l.Count > 0 && !l[0].Code.Any(char.IsDigit) && l.Skip(1).Any(x => x.Code.Any(char.IsDigit))) l.RemoveAt(0); return l.Count > 0 ? l : throw new KitException("表里没有内容。第一列写编码，第二列写名称。"); }
    private static HashSet<string> Grams(string s) { s = new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray()); var h = new HashSet<string>(); for (int i = 0; i < s.Length; i++) { if (s[i] > 127) h.Add(s[i].ToString()); if (i + 1 < s.Length) h.Add(s.Substring(i, 2)); if (i + 2 < s.Length && s[i] < 128) h.Add(s.Substring(i, 3)); } return h; }
    /// <summary>0–1，编码名称里的字词有多少在构件描述里出现，再略微偏向更具体的名称。</summary>
    public static double Score(string name, string text) { var a = Grams(name); if (a.Count == 0) return 0; var b = Grams(text); int k = a.Count(b.Contains); return (double)k / a.Count * (1 - 1.0 / (2 + a.Count)); }
    public static (Item? Best, double S) Best(IList<Item> l, string text) { Item? r = null; double s = 0; foreach (var x in l) { double v = Score(x.Name, text); if (v > s) { s = v; r = x; } } return (r, s); }
}
