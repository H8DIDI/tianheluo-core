// 天河落 · 方格网土方与地形：三角网、等高线、方格网、断面。单位都是米。不引用 AutoCAD。
using KaifaTools.Kit;

namespace Thl.Acad.EarthGrid
{
    public sealed class Surf
    {
        public readonly List<Pt3> P = new List<Pt3>(); public readonly List<(int A, int B, int C)> T; readonly Tin _t; public double MaxEdge;
        /// <summary>散点建三角网。平面重合的点只留第一个；maxEdge 大于 0 时去掉边太长的三角形。</summary>
        public Surf(IEnumerable<Pt3> pts, double maxEdge = 0)
        {
            var seen = new HashSet<(long, long)>(); foreach (var p in pts) if (seen.Add(((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000)))) P.Add(p); if (P.Count < 3) throw new ToolMsg("高程点不够 3 个，建不了地形。"); if (P.Count > 60000) throw new ToolMsg($"高程点有 {P.Count} 个，太多了，一次最多 60000 个。"); var q = P.Select(p => new P2(p.X, p.Y)).ToList(); MaxEdge = maxEdge;
            double L(int a, int b) => (q[a] - q[b]).Len; T = Tin.Delaunay(q).Where(t => maxEdge <= 0 || Math.Max(L(t.A, t.B), Math.Max(L(t.B, t.C), L(t.C, t.A))) <= maxEdge).ToList(); if (T.Count == 0) throw new ToolMsg("建不出三角网：点都在一条线上，或者最大边长太小。"); _t = new Tin(T.Select(t => new Tri(q[t.A], P[t.A].Z, q[t.B], P[t.B].Z, q[t.C], P[t.C].Z)));
        }
        public double? Z(double x, double y) => _t.Z(new P2(x, y)); public double Min => P.Min(p => p.Z); public double Max => P.Max(p => p.Z);
        public Sketch Net() { var s = new Sketch(); s.On("THL-三角网", 8); var e = new HashSet<(int, int)>(); foreach (var t in T) foreach (var (a, b) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }) if (e.Add(a < b ? (a, b) : (b, a))) s.Poly3(new[] { P[a], P[b] }); return s; }

        /// <summary>某个标高的等高线，连成折线。</summary>
        public List<(List<Pt> P, bool Closed)> Level(double z)
        {
            z += 1e-7; var seg = new Dictionary<(int, int), List<(int, int)>>(); var pt = new Dictionary<(int, int), Pt>(); foreach (var t in T)
            {
                var hit = new List<(int, int)>(); foreach (var (a, b) in new[] { (t.A, t.B), (t.B, t.C), (t.C, t.A) }) { double za = P[a].Z, zb = P[b].Z; if (za < z == zb < z) continue; var k = a < b ? (a, b) : (b, a); if (!pt.ContainsKey(k)) { double f = (z - za) / (zb - za); pt[k] = new Pt(P[a].X + (P[b].X - P[a].X) * f, P[a].Y + (P[b].Y - P[a].Y) * f); } hit.Add(k); } if (hit.Count != 2) continue; for (int i = 0; i < 2; i++) { if (!seg.TryGetValue(hit[i], out var l)) seg[hit[i]] = l = new List<(int, int)>(); l.Add(hit[1 - i]); }
            }
            var done = new HashSet<(int, int)>(); var r = new List<(List<Pt>, bool)>(); foreach (var st in seg.Keys.OrderBy(k => seg[k].Count).ToList()) { if (!done.Add(st)) continue; var path = new List<Pt> { pt[st] }; var cur = st; bool go = true; while (go) { go = false; foreach (var n in seg[cur]) if (done.Add(n)) { path.Add(pt[n]); cur = n; go = true; break; } } bool cl = path.Count > 2 && seg[cur].Contains(st) && seg[st].Count == 2; if (path.Count > 1) r.Add((path, cl)); } return r;
        }
    }

    public sealed class Cell { public int I, J; public double X, Y, Area, Fill, Cut; public bool Full; public double?[] N = new double?[4], D = new double?[4]; }

    public static class EarthRules
    {
        static string F(double v, int d = 2) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
        static bool In(IList<P2> p, double x, double y) => Geo.Inside(new P2(x, y), p);
        /// <summary>方格网。design 给设计面标高；边界外不算。corner = 整格用四角点公式，否则每格分 10×10 小块累加。</summary>
        public static List<Cell> Grid(IList<Pt> edge, double a, double x0, double y0, Func<double, double, double?> nat, Func<double, double, double?> des, bool corner)
        {
            var b = edge.Select(p => new P2(p.X, p.Y)).ToList(); double bx = b.Min(p => p.X), by = b.Min(p => p.Y), ex = b.Max(p => p.X), ey = b.Max(p => p.Y); int i0 = (int)Math.Floor((bx - x0) / a + 1e-9), i1 = (int)Math.Ceiling((ex - x0) / a - 1e-9), j0 = (int)Math.Floor((by - y0) / a + 1e-9), j1 = (int)Math.Ceiling((ey - y0) / a - 1e-9); if ((double)(i1 - i0) * (j1 - j0) > 40000) throw new ToolMsg("方格太多（超过 4 万个），把方格边长加大。"); var r = new List<Cell>();
            for (int j = j0; j < j1; j++) for (int i = i0; i < i1; i++)
                {
                    var c = new Cell { I = i, J = j, X = x0 + i * a, Y = y0 + j * a }; int n = 10, k = 0, miss = 0; double u = a / n, s = u * u; for (int q = 0; q < n; q++) for (int p = 0; p < n; p++) { double x = c.X + (p + .5) * u, y = c.Y + (q + .5) * u; if (!In(b, x, y)) continue; var z = nat(x, y); var d = des(x, y); if (z == null || d == null) { miss++; continue; } k++; double h = d.Value - z.Value; if (h > 0) c.Fill += h * s; else c.Cut -= h * s; } if (k + miss == 0) continue; c.Area = k * s; c.Full = k == n * n; for (int q = 0; q < 4; q++) { double x = c.X + (q == 1 || q == 2 ? a : 0), y = c.Y + (q > 1 ? a : 0); c.N[q] = nat(x, y); c.D[q] = des(x, y); }
                    if (corner && c.Full && c.N.All(z => z != null) && c.D.All(z => z != null)) (c.Fill, c.Cut) = Corner(a, Enumerable.Range(0, 4).Select(q => c.D[q].Value - c.N[q].Value).ToArray()); r.Add(c);
                }
            return r;
        }
        /// <summary>四角点公式：V填 = a²/4 ·(Σh填)²/Σ|h|，V挖同理；全填或全挖时就是 a²/4·Σh。</summary>
        public static (double Fill, double Cut) Corner(double a, double[] h) { double f = h.Where(x => x > 0).Sum(), c = -h.Where(x => x < 0).Sum(), t = f + c; return t < 1e-12 ? (0, 0) : (a * a / 4 * f * f / t, a * a / 4 * c * c / t); }
        /// <summary>填挖平衡：设计面整体抬降多少，使 挖×松散 = 填。</summary>
        public static double Balance(Func<double, List<Cell>> run, double lo, double hi, double k) { for (int i = 0; i < 40; i++) { double m = (lo + hi) / 2; var c = run(m); if (c.Sum(x => x.Fill) > c.Sum(x => x.Cut) * k) hi = m; else lo = m; } return (lo + hi) / 2; }

        public static Sketch DrawGrid(List<Cell> cs, double a, IList<Pt> edge, double h)
        {
            var s = new Sketch(); s.On("THL-土方-边界", 2); s.Poly(edge, true); s.On("THL-土方-方格", 8); foreach (var c in cs) s.Rect(c.X, c.Y, a, a); var done = new HashSet<(int, int)>(); foreach (var c in cs) for (int q = 0; q < 4; q++) { int i = c.I + (q == 1 || q == 2 ? 1 : 0), j = c.J + (q > 1 ? 1 : 0); if (c.N[q] == null || c.D[q] == null || !done.Add((i, j))) continue; double x = c.X + (i - c.I) * a, y = c.Y + (j - c.J) * a, d = c.D[q].Value - c.N[q].Value; s.On("THL-土方-标高", 4); s.Text(F(c.D[q].Value), x + h * .3, y + h * .3, h); s.On("THL-土方-自然标高", 3); s.Text(F(c.N[q].Value), x + h * .3, y - h * 1.3, h); s.On("THL-土方-高差", d >= 0 ? (short)1 : (short)5); s.Text((d >= 0 ? "+" : "") + F(d), x - h * .3, y + h * .3, h, 2); }
            foreach (var c in cs) { double x = c.X + a / 2, y = c.Y + a / 2; if (c.Fill > .005) { s.On("THL-土方-填", 1); s.Text("T" + F(c.Fill, 1), x, y + h * .4, h, 1); } if (c.Cut > .005) { s.On("THL-土方-挖", 5); s.Text("W" + F(c.Cut, 1), x, y - h * 1.4, h, 1); } }
            // 零线：每格四边上高差变号的点连起来
            s.On("THL-土方-零线", 6); foreach (var c in cs) { if (c.N.Any(z => z == null) || c.D.Any(z => z == null)) continue; var d = Enumerable.Range(0, 4).Select(q => c.D[q].Value - c.N[q].Value).ToArray(); var cp = new[] { new Pt(c.X, c.Y), new Pt(c.X + a, c.Y), new Pt(c.X + a, c.Y + a), new Pt(c.X, c.Y + a) }; var z0 = new List<Pt>(); for (int q = 0; q < 4; q++) { int w = (q + 1) % 4; if (d[q] >= 0 == d[w] >= 0) continue; double f = d[q] / (d[q] - d[w]); z0.Add(cp[q] + (cp[w] - cp[q]) * f); } for (int q = 0; q + 1 < z0.Count; q += 2) s.Poly(new[] { z0[q], z0[q + 1] }, false, h * .15); }
            double X0 = cs.Min(c => c.X), y0 = cs.Min(c => c.Y) - h * 4; s.On("THL-土方-合计", 7); foreach (var g in cs.GroupBy(c => c.I).OrderBy(g => g.Key)) { double x = g.First().X; s.Rect(x, y0 - h * 4, a, h * 4); s.Line(x, y0 - h * 2, x + a, y0 - h * 2); s.Text(F(g.Sum(c => c.Fill), 1), x + a / 2, y0 - h * 1.5, h, 1); s.Text(F(g.Sum(c => c.Cut), 1), x + a / 2, y0 - h * 3.5, h, 1); }
            s.Text("填 m³", X0 - h, y0 - h * 1.5, h, 2); s.Text("挖 m³", X0 - h, y0 - h * 3.5, h, 2); s.Text($"合计：填 {F(cs.Sum(c => c.Fill), 1)} m³，挖 {F(cs.Sum(c => c.Cut), 1)} m³，面积 {F(cs.Sum(c => c.Area), 1)} m²", X0, y0 - h * 7, h * 1.4); return s;
        }

        /// <summary>等高线：计曲线加粗并注高程。</summary>
        public static Sketch Contours(Surf t, double step, int bold, double h, double unit)
        {
            if ((t.Max - t.Min) / step > 2000) throw new ToolMsg("等高距太小，线太多了。"); var s = new Sketch(); for (int k = (int)Math.Ceiling(t.Min / step - 1e-9); k * step <= t.Max; k++) { bool b = bold > 0 && k % bold == 0; foreach (var (p, cl) in t.Level(k * step)) { s.On(b ? "THL-计曲线" : "THL-首曲线", b ? (short)30 : (short)42); var it = s.Poly(p, cl, b ? h * .12 : 0); it.Z = k * step * unit; if (!b || p.Count < 3) continue; double len = 0; for (int i = 1; i < p.Count; i++) len += p[i - 1].To(p[i]); if (len < h * 12) continue; int m = p.Count / 2; double ang = Math.Atan2(p[m].Y - p[m - 1].Y, p[m].X - p[m - 1].X) * 180 / Math.PI; if (ang > 90) ang -= 180; if (ang <= -90) ang += 180; s.Text(F(k * step, step < 1 ? 1 : 0), p[m].X, p[m].Y, h, 4, ang); } } return s;
        }

        /// <summary>沿折线切断面：里程、高程。</summary>
        public static List<(double S, double? Z)> Cut(IList<Pt> line, double step, Func<double, double, double?> z) { var r = new List<(double, double?)>(); double at = 0; for (int i = 1; i < line.Count; i++) { double l = line[i - 1].To(line[i]); int n = Math.Max(1, (int)Math.Ceiling(l / step)); for (int k = i == 1 ? 0 : 1; k <= n; k++) { var p = line[i - 1] + (line[i] - line[i - 1]) * ((double)k / n); r.Add((at + l * k / n, z(p.X, p.Y))); } at += l; } return r; }
        /// <summary>两条地面线之间的填挖面积（下一条减上一条，正为填）。</summary>
        public static (double Fill, double Cut) Between(IList<(double S, double? Z)> a, IList<(double S, double? Z)> b) { double f = 0, c = 0; for (int i = 1; i < Math.Min(a.Count, b.Count); i++) { if (a[i].Z == null || b[i].Z == null || a[i - 1].Z == null || b[i - 1].Z == null) continue; double d0 = b[i - 1].Z.Value - a[i - 1].Z.Value, d1 = b[i].Z.Value - a[i].Z.Value, w = a[i].S - a[i - 1].S; if (d0 * d1 >= 0) { double v = (d0 + d1) / 2 * w; if (v > 0) f += v; else c -= v; } else { double k = d0 / (d0 - d1); double v0 = d0 * k * w / 2, v1 = d1 * (1 - k) * w / 2; f += Math.Max(v0, 0) + Math.Max(v1, 0); c -= Math.Min(v0, 0) + Math.Min(v1, 0); } } return (f, c); }

        /// <summary>画断面图：lines 是几条地面线，vs 是竖向放大倍数。图上 1 个单位 = 1 米。</summary>
        public static Sketch DrawCut(string title, IList<(string Name, short Color, IList<(double S, double? Z)> L)> lines, double vs, double h, double tick)
        {
            var all = lines.SelectMany(l => l.L).Where(p => p.Z != null).ToList(); if (all.Count == 0) throw new ToolMsg("断面线没有落在地形范围里。"); double len = all.Max(p => p.S), lo = Math.Floor(all.Min(p => p.Z.Value)) - 1, hi = Math.Ceiling(all.Max(p => p.Z.Value)) + 1; double zs = Nice((hi - lo) / 6); lo = Math.Floor(lo / zs) * zs; if (tick <= 0) tick = Nice(len / 12); var s = new Sketch(); s.On("THL-断面-网格", 8); for (double z = lo; z <= hi + 1e-9; z += zs) { s.Line(0, (z - lo) * vs, len, (z - lo) * vs); s.Text(F(z, zs < 1 ? 1 : 0), -h * .5, (z - lo) * vs, h, 5); } s.On("THL-断面-表", 7); double rh = h * 7; int n = lines.Count; s.Line(0, 0, 0, (hi - lo) * vs); for (int i = 0; i <= n + 1; i++) s.Line(-h * 9, -(i * rh), len, -(i * rh)); s.Line(-h * 9, 0, -h * 9, -(n + 1) * rh); s.Line(len, 0, len, -(n + 1) * rh); s.Line(0, 0, 0, -(n + 1) * rh); for (int i = 0; i < n; i++) s.Text(lines[i].Name, -h * 4.5, -(i + .5) * rh, h, 4); s.Text("距离", -h * 4.5, -(n + .5) * rh, h, 4);
            foreach (var l in lines) { s.On("THL-断面-" + l.Name, l.Color); foreach (var run in Runs(l.L)) if (run.Count > 1) s.Poly(run.Select(p => new Pt(p.S, (p.Z.Value - lo) * vs)), false); }
            s.On("THL-断面-字", 3); var at = new List<double>(); for (double d = 0; d < len - tick * .4; d += tick) at.Add(d); at.Add(len); foreach (var d in at) { for (int i = 0; i < n; i++) { var z = Interp(lines[i].L, d); if (z != null) s.Text(F(z.Value), d, -(i + .5) * rh, h, 4, 90); } s.Text(F(d, d % 1 < .005 ? 0 : 2), d, -(n + .5) * rh, h, 4, 90); s.Line(d, 0, d, -h * .6); } s.Text(title, len / 2, (hi - lo) * vs + h * 2, h * 1.5, 1); return s;
        }
        static IEnumerable<List<(double S, double? Z)>> Runs(IList<(double S, double? Z)> l) { var c = new List<(double, double?)>(); foreach (var p in l) { if (p.Z != null) c.Add(p); else { if (c.Count > 0) yield return c; c = new List<(double, double?)>(); } } if (c.Count > 0) yield return c; }
        public static double? Interp(IList<(double S, double? Z)> l, double d) { for (int i = 1; i < l.Count; i++) if (d <= l[i].S + 1e-9) { if (l[i].Z == null || l[i - 1].Z == null) return l[i].Z ?? l[i - 1].Z; double w = l[i].S - l[i - 1].S, k = w < 1e-12 ? 0 : (d - l[i - 1].S) / w; return l[i - 1].Z + (l[i].Z - l[i - 1].Z) * k; } return l.Count > 0 ? l[l.Count - 1].Z : null; }
        public static double Nice(double v) { double e = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(v, 1e-9)))), m = v / e; return (m <= 1 ? 1 : m <= 2 ? 2 : m <= 5 ? 5 : 10) * e; }
        /// <summary>从文字坐标文件读点：每行 点号,Y,X,H 或 X,Y,H；取最后三个数字列。</summary>
        public static List<Pt3> Read(IEnumerable<string> lines, bool swap) { var r = new List<Pt3>(); foreach (var l in lines) { var v = Vals.Split(l).Select(x => double.TryParse(x, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : (double?)null).ToList(); if (v.Count < 3 || v.Skip(v.Count - 3).Any(x => x == null)) continue; double a = v[v.Count - 3].Value, b = v[v.Count - 2].Value, z = v[v.Count - 1].Value; r.Add(swap ? new Pt3(b, a, z) : new Pt3(a, b, z)); } return r; }
        /// <summary>示例地形，只给预览用。</summary>
        public static Surf Demo() { var r = new List<Pt3>(); for (int i = 0; i <= 12; i++) for (int j = 0; j <= 8; j++) { double x = i * 10 + (j * 7 + i * 3) % 5, y = j * 10 + (i * 5 + j) % 4; r.Add(new Pt3(x, y, 45 + 3 * Math.Sin(x / 28) * Math.Cos(y / 22) + x / 40)); } return new Surf(r); }
    }
}
