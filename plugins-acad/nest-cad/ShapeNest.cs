// 天河落 · 异形排料：把零件栅格化，按左下优先放，试 4 个或 8 个角度。不引用 AutoCAD。
namespace Thl.Acad.NestCad
{
    public sealed class Shape { public string Name = ""; public List<List<Pt>> Loops = new List<List<Pt>>(); public double Area, W, H; public object Tag; }
    public sealed class Laid { public int I, Sheet; public double Ang; public Pt Move; }      // 先绕原点转 Ang 度，再平移 Move

    public static class ShapeNest
    {
        public static double Area(IList<Pt> p) { double s = 0; for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; s += a.X * b.Y - a.Y * b.X; } return Math.Abs(s / 2); }
        public static Pt Rot(Pt p, double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new Pt(p.X * c - p.Y * s, p.X * s + p.Y * c); }
        sealed class Mask { public int W, H; public ulong[][] R; public double X0, Y0; public int Low; }

        /// <summary>零件占的格子，外扩 gap。外轮廓取第一个环，里面的孔不拿来放别的件。</summary>
        static Mask Make(Shape s, double ang, double u, double gap)
        {
            var p = s.Loops[0].Select(q => Rot(q, ang)).ToList(); double x0 = p.Min(q => q.X), y0 = p.Min(q => q.Y), w = p.Max(q => q.X) - x0, h = p.Max(q => q.Y) - y0; int g = (int)Math.Ceiling(gap / u - 1e-9), W = (int)Math.Ceiling(w / u - 1e-9) + g, H = (int)Math.Ceiling(h / u - 1e-9) + g; W = Math.Max(1, W); H = Math.Max(1, H); var c = new bool[H, W]; int cw = Math.Max(1, W - g), ch = Math.Max(1, H - g);
            // 每一行按扫描线填，再把边界经过的格子补上，保证零件不会超出占位
            for (int r = 0; r < ch; r++) { double y = y0 + (r + .5) * u; var xs = new List<double>(); for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; if (a.Y > y != b.Y > y) xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X)); } xs.Sort(); for (int k = 0; k + 1 < xs.Count; k += 2) for (int x = Math.Max(0, (int)((xs[k] - x0) / u)); x <= Math.Min(cw - 1, (int)((xs[k + 1] - x0) / u)); x++) c[r, x] = true; }
            for (int i = 0; i < p.Count; i++) { var a = p[i]; var b = p[(i + 1) % p.Count]; int n = 1 + (int)Math.Ceiling(a.To(b) / u * 2.5); for (int k = 0; k <= n; k++) { var q = a + (b - a) * ((double)k / n); c[Math.Min(ch - 1, Math.Max(0, (int)((q.Y - y0) / u))), Math.Min(cw - 1, Math.Max(0, (int)((q.X - x0) / u)))] = true; } }
            // 外扩：只往右、上扩一个间距就够保证两两之间的距离
            var d = new bool[H, W]; for (int r = 0; r < ch; r++) for (int x = 0; x < cw; x++) if (c[r, x]) for (int e = 0; e <= g; e++) for (int f = 0; f <= g; f++) d[r + e, x + f] = true; var m = new Mask { W = W, H = H, X0 = x0, Y0 = y0, R = new ulong[H][] }; for (int r = 0; r < H; r++) { m.R[r] = new ulong[(W + 63) / 64]; for (int x = 0; x < W; x++) if (d[r, x]) m.R[r][x >> 6] |= 1UL << (x & 63); } m.Low = H; return m;
        }
        static bool Free(ulong[][] sh, Mask m, int x, int y) { int w = x >> 6, b = x & 63; for (int r = 0; r < m.H; r++) { var s = sh[y + r]; var q = m.R[r]; for (int k = 0; k < q.Length; k++) { if (q[k] == 0) continue; if ((s[w + k] & (q[k] << b)) != 0) return false; if (b > 0 && (s[w + k + 1] & (q[k] >> (64 - b))) != 0) return false; } } return true; }
        static void Fill(ulong[][] sh, Mask m, int x, int y) { int w = x >> 6, b = x & 63; for (int r = 0; r < m.H; r++) for (int k = 0; k < m.R[r].Length; k++) { sh[y + r][w + k] |= m.R[r][k] << b; if (b > 0) sh[y + r][w + k + 1] |= m.R[r][k] >> (64 - b); } }

        /// <summary>返回放好的件和放不下的下标。w×h 是整板，edge 留边，gap 件距，turns 试几个角度（1、2、4、8）。</summary>
        public static (List<Laid> L, List<int> Left, double Grid) Run(IList<Shape> ps, double w, double h, double edge, double gap, int turns)
        {
            double bw = w - 2 * edge, bh = h - 2 * edge; if (bw <= 0 || bh <= 0) throw new ToolMsg("留边太大。"); double u = Math.Max(Math.Max(bw, bh) / 900, 1e-6); if (gap > 0) u = Math.Min(u, gap); u = Math.Max(u, Math.Max(bw, bh) / 1600); int W = (int)(bw / u + 1e-9) + (int)Math.Ceiling(gap / u), H = (int)(bh / u + 1e-9) + (int)Math.Ceiling(gap / u); var sheets = new List<ulong[][]>(); var first = new List<Dictionary<string, int>>(); var r = new List<Laid>(); var left = new List<int>(); var cache = new Dictionary<string, Mask>(); foreach (int i in Enumerable.Range(0, ps.Count).OrderByDescending(k => ps[k].Area))
            {
                bool done = false; for (int s = 0; s <= sheets.Count && !done; s++)
                {
                    if (s == sheets.Count) { sheets.Add(Enumerable.Range(0, H).Select(_ => new ulong[W / 64 + 3]).ToArray()); first.Add(new Dictionary<string, int>()); } Mask best = null; int bx = 0, by = 0; double ba = 0, score = double.MaxValue; for (int t = 0; t < turns; t++) { double a = t * 360.0 / turns; string key = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(ps[i]) + "|" + a; if (!cache.TryGetValue(key, out var m)) cache[key] = m = Make(ps[i], a, u, gap); if (m.W > W || m.H > H) continue; first[s].TryGetValue(key, out int y0); int seen = y0; for (int y = y0; y <= H - m.H; y++) { if ((y + m.H) * 1.0 >= score) break; bool hit = false; for (int x = 0; x <= W - m.W; x++) if (Free(sheets[s], m, x, y)) { double sc = y + m.H + x * 1e-4; if (sc < score) { score = sc; best = m; bx = x; by = y; ba = a; } hit = true; break; } seen = y; if (hit) break; } first[s][key] = seen; }
                    if (best != null) { Fill(sheets[s], best, bx, by); r.Add(new Laid { I = i, Sheet = s, Ang = ba, Move = new Pt(edge + bx * u - best.X0, edge + by * u - best.Y0) }); done = true; } else if (s == sheets.Count - 1 && !r.Any(q => q.Sheet == s)) { sheets.RemoveAt(s); first.RemoveAt(s); break; }
                }
                if (!done) left.Add(i);
            }
            return (r, left, u);
        }
    }
}
