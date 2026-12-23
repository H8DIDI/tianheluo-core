using KaifaTools.Kit;

namespace KaifaTools.WallThermal;

/// <summary>围护结构传热系数、热惰性、内表面结露，GB 50176-2016。不碰 Revit。</summary>
internal static class ThermalMath
{
    // 关键字 = 导热系数 λ W/(m·K)、蓄热系数 S W/(m²·K)
    public const string Table = "挤塑|XPS = 0.030 0.34\n聚苯|EPS|模塑 = 0.039 0.36\n聚氨酯|PU = 0.024 0.29\n岩棉|矿棉|玻璃棉 = 0.045 0.75\n真空绝热 = 0.008 0.6\n加气 = 0.20 3.6\n空心砌块 = 0.86 7.5\n多孔砖|空心砖 = 0.58 7.92\n灰砂砖|实心砖|普通砖|砖 = 0.81 10.63\n钢筋混凝土|混凝土|砼 = 1.74 17.2\n细石 = 1.51 15.36\n水泥砂浆|砂浆|抹灰|找平 = 0.93 11.37\n石灰砂浆 = 0.81 10.07\n石膏板 = 0.33 5.28\n木|胶合板 = 0.17 4.9\n大理石|花岗|石材 = 3.49 25.49\n瓷砖|面砖 = 1.3 12\n防水|卷材|沥青 = 0.17 3.33\n钢 = 58.2 126\n铝 = 203 191\n玻璃 = 0.76 10.69\n土|回填 = 1.16 12.99";
    public static double K(IEnumerable<(double D, double L)> layers, double ri, double re, double air = 0) => 1 / (ri + layers.Sum(x => x.D / x.L) + air + re);
    /// <summary>内表面温度 ℃：θi = ti − (ti−te)·Ri·K。</summary>
    public static double Inner(double ti, double te, double ri, double k) => ti - (ti - te) * ri * k;
    /// <summary>露点温度 ℃（马格努斯公式）。rh 是 %。</summary>
    public static double Dew(double t, double rh) { double g = Math.Log(rh / 100) + 17.27 * t / (237.7 + t); return 237.7 * g / (17.27 - g); }
    public static List<(string[] Keys, double L, double S)> Parse(IEnumerable<string> lines)
    {
        var r = new List<(string[], double, double)>();
        foreach (var l in lines) { int i = l.IndexOf('='); var v = i < 0 ? Array.Empty<string>() : l.Substring(i + 1).Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); if (i <= 0 || v.Length < 1 || !Csv.Num(v[0], out double a) || a <= 0) throw new KitException($"材料表这行看不懂：{l}"); double s = 0; if (v.Length > 1) Csv.Num(v[1], out s); r.Add((l.Substring(0, i).Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(), a, s)); }
        return r;
    }
}
