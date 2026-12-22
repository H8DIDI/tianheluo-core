using System.Diagnostics;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using KaifaTools.DimSplitMerge;
using IWin32Window = System.Windows.Forms.IWin32Window;
using TaskDialog = Autodesk.Revit.UI.TaskDialog;

namespace KaifaTools.Commands;

/// <summary>尺寸拆分合并：先选动作，再点尺寸。已经选中尺寸时，拆单段和合并直接用选中的。</summary>
[Transaction(TransactionMode.Manual)]
public class DimSplitMergeCommand : IExternalCommand
{
    private const string Title = "尺寸拆分合并";

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var uidoc = commandData.Application.ActiveUIDocument;
        if (uidoc is null) return Result.Cancelled;
        var doc = uidoc.Document;
        var pre = uidoc.Selection.GetElementIds().Select(doc.GetElement).OfType<Dimension>().ToList();
        DimAction act;
        using (var f = new ActionForm(pre.Count))
        {
            if (f.ShowDialog(new Owner()) != System.Windows.Forms.DialogResult.OK) return Result.Cancelled;
            act = f.Action;
        }
        return act switch
        {
            DimAction.SplitAt => Loop(uidoc, "点尺寸上要断开的那条界线附近（Esc 结束）", (d, p) => DimEngine.SplitAt(d, p)),
            DimAction.Total => Loop(uidoc, "点连续尺寸，总尺寸放在靠鼠标的那一侧（Esc 结束）", (d, p) => DimEngine.AddTotal(d, p)),
            DimAction.SplitAll => SplitAll(uidoc, pre),
            _ => Merge(uidoc, pre),
        };
    }

    // ───────────── 点一条做一条 ─────────────

    private static Result Loop(UIDocument uidoc, string prompt, Func<Dimension, XYZ, List<ElementId>> run)
    {
        var doc = uidoc.Document;
        bool any = false;
        while (true)
        {
            Dimension? d; XYZ? at;
            try
            {
                var r = uidoc.Selection.PickObject(ObjectType.Element, new DimFilter(), prompt);
                d = doc.GetElement(r.ElementId) as Dimension; at = r.GlobalPoint;
                if (d is not null && at is null) at = uidoc.Selection.PickPoint("再点一下位置");
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; }
            if (d is null || at is null) continue;
            var err = Do(doc, () => run(d, at), new[] { d }, out _);
            if (err is null) any = true; else TaskDialog.Show(Title, "这条没改：" + err);
        }
        return any ? Result.Succeeded : Result.Cancelled;
    }

    // ───────────── 批量 ─────────────

    private static Result SplitAll(UIDocument uidoc, List<Dimension> dims)
    {
        if (dims.Count == 0 && !PickMany(uidoc, "框选要拆成单段的连续尺寸，完成后点左上角「完成」", dims)) return Result.Cancelled;
        var made = new List<ElementId>();
        var bad = new List<string>();
        int ok = 0;
        using (var tg = new TransactionGroup(uidoc.Document, Title))
        {
            tg.Start();
            foreach (var d in dims)
            {
                var err = Do(uidoc.Document, () => DimEngine.SplitAll(d), new[] { d }, out var ids);
                if (err is null) { ok++; made.AddRange(ids); } else bad.Add(err);
            }
            if (ok > 0) tg.Assimilate(); else tg.RollBack();
        }
        uidoc.Selection.SetElementIds(made);
        TaskDialog.Show(Title, $"拆了 {ok} 条，变成 {made.Count} 条单段尺寸。" + Reasons(bad));
        return ok > 0 ? Result.Succeeded : Result.Cancelled;
    }

    private static Result Merge(UIDocument uidoc, List<Dimension> dims)
    {
        if (dims.Count < 2) { dims.Clear(); if (!PickMany(uidoc, "选要合并的几条平行尺寸，完成后点左上角「完成」", dims)) return Result.Cancelled; }
        if (dims.Count < 2) { TaskDialog.Show(Title, "至少要选两条尺寸。"); return Result.Cancelled; }
        var err = Do(uidoc.Document, () => DimEngine.Merge(dims), dims, out var ids);
        if (err is not null) { TaskDialog.Show(Title, "没有合并，模型没改动：" + err); return Result.Cancelled; }
        uidoc.Selection.SetElementIds(ids);
        return Result.Succeeded;
    }

    /// <summary>一次修改一个事务；出错整个回滚。返回错误文字，成功为 null。</summary>
    private static string? Do(Document doc, Func<List<ElementId>> run, IEnumerable<Dimension> dims, out List<ElementId> made)
    {
        made = new List<ElementId>();
        foreach (var d in dims) if (DimEngine.WhyNot(d) is { } why) return why;
        using var tx = new Transaction(doc, Title);
        tx.Start();
        try
        {
            made = run();
            return tx.Commit() == TransactionStatus.Committed ? null : "Revit 没有提交这次修改";
        }
        catch (Exception ex)
        {
            if (tx.GetStatus() == TransactionStatus.Started) tx.RollBack();
            return ex is DimException ? ex.Message : "Revit 不接受原尺寸的参照（" + ex.Message.Trim() + "）";
        }
    }

    private static bool PickMany(UIDocument uidoc, string prompt, List<Dimension> into)
    {
        try
        {
            into.AddRange(uidoc.Selection.PickObjects(ObjectType.Element, new DimFilter(), prompt).Select(r => uidoc.Document.GetElement(r.ElementId)).OfType<Dimension>());
            return into.Count > 0;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return false; }
    }

    private static string Reasons(List<string> bad) =>
        bad.Count == 0 ? "" : $"\n\n{bad.Count} 条没改：\n" + string.Join("\n", bad.GroupBy(x => x).Select(g => $"· {g.Key}（{g.Count()} 条）"));

    private sealed class DimFilter : ISelectionFilter
    {
        public bool AllowElement(Element e) => e is Dimension and not SpotDimension;
        public bool AllowReference(Reference r, XYZ p) => true;
    }

    private sealed class Owner : IWin32Window
    {
        public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
    }
}
