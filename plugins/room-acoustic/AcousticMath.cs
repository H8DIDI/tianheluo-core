using KaifaTools.Kit;

namespace KaifaTools.RoomAcoustic;

/// <summary>房间混响时间和平均吸声系数。不碰 Revit。</summary>
internal static class AcousticMath
{
    // 关键字 = 125 250 500 1000 2000 4000 Hz 吸声系数
    public const string Table = "地毯 = 0.05 0.08 0.2 0.3 0.4 0.5\n矿棉板|吸声板|吸音板 = 0.35 0.45 0.6 0.7 0.7 0.7\n穿孔 = 0.4 0.6 0.7 0.6 0.5 0.4\n岩棉|玻璃棉 = 0.3 0.6 0.9 0.95 0.95 0.95\n石膏板 = 0.28 0.12 0.1 0.07 0.13 0.09\n木|地板 = 0.15 0.11 0.1 0.07 0.06 0.07\n玻璃 = 0.18 0.06 0.04 0.03 0.02 0.02\n瓷砖|石材|大理石|花岗 = 0.01 0.01 0.01 0.01 0.02 0.02\n抹灰|砂浆|涂料|乳胶 = 0.02 0.02 0.02 0.03 0.04 0.04\n混凝土|砼 = 0.01 0.01 0.02 0.02 0.02 0.03\n砖|砌块 = 0.03 0.03 0.03 0.04 0.05 0.07\n* = 0.05 0.05 0.05 0.05 0.06 0.06";
    public static readonly int[] F = { 125, 250, 500, 1000, 2000, 4000 };
    private static readonly double[] Air4m = { 0, 0, 0, 0, 0.009, 0.022 };      // 空气吸收 4m（20 ℃，相对湿度 60%）
    /// <summary>伊林公式：T60 = 0.161V / (−S·ln(1−ᾱ) + 4mV)。</summary>
    public static double Eyring(double v, double s, double abs, int band) { double a = Math.Min(abs / s, 0.99); return 0.161 * v / (-s * Math.Log(1 - a) + Air4m[band] * v); }
    public static List<(string[] Keys, double[] A)> Parse(IEnumerable<string> lines)
    {
        var r = new List<(string[], double[])>(); foreach (var l in lines) { int i = l.IndexOf('='); var v = i < 0 ? Array.Empty<string>() : l.Substring(i + 1).Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); var d = new double[6]; if (i <= 0 || v.Length < 6 || !Enumerable.Range(0, 6).All(k => Csv.Num(v[k], out d[k]))) throw new KitException($"吸声系数表这行看不懂：{l}\n应写成「关键字 = 六个频带的系数」。"); r.Add((l.Substring(0, i).Split('|').Select(x => x.Trim()).ToArray(), d)); }
        return r;
    }
    public static double[] Find(List<(string[] Keys, double[] A)> t, string n) => t.Where(x => x.Keys.Any(k => k != "*" && n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).Concat(t.Where(x => x.Keys.Contains("*"))).Select(x => x.A).DefaultIfEmpty(new double[6]).First();
}
