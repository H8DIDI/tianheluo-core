using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SchedulePrint;

namespace KaifaTools.Commands;

/// <summary>长明细表自动分段，一段一段排到图纸上，一张放不下就接着新建图纸。</summary>
public class SchedulePrintCommand : KitCommand
{
    protected override string Title => "明细表分页排图";

    internal override void Run(Ctx c)
    {
        if (!Seg.Ok) throw new KitException("明细表分段是 Revit 2022.1 才有的功能，这个版本用不了。"); var d = c.Doc; var ss = c.All<ViewSchedule>().Where(s => !s.IsTemplate && !s.IsTitleblockRevisionSchedule && s.Definition is { IsKeySchedule: false }).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList(); if (ss.Count == 0) throw new KitException("项目里没有明细表。"); var tb = c.Symbols(BuiltInCategory.OST_TitleBlocks); if (tb.Count == 0) throw new KitException("项目里没有载入图框族。"); var me = c.View as ViewSchedule; var names = ss.Select(s => s.Name).ToList(); var tn = tb.Select(K.TypeName).ToList();
        var a = new Ask(Title, "在新建的图纸上排。明细表本身只加分段，内容不动。", "schedule-print").Combo("s", "明细表", names, me?.Name ?? names[0]).Combo("t", "图框", tn, tn[0]).Text("no", "第一张图号", "MX-01", true).Text("nm", "图名", "{表名}", true, "{表名} {页} {总页}").Num("l", "左边留 mm", 30, 0, 500).Num("r", "右边留 mm（图签在右边就加大）", 70, 0, 800).Num("top", "上边留 mm", 20, 0, 500).Num("b", "下边留 mm（图签在下边就加大）", 20, 0, 500).Num("g", "两列之间 mm", 10, 0, 200); if (!a.Show()) return; var s = ss[names.IndexOf(a.S("s"))]; var ty = tb[tn.IndexOf(a.S("t"))]; int made = 0, segs = 0; if (Seg.Count(s) > 1) throw new KitException("这张明细表已经分过段了。先在图纸上把它合并，或复制一张再来。");
        c.Tx(Title, () =>
        {
            if (!ty.IsActive) ty.Activate(); var used = new HashSet<string>(c.All<ViewSheet>().Select(x => x.SheetNumber)); string no = a.S("no").Trim(); ViewSheet New() { while (used.Contains(no)) no = Next(no); var sh = ViewSheet.Create(d, ty.Id); sh.SheetNumber = no; used.Add(no); made++; return sh; }
            var first = New(); d.Regenerate(); var fb = new FilteredElementCollector(d, first.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().FirstOrDefault()?.get_BoundingBox(first) ?? throw new KitException("图框没有放上。"); double x0 = fb.Min.X + K.Ft(a.N("l")), x1 = fb.Max.X - K.Ft(a.N("r")), y1 = fb.Max.Y - K.Ft(a.N("top")), y0 = fb.Min.Y + K.Ft(a.N("b")), H = y1 - y0; if (x1 - x0 < 0.05 || H < 0.1) throw new KitException("留的边太大，图纸上没有地方放。");
            var t = ScheduleSheetInstance.Create(d, first.Id, s.Id, new XYZ(x0, y1, 0)); d.Regenerate(); var bb = t.get_BoundingBox(first); double w = bb.Max.X - bb.Min.X, h = bb.Max.Y - bb.Min.Y; if (w > x1 - x0 + 1e-6) throw new KitException($"明细表宽 {w * K.Mm:0} mm，图纸可用宽度只有 {(x1 - x0) * K.Mm:0} mm。换大图框或缩小列宽。"); if (h > H + 1e-6) { 
                // 每次只切最后一段：切下一整页的高度，再量剩下的，直到剩下的也放得下。行高、表头重复都由 Revit 自己算
                d.Delete(t.Id); Seg.Split(s, H); while (true) { d.Regenerate(); segs = Seg.Count(s); var q = Seg.Put(d, first.Id, s.Id, new XYZ(x0, y1, 0), segs - 1); d.Regenerate(); bb = q.get_BoundingBox(first); h = bb.Max.Y - bb.Min.Y; d.Delete(q.Id); if (h <= H + 1e-6) break; if (segs >= 200) throw new KitException("分了 200 段还没分完，检查可用高度是不是太小。"); Seg.More(s, segs - 1, H); }
            } else segs = 1;
            int col = SplitMath.Columns(w, K.Ft(a.N("g")), x1 - x0), pages = (segs + col - 1) / col; var sheets = new List<ViewSheet> { first }; while (sheets.Count < pages) { no = Next(no); sheets.Add(New()); } if (segs > 1) for (int i = 0; i < segs; i++) Seg.Put(d, sheets[i / col].Id, s.Id, new XYZ(x0 + i % col * (w + K.Ft(a.N("g"))), y1, 0), i); for (int i = 0; i < sheets.Count; i++) { string n = a.S("nm").Replace("{表名}", s.Name).Replace("{页}", (i + 1).ToString()).Replace("{总页}", sheets.Count.ToString()); sheets[i].Name = sheets.Count > 1 && !a.S("nm").Contains("{页}") ? $"{n}（{i + 1}/{sheets.Count}）" : n; } c.Ui.Selection.SetElementIds(sheets.Select(x => x.Id).ToList());
        }); c.Done($"「{s.Name}」分成 {segs} 段，排在 {made} 张新图纸上。");
    }
    private static string Next(string no) { var m = System.Text.RegularExpressions.Regex.Match(no, @"(\d+)(\D*)$"); if (!m.Success) return no + "-2"; string n = (long.Parse(m.Groups[1].Value) + 1).ToString().PadLeft(m.Groups[1].Length, '0'); return no.Substring(0, m.Index) + n + m.Groups[2].Value; }
}

/// <summary>明细表分段的接口 2022.1 才有，发布的 DLL 要在更早的年份也能载入，所以用反射调用。</summary>
internal static class Seg
{
    private static readonly System.Reflection.MethodInfo? S = typeof(ViewSchedule).GetMethod("Split", new[] { typeof(IList<double>) }), M = typeof(ViewSchedule).GetMethod("SplitSegment", new[] { typeof(int), typeof(IList<double>) }), N = typeof(ViewSchedule).GetMethod("GetSegmentCount", Type.EmptyTypes), P = typeof(ScheduleSheetInstance).GetMethod("Create", new[] { typeof(Document), typeof(ElementId), typeof(ElementId), typeof(XYZ), typeof(int) });
    public static bool Ok => S != null && M != null && N != null && P != null;
    private static object? Call(System.Reflection.MethodInfo m, object? o, params object[] a) { try { return m.Invoke(o, a); } catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null) { throw new KitException("Revit 没有接受分段：" + ex.InnerException.Message.Split('\n')[0]); } }
    public static void Split(ViewSchedule s, double h) => Call(S!, s, new List<double> { h });
    public static void More(ViewSchedule s, int i, double h) => Call(M!, s, i, new List<double> { h });
    public static int Count(ViewSchedule s) => (int)Call(N!, s)!;
    public static ScheduleSheetInstance Put(Document d, ElementId sheet, ElementId sch, XYZ p, int i) => (ScheduleSheetInstance)Call(P!, null, d, sheet, sch, p, i)!;
}
