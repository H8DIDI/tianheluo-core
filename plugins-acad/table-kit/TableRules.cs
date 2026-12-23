// 天河落 · 表格整理的纯规则：排序、拆分、小计、编号、合并相同。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.TableKit
{
    public static class TableRules
    {
        /// <summary>「3」「C」「规格」都能指第三列；返回从 0 起的列号。</summary>
        public static int Col(string s, string[] head)
        {
            s = (s ?? "").Trim(); int n = Array.FindIndex(head, h => (h ?? "").Trim() == s);
            if (n < 0 && int.TryParse(s, out int k)) n = k - 1;
            else if (n < 0 && s.Length == 1 && char.IsLetter(s[0]) && s[0] < 128) n = char.ToUpperInvariant(s[0]) - 'A';
            if (n < 0 || n >= head.Length) throw new ToolMsg($"表里没有「{s}」这一列。可以写列号、字母或表头文字。");
            return n;
        }
        public static List<int> Cols(string s, string[] head) => Vals.Split(s).Select(x => Col(x, head)).ToList();

        /// <summary>像人一样比：数字按大小，DN80 排在 DN100 前面，空的排最后。</summary>
        public static int Compare(string a, string b)
        {
            a = (a ?? "").Trim(); b = (b ?? "").Trim(); if (a.Length == 0 || b.Length == 0) return (a.Length == 0 ? 1 : 0) - (b.Length == 0 ? 1 : 0);
            if (Num(a) is double x && Num(b) is double y) return x.CompareTo(y);
            var p = Regex.Matches(a, @"\d+(?:\.\d+)?|\D+"); var q = Regex.Matches(b, @"\d+(?:\.\d+)?|\D+");
            for (int i = 0; i < Math.Min(p.Count, q.Count); i++)
            {
                string u = p[i].Value, v = q[i].Value; int c = Num(u) is double m && Num(v) is double n ? m.CompareTo(n) : string.Compare(u, v, StringComparison.CurrentCulture);
                if (c != 0) return c;
            }
            return p.Count.CompareTo(q.Count);
        }
        public static double? Num(string s) => double.TryParse((s ?? "").Trim().Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : (double?)null;

        /// <summary>排好以后第 i 行该放原来的第几行。keys 里负号（desc）表示从大到小；空的始终在最后，一样大的保持原来先后。</summary>
        public static int[] Order(IList<string[]> rows, IList<int> keys, bool desc) => Enumerable.Range(0, rows.Count).OrderBy(i => i, Comparer<int>.Create((i, j) =>
        {
            foreach (var k in keys) { string a = rows[i][k], b = rows[j][k]; int c = Compare(a, b); if (c != 0) return desc && !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) ? -c : c; }
            return i.CompareTo(j);
        })).ToArray();

        /// <summary>按行数或按某列的内容拆成几段（从 0 起，含头不含尾）。</summary>
        public static List<(int From, int To, string Name)> Split(IList<string[]> rows, int size, int col)
        {
            var r = new List<(int, int, string)>();
            if (col < 0) { for (int i = 0; i < rows.Count; i += size) r.Add((i, Math.Min(rows.Count, i + size), "")); return r; }
            for (int i = 0, s = 0; i < rows.Count; i++) if (i + 1 == rows.Count || rows[i + 1][col].Trim() != rows[s][col].Trim()) { r.Add((s, i + 1, rows[s][col].Trim())); s = i + 1; }
            return r;
        }

        /// <summary>某列上下相同的连着几行，只返回两行以上的。</summary>
        public static List<(int From, int To)> Same(IList<string[]> rows, int col) => Split(rows, 0, col).Where(x => x.To - x.From > 1 && x.Name.Length > 0).Select(x => (x.From, x.To)).ToList();

        /// <summary>合计：数字列加起来，小数位跟原来最多的那个一样。没有数字返回空。</summary>
        public static string Sum(IEnumerable<string> cells)
        {
            var v = cells.Where(c => Num(c).HasValue).Select(c => c.Trim()).ToList(); if (v.Count == 0) return "";
            int d = v.Max(c => { int k = c.IndexOf('.'); return k < 0 ? 0 : Math.Min(6, c.Length - k - 1); }); return ((double)v.Sum(c => (decimal)Num(c).Value)).ToString("F" + d, CultureInfo.InvariantCulture);
        }

        /// <summary>加小计和总计。group 小于 0 只加总计。返回新的行和「这一行是合计」的标记。</summary>
        public static List<(string[] Row, bool Total)> Totals(IList<string[]> rows, IList<int> sums, int group, string sub, string all)
        {
            var o = new List<(string[], bool)>(); int nc = rows[0].Length, lab = Enumerable.Range(0, nc).FirstOrDefault(c => !sums.Contains(c));
            string[] Line(string name, IEnumerable<string[]> r) { var x = Enumerable.Repeat("", nc).ToArray(); x[lab] = name; foreach (var c in sums) x[c] = Sum(r.Select(q => q[c])); return x; }
            foreach (var (f, t, n) in group < 0 ? new List<(int, int, string)> { (0, rows.Count, "") } : Split(rows, 0, group)) { var part = rows.Skip(f).Take(t - f).ToList(); foreach (var r in part) o.Add((r, false)); if (group >= 0) o.Add((Line((n.Length > 0 ? n + " " : "") + sub, part), true)); }
            o.Add((Line(all, rows), true)); return o;
        }

        /// <summary>相同的行并成一行，数量列加起来。</summary>
        public static List<string[]> Fold(IList<string[]> rows, IList<int> sums, IList<int> skip) => rows.GroupBy(r => string.Join("\u0001", r.Select((c, i) => sums.Contains(i) || skip.Contains(i) ? "" : c.Trim()))).Select(g => { var x = (string[])g.First().Clone(); foreach (var c in sums) x[c] = Sum(g.Select(r => r[c])); return x; }).ToList();

        public static List<string[]> Turn(IList<string[]> rows) => Enumerable.Range(0, rows.Max(r => r.Length)).Select(c => rows.Select(r => c < r.Length ? r[c] : "").ToArray()).ToList();
        /// <summary>1 → 001、A-1 → A-002：保留前缀和位数。</summary>
        public static string Seq(string first, int i, int step) { var m = Regex.Match(first ?? "", @"^(.*?)(\d+)(\D*)$"); return !m.Success ? first + (i * step + 1) : m.Groups[1].Value + (long.Parse(m.Groups[2].Value) + i * step).ToString("D" + m.Groups[2].Length) + m.Groups[3].Value; }
    }
}
