namespace KaifaTools.Kit;

/// <summary>预览用的三维点，毫米，Z 向上。</summary>
internal readonly struct V3
{
    public readonly double X, Y, Z;
    public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
    public static V3 operator +(V3 a, V3 b) => new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator *(V3 a, double k) => new V3(a.X * k, a.Y * k, a.Z * k);
    public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public V3 Cross(V3 b) => new V3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Len => Math.Sqrt(Dot(this));
    public V3 Unit { get { double l = Len; return l < 1e-12 ? new V3(0, 0, 1) : this * (1 / l); } }
}

/// <summary>参数窗口里的三维预览场景：一堆平面多边形（可带孔）。不碰 Revit，可离线测试。</summary>
internal sealed class Scene
{
    internal sealed class Face { public V3[][] Loops = Array.Empty<V3[]>(); public int Color; }
    public readonly List<Face> Faces = new List<Face>();
    /// <summary>预览下面的一行说明。</summary>
    public string Note = "";
    /// <summary>默认视角：iso 轴测、front 正面、side 侧面、top 俯视。</summary>
    public string View = "iso";
    public const int Steel = 0x7D8AA3, Concrete = 0xB4B4AE, Pipe = 0x2E8B5F, Rebar = 0xB5533C, Wood = 0xC49A63, Glass = 0x9CC3DC, Earth = 0xA98B62, Accent = 0xE0912F, Rebar2 = 0x3C6FB5;

    public Scene Poly(int color, params V3[] p) { if (p.Length > 2) Faces.Add(new Face { Loops = new[] { p }, Color = color }); return this; }
    public Scene Loops(int color, IEnumerable<V3[]> loops) { var l = loops.ToArray(); if (l.Length > 0 && l[0].Length > 2) Faces.Add(new Face { Loops = l, Color = color }); return this; }

    /// <summary>把平面环（第一条外轮廓，其余是孔）沿 dir 拉伸：点 = o + u·X + v·Y。</summary>
    public Scene Prism(int color, IEnumerable<IList<P2>> loops, V3 o, V3 u, V3 v, V3 dir)
    {
        var a = loops.Select(l => l.Select(p => o + u * p.X + v * p.Y).ToArray()).ToList(); Loops(color, a); Loops(color, a.Select(l => l.Select(p => p + dir).ToArray()));
        foreach (var l in a) for (int i = 0; i < l.Length; i++) { V3 p = l[i], q = l[(i + 1) % l.Length]; Poly(color, p, q, q + dir, p + dir); }
        return this;
    }
    /// <summary>平面轮廓从 z0 拉到 z1。</summary>
    public Scene Slab(int color, IList<P2> loop, double z0, double z1) => Prism(color, new[] { loop }, new V3(0, 0, z0), new V3(1, 0, 0), new V3(0, 1, 0), new V3(0, 0, z1 - z0));
    public Scene Box(int color, double x0, double y0, double z0, double x1, double y1, double z1) => Slab(color, new[] { new P2(x0, y0), new P2(x1, y0), new P2(x1, y1), new P2(x0, y1) }, z0, z1);

    private static (V3 U, V3 V) Axes(V3 d) { V3 t = d.Unit, u = (Math.Abs(t.Z) > 0.99 ? new V3(1, 0, 0) : new V3(0, 0, 1).Cross(t)).Unit; return (u, t.Cross(u)); }
    /// <summary>矩形断面的杆：b 水平宽，h 竖直高。</summary>
    public Scene Bar(int color, V3 a, V3 b, double w, double h) { var d = b - a; if (d.Len < 1e-6) return this; var (u, v) = Axes(d); return Prism(color, new[] { new[] { new P2(-w / 2, -h / 2), new P2(w / 2, -h / 2), new P2(w / 2, h / 2), new P2(-w / 2, h / 2) } }, a, u, v, d); }
    /// <summary>圆杆、圆管（inner 大于 0 时两端能看到孔）。</summary>
    public Scene Cyl(int color, V3 a, V3 b, double dia, double inner = 0, int n = 14)
    {
        var d = b - a; if (d.Len < 1e-6 || dia <= 0) return this; var (u, v) = Axes(d); IList<P2> C(double r) => Enumerable.Range(0, n).Select(i => new P2(r * Math.Cos(2 * Math.PI * i / n), r * Math.Sin(2 * Math.PI * i / n))).ToList();
        return Prism(color, inner > 0 && inner < dia ? new[] { C(dia / 2), C(inner / 2) } : new[] { C(dia / 2) }, a, u, v, d);
    }

    public (V3 Lo, V3 Hi) Bounds()
    {
        double a = double.MaxValue, b = a, c = a, d = double.MinValue, e = d, f = d;
        foreach (var x in Faces) foreach (var l in x.Loops) foreach (var p in l) { a = Math.Min(a, p.X); b = Math.Min(b, p.Y); c = Math.Min(c, p.Z); d = Math.Max(d, p.X); e = Math.Max(e, p.Y); f = Math.Max(f, p.Z); }
        return Faces.Count == 0 ? (new V3(0, 0, 0), new V3(1, 1, 1)) : (new V3(a, b, c), new V3(d, e, f));
    }
}

/// <summary>把场景画成像素：透视、深度缓冲、平面着色。纯计算。</summary>
internal static class Render
{
    public const double Tan = 0.3153;      // 视场角 35° 的一半的正切

    /// <summary>从这个角度看，整个场景刚好放进 w×h 画面需要离目标点多远。</summary>
    public static double Dist(Scene s, V3 target, int w, int h, double yaw, double pitch)
    {
        double ya = yaw * Math.PI / 180, pi = pitch * Math.PI / 180, f = Math.Min(w, h) / 2.0 / Tan, d = 1; var back = new V3(Math.Cos(pi) * Math.Cos(ya), Math.Cos(pi) * Math.Sin(ya), Math.Sin(pi)); V3 rt = new V3(-Math.Sin(ya), Math.Cos(ya), 0), up = rt.Cross(back * -1);
        foreach (var face in s.Faces) foreach (var l in face.Loops) foreach (var p in l) { V3 c = p - target; double b = c.Dot(back); d = Math.Max(d, b * 1.1 + Math.Max(Math.Abs(c.Dot(rt)) * f / (0.45 * w), Math.Abs(c.Dot(up)) * f / (0.45 * h))); }
        return d;
    }

    public static int[] Draw(Scene s, int w, int h, V3 target, double dist, double yaw, double pitch)
    {
        var pix = new int[w * h]; var dep = new double[w * h];
        for (int y = 0; y < h; y++) { double t = (double)y / Math.Max(1, h - 1); int r = (int)(250 - 32 * t), g = (int)(251 - 27 * t), b = (int)(253 - 21 * t), c = unchecked((int)0xFF000000) | r << 16 | g << 8 | b; for (int x = 0; x < w; x++) pix[y * w + x] = c; }
        double ya = yaw * Math.PI / 180, pi = pitch * Math.PI / 180;
        var back = new V3(Math.Cos(pi) * Math.Cos(ya), Math.Cos(pi) * Math.Sin(ya), Math.Sin(pi));      // 从目标指向眼睛
        V3 eye = target + back * dist, fw = back * -1, rt = new V3(-Math.Sin(ya), Math.Cos(ya), 0), up = rt.Cross(fw);
        double f = Math.Min(w, h) / 2.0 / Tan, near = dist * 0.01; V3 l1 = new V3(-0.45, -0.75, 1).Unit, l2 = new V3(0.9, 0.35, 0.25).Unit;
        var xs = new List<double>();
        foreach (var face in s.Faces)
        {
            var o = face.Loops[0]; V3 n = default; for (int i = 0; i < o.Length; i++) { V3 p = o[i] - o[0], q = o[(i + 1) % o.Length] - o[0]; n += p.Cross(q); }
            if (n.Len < 1e-9) continue; n = n.Unit; double side = n.Dot(eye - o[0]); if (Math.Abs(side) < 1e-9) continue; if (side < 0) n *= -1;
            // 屏幕上 1/深度 是线性的：1/z = (n·方向) / (n·(点 - 眼睛))
            double D = n.Dot(o[0] - eye), nr = n.Dot(rt), nu = n.Dot(up), nf = n.Dot(fw); bool clip = false; double y0 = double.MaxValue, y1 = double.MinValue; var pr = new P2[face.Loops.Length][];
            for (int k = 0; k < pr.Length && !clip; k++) { pr[k] = new P2[face.Loops[k].Length]; for (int i = 0; i < pr[k].Length; i++) { V3 c = face.Loops[k][i] - eye; double z = c.Dot(fw); if (z < near) { clip = true; break; } var q = new P2(w / 2.0 + c.Dot(rt) / z * f, h / 2.0 - c.Dot(up) / z * f); pr[k][i] = q; y0 = Math.Min(y0, q.Y); y1 = Math.Max(y1, q.Y); } }
            if (clip) continue;
            double lit = 0.42 + 0.5 * Math.Max(0, n.Dot(l1)) + 0.22 * Math.Max(0, n.Dot(l2)); int cr = Mul(face.Color >> 16, lit), cg = Mul(face.Color >> 8, lit), cb = Mul(face.Color, lit), col = unchecked((int)0xFF000000) | cr << 16 | cg << 8 | cb;
            for (int y = Math.Max(0, (int)Math.Ceiling(y0 - 0.5)); y <= Math.Min(h - 1, (int)Math.Floor(y1 - 0.5)); y++)
            {
                double sy = y + 0.5; xs.Clear(); foreach (var l in pr) for (int i = 0; i < l.Length; i++) { P2 a = l[i], b = l[(i + 1) % l.Length]; if (a.Y > sy == b.Y > sy) continue; xs.Add(a.X + (b.X - a.X) * (sy - a.Y) / (b.Y - a.Y)); }
                if (xs.Count < 2) continue; xs.Sort(); double vy = (h / 2.0 - sy) / f, basez = (nu * vy + nf) / D, dz = nr / f / D;
                for (int k = 0; k + 1 < xs.Count; k += 2)
                    for (int x = Math.Max(0, (int)Math.Ceiling(xs[k] - 0.5)); x <= Math.Min(w - 1, (int)Math.Floor(xs[k + 1] - 0.5)); x++) { double iz = basez + dz * (x + 0.5 - w / 2.0); int at = y * w + x; if (iz > dep[at]) { dep[at] = iz; pix[at] = col; } }
            }
        }
        return pix;
    }
    private static int Mul(int c, double k) => Math.Min(255, (int)((c & 255) * k));
}
