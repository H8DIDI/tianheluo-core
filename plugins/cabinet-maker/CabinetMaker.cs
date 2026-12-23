using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.CabinetMaker;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按参数生成板式柜体族，同时出开料单。</summary>
public class CabinetMakerCommand : KitCommand
{
    protected override string Title => "柜体生成与开料";
    private static readonly (string N, double W, double D, double H, double Kick, double Top, int Door, int Shelf, int Draw, int Col)[] Pre = { ("地柜（带台面）", 900, 580, 850, 100, 40, 2, 1, 0, 1), ("吊柜", 900, 350, 700, 0, 0, 2, 1, 0, 1), ("抽屉柜", 600, 580, 850, 100, 40, 0, 0, 4, 1), ("衣柜", 1800, 600, 2400, 80, 0, 4, 2, 2, 2), ("书柜（开放）", 1200, 350, 2200, 80, 0, 0, 5, 0, 2), ("文件柜", 900, 400, 1800, 50, 0, 2, 4, 0, 1) };

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "先选一种当起点，尺寸下一步都能改。", Pre.Select(x => x.N).ToArray()); if (m < 0) return; var q = Pre[m]; var a = new Ask(Title, q.N + "。生成的族会载入项目，开料单可以直接给「板材排料」用。", "cabinet-" + m).Text("n", "名称", q.N.Split('（')[0] + $"-{q.W:0}", true).Num("w", "宽 mm", q.W, 200, 6000).Num("d", "深 mm", q.D, 150, 1500).Num("h", "总高 mm", q.H, 200, 3500).Num("t", "板厚 mm", 18, 9, 40).Num("bk", "背板厚 mm", 9, 3, 25).Num("k", "踢脚高 mm", q.Kick, 0, 400).Num("tp", "台面厚 mm（0 = 没有）", q.Top, 0, 100).Num("col", "竖向分几格", q.Col, 1, 8).Num("dr", "柜门扇数", q.Door, 0, 12).Num("sh", "每格层板数", q.Shelf, 0, 12).Num("dw", "每格抽屉数（在上部）", q.Draw, 0, 8).Num("dh", "抽屉高 mm", 180, 80, 500).Num("gp", "门缝 mm", 3, 0, 20).Bool("hd", "画拉手", true).Num("cnt", "做几个（开料单用）", 1, 1, 1000);
        CabinetMath.Set S() => new CabinetMath.Set { W = a.N("w"), D = a.N("d"), H = a.N("h"), T = a.N("t"), Back = a.N("bk"), Kick = a.N("k"), Top = a.N("tp"), Cols = (int)a.N("col"), Doors = (int)a.N("dr"), Shelves = (int)a.N("sh"), Drawers = (int)a.N("dw"), DrawerH = a.N("dh"), Gap = a.N("gp"), Handle = a.B("hd") };
        a.Preview(_ => { var (l, cu) = CabinetMath.Make(S()); return l.Show(CabinetMath.Col, $"{cu.Sum(x => x.N)} 块板，{cu.Sum(x => x.L * x.W * x.N) / 1e6:0.00} m²。"); }); if (!a.Show()) return; var (bl, cut) = CabinetMath.Make(S()); int n = (int)a.N("cnt"); string tpl = FamilyKit.Template(c, "公制橱柜", "Metric Casework", "公制常规模型", "Metric Generic Model"); var f = FamilyKit.Make(c, tpl, a.S("n"), fd => FamilyKit.Put(fd, bl, CabinetMath.Col));
        var heads = new[] { "板件", "长 mm", "宽 mm", "厚 mm", "数量", "面积 m²" }; var rows = cut.Select(x => new object[] { x.Name, Math.Round(x.L, 1), Math.Round(x.W, 1), x.T, x.N * n, Math.Round(x.L * x.W * x.N * n / 1e6, 3) }).ToList(); Sheet.View(Title, $"族「{f.Name}」已载入项目。下面是 {n} 个柜子的开料单，没有扣封边。", heads, rows);
        if (c.SaveFile("Excel|*.xlsx|排料用表格|*.csv", a.S("n") + " 开料单.xlsx") is { } fn) { if (fn.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) File.WriteAllText(fn, "名称,宽,高,数量\r\n" + string.Join("\r\n", rows.Select(r => $"{r[0]}({r[3]}厚),{r[1]},{r[2]},{r[4]}")), new UTF8Encoding(true)); else Xlsx.Write(fn, ("开料单", heads, rows)); }
        var sym = FamilyKit.Types(f).FirstOrDefault(); if (sym != null) try { c.Ui.PromptForFamilyInstancePlacement(sym); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
    }
}
