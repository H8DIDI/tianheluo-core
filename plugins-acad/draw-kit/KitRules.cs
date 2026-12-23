// 天河落 · 对齐分布、沿线排列、散布。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.DrawKit
{
    public struct Bx { public double X0, Y0, X1, Y1; public Bx(double a, double b, double c, double d) { X0 = a; Y0 = b; X1 = c; Y1 = d; } public double W => X1 - X0; public double H => Y1 - Y0; public double Cx => (X0 + X1) / 2; public double Cy => (Y0 + Y1) / 2; }
    public static class KitRules
    {
        public static readonly string[] Ways = { "左对齐", "右对齐", "左右居中", "上对齐", "下对齐", "上下居中", "横向等间距", "纵向等间距", "排成网格" };
        /// <summary>每个对象要挪多少。gap 小于 0 = 两头不动、中间均分。</summary>
        public static List<Pt> Align(IList<Bx> b, int way, double gap, int cols)
        {
            var r = b.Select(_ => new Pt(0, 0)).ToList(); if (b.Count == 0) return r; double x0 = b.Min(q => q.X0), x1 = b.Max(q => q.X1), y0 = b.Min(q => q.Y0), y1 = b.Max(q => q.Y1); if (way < 6) { for (int i = 0; i < b.Count; i++) r[i] = way == 0 ? new Pt(x0 - b[i].X0, 0) : way == 1 ? new Pt(x1 - b[i].X1, 0) : way == 2 ? new Pt((x0 + x1) / 2 - b[i].Cx, 0) : way == 3 ? new Pt(0, y1 - b[i].Y1) : way == 4 ? new Pt(0, y0 - b[i].Y0) : new Pt(0, (y0 + y1) / 2 - b[i].Cy); return r; }
            if (way == 6) { var o = Enumerable.Range(0, b.Count).OrderBy(i => b[i].Cx).ToList(); double g = gap >= 0 ? gap : b.Count < 2 ? 0 : (x1 - x0 - b.Sum(q => q.W)) / (b.Count - 1), x = x0; foreach (int i in o) { r[i] = new Pt(x - b[i].X0, 0); x += b[i].W + g; } return r; }
            if (way == 7) { var o = Enumerable.Range(0, b.Count).OrderByDescending(i => b[i].Cy).ToList(); double g = gap >= 0 ? gap : b.Count < 2 ? 0 : (y1 - y0 - b.Sum(q => q.H)) / (b.Count - 1), y = y1; foreach (int i in o) { r[i] = new Pt(0, y - b[i].Y1); y -= b[i].H + g; } return r; }
            double cw = b.Max(q => q.W) + Math.Max(0, gap), ch = b.Max(q => q.H) + Math.Max(0, gap); cols = Math.Max(1, cols); double tol = b.Max(q => q.H) * .5; var od = Enumerable.Range(0, b.Count).OrderByDescending(i => Math.Round(b[i].Cy / Math.Max(tol, 1e-9))).ThenBy(i => b[i].Cx).ToList(); for (int k = 0; k < od.Count; k++) { int i = od[k]; r[i] = new Pt(x0 + k % cols * cw - b[i].X0, y1 - k / cols * ch - b[i].Y1); } return r;
        }
        /// <summary>沿线位置：每隔 step，或分成 n 份。返回离起点的距离。</summary>
        public static List<double> Along(double len, bool closed, int mode, double step, int n, double off, bool ends) { var r = new List<double>(); if (mode == 0) { if (step <= 0) throw new ToolMsg("间距要大于 0。"); if ((len - off) / step > 20000) throw new ToolMsg("间距太小，数量超过 2 万。"); for (double s = off; s <= len + 1e-9; s += step) r.Add(Math.Min(s, len)); if (closed && r.Count > 1 && len - r[r.Count - 1] < step * 1e-3) r.RemoveAt(r.Count - 1); } else { int m = closed ? n : n - 1; if (n == 1) r.Add(len / 2); else if (ends || closed) for (int i = 0; i < n; i++) r.Add(len * i / Math.Max(1, m)); else for (int i = 0; i < n; i++) r.Add(len * (i + .5) / n); } return r; }
        public static bool In(IList<Pt> p, Pt q) { bool r = false; for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) if (p[i].Y > q.Y != p[j].Y > q.Y && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) r = !r; return r; }
        /// <summary>在多边形里随机撒点，两两不近于 d。</summary>
        public static List<Pt> Scatter(IList<Pt> e, int n, double d, int seed) { var rd = new Random(seed); double x0 = e.Min(p => p.X), y0 = e.Min(p => p.Y), w = e.Max(p => p.X) - x0, h = e.Max(p => p.Y) - y0; var r = new List<Pt>(); var g = new Dictionary<(long, long), List<Pt>>(); double c = Math.Max(d, 1e-9); for (int t = 0; t < n * 200 && r.Count < n; t++) { var p = new Pt(x0 + rd.NextDouble() * w, y0 + rd.NextDouble() * h); if (!In(e, p)) continue; long a = (long)Math.Floor(p.X / c), b = (long)Math.Floor(p.Y / c); bool ok = true; if (d > 0) for (long i = a - 1; i <= a + 1 && ok; i++) for (long j = b - 1; j <= b + 1 && ok; j++) if (g.TryGetValue((i, j), out var l) && l.Any(q => q.To(p) < d)) ok = false; if (!ok) continue; r.Add(p); if (d > 0) { if (!g.TryGetValue((a, b), out var l)) g[(a, b)] = l = new List<Pt>(); l.Add(p); } } return r; }
    }
}
