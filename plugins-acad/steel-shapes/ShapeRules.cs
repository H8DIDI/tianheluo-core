// 天河落 · 型钢与机械零件：截面、螺栓、法兰、齿轮、弹簧、轴的画法和尺寸。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad.SteelShapes
{
    /// <summary>截面特性：面积 mm²，惯性矩 mm⁴，模量 mm³，回转半径 mm，重量 kg/m。</summary>
    public sealed class Props { public double A, Ix, Iy, Cx, Cy, Wx, Wy, Rx, Ry, Kg; }

    public static class ShapeRules
    {
        public static readonly string[] Kinds = { "H 型钢、工字形", "槽形（平行翼缘）", "角钢", "T 形", "方管、矩形管", "圆管", "圆钢", "扁钢、钢板" };
        /// <summary>常用热轧 H 型钢（GB/T 11263 系列里的常用规格）：高、宽、腹板、翼缘。</summary>
        public static readonly double[][] H = { new[]{100,100,6,8.0}, new[]{125,125,6.5,9}, new[]{150,75,5,7.0}, new[]{150,150,7,10.0}, new[]{175,175,7.5,11}, new[]{200,100,5.5,8}, new[]{200,200,8,12.0}, new[]{250,125,6,9.0}, new[]{250,250,9,14.0}, new[]{300,150,6.5,9}, new[]{300,300,10,15.0}, new[]{350,175,7,11.0}, new[]{350,350,12,19.0}, new[]{400,200,8,13.0}, new[]{400,400,13,21.0}, new[]{450,200,9,14.0}, new[]{500,200,10,16.0}, new[]{600,200,11,17.0}, new[]{700,300,13,24.0}, new[]{800,300,14,26.0}, new[]{900,300,16,28.0} };

        /// <summary>截面外框和洞。k 种类，h 高，b 宽，t1 腹板或壁厚，t2 翼缘厚，r 内圆角。中心线放在 x=0，底在 y=0。</summary>
        public static List<List<Pt>> Section(int k, double h, double b, double t1, double t2, double r)
        {
            void Need(bool ok, string m) { if (!ok) throw new ToolMsg(m); } Need(h > 0 && b > 0 && t1 > 0, "尺寸要大于 0。"); double Q = Math.Tan(Math.PI / 8); r = Math.Max(0, r); List<Pt> P(params double[] v) { var l = new List<Pt>(); for (int i = 0; i < v.Length; i += 3) l.Add(new Pt(v[i], v[i + 1], v[i + 2])); return l; }
            switch (k)
            {
                case 0: Need(h > 2 * t2 && b > t1 && t2 > 0, "翼缘太厚或腹板太厚。"); r = Math.Min(r, Math.Min((b - t1) / 2, h / 2 - t2)); { double w = t1 / 2, B = b / 2, y0 = t2, y1 = h - t2; return One(P(-B, 0, 0, B, 0, 0, B, y0, 0, w + r, y0, r > 0 ? -Q : 0, w, y0 + r, 0, w, y1 - r, r > 0 ? -Q : 0, w + r, y1, 0, B, y1, 0, B, h, 0, -B, h, 0, -B, y1, 0, -w - r, y1, r > 0 ? -Q : 0, -w, y1 - r, 0, -w, y0 + r, r > 0 ? -Q : 0, -w - r, y0, 0, -B, y0, 0)); }
                case 1: Need(h > 2 * t2 && b > t1 && t2 > 0, "翼缘太厚或腹板太厚。"); r = Math.Min(r, Math.Min(b - t1, h / 2 - t2)); return One(P(0, 0, 0, b, 0, 0, b, t2, 0, t1 + r, t2, r > 0 ? -Q : 0, t1, t2 + r, 0, t1, h - t2 - r, r > 0 ? -Q : 0, t1 + r, h - t2, 0, b, h - t2, 0, b, h, 0, 0, h, 0));
                case 2: Need(h > t1 && b > t1, "肢厚比肢宽还大。"); r = Math.Min(r, Math.Min(b, h) - t1); return One(P(0, 0, 0, b, 0, 0, b, t1, 0, t1 + r, t1, r > 0 ? -Q : 0, t1, t1 + r, 0, t1, h, 0, 0, h, 0));
                case 3: Need(h > t2 && b > t1 && t2 > 0, "翼缘太厚或腹板太厚。"); { double w = t1 / 2, B = b / 2, y = h - t2; r = Math.Min(r, Math.Min(B - w, y)); return One(P(-w, 0, 0, w, 0, 0, w, y - r, r > 0 ? -Q : 0, w + r, y, 0, B, y, 0, B, h, 0, -B, h, 0, -B, y, 0, -w - r, y, r > 0 ? -Q : 0, -w, y - r, 0)); }
                case 4: Need(h > 2 * t1 && b > 2 * t1, "壁太厚。"); { r = Math.Min(r, Math.Min(h, b) / 2 - t1); List<Pt> Rr(double x, double y, double w, double g, double c) => c <= 0 ? P(x, y, 0, x + w, y, 0, x + w, y + g, 0, x, y + g, 0) : P(x + c, y, 0, x + w - c, y, Q, x + w, y + c, 0, x + w, y + g - c, Q, x + w - c, y + g, 0, x + c, y + g, Q, x, y + g - c, 0, x, y + c, Q); return new List<List<Pt>> { Rr(-b / 2, 0, b, h, r > 0 ? r + t1 : 0), Rr(-b / 2 + t1, t1, b - 2 * t1, h - 2 * t1, r) }; }
                case 5: Need(h > 2 * t1, "壁太厚。"); return new List<List<Pt>> { Ring(h / 2, h / 2), Ring(h / 2, h / 2 - t1) }; case 6: return One(Ring(h / 2, h / 2)); default: return One(P(-b / 2, 0, 0, b / 2, 0, 0, b / 2, h, 0, -b / 2, h, 0));
            }
        }
        static List<List<Pt>> One(List<Pt> p) => new List<List<Pt>> { p }; static List<Pt> Ring(double cy, double r) => new List<Pt> { new Pt(-r, cy, 1), new Pt(r, cy, 1) };

        /// <summary>截面特性：外框减洞，弧先折线化（圆分得很细）再按多边形积分。</summary>
        public static Props Calc(List<List<Pt>> l, double density = 7850)
        {
            double A = 0, Sx = 0, Sy = 0, Ixx = 0, Iyy = 0, x0 = 1e30, x1 = -1e30, y0 = 1e30, y1 = -1e30; for (int i = 0; i < l.Count; i++) { var p = Fine(l[i]); double a = 0, sx = 0, sy = 0, xx = 0, yy = 0; for (int k = 0; k < p.Count; k++) { Pt u = p[k], v = p[(k + 1) % p.Count]; double c = u.X * v.Y - v.X * u.Y; a += c / 2; sy += (u.X + v.X) * c / 6; sx += (u.Y + v.Y) * c / 6; xx += (u.Y * u.Y + u.Y * v.Y + v.Y * v.Y) * c / 12; yy += (u.X * u.X + u.X * v.X + v.X * v.X) * c / 12; x0 = Math.Min(x0, u.X); x1 = Math.Max(x1, u.X); y0 = Math.Min(y0, u.Y); y1 = Math.Max(y1, u.Y); } double s = (a < 0 ? -1 : 1) * (i == 0 ? 1 : -1); A += s * a; Sx += s * sx; Sy += s * sy; Ixx += s * xx; Iyy += s * yy; }
            double cx = Sy / A, cy = Sx / A, ix = Ixx - A * cy * cy, iy = Iyy - A * cx * cx; return new Props { A = A, Cx = cx, Cy = cy, Ix = ix, Iy = iy, Wx = ix / Math.Max(y1 - cy, cy - y0), Wy = iy / Math.Max(x1 - cx, cx - x0), Rx = Math.Sqrt(ix / A), Ry = Math.Sqrt(iy / A), Kg = A * 1e-6 * density };
        }
        static List<Pt> Fine(List<Pt> p) { var r = new List<Pt>(); for (int k = 0; k < p.Count; k++) { Pt a = p[k], b = p[(k + 1) % p.Count]; r.Add(new Pt(a.X, a.Y)); if (Math.Abs(a.B) < 1e-12) continue; double t = 4 * Math.Atan(a.B), c = a.To(b), rad = c / 2 / Math.Sin(t / 2), h = rad * Math.Cos(t / 2); var u = (b - a) * (1 / c); var o = (a + b) * 0.5 + new Pt(-u.Y, u.X) * h; double s = Math.Atan2(a.Y - o.Y, a.X - o.X); int m = 180; for (int j = 1; j < m; j++) r.Add(new Pt(o.X + Math.Abs(rad) * Math.Cos(s + t * j / m), o.Y + Math.Abs(rad) * Math.Sin(s + t * j / m))); } return r; }

        public static Sketch DrawSection(int k, double h, double b, double t1, double t2, double r, double len, bool dim, bool table)
        {
            var l = Section(k, h, b, t1, t2, r); var s = new Sketch(); s.On("THL-型钢", 7); foreach (var p in l) s.Poly(p, true); var bx = s.Box(); double w = bx[2] - bx[0], g = bx[3] - bx[1], z = Math.Max(w, g), th = Math.Max(z, len * 0.6) / 18; s.On("THL-中心线", 1, "CENTER"); s.Line((bx[0] + bx[2]) / 2, bx[1] - z * 0.06, (bx[0] + bx[2]) / 2, bx[3] + z * 0.06); if (dim) { s.On("THL-标注", 3); s.Dim(new Pt(bx[0], bx[1]), new Pt(bx[2], bx[1]), -z * 0.18, th); s.Dim(new Pt(bx[0], bx[3]), new Pt(bx[0], bx[1]), -z * 0.18, th); }
            double x = bx[2] + z * 0.35; if (len > 0) { s.On("THL-型钢", 7); s.Rect(x, bx[1], len, g); s.On("THL-型钢不可见", 8, "HIDDEN"); if (k == 0 || k == 1) foreach (var y in new[] { t2, h - t2 }) s.Line(x, y, x + len, y).Color = 7; else if (k == 2) s.Line(x, t1, x + len, t1); else if (k == 3) s.Line(x, h - t2, x + len, h - t2); else if (k == 4 || k == 5) foreach (var y in new[] { t1, h - t1 }) s.Line(x, y, x + len, y); if (dim) { s.On("THL-标注", 3); s.Dim(new Pt(x, bx[1]), new Pt(x + len, bx[1]), -z * 0.18, th); } }
            if (table) { var q = Calc(l); string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); s.On("THL-标注", 3); s.Table(new List<string[]> { new[] { "面积 cm²", "重量 kg/m", "Ix cm⁴", "Wx cm³", "ix cm", "Iy cm⁴", "Wy cm³", "iy cm" }, new[] { F(q.A / 100), F(q.Kg), F(q.Ix / 1e4), F(q.Wx / 1e3), F(q.Rx / 10), F(q.Iy / 1e4), F(q.Wy / 1e3), F(q.Ry / 10) } }, bx[0], bx[1] - z * 0.18 - th * 2.5, th); } return s;
        }

        // ---------------------------------------------------------------- 螺栓。尺寸：GB/T 5782、GB/T 6170、GB/T 97.1 常用规格：d, 螺距, 对边 s, 头高 k, 螺母高 m, 垫圈外径, 垫圈厚
        public static readonly double[][] Bolt = { new[]{6,1,10,4,5.2,12,1.6}, new[]{8,1.25,13,5.3,6.8,16,1.6}, new[]{10,1.5,16,6.4,8.4,20,2}, new[]{12,1.75,18,7.5,10.8,24,2.5}, new[]{16,2,24,10,14.8,30,3}, new[]{20,2.5,30,12.5,18,37,3}, new[]{24,3,36,15,21.5,44,4}, new[]{30,3.5,46,18.7,25.6,56,4}, new[]{36,4,55,22.5,31,66,5} };
        /// <summary>螺栓、垫圈、螺母连接的侧视和端视。grip 是被夹的总厚。</summary>
        public static Sketch DrawBolt(double[] z, double grip, double len, bool nut)
        {
            double d = z[0], s = z[2], k = z[3], m = z[4], dw = z[5], tw = z[6], e = s / Math.Cos(Math.PI / 6); double need = grip + (nut ? 2 * tw + m + 2 * z[1] : tw); if (len <= 0) len = Math.Ceiling(need / 5) * 5; if (nut && len < need) throw new ToolMsg($"螺栓太短：夹 {grip:0.#} mm 至少要 {need:0.#} mm。"); var t = new Sketch(); t.On("THL-零件", 7); void Hex(double x, double w, bool left) { t.Rect(x, -e / 2, w, e); foreach (var y in new[] { -e / 4, e / 4 }) t.Line(x, y, x + w, y); } Hex(-k, k, true); double x1 = 0; t.Rect(x1, -dw / 2, tw, dw); t.Rect(0, -d / 2, len, d); double th = Math.Min(len, 2 * d + (len > 125 ? 12 : 6)); t.On("THL-细线", 8); foreach (var y in new[] { -0.425 * d, 0.425 * d }) t.Line(len - th, y, len, y); t.Line(len - th, -d / 2, len - th, d / 2); t.On("THL-零件", 7); if (nut) { double x2 = tw + grip; t.Rect(x2, -dw / 2, tw, dw); Hex(x2 + tw, m, false); t.On("THL-被连接件", 5); foreach (var y in new[] { -1, 1 }) { t.Line(tw, y * d * 0.55, tw, y * dw); t.Line(tw + grip, y * d * 0.55, tw + grip, y * dw); t.Line(tw, y * d * 0.55, tw + grip, y * d * 0.55); } }
            t.On("THL-中心线", 1, "CENTER"); t.Line(-k - d / 2, 0, len + d / 2, 0); double cx = -k - dw * 1.4; t.On("THL-零件", 7); t.Poly(Enumerable.Range(0, 6).Select(i => new Pt(cx + e / 2 * Math.Sin(i * Math.PI / 3), e / 2 * Math.Cos(i * Math.PI / 3))), true); t.Circle(cx, 0, dw / 2); t.On("THL-中心线", 1, "CENTER"); t.Line(cx - dw * 0.7, 0, cx + dw * 0.7, 0); t.Line(cx, -dw * 0.7, cx, dw * 0.7); t.On("THL-标注", 3); t.Text($"M{d:0}×{len:0}" + (nut ? $"  夹紧厚度 {grip:0.#}" : ""), 0, -dw - d, Math.Max(2.5, d / 4)); return t;
        }

        /// <summary>法兰：外径、螺栓孔中心圆、孔数、孔径、厚、内孔。跨中布孔（两孔对称于垂直中线）。</summary>
        public static Sketch DrawFlange(double D, double K, int n, double L, double C, double bore, double neck, bool dim)
        {
            if (!(D > K + L && K > bore + L && n >= 2 && C > 0)) throw new ToolMsg("尺寸不合理：要 外径 > 孔中心圆 + 孔径，孔中心圆 > 内孔 + 孔径。"); if (Math.Sin(Math.PI / n) * K <= L) throw new ToolMsg("螺栓孔太多，挨到一起了。"); var s = new Sketch(); s.On("THL-零件", 7); s.Circle(0, 0, D / 2); s.Circle(0, 0, bore / 2); for (int i = 0; i < n; i++) { double a = Math.PI / 2 + (i + 0.5) * 2 * Math.PI / n; s.Circle(K / 2 * Math.Cos(a), K / 2 * Math.Sin(a), L / 2); } s.On("THL-中心线", 1, "CENTER"); s.Circle(0, 0, K / 2); s.Line(-D * 0.56, 0, D * 0.56, 0); s.Line(0, -D * 0.56, 0, D * 0.56); double x = D * 0.85; double hy = K / 2 * Math.Cos(Math.PI / n);
            s.On("THL-零件", 7); foreach (var q in new[] { 1, -1 }) { s.Poly(new[] { new Pt(x, q * bore / 2), new Pt(x, q * D / 2), new Pt(x + C, q * D / 2), new Pt(x + C, q * bore / 2) }, true); foreach (var o in new[] { -L / 2, L / 2 }) s.Line(x, q * hy + o, x + C, q * hy + o); if (neck > 0) { double w = Math.Min(neck * 0.2, (hy - L / 2 - bore / 2) * 0.9); s.Poly(new[] { new Pt(x + C, q * (bore / 2 + w * 1.6 > hy - L / 2 ? bore / 2 + w : bore / 2 + w * 1.6)), new Pt(x + C + neck, q * (bore / 2 + w * 0.8)), new Pt(x + C + neck, q * bore / 2), new Pt(x + C, q * bore / 2) }); } } foreach (var u in new[] { x, x + C + Math.Max(0, neck) }) s.Line(u, -bore / 2, u, bore / 2); s.On("THL-中心线", 1, "CENTER"); s.Line(x - C, 0, x + C * 2 + Math.Max(0, neck), 0); foreach (var q in new[] { hy, -hy }) s.Line(x - C * 0.4, q, x + C * 1.4, q); if (dim) { double h = D / 30; s.On("THL-标注", 3); s.Dim(new Pt(x + C + neck, -D / 2), new Pt(x + C + neck, D / 2), -D * 0.14, h, "%%c" + D.ToString("0.##")); s.Dim(new Pt(x + C + neck, -hy), new Pt(x + C + neck, hy), -D * 0.07, h, (n % 2 == 0 ? "" : "≈") + "孔距 " + (2 * hy).ToString("0.#")); s.Dim(new Pt(x, D / 2), new Pt(x + C, D / 2), D * 0.06, h); s.Text($"{n}-%%c{L:0.##} 均布，中心圆 %%c{K:0.##}，内孔 %%c{bore:0.##}", 0, -D * 0.64, h, 1); } return s;
        }

        /// <summary>渐开线直齿外齿轮轮廓：齿顶高系数 1，顶隙 0.25，不带刀具根切修正。</summary>
        public static List<Pt> Gear(double m, int z, double pressure, double shift = 0)
        {
            if (z < 6 || m <= 0) throw new ToolMsg("齿数至少 6，模数要大于 0。"); double al = pressure * Math.PI / 180, r = m * z / 2, rb = r * Math.Cos(al), ra = r + m * (1 + shift), rf = r - m * (1.25 - shift); double Inv(double a) => Math.Tan(a) - a; double half = Math.PI / 2 / z + 2 * shift * Math.Tan(al) / z; double At(double q) => half + Inv(al) - Inv(Math.Acos(Math.Min(1, rb / q))); if (At(ra) <= 0.002) throw new ToolMsg("齿顶变尖了，把变位系数或齿数改一下。"); double r0 = Math.Max(rb, rf); var one = new List<(double R, double A)>(); if (rf < rb) one.Add((rf, At(r0))); for (int i = 0; i <= 10; i++) { double t = i / 10.0, q = r0 + (ra - r0) * t; one.Add((q, At(q))); } var p = new List<Pt>(); for (int k = 0; k < z; k++) { double c = 2 * Math.PI * k / z; foreach (var (R, A) in one) p.Add(new Pt(R * Math.Cos(c - A), R * Math.Sin(c - A))); var top = p[p.Count - 1]; top.B = Math.Tan(At(ra) * 2 / 4); p[p.Count - 1] = top; for (int i = one.Count - 1; i >= 0; i--) p.Add(new Pt(one[i].R * Math.Cos(c + one[i].A), one[i].R * Math.Sin(c + one[i].A))); double gap = 2 * Math.PI / z - 2 * one[0].A; var e = p[p.Count - 1]; e.B = Math.Tan(gap / 4); p[p.Count - 1] = e; } return p;
        }
        public static Sketch DrawGear(double m, int z, double a, double x, double bore, double key)
        {
            var s = new Sketch(); s.On("THL-零件", 7); s.Poly(Gear(m, z, a, x), true); if (bore > 0) { if (bore >= m * (z - 2.6)) throw new ToolMsg("轴孔太大。"); if (key > 0 && key < bore) { double w = key / 2, y = Math.Sqrt(bore * bore / 4 - w * w), t = bore / 2 + key * 0.45, an = 2 * Math.PI - 2 * Math.Asin(w / (bore / 2)); s.Poly(new[] { new Pt(w, y), new Pt(w, t), new Pt(-w, t), new Pt(-w, y, Math.Tan(an / 4)) }, true); } else s.Circle(0, 0, bore / 2); } s.On("THL-中心线", 1, "CENTER"); s.Circle(0, 0, m * z / 2); double ra = m * (z / 2.0 + 1.5 + x); s.Line(-ra, 0, ra, 0); s.Line(0, -ra, 0, ra); s.On("THL-标注", 3); double h = m * z / 24; s.Table(new List<string[]> { new[] { "模数", F(m) }, new[] { "齿数", z.ToString() }, new[] { "压力角", F(a) + "°" }, new[] { "变位系数", F(x) }, new[] { "分度圆", F(m * z) }, new[] { "齿顶圆", F(m * (z + 2 + 2 * x)) }, new[] { "齿根圆", F(m * (z - 2.5 + 2 * x)) } }, ra * 1.15, ra, h); return s;
        }
        static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>圆柱螺旋压缩弹簧，外形画法。d 丝径，D 中径，n 有效圈，H 自由高。两端各并紧磨平一圈。</summary>
        public static Sketch DrawSpring(double d, double D, double n, double H)
        {
            double solid = (n + 1.5) * d; if (D <= d * 2 || H <= solid + n * 0.05 * d) throw new ToolMsg($"尺寸不合理：中径要大于丝径 2 倍，自由高要大于并紧高 {solid:0.#}。"); double t = (H - 1.5 * d) / n; var s = new Sketch(); s.On("THL-零件", 7); double x = D / 2, y = d / 2; var R = new List<double> { y }; var L = new List<double> { y }; for (double q = 0; q <= n + 1e-9; q += 1) R.Add(1.5 * d + q * t); for (double q = 0.5; q < n; q += 1) L.Add(1.5 * d + q * t); R = R.Where(v => v <= H - 1.5 * d).ToList(); L = L.Where(v => v <= H - 1.5 * d).ToList(); R.Add(H - y); L.Add(H - y); foreach (var v in R) s.Circle(x, v, d / 2); foreach (var v in L) s.Circle(-x, v, d / 2); for (int i = 1; i < R.Count && i < L.Count; i++) { void Tan(double x0, double y0, double x1, double y1) { double dx = x1 - x0, dy = y1 - y0, l = Math.Sqrt(dx * dx + dy * dy), nx = -dy / l * d / 2, ny = dx / l * d / 2; s.Line(x0 + nx, y0 + ny, x1 + nx, y1 + ny); s.Line(x0 - nx, y0 - ny, x1 - nx, y1 - ny); } Tan(x, R[i], -x, L[i]); } s.On("THL-中心线", 1, "CENTER"); s.Line(0, -d, 0, H + d); s.On("THL-标注", 3); double h = Math.Max(D, H) / 24; s.Dim(new Pt(-x, 0), new Pt(-x, H), D * 0.4, h); s.Dim(new Pt(-x, 0), new Pt(x, 0), -D * 0.25, h, "中径 " + F(D)); double len = Math.PI * D * (n + 2) / Math.Cos(Math.Atan(t / Math.PI / D)); s.Text($"丝径 {F(d)}  有效圈 {F(n)}  节距 {F(t)}  展开长约 {len:0}", 0, -D * 0.25 - 4 * h, h, 1); return s;
        }

        /// <summary>阶梯轴：每段 直径,长度。两端倒角 c，键槽写第三列 b×长。</summary>
        public static Sketch DrawShaft(List<string[]> rows, double c)
        {
            if (rows.Count == 0) throw new ToolMsg("至少写一段：直径,长度。"); var s = new Sketch(); double x = 0; var seg = rows.Select((r, i) => (D: Vals.Num(r[0], $"第 {i + 1} 段直径"), L: Vals.Num(r.Length > 1 ? r[1] : "", $"第 {i + 1} 段长度"), K: r.Length > 2 ? r[2] : "")).ToList(); if (seg.Any(q => q.D <= 0 || q.L <= 0)) throw new ToolMsg("直径和长度要大于 0。"); double mx = seg.Max(q => q.D), h = Math.Max(mx, seg.Sum(q => q.L) / 6) / 14; for (int i = 0; i < seg.Count; i++)
            {
                var (D, L, K) = seg[i]; double r = D / 2, a = i == 0 ? Math.Min(c, L / 3) : 0, b = i == seg.Count - 1 ? Math.Min(c, L / 3) : 0; s.On("THL-零件", 7); s.Poly(new[] { new Pt(x, -r + a), new Pt(x + a, -r), new Pt(x + L - b, -r), new Pt(x + L, -r + b), new Pt(x + L, r - b), new Pt(x + L - b, r), new Pt(x + a, r), new Pt(x, r - a) }, true); if (a > 0) s.Line(x + a, -r, x + a, r); if (b > 0) s.Line(x + L - b, -r, x + L - b, r); var k = K.Split('×', 'x', 'X', '*'); if (k.Length == 2) { double kb = Vals.Num(k[0], "键槽宽"), kl = Vals.Num(k[1], "键槽长"); if (kb >= D || kl > L || kl < kb) throw new ToolMsg($"第 {i + 1} 段键槽放不下。"); double x0 = x + (L - kl) / 2 + kb / 2, x1 = x + (L + kl) / 2 - kb / 2; s.Poly(new[] { new Pt(x0, -kb / 2), new Pt(x1, -kb / 2, 1), new Pt(x1, kb / 2), new Pt(x0, kb / 2, 1) }, true); }
                s.On("THL-标注", 3); s.Dim(new Pt(x, -mx / 2), new Pt(x + L, -mx / 2), -h * 3, h); s.Text("%%c" + F(D), x + L / 2, mx / 2 + h, h, 1); x += L;
            } s.Dim(new Pt(0, -mx / 2), new Pt(x, -mx / 2), -h * 6, h); s.On("THL-中心线", 1, "CENTER"); s.Line(-h * 2, 0, x + h * 2, 0); return s;
        }
    }
}
