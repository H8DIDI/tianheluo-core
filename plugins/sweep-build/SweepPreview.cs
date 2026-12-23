using KaifaTools.Kit;

namespace KaifaTools.SweepBuild;

internal static class SweepPreview
{
    /// <summary>断面沿一段带 30° 转角的示例路径放样。sec 单位毫米。</summary>
    public static Scene Make(List<List<P2>> sec, bool flip)
    {
        double w = sec[0].Max(p => p.X) - sec[0].Min(p => p.X), h = sec[0].Max(p => p.Y) - sec[0].Min(p => p.Y), L = Math.Max(w, h) * 1.3; if (w <= 0 || h <= 0) throw new KitException("断面尺寸不对。");
        double a = Math.PI / 6, k = 1 / Math.Cos(a / 2); var at = new[] { new P2(0, 0), new P2(0, L), new P2(Math.Sin(a) * L, L + Math.Cos(a) * L) }; var rt = new[] { new P2(1, 0), new P2(Math.Cos(a / 2), -Math.Sin(a / 2)) * k, new P2(Math.Cos(a), -Math.Sin(a)) };
        V3 P(P2 p, int i) { double x = flip ? -p.X : p.X; return new V3(at[i].X + rt[i].X * x, at[i].Y + rt[i].Y * x, p.Y); }
        var s = new Scene(); foreach (int i in new[] { 0, 2 }) s.Loops(Scene.Concrete, sec.Select(l => l.Select(p => P(p, i)).ToArray())); for (int i = 0; i < 2; i++) foreach (var l in sec) for (int j = 0; j < l.Count; j++) { P2 p = l[j], q = l[(j + 1) % l.Count]; s.Poly(Scene.Concrete, P(p, i), P(q, i), P(q, i + 1), P(p, i + 1)); }
        for (int i = 0; i < 2; i++) s.Bar(Scene.Accent, new V3(at[i].X, at[i].Y, 0), new V3(at[i + 1].X, at[i + 1].Y, 0), Math.Max(w, h) * 0.012, Math.Max(w, h) * 0.012);
        s.Note = $"断面外包 {w:0}×{h:0} mm，面积 {Sections.Net(sec) / 1e6:0.000} m²，每米混凝土 {Sections.Net(sec) / 1e6:0.000} m³。橙线是路径线所在的位置。"; return s;
    }
}
