// 天河落 · 钣金展开：公式和展开图。尺寸都按板厚中心算（外径减一个板厚）。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.Unfold
{
    public static class UnfoldRules
    {
        const double R2D = 180 / Math.PI; static string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        static Pt3 V(double x, double y, double z) => new Pt3(x, y, z); static double Dist(Pt3 a, Pt3 b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));

        /// <summary>两条空间折线之间的曲面摊平：按一个个三角形实长画开。两条点数要一样，点可以重复（方圆头的尖角）。</summary>
        public static (List<Pt> A, List<Pt> B) Develop(IList<Pt3> a, IList<Pt3> b)
        {
            Pt Next(Pt p, Pt q, double rp, double rq) { double d = p.To(q); if (d < 1e-9) return p; double x = (rp * rp - rq * rq + d * d) / (2 * d), y = Math.Sqrt(Math.Max(0, rp * rp - x * x)); var u = (q - p) * (1 / d); return p + u * x + new Pt(-u.Y, u.X) * y; }
            var A = new List<Pt> { new Pt(0, Dist(a[0], b[0])) }; var B = new List<Pt> { new Pt(0, 0) }; for (int i = 1; i < a.Count; i++) { double bb = Dist(b[i - 1], b[i]), aa = Dist(a[i - 1], a[i]); var nb = bb < 1e-9 ? B[i - 1] : Next(B[i - 1], A[i - 1], bb, Dist(b[i], a[i - 1])); nb = bb < 1e-9 ? nb : Flip(B[i - 1], A[i - 1], nb); var na = aa < 1e-9 ? A[i - 1] : Flip2(nb, A[i - 1], Next(nb, A[i - 1], Dist(b[i], a[i]), aa)); B.Add(nb); A.Add(na); } return (A, B);
        }
        // 都往右边展开：新点要在上一条母线（下→上）的右侧
        static Pt Flip(Pt lo, Pt hi, Pt p) => Side(lo, hi, p) > 0 ? Mirror(lo, hi, p) : p; static Pt Flip2(Pt lo, Pt hi, Pt p) => Side(lo, hi, p) > 0 ? Mirror(lo, hi, p) : p;
        static double Side(Pt a, Pt b, Pt p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X); static Pt Mirror(Pt a, Pt b, Pt p) { var u = (b - a) * (1 / a.To(b)); var d = p - a; double k = d.X * u.X + d.Y * u.Y; return a + u * (2 * k) - d; }

        static void Lines(Sketch s, IList<Pt> a, IList<Pt> b, int every) { s.On("THL-素线", 8); for (int i = 1; i < a.Count - 1; i += Math.Max(1, every)) s.Line(a[i], b[i]); }
        static void Note(Sketch s, params string[] t) { var b = s.Box(); double h = Math.Max(b[2] - b[0], b[3] - b[1]) / 45; s.On("THL-标注", 3); for (int i = 0; i < t.Length; i++) s.Text(t[i], b[0], b[1] - h * (2.5 + 1.8 * i), h); }

        /// <summary>虾米弯：n 节（含两个端节）。端节是中节的一半，拼缝角 = 总角 / (2(n−1))。</summary>
        public static Sketch Elbow(double od, double t, double R, double deg, int n, double straight, int div)
        {
            double D = od - t, r = D / 2; if (D <= 0) throw new ToolMsg("壁厚太大。"); if (R <= od / 2) throw new ToolMsg("弯曲半径要大于管子半径。"); if (n < 2) throw new ToolMsg("至少 2 节。"); double be = deg / R2D / (2 * (n - 1)), k = Math.Tan(be), W = Math.PI * D; var s = new Sketch(); double Y(double a) => k * (R + r * Math.Cos(a)); List<Pt> C(double y0, double q, double add) => Enumerable.Range(0, div + 1).Select(i => new Pt(W * i / div, y0 + q * (Y(2 * Math.PI * i / div) + add))).ToList();
            var e = C(0, 1, straight); s.On("THL-展开", 7); s.Poly(new[] { new Pt(0, 0) }.Concat(e).Concat(new[] { new Pt(W, 0) }), true); Lines(s, e, e.Select(p => new Pt(p.X, 0)).ToList(), 1); double y1 = k * (R + r) * 2.4 + straight; if (n > 2) { double mid = y1 + k * (R + r); var u = C(mid, 1, 0); var d = C(mid, -1, 0); s.On("THL-展开", 7); s.Poly(u.Concat(Enumerable.Reverse(d)), true); Lines(s, u, d, 1); }
            double h = W / 45; s.On("THL-标注", 3); s.Text("端节 ×2", W / 2, h * 0.8, h, 1); if (n > 2) s.Text($"中节 ×{n - 2}", W / 2, y1 + k * (R + r) - h / 2, h, 1); s.Dim(new Pt(0, 0), new Pt(W, 0), -h * 3, h); Note(s, "", "", $"弯头 外径 {F(od)} 壁厚 {F(t)} 弯曲半径 {F(R)} 角度 {F(deg)}° {n} 节", $"背高 {F(2 * k * (R + r))}  腹高 {F(2 * k * (R - r))}  接缝在背上，端节直段 {F(straight)}"); return s;
        }

        /// <summary>同心圆锥台：扇形。</summary>
        public static Sketch Cone(double D1, double D2, double h, double t)
        {
            double a = (D1 - t) / 2, b = (D2 - t) / 2; if (a < b) (a, b) = (b, a); if (b < 0 || h <= 0) throw new ToolMsg("尺寸要大于 0。"); if (a - b < 1e-6) throw new ToolMsg("两头一样大，是直管，不用展开成扇形。"); double sl = Math.Sqrt((a - b) * (a - b) + h * h), L = sl * a / (a - b), l = L - sl, an = 360 * a / L; var s = new Sketch(); s.On("THL-展开", 7); double a0 = 90 - an / 2, a1 = 90 + an / 2; if (an >= 360) throw new ToolMsg("锥太平，展开超过一整圈。"); Pt P(double r, double g) => new Pt(r * Math.Cos(g / R2D), r * Math.Sin(g / R2D)); s.Arc(0, 0, L, a0, a1); if (l > 1e-6) s.Arc(0, 0, l, a0, a1); s.Line(P(l, a0), P(L, a0)); s.Line(P(l, a1), P(L, a1)); s.On("THL-中心线", 1, "CENTER"); s.Line(0, l * 0.9, 0, L * 1.03); Note(s, $"圆锥台 大口 {F(Math.Max(D1, D2))} 小口 {F(Math.Min(D1, D2))} 高 {F(h)} 板厚 {F(t)}", $"外弧半径 {F(L)}  内弧半径 {F(l)}  圆心角 {F(an)}°  外弧弦长 {F(2 * L * Math.Sin(Math.Min(an, 180) / 2 / R2D))}"); return s;
        }

        /// <summary>方圆头：下方口 a×b，上圆口 d，高 h，圆心相对方口中心偏 ex、ey。接缝在前边正中。</summary>
        public static Sketch SquareRound(double a, double b, double d, double h, double ex, double ey, double t, int q)
        {
            a -= t; b -= t; d -= t; if (a <= 0 || b <= 0 || d <= 0 || h <= 0) throw new ToolMsg("尺寸要大于 0，而且要大于板厚。"); q = Math.Max(3, q); var up = new List<Pt3>(); var lo = new List<Pt3>(); Pt3 C(double g) => V(ex + d / 2 * Math.Cos(g), ey + d / 2 * Math.Sin(g), h); var cor = new[] { V(a / 2, -b / 2, 0), V(a / 2, b / 2, 0), V(-a / 2, b / 2, 0), V(-a / 2, -b / 2, 0) }; void Add(Pt3 u, Pt3 v) { up.Add(u); lo.Add(v); } Add(C(-Math.PI / 2), V(0, -b / 2, 0)); for (int k = 0; k < 4; k++) for (int i = 0; i <= q; i++) Add(C(-Math.PI / 2 + (k + (double)i / q) * Math.PI / 2), cor[k]); Add(C(-Math.PI / 2), V(0, -b / 2, 0)); var (A, B) = Develop(up, lo); return Strip(A, B, $"方圆头 方口 {F(a + t)}×{F(b + t)} 圆口 {F(d + t)} 高 {F(h)} 偏心 {F(ex)},{F(ey)} 板厚 {F(t)}", $"圆口展开长 {F(Path(A))}（理论 {F(Math.PI * d)}）  方口展开长 {F(Path(B))}", 1);
        }
        /// <summary>斜圆锥、偏心异径管：两个圆口平行，中心偏 ex。</summary>
        public static Sketch Offset(double D1, double D2, double h, double ex, double t, int div)
        {
            double a = (D1 - t) / 2, b = (D2 - t) / 2; if (a <= 0 || b <= 0 || h <= 0) throw new ToolMsg("尺寸要大于 0。"); var up = new List<Pt3>(); var lo = new List<Pt3>(); for (int i = 0; i <= div; i++) { double g = Math.PI + 2 * Math.PI * i / div; lo.Add(V(a * Math.Cos(g), a * Math.Sin(g), 0)); up.Add(V(ex + b * Math.Cos(g), b * Math.Sin(g), h)); } var (A, B) = Develop(up, lo); return Strip(A, B, $"偏心异径管 下口 {F(D1)} 上口 {F(D2)} 高 {F(h)} 偏心 {F(ex)} 板厚 {F(t)}", $"下口展开长 {F(Path(B))}（理论 {F(2 * Math.PI * a)}）  上口展开长 {F(Path(A))}", Math.Max(1, div / 24));
        }
        public static double Path(IList<Pt> p) => Enumerable.Range(1, p.Count - 1).Sum(i => p[i - 1].To(p[i]));
        static Sketch Strip(List<Pt> A, List<Pt> B, string t1, string t2, int every) { var s = new Sketch(); s.On("THL-展开", 7); s.Poly(Uniq(B.Concat(Enumerable.Reverse(A))), true); Lines(s, A, B, every); Note(s, t1, t2); return s; }
        static IEnumerable<Pt> Uniq(IEnumerable<Pt> p) { Pt? l = null; foreach (var q in p) { if (l is Pt o && o.To(q) < 1e-7) continue; l = q; yield return q; } }

        /// <summary>支管插主管（中心相交，夹角 deg）：支管展开加主管开孔。</summary>
        public static Sketch Tee(double D, double d, double deg, double t, double tb, double len, int div)
        {
            double R = D / 2, r = (d - tb) / 2, a = deg / R2D; if (r <= 0 || d > D + 1e-9) throw new ToolMsg("支管不能比主管粗。"); if (deg < 30 || deg > 90) throw new ToolMsg("夹角要在 30° 到 90°。"); double sn = Math.Sin(a), cs = Math.Cos(a), W = 2 * Math.PI * r;
            // 支管轴线上一点 s（离主管中心线交点的距离）；母线 θ：侧向 y=r·sinθ，沿主管方向偏 r·cosθ
            double S(double g) { double y = r * Math.Sin(g), z = Math.Sqrt(Math.Max(0, R * R - y * y)); return (z + r * Math.Cos(g) * cs) / sn; }
            double top = Enumerable.Range(0, 361).Max(i => S(i / R2D)); if (len < top) throw new ToolMsg($"支管长（到主管中心）至少 {F(top)}。"); var e = Enumerable.Range(0, div + 1).Select(i => new Pt(W * i / div, len - S(2 * Math.PI * i / div))).ToList(); var s = new Sketch(); s.On("THL-展开", 7); s.Poly(new[] { new Pt(0, 0) }.Concat(e.Select(p => new Pt(p.X, -p.Y))).Concat(new[] { new Pt(W, 0) }), true); Lines(s, e.Select(p => new Pt(p.X, -p.Y)).ToList(), e.Select(p => new Pt(p.X, 0)).ToList(), 1); double ri = d / 2, ox = W + D; var hole = Enumerable.Range(0, 72).Select(i => { double g = i * Math.PI / 36, y = ri * Math.Sin(g), z = Math.Sqrt(Math.Max(0, R * R - y * y)), l = (z + ri * Math.Cos(g) * cs) / sn, x = l * cs + ri * Math.Cos(g) * sn; return new Pt(x, (R - t / 2) * Math.Asin(Math.Max(-1, Math.Min(1, y / R)))); }).ToList(); double mx = hole.Min(p => p.X), Mx = hole.Max(p => p.X), My = hole.Max(p => p.Y); s.On("THL-展开", 7); s.Poly(hole.Select(p => new Pt(ox + p.X - mx, p.Y - My))  , true); s.On("THL-中心线", 1, "CENTER"); s.Line(ox - d * 0.1, -My, ox + Mx - mx + d * 0.1, -My); double h = Math.Max(W, len) / 45; s.On("THL-标注", 3); s.Dim(new Pt(0, 0), new Pt(W, 0), h * 3, h); s.Text("支管展开（接缝在短边）", W / 2, h * 6, h, 1); s.Text($"主管开孔 {F(Mx - mx)}×{F(2 * My)}（弧长）", ox + (Mx - mx) / 2, h * 2, h, 1); Note(s, $"三通 主管 {F(D)}×{F(t)} 支管 {F(d)}×{F(tb)} 夹角 {F(deg)}°", $"支管长量到主管中心 {F(len)}，插到主管外壁"); return s;
        }

        /// <summary>斜截圆管：一头平，一头斜切 deg（和管子横截面的夹角）。</summary>
        public static Sketch Miter(double od, double t, double len, double deg, int div)
        {
            double r = (od - t) / 2, W = 2 * Math.PI * r, k = Math.Tan(deg / R2D); if (r <= 0) throw new ToolMsg("壁厚太大。"); if (len <= r * k) throw new ToolMsg("管子太短，斜面切到头了。"); var e = Enumerable.Range(0, div + 1).Select(i => new Pt(W * i / div, len + r * k * Math.Cos(2 * Math.PI * i / div))).ToList(); var s = new Sketch(); s.On("THL-展开", 7); s.Poly(new[] { new Pt(0, 0) }.Concat(e).Concat(new[] { new Pt(W, 0) }), true); Lines(s, e, e.Select(p => new Pt(p.X, 0)).ToList(), 1); double h = W / 45; s.On("THL-标注", 3); s.Dim(new Pt(0, 0), new Pt(W, 0), -h * 3, h); s.Dim(new Pt(0, 0), e[0], h * 3, h); Note(s, "", "", $"斜截圆管 外径 {F(od)} 壁厚 {F(t)} 中心长 {F(len)} 斜切 {F(deg)}°"); return s;
        }

        /// <summary>螺旋叶片一个导程：近似成切了口的圆环。</summary>
        public static Sketch Screw(double D, double d, double P)
        {
            if (D <= d || d <= 0 || P <= 0) throw new ToolMsg("外径要大于内径，导程要大于 0。"); double L = Math.Sqrt(Math.PI * Math.PI * D * D + P * P), l = Math.Sqrt(Math.PI * Math.PI * d * d + P * P), b = (D - d) / 2, r = b * l / (L - l), R = r + b, an = 360 * L / (2 * Math.PI * R); var s = new Sketch(); s.On("THL-展开", 7); double a0 = 90 + (360 - an) / 2, a1 = a0 + an; s.Arc(0, 0, R, a0, a1); s.Arc(0, 0, r, a0, a1); foreach (var g in new[] { a0, a1 }) s.Line(r * Math.Cos(g / R2D), r * Math.Sin(g / R2D), R * Math.Cos(g / R2D), R * Math.Sin(g / R2D)); s.On("THL-中心线", 1, "CENTER"); s.Line(-R * 1.05, 0, R * 1.05, 0); s.Line(0, -R * 1.05, 0, R * 1.05); Note(s, $"螺旋叶片 外径 {F(D)} 内径 {F(d)} 导程 {F(P)}", $"下料外半径 {F(R)}  内半径 {F(r)}  缺口角 {F(360 - an)}°（近似展开，拉制时会变薄）"); return s;
        }

        /// <summary>折弯件：各段外尺寸 + 折弯角，按 K 因子算展开长。</summary>
        public static (double Len, List<double> Bends) Bend(IList<double> seg, IList<double> ang, double t, double ri, double k) { if (seg.Count != ang.Count + 1) throw new ToolMsg("折弯角的个数要比边数少 1 个。"); double x = 0, tot = 0; var b = new List<double>(); for (int i = 0; i < seg.Count; i++) { double cut(int j) => j < 0 || j >= ang.Count ? 0 : (ri + t) * Math.Tan(ang[j] / 2 / R2D); double flat = seg[i] - cut(i - 1) - cut(i); if (flat <= 0) throw new ToolMsg($"第 {i + 1} 段太短，不够折弯。"); x += flat; tot += flat; if (i < ang.Count) { double arc = ang[i] / R2D * (ri + k * t); b.Add(x + arc / 2); x += arc; tot += arc; } } return (tot, b); }
        public static Sketch DrawBend(IList<double> seg, IList<double> ang, double t, double ri, double k, double w)
        {
            var (L, bs) = Bend(seg, ang, t, ri, k); var s = new Sketch(); s.On("THL-展开", 7); s.Rect(0, 0, L, w); s.On("THL-折弯线", 1, "CENTER"); foreach (var b in bs) s.Line(b, 0, b, w); double h = Math.Max(L, w) / 45, p = 0; s.On("THL-标注", 3); foreach (var b in bs.Concat(new[] { L })) { s.Dim(new Pt(p, 0), new Pt(b, 0), -h * 3, h); p = b; } s.Dim(new Pt(0, 0), new Pt(L, 0), -h * 6, h); s.Dim(new Pt(0, 0), new Pt(0, w), h * 3, h); double x = 0, y = w + h * 8, a = 0; var q = new List<Pt> { new Pt(0, 0) }; for (int i = 0; i < seg.Count; i++) { x += seg[i] * Math.Cos(a); if (i == 0) y = 0; y += seg[i] * Math.Sin(a); q.Add(new Pt(x, y)); if (i < ang.Count) a += ang[i] / R2D; } double my = q.Min(z => z.Y), mx = q.Min(z => z.X); s.On("THL-展开", 7); s.Poly(q.Select(z => new Pt(z.X - mx, z.Y - my + w + h * 3)), false, t); Note(s, "", "", "", $"板厚 {F(t)} 内圆角 {F(ri)} K={F(k)}  展开 {F(L)}×{F(w)}"); return s;
        }
    }
}
