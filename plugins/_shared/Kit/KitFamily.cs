using System.IO;
using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>用族样板新建族、放进实体、载入项目。要在项目没有打开事务时调用。</summary>
internal static class FamilyKit
{
    private sealed class Load : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = true; return true; }
        public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource s, out bool overwrite) { s = FamilySource.Family; overwrite = true; return true; }
    }

    /// <summary>在 Revit 的族样板文件夹里按文件名找样板，names 按先后顺序；找不到就让用户自己选。</summary>
    public static string Template(Ctx c, params string[] names)
    {
        string dir = c.App.Application.FamilyTemplatePath ?? ""; var fs = new List<string>();
        for (int up = 0; up < 2 && dir.Length > 3 && Directory.Exists(dir) && fs.Count == 0; up++) { try { fs = Directory.GetFiles(dir, "*.rft", SearchOption.AllDirectories).ToList(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } dir = Path.GetDirectoryName(dir) ?? ""; }
        foreach (var n in names) if (fs.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), n, StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;
        c.Say($"没有在 Revit 的族样板文件夹里找到「{names[0]}.rft」，请在下一个窗口里自己选。\n没有样板时，先从 Autodesk 官网装上 Revit 的族样板内容包。"); return c.OpenFile("族样板|*.rft", "选「" + names[0] + "」样板");
    }

    /// <summary>新建族：build 在族文档的事务里画东西。成功后载入项目，返回族；save 不为空时另存一份 rfa。</summary>
    public static Family Make(Ctx c, string template, string name, Action<Document> build, string? save = null)
    {
        foreach (char ch in "\\:{}[]|;<>?`~/*\"") name = name.Replace(ch, '-'); var fd = c.App.Application.NewFamilyDocument(template) ?? throw new KitException("族样板打不开。"); string dir = Path.Combine(Path.GetTempPath(), "thl-fam-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var t = new Transaction(fd, "生成族")) { t.Start(); var q = new QuietFailures(); t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(q).SetClearAfterRollback(true)); try { build(fd); } catch { t.RollBack(); throw; } if (t.Commit() != TransactionStatus.Committed) throw new KitException("族没有做成：" + string.Join("；", q.Errors.Distinct().Take(3))); }
            Directory.CreateDirectory(dir); string file = Path.Combine(dir, name + ".rfa"); fd.SaveAs(file, new SaveAsOptions { OverwriteExistingFile = true }); if (save != null) File.Copy(file, save, true); var f = fd.LoadFamily(c.Doc, new Load()); c.Changed = true; return f ?? throw new KitException("族做好了，但没有载入项目。");
        }
        finally { fd.Close(false); try { Directory.Delete(dir, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }

    /// <summary>把实体放进族；mat 是材质名和颜色。</summary>
    public static void Put(Document fd, Solid s, string mat = "", int rgb = 0) { var e = FreeFormElement.Create(fd, s); if (mat.Length > 0) e.Set(BuiltInParameter.MATERIAL_ID_PARAM, BarRvt.Mat(fd, mat, rgb)); }
    public static void Put(Document fd, BarList l, Func<string, int> color) { foreach (var b in l) Put(fd, BarRvt.Solid(b), b.Kind, color(b.Kind)); }

    /// <summary>按中英文名找族参数并设值（毫米）。</summary>
    public static bool SetMm(Document fd, double mm, params string[] names) { var m = fd.FamilyManager; if (m.CurrentType is null) m.NewType("标准"); foreach (var n in names) if (m.get_Parameter(n) is { } p && p.StorageType == StorageType.Double && !p.IsDeterminedByFormula) { m.Set(p, K.Ft(mm)); return true; } return false; }
    public static double? GetMm(Document fd, params string[] names) { var m = fd.FamilyManager; if (m.CurrentType is null) return null; foreach (var n in names) if (m.get_Parameter(n) is { } p && p.StorageType == StorageType.Double && m.CurrentType.AsDouble(p) is { } v) return v * K.Mm; return null; }
    public static List<FamilySymbol> Types(Family f) => f.GetFamilySymbolIds().Select(i => (FamilySymbol)f.Document.GetElement(i)).ToList();
}
