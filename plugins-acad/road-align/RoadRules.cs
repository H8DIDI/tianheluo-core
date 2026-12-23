// 天河落 · 道路平纵横：平曲线（带缓和曲线）、竖曲线、横断面、平均断面法土方。单位米。不引用 AutoCAD。
using KaifaTools.Kit;
using Thl.Acad.EarthGrid;

namespace Thl.Acad.RoadAlign
{
    /// <summary>一段曲率线性变化的线：直线、缓和曲线、圆弧都算。</summary>
    public sealed class Elem
    {
        public double S0, L, X, Y, H, K0, K1; public string Kind = "";
        public (double X, double Y, double H) At(double s)
        {
            double kk = L < 1e-12 ? 0 : (K1 - K0) / L; double A(double t) => H + K0 * t + kk * t * t / 2; if (Math.Abs(K0) < 1e-15 && Math.Abs(K1) < 1e-15) return (X + s * Math.Cos(H), Y + s * Math.Sin(H), H); if (Math.Abs(kk) < 1e-15) return (X + (Math.Sin(A(s)) - Math.Sin(H)) / K0, Y - (Math.Cos(A(s)) - Math.Cos(H)) / K0, A(s)); int n = 2 * (int)Math.Max(8, Math.Ceiling(Math.Abs(A(s) - H) * 20)); double h = s / n, cx = 0, cy = 0; for (int i = 0; i <= n; i++) { double w = i == 0 || i == n ? 1 : i % 2 == 1 ? 4 : 2; cx += w * Math.Cos(A(i * h)); cy += w * Math.Sin(A(i * h)); } return (X + cx * h / 3, Y + cy * h / 3, A(s));
        }
    }
    public sealed class Bend { public string Name = ""; public Pt P; public double Ang, R, Ls, T, L, E, J, ZH, HY, QZ, YH, HZ; public bool Right; }

    public sealed class Align
    {
        public readonly List<Elem> E = new List<Elem>(); public readonly List<Bend> B = new List<Bend>(); public double S0, Len; public double End => S0 + Len;
        /// <summary>交点法。rl 给每个中间交点的半径和缓和曲线长；半径 0 = 不设曲线。</summary>
        public Align(IList<Pt> jd, Func<int, (double R, double Ls)> rl, double s0)
        {
            S0 = s0; if (jd.Count < 2) throw new ToolMsg("路线至少要 2 个点。"); var cur = jd[0]; double st = s0, prev = 0; for (int i = 1; i < jd.Count; i++)
            {
                double h = Math.Atan2(jd[i].Y - jd[i - 1].Y, jd[i].X - jd[i - 1].X), len = jd[i - 1].To(jd[i]); Bend b = null; if (i < jd.Count - 1)
                {
                    var (R, Ls) = rl(i); double h2 = Math.Atan2(jd[i + 1].Y - jd[i].Y, jd[i + 1].X - jd[i].X), a = h2 - h; while (a > Math.PI) a -= 2 * Math.PI; while (a <= -Math.PI) a += 2 * Math.PI; b = new Bend { Name = "JD" + i, P = jd[i], Ang = Math.Abs(a), Right = a < 0, R = R, Ls = Ls }; if (R > 0 && b.Ang > 1e-9) { double be = Ls / (2 * R); if (2 * be > b.Ang) throw new ToolMsg($"JD{i}：缓和曲线 {Ls:0.##} m 太长，两段缓和曲线转的角已经超过转角 {b.Ang * 180 / Math.PI:0.##}°。"); var x = new Elem { L = Ls, K1 = 1 / R }.At(Ls); double p = x.Y - R * (1 - Math.Cos(be)), q = x.X - R * Math.Sin(be); b.T = (R + p) * Math.Tan(b.Ang / 2) + q; b.L = R * (b.Ang - 2 * be) + 2 * Ls; b.E = (R + p) / Math.Cos(b.Ang / 2) - R; b.J = 2 * b.T - b.L; } else b.R = b.Ls = 0;
                }
                double t = b == null ? 0 : b.T, go = len - prev - t; if (go < -1e-6) throw new ToolMsg($"第 {i} 段直线只有 {len:0.##} m，放不下两头的切线（{prev:0.##} + {t:0.##} m），把半径改小。"); go = Math.Max(0, go); if (go > 1e-9) E.Add(new Elem { S0 = st, L = go, X = cur.X, Y = cur.Y, H = h, Kind = "直线" }); st += go; if (b == null) break; B.Add(b); b.ZH = st; b.HY = st + b.Ls; b.QZ = st + b.L / 2; b.YH = st + b.L - b.Ls; b.HZ = st + b.L; var u = new Pt(Math.Cos(h), Math.Sin(h)); var o = jd[i] - u * t; cur = o; prev = t; if (b.T <= 0) continue; double k = (b.Right ? -1 : 1) / b.R; void Go(double l, double k0, double k1, string kind) { if (l < 1e-9) return; var z = E.Count > 0 && E[E.Count - 1].Kind != "直线" ? E[E.Count - 1].At(E[E.Count - 1].L) : (o.X, o.Y, h); if (kind == "第一缓和曲线" || kind == "圆曲线" && b.Ls < 1e-9) z = (o.X, o.Y, h); E.Add(new Elem { S0 = st, L = l, X = z.Item1, Y = z.Item2, H = z.Item3, K0 = k0, K1 = k1, Kind = kind }); st += l; } Go(b.Ls, 0, k, "第一缓和曲线"); Go(b.L - 2 * b.Ls, k, k, "圆曲线"); Go(b.Ls, k, 0, "第二缓和曲线"); double h3 = Math.Atan2(jd[i + 1].Y - jd[i].Y, jd[i + 1].X - jd[i].X); cur = jd[i] + new Pt(Math.Cos(h3), Math.Sin(h3)) * t;
            }
            Len = st - s0;
        }
        public (double X, double Y, double H) At(double s) { var e = E.LastOrDefault(x => x.S0 <= s + 1e-9) ?? E[0]; return e.At(Math.Max(0, Math.Min(e.L, s - e.S0))); }
        /// <summary>整桩加曲线主点。</summary>
        public List<(double S, string Name)> Stakes(double step) { var r = new SortedDictionary<double, string>(); void A(double s, string n) { s = Math.Round(s, 3); if (!r.TryGetValue(s, out var o) || o == "") r[s] = n; } A(S0, "起点"); A(End, "终点"); foreach (var b in B) if (b.T > 0) { if (b.Ls > 0) { A(b.ZH, "ZH"); A(b.HY, "HY"); A(b.QZ, "QZ"); A(b.YH, "YH"); A(b.HZ, "HZ"); } else { A(b.ZH, "ZY"); A(b.QZ, "QZ"); A(b.HZ, "YZ"); } } for (double k = Math.Ceiling(S0 / step) * step; k < End; k += step) A(k, ""); return r.Select(x => (x.Key, x.Value)).ToList(); }
    }

    /// <summary>纵坡：变坡点（桩号、标高、竖曲线半径）。</summary>
    public sealed class Grade
    {
        public readonly List<(double K, double H, double R)> P; public Grade(IEnumerable<(double K, double H, double R)> p) { P = p.OrderBy(x => x.K).ToList(); if (P.Count < 2) throw new ToolMsg("设计线至少要起点、终点两个变坡点。"); for (int i = 1; i < P.Count; i++) { if (P[i].K - P[i - 1].K < 1e-6) throw new ToolMsg("变坡点桩号重复了。"); if (T(i - 1) + T(i) > P[i].K - P[i - 1].K + 1e-6) throw new ToolMsg($"{RoadRules.Kn(P[i - 1].K)} 到 {RoadRules.Kn(P[i].K)} 放不下两头的竖曲线，把半径改小。"); } }
        public double I(int k) => (P[k + 1].H - P[k].H) / (P[k + 1].K - P[k].K); public double W(int k) => k <= 0 || k >= P.Count - 1 ? 0 : I(k) - I(k - 1); public double T(int k) => P[k].R * Math.Abs(W(k)) / 2;
        public double? Z(double s) { if (s < P[0].K - 1e-6 || s > P[P.Count - 1].K + 1e-6) return null; int k = 0; while (k < P.Count - 2 && s > P[k + 1].K) k++; double z = P[k].H + I(k) * (s - P[k].K); for (int j = k; j <= k + 1; j++) { double t = T(j), d = Math.Abs(s - P[j].K); if (t > 0 && d < t) z += Math.Sign(W(j)) * (t - d) * (t - d) / (2 * P[j].R); } return z; }
    }

    public sealed class Sect { public double S, Fill, Cut, Left, Right; public List<Pt> Ground = new List<Pt>(), Road = new List<Pt>(); public double? G, D; }

    public static class RoadRules
    {
        static string F(double v, int d = 2) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture); public static string Kn(double s) { double k = Math.Floor(s / 1000 + 1e-9), r = s - k * 1000; if (r > 999.9995) { k++; r = 0; } return $"K{k:0}+" + r.ToString(Math.Abs(r - Math.Round(r)) < 5e-4 ? "000" : "000.00", System.Globalization.CultureInfo.InvariantCulture); }
        public static double Station(string s) { s = s.Trim().TrimStart('K', 'k'); int i = s.IndexOf('+'); return i < 0 ? Vals.Num(s, "桩号") : Vals.Num(s.Substring(0, i), "桩号") * 1000 + Vals.Num(s.Substring(i + 1), "桩号"); }
        static string Dms(double rad) { double d = rad * 180 / Math.PI; int a = (int)d, m = (int)((d - a) * 60); double s = ((d - a) * 60 - m) * 60; if (s >= 59.95) { s = 0; m++; } if (m >= 60) { m = 0; a++; } return $"{a}°{m:00}′{s:00.0}″"; }
        public static List<string[]> BendRows(Align a) { var r = new List<string[]> { new[] { "交点", "X", "Y", "转角", "半径 R", "缓长 Ls", "切线 T", "曲线长 L", "外距 E", "超距 J", "ZH(ZY)", "QZ", "HZ(YZ)" } }; foreach (var b in a.B) r.Add(new[] { b.Name, F(b.P.X, 3), F(b.P.Y, 3), Dms(b.Ang) + (b.Right ? " 右" : " 左"), F(b.R), F(b.Ls), F(b.T), F(b.L), F(b.E), F(b.J), Kn(b.ZH), Kn(b.QZ), Kn(b.HZ) }); return r; }
        public static List<string[]> StakeRows(Align a, double step) { var r = new List<string[]> { new[] { "桩号", "点名", "X（东）", "Y（北）", "切线方位角" } }; foreach (var (s, n) in a.Stakes(step)) { var p = a.At(s); double az = Math.PI / 2 - p.H; az = (az % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI); r.Add(new[] { Kn(s), n, F(p.X, 3), F(p.Y, 3), Dms(az) }); } return r; }
        public static Sketch Plan(Align a, IList<Pt> jd, double step, double h, double half)
        {
            var s = new Sketch(); s.On("THL-路线-交点线", 8, "CENTER"); s.Poly(jd); s.On("THL-路线-中线", 1); s.Poly(Line(a, 0)); if (half > 0) { s.On("THL-路线-边线", 7); s.Poly(Line(a, half)); s.Poly(Line(a, -half)); } s.On("THL-路线-桩号", 3); foreach (var (k, n) in a.Stakes(step)) { var p = a.At(k); var nn = new Pt(-Math.Sin(p.H), Math.Cos(p.H)); var o = new Pt(p.X, p.Y); bool main = n != ""; double g = p.H * 180 / Math.PI + 90; if (g > 90.01) g -= 180; if (g <= -89.99) g += 180; bool fl = Math.Cos(g * Math.PI / 180) * nn.X + Math.Sin(g * Math.PI / 180) * nn.Y < 0; s.Line(o - nn * (h * .5), o + nn * (h * (main ? 4 : .5))); if (main || Math.Abs(k % (step * 5)) < 1e-6) { var q = o + nn * (h * (main ? 4.4 : 1)); s.Text((n == "" ? "" : n + " ") + Kn(k), q.X, q.Y, h, fl ? 5 : 3, g); } }
            foreach (var b in a.B) { s.On("THL-路线-交点", 4); s.Circle(b.P.X, b.P.Y, h * .4); s.Text(b.Name + (b.R > 0 ? $" R={F(b.R, 0)}" + (b.Ls > 0 ? $" Ls={F(b.Ls, 0)}" : "") : ""), b.P.X + h * .8, b.P.Y + h * .5, h); } return s;
        }
        /// <summary>中线或偏移线（左正右负）。直线两端点，圆弧用弧段，缓和曲线按 2 m 取点。</summary>
        public static List<Pt> Line(Align a, double off) { var r = new List<Pt>(); void A((double X, double Y, double H) p, double b) => r.Add(new Pt(p.X - off * Math.Sin(p.H), p.Y + off * Math.Cos(p.H), b)); foreach (var e in a.E) { if (e.Kind == "圆曲线") { int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(e.K0) * e.L / 1.5)); for (int i = 0; i < n; i++) A(e.At(e.L * i / n), Math.Tan(e.K0 * e.L / n / 4)); } else { int n = e.Kind == "直线" ? 1 : Math.Max(4, (int)Math.Ceiling(e.L / 2)); for (int i = 0; i < n; i++) A(e.At(e.L * i / n), 0); } } var z = a.E[a.E.Count - 1]; A(z.At(z.L), 0); return r; }

        /// <summary>纵断面图：上面是图，下面是表。横 1 单位 = 1 米，竖向放大 vs。</summary>
        public static Sketch Prof(IList<(double S, double? Z)> g, Grade d, double step, double vs, double h, string title)
        {
            double s0 = Math.Max(g[0].S, d.P[0].K), s1 = Math.Min(g[g.Count - 1].S, d.P[d.P.Count - 1].K); if (s1 - s0 < 1e-6) throw new ToolMsg("设计线的桩号和路线对不上。"); var zs = g.Where(p => p.Z != null).Select(p => p.Z.Value).Concat(d.P.Select(p => p.H)).ToList(); double lo = zs.Min() - 1, hi = zs.Max() + 1, gs = EarthRules.Nice((hi - lo) / 6); lo = Math.Floor(lo / gs) * gs; hi = Math.Ceiling(hi / gs) * gs; double Y(double z) => (z - lo) * vs; double X(double k) => k - s0; double W = s1 - s0; var s = new Sketch(); s.On("THL-纵断-网格", 8); for (double z = lo; z <= hi + 1e-9; z += gs) { s.Line(0, Y(z), W, Y(z)); s.Text(F(z, gs < 1 ? 1 : 0), -h * .5, Y(z), h, 5); }
            s.On("THL-纵断-地面线", 3); var run = new List<Pt>(); foreach (var p in g.Where(p => p.S >= s0 - 1e-6 && p.S <= s1 + 1e-6)) { if (p.Z != null) run.Add(new Pt(X(p.S), Y(p.Z.Value))); else { if (run.Count > 1) s.Poly(run); run.Clear(); } } if (run.Count > 1) s.Poly(run);
            s.On("THL-纵断-设计线", 1); var ks = new SortedSet<double> { s0, s1 }; for (double k = Math.Ceiling(s0 / 5) * 5; k < s1; k += 5) ks.Add(k); for (int i = 0; i < d.P.Count; i++) foreach (var k in new[] { d.P[i].K - d.T(i), d.P[i].K, d.P[i].K + d.T(i) }) if (k > s0 && k < s1) ks.Add(k); s.Poly(ks.Select(k => new Pt(X(k), Y(d.Z(k) ?? lo))), false, h * .12);
            s.On("THL-纵断-竖曲线", 6); for (int i = 1; i < d.P.Count - 1; i++) { double t = d.T(i); if (t <= 0 || d.P[i].K < s0 || d.P[i].K > s1) continue; double x = X(d.P[i].K), y = Y(hi) + h * 2; bool up = d.W(i) > 0; s.Line(x - t, y, x + t, y); s.Line(x - t, y, x - t, y + (up ? h : -h)); s.Line(x + t, y, x + t, y + (up ? h : -h)); s.Text($"R={F(d.P[i].R, 0)} T={F(t)} E={F(t * t / 2 / d.P[i].R)}", x, y + h * 1.6, h, 1); s.On("THL-纵断-竖曲线", 6); }
            string[] nm = { "设计标高", "地面标高", "填挖高度", "坡度 / 坡长", "里程桩号" }; double rh = h * 7, w0 = h * 9; s.On("THL-纵断-表", 7); for (int i = 0; i <= 5; i++) s.Line(-w0, -i * rh, W, -i * rh); foreach (var x in new[] { -w0, 0, W }) s.Line(x, 0, x, -5 * rh); s.Line(0, 0, 0, Y(hi)); for (int i = 0; i < 5; i++) s.Text(nm[i], -w0 / 2, -(i + .5) * rh, h, 4);
            var at = new List<double>(); for (double k = Math.Ceiling(s0 / step) * step; k <= s1 + 1e-6; k += step) at.Add(k); if (at.Count == 0 || at[0] - s0 > h * 1.5) at.Insert(0, s0); if (s1 - at[at.Count - 1] > h * 1.5) at.Add(s1); s.On("THL-纵断-字", 3); foreach (var k in at) { double x = Math.Min(W - h * .6, Math.Max(h * .6, X(k))); var z = EarthRules.Interp(g, k); var dz = d.Z(k); if (dz != null) s.Text(F(dz.Value), x, -.5 * rh, h, 4, 90); if (z != null) s.Text(F(z.Value), x, -1.5 * rh, h, 4, 90); if (z != null && dz != null) s.Text(F(dz.Value - z.Value), x, -2.5 * rh, h, 4, 90); s.Text(Kn(k), x, -4.5 * rh, h, 4, 90); s.Line(X(k), 0, X(k), -h * .6); }
            for (int i = 0; i < d.P.Count - 1; i++) { double a = Math.Max(s0, d.P[i].K), b = Math.Min(s1, d.P[i + 1].K); if (b <= a) continue; double q = d.I(i); s.Line(X(b), -3 * rh, X(b), -4 * rh); s.Line(X(a), q >= 0 ? -3.9 * rh : -3.1 * rh, X(b), q >= 0 ? -3.1 * rh : -3.9 * rh); s.Text(F(q * 100, 3) + "%", X((a + b) / 2) - h * .5, -3.4 * rh, h, 2); s.Text(F(d.P[i + 1].K - d.P[i].K), X((a + b) / 2) + h * .5, -3.8 * rh, h); } s.On("THL-纵断-表", 7); s.Text(title, W / 2, Y(hi) + h * 6, h * 1.6, 1); return s;
        }

        /// <summary>一个横断面：路面半宽、横坡、边坡，两侧放坡到地面。</summary>
        public static Sect Cross(double s, double half, double fall, double mf, double mc, double reach, double? design, Func<double, double?> ground)
        {
            var r = new Sect { S = s, D = design, G = ground(0) }; if (design == null || r.G == null) return r; double st = .25; Pt? Side(int q) { double y0 = design.Value - half * fall / 100; var z = ground(q * half); if (z == null) return null; bool fill = y0 > z.Value; double m = fill ? mf : mc; double x = half, py = y0; for (double t = st; t <= reach; t += st) { double nx = half + t, ny = y0 + (fill ? -t : t) / Math.Max(m, 1e-6); var gz = ground(q * nx); if (gz == null) return null; if (fill ? ny <= gz.Value : ny >= gz.Value) { var pz = ground(q * x) ?? gz.Value; double e0 = py - pz, e1 = ny - gz.Value, k = Math.Abs(e0 - e1) < 1e-12 ? 0 : e0 / (e0 - e1); return new Pt(q * (x + (nx - x) * k), py + (ny - py) * k); } x = nx; py = ny; } return null; }
            var L = Side(-1); var R = Side(1); double hw = design.Value - half * fall / 100; if (L is Pt l) { r.Road.Add(l); r.Left = -l.X; } r.Road.Add(new Pt(-half, hw)); r.Road.Add(new Pt(0, design.Value)); r.Road.Add(new Pt(half, hw)); if (R is Pt q1) { r.Road.Add(q1); r.Right = q1.X; } double a = r.Road[0].X, b = r.Road[r.Road.Count - 1].X; for (double x = -Math.Max(half, -a) - 3; x <= Math.Max(half, b) + 3; x += .5) if (ground(x) is double gz) r.Ground.Add(new Pt(x, gz)); int n = (int)Math.Ceiling((b - a) / .1); double w = (b - a) / n; for (int i = 0; i < n; i++) { double x = a + (i + .5) * w; var gz = ground(x); if (gz == null) continue; int k = 1; while (k < r.Road.Count - 1 && r.Road[k].X < x) k++; var p = r.Road[k - 1]; var e = r.Road[k]; double y = p.Y + (e.Y - p.Y) * (e.X - p.X < 1e-9 ? 0 : (x - p.X) / (e.X - p.X)), h = y - gz.Value; if (h > 0) r.Fill += h * w; else r.Cut -= h * w; } return r;
        }
        public static Sketch DrawSects(IList<Sect> l, double h, int cols)
        {
            var s = new Sketch(); double x = 0, y = 0, row = 0; int c = 0; foreach (var q in l) { if (q.Road.Count == 0) continue; var t = new Sketch(); double z0 = q.D.Value; t.On("THL-横断-地面线", 3); t.Poly(q.Ground.Select(p => new Pt(p.X, p.Y - z0))); t.On("THL-横断-设计线", 1); t.Poly(q.Road.Select(p => new Pt(p.X, p.Y - z0))); t.On("THL-横断-中线", 8, "CENTER"); t.Line(0, -3, 0, 3); var b = t.Box(); t.On("THL-横断-字", 7); t.Text(Kn(q.S), 0, b[1] - h * 1.8, h * 1.2, 1); t.Text($"填 {F(q.Fill)}  挖 {F(q.Cut)}", 0, b[1] - h * 3.6, h, 1); t.Text($"设计 {F(q.D.Value)}  地面 {F(q.G.Value)}", 0, b[1] - h * 5.2, h, 1); b = t.Box(); s.Add(t, x - b[0], y - b[3]); x += b[2] - b[0] + h * 6; row = Math.Max(row, b[3] - b[1]); if (++c % Math.Max(1, cols) == 0) { x = 0; y -= row + h * 5; row = 0; } } return s;
        }
        /// <summary>平均断面法：V =(A1+A2)/2×L。</summary>
        public static List<string[]> Volume(IList<Sect> l) { var r = new List<string[]> { new[] { "桩号", "填面积 m²", "挖面积 m²", "间距 m", "填方 m³", "挖方 m³", "累计填 m³", "累计挖 m³" } }; double f = 0, c = 0; for (int i = 0; i < l.Count; i++) { if (i == 0) { r.Add(new[] { Kn(l[i].S), F(l[i].Fill), F(l[i].Cut), "", "", "", "", "" }); continue; } double d = l[i].S - l[i - 1].S, a = (l[i].Fill + l[i - 1].Fill) / 2 * d, b = (l[i].Cut + l[i - 1].Cut) / 2 * d; f += a; c += b; r.Add(new[] { Kn(l[i].S), F(l[i].Fill), F(l[i].Cut), F(d), F(a, 1), F(b, 1), F(f, 1), F(c, 1) }); } return r; }
        public static List<(double K, double H, double R)> Pvi(List<string[]> rows) => rows.Select(r => r.Length < 2 ? throw new ToolMsg("变坡点每行写：桩号,标高,竖曲线半径") : (Station(r[0]), Vals.Num(r[1], "标高"), r.Length > 2 && r[2] != "" ? Vals.Num(r[2], "半径") : 0)).ToList();
        public static Func<int, (double, double)> Rl(double R, double Ls, List<string[]> rows) { var d = new Dictionary<int, (double, double)>(); foreach (var r in rows) { if (r.Length < 2) throw new ToolMsg("单独设的交点每行写：JD2,半径,缓和曲线长"); d[(int)Vals.Num(r[0].ToUpperInvariant().Replace("JD", ""), "交点号")] = (Vals.Num(r[1], "半径"), r.Length > 2 ? Vals.Num(r[2], "缓和曲线长") : 0); } return i => d.TryGetValue(i, out var v) ? v : (R, Ls); }
    }
}
