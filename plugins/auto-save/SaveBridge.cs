using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace KaifaTools.AutoSave;

internal sealed class DocRow
{
    public string Path = "", Title = "", WhyNot = "";
    public bool Modified;
}

/// <summary>在 Revit 主线程空闲时执行：列出打开的文件、保存。小窗只通过 Post 排队，不直接碰 Revit API。</summary>
internal sealed class SaveBridge : IExternalEventHandler
{
    public ExternalEvent? Event;
    public SavePanel? Panel;
    public string BackupRoot = "";
    public int Keep = 5;
    private List<string>? _save;

    public string GetName() => "THL 自动保存";

    public void RefreshList() => Event?.Raise();
    public void Save(List<string> paths) { _save = paths; Event?.Raise(); }

    public void Execute(UIApplication app)
    {
        var p = Panel;
        if (p is null || p.IsDisposed) return;
        try
        {
            var todo = _save;
            _save = null;
            if (todo is not null)
            {
                var done = new List<(string Path, bool Ok, string Text)>();
                foreach (Document d in app.Application.Documents)
                    if (!d.IsLinked && todo.Contains(d.PathName, StringComparer.OrdinalIgnoreCase)) done.Add(SaveOne(d));
                p.Saved(done);
            }
            p.ShowDocs(List(app));
        }
        catch (Exception ex) { p.Problem(ex.Message); }
    }

    private static List<DocRow> List(UIApplication app)
    {
        var res = new List<DocRow>();
        foreach (Document d in app.Application.Documents)
            if (!d.IsLinked) res.Add(new DocRow { Path = d.PathName, Title = d.Title, Modified = d.IsModified, WhyNot = Reason(d) });
        return res;
    }

    private static string Reason(Document d)
    {
        if (string.IsNullOrEmpty(d.PathName)) return "还没存过盘，请先手动保存一次";
        if (!File.Exists(d.PathName)) return "云端模型或文件不在了，不处理";
        if (d.IsReadOnly || d.IsReadOnlyFile) return "只读文件，不处理";
        if (d.IsWorkshared)
            try
            {
                var c = d.GetWorksharingCentralModelPath();
                if (c is not null && string.Equals(ModelPathUtils.ConvertModelPathToUserVisiblePath(c), d.PathName, StringComparison.OrdinalIgnoreCase)) return "直接打开的是中心文件，不处理";
            }
            catch (Exception) { }
        return "";
    }

    private (string, bool, string) SaveOne(Document d)
    {
        string path = d.PathName;
        string why = Reason(d);
        if (why.Length > 0) return (path, false, why);
        if (!d.IsModified) return (path, true, "没有改动，不用存");
        if (d.IsModifiable) return (path, false, "正在修改，下次再存");
        try { Backup(path); }
        catch (Exception ex) { return (path, false, "备份上一版没成功，所以没保存：" + ex.Message); }
        try { d.Save(new SaveOptions { Compact = false }); return (path, true, DateTime.Now.ToString("HH:mm") + " 已保存"); }
        catch (Exception ex) { return (path, false, "没存成（可能正在编辑草图或组）：" + ex.Message.Trim()); }
    }

    private void Backup(string path)
    {
        string dir = System.IO.Path.Combine(BackupRoot, SavePlan.Folder(path));
        Directory.CreateDirectory(dir);
        string dst = System.IO.Path.Combine(dir, SavePlan.BackupName(path, DateTime.Now)), tmp = dst + ".part";
        try
        {
            using (var a = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var b = new FileStream(tmp, FileMode.Create, FileAccess.Write)) a.CopyTo(b, 1 << 20);
            if (new FileInfo(tmp).Length != new FileInfo(path).Length) throw new IOException("复制出来的大小不对");
            File.Move(tmp, dst);
        }
        catch (Exception) { try { File.Delete(tmp); } catch (Exception) { } throw; }
        foreach (var n in SavePlan.ToDelete(Directory.GetFiles(dir).Select(f => System.IO.Path.GetFileName(f)!), path, Keep))
            try { File.Delete(System.IO.Path.Combine(dir, n)); } catch (Exception) { }
    }
}
