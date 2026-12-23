// 天河落 · 电气工具：负荷计算、配电系统图、电缆清册、防雷、端子排。不引用 AutoCAD。
using KaifaTools.ElecCalc;

namespace Thl.Acad.ElecKit
{
    public static class ElecRules
    {
        static string F(double v, int d = 2) => v.ToString("0." + new string('#', d), Args2.IC);
        static class Args2 { public static readonly System.Globalization.CultureInfo IC = System.Globalization.CultureInfo.InvariantCulture; }
        public sealed class Loop { public string No = "", Name = "", Cable = ""; public double P, Kx, Cos, L, I, In, Iz, Du; public bool Three; public int Phase; public string Say = ""; }

        /// <summary>行：回路,名称,容量kW,Kx,cosφ,相数(1/3),长度m。</summary>
        public static List<Loop> Loops(List<string[]> rows, bool cable, double margin, double inMin, double du, double kt)
        {
            var t = ElecMath.Table((cable ? ElecMath.Xlpe : ElecMath.Pvc).Split('\n')); double rho = cable ? 0.0234 : 0.0220; var ph = new double[3]; var r = new List<Loop>(); foreach (var x in rows)
            {
                if (x.Length < 6) throw new ToolMsg("每行写：回路,名称,容量 kW,需要系数,功率因数,相数,长度 m"); var l = new Loop { No = x[0], Name = x[1], P = Vals.Num(x[2], "容量"), Kx = Vals.Num(x[3], "需要系数"), Cos = Vals.Num(x[4], "功率因数"), Three = Vals.Num(x[5], "相数") == 3, L = x.Length > 6 && x[6] != "" ? Vals.Num(x[6], "长度") : 0 }; if (l.Cos <= 0 || l.Cos > 1) throw new ToolMsg($"回路 {l.No} 的功率因数要在 0 到 1 之间。"); l.I = ElecMath.Ijs(l.P * l.Kx * 1000, l.Three, l.Cos); l.In = Math.Max(inMin, ElecMath.Breaker(l.I, margin)); var c = ElecMath.Choose(t, l.I, l.In, l.L, l.Three, l.Cos, kt, du, rho, 10 * l.In, 2.5); l.Iz = c.Iz; l.Du = c.Du; l.Say = c.Ok ? "" : "最大截面也不够"; double pe = c.S <= 16 ? c.S : c.S <= 35 ? 16 : c.S / 2; pe = new[] { 2.5, 4, 6, 10, 16, 25, 35, 50, 70, 95, 120, 150 }.First(q => q >= pe - 1e-9); l.Cable = cable ? l.Three ? c.S <= 16 ? $"YJV-5×{F(c.S)}" : $"YJV-4×{F(c.S)}+1×{F(pe)}" : $"YJV-3×{F(c.S)}" : $"BV-{(l.Three ? 5 : 3)}×{F(c.S)}"; if (l.Three) l.Phase = 3; else { l.Phase = Array.IndexOf(ph, ph.Min()); ph[l.Phase] += l.P * l.Kx; } r.Add(l);
            }
            if (r.Count == 0) throw new ToolMsg("没有回路。"); return r;
        }
        public static string Ph(int p) => p == 3 ? "L1L2L3" : "L" + (p + 1);
        /// <summary>全箱：单相按最大相 ×3 折成三相等效。返回 设备容量、计算有功、无功、视在、电流。</summary>
        public static (double Pe, double P, double Q, double S, double I, double Un) Total(List<Loop> l, double kp, double kq) { double pe = l.Sum(x => x.P), p3 = l.Where(x => x.Three).Sum(x => x.P * x.Kx), q3 = l.Where(x => x.Three).Sum(x => x.P * x.Kx * Tan(x.Cos)); var a = Enumerable.Range(0, 3).Select(i => l.Where(x => !x.Three && x.Phase == i)).ToArray(); int m = Enumerable.Range(0, 3).OrderByDescending(i => a[i].Sum(x => x.P * x.Kx)).First(); double one = a[m].Sum(x => x.P * x.Kx), P = (p3 + 3 * one) * kp, Q = (q3 + 3 * a[m].Sum(x => x.P * x.Kx * Tan(x.Cos))) * kq, S = Math.Sqrt(P * P + Q * Q), av = a.Average(z => z.Sum(x => x.P * x.Kx)), un = av < 1e-9 ? 0 : (a.Max(z => z.Sum(x => x.P * x.Kx)) - av) / av * 100; return (pe, P, Q, S, S * 1000 / (Math.Sqrt(3) * 380), un); }
        static double Tan(double c) => Math.Sqrt(1 - c * c) / c;
        public static List<string[]> LoadRows(List<Loop> l, double kp, double kq) { var r = new List<string[]> { new[] { "回路", "名称", "容量 kW", "Kx", "cosφ", "相序", "计算电流 A", "断路器 A", "电缆", "载流量 A", "长度 m", "电压降 %", "提醒" } }; foreach (var x in l) r.Add(new[] { x.No, x.Name, F(x.P), F(x.Kx), F(x.Cos), Ph(x.Phase), F(x.I, 1), F(x.In), x.Cable, F(x.Iz, 1), F(x.L, 1), F(x.Du), x.Say }); var t = Total(l, kp, kq); r.Add(new[] { "合计", $"K∑p={F(kp)} K∑q={F(kq)}", F(t.Pe), "", F(t.S > 0 ? t.P / t.S : 0), "", F(t.I, 1), "", $"Pjs={F(t.P, 1)}kW Qjs={F(t.Q, 1)}kvar Sjs={F(t.S, 1)}kVA", "", "", "", t.Un > 15 ? $"单相不平衡 {F(t.Un, 0)}%" : "" }); return r; }

        /// <summary>配电箱系统图。</summary>
        public static Sketch Panel(string name, List<Loop> l, double kp, double kq, double margin)
        {
            var s = new Sketch(); double h = 3, st = 12, top = 0, bot = -(l.Count - 1) * st, x0 = 60; var t = Total(l, kp, kq); double main = ElecMath.Breaker(t.I, margin); void Br(double x, double y) { s.Line(x, y, x + 6, y); s.Line(x + 6, y, x + 14, y + 4.5); s.Line(x + 14, y, x + 20, y); s.Line(x + 5, y - 1, x + 7, y + 1); s.Line(x + 5, y + 1, x + 7, y - 1); }
            s.On("THL-系统图-线", 7); double my = (top + bot) / 2; s.Line(0, my, 25, my); Br(25, my); s.Line(45, my, x0, my); s.Poly(new[] { new Pt(x0, top + 5), new Pt(x0, bot - 5) }, false, 1); s.On("THL-系统图-字", 3); s.Text($"{F(main)}A/3P", 35, my + 6, h, 1); s.Text($"Pe={F(t.Pe, 1)}kW", 0, my + 6 + h * 5, h); s.Text($"Pjs={F(t.P, 1)}kW", 0, my + 6 + h * 3.3, h); s.Text($"Ijs={F(t.I, 1)}A", 0, my + 6 + h * 1.6, h); s.Text(name, 100, top + 16, h * 1.6, 1);
            for (int i = 0; i < l.Count; i++) { var x = l[i]; double y = -i * st; s.On("THL-系统图-线", 7); s.Line(x0, y, x0 + 15, y); Br(x0 + 15, y); s.Line(x0 + 35, y, x0 + 160, y); s.On("THL-系统图-字", 3); s.Text($"{F(x.In)}A/{(x.Three ? 3 : 1)}P", x0 + 25, y + 5.6, h * .8, 1); s.Text(x.No, x0 + 42, y + 1, h); s.Text(x.Cable, x0 + 62, y + 1, h); s.Text(Ph(x.Phase), x0 + 112, y + 1, h); s.Text($"{F(x.P)}kW", x0 + 135, y + 1, h); s.Text(x.Name, x0 + 163, y, h, 3); }
            s.On("THL-系统图-箱", 8, "DASHED"); s.Rect(20, bot - 10, x0 + 20, top - bot + 20); return s;
        }

        /// <summary>单根或多根避雷针滚球半径法：hx 高度上的保护半径。</summary>
        public static double Rx(double h, double hx, double hr) { h = Math.Min(h, hr); if (hx >= h) return 0; return Math.Max(0, Math.Sqrt(h * (2 * hr - h)) - Math.Sqrt(hx * (2 * hr - hx))); }
        /// <summary>年预计雷击次数 GB 50057 附录 A：N = k·Ng·Ae，Ng = 0.1·Td。L、W、H 是 m。</summary>
        public static (double Ae, double Ng, double N) Hits(double L, double W, double H, double td, double k) { double D = H < 100 ? Math.Sqrt(H * (200 - H)) : H, ae = (L * W + 2 * (L + W) * D + Math.PI * D * D) * 1e-6, ng = .1 * td; return (ae, ng, k * ng * ae); }
        /// <summary>GB 50057 第 3.0.3、3.0.4 条的次数界限。</summary>
        public static string Class(double n, bool key) => key ? n > .05 ? "二类防雷" : n >= .01 ? "三类防雷" : "按次数可以不设（核对规范其他条款）" : n > .25 ? "二类防雷" : n >= .05 ? "三类防雷" : "按次数可以不设（核对规范其他条款）";
        public static Sketch Rods(IList<(Pt P, double H)> l, double hx, double hr, double th) { var s = new Sketch(); foreach (var (p, h) in l) { double r = Rx(h, hx, hr); s.On("THL-防雷-针", 1); s.Circle(p.X, p.Y, th * .3); s.Line(p.X - th * .6, p.Y, p.X + th * .6, p.Y); s.Line(p.X, p.Y - th * .6, p.X, p.Y + th * .6); s.On("THL-防雷-范围", 6, "DASHED"); if (r > 0) s.Circle(p.X, p.Y, r); s.On("THL-防雷-字", 3); s.Text($"h={F(h)} hx={F(hx)} rx={F(r)}", p.X + th, p.Y + th * .5, th); } return s; }
        /// <summary>单针立面保护范围。</summary>
        public static Sketch RodSide(double h, double hx, double hr) { var s = new Sketch(); double e = Math.Min(h, hr), R = Math.Sqrt(e * (2 * hr - e)), r = Rx(h, hx, hr), th = Math.Max(h, R) / 30; s.On("THL-防雷-地面", 7); s.Line(-R * 1.15, 0, R * 1.15, 0); s.On("THL-防雷-针", 1); s.Poly(new[] { new Pt(0, 0), new Pt(0, h) }, false, th * .15); s.On("THL-防雷-范围", 6); foreach (int q in new[] { -1, 1 }) s.Poly(Enumerable.Range(0, 41).Select(i => { double z = e * i / 40; return new Pt(q * (R - Math.Sqrt(Math.Max(0, z * (2 * hr - z)))), z); })); s.On("THL-防雷-标高", 4, "DASHED"); s.Line(-R, hx, R, hx); s.On("THL-防雷-字", 3); if (r > 0) s.Dim(new Pt(0, hx), new Pt(r, hx), th, th, $"rx={F(r)}"); s.Dim(new Pt(0, 0), new Pt(0, h), R * 1.05, th, "h=" + F(h)); s.Dim(new Pt(0, 0), new Pt(R, 0), -th * 3, th, "r0=" + F(R)); s.Text($"单支接闪杆保护范围  滚球半径 {F(hr)} m", 0, -th * 6, th * 1.2, 1); return s; }

        /// <summary>端子排：行 端子号,左边接什么,线号,右边接什么。</summary>
        public static Sketch Terms(string name, List<string[]> rows, double h) { if (rows.Count == 0) throw new ToolMsg("没有端子。"); var s = new Sketch(); double rh = h * 2, w = h * 7, y = 0; string C(string[] r, int i) => i < r.Length ? r[i] : ""; double lw = h * Math.Max(6, rows.Max(r => Sketch.Len(C(r, 1))) + 2), rw = h * Math.Max(6, rows.Max(r => Sketch.Len(C(r, 3))) + 2); s.On("THL-端子-框", 7); s.Rect(0, 0, w, rh * 1.4); s.On("THL-端子-字", 3); s.Text(name, w / 2, rh * .7, h * 1.1, 4); foreach (var r in rows) { y -= rh; s.On("THL-端子-框", 7); s.Rect(0, y, w, rh); s.Circle(w * .18, y + rh / 2, h * .35); s.Circle(w * .82, y + rh / 2, h * .35); s.On("THL-端子-字", 3); s.Text(C(r, 0), w / 2, y + rh / 2, h, 4); s.On("THL-端子-线", 4); if (C(r, 1) != "") { s.Line(-lw, y + rh / 2, 0, y + rh / 2); s.On("THL-端子-字", 3); s.Text(C(r, 1), -lw + h * .3, y + rh / 2 + h * .2, h * .9); } s.On("THL-端子-线", 4); if (C(r, 3) != "") { s.Line(w, y + rh / 2, w + rw, y + rh / 2); s.On("THL-端子-字", 3); s.Text(C(r, 3), w + rw - h * .3, y + rh / 2 + h * .2, h * .9, 2); } if (C(r, 2) != "") s.Text(C(r, 2), w + h * .4, y + rh / 2 + h * .2, h * .8); } return s; }

        /// <summary>电缆清册：同型号汇总。行 编号,起点,终点,型号,长度；长度加预留和余量。</summary>
        public static (List<string[]> List, List<string[]> Sum) Cables(List<string[]> rows, double add, double pct) { var a = new List<string[]> { new[] { "编号", "起点", "终点", "型号规格", "图上长 m", "敷设长 m" } }; var d = new Dictionary<string, (int N, double L)>(); foreach (var r in rows) { if (r.Length < 5) throw new ToolMsg("每行写：编号,起点,终点,型号规格,长度 m"); double l = Vals.Num(r[4], "长度"), z = Math.Ceiling((l + add) * (1 + pct / 100)); a.Add(new[] { r[0], r[1], r[2], r[3], F(l), F(z) }); d.TryGetValue(r[3], out var q); d[r[3]] = (q.N + 1, q.L + z); } var b = new List<string[]> { new[] { "型号规格", "根数", "总长 m" } }; foreach (var k in d.OrderBy(x => x.Key, StringComparer.Ordinal)) b.Add(new[] { k.Key, k.Value.N.ToString(), F(k.Value.L) }); return (a, b); }
    }
}
