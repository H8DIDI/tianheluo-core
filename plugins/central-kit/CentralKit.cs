using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>一批文件转中心文件、从中心分离、换链接路径、生成本地副本。</summary>
public class CentralKitCommand : KitCommand
{
    protected override string Title => "中心文件批量处理";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "在后台逐个打开文件处理，结果另存到你选的文件夹，原文件不动。云端模型不处理。", "把一批文件存成新的中心文件", "从中心分离，存成普通文件（去掉工作集）", "从中心文件生成我的本地副本", "只改链接路径（不打开文件，直接改文件里的记录）"); if (m < 0) return; string[] fs; using (var o = new System.Windows.Forms.OpenFileDialog { Filter = "Revit 项目|*.rvt", Multiselect = true, Title = "选文件，可以多选" }) { if (o.ShowDialog(Kit.Owner.Me) != System.Windows.Forms.DialogResult.OK) return; fs = o.FileNames; } var app = c.App.Application; var open = new HashSet<string>(app.Documents.Cast<Document>().Select(d => d.PathName), StringComparer.OrdinalIgnoreCase); var bad = new List<string>(); int ok = 0;
        if (m == 3) { Links(c, fs.Where(f => !open.Contains(f)).ToArray()); return; }
        string dir; using (var o = new System.Windows.Forms.FolderBrowserDialog { Description = "存到哪个文件夹（不能和原文件同一个）" }) { if (o.ShowDialog(Kit.Owner.Me) != System.Windows.Forms.DialogResult.OK) return; dir = o.SelectedPath; } if (m != 2 && fs.Any(f => string.Equals(Path.GetDirectoryName(f), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) throw new KitException("请另选一个文件夹，不要和原文件放在一起，免得盖掉。"); var a = new Ask(Title, $"{fs.Length} 个文件，存到 {dir}", "central-kit").Text("suf", "文件名后面加", m == 0 ? "" : m == 1 ? "_分离" : "_" + app.Username); if (m == 0) a.Bool("audit", "打开时核查模型", true).Bool("rel", "存完后把工作集都让出来", true).Memo("ws", "还没有工作集的文件，建这些工作集（一行一个）", "建筑\n结构\n给排水\n暖通\n电气", 5); if (m != 2) a.Bool("purge", "压缩文件", true); if (!a.Show()) return; string suf = a.S("suf").Trim(); if (m == 2 && fs.Any(f => suf.Length == 0 && string.Equals(Path.GetDirectoryName(f), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))) throw new KitException("和原文件同一个文件夹时，文件名后面要加点东西。");
        foreach (var f in fs)
        {
            string to = Path.Combine(dir, Path.GetFileNameWithoutExtension(f) + suf + ".rvt"); Document? d = null; try
            {
                if (File.Exists(to)) throw new KitException("目标文件夹里已经有同名文件，没有覆盖"); var mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(f); var info = BasicFileInfo.Extract(f); if (info.IsSavedInLaterVersion) throw new KitException("是更高版本的 Revit 存的"); if (m == 2) { if (!info.IsCentral) throw new KitException("不是中心文件"); WorksharingUtils.CreateNewLocal(mp, ModelPathUtils.ConvertUserVisiblePathToModelPath(to)); ok++; continue; }
                var oo = new OpenOptions { Audit = m == 0 && a.B("audit") }; if (info.IsWorkshared) oo.DetachFromCentralOption = m == 1 ? DetachFromCentralOption.DetachAndDiscardWorksets : DetachFromCentralOption.DetachAndPreserveWorksets; d = app.OpenDocumentFile(mp, oo); var so = new SaveAsOptions { Compact = a.B("purge"), MaximumBackups = 3 }; if (m == 0)
                {
                    if (!d.IsWorkshared) { d.EnableWorksharing("共享标高和轴网", "工作集1"); using var t = new Transaction(d, "建工作集"); t.Start(); foreach (var w in a.Lines("ws")) if (WorksetTable.IsWorksetNameUnique(d, w)) Workset.Create(d, w); t.Commit(); } so.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
                }
                d.SaveAs(to, so); if (m == 0 && a.B("rel")) { var ro = new RelinquishOptions(true); WorksharingUtils.RelinquishOwnership(d, ro, new TransactWithCentralOptions()); } ok++;
            }
            catch (Exception ex) when (ex is KitException or IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add(Path.GetFileName(f) + "：" + ex.Message.Split('\n')[0]); }
            finally { try { d?.Close(false); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }
        }
        c.Done($"处理好 {ok} 个文件，存在\n{dir}", bad);
    }

    /// <summary>TransmissionData 可以不打开文件就改链接路径。改之前先备份。</summary>
    private static void Links(Ctx c, string[] fs)
    {
        if (fs.Length == 0) throw new KitException("选的文件正开着，关掉再来。"); var all = new List<(string F, ElementId Id, string Path, string Kind)>(); var bad = new List<string>(); foreach (var f in fs) { try { var td = TransmissionData.ReadTransmissionData(ModelPathUtils.ConvertUserVisiblePathToModelPath(f)); if (td is null) { bad.Add(Path.GetFileName(f) + "：读不到链接记录"); continue; } foreach (var i in td.GetAllExternalFileReferenceIds()) { var r = td.GetLastSavedReferenceData(i); if (r.ExternalFileReferenceType is ExternalFileReferenceType.RevitLink or ExternalFileReferenceType.CADLink) all.Add((f, i, ModelPathUtils.ConvertModelPathToUserVisiblePath(r.GetPath()), r.ExternalFileReferenceType == ExternalFileReferenceType.RevitLink ? "Revit" : "CAD")); } } catch (Autodesk.Revit.Exceptions.ApplicationException ex) { bad.Add(Path.GetFileName(f) + "：" + ex.Message.Split('\n')[0]); } } if (all.Count == 0) throw new KitException("这些文件里没有链接。" + string.Join("\n", bad));
        var a = new Ask(c.Title, "这些路径里包含的文字会被替换：\n" + string.Join("\n", all.Select(x => Path.GetDirectoryName(x.Path)).Distinct().Take(8)), "central-kit-3").Text("a", "把", "", true).Text("b", "换成", "").Bool("rel", "只要文件名，换成和项目放在一起的相对路径", false); if (!a.Show()) return; string New(string p) => a.B("rel") ? Path.GetFileName(p) : Rep(p, a.S("a").Trim(), a.S("b").Trim()); var ch = all.Select(x => (x.F, x.Id, x.Path, x.Kind, To: New(x.Path))).Where(x => x.To != x.Path).ToList(); if (ch.Count == 0) throw new KitException("没有对得上的路径。"); var pick = Sheet.Pick(c.Title, "核对后写入。每个文件先备份一份（.bak）。下次打开时按新路径载入。", new[] { "文件", "种类", "现在", "改成", "新路径有没有文件" }, ch.Select(x => new object[] { Path.GetFileName(x.F), x.Kind, x.Path, x.To, File.Exists(Path.IsPathRooted(x.To) ? x.To : Path.Combine(Path.GetDirectoryName(x.F)!, x.To)) ? "有" : "没有" }).ToList(), "写入"); if (pick is null) return; int ok = 0;
        foreach (var g in pick.Select(i => ch[i]).GroupBy(x => x.F)) try { File.Copy(g.Key, $"{g.Key}.{DateTime.Now:MMdd-HHmmss}.bak"); var mp = ModelPathUtils.ConvertUserVisiblePathToModelPath(g.Key); var td = TransmissionData.ReadTransmissionData(mp); foreach (var x in g) td.SetDesiredReferenceData(x.Id, ModelPathUtils.ConvertUserVisiblePathToModelPath(x.To), Path.IsPathRooted(x.To) ? PathType.Absolute : PathType.Relative, true); td.IsTransmitted = true; TransmissionData.WriteTransmissionData(mp, td); ok += g.Count(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add(Path.GetFileName(g.Key) + "：" + ex.Message.Split('\n')[0]); } c.Done($"改了 {ok} 条链接路径。\n下次打开这些文件时，Revit 会提示文件「已传递」，选正常打开就行；中心文件要重新另存为中心。", bad);
    }
    private static string Rep(string s, string a, string b) => a.Length == 0 ? s : System.Text.RegularExpressions.Regex.Replace(s, System.Text.RegularExpressions.Regex.Escape(a), b.Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}
