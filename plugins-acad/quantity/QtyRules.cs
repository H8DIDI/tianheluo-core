// 天河落 · 长度面积统计：分组汇总、标注位置、从文字里取数。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Thl.Acad.Qty
{
    public class Item
    {
        public string Kind = "", Layer = "", Color = "", Linetype = "", Mark = "", Space = "";
        public double Length, Area; public bool HasArea; public object Ref;
    }

    public class SumOptions
    {
        public bool ByLayer = true, ByColor, ByLinetype, ByKind, ByMark;
        public double Factor = 1; public int Decimals = 2; public string Unit = "m";
        public bool Lengths = true, Areas = true;
    }

    public static class QtyRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        public const string NoMark = "（旁边没有标注）";

        public static string Num(double v, int d) { var s = Math.Round(v, d, MidpointRounding.AwayFromZero).ToString("F" + d, IC); return s.Trim('-', '0', '.').Length == 0 ? s.TrimStart('-') : s; }

        static List<(string head, Func<Item, string> get)> Keys(SumOptions o)
        {
            var k = new List<(string, Func<Item, string>)>();
            if (o.ByMark) k.Add(("规格", i => i.Mark.Length == 0 ? NoMark : i.Mark)); if (o.ByLayer) k.Add(("图层", i => i.Layer)); if (o.ByKind) k.Add(("类型", i => i.Kind)); if (o.ByColor) k.Add(("颜色", i => i.Color)); if (o.ByLinetype) k.Add(("线型", i => i.Linetype));
            return k;
        }

        /// <summary>汇总表：第一行表头，最后一行合计。每组先分别按显示的小数位取整再相加，和人拿计算器加出来一样。</summary>
        public static List<string[]> Sum(IEnumerable<Item> items, SumOptions o)
        {
            var ks = Keys(o); var head = new List<string> { "序号" }; head.AddRange(ks.Select(k => k.head)); head.Add("数量");
            if (o.Lengths) head.Add($"长度（{o.Unit}）"); if (o.Areas) head.Add($"面积（{o.Unit}²）");
            var gs = items.GroupBy(i => string.Join("\u0001", ks.Select(k => k.get(i)))).Select(g => (k: ks.Select(x => x.get(g.First())).ToArray(), n: g.Count(), l: g.Sum(i => i.Length) * o.Factor, a: g.Sum(i => i.Area) * o.Factor * o.Factor)).ToList();
            gs.Sort((x, y) => { for (int i = 0; i < x.k.Length; i++) { var c = (x.k[i] == NoMark).CompareTo(y.k[i] == NoMark); if (c == 0) c = Natural(x.k[i], y.k[i]); if (c != 0) return c; } return 0; });   // 没有标注的排最后
            var res = new List<string[]> { head.ToArray() }; decimal tl = 0, ta = 0; int tn = 0, no = 0;
            foreach (var g in gs)
            {
                var r = new List<string> { (++no).ToString(IC) }; r.AddRange(g.k); r.Add(g.n.ToString(IC)); tn += g.n;
                if (o.Lengths) { var s = Num(g.l, o.Decimals); tl += decimal.Parse(s, IC); r.Add(s); } if (o.Areas) { var s = Num(g.a, o.Decimals); ta += decimal.Parse(s, IC); r.Add(s); }
                res.Add(r.ToArray());
            }
            var t = new List<string> { "合计" }; t.AddRange(ks.Select(_ => "")); t.Add(tn.ToString(IC)); if (o.Lengths) t.Add(tl.ToString("F" + o.Decimals, IC)); if (o.Areas) t.Add(ta.ToString("F" + o.Decimals, IC));
            res.Add(t.ToArray()); return res;
        }

        /// <summary>W2 在 W10 前；DN80 在 DN100 前。</summary>
        public static int Natural(string a, string b)
        {
            var x = Regex.Matches(a, @"\d+|\D+"); var y = Regex.Matches(b, @"\d+|\D+");
            for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
            {
                int c = double.TryParse(x[i].Value, NumberStyles.None, IC, out var p) && double.TryParse(y[i].Value, NumberStyles.None, IC, out var q) ? p.CompareTo(q) : string.Compare(x[i].Value, y[i].Value, StringComparison.CurrentCultureIgnoreCase);
                if (c != 0) return c;
            }
            return x.Count.CompareTo(y.Count);
        }

        // ---------------------------------------------------------------- 规格标注
        public const string DefaultMark = @"(?:DN|De|D|Φ|φ|ф)\s*\d+(?:\.\d+)?|\d+\s*[x×X*]\s*\d+";

        /// <summary>文字里的规格，统一写法：dn 100 → DN100，200*100 → 200×100。没有返回 null。</summary>
        public static string Mark(string text, Regex rx)
        {
            var m = rx.Match(text ?? ""); if (!m.Success) return null;
            var s = Regex.Replace(m.Value, @"\s+", ""); s = Regex.Replace(s, @"(?<=\d)[xX*](?=\d)", "×");
            if (Regex.IsMatch(s, @"^dn\d", RegexOptions.IgnoreCase)) return "DN" + s.Substring(2);
            if (Regex.IsMatch(s, @"^de\d", RegexOptions.IgnoreCase)) return "De" + s.Substring(2);
            return s.Replace('φ', 'Φ').Replace('ф', 'Φ');
        }

        // ---------------------------------------------------------------- 标注位置
        /// <summary>多边形里适合写字的点：重心在里面就用重心，不在（L 形、U 形）就取水平方向最宽一段的中点。</summary>
        public static (double x, double y) Inside(IList<(double x, double y)> p)
        {
            double a = 0, cx = 0, cy = 0, ox = p[0].x, oy = p[0].y;            // 减去起点：测量坐标很大，直接乘会丢精度
            for (int i = 0; i < p.Count; i++) { var (x0, y0) = (p[i].x - ox, p[i].y - oy); var q = p[(i + 1) % p.Count]; var (x1, y1) = (q.x - ox, q.y - oy); var k = x0 * y1 - x1 * y0; a += k; cx += (x0 + x1) * k; cy += (y0 + y1) * k; }
            if (Math.Abs(a) > 1e-12) { cx = cx / (3 * a) + ox; cy = cy / (3 * a) + oy; if (Widest(p, cy, cx, out _, out _)) return (cx, cy); }
            double lo = p.Min(t => t.y), hi = p.Max(t => t.y), best = -1; (double, double) r = (p.Average(t => t.x), p.Average(t => t.y));
            for (int i = 1; i < 24; i++) { var y = lo + (hi - lo) * (i + 0.137) / 24.3; Widest(p, y, null, out var x, out var w); if (w > best) { best = w; r = (x, y); } }
            return r;
        }

        // 水平线 y 穿过多边形，最宽一段的中点和宽度；at 有值时返回它在不在里面
        static bool Widest(IList<(double x, double y)> p, double y, double? at, out double mid, out double width)
        {
            var xs = new List<double>(); mid = 0; width = -1;
            for (int i = 0; i < p.Count; i++) { var s = p[i]; var e = p[(i + 1) % p.Count]; if (s.y > y != e.y > y) xs.Add(s.x + (y - s.y) / (e.y - s.y) * (e.x - s.x)); }
            xs.Sort(); var hit = false;
            for (int i = 0; i + 1 < xs.Count; i += 2) { if (at.HasValue && at > xs[i] && at < xs[i + 1]) hit = true; if (xs[i + 1] - xs[i] > width) { width = xs[i + 1] - xs[i]; mid = (xs[i] + xs[i + 1]) / 2; } }
            return hit;
        }

        // ---------------------------------------------------------------- 数字
        public static readonly string[] Takes = { "第一个数", "最后一个数", "所有的数" };

        /// <summary>从一段文字里取数。千分位逗号去掉，负号认，「1:100」这种比例不认。</summary>
        public static List<double> Numbers(string s, int take)
        {
            s = Regex.Replace(s ?? "", @"(?<=\d),(?=\d{3}(?!\d))", ""); s = Regex.Replace(s, @"\d+\s*[:：]\s*\d+", " ");
            var l = Regex.Matches(s, @"(?<![\d.A-Za-z)）])-?\d+(?:\.\d+)?|\d+(?:\.\d+)?").Cast<Match>().Select(m => double.Parse(m.Value, IC)).ToList();
            return l.Count == 0 || take == 2 ? l : new List<double> { take == 0 ? l[0] : l[l.Count - 1] };
        }

        /// <summary>相加时按出现过的最多小数位显示，避免 0.1+0.2 出一串尾数。</summary>
        public static string Total(IEnumerable<double> v) { decimal t = 0; foreach (var x in v) t += (decimal)x; return t.ToString("0.############", IC); }
    }
}
