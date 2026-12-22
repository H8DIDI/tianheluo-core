using System.Text.RegularExpressions;

namespace KaifaTools.GridTools;

internal static class GridMath
{
    /// <summary>「3*8000, 6000 2x4500」→ 每一跨的数值。</summary>
    public static List<double> Spans(string s)
    {
        var r = new List<double>();
        foreach (var w in Regex.Split(s.Replace('×', '*').Replace('x', '*').Replace('X', '*').Replace('，', ',').Trim(), @"[,\s;；、]+").Where(x => x.Length > 0))
        {
            var m = Regex.Match(w, @"^(?:(\d+)\*)?(-?\d+(?:\.\d+)?)$");
            if (!m.Success) throw new Kit.KitException($"看不懂「{w}」。写法如：3*8000, 6000");
            int n = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 1; double v = double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            if (n > 500) throw new Kit.KitException("一次最多 500 跨。");
            for (int i = 0; i < n; i++) r.Add(v);
        }
        return r;
    }

    private const string Abc = "ABCDEFGHJKLMNPQRSTUVWXY";      // 制图标准不用 I、O、Z
    /// <summary>第 n 个（从 0 起）字母轴号；用完后 AA、BB…</summary>
    public static string Letter(int n) => new string(Abc[n % Abc.Length], n / Abc.Length + 1);
    public static int LetterIndex(string s) => s.Length > 0 && s.All(c => c == s[0]) && Abc.IndexOf(char.ToUpperInvariant(s[0])) is int i && i >= 0 ? i + (s.Length - 1) * Abc.Length : -1;

    /// <summary>从 first 开始依次给轴号：数字递增，字母按标准跳过 I、O、Z；前缀保留（如 1-A、S-3）。</summary>
    public static List<string> Names(string first, int count)
    {
        var m = Regex.Match(first.Trim(), @"^(.*?)(\d+|[A-Za-z]+)$");
        if (!m.Success) throw new Kit.KitException("起始轴号要以数字或字母结尾。");
        string pre = m.Groups[1].Value, t = m.Groups[2].Value;
        if (char.IsDigit(t[0])) { int a = int.Parse(t); return Enumerable.Range(0, count).Select(i => pre + (a + i).ToString(new string('0', t.Length))).ToList(); }
        // 「SA」这类多字母不成叠字时，前面的当前缀
        int b = LetterIndex(t); if (b < 0 && t.Length > 1) { pre += t.Substring(0, t.Length - 1); t = t.Substring(t.Length - 1); b = LetterIndex(t); }
        if (b < 0) throw new Kit.KitException("字母轴号不用 I、O、Z。");
        return Enumerable.Range(0, count).Select(i => pre + Letter(b + i)).ToList();
    }
}
