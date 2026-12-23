using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.Sim4D;

namespace KaifaTools.Commands;

/// <summary>读进度表，把任务和构件对上，按日期显示施工状态，导出图片序列和可播放的网页。</summary>
public class Sim4DCommand : KitCommand
{
    protected override string Title => "施工进度模拟";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "进度表第一行写表头：任务,开始,完成,楼层,类别,关键字。Project、斑马进度导出成 CSV 就能用。楼层、类别、关键字写了哪个就按哪个筛构件。", "读进度表，导出进度动画", "看某一天的状态（当前三维视图上色）", "清掉当前视图的上色", "存一份进度表样板"); if (m < 0) return;
        if (m == 3) { if (c.SaveFile("表格|*.csv", "进度表样板.csv") is { } s) { var t = DateTime.Today; string D(int n) => t.AddDays(n).ToString("yyyy-MM-dd"); File.WriteAllText(s, $"任务,开始,完成,楼层,类别,关键字\r\n基础,{D(0)},{D(14)},,结构基础,\r\n一层柱墙,{D(15)},{D(20)},1F,结构柱|墙,\r\n二层梁板,{D(21)},{D(27)},2F,结构框架|楼板,\r\n一层砌体,{D(40)},{D(50)},1F,墙,砌块\r\n", new UTF8Encoding(true)); c.Say("样板已存：\n" + s); } return; }
        if (c.View is not View3D v || v.IsTemplate) throw new KitException("请先切换到一个三维视图。"); if (m == 2) { c.Tx(Title, () => { foreach (var e in new FilteredElementCollector(d, v.Id).WhereElementIsNotElementType()) if (e.Category != null) v.SetElementOverrides(e.Id, new OverrideGraphicSettings()); }); c.Done("上色已清掉。"); return; }
        var bad = new List<string>(); var ts = SimMath.Read(Csv.Read(c.OpenFile("进度表|*.csv;*.txt", "选进度表")), bad); if (ts.Count == 0) throw new KitException("进度表里没有能用的任务。\n" + string.Join("\n", bad.Take(5)));
        var es = new FilteredElementCollector(d, v.Id).WhereElementIsNotElementType().Where(e => e.Category != null && e.Category.CategoryType == CategoryType.Model && e is not (RevitLinkInstance or ImportInstance) && e.get_BoundingBox(v) != null).ToList(); var map = new Dictionary<ElementId, SimMath.Task>(); string Lv(Element e) => (d.GetElement(e.LevelId) ?? d.GetElement(e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) ?? d.GetElement(e.get_Parameter(BuiltInParameter.FAMILY_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) ?? d.GetElement(e.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId))?.Name ?? "";
        bool Any(string keys, string text) => keys.Length == 0 || keys.Split('|', '、').Any(k => k.Trim().Length > 0 && text.IndexOf(k.Trim(), StringComparison.OrdinalIgnoreCase) >= 0); bool Eq(string keys, string text) => keys.Length == 0 || keys.Split('|', '、').Any(k => string.Equals(k.Trim(), text, StringComparison.OrdinalIgnoreCase));
        foreach (var e in es) { string lv = Lv(e), tx = K.TypeName(e) + " " + e.Comment() + " " + (e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? ""); var t = ts.Where(x => x.Level.Length + x.Cat.Length + x.Key.Length > 0 && Eq(x.Level, lv) && Eq(x.Cat, e.Category!.Name) && Any(x.Key, tx)).OrderByDescending(x => (x.Key.Length > 0 ? 4 : 0) + (x.Cat.Length > 0 ? 2 : 0) + (x.Level.Length > 0 ? 1 : 0)).FirstOrDefault(); if (t != null) { map[e.Id] = t; t.N++; } } if (map.Count == 0) throw new KitException("没有构件和任务对上。请检查楼层名、类别名和 Revit 里是不是一样。");
        Sheet.View(Title, $"{ts.Count} 项任务，对上 {map.Count} 个构件，{es.Count - map.Count} 个没对上（会一直用灰色显示）。" + (bad.Count > 0 ? "\n" + string.Join("；", bad.Take(4)) : ""), new[] { "任务", "开始", "完成", "楼层", "类别", "关键字", "构件数" }, ts.Select(t => new object[] { t.Name, t.A.ToString("yyyy-MM-dd"), t.B.ToString("yyyy-MM-dd"), t.Level, t.Cat, t.Key, t.N }).ToList(), i => c.Select(map.Where(x => x.Value == ts[i]).Select(x => x.Key)));
        var a = new Ask(Title, $"{ts.Min(t => t.A):yyyy-MM-dd} 到 {ts.Max(t => t.B):yyyy-MM-dd}。没开始的隐藏，正在做的橙色，做完的恢复原样。", "sim-4d-" + m); if (m == 0) a.Num("st", "每隔几天一张图", Math.Max(1, Math.Ceiling((ts.Max(t => t.B) - ts.Min(t => t.A)).TotalDays / 60)), 1, 365).Num("px", "图片宽 像素", 1600, 400, 6000); else a.Text("day", "日期", DateTime.Today.ToString("yyyy-MM-dd"), true); a.Choice("rest", "没对上任务的构件", new[] { "灰色半透明", "隐藏", "原样" }); if (!a.Show()) return;
        var solid = c.All<FillPatternElement>().First(f => f.GetFillPattern().IsSolidFill).Id; OverrideGraphicSettings Col(byte r, byte g, byte b, int tr) { var o = new OverrideGraphicSettings(); o.SetSurfaceTransparency(tr); var k = new Color(r, g, b); o.SetProjectionLineColor(k); ViewFill(o, solid, k); return o; } var now = Col(235, 130, 30, 0); var gray = Col(170, 170, 170, 70); var none = new OverrideGraphicSettings();
        var last = new Dictionary<ElementId, int>(); void Paint(View vw, DateTime day) { foreach (var x in map) { int st = SimMath.State(x.Value.A, x.Value.B, day); if (last.TryGetValue(x.Key, out int q) && q == st) continue; if (st == 0) { if (d.GetElement(x.Key).CanBeHidden(vw)) vw.HideElements(new[] { x.Key }); } else { if (d.GetElement(x.Key).IsHidden(vw)) vw.UnhideElements(new[] { x.Key }); vw.SetElementOverrides(x.Key, st == 1 ? now : none); } last[x.Key] = st; } } void Rest(View vw) { if (a.I("rest") == 2) return; foreach (var e in es.Where(e => !map.ContainsKey(e.Id))) if (a.I("rest") == 0) vw.SetElementOverrides(e.Id, gray); else if (e.CanBeHidden(vw)) vw.HideElements(new[] { e.Id }); }
        if (m == 1)
        {
            var day = SimMath.Date(a.S("day")) ?? throw new KitException("日期要写成 2026-01-31 这样。"); View nv = null!; c.Tx(Title, () => { nv = (View)d.GetElement(v.Duplicate(ViewDuplicateOption.Duplicate)); if (nv.ViewTemplateId != ElementId.InvalidElementId) nv.ViewTemplateId = ElementId.InvalidElementId; string nm = "进度 " + day.ToString("yyyy-MM-dd"); var used = new HashSet<string>(c.All<View>().Select(x => x.Name)); string n = nm; for (int i = 2; used.Contains(n); i++) n = $"{nm} ({i})"; nv.Name = n; Rest(nv); Paint(nv, day); }); c.Ui.ActiveView = nv; int k1 = map.Count(x => SimMath.State(x.Value.A, x.Value.B, day) == 1), k2 = map.Count(x => SimMath.State(x.Value.A, x.Value.B, day) == 2); c.Done($"新建了视图「{nv.Name}」。做完 {k2} 个构件，正在做 {k1} 个。"); return;
        }
        var days = SimMath.Days(ts, (int)a.N("st")); if (days.Count > 400) throw new KitException($"要出 {days.Count} 张图，太多了，请把间隔调大。"); var fn = c.SaveFile("网页|*.html", "施工进度.html"); if (fn is null) return; string dir = Path.Combine(Path.GetDirectoryName(fn)!, Path.GetFileNameWithoutExtension(fn) + "_图片"); Directory.CreateDirectory(dir); var fr = new List<(string, DateTime, string)>();
        // 在临时复制的视图里改显示、导出，最后整组撤回，不留痕迹
        using (var g = new TransactionGroup(d, Title))
        {
            g.Start(); try
            {
                View nv = null!; c.Tx("建视图", () => { nv = (View)d.GetElement(v.Duplicate(ViewDuplicateOption.Duplicate)); if (nv.ViewTemplateId != ElementId.InvalidElementId) nv.ViewTemplateId = ElementId.InvalidElementId; Rest(nv); ((View3D)nv).CropBoxActive = true; }); int i = 0;
                foreach (var day in days)
                {
                    c.Tx("进度", () => Paint(nv, day)); string stem = Path.Combine(dir, $"{++i:000}"); var o = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = stem, HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150, ZoomType = ZoomFitType.FitToPage, PixelSize = (int)a.N("px"), FitDirection = FitDirectionType.Horizontal }; o.SetViewsAndSheets(new List<ElementId> { nv.Id }); d.ExportImage(o); var got = Directory.GetFiles(dir, $"{i:000}*.png").FirstOrDefault(); if (got is null) continue; string dst = stem + ".png"; if (got != dst) { if (File.Exists(dst)) File.Delete(dst); File.Move(got, dst); }
                    var run = ts.Where(t => SimMath.State(t.A, t.B, day) == 1).Select(t => t.Name).ToList(); int done = map.Count(x => SimMath.State(x.Value.A, x.Value.B, day) == 2); fr.Add((Path.GetFileName(dir) + "/" + Path.GetFileName(dst), day, $"完成 {done * 100 / map.Count}%\n" + (run.Count > 0 ? "正在做：" + string.Join("、", run) : "")));
                }
            }
            finally { g.RollBack(); }
        }
        c.Changed = false; if (fr.Count == 0) throw new KitException("没有导出图片，请检查文件夹能不能写。"); File.WriteAllText(fn, SimMath.Html(fr, d.Title + " 施工进度"), new UTF8Encoding(false)); c.Say($"导出了 {fr.Count} 张图和一个网页，双击网页就能播放：\n{fn}\n模型没有改动。发给别人时把图片文件夹一起带上。");
    }

    /// <summary>实体填充：2019 起分前景、背景，2018 是老接口。</summary>
    private static void ViewFill(OverrideGraphicSettings o, ElementId solid, Color k)
    {
        var t = typeof(OverrideGraphicSettings); (t.GetMethod("SetSurfaceForegroundPatternId") ?? t.GetMethod("SetProjectionFillPatternId"))!.Invoke(o, new object[] { solid }); (t.GetMethod("SetSurfaceForegroundPatternColor") ?? t.GetMethod("SetProjectionFillColor"))!.Invoke(o, new object[] { k });
    }
}
