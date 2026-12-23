// 天河落 · 填充图案、线型、分形、函数曲线、冰裂纹。不引用 AutoCAD。
using System.Globalization;
using System.Text;
using KaifaTools.Kit;
using KaifaTools.PatternMaker;

namespace Thl.Acad.HatchArt
{
    public static class ArtRules
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture; static string G(double v) => (Math.Abs(v) < 1e-12 ? 0 : v).ToString("0.########", IC);
        public static readonly string[] Kinds = { "工字砖", "通缝砖", "三一错缝砖", "人字拼", "六边形", "木地板（错缝）", "斜格", "棋盘十字", "自己画一个单元" };
        internal static List<Row> Rows(int k, double w, double h, double ang, string own)
        {
            List<Row> r = k == 0 ? PatternMath.Brick(w, h, 2) : k == 1 ? PatternMath.Brick(w, h, 1) : k == 2 ? PatternMath.Brick(w, h, 3) : k == 3 ? PatternMath.Herringbone(h, Math.Max(2, (int)Math.Round(w / h))) : k == 4 ? PatternMath.Hex(w) : k == 5 ? PatternMath.Brick(w, h, 4) : k == 6 ? PatternMath.Turn(PatternMath.Brick(w, h, 1), Math.PI / 4) : k == 7 ? Seg(new[] { (w / 2, h * .2, w / 2, h * .8), (w * .2, h / 2, w * .8, h / 2) }, w, h) : Seg(own.Replace("\r", "").Split('\n').Where(l => l.Trim() != "").Select(l => { var v = Vals.Split(l).Select(x => Vals.Num(x, "坐标")).ToArray(); if (v.Length != 4) throw new ToolMsg("每条线 4 个数：x1,y1,x2,y2"); return (v[0], v[1], v[2], v[3]); }), w, h); return ang == 0 ? r : PatternMath.Turn(r, ang * Math.PI / 180);
        }
        internal static List<Row> Seg(IEnumerable<(double, double, double, double)> l, double w, double h) { var r = new List<Row>(); int bad = 0; foreach (var (a, b, c, d) in l) { var q = PatternMath.Segment(new P2(a, b), new P2(c, d), w, h, Math.Max(w, h) * 1e-4); if (q == null) bad++; else r.Add(q); } if (r.Count == 0) throw new ToolMsg("没有能做成图案的线。斜线的角度要能和单元的长宽对上，比如从一个角到另一个角。"); if (bad > 0) throw new ToolMsg($"有 {bad} 条线角度和单元对不上，做不成填充图案。把它改成连接单元格点的斜线。"); return r; }
        /// <summary>pat 文件一行：角度, 起点, 错开, 行距, 实线, -空白。</summary>
        internal static string Pat(string name, string desc, List<Row> rows) => "*" + name + "," + desc + "\r\n" + string.Join("\r\n", rows.Select(r => string.Join(",", new[] { r.Angle * 180 / Math.PI, r.X, r.Y, r.Shift, r.Offset }.Concat(r.Seg.Select((s, i) => i % 2 == 0 ? s : -s)).Select(G)))) + "\r\n";
        /// <summary>在 W×H 的框里把图案画出来，只给预览用。</summary>
        internal static Sketch Show(List<Row> rows, double W, double H)
        {
            var s = new Sketch(); s.On("预览", 8); foreach (var r in rows) { var u = new Pt(Math.Cos(r.Angle), Math.Sin(r.Angle)); var n = new Pt(-u.Y, u.X); double R = Math.Sqrt(W * W + H * H), o0 = (W / 2 - r.X) * n.X + (H / 2 - r.Y) * n.Y; int k0 = (int)Math.Floor((o0 - R) / Math.Abs(r.Offset)), k1 = (int)Math.Ceiling((o0 + R) / Math.Abs(r.Offset)); if (k1 - k0 > 600) continue; double per = r.Seg.Sum(); for (int k = k0; k <= k1; k++) { var p = new Pt(r.X, r.Y) + n * (k * r.Offset) + u * (k * r.Shift); if (!Clip(p, u, W, H, out double a, out double b)) continue; if (r.Seg.Length == 0) { s.Line(p + u * a, p + u * b); continue; } for (double t = Math.Floor(a / per) * per; t < b; t += per) { double x = Math.Max(a, t), y = Math.Min(b, t + r.Seg[0]); if (y > x) s.Line(p + u * x, p + u * y); } if (s.Items.Count > 6000) return s; } } s.On("框", 7); s.Rect(0, 0, W, H); return s;
        }
        static bool Clip(Pt p, Pt u, double W, double H, out double a, out double b) { a = -1e18; b = 1e18; foreach (var (q, d, m) in new[] { (p.X, u.X, W), (p.Y, u.Y, H) }) { if (Math.Abs(d) < 1e-12) { if (q < 0 || q > m) return false; continue; } double x = -q / d, y = (m - q) / d; a = Math.Max(a, Math.Min(x, y)); b = Math.Min(b, Math.Max(x, y)); } return b > a; }

        /// <summary>带字线型示意。</summary>
        public static Sketch LineShow(string t, double dash, double h, double gap, double len) { var s = new Sketch(); double tw = t == "" ? 0 : Sketch.Len(t) * h, x = 0; s.On("线", 4); while (x < len) { s.Line(x, 0, x + dash, 0); x += dash + gap; if (t != "") { s.Text(t, x, -h / 2, h); x += tw + gap; } } return s; }
        public static string Lin(string name, string t, double dash, double h, double gap) => $"*{name},{name} ---- {t} ----\r\nA,{G(dash)},{G(-gap)}" + (t == "" ? "" : $",[\"{t}\",STANDARD,S={G(h)},R=0.0,X=0,Y={G(-h / 2)}],{G(-(Sketch.Len(t) * h + gap))}") + "\r\n";

        // ---------------------------------------------------------------- 分形
        public static readonly (string N, string Ax, string Ru, double Ang, int It)[] Fr = { ("科赫雪花", "F--F--F", "F=F+F--F+F", 60, 4), ("龙形曲线", "FX", "X=X+YF+;Y=-FX-Y", 90, 11), ("希尔伯特曲线", "A", "A=+BF-AFA-FB+;B=-AF+BFB+FA-", 90, 5), ("谢尔宾斯基三角", "F-G-G", "F=F-G+F+G-F;G=GG", 120, 6), ("高斯帕曲线", "A", "A=A-B--B+A++AA+B-;B=+A-BB--B-A++A+B", 60, 4), ("分形树", "X", "X=F+[[X]-X]-F[-FX]+X;F=FF", 25, 5), ("灌木", "F", "F=FF+[+F-F-F]-[-F+F+F]", 22.5, 4), ("方形科赫", "F+F+F+F", "F=F+F-F-FF+F+F-F", 90, 3), ("自己写规则", "", "", 0, 0) };
        public static Sketch Fractal(string ax, string rules, double ang, int it, double size, double turn)
        {
            var ru = new Dictionary<char, string>(); foreach (var r in rules.Split(';', '；', '\n')) { var t = r.Trim(); if (t == "") continue; if (t.Length < 2 || t[1] != '=') throw new ToolMsg($"规则「{t}」写成 F=F+F--F+F 这样。"); ru[t[0]] = t.Substring(2); } if (ax.Trim() == "") throw new ToolMsg("起始串不能空。"); var cur = ax.Trim(); for (int i = 0; i < it; i++) { var b = new StringBuilder(); foreach (char c in cur) { b.Append(ru.TryGetValue(c, out var q) ? q : c.ToString()); if (b.Length > 1500000) throw new ToolMsg("层数太多，线太多了，减少一层。"); } cur = b.ToString(); }
            double a = turn * Math.PI / 180, d = ang * Math.PI / 180; var p = new Pt(0, 0); var st = new Stack<(Pt, double)>(); var all = new List<List<Pt>>(); var now = new List<Pt> { p }; void End() { if (now.Count > 1) all.Add(now); } int n = 0; foreach (char c in cur) { if (c == 'F' || c == 'G' || c == 'A' && ru.ContainsKey('A') && !cur.Contains('F') || c == 'B' && ru.ContainsKey('B') && !cur.Contains('F')) { p = p + new Pt(Math.Cos(a), Math.Sin(a)); now.Add(p); n++; } else if (c == 'f') { End(); p = p + new Pt(Math.Cos(a), Math.Sin(a)); now = new List<Pt> { p }; } else if (c == '+') a += d; else if (c == '-') a -= d; else if (c == '[') st.Push((p, a)); else if (c == ']') { if (st.Count == 0) throw new ToolMsg("方括号没有成对。"); End(); (p, a) = st.Pop(); now = new List<Pt> { p }; } } End(); if (n == 0) throw new ToolMsg("规则里没有画线的 F。"); if (n > 200000) throw new ToolMsg($"有 {n} 段线，太多了，减少一层。"); double x0 = all.Min(l => l.Min(q => q.X)), y0 = all.Min(l => l.Min(q => q.Y)), x1 = all.Max(l => l.Max(q => q.X)), y1 = all.Max(l => l.Max(q => q.Y)), k = size / Math.Max(1e-9, Math.Max(x1 - x0, y1 - y0)); var s = new Sketch(); s.On("THL-图案", 4); foreach (var l in all) s.Poly(l.Select(q => new Pt((q.X - x0) * k, (q.Y - y0) * k))); return s;
        }

        /// <summary>冰裂纹：随机点的泰森多边形，缩进 gap 一半。</summary>
        public static Sketch Crack(double w, double h, double cell, double gap, int seed, double even)
        {
            int n = (int)(w * h / cell / cell); if (n > 4000) throw new ToolMsg("格子太多，把石块尺寸加大。"); if (n < 2) throw new ToolMsg("石块比范围还大。"); var rd = new Random(seed); var p = Enumerable.Range(0, n).Select(_ => new Pt(rd.NextDouble() * w, rd.NextDouble() * h)).ToList(); List<Pt> Cell(int i) { var c = new List<Pt> { new Pt(0, 0), new Pt(w, 0), new Pt(w, h), new Pt(0, h) }; var a = p[i]; foreach (var j in Enumerable.Range(0, n).Where(j => j != i).OrderBy(j => a.To(p[j])).Take(40)) { var b = p[j]; double d2 = a.To(b) / 2; double far = c.Max(q => q.To(a)); if (d2 > far) break; var m = (a + b) * .5; var u = b - a; c = Half(c, q => (m.X - q.X) * u.X + (m.Y - q.Y) * u.Y); if (c.Count < 3) break; } return c; }
            int it = (int)Math.Round(even * 5); for (int k = 0; k < it; k++) p = Enumerable.Range(0, n).Select(i => { var c = Cell(i); return c.Count < 3 ? p[i] : new Pt(c.Average(q => q.X), c.Average(q => q.Y)); }).ToList(); var s = new Sketch(); s.On("THL-图案", 4); for (int i = 0; i < n; i++) { var c = Cell(i); if (c.Count < 3) continue; if (gap > 0) { var src = c; for (int e = 0; e < src.Count; e++) { var a = src[e]; var b = src[(e + 1) % src.Count]; double l = a.To(b); if (l < 1e-9) continue; var nn = new Pt(-(b.Y - a.Y) / l, (b.X - a.X) / l); c = Half(c, q => (q.X - a.X) * nn.X + (q.Y - a.Y) * nn.Y - gap / 2); if (c.Count < 3) break; } } if (c.Count > 2) s.Poly(c, true); } return s;
        }
        static List<Pt> Half(List<Pt> p, Func<Pt, double> f) { var o = new List<Pt>(); for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; double da = f(a), db = f(b); if (da >= 0) o.Add(a); if (da >= 0 != db >= 0) o.Add(a + (b - a) * (da / (da - db))); } return o; }

        // ---------------------------------------------------------------- 函数曲线
        /// <summary>算式求值：+ - * / ^、括号、sin cos tan asin acos atan sqrt abs ln log exp、pi、e，变量 x 或 t。</summary>
        public static double Eval(string f, double x) { int i = 0; f = f.Replace(" ", "").ToLowerInvariant(); double v = Sum(f, ref i, x); if (i < f.Length) throw new ToolMsg($"算式「{f}」第 {i + 1} 个字看不懂。"); return v; }
        static double Sum(string f, ref int i, double x) { double v = Mul(f, ref i, x); while (i < f.Length && (f[i] == '+' || f[i] == '-')) { char c = f[i++]; double r = Mul(f, ref i, x); v = c == '+' ? v + r : v - r; } return v; }
        static double Mul(string f, ref int i, double x) { double v = Neg(f, ref i, x); while (i < f.Length && (f[i] == '*' || f[i] == '/')) { char c = f[i++]; double r = Neg(f, ref i, x); v = c == '*' ? v * r : v / r; } return v; }
        static double Neg(string f, ref int i, double x) { if (i < f.Length && f[i] == '-') { i++; return -Neg(f, ref i, x); } double v = Atom(f, ref i, x); if (i < f.Length && f[i] == '^') { i++; v = Math.Pow(v, Neg(f, ref i, x)); } return v; }
        static double Atom(string f, ref int i, double x)
        {
            if (i >= f.Length) throw new ToolMsg("算式没写完。"); if (f[i] == '(') { i++; double v = Sum(f, ref i, x); if (i >= f.Length || f[i] != ')') throw new ToolMsg("括号没有成对。"); i++; return v; } int s = i; if (char.IsDigit(f[i]) || f[i] == '.') { while (i < f.Length && (char.IsDigit(f[i]) || f[i] == '.')) i++; return Vals.Num(f.Substring(s, i - s), "数字"); } while (i < f.Length && char.IsLetter(f[i])) i++; var w = f.Substring(s, i - s); if (w == "x" || w == "t") return x; if (w == "pi") return Math.PI; if (w == "e") return Math.E; if (i >= f.Length || f[i] != '(') throw new ToolMsg(w == "" ? $"算式里的「{f[i]}」看不懂。" : $"不认识「{w}」。"); double a = Atom(f, ref i, x); switch (w) { case "sin": return Math.Sin(a); case "cos": return Math.Cos(a); case "tan": return Math.Tan(a); case "asin": return Math.Asin(a); case "acos": return Math.Acos(a); case "atan": return Math.Atan(a); case "sqrt": return Math.Sqrt(a); case "abs": return Math.Abs(a); case "ln": return Math.Log(a); case "log": return Math.Log10(a); case "exp": return Math.Exp(a); case "sinh": return Math.Sinh(a); case "cosh": return Math.Cosh(a); default: throw new ToolMsg($"不认识函数「{w}」。"); }
        }
        public static Sketch Curve(int kind, string fx, string fy, double a, double b, int n, double k) { var s = new Sketch(); s.On("THL-图案", 4); var run = new List<Pt>(); void End() { if (run.Count > 1) s.Poly(run); run = new List<Pt>(); } for (int i = 0; i <= n; i++) { double t = a + (b - a) * i / n, u = kind == 0 ? t : Eval(fx, t), v = Eval(kind == 0 ? fx : fy, t); if (kind == 2) { double r = u; u = r * Math.Cos(t); v = r * Math.Sin(t); } if (double.IsNaN(u + v) || double.IsInfinity(u + v) || Math.Abs(v) > 1e7 || Math.Abs(u) > 1e7) { End(); continue; } run.Add(new Pt(u * k, v * k)); } End(); if (s.Items.Count == 0) throw new ToolMsg("这个范围里算不出曲线。"); return s; }
    }
}
