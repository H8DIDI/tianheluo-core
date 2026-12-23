using KaifaTools.Kit;

namespace KaifaTools.MepOptimize;

/// <summary>参数窗口有哪些项，以及怎么换成计算用的参数。不引用 Revit，截图测试直接用。</summary>
internal static class OptAsk
{
    public static Ask Make(string title, string intro) => new Ask(title, intro, "mep-optimize")
            .Checks("move", "哪些管线可以翻弯", Opt.Kinds.Skip(1).ToList(), true, 4).Bool("grav", "重力水管也可以翻弯（一般不勾，翻了会积水）", false).Text("ord", "让位次序（前面的不让）", new Opt().Order, true, "五种都写上，用逗号隔开。排在后面的给前面的让。").Choice("by", "先比什么", new[] { "先比专业，同专业再比大小", "先比大小，一样大再比专业" }).Bool("small", "小的让大的（不勾就是大的让小的）", true)
            .Num("gm", "管线之间净距 mm", 50, 0, 1000).Num("gs", "离梁、板、柱净距 mm", 50, 0, 1000).Bool("ins", "净距从保温外皮量", true)
            .Choice("ang", "翻弯角度", new[] { "45°", "30°", "60°", "90°" }).Choice("dir", "翻弯方向", Opt.Dirs).Num("max", "最多抬高或压低 mm", 1500, 50, 10000).Num("clr", "翻下来后管底离本层标高至少 mm", 2200, 0, 20000, "填 0 不限制。").Num("step", "抬压高度取整到 mm", 10, 1, 500)
            .Num("rad", "弯头半径是管径或高度的几倍", 1.5, 0.5, 5, "用来估算弯头占多长，斜段短了 Revit 接不上弯头。").Num("end", "离管端至少留 mm", 100, 0, 5000).Num("bt", "两处翻弯之间至少留 mm", 300, 0, 10000, "挤得更近就并成一处。").Num("len", "平段每米的代价", 0.5, 0, 10, "一个弯头算 1。填小一些，相邻几处更容易并成一处翻过去。")
            .Bool("rev", "该让的让不开时，换另一根让", true).Bool("swap", "同一级的管线试着对调次序，找更省的方案", true).Text("kw", "系统名含这些字算重力水管", new Opt().Gravity)
            .Choice("view", "预览", new[] { "调整后", "现状" });

    public static Opt Get(Ask a)
    {
        var o = new Opt { GapMep = a.N("gm"), GapStr = a.N("gs"), Angle = new[] { 45.0, 30, 60, 90 }[a.I("ang")], Radius = a.N("rad"), End = a.N("end"), Between = a.N("bt"), MaxD = a.N("max"), Step = a.N("step"), Clear = a.N("clr"), LenCost = a.N("len"), Prefer = a.I("dir"), SizeFirst = a.I("by") == 1, SmallYields = a.B("small"), Swap = a.B("swap"), Reverse = a.B("rev"), UseIns = a.B("ins"), Gravity = a.S("kw"), Order = a.S("ord"), Move = new HashSet<int>(a.L("move").Select(x => x + 1)) };
        if (a.B("grav")) o.Move.Add(0); return o;
    }
    /// <summary>参数没变就不用重算；切换预览不算变。</summary>
    public static string Key(Ask a) => string.Join("|", a.N("gm"), a.N("gs"), a.I("ang"), a.N("rad"), a.N("end"), a.N("bt"), a.N("max"), a.N("step"), a.N("clr"), a.N("len"), a.I("dir"), a.I("by"), a.B("small"), a.B("swap"), a.B("rev"), a.B("ins"), a.S("kw"), a.S("ord"), a.B("grav"), string.Join(",", a.L("move")));
}
