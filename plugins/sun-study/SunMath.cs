using KaifaTools.Kit;

namespace KaifaTools.SunStudy;

/// <summary>太阳位置和日照时段统计（真太阳时）。不碰 Revit。</summary>
internal static class SunMath
{
    public static double Decl(int dayOfYear) => 23.45 * Math.Sin(2 * Math.PI * (284 + dayOfYear) / 365);
    /// <summary>指向太阳的单位向量（东、北、上）。lat 度，t 真太阳时（小时）。</summary>
    public static (double E, double N, double U) Dir(double lat, int day, double t)
    {
        double f = lat * Math.PI / 180, d = Decl(day) * Math.PI / 180, w = (t - 12) * 15 * Math.PI / 180;
        return (-Math.Cos(d) * Math.Sin(w), Math.Sin(d) * Math.Cos(f) - Math.Cos(d) * Math.Cos(w) * Math.Sin(f), Math.Sin(f) * Math.Sin(d) + Math.Cos(f) * Math.Cos(d) * Math.Cos(w));
    }
    public static int Day(int month, int day) => new DateTime(2023, month, day).DayOfYear;

    /// <summary>sun[i] 表示第 i 个时间步有没有日照。返回累计小时、最长连续小时和各时段（开始, 结束）。短于 minPart 小时的时段不计。</summary>
    public static (double Total, double Longest, List<(double A, double B)> Parts) Count(IList<bool> sun, double t0, double step, double minPart)
    {
        var p = new List<(double A, double B)>(); int s = -1;
        for (int i = 0; i <= sun.Count; i++) { bool on = i < sun.Count && sun[i]; if (on && s < 0) s = i; if (!on && s >= 0) { double a = t0 + s * step, b = t0 + i * step; if (b - a >= minPart - 1e-9) p.Add((a, b)); s = -1; } }
        return (p.Sum(x => x.B - x.A), p.Select(x => x.B - x.A).DefaultIfEmpty(0).Max(), p);
    }
    public static string Hm(double t) { int m = (int)Math.Round(t * 60); return $"{m / 60}:{m % 60:00}"; }

    /// <summary>一组点沿阳光落到标高 z 上的影子轮廓（凸包）。sun 是指向太阳的向量（已换到项目坐标）。</summary>
    public static List<P2> Shadow(IEnumerable<(double X, double Y, double Z)> pts, (double X, double Y, double Z) sun, double z)
    {
        var l = pts.Where(p => p.Z >= z - 1e-6).SelectMany(p => new[] { new P2(p.X, p.Y), new P2(p.X - sun.X / sun.Z * (p.Z - z), p.Y - sun.Y / sun.Z * (p.Z - z)) }); return Geo.Hull(l);
    }
}
