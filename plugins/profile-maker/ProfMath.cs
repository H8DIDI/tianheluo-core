using KaifaTools.Kit;

namespace KaifaTools.ProfileMaker;

/// <summary>常用断面轮廓，mm，原点在底边中点（圆在圆心）。返回外轮廓和孔。</summary>
internal static class ProfMath
{
    public static readonly (string N, string[] P, double[] D)[] Kinds =
    {
        ("矩形", new[] { "宽", "高" }, new[] { 100.0, 200 }), ("矩形管", new[] { "宽", "高", "壁厚" }, new[] { 100.0, 100, 5 }), ("圆形", new[] { "直径" }, new[] { 100.0 }), ("圆管", new[] { "外径", "壁厚" }, new[] { 100.0, 5 }), ("角钢 L", new[] { "长肢", "短肢", "厚" }, new[] { 100.0, 100, 10 }), ("槽钢 C", new[] { "高", "翼缘宽", "腹板厚", "翼缘厚" }, new[] { 200.0, 75, 9, 11 }), ("工字钢 H", new[] { "高", "翼缘宽", "腹板厚", "翼缘厚" }, new[] { 300.0, 150, 6.5, 9 }), ("T 形", new[] { "高", "翼缘宽", "腹板厚", "翼缘厚" }, new[] { 200.0, 200, 8, 12 }), ("卷边 C 型", new[] { "高", "翼缘宽", "卷边", "厚" }, new[] { 200.0, 70, 20, 2.5 }), ("Z 型", new[] { "高", "翼缘宽", "厚" }, new[] { 200.0, 70, 3 }), ("踢脚线", new[] { "高", "厚", "顶部斜面" }, new[] { 100.0, 15, 8 }), ("滴水线条", new[] { "高", "挑出", "滴水槽" }, new[] { 120.0, 80, 10 })
    };
    private static List<P2> L(params double[] v) => Enumerable.Range(0, v.Length / 2).Select(i => new P2(v[2 * i], v[2 * i + 1])).ToList();
    private static List<P2> Circle(double r, int n = 48) => Enumerable.Range(0, n).Select(i => new P2(r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n))).ToList();
    public static List<List<P2>> Make(int k, double[] p)
    {
        double a = p[0], b = p.Length > 1 ? p[1] : 0, c = p.Length > 2 ? p[2] : 0, d = p.Length > 3 ? p[3] : 0; if (p.Any(x => x <= 0)) throw new KitException("尺寸要大于 0。"); void Ok(bool x) { if (!x) throw new KitException("厚度和外形尺寸对不上。"); }
        switch (k)
        {
            case 0: return new List<List<P2>> { L(-a / 2, 0, a / 2, 0, a / 2, b, -a / 2, b) };
            case 1: Ok(2 * c < Math.Min(a, b)); return new List<List<P2>> { L(-a / 2, 0, a / 2, 0, a / 2, b, -a / 2, b), L(-a / 2 + c, c, a / 2 - c, c, a / 2 - c, b - c, -a / 2 + c, b - c) };
            case 2: return new List<List<P2>> { Circle(a / 2) };
            case 3: Ok(2 * b < a); return new List<List<P2>> { Circle(a / 2), Circle(a / 2 - b) };
            case 4: Ok(c < Math.Min(a, b)); return new List<List<P2>> { L(0, 0, b, 0, b, c, c, c, c, a, 0, a) };
            case 5: Ok(2 * d < a && c < b); return new List<List<P2>> { L(0, 0, b, 0, b, d, c, d, c, a - d, b, a - d, b, a, 0, a) };
            case 6: Ok(2 * d < a && c < b); return new List<List<P2>> { L(-b / 2, 0, b / 2, 0, b / 2, d, c / 2, d, c / 2, a - d, b / 2, a - d, b / 2, a, -b / 2, a, -b / 2, a - d, -c / 2, a - d, -c / 2, d, -b / 2, d) };
            case 7: Ok(d < a && c < b); return new List<List<P2>> { L(-c / 2, 0, c / 2, 0, c / 2, a - d, b / 2, a - d, b / 2, a, -b / 2, a, -b / 2, a - d, -c / 2, a - d) };
            case 8: Ok(2 * (c + d) < a && 2 * d < b && c > d); return new List<List<P2>> { L(0, 0, b, 0, b, c, b - d, c, b - d, d, d, d, d, a - d, b - d, a - d, b - d, a - c, b, a - c, b, a, 0, a) };
            case 9: Ok(2 * c < a && c < b); return new List<List<P2>> { L(-c / 2, 0, b - c / 2, 0, b - c / 2, c, c / 2, c, c / 2, a, -b + c / 2, a, -b + c / 2, a - c, -c / 2, a - c) };
            case 10: Ok(c < b); return new List<List<P2>> { L(0, 0, b, 0, b, a - c, b - c, a, 0, a) };
            default: Ok(3 * c < Math.Min(a, b)); return new List<List<P2>> { L(0, 0, b - 2.5 * c, 0, b - 2.5 * c, c, b - 1.5 * c, c, b - 1.5 * c, 0, b, 0, b, a * 0.7, 0, a) };
        }
    }
}
