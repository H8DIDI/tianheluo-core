using System.Globalization;
using System.Text.RegularExpressions;

namespace KaifaTools.JournalRead;

/// <summary>读 Revit 日志（journal）：打开过的文件、用过的命令、报错、是不是正常退出。</summary>
internal static class JournalMath
{
    internal sealed class Report { public string Version = "", Build = ""; public DateTime? Start, End; public bool Closed; public readonly List<(DateTime? T, string Kind, string Text)> Events = new List<(DateTime?, string, string)>(); public readonly Dictionary<string, int> Commands = new Dictionary<string, int>(); public string LastCommand = ""; public int PeakMb; public readonly List<(DateTime? T, double Sec, string After)> Gaps = new List<(DateTime?, double, string)>(); }
    private static readonly Regex Time = new Regex(@"^\s*'\s?[A-Z] (\d{2}-[A-Za-z]{3}-\d{4} \d{2}:\d{2}:\d{2}(?:\.\d+)?);", RegexOptions.Compiled), Cmd = new Regex(@"Jrn\.(?:Command|RibbonEvent)\s+""[^""]*""\s*(?:_\s*)?,\s*""([^""]*)""", RegexOptions.Compiled), Ram = new Regex(@"(?:RAM Statistics|VM).*?\bPeak\s+(\d+)", RegexOptions.Compiled);
    public static Report Read(IEnumerable<string> lines)
    {
        var r = new Report(); DateTime? now = null; string carry = "", exit = ""; int near = 0; foreach (var raw in lines)
        {
            string s = carry.Length > 0 ? carry + " " + raw.Trim() : raw; carry = ""; if (s.TrimEnd().EndsWith(" _") && s.Length < 4000) { carry = s.TrimEnd().Substring(0, s.TrimEnd().Length - 1); continue; } var m = Time.Match(s); if (m.Success && DateTime.TryParseExact(m.Groups[1].Value.Split('.')[0], "dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) { if (now is { } p && (t - p).TotalSeconds >= 20) r.Gaps.Add((p, (t - p).TotalSeconds, r.LastCommand)); now = t; r.Start ??= t; r.End = t; }
            if (r.Build.Length == 0 && Regex.Match(s, @"Build:\s*(\S+)") is { Success: true } b) r.Build = b.Groups[1].Value; if (r.Version.Length == 0 && Regex.Match(s, @"Release:?\s*(\d{4})|Autodesk Revit (\d{4})") is { Success: true } v) r.Version = v.Groups[1].Value + v.Groups[2].Value; if (Ram.Match(s) is { Success: true } q && int.TryParse(q.Groups[1].Value, out int mb)) r.PeakMb = Math.Max(r.PeakMb, mb);
            if (Cmd.Match(s) is { Success: true } k) { string n = k.Groups[1].Value; int i = n.LastIndexOf(','); string id = i >= 0 ? n.Substring(i + 1).Trim() : n; string nm = i > 0 ? n.Substring(0, i).Trim() : n; if (n.Length > 0) { r.LastCommand = nm; r.Commands[nm] = r.Commands.TryGetValue(nm, out int c) ? c + 1 : 1; if (id is "ID_APP_EXIT") exit = id; } }
            void E(string kind, string text) { text = text.Trim(); if (text.Length > 240) text = text.Substring(0, 240) + "…"; if (r.Events.Count < 4000 && !(r.Events.Count > 0 && r.Events[r.Events.Count - 1].Kind == kind && r.Events[r.Events.Count - 1].Text == text)) r.Events.Add((now, kind, text)); }
            if (Regex.Match(s, @"\[Jrn\.(?:File|ModelOpen)[^\]]*\].*", RegexOptions.IgnoreCase) is { Success: true } o) E("打开文件", o.Value); else if (Regex.Match(s, @"Jrn\.Data\s+""(?:File Name|FileOpenSubDialog)[^""]*"".*?""([^""]*\.r(?:vt|fa|te))""", RegexOptions.IgnoreCase) is { Success: true } f) E("打开文件", f.Groups[1].Value); if (s.IndexOf("ExceptionCode", StringComparison.Ordinal) >= 0 || s.IndexOf("Unrecoverable error", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("fatal error", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("serious error", StringComparison.OrdinalIgnoreCase) >= 0) E("崩溃", s.TrimStart(' ', '\'')); else if (s.IndexOf("API_ERROR", StringComparison.Ordinal) >= 0) E("插件报错", s.Substring(s.IndexOf("API_ERROR", StringComparison.Ordinal))); else if (s.IndexOf("DBG_WARN", StringComparison.Ordinal) >= 0) near++; else if (Regex.Match(s, @"TaskDialog ""([^""]*)""") is { Success: true } d) E("弹窗", d.Groups[1].Value);
            if (s.IndexOf("finished recording journal file", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("Jrn.Command \"SystemMenu\" , \"Quit", StringComparison.OrdinalIgnoreCase) >= 0) r.Closed = true;
        }
        if (exit.Length > 0) r.Closed = true; if (near > 0) r.Events.Add((now, "内部警告", $"Revit 自己记了 {near} 条内部警告，一般不用管")); return r;
    }
}
