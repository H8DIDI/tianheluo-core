using KaifaTools.Kit;

namespace THL.Plugins.ScheduleExcel;

/// <summary>窗口，不碰 Revit。</summary>
internal static class ScheduleBoard
{
    private const string Title = "明细表 ⇄ Excel";

    public static KitBoard Out(Action<KitBoard> load)
    {
        var b = new KitBoard(Title, "schedule-excel", ("明细表", 270), ("类别", 110), ("列数", 60), ("能改的列", 80)) { Size = new System.Drawing.Size(1040, 640), Empty = "这个项目里没有能导出的明细表", Xls = false };
        b.Part("导出").Bool("edit", "只导能改的列", false, "表格更窄，改起来不容易看错行。").Bool("open", "导出后直接打开 Excel", true).Bool("used", "不列明细表样板", true)
            .Part("在 Excel 里怎么改").Tip("第 2 行标着 RW 的列能改，RO 的改了也不会写回。第 1 列编号和前两行不要动；行可以排序、删除，列可以换位置。");
        b.Calc = x => One(x, load); b.Help(Clips); return b;
    }

    public static KitBoard In(string file, Action<KitBoard> load)
    {
        var b = new KitBoard(Title, "schedule-excel-in", ("明细表", 130), ("构件", 170), ("编号", 80), ("列", 110), ("现在是", 140), ("改成", 140), ("没写成的原因", 200)) { Size = new System.Drawing.Size(1120, 640), Empty = "这个 Excel 和模型里一样，没有要写回的", Xls = false };
        b.Calc = x => One(x, load); b.Help(Clips); return b;
    }

    private static IEnumerable<string> One(KitBoard b, Action<KitBoard> load) { yield return "正在读取…"; load(b); if (b.Head.Length == 0) b.Head = $"{b.Rows.Count} 张明细表　　勾选后导出，在 Excel 里改完再导回来"; }

    public static readonly Clip[] Clips =
    {
        new Clip("第一步：导出", "勾上要改的明细表，点右下角按钮，存成 Excel。", (s, t) =>
        {
            s.Row(0, "门明细表", t > 0.28f, t > 0.28f); s.Row(1, "窗明细表", false, false); s.Row(2, "房间明细表", false, false); s.Button("导出 1 张明细表", 130, 96, 130, t is > 0.6f and < 0.68f); s.Click(t, 0.28f, 32, 20); s.Click(t, 0.6f, 196, 107); s.Mouse(t, 0.05f, 200, 60, 0.25f, 32, 20, 0.57f, 196, 107); s.Done(t);
        }),
        new Clip("第二步：在 Excel 里改", "只改第二行标着 RW 的列，改完存盘。", (s, t) =>
        {
            string[] h = { "编号 RO", "宽度 RO", "备注 RW" }; for (int c = 0; c < 3; c++) { s.Text(h[c], 60 + c * 80, 20, c == 2 ? Stage.Blue : Stage.Mute, 10); for (int r = 0; r < 3; r++) { s.Frame(c == 2 && r == 1 && t > 0.3f ? Stage.Blue : Stage.Gray, 22 + c * 80, 32 + r * 24, 76, 20); s.Text(c == 0 ? "35" + r : c == 1 ? "900" : r == 1 && t > 0.55f ? "甲级防火" : "", 60 + c * 80, 42 + r * 24, Stage.Ink, 10); } } s.Click(t, 0.3f, 220, 66); s.Mouse(t, 0.05f, 120, 112, 0.27f, 220, 66);
        }),
        new Clip("第三步：导回来", "点「导入改好的 Excel」，看清每一处改动，勾好再写回；写错了 Ctrl+Z。", (s, t) =>
        {
            s.Row(0, "M0921  备注：空 → 甲级防火", true, t > 0.6f); s.Row(1, "M1021  备注：空 → 乙级防火", true, t > 0.6f); s.Button("写回 2 处改动", 130, 96, 130, t is > 0.5f and < 0.58f); s.Click(t, 0.5f, 196, 107); s.Mouse(t, 0.1f, 60, 90, 0.46f, 196, 107); s.Done(t);
        }),
    };
}
