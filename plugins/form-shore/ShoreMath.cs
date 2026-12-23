using KaifaTools.Kit;

namespace KaifaTools.FormShore;

/// <summary>板下、梁下满堂支架：排布和手算验算（JGJ 162-2008、JGJ 130-2011，分项系数 1.3 / 1.5）。长度 mm。</summary>
internal static class ShoreMath
{
    internal sealed class Set { public double La = 900, Lb = 900, H = 1500, Arm = 200, Joist = 200, Dia = 48.3, Thick = 3.6, Edge = 250; }
    private static readonly double[] Phi10 = { 1, 0.974, 0.947, 0.918, 0.886, 0.852, 0.818, 0.775, 0.722, 0.661, 0.588, 0.516, 0.452, 0.396, 0.349, 0.308, 0.274, 0.243, 0.218, 0.197, 0.180, 0.164, 0.149, 0.138, 0.127, 0.117 };
    public static double Phi(double lam) { if (lam >= 250) return 7320 / (lam * lam); int i = (int)(lam / 10); double t = lam / 10 - i; return i + 1 >= Phi10.Length ? Phi10[i] : Phi10[i] * (1 - t) + Phi10[i + 1] * t; }

    /// <summary>一块区域下的支架。loops 外轮廓加洞；z0 支架底，z1 模板底面（木方、托梁占 200）。dir 是纵向。</summary>
    public static BarList Make(IList<IList<P2>> loops, double z0, double z1, Set s, P2 dir)
    {
        var L = new BarList(); double top = z1 - 200, r = s.Dia; if (top - z0 < 600) throw new KitException("净高太小，搭不下支架。"); P2 u = dir.Unit(), v = u.Left, o = Geo.Centroid(loops[0]); P2 Lc(P2 p) => new P2((p - o).Dot(u), (p - o).Dot(v)); P2 Wd(double x, double y) => o + u * x + v * y;
        var q = loops[0].Select(Lc).ToList(); double x0 = q.Min(p => p.X) + s.Edge, x1 = q.Max(p => p.X) - s.Edge, y0 = q.Min(p => p.Y) + s.Edge, y1 = q.Max(p => p.Y) - s.Edge; if (x1 < x0) x0 = x1 = (x0 + x1) / 2; if (y1 < y0) y0 = y1 = (y0 + y1) / 2; var xs = Geo.Divide(x0, x1, s.La); var ys = Geo.Divide(y0, y1, s.Lb); if (x1 - x0 < 1) xs = new[] { x0 }; if (y1 - y0 < 1) ys = new[] { y0 }; if ((long)xs.Length * ys.Length > 20000) throw new KitException("立杆太多，请分块搭。");
        var hs = new List<double> { z0 + 200 }; double span = top - s.Arm - 200 - z0; foreach (double z in Geo.Divide(0, Math.Max(1, span), s.H).Skip(1)) hs.Add(z0 + 200 + z); var on = new bool[xs.Length, ys.Length]; for (int i = 0; i < xs.Length; i++) for (int j = 0; j < ys.Length; j++) on[i, j] = Geo.Inside(Wd(xs[i], ys[j]), loops);
        for (int i = 0; i < xs.Length; i++) for (int j = 0; j < ys.Length; j++) if (on[i, j]) { P2 p = Wd(xs[i], ys[j]); L.Rod("立杆", V(p, z0), V(p, top), r); }
        void Run(int n, Func<int, bool> ok, Func<int, P2> at, string k, Action<P2, P2> add) { for (int i = 0; i < n;) { if (!ok(i)) { i++; continue; } int j = i; while (j + 1 < n && ok(j + 1) && Geo.Inside((at(j) + at(j + 1)) * 0.5, loops)) j++; if (j > i) add(at(i), at(j)); i = j + 1; } }
        for (int j = 0; j < ys.Length; j++) { int jj = j; Run(xs.Length, i => on[i, jj], i => Wd(xs[i], ys[jj]), "", (a, b) => { P2 e = (b - a).Unit() * 100; foreach (double z in hs) L.Rod("水平杆", V(a - e, z), V(b + e, z), r); L.Bar("托梁", V(a - e, top + 50), V(b + e, top + 50), 80, 100); }); }
        for (int i = 0; i < xs.Length; i++) { int ii = i; Run(ys.Length, j => on[ii, j], j => Wd(xs[ii], ys[j]), "", (a, b) => { P2 e = (b - a).Unit() * 100; foreach (double z in hs) L.Rod("水平杆", V(a - e, z + r), V(b + e, z + r), r); }); }
        // 外圈竖向剪刀撑
        void Brace(P2 a, P2 b) { double l = (b - a).Len; if (l < 1500) return; int k = Math.Max(1, (int)Math.Round(l / 5000)); P2 w = (b - a) * (1.0 / k); double hh = top - s.Arm - z0; for (int i = 0; i < k; i++) { P2 p = a + w * i; if (!Geo.Inside(p + w * 0.5, loops)) continue; double f = Math.Min(1, hh / w.Len); L.Rod("剪刀撑", V(p, z0), V(p + w * f, z0 + w.Len * f), r); L.Rod("剪刀撑", V(p + w, z0), V(p + w * (1 - f), z0 + w.Len * f), r); } }
        if (xs.Length > 1) { Brace(Wd(xs[0], ys[0]), Wd(xs[xs.Length - 1], ys[0])); if (ys.Length > 1) Brace(Wd(xs[0], ys[ys.Length - 1]), Wd(xs[xs.Length - 1], ys[ys.Length - 1])); } if (ys.Length > 1) { Brace(Wd(xs[0], ys[0]), Wd(xs[0], ys[ys.Length - 1])); if (xs.Length > 1) Brace(Wd(xs[xs.Length - 1], ys[0]), Wd(xs[xs.Length - 1], ys[ys.Length - 1])); }
        return L;
    }
    private static V3 V(P2 p, double z) => new V3(p.X, p.Y, z);

    /// <summary>验算。t 混凝土厚（梁取梁高），q 施工活荷载 kN/m²，ply 面板厚，jb jh 木方断面，height 支架高 m。</summary>
    public static List<(string Item, double Value, double Limit, string Unit)> Check(Set s, double t, double q, double ply, double jb, double jh, double height, double la, double lb)
    {
        double g = 25.1 * t / 1000 + 0.3, qd = 1.3 * g + 1.5 * q; var res = new List<(string, double, double, string)>();
        double b = 1000, W = b * ply * ply / 6, I = b * Math.Pow(ply, 3) / 12, l = s.Joist; res.Add(("面板弯曲应力", 0.1 * qd * l * l / W, 15, "N/mm²")); res.Add(("面板挠度", 0.677 * g * Math.Pow(l, 4) / (100 * 6000 * I), l / 400, "mm"));      // 三跨连续；kN/m² × 1 m = N/mm
        double q1 = qd * s.Joist / 1000, g1 = g * s.Joist / 1000; W = jb * jh * jh / 6; I = jb * Math.Pow(jh, 3) / 12; res.Add(("木方弯曲应力", 0.1 * q1 * lb * lb / W, 13, "N/mm²")); res.Add(("木方挠度", 0.677 * g1 * Math.Pow(lb, 4) / (100 * 9000 * I), lb / 400, "mm")); res.Add(("木方剪应力", 1.5 * 0.6 * q1 * lb / (jb * jh), 1.4, "N/mm²"));
        double di = s.Dia - 2 * s.Thick, A = Math.PI * (s.Dia * s.Dia - di * di) / 4, i = Math.Sqrt(s.Dia * s.Dia + di * di) / 4, self = height * (1 + 2 * 0.9 / 1.5) * A * 7.85e-3 * 9.81 / 1000, N = qd * la * lb / 1e6 + 1.3 * self, l0 = Math.Max(1.155 * s.H, s.H + 2 * s.Arm), lam = l0 / i;
        res.Add(("立杆长细比", lam, 150, "")); res.Add(("立杆稳定应力", N * 1000 / (Phi(lam) * A), 205, "N/mm²")); res.Add(("立杆轴力", N, 1e9, "kN")); return res;
    }
}
