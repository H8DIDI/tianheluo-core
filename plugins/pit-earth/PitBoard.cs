using KaifaTools.Kit;

namespace KaifaTools.PitEarth;

/// <summary>要挖的一处，单位英尺。来自基础：Hull 是平面外轮廓，Bottom 是构件底；来自轮廓线：Lines 为真，坑底标高用填的。</summary>
internal sealed class Dug { public string Name = ""; public List<long> Ids = new List<long>(); public List<P2> Hull = new List<P2>(); public double Bottom; public bool Lines; public Func<double, double> Below = _ => 0; }

/// <summary>窗口和计算，不碰 Revit。</summary>
internal static class PitBoard
{
    private const double M3 = 0.028316846592, M2 = 0.09290304, Mt = 0.3048;

    public static KitBoard Make(string title, List<Dug> src, List<string> bad, Tin? tin, double top, List<Pit> pits)
    {
        bool lines = src.Any(d => d.Lines), solid = src.Any(d => !d.Lines);
        var b = new KitBoard(title, "pit-earth", ("基坑", 190), ("坑底面积 m²", 90), ("上口面积 m²", 90), ("坑底标高 m", 80), ("地面标高 m", 80), ("最大挖深 m", 80), ("挖方 m³", 80), ("地下结构 m³", 84)) { Checks = false, Empty = "还没选要挖的地方。点下面的「选基础、集水井」或「选坑底轮廓线」去图上选。" };
        b.Choice("g", "自然地面", tin != null ? new[] { "用模型里的地形", "填一个标高" } : new[] { "填一个标高" }, 0, tin != null ? "" : "项目里没有地形。").Num("gz", "地面标高 m", 0).When(x => tin == null || x.I("g") == 1);
        b.Num("bz", "坑底标高 m", -3).When(_ => lines).Num("pad", "构件底再往下挖 mm", 100, 0, 5000, "垫层厚度等。").When(_ => solid);
        b.Num("w", "工作面宽 mm", 300, 0, 5000).Num("s", "放坡系数 k（1:k）", 0.33, 0, 5, "0 是直壁不放坡。").Num("ks", "可松性系数", 1.2, 1, 2, "外运虚方 = 挖方 × 这个系数。").Num("cell", "计算网格 mm", 250, 20, 5000, "越小越准，也越慢。");
        b.View = x => PitPreview.Make(lines && !solid ? (x.N("gz") - x.N("bz")) * 1000 : 2000 + x.N("pad"), x.N("w"), x.N("s"), x.N("ks"), solid);
        b.Calc = x => Go(x, src, bad, tin, top, pits); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, List<Dug> src, List<string> bad, Tin? tin0, double topo, List<Pit> pits)
    {
        pits.Clear(); if (src.Count == 0) { if (bad.Count > 0) b.Note = string.Join("；", bad.Take(3)); yield break; }
        var tin = b.I("g") == 0 ? tin0 : null; double gz = b.N("gz") / Mt, w = Ft(b.N("w")), sl = b.N("s"); var err = bad.ToList();
        foreach (var d in src) pits.Add(new Pit { Name = d.Name, Base = w > 0 ? Grow(d.Hull, w) : d.Hull, Bottom = d.Lines ? b.N("bz") / Mt : d.Bottom - Ft(b.N("pad")), Slope = sl });
        double reach = Math.Max(0, (tin == null ? gz : topo) - pits.Min(p => p.Bottom)); if (reach <= 0) throw new KitException("坑底都在自然地面以上，没有挖方。请看看左边的标高。");
        double cell = Ft(b.N("cell")), area = pits.Sum(p => (p.Base.Max(q => q.X) - p.Base.Min(q => q.X) + 2 * reach * sl) * (p.Base.Max(q => q.Y) - p.Base.Min(q => q.Y) + 2 * reach * sl)); if (area / (cell * cell) > 6e5) { cell = Math.Sqrt(area / 6e5); err.Add($"范围大，网格自动放大到 {cell * Mt * 1000:0} mm"); }
        yield return "正在逐点算挖方…";
        int miss = PitMath.Dig(pits, tin is null ? _ => gz : tin.Z, cell, reach); double dig = pits.Sum(p => p.Vol) * M3, body = 0;
        for (int i = 0; i < pits.Count; i++)
        {
            var p = pits[i]; p.Fill = src[i].Below(tin is null ? gz : p.AvgZ); body += p.Fill * M3;
            b.Rows.Add(new BoardRow(src[i].Ids, p.Name, Math.Round(Math.Abs(Geo.Area(p.Base)) * M2, 2), Math.Round(p.Area * M2, 2), Math.Round(p.Bottom * Mt, 3), Math.Round(p.AvgZ * Mt, 3), Math.Round(p.MaxDepth * Mt, 2), Math.Round(p.Vol * M3, 2), Math.Round(p.Fill * M3, 2)) { Warn = p.Vol <= 0 });
            yield return $"正在扣地下结构，{i + 1} / {pits.Count}…";
        }
        b.Head = $"{pits.Count} 个坑　　挖方 {dig:0.0} m³　　外运虚方 {dig * b.N("ks"):0.0} m³" + (src.Any(d => !d.Lines) ? $"　　回填约 {Math.Max(0, dig - body):0.0} m³（没扣垫层）" : "");
        if (miss > 0) err.Add("有的坑超出地形范围，超出部分没算"); b.Note = string.Join("；", err.Take(4));
    }

    private static double Ft(double mm) => mm / 304.8;
    /// <summary>外扩轮廓；圆形等点很多的先抽稀，免得偏移后自相交。</summary>
    private static List<P2> Grow(List<P2> p, double w) { var q = new List<P2>(); foreach (var v in p) if (q.Count == 0 || (v - q[q.Count - 1]).Len > w * 0.05) q.Add(v); return Geo.Offset(q.Count >= 3 ? q : p, w); }

    public static readonly Clip[] Clips =
    {
        new Clip("先选要挖的地方", "点「选基础、集水井」，去图上框选，回来就有结果。", (s, t) =>
        {
            for (int i = 0; i < 3; i++) s.Box(t > 0.55f ? Stage.Blue : Stage.Gray, 60 + i * 60, 30, 36, 26); s.Drag(44, 16, 228, 74, Stage.Ease(t, 0.15f, 0.5f)); if (t > 0.65f) s.Text("挖方 186 m³", 140, 100, Stage.Blue, 13);
        }),
        new Clip("放坡和工作面", "系数越大，坡越缓，挖得越多；工作面是给人站的地方。", (s, t) =>
        {
            float k = 10 + 44 * Stage.Ease(t, 0.2f, 0.75f); s.Pipe(Stage.Gray, 3, 10, 24, 80 - k, 24); s.Pipe(Stage.Gray, 3, 200 + k, 24, 270, 24); s.Pipe(Stage.Blue, 3, 80 - k, 24, 80, 92); s.Pipe(Stage.Blue, 3, 80, 92, 200, 92); s.Pipe(Stage.Blue, 3, 200, 92, 200 + k, 24); s.Box(Stage.Gray, 100, 68, 80, 22); s.Text("1 : " + (0.1 + 0.6 * Stage.Ease(t, 0.2f, 0.75f)).ToString("0.0"), 140, 44, Stage.Blue, 12);
        }),
        new Clip("生成坑面看一看", "点「生成坑面」，模型里出现坑的形状；不要了点「删除坑面」。", (s, t) =>
        {
            if (t > 0.5f) { s.Pipe(Stage.Blue, 4, 60, 24, 90, 76); s.Pipe(Stage.Blue, 4, 90, 76, 190, 76); s.Pipe(Stage.Blue, 4, 190, 76, 220, 24); } else s.Dash(Stage.Gray, 2, 40, 24, 240, 24); s.Button("生成坑面", 96, 96, 88, t is > 0.42f and < 0.5f); s.Click(t, 0.42f, 140, 107); s.Mouse(t, 0.1f, 240, 60, 0.4f, 140, 107);
        }),
    };
}
