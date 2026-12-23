using KaifaTools.Kit;

namespace KaifaTools.PitEarth;

internal static class PitPreview
{
    /// <summary>示例坑：结构 4×3 m，深 depth，四周留工作面 work、按 1:k 放坡。毫米。</summary>
    public static Scene Make(double depth, double work, double k, double swell, bool sample)
    {
        if (depth <= 0) throw new KitException("坑底在自然地面以上，没有挖方。"); const double A = 4000, B = 3000; double a = A / 2 + work, b = B / 2 + work, o = depth * k; List<P2> R(double x, double y) => new List<P2> { new P2(-x, -y), new P2(x, -y), new P2(x, y), new P2(-x, y) }; V3 Z(P2 p, double z) => new V3(p.X, p.Y, z);
        var s = new Scene(); double g = Math.Max(1500, o * 0.4); var lo = R(a, b); var up = R(a + o, b + o); var ou = R(a + o + g, b + o + g); s.Loops(0x8DA567, new[] { ou.Select(p => Z(p, 0)).ToArray(), up.Select(p => Z(p, 0)).ToArray() }); s.Poly(Scene.Earth, lo.Select(p => Z(p, -depth)).ToArray()); for (int i = 0; i < 4; i++) { int j = (i + 1) % 4; s.Poly(Scene.Earth, Z(lo[i], -depth), Z(lo[j], -depth), Z(up[j], 0), Z(up[i], 0)); }
        s.Slab(Scene.Concrete, R(A / 2, B / 2), -depth + 1, -depth + Math.Min(400, depth * 0.3)); double v = PitMath.Frustum(2 * a, 2 * b, depth, k) / 1e9; s.View = "iso-high"; s.Note = $"示例：底板 4×3 m、挖深 {depth / 1000:0.00} m" + (sample ? "（深度是假设的）" : "") + $"，上口 {2 * (a + o) / 1000:0.00}×{2 * (b + o) / 1000:0.00} m，挖方 {v:0.0} m³，外运虚方 {v * swell:0.0} m³。实际按你选的构件和地形算。"; return s;
    }
}
