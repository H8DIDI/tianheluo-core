using KaifaTools.Kit;

namespace KaifaTools.Cable3d;

internal static class CablePreview
{
    /// <summary>W、H 是桥架外尺寸（线管时 W 是外径），毫米。</summary>
    public static Scene Make(IList<Cable> cs, bool tray, double W, double H, double wall, double gap)
    {
        if (cs.Count == 0) throw new KitException("还没有填电缆。"); double w = W - 2 * wall, h = H - 2 * wall, L = Math.Max(W, H) * 2.5; if (w <= 0 || h <= 0) throw new KitException("壁厚比截面还大。"); var pos = tray ? CableMath.Lay(cs, w, h, gap) : CableMath.Lay(cs, w / Math.Sqrt(2), w / Math.Sqrt(2), 0).Select(p => p is { } v ? new P2(v.X, v.Y + (h - w / Math.Sqrt(2)) / 2) : (P2?)null).ToList(); var s = new Scene(); double e = Math.Max(wall, W * 0.008);
        if (tray) s.Prism(Scene.Steel, new[] { new List<P2> { new P2(-W / 2, 0), new P2(W / 2, 0), new P2(W / 2, H), new P2(W / 2 - e, H), new P2(W / 2 - e, e), new P2(-W / 2 + e, e), new P2(-W / 2 + e, H), new P2(-W / 2, H) } }, new V3(0, 0, 0), new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, L, 0)); else s.Cyl(Scene.Steel, new V3(0, L * 0.45, W / 2), new V3(0, L, W / 2), W, W - 2 * e, 28);
        int[] col = { 0xD64541, 0x3478C8, 0x3CA05A, 0xF0A028, 0x8C5ABE, 0x1EA0AA, 0x787878, 0xC85A8C }; var names = cs.Select(c => c.Name).Distinct().ToList(); for (int i = 0; i < cs.Count; i++) if (pos[i] is { } p) s.Cyl(col[names.IndexOf(cs[i].Name) % 8], new V3(p.X, -L * 0.15, p.Y + wall), new V3(p.X, L, p.Y + wall), cs[i].Od, 0, 12);
        int miss = pos.Count(p => p is null); s.Note = $"{cs.Count} 根电缆，填充率约 {CableMath.Fill(cs, w, tray ? h : w * Math.PI / 4) * 100:0} %。" + (miss > 0 ? $"有 {miss} 根放不下，不会生成。" : ""); return s;
    }
}
