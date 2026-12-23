using KaifaTools.Kit;

namespace KaifaTools.DoorWinMaker;

/// <summary>门窗分格与构造，mm。X 沿洞口宽（中心为 0），Y 垂直墙（0 是墙中线），Z 向上（0 是洞口底）。</summary>
internal static class DoorMath
{
    internal sealed class Set { public double W = 900, H = 2100, Fw = 50, Fd = 100, Leaf = 40, Stile = 100, Glass = 24, Trans; public int Style, Cols = 2, Rows = 1; public string Open = ""; public double Mull = 60; }
    public static readonly string[] Doors = { "单扇平开门", "双扇平开门", "子母门", "双扇推拉门", "百叶门", "单扇玻璃门", "双扇玻璃门", "双扇防火门（带观察窗）" };
    public static int Col(string k) => k switch { "玻璃" => Scene.Glass, "门扇" => Scene.Wood, "执手" => 0x55606B, _ => 0xD9DCE0 };
    private static V3 V(double x, double y, double z) => new V3(x, y, z);
    private static void B(BarList l, string k, double x0, double x1, double z0, double z1, double t, double y = 0) { if (x1 - x0 > 0.5 && z1 - z0 > 0.5) l.Box(k, x0, y - t / 2, z0, x1, y + t / 2, z1); }
    /// <summary>四边框，中间放面板。</summary>
    private static void Sash(BarList l, string frame, string fill, double x0, double x1, double z0, double z1, double w, double t, double ft, double y = 0) { B(l, frame, x0, x0 + w, z0, z1, t, y); B(l, frame, x1 - w, x1, z0, z1, t, y); B(l, frame, x0 + w, x1 - w, z0, z0 + w, t, y); B(l, frame, x0 + w, x1 - w, z1 - w, z1, t, y); B(l, fill, x0 + w, x1 - w, z0 + w, z1 - w, ft, y); }

    public static BarList Door(Set s)
    {
        var l = new BarList(); double w = s.W / 2, f = s.Fw, top = s.H - (s.Trans > 0 ? s.Trans : 0); if (s.W - 2 * f < 300 || top - f < 1000) throw new KitException("门太小，或亮子太高。"); B(l, "门框", -w, -w + f, 0, s.H, s.Fd); B(l, "门框", w - f, w, 0, s.H, s.Fd); B(l, "门框", -w + f, w - f, s.H - f, s.H, s.Fd);
        double zt = top - f; if (s.Trans > 0) { B(l, "门框", -w + f, w - f, top - f, top, s.Fd); B(l, "玻璃", -w + f, w - f, top, s.H - f, s.Glass); } double a = -w + f + 3, b = w - f - 3, g = 8;
        void Leaf(double x0, double x1, bool left, double y = 0)
        {
            double z1 = zt - 3; if (s.Style is 5 or 6) Sash(l, "门框", "玻璃", x0, x1, g, z1, Math.Min(s.Stile, 80), s.Leaf, s.Glass, y);
            else if (s.Style == 4) { B(l, "门扇", x0, x0 + s.Stile, g, z1, s.Leaf, y); B(l, "门扇", x1 - s.Stile, x1, g, z1, s.Leaf, y); B(l, "门扇", x0 + s.Stile, x1 - s.Stile, g, g + s.Stile, s.Leaf, y); B(l, "门扇", x0 + s.Stile, x1 - s.Stile, z1 - s.Stile, z1, s.Leaf, y); for (double z = g + s.Stile + 40; z < z1 - s.Stile - 20; z += 60) l.Bar("门扇", V(x0 + s.Stile, y, z), V(x1 - s.Stile, y, z), s.Leaf * 0.7, 12); }
            else if (s.Style == 7) { double c = left ? x1 - 220 : x0 + 220, vw = 100, v0 = z1 * 0.62, v1 = Math.Min(z1 - 200, v0 + 500); B(l, "门扇", x0, c - vw, g, z1, s.Leaf, y); B(l, "门扇", c + vw, x1, g, z1, s.Leaf, y); B(l, "门扇", c - vw, c + vw, g, v0, s.Leaf, y); B(l, "门扇", c - vw, c + vw, v1, z1, s.Leaf, y); B(l, "玻璃", c - vw, c + vw, v0, v1, s.Glass, y); }
            else B(l, "门扇", x0, x1, g, z1, s.Leaf, y); double hx = left ? x1 - 60 : x0 + 60; foreach (int k in new[] { -1, 1 }) { l.Rod("执手", V(hx, y + k * s.Leaf / 2, 1000), V(hx, y + k * (s.Leaf / 2 + 45), 1000), 20); l.Rod("执手", V(hx, y + k * (s.Leaf / 2 + 45), 1000), V(hx + (left ? -110 : 110), y + k * (s.Leaf / 2 + 45), 1000), 20); }
        }
        switch (s.Style) { case 0: case 4: case 5: Leaf(a, b, true); break; case 2: { double m = b - (b - a) * 0.32; Leaf(a, m - 2, true); Leaf(m + 2, b, false); break; } case 3: { double o = s.Leaf / 2 + 5; Leaf(a, 30, true, -o); Leaf(-30, b, false, o); break; } default: Leaf(a, -2, true); Leaf(2, b, false); break; }
        return l;
    }

    /// <summary>窗：Cols 列 Rows 行，Open 每格一个字：F 固定、P 平开、T 推拉、X 上悬，从左到右、从下到上，不够的按 F。Trans 是最上面一行的高（0 = 均分）。</summary>
    public static BarList Window(Set s)
    {
        var l = new BarList(); double w = s.W / 2, f = s.Fw, m = s.Mull / 2; double iw = s.W - 2 * f, ih = s.H - 2 * f; if (iw / s.Cols < 150 || ih / s.Rows < 150) throw new KitException("分格太密。"); B(l, "窗框", -w, -w + f, 0, s.H, s.Fd); B(l, "窗框", w - f, w, 0, s.H, s.Fd); B(l, "窗框", -w + f, w - f, 0, f, s.Fd); B(l, "窗框", -w + f, w - f, s.H - f, s.H, s.Fd);
        var zs = new List<double> { f }; if (s.Trans > 0 && s.Rows > 1) { double low = (ih - s.Trans) / (s.Rows - 1); if (low < 150) throw new KitException("最上面一行太高。"); for (int i = 1; i < s.Rows; i++) zs.Add(f + low * i); } else for (int i = 1; i < s.Rows; i++) zs.Add(f + ih * i / s.Rows); zs.Add(s.H - f); string op = s.Open.ToUpperInvariant().Replace(" ", "").Replace("/", "");
        char At(int c, int r) { int k = r * s.Cols + c; return k < op.Length ? op[k] : 'F'; } for (int r = 1; r < s.Rows; r++) B(l, "窗框", -w + f, w - f, zs[r] - m, zs[r] + m, s.Fd);
        for (int r = 0; r < s.Rows; r++) for (int c = 0; c < s.Cols; c++)
            {
                double x0 = -w + f + iw * c / s.Cols, x1 = -w + f + iw * (c + 1) / s.Cols, z0 = zs[r] + (r > 0 ? m : 0), z1 = zs[r + 1] - (r < s.Rows - 1 ? m : 0); char k = At(c, r); bool tl = k == 'T' && c > 0 && At(c - 1, r) == 'T', tr = k == 'T' && c < s.Cols - 1 && At(c + 1, r) == 'T'; if (c > 0 && !tl) B(l, "窗框", x0 - m, x0 + m, z0, z1, s.Fd); double a = x0 + (c > 0 ? tl ? -20 : m : 0), b = x1 - (c < s.Cols - 1 ? tr ? -20 : m : 0);
                if (k == 'F') B(l, "玻璃", a, b, z0, z1, s.Glass); else { Sash(l, "窗扇", "玻璃", a + 3, b - 3, z0 + 3, z1 - 3, Math.Min(55, (b - a) / 5), s.Leaf, s.Glass, k == 'T' ? (c % 2 == 0 ? -1 : 1) * (s.Leaf / 2 + 3) : 0); double hz = k == 'X' ? z0 + 25 : (z0 + z1) / 2, hx = k == 'X' ? (a + b) / 2 : c % 2 == 0 ? b - 28 : a + 28; l.Bar("执手", V(hx, -s.Leaf / 2 - 12, hz - (k == 'X' ? 0 : 60)), V(hx + (k == 'X' ? 60 : 0), -s.Leaf / 2 - 12, hz + (k == 'X' ? 0 : 60)), 18, 18); }
            }
        return l;
    }
}
