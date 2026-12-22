// 天河落 · 图层标准化：标准表的读写、和图上比出要改什么。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Layers
{
    /// <summary>一个图层。空字符串 = 标准里没规定。</summary>
    public class LayerDef
    {
        public string Name = "", Color = "", Linetype = "", Weight = "", Plot = "", Desc = "";
        public List<string> Old = new List<string>();        // 标准表里：哪些旧名字要归到这个图层，可以用 * ?
        public int Count; public object Ref;                  // 图上的：有多少对象
    }

    public enum Act { Props, Rename, Merge, Unknown }

    public class Step
    {
        public Act Act; public LayerDef From, To; public List<(string what, string old, string now)> Props = new List<(string, string, string)>();
        public string Kind => Act == Act.Props ? "改设置" : Act == Act.Rename ? "改名" : Act == Act.Merge ? "并入" : "标准里没有";
        public string Text => (Act == Act.Rename || Act == Act.Merge ? "→ " + To.Name : "") + (Props.Count > 0 ? (Act == Act.Props ? "" : "，") + string.Join("，", Props.Select(p => $"{p.what} {p.old} 改成 {p.now}")) : "");
    }

    public static class LayerRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public static readonly string[] Head = { "图层名", "颜色", "线型", "线宽", "打印", "说明", "原来的图层名" };
        static readonly string[] ColorNames = { "", "红", "黄", "绿", "青", "蓝", "洋红", "白" };
        public static readonly int[] Weights = { 0, 5, 9, 13, 15, 18, 20, 25, 30, 35, 40, 50, 53, 60, 70, 80, 90, 100, 106, 120, 140, 158, 200, 211 };

        // ---------------------------------------------------------------- 写法统一
        /// <summary>1 到 255，或「红,绿,蓝」真彩色；认颜色名。认不出返回 null，空返回空。</summary>
        public static string NormColor(string s)
        {
            s = (s ?? "").Trim().Replace('，', ','); if (s.Length == 0) return "";
            var i = Array.IndexOf(ColorNames, s.TrimEnd('色')); if (i > 0) return i.ToString(IC); if (s == "黑" || s == "黑色") return "7";
            if (Regex.IsMatch(s, @"^\d{1,3}(\.0+)?$") && double.Parse(s, IC) is double d && d >= 1 && d <= 255) return ((int)d).ToString(IC);
            var p = s.Split(','); if (p.Length == 3 && p.All(x => byte.TryParse(x.Trim(), NumberStyles.None, IC, out _))) return string.Join(",", p.Select(x => int.Parse(x.Trim(), IC).ToString(IC)));
            return null;
        }

        /// <summary>线宽统一成「0.25」；「默认」原样。只认 AutoCAD 有的线宽。</summary>
        public static string NormWeight(string s)
        {
            s = Regex.Replace((s ?? "").Trim(), @"\s*(mm|毫米)$", "", RegexOptions.IgnoreCase); if (s.Length == 0) return ""; if (s == "默认" || s.Equals("default", StringComparison.OrdinalIgnoreCase)) return "默认";
            if (!double.TryParse(s, NumberStyles.Float, IC, out var d)) return null; var n = (int)Math.Round(d * 100);
            return Math.Abs(d * 100 - n) < 1e-6 && Weights.Contains(n) ? Weight(n) : null;
        }
        public static string Weight(int hundredths) => hundredths < 0 ? "默认" : (hundredths / 100.0).ToString("0.00", IC);

        static string NormPlot(string s) { s = (s ?? "").Trim(); return s.Length == 0 ? "" : s == "是" || s == "打印" || s == "1" || s.Equals("Y", StringComparison.OrdinalIgnoreCase) ? "是" : s == "否" || s == "不打印" || s == "0" || s.Equals("N", StringComparison.OrdinalIgnoreCase) ? "否" : null; }

        // ---------------------------------------------------------------- 标准表
        public static List<LayerDef> FromSheet(XSheet sh, List<string> notes)
        {
            int hr = -1; int[] at = null;
            for (int r = 0; r < Math.Min(sh.Rows, 10) && hr < 0; r++)
            {
                var c = Head.Select(h => Enumerable.Range(0, sh.Cols).FirstOrDefault(i => Hit(sh[r, i], h)) is int k && Hit(sh[r, k], h) ? k : -1).ToArray();
                if (c[0] >= 0) { hr = r; at = c; }
            }
            if (hr < 0) throw new FormatException("标准表里找不到「图层名」这一列。可以先点「把当前图的图层导出成标准表」，在它上面改。");
            var res = new List<LayerDef>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int r = hr + 1; r < sh.Rows; r++)
            {
                string G(int k) => at[k] < 0 ? "" : sh[r, at[k]].Trim();
                var n = G(0); if (n.Length == 0) continue;
                if (BadName(n)) { notes.Add($"第 {r + 1} 行「{n}」有不能用的字符，跳过。"); continue; }
                if (!seen.Add(n)) { notes.Add($"第 {r + 1} 行「{n}」重复，只用第一次出现的。"); continue; }
                string Chk(string v, string raw, string what) { if (v != null) return v; notes.Add($"第 {r + 1} 行「{n}」的{what}「{raw}」认不出，这一项不改。"); return ""; }
                res.Add(new LayerDef
                {
                    Name = n, Color = Chk(NormColor(G(1)), G(1), "颜色"), Linetype = G(2), Weight = Chk(NormWeight(G(3)), G(3), "线宽"), Plot = Chk(NormPlot(G(4)), G(4), "打印"), Desc = G(5),
                    Old = G(6).Split(new[] { ';', '；', '、', '\n', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(),
                });
            }
            if (res.Count == 0) throw new FormatException("标准表里一个图层都没有。");
            return res;
        }
        static bool Hit(string cell, string head) { cell = Regex.Replace(cell ?? "", @"[（(].*$", "").Trim(); return cell == head || head == "图层名" && (cell == "图层" || cell == "名称" || cell == "标准图层名") || head == "原来的图层名" && (cell == "旧图层名" || cell == "原图层名" || cell == "别名"); }
        public static bool BadName(string n) => n.IndexOfAny("<>/\\\":;?*|=`".ToCharArray()) >= 0 || n.Length > 255;

        public static XlsxLite.OutSheet ToSheet(IEnumerable<LayerDef> l) => new XlsxLite.OutSheet
        {
            Name = "图层标准",
            Rows = new[] { new List<object> { "图层名", "颜色（1-255 或 红,绿,蓝）", "线型", "线宽", "打印", "说明", "原来的图层名（多个用分号隔开，可以用 * ?）" } }.Concat(l.Select(d => new List<object> { d.Name, d.Color, d.Linetype, d.Weight, d.Plot, d.Desc, string.Join("；", d.Old) })).ToList(),
        };

        // ---------------------------------------------------------------- 比
        static bool Wild(string pat, string name) => Regex.IsMatch(name, "^" + Regex.Escape(pat).Replace(@"\*", ".*").Replace(@"\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        /// <summary>图上的图层和标准表比。先看名字，再看旧名字（写全的优先于带 * 的）。0 层和 Defpoints 只看设置，不改名。</summary>
        public static List<Step> Plan(IList<LayerDef> cur, IList<LayerDef> std)
        {
            var by = std.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase); var res = new List<Step>();
            var have = new HashSet<string>(cur.Select(c => c.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var c in cur)
            {
                var fix = c.Name == "0" || c.Name.Equals("Defpoints", StringComparison.OrdinalIgnoreCase);
                if (by.TryGetValue(c.Name, out var t))
                {
                    var s = new Step { Act = Act.Props, From = c, To = t }; Cmp(s);
                    if (c.Name != t.Name && !fix) s.Act = Act.Rename;                       // 只差大小写
                    if (s.Props.Count > 0 || s.Act == Act.Rename) res.Add(s);
                    continue;
                }
                if (fix) continue;
                t = std.FirstOrDefault(d => d.Old.Any(o => o.Equals(c.Name, StringComparison.OrdinalIgnoreCase))) ?? std.FirstOrDefault(d => d.Old.Any(o => o.IndexOfAny(new[] { '*', '?' }) >= 0 && Wild(o, c.Name)));
                if (t == null) { res.Add(new Step { Act = Act.Unknown, From = c }); continue; }
                var m = new Step { From = c, To = t, Act = have.Add(t.Name) ? Act.Rename : Act.Merge };
                if (m.Act == Act.Rename) Cmp(m);
                res.Add(m);
            }
            return res.OrderBy(s => s.Act == Act.Unknown ? 1 : 0).ToList();
        }

        static void Cmp(Step s)
        {
            void P(string w, string a, string b) { if (b.Length > 0 && !a.Equals(b, StringComparison.OrdinalIgnoreCase)) s.Props.Add((w, a, b)); }
            P("颜色", s.From.Color, s.To.Color); P("线型", s.From.Linetype, s.To.Linetype); P("线宽", s.From.Weight, s.To.Weight); P("打印", s.From.Plot, s.To.Plot); P("说明", s.From.Desc, s.To.Desc);
        }
    }
}
