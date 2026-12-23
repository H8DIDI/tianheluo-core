using System.Text.RegularExpressions;

namespace KaifaTools.PingfaMark;

/// <summary>平法标注文字：模板里的 {参数} 换成值，空的行去掉；钢筋写法核对和面积。</summary>
internal static class PingfaMath
{
    /// <summary>模板替换。{名} 是参数，{名|默认} 没有值时用默认；一行里有空值且没有默认，整行去掉。</summary>
    public static string Fill(string tpl, Func<string, string> val)
    {
        var r = new List<string>(); foreach (var line in tpl.Replace("\r", "").Split('\n')) { bool miss = false; string s = Regex.Replace(line, @"\{([^{}|]+)(?:\|([^{}]*))?\}", m => { string v = val(m.Groups[1].Value.Trim()); if (v.Length == 0) { if (m.Groups[2].Success) return m.Groups[2].Value; miss = true; } return v; }); if (!miss && s.Trim().Length > 0) r.Add(s.TrimEnd()); } return string.Join("\n", r);
    }
    /// <summary>把 C20、B20、A8、%%132、Φ 这些写法统一成显示符号。没有专用钢筋字体时都显示为 Φ，级别放在说明里。</summary>
    public static string Sym(string s, bool plain) => plain ? Regex.Replace(s, @"%%13[0-4]|(?<=\d)[ABCDE](?=\d)|(?<![A-Za-z\d])[ABCDE](?=\d+@)", "Φ") : s;
    /// <summary>「2C20+3C18」「8C22 4/4」「C10@100/200」里纵筋的面积 mm²；箍筋写法返回 0。</summary>
    public static double Area(string s) { double a = 0; foreach (Match m in Regex.Matches(s, @"(\d+)\s*(?:[A-EΦ]|%%13\d)\s*(\d+)(?!\d*@)")) a += int.Parse(m.Groups[1].Value) * Math.PI * Math.Pow(int.Parse(m.Groups[2].Value), 2) / 4; return a; }
    /// <summary>写法检查：不认识的字符、缺直径等，正常返回空。</summary>
    public static string Bad(string s) { s = s.Trim(); if (s.Length == 0) return ""; return Regex.IsMatch(s, @"^[\sG N\d(（]*([\dGN]*\s*(?:[A-EΦ]|%%13\d)\s*\d+(@\d+(/\d+)?)?(\s*[(（]\d+(×\d+)?[)）])?(\s+\d+(/\d+)+)?\s*[)）]?\s*[+;；,，]?\s*[(（]?)+$") ? "" : "写法看不懂"; }
}
