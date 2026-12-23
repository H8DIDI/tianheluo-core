using KaifaTools.Kit;

namespace KaifaTools.Scaffold;

/// <summary>落地双排钢管脚手架：排布和手算验算。长度 mm，力 N。依据 JGJ 130-2011，分项系数按 GB 55023（恒 1.3、活 1.5）。</summary>
internal static class ScaffoldMath
{
    internal sealed class Set { public double La = 1500, Lb = 1050, H = 1800, In = 300, Height = 20000, Z0, Dia = 48.3, Thick = 3.6; public int TieStep = 2, TieSpan = 3, Boards = 2; public bool Closed = true, Brace = true; }
    public const double E = 206000;
    // JGJ 130-2011 表 A.0.6：Q235 轴心受压稳定系数，λ 每 10 一个
    private static readonly double[] Phi10 = { 1, 0.974, 0.947, 0.918, 0.886, 0.852, 0.818, 0.775, 0.722, 0.661, 0.588, 0.516, 0.452, 0.396, 0.349, 0.308, 0.274, 0.243, 0.218, 0.197, 0.180, 0.164, 0.149, 0.138, 0.127, 0.117 };
    public static double Phi(double lam) { if (lam >= 250) return 7320 / (lam * lam); int i = (int)(lam / 10); double t = lam / 10 - i; return i + 1 >= Phi10.Length ? Phi10[i] : Phi10[i] * (1 - t) + Phi10[i + 1] * t; }
    public static (double A, double I, double W, double R, double KgM) Tube(double d, double t) { double di = d - 2 * t, a = Math.PI * (d * d - di * di) / 4, i = Math.PI * (Math.Pow(d, 4) - Math.Pow(di, 4)) / 64; return (a, i, i / (d / 2), Math.Sqrt(i / a), a * 7.85e-3); }
    /// <summary>计算长度系数 μ（表 5.2.8）：按立杆横距和连墙件竖向步数。</summary>
    public static double Mu(double lb, int tieStep) { double b = tieStep <= 2 ? 1.50 : 1.70; return b + (lb <= 1050 ? 0 : lb <= 1300 ? 0.05 : 0.10); }

    /// <summary>排布。path 是墙外皮线（mm），外侧在走向右边；闭合轮廓请传逆时针。</summary>
    public static BarList Make(IList<P2> path, Set s)
    {
        var L = new BarList(); int n = path.Count, m = s.Closed ? n : n - 1; if (m < 1) throw new KitException("轮廓太短。"); double top = s.Z0 + s.Height, r = s.Dia, floor = s.Z0 + 200;
        IList<P2> Off(double d) => s.Closed ? Geo.Offset(path, d) : Geo.OffsetLine(path, -d); var a = Off(s.In); var b = Off(s.In + s.Lb); if (a.Count != n || b.Count != n) throw new KitException("轮廓偏移后形状变了，请简化墙线。");
        var hs = new List<double> { floor }; for (double z = floor + s.H; z < top - 300; z += s.H) hs.Add(z); if (hs.Count < 2) throw new KitException("搭设高度不够一步。"); var seen = new HashSet<(long, long)>();
        void Pole(string k, P2 p) { if (seen.Add(((long)Math.Round(p.X / 20), (long)Math.Round(p.Y / 20)))) L.Rod(k, new V3(p.X, p.Y, s.Z0), new V3(p.X, p.Y, top), r); }
        for (int e = 0; e < m; e++)
        {
            P2 p = a[e], q = a[(e + 1) % n], o0 = b[e], o1 = b[(e + 1) % n], u = (q - p).Unit(); double len = (q - p).Len; if (len < 100 || (q - p).Dot(path[(e + 1) % n] - path[e]) <= 0) throw new KitException("有一段墙太短，架子转不过去，请简化墙线。"); var st = Geo.Divide(0, len, s.La); P2 nr = u.Left * -1; double o = (o0 - p).Dot(u), oe = (o1 - p).Dot(u);
            foreach (double t in st) { Pole("内立杆", p + u * t); P2 out1 = p + u * t + nr * s.Lb; if (t > o - 1 && t < oe + 1) Pole("外立杆", out1); foreach (double z in hs) L.Rod("横向水平杆", V(p + u * t - nr * 100, z), V(out1 + nr * 100, z), r); }
            Pole("外立杆", o0); Pole("外立杆", o1);
            foreach (double z in hs) { L.Rod("纵向水平杆", V(p - u * 100, z + r), V(q + u * 100, z + r), r); L.Rod("纵向水平杆", V(o0 - u * 100, z + r), V(o1 + u * 100, z + r), r); }
            foreach (double z in hs.Skip(1)) { L.Rod("栏杆", V(o0, z + 600), V(o1, z + 600), r); L.Rod("栏杆", V(o0, z + 1200), V(o1, z + 1200), r); }
            for (int k = 0; k < Math.Min(s.Boards, hs.Count - 1); k++) { double z = hs[hs.Count - 1 - k] + r * 1.5; P2 c0 = p + nr * (s.Lb / 2), c1 = q + nr * (s.Lb / 2); L.Bar("脚手板", V(c0, z + 25), V(c1, z + 25), s.Lb - 60, 50); }
            // 连墙件：首步开始，每 TieStep 步、TieSpan 跨一个，隔行错开
            for (int i = 1, row = 0; i < hs.Count; i += s.TieStep, row++) for (int j = row % 2 == 0 ? 0 : Math.Min(s.TieSpan / 2, st.Length - 1); j < st.Length; j += s.TieSpan) { P2 w = p + u * st[j]; L.Rod("连墙件", V(w - nr * s.In, hs[i]), V(w + nr * s.Lb, hs[i]), r); }
            // 剪刀撑：外立面沿全长连续，宽 4–6 跨，倾角 45–60°
            if (s.Brace) { double ow = (o1 - o0).Len, wid = Math.Max(6000, 4 * s.La); int k = Math.Max(1, (int)Math.Round(ow / wid)); double w = ow / k, rise = Math.Min(w * 1.2, s.Height); P2 c = nr * (r * 1.2); for (int i = 0; i < k; i++) for (double z = s.Z0; z < top - 500; z += rise) { double hh = Math.Min(rise, top - z), f = hh / rise; P2 x0 = o0 + u * (i * w) + c, x1 = x0 + u * w; L.Rod("剪刀撑", V(x0, z), V(x0 + (x1 - x0) * f, z + hh), r); L.Rod("剪刀撑", V(x1, z), V(x1 + (x0 - x1) * f, z + hh), r); } }
        }
        return L;
    }
    private static V3 V(P2 p, double z) => new V3(p.X, p.Y, z);

    /// <summary>验算。q 施工均布活荷载 kN/m²，live 同时施工层数，w0 基本风压 kN/m²，uz 高度系数，us 体型系数，wallNo 一个连墙件承载力 kN。</summary>
    public static List<(string Item, double Value, double Limit, string Unit)> Check(Set s, double q, int live, double w0, double uz, double us, double tieCap, double fg, double pad)
    {
        var (A, _, W, i, kg) = Tube(s.Dia, s.Thick); const double f = 205; double g = 9.81, la = s.La / 1000, lb = s.Lb / 1000, h = s.H / 1000, H = s.Height / 1000; int steps = Math.Max(1, (int)(H / h));
        // 每根立杆分到的架体自重：立杆、两排纵向杆、横向杆、栏杆、剪刀撑（按外立面每平方米 0.35 m 杆）、扣件
        double tube = H + steps * (la + (lb + 0.2) / 2 + la) + la * H * 0.35, ng1 = tube * kg * g / 1000 + steps * 2 * 0.0132 + H / 6 * 0.0184, ng2 = s.Boards * (0.35 * la * lb / 2 + 0.17 * la) + 0.01 * la * H, nq = live * q * la * lb / 2;
        double wk = uz * us * w0, mw = 0.9 * 1.5 * wk * la * h * h / 10, N = 1.3 * (ng1 + ng2) + 1.5 * nq, Nw = 1.3 * (ng1 + ng2) + 0.9 * 1.5 * nq, mu = Mu(s.Lb, s.TieStep), lam0 = mu * s.H / i, lam = 1.155 * lam0, phi = Phi(lam), sig = Math.Max(N * 1000 / (phi * A), Nw * 1000 / (phi * A) + mw * 1e6 / W);
        // 横向水平杆：按简支，荷载取纵距宽；纵向水平杆：三跨连续，集中力在支座附近不计弯矩，只算扣件
        double qh = (1.3 * 0.35 + 1.5 * q) * la, mh = qh * lb * lb / 8, sh = mh * 1e6 / W, defl = 5 * (0.35 + q) * la * Math.Pow(s.Lb, 4) / (384 * E * W * s.Dia / 2), R = qh * lb / 2 + 1.3 * la * kg * g / 1000;
        double aw = s.TieStep * h * s.TieSpan * la, nl = 1.5 * wk * aw + 3;
        return new List<(string, double, double, string)> { ("立杆长细比（k = 1）", lam0, 210, ""), ("立杆稳定应力", sig, f, "N/mm²"), ("横向水平杆弯曲应力", sh, f, "N/mm²"), ("横向水平杆挠度", defl, Math.Min(s.Lb / 150, 10), "mm"), ("扣件抗滑（单扣件）", R, 8, "kN"), ("连墙件轴力", nl, tieCap, "kN"), ("立杆基础压力", (1.0 * (ng1 + ng2) + nq) / pad, fg, "kPa") };
    }
}
