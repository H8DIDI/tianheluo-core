// 天河落 · 雨污水管网：暴雨强度、设计流量、曼宁公式选管、管底标高。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.PipeNet
{
    public sealed class Seg { public string A = "", B = ""; public double L, F, Q1, GA, GB; public double SumF, SumQ1, T, Q, V, Fill, I, InA, InB; public int D; public string Warn = ""; public Pt PA, PB; public List<Pt> Path; }
    public sealed class Opt { public bool Rain = true; public double A1 = 10, C = 0.8, P = 3, Tb = 10, Nn = 0.7, Psi = 0.65, T1 = 10, Q0 = 0.6, N = 0.013, Cover = 0.7, Imin = 0.003, Imax = 0.05, Vmin = 0.75, Vmax = 5, Thick = 0.05; public int[] Dn = { 300, 400, 500, 600, 800, 1000, 1200, 1500, 1800, 2000 }; public bool Top = true; }

    public static class NetRules
    {
        static string F(double v, int d = 2) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
        /// <summary>暴雨强度 L/(s·ha)：q = 167·A1·(1 + C·lgP)/(t + b)^n。</summary>
        public static double Storm(Opt o, double t) => 167 * o.A1 * (1 + o.C * Math.Log10(o.P)) / Math.Pow(t + o.Tb, o.Nn);
        /// <summary>生活污水总变化系数，按 GB 50014-2021 表 4.1.15 内插，q 是平均日流量 L/s。</summary>
        public static double Kz(double q) { double[] x = { 5, 15, 40, 70, 100, 200, 500, 1000 }, y = { 2.7, 2.4, 2.1, 2.0, 1.9, 1.8, 1.6, 1.5 }; if (q <= x[0]) return y[0]; for (int i = 1; i < x.Length; i++) if (q <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (q - x[i - 1]) / (x[i] - x[i - 1]); return 1.5; }
        /// <summary>污水管最大设计充满度（GB 50014 表 5.2.4）。</summary>
        public static double MaxFill(int d) => d <= 300 ? 0.55 : d <= 450 ? 0.65 : d <= 900 ? 0.70 : 0.75;
        /// <summary>圆管曼宁：流量 L/s、流速 m/s。h 是充满度。</summary>
        public static (double Q, double V) Flow(int dn, double h, double i, double n) { double D = dn / 1000.0; if (h <= 0 || i <= 0) return (0, 0); double a = 2 * Math.Acos(1 - 2 * Math.Min(1, h)), A = D * D / 8 * (a - Math.Sin(a)), R = A / (a * D / 2), v = Math.Pow(R, 2.0 / 3) * Math.Sqrt(i) / n; return (A * v * 1000, v); }
        public static double FillOf(int dn, double i, double n, double q) { double a = 0, b = 0.93; if (Flow(dn, b, i, n).Q < q) return 1; for (int k = 0; k < 60; k++) { double m = (a + b) / 2; if (Flow(dn, m, i, n).Q < q) a = m; else b = m; } return b; }

        /// <summary>按上下游关系排序，检查分叉和回路。每个井最多一条下游管。</summary>
        public static List<Seg> Order(IList<Seg> s) { var dup = s.GroupBy(x => x.A).FirstOrDefault(g => g.Count() > 1); if (dup != null) throw new ToolMsg($"井 {dup.Key} 有 {dup.Count()} 条下游管，雨污水管网一个井只能往一个方向流。"); var r = new List<Seg>(); var left = s.ToList(); while (left.Count > 0) { var ready = left.Where(x => !left.Any(y => y.B == x.A)).ToList(); if (ready.Count == 0) throw new ToolMsg("管网里有回路：" + string.Join("、", left.Take(4).Select(x => x.A + "-" + x.B))); r.AddRange(ready); foreach (var x in ready) left.Remove(x); } return r; }

        public static List<Seg> Run(IList<Seg> segs, Opt o)
        {
            var l = Order(segs); foreach (var s in l)
            {
                if (s.L <= 0) throw new ToolMsg($"管段 {s.A}-{s.B} 长度要大于 0。"); var up = l.TakeWhile(x => x != s).Where(x => x.B == s.A).ToList(); s.SumF = s.F + up.Sum(x => x.SumF); double q1 = s.Q1 + up.Sum(x => x.SumQ1); s.SumQ1 = q1; s.T = up.Count == 0 ? o.T1 : up.Max(x => x.T + x.L / Math.Max(.1, x.V) / 60);
                if (o.Rain) s.Q = Storm(o, s.T) * o.Psi * s.SumF + q1; else { double av = o.Q0 * s.SumF; s.Q = av * Kz(av) + q1; } if (s.Q <= 0) throw new ToolMsg($"管段 {s.A}-{s.B} 没有流量：汇水面积和集中流量都是 0。"); double ground = (s.GA - s.GB) / s.L; int d0 = up.Count == 0 ? 0 : up.Max(x => x.D); bool ok = false;
                foreach (var d in o.Dn.OrderBy(x => x)) { if (d < d0) continue; double h = o.Rain ? 1 : MaxFill(d), i = Math.Max(o.Imin, Math.Min(o.Imax, ground)); double need = Need(d, h, o.N, s.Q); i = Math.Max(i, need); if (i > o.Imax + 1e-12 && d != o.Dn.Max()) continue; s.D = d; s.I = i; s.Fill = o.Rain ? 1 : FillOf(d, i, o.N, s.Q); s.V = Flow(d, s.Fill, i, o.N).V; if (s.V < o.Vmin) { double k = i; for (int t = 0; t < 400 && s.V < o.Vmin && k < o.Imax; t++) { k = Math.Min(o.Imax, k * 1.02); s.Fill = o.Rain ? 1 : FillOf(d, k, o.N, s.Q); s.V = Flow(d, s.Fill, k, o.N).V; } s.I = k; } ok = true; break; }
                s.I = Math.Ceiling(s.I * 1e4 - 1e-6) / 1e4; s.Fill = o.Rain ? 1 : FillOf(s.D, s.I, o.N, s.Q); s.V = Flow(s.D, s.Fill, s.I, o.N).V; if (!ok || s.I > o.Imax + 1e-9) s.Warn += "最大管径也不够；"; if (s.V < o.Vmin - 1e-9) s.Warn += "流速偏小；"; if (s.V > o.Vmax) s.Warn += "流速偏大；";
                double Dm = s.D / 1000.0, inv = s.GA - o.Cover - o.Thick - Dm; foreach (var u in up) inv = Math.Min(inv, o.Top ? u.InB + u.D / 1000.0 - Dm : u.InB + (u.Fill * u.D - s.Fill * s.D) / 1000.0); foreach (var u in up) inv = Math.Min(inv, u.InB); double end = inv - s.I * s.L, lim = s.GB - o.Cover - o.Thick - Dm; if (end > lim) { double dz = end - lim; inv -= dz; end -= dz; } s.InA = inv; s.InB = end; double deep = Math.Max(s.GA - s.InA, s.GB - s.InB); if (deep > 7) s.Warn += "埋深超过 7 m；";
            }
            return l;
        }
        static double Need(int d, double h, double n, double q) { double unit = Flow(d, h, 1, n).Q; return Math.Pow(q / unit, 2); }

        public static List<string[]> Rows(IList<Seg> l, Opt o) { var r = new List<string[]> { new[] { "起井", "止井", "长 m", "累计面积 ha", o.Rain ? "集水时间 min" : "变化系数", "流量 L/s", "管径", "坡度 ‰", "流速 m/s", o.Rain ? "满流能力 L/s" : "充满度", "起地面", "止地面", "起管底", "止管底", "起埋深", "止埋深", "提醒" } }; foreach (var s in l) r.Add(new[] { s.A, s.B, F(s.L), F(s.SumF, 3), o.Rain ? F(s.T, 1) : F(Kz(o.Q0 * s.SumF), 2), F(s.Q, 1), "DN" + s.D, F(s.I * 1000, 1), F(s.V), o.Rain ? F(Flow(s.D, 1, s.I, o.N).Q, 1) : F(s.Fill), F(s.GA, 3), F(s.GB, 3), F(s.InA, 3), F(s.InB, 3), F(s.GA - s.InA), F(s.GB - s.InB), s.Warn.TrimEnd('；') }); return r; }
        /// <summary>表格行：起井,止井,长度,本段面积ha,集中流量L/s,起点地面,终点地面。</summary>
        public static List<Seg> Read(List<string[]> rows) => rows.Select(r => { if (r.Length < 7) throw new ToolMsg("每行 7 个数：起井,止井,长度 m,本段面积 ha,集中流量 L/s,起点地面标高,终点地面标高。有一行只有 " + r.Length + " 个。"); double N(int i, string w) => r[i] == "" ? 0 : Vals.Num(r[i], w); return new Seg { A = r[0], B = r[1], L = N(2, "长度"), F = N(3, "面积"), Q1 = N(4, "集中流量"), GA = N(5, "地面标高"), GB = N(6, "地面标高") }; }).ToList();

        /// <summary>由线认管网：端点靠近的合成一个井；从出口往回定流向；ground 给井的地面标高。</summary>
        public static List<Seg> FromLines(IList<List<Pt>> lines, Pt outlet, double tol, double unit, Func<Pt, double?> ground, string pre)
        {
            var node = new List<Pt>(); int N(Pt p) { for (int i = 0; i < node.Count; i++) if (node[i].To(p) <= tol) return i; node.Add(p); return node.Count - 1; } var e = lines.Where(l => l.Count > 1).Select(l => (A: N(l[0]), B: N(l[l.Count - 1]), P: l)).Where(x => x.A != x.B).ToList(); if (e.Count == 0) throw new ToolMsg("没有选到管线。"); int o = Enumerable.Range(0, node.Count).OrderBy(i => node[i].To(outlet)).First(); var seen = new HashSet<int> { o }; var q = new Queue<int>(); q.Enqueue(o); var used = new HashSet<int>(); var res = new List<(int Up, int Dn, List<Pt> P)>(); while (q.Count > 0) { int d = q.Dequeue(); for (int i = 0; i < e.Count; i++) { if (used.Contains(i) || e[i].A != d && e[i].B != d) continue; used.Add(i); int u = e[i].A == d ? e[i].B : e[i].A; if (!seen.Add(u)) throw new ToolMsg("管网有回路，算不了：雨污水管要像树一样汇到出口。"); res.Add((u, d, e[i].A == d ? Enumerable.Reverse(e[i].P).ToList() : e[i].P)); q.Enqueue(u); } } if (used.Count < e.Count) throw new ToolMsg($"有 {e.Count - used.Count} 条管没有连到出口。检查端点是不是断开了，或者把合并距离加大。");
            // 编号：从最远的上游往下游
            var len = new Dictionary<int, double> { [o] = 0 }; foreach (var r in res) len[r.Up] = len[r.Dn] + PLen(r.P); var no = len.OrderByDescending(x => x.Value).Select((x, i) => (x.Key, i)).ToDictionary(x => x.Key, x => pre + (x.i + 1)); return res.Select(r => { double? a = ground(node[r.Up]), b = ground(node[r.Dn]); if (a == null || b == null) throw new ToolMsg($"井 {(a == null ? no[r.Up] : no[r.Dn])} 附近没找到地面标高文字，把查找距离加大。"); return new Seg { A = no[r.Up], B = no[r.Dn], L = PLen(r.P) / unit, GA = a.Value, GB = b.Value, PA = node[r.Up], PB = node[r.Dn], Path = r.P }; }).ToList();
        }
        public static double PLen(IList<Pt> p) => Enumerable.Range(1, p.Count - 1).Sum(i => p[i - 1].To(p[i]));
        /// <summary>每段管汇水面积：按每段长度占比分总面积。</summary>
        public static void Share(IList<Seg> s, double total) { double L = s.Sum(x => x.L); foreach (var x in s) x.F = total * x.L / L; }

        public static Sketch Plan(IList<Seg> l, double h, bool rain, double unit)
        {
            var s = new Sketch(); string pre = rain ? "THL-雨水" : "THL-污水"; short col = rain ? (short)4 : (short)6; var done = new HashSet<string>(); foreach (var x in l) { var p = x.Path ?? new List<Pt> { x.PA, x.PB }; int k = p.Count / 2; var a = p[k - 1]; var b = p[k]; var m = (a + b) * .5; var u = (b - a) * (1 / Math.Max(1e-9, a.To(b))); double g = Math.Atan2(u.Y, u.X) * 180 / Math.PI; var n = new Pt(-u.Y, u.X); if (g > 90.01 || g <= -89.99) { g += g > 0 ? -180 : 180; n = n * -1; } s.On(pre + "-标注", 3); var t = m + n * (h * .5); s.Text($"DN{x.D} L={F(x.L, 1)} i={F(x.I * 1000, 1)}‰", t.X, t.Y, h, 1, g); s.On(pre + "-流向", col); var c = m - n * (h * 1.2); s.Line(c - u * (h * 2), c + u * (h * 2)); s.Poly(new[] { c + u * h - n * (h * .4), c + u * (h * 2), c + u * h + n * (h * .4) }); }
            foreach (var x in l) foreach (var (id, p, g, inv) in new[] { (x.A, x.PA, x.GA, x.InA), (x.B, x.PB, x.GB, l.Any(y => y.A == x.B) ? l.First(y => y.A == x.B).InA : x.InB) }) { if (!done.Add(id)) continue; s.On(pre + "-井", col); s.Circle(p.X, p.Y, .35 * unit); s.On(pre + "-标注", 3); double X = p.X + h, Y = p.Y + h; s.Line(p.X, p.Y, X, Y); s.Line(X, Y, X + h * 7, Y); s.Text(id + " " + F(g, 3), X + h * .3, Y + h * .3, h); s.Text(F(inv, 3), X + h * .3, Y - h * 1.3, h); } return s;
        }
        /// <summary>化粪池有效容积 m³：污水 + 污泥（建筑给排水标准 GB 50015-2019 4.10.15）。</summary>
        public static (double Vw, double Vn, double V) Septic(double m, double bf, double qw, double tw, double qn, double tn, double bx, double ms) { double w = m * bf / 100 * qw * tw / (24 * 1000), n = m * bf / 100 * qn * tn * (1 - bx / 100) * ms * 1.2 / ((1 - 0.90) * 1000); return (w, n, w + n); }
    }
}
