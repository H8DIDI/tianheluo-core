using KaifaTools.Kit;

namespace KaifaTools.StudFrame;

internal static class StudPreview
{
    private static void Stud(Scene s, int col, V3 a, V3 b, V3 wide, double w, double h, double t, bool solid)
    {
        V3 d = b - a, u = wide.Unit, v = d.Unit.Cross(u); var p = solid ? new List<P2> { new P2(-w / 2, -h / 2), new P2(w / 2, -h / 2), new P2(w / 2, h / 2), new P2(-w / 2, h / 2) }
            : new List<P2> { new P2(-w / 2, -h / 2), new P2(w / 2, -h / 2), new P2(w / 2, h / 2), new P2(w / 2 - t, h / 2), new P2(w / 2 - t, -h / 2 + t), new P2(-w / 2 + t, -h / 2 + t), new P2(-w / 2 + t, h / 2), new P2(-w / 2, h / 2) };
        s.Prism(col, new[] { p }, a, u, v, d);
    }
    /// <summary>示例墙：3.6 m 长、2.8 m 高，带一个 900×2100 的门洞。</summary>
    public static Scene Wall(double w, double f, double t, double step, double th, double br, bool solid)
    {
        const double L = 3600, H = 2800, A = 1500, B = 2400, Dh = 2100; var s = new Scene(); V3 n = new V3(0, 1, 0); double tt = Math.Max(t, 1.5); V3 P(double x, double z) => new V3(x, 0, z); int k = 0;
        foreach (var (p, q) in StudMath.Minus(0, L, new[] { (A, B) }, 50)) Stud(s, Scene.Rebar2, P(p, th / 2), P(q, th / 2), n, w, th, tt, solid); Stud(s, Scene.Rebar2, P(0, H - th / 2), P(L, H - th / 2), n * -1, w, th, tt, solid);
        foreach (var (x, hole) in StudMath.Studs(L, step, f, new[] { (A, B) })) { k++; Stud(s, solid ? Scene.Wood : Scene.Steel, P(x, hole >= 0 ? Dh + th : t), P(x, H - t), n, w, f, tt, solid); }
        Stud(s, Scene.Rebar2, P(A, Dh + th / 2), P(B, Dh + th / 2), n, w, th, tt, solid); if (br > 0) for (double z = br; z < H - 200; z += br) foreach (var (p, q) in StudMath.Minus(0, L, z < Dh ? new[] { (A, B) } : Array.Empty<(double, double)>(), 50)) Stud(s, Scene.Accent, P(p, z), P(q, z), n, 38, 12, tt, true);
        s.View = "iso"; s.Note = $"示例墙 3.6×2.8 m 带一个门洞，竖龙骨 {k} 根。"; return s;
    }
    /// <summary>示例吊顶：3.6×2.4 m。</summary>
    public static Scene Ceil(double s2, double w2, double h2, double s1, double w1, double h1, double e1, double sr, double rod, double dr, bool longSide)
    {
        double X = 3600, Y = 2400; var s = new Scene(); s.Box(0xE8E4DA, 0, 0, -12, X, Y, 0); double a = longSide ? X : Y, b = longSide ? Y : X; V3 P(double u, double v, double z) => longSide ? new V3(u, v, z) : new V3(v, u, z); int n2 = 0, n1 = 0, nr = 0;
        for (double v = w2 / 2; v < b - w2 / 2; v += s2) { s.Bar(Scene.Steel, P(0, v, h2 / 2), P(a, v, h2 / 2), w2, h2); n2++; }
        foreach (double u in Geo.Divide(e1, Math.Max(e1 + 1, a - e1), s1)) { n1++; s.Bar(Scene.Rebar2, P(u, 0, h2 + h1 / 2), P(u, b, h2 + h1 / 2), w1, h1); if (sr > 0) { double m = Math.Min(e1, b / 3); foreach (double v in Geo.Divide(m, b - m, sr)) { nr++; s.Cyl(Scene.Accent, P(u, v, h2 + h1), P(u, v, h2 + h1 + rod), dr, 0, 8); } } }
        s.Note = $"示例吊顶 3.6×2.4 m：次龙骨 {n2} 根，主龙骨 {n1} 根，吊杆 {nr} 根。"; return s;
    }
}
