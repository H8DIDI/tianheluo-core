using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace KaifaTools.BatchUpgrade;

internal sealed class FileRow
{
    public string Path = "", Rel = "", Target = "", Result = "";
    public long Size;
    public int Year;
    public bool Workshared, Checked;
    public FileState State;
    public string Kind => System.IO.Path.GetExtension(Path).ToLowerInvariant() switch { ".rvt" => Workshared ? "项目（中心/本地）" : "项目", ".rfa" => "族", _ => "样板" };
}

/// <summary>扫描文件夹、逐个升级。升级期间接管 Revit 的警告和弹窗，免得夜里跑时卡在对话框上；自动点掉的都记进清单。</summary>
internal sealed class Upgrader : IDisposable
{
    private readonly UIApplication _ui;
    private readonly List<string> _log = new List<string>();
    public int Current { get; }

    public Upgrader(UIApplication ui)
    {
        _ui = ui;
        Current = int.Parse(ui.Application.VersionNumber);
    }

    // ───────────── 扫描 ─────────────

    public List<FileRow> Scan(string root, string target, bool sub, bool rvt, bool rfa, bool rte, out int unreadableDirs)
    {
        var open = new HashSet<string>(_ui.Application.Documents.Cast<Document>().Select(d => d.PathName).Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase);
        var rows = new List<FileRow>();
        int bad = 0;
        void Walk(string dir)
        {
            string[] files, dirs;
            try { files = Directory.GetFiles(dir); dirs = sub ? Directory.GetDirectories(dir) : Array.Empty<string>(); }
            catch (Exception) { bad++; return; }
            foreach (var f in files.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (!(ext == ".rvt" && rvt || ext == ".rfa" && rfa || ext == ".rte" && rte) || UpgradePlan.IsBackup(f)) continue;
                var r = new FileRow { Path = f, Rel = UpgradePlan.Relative(f, root) };
                r.Target = Path.Combine(target, r.Rel);
                try
                {
                    r.Size = new FileInfo(f).Length;
                    using var info = BasicFileInfo.Extract(f);
                    r.Year = UpgradePlan.YearOf(VersionText(info));
                    r.Workshared = info.IsWorkshared;
                }
                catch (Exception) { r.Year = 0; }
                r.State = UpgradePlan.Decide(r.Year, Current, File.Exists(r.Target), open.Contains(f));
                r.Checked = r.State == FileState.Upgrade;
                rows.Add(r);
            }
            foreach (var d in dirs)
                if (!UpgradePlan.Within(d, target) && !d.EndsWith("_backup", StringComparison.OrdinalIgnoreCase)) Walk(d);
        }
        Walk(root);
        unreadableDirs = bad;
        return rows;
    }

    /// <summary>Format 是 2019 起才有的，2018 只有 SavedInVersion（后来删了），所以按「在不在」取。</summary>
    private static string? VersionText(BasicFileInfo info)
    {
        var t = info.GetType();
        return (t.GetProperty("Format") ?? t.GetProperty("SavedInVersion"))?.GetValue(info) as string;
    }

    // ───────────── 升级 ─────────────

    public void Begin()
    {
        _ui.Application.FailuresProcessing += OnFailures;
        _ui.DialogBoxShowing += OnDialog;
    }

    public void Dispose()
    {
        _ui.Application.FailuresProcessing -= OnFailures;
        _ui.DialogBoxShowing -= OnDialog;
    }

    /// <summary>升级一个文件。原文件只读取，不写入。返回给清单看的结果。</summary>
    public bool Run(FileRow r)
    {
        _log.Clear();
        Document? doc = null;
        bool created = false;
        try
        {
            if (File.Exists(r.Target)) { r.Result = "目标里已有同名文件，跳过"; return false; }
            if (_ui.Application.Documents.Cast<Document>().Any(d => string.Equals(d.PathName, r.Path, StringComparison.OrdinalIgnoreCase))) { r.Result = "正在 Revit 里打开着，跳过"; return false; }
            Directory.CreateDirectory(Path.GetDirectoryName(r.Target)!);

            var opt = new OpenOptions { Audit = false };
            if (r.Workshared)
            {
                opt.DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets;
                opt.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.CloseAllWorksets));
            }
            doc = _ui.Application.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(r.Path), opt);
            if (doc is null) throw new InvalidOperationException("Revit 没有打开这个文件");

            var save = new SaveAsOptions { OverwriteExistingFile = false, MaximumBackups = 1 };
            if (doc.IsWorkshared) save.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            created = true;
            doc.SaveAs(r.Target, save);
            doc.Close(false); doc = null;

            using var info = BasicFileInfo.Extract(r.Target);          // 回头读一遍，确认真的是新版本
            int year = UpgradePlan.YearOf(VersionText(info));
            if (year != Current) throw new InvalidOperationException("另存出来的版本不对（" + year + "）");
            created = false;
            r.Result = "已升级" + Notes();
            return true;
        }
        catch (Exception ex)
        {
            r.Result = "没成功：" + ex.Message.Replace("\r", " ").Replace("\n", " ") + Notes();
            try { doc?.Close(false); } catch (Exception) { }
            // 只删这次自己写到一半的文件，否则下次会当成「已有」跳过
            if (created) try { if (File.Exists(r.Target)) File.Delete(r.Target); } catch (Exception) { r.Result += "；目标里留了个不完整的文件，请手动删"; }
            return false;
        }
    }

    private string Notes() => _log.Count == 0 ? "" : "（" + string.Join("；", _log.GroupBy(x => x).Select(g => g.Count() > 1 ? g.Key + " ×" + g.Count() : g.Key).Take(6)) + "）";

    private void OnFailures(object? sender, FailuresProcessingEventArgs e)
    {
        var fa = e.GetFailuresAccessor();
        bool error = false;
        foreach (var m in fa.GetFailureMessages())
        {
            bool warn = m.GetSeverity() == FailureSeverity.Warning;
            _log.Add((warn ? "警告：" : "错误：") + m.GetDescriptionText().Replace("\r", " ").Replace("\n", " "));
            if (warn) fa.DeleteWarning(m); else error = true;
        }
        // 有错误时不替用户选「删除图元」这类处理，直接放弃这个文件，让人手工打开看
        e.SetProcessingResult(error ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue);
    }

    private void OnDialog(object? sender, DialogBoxShowingEventArgs e)
    {
        string id = e.DialogId ?? "";
        _log.Add("自动关掉弹窗：" + (e is TaskDialogShowingEventArgs t ? t.Message.Replace("\r", " ").Replace("\n", " ") : id));
        // 「有链接找不到」选忽略继续（第二个命令链接）；缺第三方插件的更新器选继续；其它点确定
        int answer = id == "TaskDialog_Unresolved_References" ? 1002 : id.StartsWith("TaskDialog_Missing_Third_Party_Updater", StringComparison.Ordinal) ? 1001 : 1;
        e.OverrideResult(answer);
    }
}
