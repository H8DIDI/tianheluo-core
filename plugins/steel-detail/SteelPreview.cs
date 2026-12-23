using KaifaTools.Kit;

namespace KaifaTools.SteelDetail;

internal static class SteelPreview
{
    /// <summary>截面取第一根构件的，单位毫米；at 是各道肋的位置。端板沿构件外移一点画，看得清孔。</summary>
    public static Scene Ribs(ISec q, double len, double t, double gap, double r, int side, bool half, IList<double> at)
    {
        var s = Beam(q, len); if (at.Count == 0) throw new KitException("太短，放不下。"); foreach (double z in at.Take(40)) foreach (bool right in new[] { true, false }) if (side == 0 || side == 1 == right) s.Prism(Scene.Accent, new[] { SteelMath.Rib(q, right, gap, r, half) }, O(z - t / 2), Ux, Uy, new V3(0, t, 0)); s.Note = $"截面 H{q.H:0}×{q.B:0}×{q.Tw:0.#}×{q.Tf:0.#}（取选中的第一根）。橙色是加劲肋，厚 {t:0.#} mm。"; return s;
    }
    public static Scene EndPlate(ISec q, double len, double t, double oh, double ow, int rows, double g, double ed, double dh, int end)
    {
        double w = q.B + 2 * ow, h = q.H + 2 * oh; if (w <= 0 || h <= 0) throw new KitException("端板尺寸不对"); if (rows > 0 && (g / 2 + dh / 2 >= w / 2 || ed <= dh / 2 || rows > 1 && (h - 2 * ed) / (rows - 1) <= dh)) throw new KitException("螺栓孔排不下");
        var s = Beam(q, len); var ls = new List<IList<P2>> { new List<P2> { new P2(q.Xc - w / 2, q.Yc - h / 2), new P2(q.Xc + w / 2, q.Yc - h / 2), new P2(q.Xc + w / 2, q.Yc + h / 2), new P2(q.Xc - w / 2, q.Yc + h / 2) } }; ls.AddRange(SteelMath.Holes(q.Xc, q.Yc, h, g, rows, ed).Select(c => (IList<P2>)Enumerable.Range(0, 16).Select(i => c + new P2(dh / 2, 0).Rot(i * Math.PI / 8)).ToList()));
        double off = len * 0.12; if (end != 2) s.Prism(Scene.Accent, ls, O(-t - off), Ux, Uy, new V3(0, t, 0)); if (end != 1) s.Prism(Scene.Accent, ls, O(len + off), Ux, Uy, new V3(0, t, 0)); s.Note = $"端板 {t:0.#}×{w:0}×{h:0}，孔 {rows * 2}×φ{dh:0.#}。端板外移了一段画，实际贴着端头。"; return s;
    }
    private static readonly V3 Ux = new V3(1, 0, 0), Uy = new V3(0, 0, 1); private static V3 O(double z) => new V3(0, z, 0);
    private static Scene Beam(ISec q, double len)
    {
        double b = q.B / 2, w = q.Tw / 2, h = q.H / 2, f = h - q.Tf; var p = new[] { (-b, -h), (b, -h), (b, -f), (w, -f), (w, f), (b, f), (b, h), (-b, h), (-b, f), (-w, f), (-w, -f), (-b, -f) }.Select(k => new P2(q.Xc + k.Item1, q.Yc + k.Item2)).ToList(); return new Scene().Prism(Scene.Steel, new[] { p }, O(0), Ux, Uy, new V3(0, len, 0));
    }
}
