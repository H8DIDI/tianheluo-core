using KaifaTools.DuctSize;
using KaifaTools.EgressCheck;
using KaifaTools.ElecCalc;
using KaifaTools.FireKit;
using KaifaTools.HvacLoad;
using KaifaTools.JointCalc;
using KaifaTools.Kit;
using KaifaTools.LuxCalc;
using KaifaTools.PipeHydraulic;
using KaifaTools.RoomAcoustic;
using KaifaTools.SprinklerCalc;
using KaifaTools.StructCheck;
using KaifaTools.SunStudy;
using KaifaTools.WallThermal;

/// <summary>计算类插件的公式核对：预期值是手算或规范条文里的数，不是把程序结果抄回来。</summary>
static class CalcTests
{
    static int _fail;
    static void Check(string name, bool ok, object? got = null) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (ok ? "" : "  得到：" + got)); if (!ok) _fail++; }
    static void Near(string name, double got, double want, double rel = 0.01) => Check(name, Math.Abs(got - want) <= Math.Abs(want) * rel + 1e-9, got + "，应为 " + want);

    public static int Run()
    {
        // 给水：U0=2.5% 时 αc=0.01512；Ng=100 → U=(1+0.01512×99^0.49)/10=0.11437 → q=2.287 L/s
        Near("住宅秒流量", PipeMath.Home(100, 2.5), 2.287); Near("一个当量不超过额定", PipeMath.Home(1, 2.5), 0.2); Near("公建秒流量", PipeMath.Public(100, 1.5, 0.2), 3.0);
        Near("公建不超过器具合计", PipeMath.Public(1, 3, 0.1), 0.2); Near("排水秒流量", PipeMath.Drain(100, 1.5, 1.5, 999), 3.3); Near("流速 DN50 2 L/s", PipeMath.V(2, 50), 1.0186);
        // 海澄-威廉：q=2 L/s，d=50 mm，C=140 → 105×140^-1.85×0.05^-4.87×0.002^1.85 = 0.2486 kPa/m
        Near("海澄威廉", PipeMath.Hazen(2, 50, 140), 105 * Math.Exp(-1.85 * Math.Log(140) - 4.87 * Math.Log(0.05) + 1.85 * Math.Log(0.002)));
        // 满流圆管 R=D/4：DN100、n=0.009、i=0.012 → v=(0.025)^(2/3)×0.10954/0.009=1.0406 m/s；半满时流速相同
        Near("曼宁满流", PipeMath.Manning(100, 1, 0.012, 0.009).V, 1.0406); Near("半满流速等于满流", PipeMath.Manning(100, 0.5, 0.012, 0.009).V, 1.0406); Near("半满流量是一半", PipeMath.Manning(100, 0.5, 0.012, 0.009).Q * 2, PipeMath.Manning(100, 1, 0.012, 0.009).Q);
        { double q = 2.5, d = 27, v = q / 3600 / (Math.PI * d * d / 4e6), re = v * d / 1000 / 14.3e-6, lam = 0.03 + (re - 2100) / (65 * re - 1e5); if (re >= 3500) lam = 0.11 * Math.Pow(0.2 / d + 68 / re, 0.25); double dw = lam / (d / 1000) * 0.75 * v * v / 2 * 273 / 273; Near("燃气阻力与达西公式一致", PipeMath.Gas(q, d, 0.75, 14.3e-6, 0.2, 0), dw, 0.02); }
        Check("器具表", PipeMath.Find(PipeMath.Table(new[] { "坐便|马桶 = 0.5 0.1" }, 2), "连体马桶")![0] == 0.5);

        // 风管：3600 m³/h、500×400 → v=5 m/s，De=444.4
        Near("风速", DuctMath.V(3600, 500, 400, false), 5); Near("当量直径", DuctMath.De(500, 400, false), 444.44); { double r = DuctMath.Rm(3600, 500, 400, false, 0.15); Check("单位摩阻在线算图范围 0.55–0.7", r is > 0.55 and < 0.7, r); } { var (w, h) = DuctMath.Rect(3600, 5, 1, 0.15, 400, 4); Check("选矩形风管", DuctMath.V(3600, w, h, false) <= 5 && h <= 400 && w / h <= 4, (w, h)); }

        Near("围护热损失", LoadMath.Loss(0.6, 10, 25), 150); Near("渗透", LoadMath.Infiltration(0.5, 100, 25, -5), 0.28 * 1.01 * 353 / 268 * 0.5 * 100 * 25); Check("南向 -20%", LoadMath.Orient(180) == -0.2 && LoadMath.Orient(-1) == 0.05); Check("指标表兜底", LoadMath.Find(LoadMath.Parse(LoadMath.Default.Split('\n')), "不认识")!.Cool == 100);

        // 照度：9×6 m，h=2.25 → RI=1.6；E=12×3600×0.55×0.8/54=352 lx
        Near("室形指数", LuxMath.Ri(54, 30, 2.25), 1.6); Near("平均照度", LuxMath.E(12 * 3600, 0.55, 0.8, 54), 352); Check("需要灯数", LuxMath.Need(300, 3600, 0.55, 0.8, 54) == 11, LuxMath.Need(300, 3600, 0.55, 0.8, 54)); Check("布灯行列", LuxMath.Grid(12, 8, 6) == (4, 3), LuxMath.Grid(12, 8, 6));

        // 电气：三相 30 kW、cosφ0.85 → 53.6 A；单相 2.2 kW、cos1 → 10 A
        Near("三相电流", ElecMath.Ijs(30000, true, 0.85), 53.62); Near("单相电流", ElecMath.Ijs(2200, false, 1), 10); Check("断路器", ElecMath.Breaker(53.6, 1.1) == 63);
        Near("单相压降 2×10×50×(0.022/2.5)/220", ElecMath.Drop(10, 50, 2.5, false, 1, 0.022), 4.0); { var t = ElecMath.Table(ElecMath.Pvc.Split('\n')); var p = ElecMath.Choose(t, 10, 16, 50, false, 1, 0.8, 3, 0.022, 0, 2.5); Check("压降定截面 4", p.S == 4 && p.Ok && p.Why == "电压降", (p.S, p.Why)); }

        // 喷淋：K=80、P=0.1 → 80 L/min；i 与给水公式一致
        Near("喷头流量", SpkMath.Head(80, 0.1), 80); Near("喷淋损失与 GB 50015 公式一致", SpkMath.I(480, 80, 120), PipeMath.Hazen(8, 80, 120), 0.03);
        { var n = new List<SpkMath.Node> { new() { D = 50, L = 10 }, new() { Up = 0, D = 25, L = 3 }, new() { Up = 1, Open = true }, new() { Up = 0, D = 25, L = 9 }, new() { Up = 3, Open = true } }; double p0 = SpkMath.Solve(n, 0.1, 80, 120); Near("最不利点压力", n[4].P, 0.1, 0.001); Check("近处喷头压力高", n[2].P > n[4].P); Near("流量守恒", n[0].Q, SpkMath.Head(80, n[2].P) + SpkMath.Head(80, n[4].P), 0.001); Near("起点压力", p0, n[4].P + n[3].Loss + n[0].Loss, 0.001); }

        // 受弯：b=250,h0=460,C30,HRB400,M=150 kN·m → αs=0.1983,ξ=0.2232 → As=1020
        Near("受弯配筋", RcMath.As(150e6, 250, 460, 2, 360)!.Value, 1020); Near("界限受压区 HRB400", RcMath.Xib(2, 360), 0.518, 0.002); Check("超筋", RcMath.As(500e6, 250, 460, 2, 360) is null); Near("最小配筋率取 0.2%", RcMath.RhoMin(2, 360), 0.002); Near("轴压比", RcMath.Mu(3000e3, 250000, 4), 0.628);
        { double v = 200e3; Near("箍筋", RcMath.AsvS(v, 250, 460, 2, 360), (v - 0.7 * 1.43 * 250 * 460) / (360 * 460)); }

        // 螺栓：M20 10.9 摩擦型单面 μ0.4 → 0.9×0.4×155=55.8 kN
        Near("摩擦型", JointMath.Shear(0, 2, 1, 10, 470, 0.4), 55800); Near("普通螺栓抗剪", JointMath.Shear(4, 2, 1, 20, 305, 0), Math.PI * 100 * 140); Near("无偏心平均分", JointMath.Worst(3, 1, 80, 0, 150, 0, 0), 50); Near("纯扭矩两个螺栓", JointMath.Worst(2, 1, 100, 0, 0, 0, 1000), 10);
        Near("焊缝纯剪", JointMath.Weld(8, 216, 224000, 0, 0, false), 100); Check("间距检查", JointMath.Layout(20, 3, 1, 60, 0, 45, 45).Count == 1);

        // 太阳：北京 39.9° 大寒日正午高度角 ≈ 90−39.9−20.1=30°
        { int d = SunMath.Day(1, 20); var s = SunMath.Dir(39.9, d, 12); Near("大寒正午高度角", Math.Asin(s.U) * 180 / Math.PI, 30, 0.02); Check("正午在正南", Math.Abs(s.E) < 1e-9 && s.N < 0); Check("上午在东", SunMath.Dir(39.9, d, 9).E > 0); }
        { var (t, l, p) = SunMath.Count(new[] { true, true, false, true, false, true, true, true }, 8, 0.5, 0.6); Check("日照时段", t == 2.5 && l == 1.5 && p.Count == 2, (t, l, p.Count)); }
        { var h = SunMath.Shadow(new[] { (0.0, 0.0, 10.0), (1, 0, 10), (1, 1, 10), (0, 1, 10) }, (0, -1, 1), 0); Near("影子往北 10", h.Max(q => q.Y), 11); }

        Near("疏散宽度", EgressMath.Need(500, 1.0, 1.1), 5); { var (_, r) = EgressMath.Circle(new[] { new List<P2> { new(0, 0), new(8, 0), new(8, 3), new(0, 3) } }); Near("内切圆", r, 1.5, 0.02); }
        // 混响：V=200,S=220,ᾱ=0.2 → 0.161×200/(220×0.2231)=0.656
        Near("伊林公式", AcousticMath.Eyring(200, 220, 44, 2), 0.656); Near("K 值 200 混凝土 + 50 聚苯", ThermalMath.K(new[] { (0.2, 1.74), (0.05, 0.0468) }, 0.11, 0.04), 1 / (0.15 + 0.11494 + 1.06838)); Near("露点 18℃ 60%", ThermalMath.Dew(18, 60), 10.1, 0.02); Check("塑料管认得出，衬塑钢管不算", FireMath.Plastic("PVC-U 排水管") && !FireMath.Plastic("衬塑钢管"));
        return _fail;
    }
}
