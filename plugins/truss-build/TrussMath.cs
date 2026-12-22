using KaifaTools.Kit;

namespace KaifaTools.TrussBuild;

/// <summary>一根桁架杆件：Kind 0 上弦、1 下弦、2 竖杆、3 斜杆。端点是（沿跨度, 向上）。</summary>
internal sealed class Rod { public int Kind; public P2 A, B; public Rod(int k, P2 a, P2 b) { Kind = k; A = a; B = b; } }

internal static class TrussMath
{
    public static readonly string[] Shapes = { "平行弦", "梯形（中间高）", "三角形屋架", "单坡", "弧形上弦" }, Webs = { "斜杆朝跨中向下（普拉特）", "斜杆朝跨中向上（豪威）", "连续 V 形（华伦，带竖杆）", "连续 V 形（不带竖杆）", "交叉斜杆", "只有竖杆（空腹）" };
    /// <summary>上弦在 x 处的高度。h 跨中（单坡为高端）高度，he 端部（单坡为低端）高度。</summary>
    public static double Top(int shape, double x, double span, double h, double he) => shape switch { 0 => h, 1 => he + (h - he) * (1 - Math.Abs(2 * x / span - 1)), 2 => h * (1 - Math.Abs(2 * x / span - 1)), 3 => he + (h - he) * x / span, _ => he + (h - he) * (1 - Math.Pow(2 * x / span - 1, 2)) };
    /// <summary>n 个节间；camber 是下弦跨中起拱（抛物线，上弦跟着抬）。</summary>
    public static List<Rod> Make(int shape, int web, double span, int n, double h, double he, double camber = 0)
    {
        if (shape is 1 or 2 && n % 2 == 1) throw new KitException("中间高的桁架，节间数要是双数。"); if (n < 2) throw new KitException("至少 2 个节间。"); if (h <= 0 || he < 0) throw new KitException("桁架高度要大于 0。");
        double C(double x) => camber * (1 - Math.Pow(2 * x / span - 1, 2)); var b = new List<P2>(); var t = new List<P2>(); for (int i = 0; i <= n; i++) { double x = span * i / n; b.Add(new P2(x, C(x))); t.Add(new P2(x, C(x) + Top(shape, x, span, h, he))); } var r = new List<Rod>(); bool Same(int i) => (t[i] - b[i]).Len < span * 1e-6;
        for (int i = 0; i < n; i++) { r.Add(new Rod(1, b[i], b[i + 1])); r.Add(new Rod(0, t[i], t[i + 1])); }
        for (int i = 0; i <= n; i++) if (!Same(i) && (web != 3 || i == 0 || i == n)) r.Add(new Rod(2, b[i], t[i]));
        for (int i = 0; i < n; i++)
        {
            bool left = i < n / 2.0; void Up() { if (!Same(i + 1)) r.Add(new Rod(3, b[i], t[i + 1])); } void Down() { if (!Same(i)) r.Add(new Rod(3, t[i], b[i + 1])); }
            if (web == 0) { if (left) Down(); else Up(); } else if (web == 1) { if (left) Up(); else Down(); } else if (web is 2 or 3) { if (i % 2 == 0) Up(); else Down(); } else if (web == 4) { Up(); Down(); }
        }
        // 端部高度为 0 时斜杆会和弦杆重合，去掉重复的
        var res = new List<Rod>(); foreach (var x in r.OrderBy(x => x.Kind)) if (!res.Any(y => (y.A - x.A).Len + (y.B - x.B).Len < span * 1e-6 || (y.A - x.B).Len + (y.B - x.A).Len < span * 1e-6)) res.Add(x); return res;
    }
}
