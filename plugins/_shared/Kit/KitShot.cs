using System.IO;
using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>视图导出成 PNG。</summary>
internal static class Shot
{
    /// <summary>导出一个视图或图纸，返回 file 本身；Revit 会自己在文件名后面加视图名，这里改回来。不能在没提交的事务里调用。</summary>
    public static string Png(Document d, ElementId view, string file, int px, bool vertical = false)
    {
        string dir = Path.Combine(Path.GetTempPath(), "thl-shot-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(dir); try
        {
            var o = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(dir, "s"), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ImageResolution = ImageResolution.DPI_150, ZoomType = ZoomFitType.FitToPage, PixelSize = Math.Max(64, Math.Min(15000, px)), FitDirection = vertical ? FitDirectionType.Vertical : FitDirectionType.Horizontal }; o.SetViewsAndSheets(new List<ElementId> { view }); d.ExportImage(o);
            var got = Directory.GetFiles(dir, "*.png").FirstOrDefault() ?? throw new KitException("Revit 没有导出图片，视图可能是空的"); if (File.Exists(file)) File.Delete(file); File.Move(got, file); return file;
        }
        finally { try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>复制当前三维视图，去掉样板；要在事务里调用。</summary>
    public static View3D Copy(View3D v) { var n = (View3D)v.Document.GetElement(v.Duplicate(ViewDuplicateOption.Duplicate)); if (n.ViewTemplateId != ElementId.InvalidElementId) n.ViewTemplateId = ElementId.InvalidElementId; return n; }

    /// <summary>在一组事务里做事，最后全部撤回，模型不留痕迹。</summary>
    public static void Temp(Ctx c, Action act) { using var g = new TransactionGroup(c.Doc, c.Title); g.Start(); try { act(); } finally { g.RollBack(); c.Changed = false; } }

    /// <summary>视图里看得见的模型构件的总范围（内部单位）。</summary>
    public static (XYZ Lo, XYZ Hi) Bounds(View v)
    {
        double[] a = { 1e30, 1e30, 1e30 }, b = { -1e30, -1e30, -1e30 }; foreach (var e in new FilteredElementCollector(v.Document, v.Id).WhereElementIsNotElementType()) { if (e.Category is null || e.Category.CategoryType != CategoryType.Model || e is ImportInstance || e.get_BoundingBox(v) is not { } x) continue; for (int i = 0; i < 3; i++) { a[i] = Math.Min(a[i], x.Min[i]); b[i] = Math.Max(b[i], x.Max[i]); } }
        if (a[0] > b[0]) throw new KitException("视图里没有模型构件。"); return (new XYZ(a[0], a[1], a[2]), new XYZ(b[0], b[1], b[2]));
    }
}
