using KaifaTools.Kit;

namespace KaifaTools.BankBuild;

internal static class BankPreview
{
    public static Scene Make(bool grid, double dn, int rows, int cols, double sx, double sy, bool env, double cov, double sp)
    {
        var c = grid ? BankMath.Grid(rows, cols, sx, sy) : BankMath.Trefoil(cols, sx, sy); double lim = grid && rows > 1 ? Math.Min(sx, sy) : sx; if (dn >= lim) throw new KitException($"公称直径 {dn:0} 比中心距 {lim:0} 还大，管子会互相压住。");
        var b = BankMath.Box(c, dn, cov); double L = Math.Max(1200, Math.Max(b.R - b.L, b.T - b.B) * 2.2); var s = new Scene();
        foreach (var p in c) s.Cyl(Scene.Accent, new V3(p.X, 0, p.Y), new V3(p.X, L, p.Y), dn, dn * 0.9);
        List<P2> Rc(double e) => new List<P2> { new P2(b.L + e, b.B + e), new P2(b.R - e, b.B + e), new P2(b.R - e, b.T - e), new P2(b.L + e, b.T - e) }; void Block(int col, double e, double y0, double y1) => s.Prism(col, new[] { Rc(e) }, new V3(0, y0, 0), new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, y1 - y0, 0));
        if (sp > 0) for (double y = Math.Min(sp / 2, L * 0.15); y < L * (env ? 0.4 : 1); y += sp) Block(Scene.Steel, cov * 0.5, y, y + 25);
        if (env) Block(Scene.Concrete, 0, L * 0.4, L);
        s.Note = $"{c.Count} 孔，外包 {b.R - b.L:0}×{b.T - b.B:0} mm" + (env ? $"，包封混凝土约 {((b.R - b.L) * (b.T - b.B) - c.Count * Math.PI * dn * dn / 4) / 1e6:0.000} m³/m（按公称直径算），前段剥开看管子" : "") + "。"; return s;
    }
}
