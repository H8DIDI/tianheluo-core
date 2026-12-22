// 天河落 · 文字批量处理：纯文字和排版规则，不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Thl.Acad.Texts
{
    public enum FindMode { Plain, Wildcard, Regex }

    public class Rule { public string Find = "", To = ""; }

    /// <summary>一组查找替换规则，按顺序执行，前一条的结果会进入后一条。</summary>
    public class Replacer
    {
        readonly List<(Regex rx, string to, bool regex)> _r = new List<(Regex, string, bool)>();

        public Replacer(IEnumerable<Rule> rules, FindMode mode, bool matchCase, bool whole = false)
        {
            var o = RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            foreach (var r in rules)
            {
                if (string.IsNullOrEmpty(r.Find)) continue;
                var p = mode == FindMode.Regex ? r.Find : mode == FindMode.Wildcard ? Wild(r.Find) : Regex.Escape(r.Find);
                if (whole) p = "^(?:" + p + ")$";
                Regex rx;
                try { rx = new Regex(p, o, TimeSpan.FromSeconds(2)); }
                catch (ArgumentException) { throw new FormatException("「" + r.Find + "」不是正确的正则表达式。"); }
                _r.Add((rx, r.To ?? "", mode == FindMode.Regex));
            }
        }

        public int Count => _r.Count;

        // 通配符：* 任意一段（不跨行，尽量短），? 任意一个字，# 任意一个数字，~ 后面的字按原样
        static string Wild(string s)
        {
            var b = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                var c = s[i];
                if (c == '~' && i + 1 < s.Length) b.Append(Regex.Escape(s[++i].ToString()));
                else if (c == '*') b.Append(i == s.Length - 1 ? ".*" : ".*?");
                else if (c == '?') b.Append('.');
                else if (c == '#') b.Append("[0-9]");
                else b.Append(Regex.Escape(c.ToString()));
            }
            return b.ToString();
        }

        public string Plain(string s)
        {
            foreach (var (rx, to, regex) in _r) s = regex ? rx.Replace(s, to) : rx.Replace(s, _ => to);
            return s;
        }

        /// <summary>多行文字：只替换看得见的字，格式代码留着。</summary>
        public string MText(string contents)
        {
            foreach (var (rx, to, regex) in _r) contents = MCode.Replace(contents, rx, m => regex ? m.Result(to) : to);
            return contents;
        }
    }

    /// <summary>多行文字内容的格式代码。</summary>
    public static class MCode
    {
        struct Tok { public string Raw, Text; }       // Text == null：格式代码；否则是看得见的一个字

        static List<Tok> Parse(string s)
        {
            var l = new List<Tok>(); s = s ?? "";
            for (int i = 0; i < s.Length;)
            {
                var c = s[i]; int n = 1; string t = null;
                if (c == '\\' && i + 1 < s.Length)
                {
                    var d = s[i + 1]; n = 2;
                    if (d == '\\' || d == '{' || d == '}') t = d.ToString();
                    else if (d == 'P') t = "\n";
                    else if (d == '~') t = "\u00A0";
                    else if (d == 'U' && i + 7 <= s.Length && s[i + 2] == '+' && int.TryParse(s.Substring(i + 3, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var u)) { n = 7; t = ((char)u).ToString(); }
                    else if ("ACcFfHQTWpS".IndexOf(d) >= 0)
                    {
                        int e = i + 2;
                        while (e < s.Length && s[e] != ';') e += s[e] == '\\' && e + 1 < s.Length ? 2 : 1;
                        n = Math.Min(e, s.Length - 1) - i + 1;
                    }
                    else if (d == 'M' && i + 8 <= s.Length && s[i + 2] == '+') n = 8;
                    // 其余（\L \l \O \o \K \k \N \X）是两个字符的代码
                }
                else if (c == '{' || c == '}') { }
                else if (c == '\r') { }
                else t = c.ToString();
                l.Add(new Tok { Raw = s.Substring(i, n), Text = t }); i += n;
            }
            return l;
        }

        public static string Esc(string s)
        {
            var b = new StringBuilder();
            foreach (var c in s ?? "") switch (c) { case '\\': b.Append("\\\\"); break; case '{': b.Append("\\{"); break; case '}': b.Append("\\}"); break; case '\n': b.Append("\\P"); break; case '\r': break; case '\u00A0': b.Append("\\~"); break; default: b.Append(c); break; }
            return b.ToString();
        }

        /// <summary>看得见的字。堆叠分数 \S1/2; 写成 1/2。</summary>
        public static string Plain(string contents) => string.Concat(Parse(contents).Select(t => t.Text ?? Stack(t.Raw)));

        static string Stack(string raw)
        {
            if (!raw.StartsWith("\\S", StringComparison.Ordinal)) return "";
            var x = raw.Substring(2).TrimEnd(';').Replace("\\", "");
            return x.Trim('^').Trim().Length == 0 ? "" : x.Replace("#", "/").Replace("^ ", "/").Replace('^', '/').Trim('/');
        }

        public static string Replace(string contents, Regex rx, Func<Match, string> to)
        {
            var ts = Parse(contents); var plain = new StringBuilder(); var at = new List<int>();
            for (int i = 0; i < ts.Count; i++) if (ts[i].Text != null) { plain.Append(ts[i].Text); for (int k = 0; k < ts[i].Text.Length; k++) at.Add(i); }
                else if (ts[i].Raw.StartsWith("\\S", StringComparison.Ordinal)) { plain.Append('\uFFFC'); at.Add(i); }   // 分数当成一个认不出的字，不会被普通规则碰到
            var s = plain.ToString(); var ms = rx.Matches(s).Cast<Match>().ToList();
            if (ms.Count == 0) return contents;
            var put = new Dictionary<int, string>(); var drop = new HashSet<int>(); var tail = "";
            foreach (var m in ms)
            {
                var r = to(m);
                if (m.Value.IndexOf('\uFFFC') >= 0) continue;                                                      // 盖住了分数：这一处不改，免得丢数
                if (m.Length == 0) { if (m.Index < at.Count) put[at[m.Index]] = (put.TryGetValue(at[m.Index], out var o) ? o : "") + r; else tail += r; continue; }
                put[at[m.Index]] = (put.TryGetValue(at[m.Index], out var q) ? q : "") + r;
                for (int k = 0; k < m.Length; k++) drop.Add(at[m.Index + k]);
            }
            var b = new StringBuilder();
            for (int i = 0; i < ts.Count; i++) { if (put.TryGetValue(i, out var p)) b.Append(Esc(p)); if (!drop.Contains(i)) b.Append(ts[i].Raw); }
            return b.Append(Esc(tail)).ToString();
        }

        /// <summary>对看得见的字整体做一次改写；没法对应到格式时去掉格式。</summary>
        public static string Map(string contents, Func<string, string> f)
        {
            var p = Plain(contents); var n = f(p);
            if (n == p) return contents;
            if (Esc(p) == contents.Replace("\r", "")) return Esc(n);
            // 只在头尾加字：加在第一个字前、最后一个字后，中间的格式不动
            var i = n.IndexOf(p, StringComparison.Ordinal);
            if (i >= 0 && p.Length > 0)
            {
                var ts = Parse(contents); int a = ts.FindIndex(t => t.Text != null || t.Raw.StartsWith("\\S", StringComparison.Ordinal)), z = ts.FindLastIndex(t => t.Text != null || t.Raw.StartsWith("\\S", StringComparison.Ordinal));
                return string.Concat(ts.Select((t, k) => (k == a ? Esc(n.Substring(0, i)) : "") + t.Raw + (k == z ? Esc(n.Substring(i + p.Length)) : "")));
            }
            return n.Length == p.Length && contents.IndexOf("\\S", StringComparison.Ordinal) < 0 ? SameLen(contents, n) : Esc(n);
        }

        static string SameLen(string contents, string n)
        {
            var b = new StringBuilder(); int k = 0;
            foreach (var t in Parse(contents)) if (t.Text == null) b.Append(t.Raw); else { b.Append(Esc(n.Substring(k, t.Text.Length))); k += t.Text.Length; }
            return b.ToString();
        }
    }

    public class EditOptions
    {
        public string Prefix = "", Suffix = "";
        public double Mul = 1, Add = 0; public int Decimals = -1;                 // -1：跟原来的小数位一样
        public int Case;                                                           // 0 不变 1 大写 2 小写
        public bool HalfWidth, Trim;
        public bool Any => Prefix.Length + Suffix.Length > 0 || Mul != 1 || Add != 0 || Decimals >= 0 || Case != 0 || HalfWidth || Trim;
    }

    public static class TextRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        // 数字：前面不是字母数字点（DN100 里的 100 不算数量……算不算由 onlyPure 决定）
        static readonly Regex Num = new Regex(@"(?<![A-Za-z0-9_.])[-+±]?\d+(?:\.\d+)?(?![A-Za-z0-9_.]*\d)", RegexOptions.CultureInvariant);

        public static string Edit(string s, EditOptions o)
        {
            if (o.Trim) s = string.Join("\n", s.Split('\n').Select(x => Regex.Replace(x.Trim(' ', '\t', '\u3000'), "[ \t]{2,}", " ")));
            if (o.HalfWidth) s = Half(s);
            if (o.Mul != 1 || o.Add != 0 || o.Decimals >= 0) s = Num.Replace(s, m => Calc(m.Value, o));
            if (o.Case == 1) s = Upper(s); else if (o.Case == 2) s = s.ToLowerInvariant();
            return o.Prefix + s + o.Suffix;
        }

        // %%c 这类控制码是大小写都认的，大写不会坏
        static string Upper(string s) => s.ToUpperInvariant();

        static string Calc(string t, EditOptions o)
        {
            var pm = t[0] == '±'; var plus = t[0] == '+'; var body = pm || plus ? t.Substring(1) : t;
            if (!decimal.TryParse(body, NumberStyles.Float, IC, out var v)) return t;
            if (pm && v == 0) pm = false;
            var i = body.IndexOf('.'); var d = o.Decimals >= 0 ? o.Decimals : i < 0 ? Dig(o.Mul, o.Add) : Math.Max(body.Length - i - 1, 0);
            decimal r; try { r = v * (decimal)o.Mul + (decimal)o.Add; } catch (OverflowException) { return t; }
            r = Math.Round(r, Math.Min(d, 12), MidpointRounding.AwayFromZero);
            var s = r.ToString("F" + d, IC);
            if (r == 0) return t[0] == '±' ? "±" + s.TrimStart('-') : s.TrimStart('-');
            return pm ? "±" + s : plus && r > 0 ? "+" + s : s;
        }

        // 整数原来没有小数位：加数或乘数带小数时按它们的位数留，乘出来是整数就不留
        static int Dig(double mul, double add) => Math.Max(Dec(mul), Dec(add));
        static int Dec(double x) { var s = ((decimal)x).ToString(IC); var i = s.IndexOf('.'); return i < 0 ? 0 : s.TrimEnd('0').Length - i - 1; }

        /// <summary>全角字母数字和括号、冒号转半角；中文逗号句号不动。</summary>
        public static string Half(string s)
        {
            var b = new StringBuilder();
            foreach (var c in s)
                if (c >= '０' && c <= '９' || c >= 'Ａ' && c <= 'Ｚ' || c >= 'ａ' && c <= 'ｚ' || "（）：＋－＝／％＃．＊＜＞".IndexOf(c) >= 0) b.Append((char)(c - 0xFEE0));
                else if (c == '\u3000') b.Append(' '); else b.Append(c);
            return b.ToString();
        }

        /// <summary>对照表：前两列，跳过空行；第一行是「查找」「原来」之类的表头就跳过。</summary>
        public static List<Rule> FromSheet(XSheet sh)
        {
            var l = new List<Rule>();
            for (int r = 0; r < sh.Rows; r++)
            {
                var a = sh[r, 0]; var b = sh[r, 1];
                if (a.Length == 0 || r == 0 && Regex.IsMatch(a.Trim(), "^(查找|原来|原文|旧|被替换).{0,4}$")) continue;
                l.Add(new Rule { Find = a, To = b });
            }
            return l;
        }

        /// <summary>尺寸文字有没有盖掉实测值：空和含 &lt;&gt; 的都会跟着实测走。</summary>
        public static bool Overridden(string dimText) { var p = MCode.Plain(dimText ?? "").Trim('\u00A0'); return p.Length > 0 && p.IndexOf("<>", StringComparison.Ordinal) < 0; }

        /// <summary>手写的数和实测差多少（取文字里第一个数）；没有数返回 null。</summary>
        public static double? Gap(string dimText, double measured)
        {
            var m = Regex.Match(MCode.Plain(dimText ?? "").Replace(",", ""), @"\d+(\.\d+)?");
            return m.Success ? double.Parse(m.Value, IC) - measured : (double?)null;
        }

        // ---------------------------------------------------------------- 排版
        /// <summary>按阅读顺序分行：竖向差不到半个字高的算同一行，行内从左到右。坐标是顺着文字方向的。</summary>
        public static List<List<TBox>> Rows(IEnumerable<TBox> src)
        {
            var res = new List<List<TBox>>();
            foreach (var t in src.OrderByDescending(t => t.Y))
            {
                var row = res.LastOrDefault();
                if (row != null && Math.Abs(row[0].Y - t.Y) <= 0.5 * Math.Max(row[0].H, t.H)) row.Add(t); else res.Add(new List<TBox> { t });
            }
            foreach (var r in res) r.Sort((a, b) => a.X.CompareTo(b.X));
            return res;
        }

        /// <summary>合成多行：同一行的接在一起（隔得开就加空格）；flow：把硬断开的行接成一段。</summary>
        public static string Join(List<List<TBox>> rows, bool flow)
        {
            var ls = rows.Select(r =>
            {
                var b = new StringBuilder(r[0].Text);
                for (int i = 1; i < r.Count; i++) { if (r[i].X - (r[i - 1].X + r[i - 1].W) > 0.3 * r[i].H) b.Append(' '); b.Append(r[i].Text); }
                return b.ToString();
            }).ToList();
            if (!flow) return string.Join("\n", ls);
            var o = new StringBuilder();
            for (int i = 0; i < ls.Count; i++)
            {
                if (i > 0) { var end = o.Length > 0 ? o[o.Length - 1] : ' '; var item = Regex.IsMatch(ls[i], @"^\s*(\d+[.、)）]|[（(]\d+[)）]|[一二三四五六七八九十]+、|注)"); if (item || "。；;".IndexOf(end) >= 0) o.Append('\n'); else if (end < 128 && ls[i].Length > 0 && ls[i][0] < 128) o.Append(' '); }
                o.Append(ls[i]);
            }
            return o.ToString();
        }

        /// <summary>对齐：返回每段文字要移动多少。mode 0 左 1 中 2 右 3 只排行距。spacing：行距是字高的几倍，0 = 不动竖向。</summary>
        public static List<(TBox t, double dx, double dy)> Align(IEnumerable<TBox> src, int mode, double spacing)
        {
            var rows = Rows(src); var res = new List<(TBox, double, double)>();
            if (rows.Count == 0) return res;
            var all = rows.SelectMany(r => r).ToList();
            double left = rows[0][0].X, right = all.Max(t => t.X + t.W), mid = rows[0][0].X + rows[0][0].W / 2, y = rows[0][0].Y;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i]; if (i > 0) y -= spacing * r.Max(t => t.H);
                double x0 = r[0].X, x1 = r.Max(t => t.X + t.W);
                var dx = mode == 0 ? left - x0 : mode == 1 ? mid - (x0 + x1) / 2 : mode == 2 ? right - x1 : 0;
                foreach (var t in r) res.Add((t, dx, spacing > 0 ? y - t.Y : 0));
            }
            return res;
        }
    }

    /// <summary>一段文字的外框，X、Y 是左下角（文字基线），已转到文字方向。</summary>
    public class TBox { public double X, Y, W, H; public string Text = ""; public object Ref; }
}
