using KaifaTools.Kit;

namespace KaifaTools.CircuitKit;

internal enum Job { New, Move, Count, Wire, Select }

/// <summary>窗口，不碰 Revit。</summary>
internal static class CircuitBoard
{
    private static readonly string[] Jobs = { "给设备建回路，接到配电箱", "把回路换到另一个配电箱", "把设备种类和数量写进回路", "在平面图上画导线", "选中回路里的全部设备" };
    public static readonly string[] Group = { "全部接成一条", "按位置就近分，每条限个数", "按族类型分开" };

    public static KitBoard Make(string title, int first, IList<string> panels, IList<string> ps, IList<string> wires, string wireWhy, Action<KitBoard, Job> load)
    {
        var b = new KitBoard(title, "circuit-kit", ("配电箱", 90), ("回路号", 60), ("负荷名称", 95), ("设备数", 60), ("设备", 185), ("做完会变成", 220)) { Size = new System.Drawing.Size(1200, 680) };
        Func<KitBoard, bool> At(params Job[] j) => x => j.Contains((Job)x.I("job"));
        b.Choice("job", "要做什么", Jobs, first)
            .Choice("g", "怎么分回路", Group, 1).When(At(Job.New)).Num("n", "每条最多几个设备", 10, 1, 500).When(x => x.I("job") == 0 && x.I("g") == 1).Choice("p", "接到哪个配电箱", new[] { "先不接" }.Concat(panels).ToList()).When(At(Job.New)).Text("name", "负荷名称", "", "可以空着。").When(At(Job.New))
            .Choice("to", "换到哪个配电箱", panels.Count > 0 ? panels : new[] { "（项目里没有配电箱）" }, 0, "电压不合适、箱里没空位的回路保持原样。").When(At(Job.Move))
            .Choice("by", "设备名字取", new[] { "族名称", "类型名称", "类别名称" }).When(At(Job.Count)).Combo("par", "写进回路的哪个参数", ps, ps.Contains("注释") ? "注释" : ps.FirstOrDefault() ?? "").When(At(Job.Count)).Bool("over", "已经有内容的也覆盖", false).When(At(Job.Count))
            .Choice("t", "导线类型", wires.Count > 0 ? wires : new[] { "（项目里没有导线类型）" }).When(At(Job.Wire)).Choice("k", "画成", new[] { "圆弧", "直线" }).When(At(Job.Wire)).Num("bend", "圆弧鼓出 %", 15, 1, 50).When(x => x.I("job") == 3 && x.I("k") == 0).Bool("home", "连到配电箱（箱子在这个视图里时）", false).When(At(Job.Wire)).Tip("从离配电箱最近的设备开始，依次连到下一个最近的。只连当前视图里看得见的设备。").When(At(Job.Wire));
        b.Calc = x => Go(x, wireWhy, load); b.Help(Clips); return b;
    }

    private static IEnumerable<string> Go(KitBoard b, string wireWhy, Action<KitBoard, Job> load)
    {
        var j = (Job)b.I("job"); if (j == Job.Wire && wireWhy.Length > 0) throw new KitException(wireWhy);
        yield return "正在读回路…"; b.Empty = j == Job.New ? "没有能建回路的设备。点「去图上选设备」，框选灯具、插座等。" : "没有电气回路。点「去图上选设备」换一批，或先选「给设备建回路」。"; load(b, j);
    }

    public static string Button(Job j, int n) => j switch { Job.New => $"建 {n} 条回路", Job.Move => $"换 {n} 条回路", Job.Count => $"写进 {n} 条回路", Job.Wire => $"画 {n} 条回路的导线", _ => $"选中 {n} 条回路的设备" };

    public static readonly Clip[] Clips =
    {
        new Clip("框选设备，自动分回路", "点「去图上选设备」框选灯具，按位置就近分好组，看着合适再建。", (s, t) =>
        {
            for (int i = 0; i < 8; i++) { float x = 60 + i % 4 * 52, y = 28 + i / 4 * 40; s.Dot(t > 0.6f ? i % 4 < 2 ? Stage.Blue : Stage.Ink : Stage.Gray, x, y, 8); }
            s.Drag(40, 10, 238, 88, Stage.Ease(t, 0.1f, 0.4f)); if (t > 0.6f) { s.Text("回路 1", 86, 102, Stage.Blue, 11); s.Text("回路 2", 190, 102, Stage.Ink, 11); }
        }),
        new Clip("换箱：先看再做", "「做完会变成」那一列写着结果，不想动的把勾去掉。", (s, t) =>
        {
            bool on = t > 0.6f; for (int i = 0; i < 3; i++) s.Row(i, (on && i != 1 ? "AL2" : "AL1") + "  回路 " + (i + 1), !(i == 1 && t > 0.25f), on && i != 1); s.Button("换 2 条回路", 150, 96, 110, t is > 0.52f and < 0.6f); s.Click(t, 0.25f, 32, 40); s.Click(t, 0.52f, 206, 107); s.Mouse(t, 0.03f, 200, 60, 0.22f, 32, 40, 0.48f, 206, 107); s.Done(t);
        }),
        new Clip("画导线", "打开平面图，选圆弧或直线，按最近的顺序连起来。", (s, t) =>
        {
            float[] x = { 40, 100, 160, 220 }; for (int i = 0; i < 3; i++) { float k = Stage.Ease(t, 0.15f + i * 0.2f, 0.33f + i * 0.2f); if (k > 0) { var p = new List<float>(); for (int n = 0; n <= 12; n++) { float u = k * n / 12; p.Add(x[i] + 60 * u); p.Add(70 - 60 * u * (1 - u)); } s.Pipe(Stage.Blue, 2.5f, p.ToArray()); } } foreach (float v in x) s.Dot(Stage.Ink, v, 70, 7); s.Done(t);
        }),
    };
}
