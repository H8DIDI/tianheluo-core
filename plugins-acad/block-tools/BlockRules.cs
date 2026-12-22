// 天河落 · 图块批量处理：Excel 表的格式、差别比较、改名规则、统计。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Blocks
{
    /// <summary>图上的一个图块。Values：属性按标记名，动态参数前面加「参数:」。</summary>
    public class Ins
    {
        public string Handle = "", Name = "", Space = "", Layer = "", State = "";
        public double X, Y, Rot, Scale = 1;
        public readonly List<string> Keys = new List<string>();
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>();
        public object Ref;
        /// <summary>同一个图块里标记重名时第二个叫「标记#2」。</summary>
        public string Put(string key, string v)
        {
            var k = key; for (int i = 2; Values.ContainsKey(k); i++) k = key + "#" + i;
            Keys.Add(k); Values[k] = v ?? ""; return k;
        }
    }

    public class Change { public Ins Ins; public string Key, Old, New; }

    public static class BlockRules
    {
        public const string Param = "参数:";
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static readonly string[] Head = { "图中编号（不要改）", "图块名", "位置", "图层", "X", "Y", "角度" };

        /// <summary>每种图块一张工作表。</summary>
        public static XlsxLite.OutSheet[] ToSheets(IEnumerable<Ins> all) => all.GroupBy(i => i.Name).OrderBy(g => g.Key, StringComparer.CurrentCulture).Select(g =>
        {
            var keys = g.SelectMany(i => i.Keys).Distinct().OrderBy(k => k.StartsWith(Param, StringComparison.Ordinal) ? 1 : 0).ToList();
            var sh = new XlsxLite.OutSheet { Name = g.Key }; sh.Rows.Add(Head.Concat(keys).Cast<object>().ToList());
            foreach (var i in g) sh.Rows.Add(new object[] { "#" + i.Handle, i.Name, i.Space.Length == 0 ? "模型" : i.Space, i.Layer, Math.Round(i.X, 4), Math.Round(i.Y, 4), Math.Round(i.Rot, 4) }.Concat(keys.Select(k => (object)(i.Values.TryGetValue(k, out var v) ? v : ""))).ToList());
            return sh;
        }).ToArray();

        /// <summary>和图上比，列出要改的。只看属性和参数列；表里删掉的行、图上没有的编号都不动。</summary>
        public static List<Change> Diff(XBook book, IEnumerable<Ins> cur, List<string> notes)
        {
            var map = cur.ToDictionary(i => i.Handle, StringComparer.OrdinalIgnoreCase); var res = new List<Change>(); int gone = 0, other = 0, tables = 0; var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); int dup = 0;
            foreach (var sh in book.Sheets)
            {
                int hc = -1, nc = -1;
                for (int c = 0; c < sh.Cols; c++) { if (sh[0, c].StartsWith("图中编号", StringComparison.Ordinal)) hc = c; else if (sh[0, c] == "图块名" && nc < 0) nc = c; }
                if (hc < 0) continue;
                tables++;
                for (int r = 1; r < sh.Rows; r++)
                {
                    var h = sh[r, hc].Trim().TrimStart('#'); if (h.Length == 0) continue;
                    if (!map.TryGetValue(h, out var ins)) { gone++; continue; }
                    if (nc >= 0 && sh[r, nc].Length > 0 && sh[r, nc] != ins.Name) { other++; continue; }
                    if (!seen.Add(h)) { dup++; continue; }
                    for (int c = 0; c < sh.Cols; c++)
                    {
                        var k = sh[0, c]; if (c == hc || !ins.Values.TryGetValue(k, out var old)) continue;
                        if (Array.IndexOf(Head, k) >= 0 && c < Head.Length) continue;                 // 属性恰好叫「图层」时，只认固定列后面的那一列
                        var v = sh[r, c].Replace("\r", ""); if (Same(old, v, k)) continue;
                        res.Add(new Change { Ins = ins, Key = k, Old = old, New = v });
                    }
                }
            }
            if (tables == 0) throw new FormatException("这个文件里没有「图中编号」这一列。请用这个插件导出的 Excel 来改。");
            if (gone > 0) notes.Add($"有 {gone} 行的图块在这张图里找不到（已删除，或者是别的图导出的），跳过。");
            if (other > 0) notes.Add($"有 {other} 行的图块名和图上不一样，跳过。");
            if (dup > 0) notes.Add($"有 {dup} 行的编号重复，只看第一次出现的那一行。");
            return res;
        }

        // Excel 可能把参数里的 100 存成 100.0；属性文字要一字不差
        static bool Same(string a, string b, string key) => a.Replace("\r", "") == b || key.StartsWith(Param, StringComparison.Ordinal) && (b.Length == 0 || double.TryParse(a, NumberStyles.Float, IC, out var x) && double.TryParse(b, NumberStyles.Float, IC, out var y) && Math.Abs(x - y) < 1e-6);

        // ---------------------------------------------------------------- 统计
        public class CountOptions { public bool ByLayer, ByState; public string ByKey = ""; }

        /// <summary>第一行表头，最后一行合计。</summary>
        public static List<string[]> Count(IEnumerable<Ins> all, CountOptions o)
        {
            var l = all.ToList(); var head = new List<string> { "序号", "图块名" };
            if (o.ByState) head.Add("样式"); if (o.ByKey.Length > 0) head.Add(o.ByKey); if (o.ByLayer) head.Add("图层"); head.Add("数量");
            string[] K(Ins i) { var k = new List<string> { i.Name }; if (o.ByState) k.Add(i.State); if (o.ByKey.Length > 0) k.Add(i.Values.TryGetValue(o.ByKey, out var v) ? v : ""); if (o.ByLayer) k.Add(i.Layer); return k.ToArray(); }
            var rows = l.GroupBy(i => string.Join("\u0001", K(i))).Select(g => (k: K(g.First()), n: g.Count())).OrderBy(x => x.k, Comparer<string[]>.Create((a, b) => { for (int i = 0; i < a.Length; i++) { var c = Natural(a[i], b[i]); if (c != 0) return c; } return 0; })).ToList();
            var res = new List<string[]> { head.ToArray() };
            for (int i = 0; i < rows.Count; i++) res.Add(new[] { (i + 1).ToString(IC) }.Concat(rows[i].k).Concat(new[] { rows[i].n.ToString(IC) }).ToArray());
            var sum = new string[head.Count]; sum[1] = "合计"; sum[head.Count - 1] = l.Count.ToString(IC); res.Add(sum);
            return res;
        }

        /// <summary>W2 排在 W10 前面。</summary>
        public static int Natural(string a, string b)
        {
            var x = Regex.Matches(a ?? "", @"\d+|\D+").Cast<Match>().Select(m => m.Value).ToList(); var y = Regex.Matches(b ?? "", @"\d+|\D+").Cast<Match>().Select(m => m.Value).ToList();
            for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
            {
                int c;
                if (char.IsDigit(x[i][0]) && char.IsDigit(y[i][0])) { var p = x[i].TrimStart('0'); var q = y[i].TrimStart('0'); c = p.Length != q.Length ? p.Length.CompareTo(q.Length) : string.CompareOrdinal(p, q); }
                else c = string.Compare(x[i], y[i], StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return c;
            }
            return x.Count.CompareTo(y.Count);
        }

        // ---------------------------------------------------------------- 改名
        /// <summary>改名结果；重名或者有不能用的字符时在 why 里说明，这一条不改。</summary>
        public static List<(string old, string now, string why)> Rename(IEnumerable<string> pick, ICollection<string> existing, string find, string to, string prefix, string suffix)
        {
            var res = new List<(string, string, string)>(); var used = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            foreach (var n in pick)
            {
                var s = prefix + (find.Length > 0 ? Regex.Replace(n, Regex.Escape(find), _ => to, RegexOptions.IgnoreCase) : n) + suffix;
                if (s == n) continue;
                var why = s.Trim().Length == 0 ? "新名字是空的" : s.IndexOfAny("<>/\\\":;?*|,=`".ToCharArray()) >= 0 ? "名字里有不能用的字符" : s.Length > 255 ? "名字太长" : null;
                if (why == null) { used.Remove(n); if (!used.Add(s)) { why = "已经有同名的图块"; used.Add(n); } }
                res.Add((n, s, why));
            }
            return res;
        }
    }
}
