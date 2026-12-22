// 天河落 · 线条批量处理：平面折线（带圆弧）的计算。不引用 AutoCAD，可以离线测试。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.Lines
{
    /// <summary>顶点；B 是到下一个顶点的凸度，和多段线的定义一样。</summary>
    public struct V { public double X, Y, B; public V(double x, double y, double b = 0) { X = x; Y = y; B = b; } public double To(V o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y)); }

    public class Path2
    {
        public List<V> P = new List<V>(); public bool Closed;
        public Path2() { }
        public Path2(params double[] xy) { for (int i = 0; i + 1 < xy.Length; i += 2) P.Add(new V(xy[i], xy[i + 1])); }
        public int Segs => Closed ? P.Count : P.Count - 1;
        public (V a, V b) Seg(int i) => (P[i], P[(i + 1) % P.Count]);
        public static double Len(V a, V b) { var c = a.To(b); if (Math.Abs(a.B) < 1e-9) return c; var t = 4 * Math.Atan(Math.Abs(a.B)); return c / 2 / Math.Sin(t / 2) * t; }
        public double Length => Enumerable.Range(0, Segs).Sum(i => { var (a, b) = Seg(i); return Len(a, b); });

        /// <summary>一段上按比例取点。</summary>
        public static V At(V a, V b, double f)
        {
            if (Math.Abs(a.B) < 1e-9) return new V(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
            var (cx, cy, r, s, sw) = Circle(a, b); return new V(cx + r * Math.Cos(s + sw * f), cy + r * Math.Sin(s + sw * f));
        }

        /// <summary>圆弧段的圆心、半径、起始角、转角（逆时针为正）。</summary>
        public static (double cx, double cy, double r, double start, double sweep) Circle(V a, V b)
        {
            double k = (1 / a.B - a.B) / 4, cx = (a.X + b.X) / 2 - (b.Y - a.Y) * k * 1, cy = (a.Y + b.Y) / 2 + (b.X - a.X) * k; return (cx, cy, Math.Sqrt((a.X - cx) * (a.X - cx) + (a.Y - cy) * (a.Y - cy)), Math.Atan2(a.Y - cy, a.X - cx), 4 * Math.Atan(a.B));
        }

        public V PointAt(double d) { for (int i = 0; i < Segs; i++) { var (a, b) = Seg(i); var l = Len(a, b); if (d <= l || i == Segs - 1) return At(a, b, l < 1e-12 ? 0 : Math.Min(1, d / l)); d -= l; } return P[0]; }

        /// <summary>截取 d0 到 d1 这一截（开口）。</summary>
        public Path2 Sub(double d0, double d1)
        {
            var r = new Path2(); double s = 0;
            for (int i = 0; i < Segs; i++)
            {
                var (a, b) = Seg(i); var l = Len(a, b); double f0 = Math.Max(0, d0 - s), f1 = Math.Min(l, d1 - s); s += l; if (l < 1e-12 || f1 - f0 < 1e-9) continue;
                var p = At(a, b, f0 / l); p.B = Math.Abs(a.B) < 1e-9 ? 0 : Math.Tan(Math.Atan(a.B) * (f1 - f0) / l); r.P.Add(p); var e = At(a, b, f1 / l); if (s >= d1 - 1e-9 || i == Segs - 1) { r.P.Add(e); break; }
            }
            return r;
        }

        public void Reverse()
        {
            var n = P.Count; var q = new List<V>(); for (int i = n - 1; i >= 0; i--) q.Add(new V(P[i].X, P[i].Y, i > 0 ? -P[i - 1].B : Closed ? -P[n - 1].B : 0)); P = q;
        }

        /// <summary>最近点：距离、沿线位置、点。</summary>
        public (double dist, double at, V p) Near(double x, double y)
        {
            var best = (double.MaxValue, 0.0, new V()); double s = 0;
            for (int i = 0; i < Segs; i++)
            {
                var (a, b) = Seg(i); var l = Len(a, b); double f;
                if (Math.Abs(a.B) < 1e-9) { double dx = b.X - a.X, dy = b.Y - a.Y, q = dx * dx + dy * dy; f = q < 1e-24 ? 0 : ((x - a.X) * dx + (y - a.Y) * dy) / q; f = Math.Max(0, Math.Min(1, f)); }
                else { var (cx, cy, r, st, sw) = Circle(a, b); var t = LineRules.Along(Math.Atan2(y - cy, x - cx), st, sw); f = t <= 1 ? t : new V(x, y).To(a) < new V(x, y).To(b) ? 0 : 1; }
                var p = At(a, b, f); var d = p.To(new V(x, y)); if (d < best.Item1 - 1e-12) best = (d, s + f * l, p); s += l;
            }
            return best;
        }
    }

    public class Joined { public Path2 Path; public List<int> From = new List<int>(); }

    public static class LineRules
    {
        const double Pi2 = Math.PI * 2;
        // 角度 t 在这段弧上的比例；不在弧上返回大于 1 的数
        internal static double Along(double t, double start, double sweep) { var d = sweep > 0 ? t - start : start - t; d %= Pi2; if (d < 0) d += Pi2; if (Pi2 - d < 1e-9) d = 0; return d / Math.Abs(sweep); }

        // ---------------------------------------------------------------- 连接
        /// <summary>把端点相距不超过 gap 的开口线连起来。一个点有三条以上的线时不猜，停在那里。</summary>
        public static List<Joined> Join(IList<Path2> src, double gap)
        {
            var ends = new List<(int i, bool tail, V p)>(); for (int i = 0; i < src.Count; i++) if (!src[i].Closed && src[i].P.Count > 1) { ends.Add((i, false, src[i].P[0])); ends.Add((i, true, src[i].P[src[i].P.Count - 1])); }
            var cell = Math.Max(gap, 1e-6); long K(double v) => (long)Math.Floor(v / cell); var grid = ends.Select((e, n) => (e, n)).GroupBy(t => (K(t.e.p.X), K(t.e.p.Y))).ToDictionary(g => g.Key, g => g.Select(t => t.n).ToList());
            var mate = new int[ends.Count];
            for (int n = 0; n < ends.Count; n++)
            {
                var near = new List<int>(); for (int a = -1; a <= 1; a++) for (int b = -1; b <= 1; b++) if (grid.TryGetValue((K(ends[n].p.X) + a, K(ends[n].p.Y) + b), out var l)) near.AddRange(l.Where(m => m != n && ends[m].p.To(ends[n].p) <= gap + 1e-9));
                mate[n] = near.Count == 1 ? near[0] : -1;
            }
            for (int n = 0; n < mate.Length; n++) if (mate[n] >= 0 && mate[mate[n]] != n) mate[n] = -1;
            var idx = new Dictionary<int, int>(); for (int n = 0; n < ends.Count; n += 2) idx[ends[n].i] = n; var done = new HashSet<int>(); var res = new List<Joined>();
            foreach (var loop in new[] { false, true })      // 先从有头的走，剩下的都是首尾相接的圈
                for (int n = 0; n < ends.Count; n++)
                {
                    if (done.Contains(ends[n].i) || !loop && mate[n] >= 0) continue;
                    var j = new Joined { Path = new Path2() }; int cur = n; var closed = false;
                    while (true)
                    {
                        var (i, tail, _) = ends[cur]; done.Add(i); j.From.Add(i); var q = new Path2 { P = src[i].P.ToList() }; if (tail) q.Reverse();
                        if (j.Path.P.Count > 0) { var last = j.Path.P[j.Path.P.Count - 1]; j.Path.P.RemoveAt(j.Path.P.Count - 1); if (last.To(q.P[0]) > 0 && Math.Abs(q.P[0].B) < 1e-9) q.P[0] = Meet(j.Path, last, q); } j.Path.P.AddRange(q.P);
                        var other = idx[i] + (tail ? 0 : 1); var next = mate[other]; if (next < 0) break; if (done.Contains(ends[next].i)) { closed = ends[next].i == j.From[0]; break; } cur = next;
                    }
                    if (closed && j.Path.P.Count > 2) { j.Path.P.RemoveAt(j.Path.P.Count - 1); j.Path.Closed = true; }
                    if (j.From.Count > 1 || j.Path.Closed) res.Add(j);
                }
            return res;
        }

        // 两头有一点缝：都是直线时延长到交点，否则取中间
        static V Meet(Path2 a, V last, Path2 q)
        {
            var m = new V((last.X + q.P[0].X) / 2, (last.Y + q.P[0].Y) / 2, q.P[0].B); if (a.P.Count == 0 || Math.Abs(a.P[a.P.Count - 1].B) > 1e-9) return new V(last.X, last.Y, q.P[0].B);
            var x = Cross(a.P[a.P.Count - 1], last, q.P[0], q.P[1]); var g = last.To(q.P[0]); return x != null && x.Value.To(m) <= g * 2 ? new V(x.Value.X, x.Value.Y, q.P[0].B) : m;
        }

        // 两条无限长直线的交点
        static V? Cross(V a, V b, V c, V d) { double ux = b.X - a.X, uy = b.Y - a.Y, vx = d.X - c.X, vy = d.Y - c.Y, z = ux * vy - uy * vx; if (Math.Abs(z) < 1e-9 * Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy))) return null; var t = ((c.X - a.X) * vy - (c.Y - a.Y) * vx) / z; return new V(a.X + ux * t, a.Y + uy * t); }

        // ---------------------------------------------------------------- 顶点
        /// <summary>删掉重复的顶点，和偏离直线不超过 tol 的顶点。返回删了几个。</summary>
        public static int Clean(Path2 p, double tol)
        {
            var n0 = p.P.Count; for (int i = p.P.Count - 1; i > 0; i--) if (p.P[i].To(p.P[i - 1]) <= 1e-9) { p.P.RemoveAt(i - 1); }
            if (p.Closed && p.P.Count > 2 && p.P[0].To(p.P[p.P.Count - 1]) <= 1e-9) p.P.RemoveAt(p.P.Count - 1);
            if (p.Closed)
            {
                // 从一个真正的拐角或圆弧开始，免得起点多留一个
                var k = Enumerable.Range(0, p.P.Count).FirstOrDefault(i => { V a = p.P[(i + p.P.Count - 1) % p.P.Count], b = p.P[i], c = p.P[(i + 1) % p.P.Count]; return a.B != 0 || b.B != 0 || Dev(a, c, b) > tol; }); if (p.P.Count < 4) return n0 - p.P.Count;
                var r = p.P.Skip(k).Concat(p.P.Take(k)).ToList(); r.Add(new V(r[0].X, r[0].Y)); var q = Thin(r, tol); q.RemoveAt(q.Count - 1); if (q.Count >= 3) p.P = q;
            }
            else p.P = Thin(p.P, tol);
            return n0 - p.P.Count;
        }

        static double Dev(V a, V b, V p) { double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy); if (l < 1e-12) return p.To(a); var t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l / l; return t < 0 ? p.To(a) : t > 1 ? p.To(b) : Math.Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) / l; }

        // 圆弧两头的点都留着，中间直的部分按偏离距离抽稀
        static List<V> Thin(List<V> p, double tol)
        {
            if (p.Count < 3) return p; var keep = new bool[p.Count]; keep[0] = keep[p.Count - 1] = true; for (int i = 0; i < p.Count - 1; i++) if (Math.Abs(p[i].B) > 1e-9) keep[i] = keep[i + 1] = true;
            var st = new Stack<(int, int)>(); int last = 0; for (int i = 1; i < p.Count; i++) if (keep[i]) { st.Push((last, i)); last = i; }
            while (st.Count > 0) { var (a, b) = st.Pop(); int m = -1; double w = tol; for (int i = a + 1; i < b; i++) { var d = Dev(p[a], p[b], p[i]); if (d > w) { w = d; m = i; } } if (m > 0) { keep[m] = true; st.Push((a, m)); st.Push((m, b)); } }
            return p.Where((_, i) => keep[i]).ToList();
        }

        // ---------------------------------------------------------------- 交叉
        /// <summary>a 和 b 的交点：沿 a 的位置、沿 b 的位置、a 和 b 在该段的方向是不是更竖。</summary>
        public static List<(double da, double db, bool vert)> Hits(Path2 a, Path2 b)
        {
            var r = new List<(double, double, bool)>(); double sa = 0; var bb = Enumerable.Range(0, b.Segs).Select(i => { var (p, q) = b.Seg(i); return (p, q, l: Path2.Len(p, q), box: Box(p, q)); }).ToList();
            for (int i = 0; i < a.Segs; i++)
            {
                var (p, q) = a.Seg(i); var l = Path2.Len(p, q); var bx = Box(p, q); double sb = 0;
                foreach (var o in bb)
                {
                    if (bx[0] <= o.box[2] && o.box[0] <= bx[2] && bx[1] <= o.box[3] && o.box[1] <= bx[3])
                        foreach (var (f, g) in Seg(p, q, o.p, o.q)) { double x = sa + f * l, y = sb + g * o.l; if (!r.Any(t => Math.Abs(t.Item1 - x) < 1e-6 && Math.Abs(t.Item2 - y) < 1e-6)) r.Add((x, y, Steep(p, q, f) > Steep(o.p, o.q, g))); }
                    sb += o.l;
                }
                sa += l;
            }
            return r;
        }

        static double Steep(V a, V b, double f) { double dx = b.X - a.X, dy = b.Y - a.Y; if (Math.Abs(a.B) > 1e-9) { var (_, _, _, s, w) = Path2.Circle(a, b); dx = -Math.Sin(s + w * f); dy = Math.Cos(s + w * f); } return Math.Abs(Math.Atan2(Math.Abs(dy), Math.Abs(dx))); }
        static double[] Box(V a, V b) { if (Math.Abs(a.B) > 1e-9) { var (cx, cy, r, _, _) = Path2.Circle(a, b); return new[] { cx - r, cy - r, cx + r, cy + r }; } return new[] { Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y) }; }

        static IEnumerable<(double, double)> Seg(V a, V b, V c, V d)
        {
            const double e = 1e-9; bool la = Math.Abs(a.B) < 1e-9, lc = Math.Abs(c.B) < 1e-9; var pts = new List<V>();
            if (la && lc) { var x = Cross(a, b, c, d); if (x != null) pts.Add(x.Value); }
            else if (la) pts.AddRange(LC(a, b, Path2.Circle(c, d))); else if (lc) pts.AddRange(LC(c, d, Path2.Circle(a, b)));
            else
            {
                var p = Path2.Circle(a, b); var q = Path2.Circle(c, d); double dx = q.cx - p.cx, dy = q.cy - p.cy, l = Math.Sqrt(dx * dx + dy * dy); if (l < e || l > p.r + q.r || l < Math.Abs(p.r - q.r)) yield break;
                double k = (l * l + p.r * p.r - q.r * q.r) / 2 / l, h = Math.Sqrt(Math.Max(0, p.r * p.r - k * k)); foreach (var s in new[] { 1, -1 }) pts.Add(new V(p.cx + dx / l * k - dy / l * h * s, p.cy + dy / l * k + dx / l * h * s));
            }
            foreach (var x in pts) { var f = Frac(a, b, x); var g = Frac(c, d, x); if (f >= -e && f <= 1 + e && g >= -e && g <= 1 + e) yield return (Math.Max(0, Math.Min(1, f)), Math.Max(0, Math.Min(1, g))); }
        }

        static double Frac(V a, V b, V x) { if (Math.Abs(a.B) < 1e-9) { double dx = b.X - a.X, dy = b.Y - a.Y, q = dx * dx + dy * dy; return q < 1e-24 ? -1 : ((x.X - a.X) * dx + (x.Y - a.Y) * dy) / q; } var c = Path2.Circle(a, b); return Along(Math.Atan2(x.Y - c.cy, x.X - c.cx), c.start, c.sweep); }
        static IEnumerable<V> LC(V a, V b, (double cx, double cy, double r, double, double) c)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, fx = a.X - c.cx, fy = a.Y - c.cy, A = dx * dx + dy * dy, B = 2 * (fx * dx + fy * dy), C = fx * fx + fy * fy - c.r * c.r, D = B * B - 4 * A * C; if (A < 1e-24 || D < 0) yield break;
            D = Math.Sqrt(D); foreach (var t in new[] { (-B - D) / 2 / A, (-B + D) / 2 / A }) yield return new V(a.X + dx * t, a.Y + dy * t);
        }

        /// <summary>在这些位置各断开 gap 宽，或者画半圆跳过去。离线头太近的位置不动。</summary>
        public static List<Path2> Cut(Path2 p, IEnumerable<double> at, double gap, bool arc, out int count)
        {
            var len = p.Length; var h = gap / 2; count = 0; var iv = new List<(double a, double b)>();
            foreach (var d in at.OrderBy(x => x)) { if (d - h <= 1e-9 || d + h >= len - 1e-9) continue; count++; if (iv.Count > 0 && d - h <= iv[iv.Count - 1].b + 1e-9) iv[iv.Count - 1] = (iv[iv.Count - 1].a, d + h); else iv.Add((d - h, d + h)); }
            if (iv.Count == 0) return new List<Path2> { p };
            var parts = new List<Path2>(); double s = 0; foreach (var (a, b) in iv) { parts.Add(p.Sub(s, a)); s = b; } parts.Add(p.Sub(s, len));
            if (!arc) { if (p.Closed) { var l = parts[parts.Count - 1]; l.P.RemoveAt(l.P.Count - 1); l.P.AddRange(parts[0].P); parts.RemoveAt(0); } return parts; }
            var r = new Path2 { Closed = p.Closed };
            for (int i = 0; i < parts.Count; i++)
            {
                var q = parts[i].P; if (i < parts.Count - 1) { var e = q[q.Count - 1]; var n = parts[i + 1].P[0]; e.B = Up(e, n); q[q.Count - 1] = e; } r.P.AddRange(q);
            }
            if (p.Closed) r.P.RemoveAt(r.P.Count - 1);
            return new List<Path2> { r };
        }

        // 半圆朝上凸；竖线朝左凸
        static double Up(V a, V b) { double dx = b.X - a.X, dy = b.Y - a.Y; return Math.Abs(dx) >= Math.Abs(dy) ? dx > 0 ? -1 : 1 : dy > 0 ? -1 : 1; }

        // ---------------------------------------------------------------- 中线
        /// <summary>两条线中间的线。圆弧按小段折线算。</summary>
        public static Path2 Middle(Path2 a, Path2 b, double tol)
        {
            a = Flat(a, tol); b = Flat(b, tol); if (!a.Closed && !b.Closed) { V a0 = a.P[0], a1 = a.P[a.P.Count - 1], b0 = b.P[0], b1 = b.P[b.P.Count - 1]; if (a0.To(b0) + a1.To(b1) > a0.To(b1) + a1.To(b0)) { b.Reverse(); } }
            var l = new List<(double at, V p)>(); V Mid(V p, V q) => new V((p.X + q.X) / 2, (p.Y + q.Y) / 2); double la = a.Length;
            for (int i = 0; i < a.P.Count; i++) { var p = a.P[i]; bool end = !a.Closed && !b.Closed && (i == 0 || i == a.P.Count - 1); var q = end ? (i == 0 ? b.P[0] : b.P[b.P.Count - 1]) : b.Near(p.X, p.Y).p; l.Add((end ? i == 0 ? -1 : la + 1 : a.Near(p.X, p.Y).at, Mid(p, q))); }
            for (int i = 0; i < b.P.Count; i++) { if (!a.Closed && !b.Closed && (i == 0 || i == b.P.Count - 1)) continue; var n = a.Near(b.P[i].X, b.P[i].Y); l.Add((n.at, Mid(b.P[i], n.p))); }
            var r = new Path2 { P = l.OrderBy(t => t.at).Select(t => t.p).ToList(), Closed = a.Closed && b.Closed }; Clean(r, Math.Max(tol, 1e-6)); return r;
        }

        /// <summary>圆弧换成小段直线，和真正的弧最多差 tol。</summary>
        public static Path2 Flat(Path2 p, double tol)
        {
            var r = new Path2 { Closed = p.Closed };
            for (int i = 0; i < p.Segs; i++) { var (a, b) = p.Seg(i); int n = 1; if (Math.Abs(a.B) > 1e-9) { var c = Path2.Circle(a, b); var st = c.r <= tol ? 1 : 2 * Math.Acos(Math.Max(0, 1 - tol / c.r)); n = Math.Max(2, Math.Min(500, (int)Math.Ceiling(Math.Abs(c.sweep) / st))); } for (int k = 0; k < n; k++) { var v = Path2.At(a, b, (double)k / n); r.P.Add(new V(v.X, v.Y)); } }
            if (!p.Closed) { var e = p.P[p.P.Count - 1]; r.P.Add(new V(e.X, e.Y)); }
            return r;
        }

    }
}
