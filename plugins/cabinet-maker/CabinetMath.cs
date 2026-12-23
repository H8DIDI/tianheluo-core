using KaifaTools.Kit;

namespace KaifaTools.CabinetMaker;

/// <summary>板式柜体：板件排布和开料尺寸，mm。X 宽、Y 深（0 是柜背，正面朝 -Y）、Z 高。</summary>
internal static class CabinetMath
{
    internal sealed class Set { public double W = 900, D = 600, H = 720, T = 18, Back = 9, Kick = 100, Top; public int Doors = 2, Shelves = 1, Drawers, Cols = 1; public double DrawerH = 180, Gap = 3; public bool Handle = true; }
    internal readonly struct Cut { public readonly string Name; public readonly double L, W, T; public readonly int N; public Cut(string n, double l, double w, double t, int k) { Name = n; L = l; W = w; T = t; N = k; } }
    public static int Col(string k) => k switch { "柜门" or "抽屉面板" => 0xE8E2D6, "台面" => 0x6B6F76, "拉手" => 0x55606B, _ => Scene.Wood };

    public static (BarList L, List<Cut> C) Make(Set s)
    {
        var l = new BarList(); var c = new List<Cut>(); double t = s.T, z0 = s.Kick, z1 = s.H - s.Top, y0 = -s.D, w = s.W, iw = w - 2 * t, ih = z1 - z0 - 2 * t, dz = s.Drawers * s.DrawerH; if (iw / s.Cols < 100 || ih < 80) throw new KitException("柜子太小。"); if (dz > ih + 1) throw new KitException("抽屉总高超过了柜内高度。");
        l.Box("侧板", 0, y0 + t, 0, t, 0, z1); l.Box("侧板", w - t, y0 + t, 0, w, 0, z1); c.Add(new Cut("侧板", z1, s.D - t, t, 2)); l.Box("顶底板", t, y0 + t, z0, w - t, -s.Back, z0 + t); l.Box("顶底板", t, y0 + t, z1 - t, w - t, -s.Back, z1); c.Add(new Cut("顶底板", iw, s.D - t - s.Back, t, 2)); l.Box("背板", t, -s.Back, z0, w - t, 0, z1); c.Add(new Cut("背板", z1 - z0, iw, s.Back, 1)); if (z0 > 20) { l.Box("踢脚板", t, y0 + t + 40, 0, w - t, y0 + 2 * t + 40, z0); c.Add(new Cut("踢脚板", iw, z0, t, 1)); }
        double cw = (iw - (s.Cols - 1) * t) / s.Cols; for (int i = 1; i < s.Cols; i++) { double x = t + i * cw + (i - 1) * t; l.Box("中隔板", x, y0 + t, z0 + t, x + t, -s.Back, z1 - t); } if (s.Cols > 1) c.Add(new Cut("中隔板", ih, s.D - t - s.Back, t, s.Cols - 1));
        double low = z0 + t, up = z1 - t - dz; if (s.Drawers > 0 && up - low > t) { for (int i = 0; i < s.Cols; i++) { double x = t + i * (cw + t); l.Box("隔板", x, y0 + t, up - t, x + cw, -s.Back, up); } c.Add(new Cut("抽屉下隔板", cw, s.D - t - s.Back, t, s.Cols)); up -= t; }
        for (int k = 1; k <= s.Shelves; k++) for (int i = 0; i < s.Cols; i++) { double x = t + i * (cw + t), z = low + (up - low) * k / (s.Shelves + 1); l.Box("层板", x, y0 + t + 20, z - t / 2, x + cw, -s.Back, z + t / 2); } if (s.Shelves > 0) c.Add(new Cut("层板", cw - 1, s.D - t - s.Back - 20, t, s.Shelves * s.Cols));
        double fz = z0, drawZ = s.Drawers > 0 ? z1 - dz - t : z1; for (int k = 0; k < s.Drawers; k++) for (int i = 0; i < s.Cols; i++)
            {
                double fw = w / s.Cols, a = z1 - (k + 1) * (z1 - drawZ) / s.Drawers, b = z1 - k * (z1 - drawZ) / s.Drawers, x = i * fw; l.Box("抽屉面板", x + s.Gap / 2, y0, a + s.Gap / 2, x + fw - s.Gap / 2, y0 + t, b - s.Gap / 2); if (s.Handle) l.Bar("拉手", new V3(x + fw / 2 - 64, y0 - 20, (a + b) / 2), new V3(x + fw / 2 + 64, y0 - 20, (a + b) / 2), 12, 12); double bx = t + i * (cw + t) + 13, bw = cw - 26, bh = Math.Min(s.DrawerH - 50, 150), bd = Math.Floor((s.D - t - s.Back - 20) / 50) * 50, bz = z1 - t - (k + 1) * s.DrawerH + 25;
                l.Box("抽屉盒", bx, y0 + t, bz, bx + 12, y0 + t + bd, bz + bh); l.Box("抽屉盒", bx + bw - 12, y0 + t, bz, bx + bw, y0 + t + bd, bz + bh); l.Box("抽屉盒", bx + 12, y0 + t + bd - 12, bz, bx + bw - 12, y0 + t + bd, bz + bh); l.Box("抽屉盒", bx + 12, y0 + t, bz, bx + bw - 12, y0 + t + bd - 12, bz + 9);
            }
        if (s.Drawers > 0) { double bw = cw - 26, bh = Math.Min(s.DrawerH - 50, 150), bd = Math.Floor((s.D - t - s.Back - 20) / 50) * 50; int n = s.Drawers * s.Cols; c.Add(new Cut("抽屉面板", w / s.Cols - s.Gap, (z1 - drawZ) / s.Drawers - s.Gap, t, n)); c.Add(new Cut("抽屉侧板", bd, bh, 12, 2 * n)); c.Add(new Cut("抽屉尾板", bw - 24, bh, 12, n)); c.Add(new Cut("抽屉底板", bw - 24, bd - 12, 9, n)); }
        if (s.Doors > 0 && drawZ - fz > 60) { double dw = w / s.Doors; for (int i = 0; i < s.Doors; i++) { l.Box("柜门", i * dw + s.Gap / 2, y0, fz + s.Gap / 2, (i + 1) * dw - s.Gap / 2, y0 + t, drawZ - s.Gap / 2); if (s.Handle) { double hx = s.Doors > 1 && i % 2 == 1 ? i * dw + 45 : (i + 1) * dw - 45, hz = z1 < 1100 ? drawZ - 120 : (fz + drawZ) / 2; l.Bar("拉手", new V3(hx, y0 - 20, hz - 64), new V3(hx, y0 - 20, hz + 64), 12, 12); } } c.Add(new Cut("柜门", drawZ - fz - s.Gap, dw - s.Gap, t, s.Doors)); }
        if (s.Top > 0) { l.Box("台面", 0, y0 - 20, z1, w, 0, s.H); c.Add(new Cut("台面", w, s.D + 20, s.Top, 1)); } return (l, c);
    }
}
