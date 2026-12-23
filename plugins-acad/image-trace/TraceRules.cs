// 天河落 · 图片转线的计算：分黑白、描边、取中心线、化简。不引用 AutoCAD 和图片类型，像素用 0（黑）到 1（白）的数组。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.ImageTrace
{
    /// <summary>灰度图，行 0 在最上面。</summary>
    public sealed class Gray
    {
        public readonly int W, H; public readonly float[] V; public Gray(int w, int h) { W = w; H = h; V = new float[w * h]; }
        public float this[int x, int y] { get => x < 0 || y < 0 || x >= W || y >= H ? 1 : V[y * W + x]; set => V[y * W + x] = value; }
    }

    public static class TraceRules
    {
        /// <summary>大津法：自动找一个最能分开深浅的分界。</summary>
        public static double Auto(Gray g)
        {
            var h = new double[256]; foreach (var v in g.V) h[Math.Max(0, Math.Min(255, (int)(v * 255)))]++; double n = g.V.Length, sum = h.Select((c, i) => c * i).Sum(), wb = 0, sb = 0, best = -1; int a = 127, b = 127;
            for (int i = 0; i < 255; i++) { wb += h[i]; sb += h[i] * i; if (wb == 0 || wb == n) continue; double d = sb / wb - (sum - sb) / (n - wb), q = wb * (n - wb) * d * d; if (q > best * (1 + 1e-9)) { best = q; a = b = i; } else if (q >= best * (1 - 1e-9)) b = i; }
            return ((a + b) / 2.0 + 0.5) / 255;      // 中间一段都一样好时取正中
        }
        public static Gray Blur(Gray g, int times) { for (int t = 0; t < times; t++) { var o = new Gray(g.W, g.H); for (int y = 0; y < g.H; y++) for (int x = 0; x < g.W; x++) { float s = 0; for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) s += g[Math.Max(0, Math.Min(g.W - 1, x + i)), Math.Max(0, Math.Min(g.H - 1, y + j))] * (2 - Math.Abs(i)) * (2 - Math.Abs(j)); o[x, y] = s / 16; } g = o; } return g; }
        public static Gray Invert(Gray g) { var o = new Gray(g.W, g.H); for (int i = 0; i < g.V.Length; i++) o.V[i] = 1 - g.V[i]; return o; }

        /// <summary>沿深浅分界描边，都是封闭的，y 向上。外圈逆时针，里面的洞顺时针。</summary>
        public static List<List<Pt>> Outline(Gray g, double th, double minArea, double tol)
        {
            // 每条网格边最多一个交点；格子里把交点连成有方向的小段，深色在左手边
            var next = new Dictionary<long, long>(); var at = new Dictionary<long, Pt>(); bool D(int x, int y) => g[x, y] < th;
            long Hz(int x, int y) => ((long)(y + 1) * (g.W + 3) + x + 1) * 2; long Vt(int x, int y) => Hz(x, y) + 1;
            Pt P(int x0, int y0, int x1, int y1) { double a = g[x0, y0], b = g[x1, y1], k = Math.Abs(b - a) < 1e-9 ? .5 : Math.Max(.02, Math.Min(.98, (th - a) / (b - a))); return new Pt(x0 + (x1 - x0) * k + .5, g.H - (y0 + (y1 - y0) * k) - .5); }
            for (int y = -1; y < g.H; y++) for (int x = -1; x < g.W; x++)
            {
                int c = (D(x, y) ? 1 : 0) | (D(x + 1, y) ? 2 : 0) | (D(x + 1, y + 1) ? 4 : 0) | (D(x, y + 1) ? 8 : 0); if (c == 0 || c == 15) continue;
                long T = Hz(x, y), B = Hz(x, y + 1), L = Vt(x, y), R = Vt(x + 1, y); if ((c & 1) != (c >> 1 & 1)) at[T] = P(x, y, x + 1, y); if ((c >> 3 & 1) != (c >> 2 & 1)) at[B] = P(x, y + 1, x + 1, y + 1); if ((c & 1) != (c >> 3 & 1)) at[L] = P(x, y, x, y + 1); if ((c >> 1 & 1) != (c >> 2 & 1)) at[R] = P(x + 1, y, x + 1, y + 1);
                // 角的顺序：1 左上 2 右上 4 右下 8 左下
                switch (c)
                {
                    case 1: next[L] = T; break; case 2: next[T] = R; break; case 3: next[L] = R; break; case 4: next[R] = B; break; case 6: next[T] = B; break; case 7: next[L] = B; break; case 8: next[B] = L; break; case 9: next[B] = T; break;
                    case 11: next[B] = R; break; case 12: next[R] = L; break; case 13: next[R] = T; break; case 14: next[T] = L; break;
                    case 5: if (Mid(x, y) < th) { next[L] = B; next[R] = T; } else { next[L] = T; next[R] = B; } break; case 10: if (Mid(x, y) < th) { next[T] = L; next[B] = R; } else { next[T] = R; next[B] = L; } break;
                }
            }
            double Mid(int x, int y) => (g[x, y] + g[x + 1, y] + g[x, y + 1] + g[x + 1, y + 1]) / 4;
            var r = new List<List<Pt>>(); foreach (var s in next.Keys.ToList()) { if (!next.ContainsKey(s)) continue; long k = s; var l = new List<Pt>(); while (next.TryGetValue(k, out var n)) { l.Add(at[k]); next.Remove(k); k = n; } if (l.Count < 3 || Math.Abs(Area(l)) < minArea) continue; var q = Simplify(l, tol, true); if (q.Count >= 3) r.Add(q); } return r;
        }
        public static double Area(IList<Pt> p) { double a = 0; for (int i = 0; i < p.Count; i++) { var u = p[i]; var v = p[(i + 1) % p.Count]; a += u.X * v.Y - v.X * u.Y; } return a / 2; }

        /// <summary>道格拉斯-普克化简，偏差不超过 tol。</summary>
        public static List<Pt> Simplify(List<Pt> p, double tol, bool closed)
        {
            if (p.Count < 3 || tol <= 0) return p; if (closed) { int far = 0; double m = 0; for (int i = 1; i < p.Count; i++) { double d = p[i].To(p[0]); if (d > m) { m = d; far = i; } } var a = Simplify(p.Take(far + 1).ToList(), tol, false); var b = Simplify(p.Skip(far).Concat(p.Take(1)).ToList(), tol, false); return a.Take(a.Count - 1).Concat(b.Take(b.Count - 1)).ToList(); }
            var keep = new bool[p.Count]; keep[0] = keep[p.Count - 1] = true; var st = new Stack<(int, int)>(); st.Push((0, p.Count - 1)); while (st.Count > 0) { var (i, j) = st.Pop(); int k = -1; double m = tol; for (int q = i + 1; q < j; q++) { double d = Dist(p[q], p[i], p[j]); if (d > m) { m = d; k = q; } } if (k > 0) { keep[k] = true; st.Push((i, k)); st.Push((k, j)); } }
            return p.Where((_, i) => keep[i]).ToList();
        }
        static double Dist(Pt p, Pt a, Pt b) { double dx = b.X - a.X, dy = b.Y - a.Y, l = dx * dx + dy * dy, t = l < 1e-12 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l)); return p.To(new Pt(a.X + dx * t, a.Y + dy * t)); }

        /// <summary>细化成一像素宽的骨架（Zhang-Suen），再顺着连成线。spur：短于这么多像素的毛刺去掉。</summary>
        public static List<(List<Pt> P, bool Closed)> Center(Gray g, double th, double spur, double tol)
        {
            int w = g.W + 2, h = g.H + 2; var m = new bool[w * h]; for (int y = 0; y < g.H; y++) for (int x = 0; x < g.W; x++) m[(y + 1) * w + x + 1] = g[x, y] < th; int[] N = { -w, -w + 1, 1, w + 1, w, w - 1, -1, -w - 1 };
            for (bool go = true; go;)
            {
                go = false; for (int s = 0; s < 2; s++)
                {
                    var del = new List<int>(); for (int y = 1; y < h - 1; y++) for (int i = y * w + 1; i < y * w + w - 1; i++) { if (!m[i]) continue; int b = 0, a = 0; for (int k = 0; k < 8; k++) { bool u = m[i + N[k]]; if (u) b++; if (!u && m[i + N[(k + 1) & 7]]) a++; } if (b < 2 || b > 6 || a != 1) continue; bool n = m[i + N[0]], e = m[i + N[2]], z = m[i + N[4]], q = m[i + N[6]]; if (s == 0 ? !(n && e && z) && !(e && z && q) : !(n && e && q) && !(n && z && q)) del.Add(i); }
                    foreach (var i in del) m[i] = false; if (del.Count > 0) go = true;
                }
            }
            // 斜着连的地方去掉多余的拐角点，免得每个拐角都被当成分岔
            for (int y = 1; y < h - 1; y++) for (int i = y * w + 1; i < y * w + w - 1; i++) if (m[i]) for (int k = 0; k < 8; k += 2) if (m[i + N[k]] && m[i + N[(k + 2) & 7]] && !m[i + N[(k + 4) & 7]] && !m[i + N[(k + 5) & 7]] && !m[i + N[(k + 6) & 7]]) { m[i] = false; break; }
            List<int> Nb(int i) { var o = new List<int>(); for (int k = 0; k < 8; k++) if (m[i + N[k]] && (k % 2 == 0 || !m[i + N[k - 1]] && !m[i + N[(k + 1) & 7]])) o.Add(i + N[k]); return o; }
            Pt At(int i) => new Pt(i % w - 1 + .5, g.H - (i / w - 1) - .5); var used = new HashSet<long>(); long Key(int a, int b) => a < b ? (long)a * w * h + b : (long)b * w * h + a; var r = new List<(List<Pt>, bool)>();
            List<int> Walk(int a, int b) { var l = new List<int> { a, b }; used.Add(Key(a, b)); while (true) { var q = Nb(b); if (q.Count != 2) break; int c = q[0] == a ? q[1] : q[0]; if (!used.Add(Key(b, c))) break; a = b; b = c; l.Add(c); } return l; }
            var px = Enumerable.Range(0, m.Length).Where(i => m[i]).ToList(); foreach (var i in px) { var q = Nb(i); if (q.Count == 2) continue; foreach (var j in q) if (!used.Contains(Key(i, j))) { var l = Walk(i, j); bool free = q.Count == 1 || Nb(l[l.Count - 1]).Count == 1, lone = q.Count == 1 && Nb(l[l.Count - 1]).Count == 1; if (free && l.Count - 1 < spur && !lone || lone && l.Count - 1 < spur / 2) continue; r.Add((Simplify(l.Select(At).ToList(), tol, false), false)); } }
            foreach (var i in px) { var q = Nb(i); if (q.Count != 2 || used.Contains(Key(i, q[0])) || used.Contains(Key(i, q[1]))) continue; var l = Walk(i, q[0]); if (l.Count < spur) continue; if (l[l.Count - 1] == i) l.RemoveAt(l.Count - 1); r.Add((Simplify(l.Select(At).ToList(), tol, true), true)); }
            return r;
        }

        /// <summary>差一点就横平竖直的线段掰正（角度差在 deg 以内）。</summary>
        public static List<Pt> Square(List<Pt> p, bool closed, double deg)
        {
            if (deg <= 0 || p.Count < 2) return p; var q = p.ToArray(); double t = Math.Tan(deg * Math.PI / 180); int n = p.Count, e = closed ? n : n - 1;
            for (int i = 0; i < e; i++) { int j = (i + 1) % n; double dx = Math.Abs(p[i].X - p[j].X), dy = Math.Abs(p[i].Y - p[j].Y); if (dy <= dx * t && dx > 3) { double y = (q[i].Y + q[j].Y) / 2; q[i] = new Pt(q[i].X, y); q[j] = new Pt(q[j].X, y); } else if (dx <= dy * t && dy > 3) { double x = (q[i].X + q[j].X) / 2; q[i] = new Pt(x, q[i].Y); q[j] = new Pt(x, q[j].Y); } } return q.ToList();
        }
        /// <summary>图表取点：像素坐标按两个已知点换成图上的数。</summary>
        public static Pt Axis(Pt p, Pt a, Pt va, Pt b, Pt vb, bool logX, bool logY) { double F(double t, double t0, double t1, double v0, double v1, bool lg) { double k = (t - t0) / (t1 - t0); return lg ? v0 * Math.Pow(v1 / v0, k) : v0 + (v1 - v0) * k; } return new Pt(F(p.X, a.X, b.X, va.X, vb.X, logX), F(p.Y, a.Y, b.Y, va.Y, vb.Y, logY)); }
    }
}
