using KaifaTools.Kit;

namespace KaifaTools.StairQuick;

internal static class StairPreview
{
    /// <summary>height 是要爬的高度，毫米。right：楼梯在前进方向（+X）的右侧。</summary>
    public static Scene Make(bool two, double height, double w, double well, double land, double start, double tread, double maxRise, bool right, bool rail)
    {
        if (height <= 0) throw new KitException("终点标高要高于起点标高。"); int n = StairMath.Risers(height, maxRise, two), n1 = two ? n / 2 : n; double r = height / n, L = (n1 - 1) * tread, t = 120, sg = right ? -1 : 1; if (n > 400) throw new KitException("踢面太多，请检查标高和踢面高。"); var s = new Scene();
        // 沿 +X 爬的一跑：x0 起点，z0 起步高，dir 为 -1 时往回走
        void Run(double x0, double y0, double z0, int dir)
        {
            var p = new List<P2> { new P2(0, 0) }; for (int i = 0; i < n1; i++) { p.Add(new P2(i * tread, (i + 1) * r)); if (i < n1 - 1) p.Add(new P2((i + 1) * tread, (i + 1) * r)); }
            if (n1 > 1) { double k = r / tread, d = t * Math.Sqrt(1 + k * k); p.Add(new P2(L, Math.Max(0, L * k - d + r))); p.Add(new P2(Math.Min(L, Math.Max(0, d - r) / k), 0)); }
            s.Prism(Scene.Concrete, new[] { p.Select(q => new P2(dir * q.X, q.Y)).ToList() }, new V3(x0, y0, z0), new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, sg * w, 0));
            if (rail) foreach (double y in new[] { y0 + sg * 40, y0 + sg * (w - 40) }) { s.Bar(Scene.Steel, new V3(x0, y, z0 + r + 900), new V3(x0 + dir * L, y, z0 + n1 * r + 900), 50, 50); for (int i = 0; i < n1; i += 2) s.Bar(Scene.Steel, new V3(x0 + dir * i * tread, y, z0 + (i + 1) * r), new V3(x0 + dir * i * tread, y, z0 + (i + 1) * r + 900), 25, 25); }
        }
        Run(start, 0, 0, 1); if (two) { double zm = n1 * r, y1 = sg * (2 * w + well); s.Box(Scene.Concrete, start + L, Math.Min(0, y1), zm - t, start + L + land, Math.Max(0, y1), zm); Run(start + L, sg * (w + well), zm, -1); }
        double tot = start + L + (two ? land : 0), wid = two ? 2 * w + well : w; s.Slab(Scene.Glass, new[] { new P2(0, Math.Min(0, sg * wid)), new P2(tot, Math.Min(0, sg * wid)), new P2(tot, Math.Max(0, sg * wid)), new P2(0, Math.Max(0, sg * wid)) }, -30, 0); s.Box(Scene.Accent, -60, -60, 0, 60, 60, 300);
        string tip = StairMath.Check(r, tread); s.View = "iso-up"; s.Note = $"爬高 {height:0}，{n} 个踢面，踢面高 {r:0.0}，占地 {tot:0}×{wid:0} mm。橙色是要点的墙角。" + tip; return s;
    }
}
