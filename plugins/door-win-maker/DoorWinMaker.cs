using Autodesk.Revit.DB;
using KaifaTools.DoorWinMaker;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按样式和分格生成门窗族，载入项目；能把表里的一批尺寸一次做完。</summary>
public class DoorWinMakerCommand : KitCommand
{
    protected override string Title => "门窗族生成";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "用 Revit 自带的门、窗族样板来做，生成的族能插到墙上开洞。", "做门族", "做窗族（自己定分格）"); if (m < 0) return; var a = new Ask(Title, "尺寸表一行一个：编号 宽 高。右边预览第一行。", "door-win-" + m); if (m == 0) a.Choice("st", "样式", DoorMath.Doors); a.Memo("tb", "尺寸表：编号 宽 高", m == 0 ? "M0921 900 2100\nM1021 1000 2100" : "C1515 1500 1500\nC1815 1800 1500", 5);
        if (m == 1) a.Num("c", "列数", 2, 1, 8).Num("r", "行数", 2, 1, 6).Text("op", "每格开启：F 固定、P 平开、T 推拉、X 上悬（从左到右、从下到上）", "TT FF").Num("sill", "窗台高 mm", 900, 0, 3000); a.Num("tr", m == 0 ? "亮子高 mm（0 = 没有）" : "最上面一行高 mm（0 = 均分）", m == 0 ? 0 : 400, 0, 3000).Num("fw", "框宽 mm", 50, 20, 200).Num("fd", "框厚 mm（垂直墙方向）", m == 0 ? 100 : 70, 20, 500).Num("lf", "扇厚 mm", 40, 15, 100).Num("gl", "玻璃厚 mm", m == 0 ? 10 : 24, 3, 60).Bool("tp", "一起保存 rfa 文件到文件夹", false);
        List<(string N, double W, double H)> Tb() => a.Lines("tb").Select(s => { var p = s.Split(new[] { ' ', '\t', ',', '，' }, StringSplitOptions.RemoveEmptyEntries); return p.Length >= 3 && Csv.Num(p[1], out double w) && Csv.Num(p[2], out double h) && w > 0 && h > 0 ? (p[0], w, h) : throw new KitException($"尺寸表这行看不懂：{s}"); }).ToList();
        BarList Make((string N, double W, double H) z) { var s = new DoorMath.Set { W = z.W, H = z.H, Fw = a.N("fw"), Fd = a.N("fd"), Leaf = a.N("lf"), Glass = a.N("gl"), Trans = a.N("tr") }; if (m == 0) { s.Style = a.I("st"); return DoorMath.Door(s); } s.Cols = (int)a.N("c"); s.Rows = (int)a.N("r"); s.Open = a.S("op"); return DoorMath.Window(s); }
        a.Preview(_ => { var t = Tb(); if (t.Count == 0) throw new KitException("尺寸表是空的。"); return Make(t[0]).Show(DoorMath.Col, $"{t[0].N}，共 {t.Count} 个尺寸。"); }); if (!a.Show()) return; var tb = Tb(); if (tb.Count == 0) throw new KitException("尺寸表是空的。"); foreach (var z in tb) Make(z);
        string? dir = null; if (a.B("tp")) { var f = c.SaveFile("族文件|*.rfa", tb[0].N + ".rfa"); if (f is null) return; dir = System.IO.Path.GetDirectoryName(f); } string tpl = m == 0 ? FamilyKit.Template(c, "公制门", "Metric Door", "Door") : FamilyKit.Template(c, "公制窗", "Metric Window", "Window"); var ok = new List<string>(); var bad = new List<string>();
        foreach (var z in tb) try
            {
                FamilyKit.Make(c, tpl, z.N, fd =>
                {
                    if (!FamilyKit.SetMm(fd, z.W, "宽度", "Width") | !FamilyKit.SetMm(fd, z.H, "高度", "Height")) throw new KitException("样板里没有「宽度」「高度」参数，请选门或窗的样板"); if (m == 1) FamilyKit.SetMm(fd, a.N("sill"), "默认窗台高度", "Default Sill Height"); fd.Regenerate(); double z0 = m == 1 ? FamilyKit.GetMm(fd, "默认窗台高度", "Default Sill Height") ?? 0 : 0, y = WallMid(fd); var up = new V3(0, y, z0); var l = new BarList(); foreach (var b in Make(z)) l.Add(new BarItem(b.Kind, b.A + up, b.B + up, b.W, b.H)); FamilyKit.Put(fd, l, DoorMath.Col);
                }, dir is null ? null : System.IO.Path.Combine(dir, z.N + ".rfa")); ok.Add(z.N);
            }
            catch (Exception ex) when (ex is KitException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add(z.N + "：" + ex.Message.Split('\n')[0]); }
        if (ok.Count == 0) throw new KitException("没有做成。\n" + string.Join("\n", bad.Take(5))); c.Done($"做好并载入了 {ok.Count} 个族：{string.Join("、", ok.Take(8))}。在「{(m == 0 ? "门" : "窗")}」里就能找到。每个族是固定尺寸，换尺寸请再生成一个。", bad);
    }

    /// <summary>样板里那面墙的中线在 Y 方向的位置。</summary>
    private static double WallMid(Document fd) => new FilteredElementCollector(fd).OfClass(typeof(Wall)).Cast<Wall>().Select(w => (w.Location as LocationCurve)?.Curve).Where(x => x != null).Select(x => x!.Evaluate(0.5, true).Y * K.Mm).DefaultIfEmpty(0).First();
}
