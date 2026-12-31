using System.Diagnostics;
using Autodesk.Revit.DB;
using KaifaTools;
using KaifaTools.Kit;

namespace THL.Plugins.ScheduleExcel;

/// <summary>明细表导出 Excel / 从 Excel 导入。打开是明细表清单；选了改好的 Excel 就换成改动清单，逐格勾选写回。</summary>
public class ScheduleExcelCommand : KitCommand
{
    protected override string Title => "明细表 ⇄ Excel";

    internal override void Run(Ctx c)
    {
        string? file = null; long see = 0;
        for (bool again = true; again;)
        {
            again = false; void Go(string? f) { file = f; again = true; }
            using var b = file == null ? Out(c, Go, id => see = id) : In(c, file, Go); b.Show(Owner.Me);
        }
        if (see != 0) c.Ui.ActiveView = (View)c.Doc.GetElement(EidCompat.MakeEid(see));
    }

    private static string? Ask()
    {
        using var d = new System.Windows.Forms.OpenFileDialog { Title = "选改好的 Excel", Filter = "Excel 工作簿 (*.xlsx)|*.xlsx" };
        return d.ShowDialog(Owner.Me) == System.Windows.Forms.DialogResult.OK ? d.FileName : null;
    }

    // ───────── 导出 ─────────
    private static KitBoard Out(Ctx c, Action<string?> go, Action<long> see)
    {
        var all = ScheduleService.ListSchedules(c.Doc); long now = c.View.Id.V();
        var b = ScheduleBoard.Out(x =>
        {
            foreach (var s in all)
            {
                if (x.B("used") && s.IsTemplate) continue; var (n, e) = ScheduleService.CountColumns(s); string cat = Category.GetCategory(c.Doc, s.Definition.CategoryId)?.Name ?? "多类别";
                x.Rows.Add(new BoardRow(s.Id.V(), s.Name, cat, n, e) { On = s.Id.V() == now, Group = cat });
            }
        });
        b.Open = r => { see((long)r.Tag!); b.Close(); };
        b.Pick("导入改好的 Excel…", () => go(Ask()));
        b.Main("先勾选明细表", rows =>
        {
            var f = c.SaveFile("Excel 工作簿 (*.xlsx)|*.xlsx", $"{c.Doc.Title}_明细表_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"); if (f == null) return null;
            var ss = rows.Select(r => (ViewSchedule)c.Doc.GetElement(EidCompat.MakeEid((long)r.Tag!))).ToList(); int n = ScheduleService.Export(c.Doc, ss, f, b.B("edit"));
            if (b.B("open")) try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); } catch (System.ComponentModel.Win32Exception) { }
            b.Keep = true; return $"导出了 {ss.Count} 张明细表、{n} 行：{f}。改 RW 列，存盘后点「导入改好的 Excel」。";
        }, rows => $"导出 {rows.Count} 张明细表");
        return b;
    }

    // ───────── 导入 ─────────
    private static KitBoard In(Ctx c, string file, Action<string?> go)
    {
        ImportPlan? plan = null; var why = new Dictionary<string, string>(); string Key(Change x) => x.Element.Id.V() + "|" + x.ScheduleName + "|" + x.Field;
        var b = ScheduleBoard.In(Path.GetFileName(file), x =>
        {
            try { plan = ScheduleService.Plan(c.Doc, file); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException) { throw new KitException("读不了这个 Excel：" + ex.Message + "。如果正开着，先存盘。"); }
            foreach (var h in plan.Changes) { bool bad = why.TryGetValue(Key(h), out var w); x.Rows.Add(new BoardRow(h, h.ScheduleName, h.Element.Name, h.Element.Id.V(), h.Field, h.Old, h.New, w ?? "") { Group = h.ScheduleName, On = !bad, Warn = bad }); }
            x.Head = $"{Path.GetFileName(file)}　　读了 {plan.SheetsMatched} 张表、{plan.Rows} 行　　有 {plan.Changes.Count} 处改动，涉及 {plan.ElementsAffected} 个构件"; x.Note = string.Join("；", plan.Issues.Take(3)) + (plan.Issues.Count > 3 ? $"……共 {plan.Issues.Count} 条" : "");
        });
        b.Open = r => c.Select(new[] { ((Change)r.Tag!).Element.Id });
        b.Pick("返回导出", () => go(null)); b.Pick("换一个文件…", () => go(Ask() ?? file));
        b.Main("没有要写回的", rows =>
        {
            var res = ScheduleService.Apply(c.Doc, rows.Select(r => (Change)r.Tag!)); if (res.Ok > 0) c.Changed = true; why.Clear(); foreach (var (h, w) in res.Bad) why[Key(h)] = w;
            return res.Rolled ? res.Failed[0] : $"写回了 {res.Ok} 处，可以 Ctrl+Z 撤销。" + (res.Bad.Count > 0 ? $"{res.Bad.Count} 处没写成，原因在橙色行最后一列。" : "");
        }, rows => $"写回 {rows.Count} 处改动");
        return b;
    }
}
