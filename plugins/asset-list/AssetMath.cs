using System.Text.RegularExpressions;

namespace KaifaTools.AssetList;

/// <summary>资产编码模板：{楼层} {系统} {类别} {类型} {房间} {年份}，{序号} 或 {序号:4}。前面部分相同的归一组排序号。</summary>
internal static class AssetMath
{
    public static string Prefix(string tpl, Func<string, string> get) => Regex.Replace(tpl, @"\{([^{}:]+)\}", m => m.Groups[1].Value == "序号" ? m.Value : Regex.Replace(get(m.Groups[1].Value), @"\s+", ""));
    /// <summary>按顺序给每项编码；used 里已有的编码跳过；keep 不为空的沿用原编码。</summary>
    public static List<string> Run(string tpl, IList<Func<string, string>> items, IList<string> keep, int digits)
    {
        if (!Regex.IsMatch(tpl, @"\{序号(:\d+)?\}")) tpl += "{序号}"; var used = new HashSet<string>(keep.Where(k => k.Length > 0)); var next = new Dictionary<string, int>(); var res = new List<string>();
        for (int i = 0; i < items.Count; i++) { if (keep[i].Length > 0) { res.Add(keep[i]); continue; } string p = Prefix(tpl, items[i]), s; next.TryGetValue(p, out int n); do { n++; int k = n; s = Regex.Replace(p, @"\{序号(?::(\d+))?\}", m => k.ToString("D" + (m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : digits))); } while (!used.Add(s)); next[p] = n; res.Add(s); }
        return res;
    }
}
