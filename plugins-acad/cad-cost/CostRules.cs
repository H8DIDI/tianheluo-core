// 天河落 · 图上算量的规则：从哪算、怎么算。不引用 AutoCAD。
using System.Globalization;
using System.Text.RegularExpressions;

namespace Thl.Acad.CadCost
{
    /// <summary>图上量出来的一个东西，已经换算成米。</summary>
    public sealed class Got { public string Layer = "", Block = ""; public double L, A; public bool Closed; }
    public sealed class Rule { public string Code = "", Name = "", Unit = "", From = "", How = ""; public double Lab, Mat, Mac; public double Price => Lab + Mat + Mac; }

    public static class CostRules
    {
        /// <summary>一行：编号,名称,单位,从哪算,怎么算,单价　或　…,人工费,材料费,机械费。</summary>
        public static List<Rule> Read(IEnumerable<string[]> rows)
        {
            var r = new List<Rule>(); foreach (var w in rows)
            {
                if (w.Length == 0 || w[0].StartsWith("编号") || w.All(x => x.Length == 0)) continue; if (w.Length < 6) throw new ToolMsg($"「{string.Join(",", w)}」不够 6 列：编号,名称,单位,从哪算,怎么算,单价。"); var x0 = new Rule { Code = w[0], Name = w[1], Unit = w[2], From = w[3].Replace("：", ":"), How = w[4] }; if (!Regex.IsMatch(x0.From, "^(图层|图块):.+")) throw new ToolMsg($"「{x0.Code}」的「从哪算」要写成 图层:名字 或 图块:名字，可以用 *。"); double N(int i) => i < w.Length && w[i].Length > 0 ? Vals.Num(w[i], x0.Code + " 的价格") : 0;
                if (w.Length >= 8 && w.Skip(6).Take(2).Any(q => q.Length > 0)) { x0.Lab = N(5); x0.Mat = N(6); x0.Mac = N(7); } else x0.Mat = N(5); Eval(x0.How, 1, 1, 1); r.Add(x0);
            }
            if (r.Count == 0) throw new ToolMsg("还没有写算量规则。"); return r;
        }
        public static bool Like(string s, string p) => p.Split('|').Any(q => Regex.IsMatch(s, "^" + Regex.Escape(q.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase));
        /// <summary>一条规则在图上的工程量，和用到了几个对象。</summary>
        public static (double Q, int N) Take(Rule r, IEnumerable<Got> all) { bool lay = r.From.StartsWith("图层"); var p = r.From.Substring(3); var g = all.Where(x => lay ? x.Block.Length == 0 && Like(x.Layer, p) : x.Block.Length > 0 && Like(x.Block, p)).ToList(); return (g.Count == 0 ? 0 : Eval(r.How, g.Sum(x => x.L), g.Sum(x => x.A), g.Count), g.Count); }

        /// <summary>算式：长度、面积、个数加上 + - * / 和括号。</summary>
        public static double Eval(string s, double len, double area, double n)
        {
            var t = s.Replace("×", "*").Replace("÷", "/").Replace("（", "(").Replace("）", ")").Replace(" ", ""); int i = 0; Exception Bad() => new ToolMsg($"算式「{s}」看不懂。能用 长度、面积、个数、数字、加减乘除和括号。");
            double Sum() { double v = Mul(); while (i < t.Length && (t[i] == '+' || t[i] == '-')) v = t[i++] == '+' ? v + Mul() : v - Mul(); return v; }
            double Mul() { double v = One(); while (i < t.Length && (t[i] == '*' || t[i] == '/')) if (t[i++] == '*') v *= One(); else { double d = One(); if (d == 0) throw new ToolMsg($"算式「{s}」除以 0 了。"); v /= d; } return v; }
            double One()
            {
                if (i >= t.Length) throw Bad(); if (t[i] == '-') { i++; return -One(); } if (t[i] == '(') { i++; double v = Sum(); if (i >= t.Length || t[i++] != ')') throw Bad(); return v; }
                foreach (var (k, v) in new[] { ("长度", len), ("面积", area), ("个数", n) }) if (string.CompareOrdinal(t, i, k, 0, 2) == 0) { i += 2; return v; }
                int a = i; while (i < t.Length && (char.IsDigit(t[i]) || t[i] == '.')) i++; return i > a && double.TryParse(t.Substring(a, i - a), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : throw Bad();
            }
            var r = Sum(); if (i < t.Length) throw Bad(); return r;
        }
    }
}
