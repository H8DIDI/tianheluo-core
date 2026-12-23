namespace KaifaTools.Kit;

/// <summary>一根杆或一块板：毫米，Z 向上。H 为 0 表示圆杆，直径 W；否则是宽 W 高 H 的矩形杆。</summary>
internal readonly struct BarItem
{
    public readonly string Kind; public readonly V3 A, B; public readonly double W, H;
    public BarItem(string kind, V3 a, V3 b, double w, double h = 0) { Kind = kind; A = a; B = b; W = w; H = h; }
    public double Len => (B - A).Len;
}

/// <summary>杆件表：同一份数据画预览、生成模型、出工程量。不碰 Revit。</summary>
internal sealed class BarList : List<BarItem>
{
    public void Rod(string kind, V3 a, V3 b, double dia) { if ((b - a).Len > 1) Add(new BarItem(kind, a, b, dia)); }
    public void Bar(string kind, V3 a, V3 b, double w, double h) { if ((b - a).Len > 1) Add(new BarItem(kind, a, b, w, h)); }
    /// <summary>轴向对齐的方块。</summary>
    public void Box(string kind, double x0, double y0, double z0, double x1, double y1, double z1) => Bar(kind, new V3((x0 + x1) / 2, (y0 + y1) / 2, z0), new V3((x0 + x1) / 2, (y0 + y1) / 2, z1), x1 - x0, y1 - y0);
    /// <summary>断面的两个方向：第一个水平，第二个朝上；竖杆用 X、Y。</summary>
    public static (V3 U, V3 V) Axes(V3 d) { V3 t = d.Unit; if (Math.Abs(t.Z) > 0.999) return (new V3(1, 0, 0), new V3(0, 1, 0)); V3 u = new V3(-t.Y, t.X, 0).Unit; return (u, t.Cross(u)); }

    /// <summary>预览场景。杆太多时均匀抽掉一部分，免得拖慢窗口。</summary>
    public Scene Show(Func<string, int> color, string note, int max = 1500)
    {
        var s = new Scene { Note = note }; int k = Math.Max(1, (int)Math.Ceiling(Count / (double)max)), i = 0;
        foreach (var b in this) { if (i++ % k != 0) continue; var d = b.B - b.A; if (b.H <= 0) s.Cyl(color(b.Kind), b.A, b.B, b.W, 0, Count > 400 ? 5 : 8); else { var (u, v) = Axes(d); s.Prism(color(b.Kind), new[] { new[] { new P2(-b.W / 2, -b.H / 2), new P2(b.W / 2, -b.H / 2), new P2(b.W / 2, b.H / 2), new P2(-b.W / 2, b.H / 2) } }, b.A, u, v, d); } }
        if (k > 1) s.Note += $"杆件多，预览只画了 1/{k}。"; return s;
    }

    /// <summary>按种类汇总：种类、断面、根数、总长 m。</summary>
    public List<(string Kind, string Size, int N, double M)> Total() => this.GroupBy(b => (b.Kind, S: b.H <= 0 ? $"φ{b.W:0.#}" : $"{b.W:0.#}×{b.H:0.#}")).Select(g => (g.Key.Kind, g.Key.S, g.Count(), g.Sum(b => b.Len) / 1000)).ToList();
}
