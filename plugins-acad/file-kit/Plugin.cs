// 天河落 · 图纸文件工具（file-kit）：批量改名、跑脚本、清信息、出清单。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;

namespace Thl.Acad.FileKit
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "file-kit"; protected override string Name => "图纸文件工具"; protected override string Note => "改之前都会先列清单。改名可以撤销。";
        const string Dwg = "CAD 图纸|*.dwg;*.dxf", Any = "全部文件|*.*"; static string[] In(Vals v) => v.Lines("f").Select(x => x.Trim('"')).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        static string LogDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD", "rename");

        /// <summary>图框图块的属性，先看布局再看模型空间，取第一个带这些属性的图块。</summary>
        static Dictionary<string, string> Attrs(string file, ICollection<string> want, string block)
        {
            var best = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); using (var s = new SideDb(file, false)) using (var tr = s.Db.TransactionManager.StartOpenCloseTransaction())
            {
                var lays = ((DBDictionary)tr.GetObject(s.Db.LayoutDictionaryId, OpenMode.ForRead)).Cast<DBDictionaryEntry>().Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).OrderBy(l => l.ModelType ? 1 : 0).ThenBy(l => l.TabOrder); foreach (var l in lays) foreach (ObjectId id in (BlockTableRecord)tr.GetObject(l.BlockTableRecordId, OpenMode.ForRead))
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is BlockReference b) || b.AttributeCollection.Count == 0) continue; if (block != "" && !string.Equals(((BlockTableRecord)tr.GetObject(b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord, OpenMode.ForRead)).Name, block, StringComparison.OrdinalIgnoreCase)) continue;
                    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (ObjectId a in b.AttributeCollection) { var t = (AttributeReference)tr.GetObject(a, OpenMode.ForRead); d[t.Tag] = t.IsMTextAttribute ? t.MTextAttribute.Text.Replace("\r\n", " ") : t.TextString; } if (d.Keys.Count(want.Contains) > best.Keys.Count(want.Contains)) best = d; if (want.All(best.ContainsKey)) return best;
                }
            }
            return best;
        }

        string Rename(Vals v)
        {
            var fs = In(v); if (fs.Length == 0) throw new ToolMsg("这些文件都找不到。"); var l = new List<(string Old, string New)>(); var why = new List<string>(); int m = v.I("m"), i = 0; Dictionary<string, string> map = null; if (m == 2) { map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); foreach (var r in Excel(v.S("x"), 2, 0)) if (r.Length > 1 && r[1].Length > 0) map[Path.GetFileNameWithoutExtension(r[0])] = r[1]; }
            var want = System.Text.RegularExpressions.Regex.Matches(v.S("t"), @"\{([^{}]+)\}").Cast<System.Text.RegularExpressions.Match>().Select(q => q.Groups[1].Value.Trim()).Where(q => !new[] { "名", "号", "日期", "文件夹" }.Contains(q)).ToList(); foreach (var f in fs)
            {
                var bas = Path.GetFileNameWithoutExtension(f); var ext = Path.GetExtension(f); string n, w = ""; if (m == 0) n = NameRules.Swap(bas, v.Lines("r"), v.B("re"));
                else if (m == 2) { if (!map.TryGetValue(bas, out n)) { n = bas; w = "表里没有"; } else if (n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - ext.Length); }
                else { var miss = new List<string>(); Dictionary<string, string> a = null; if (want.Count > 0) { if (!ext.Equals(".dwg", StringComparison.OrdinalIgnoreCase)) w = "不是 DWG，读不了图框"; else try { a = Attrs(f, want, v.S("b").Trim()); } catch (Exception x) { w = "打不开：" + x.Message; } } n = NameRules.Fill(v.S("t"), f, (v.I("n0") + i).ToString("D" + v.I("nd")), k => a != null && a.TryGetValue(k, out var y) ? y : null, miss); if (miss.Count > 0 && w == "") w = "图框里没有 " + string.Join("、", miss.Distinct()); i++; }
                l.Add((f, Path.Combine(Path.GetDirectoryName(f), NameRules.Clean(n) + ext))); why.Add(w);
            }
            var ck = NameRules.Check(l, File.Exists); var rows = l.Select((x, k) => { var s = why[k] != "" ? why[k] : ck[k]; return new PickRow { Cells = new[] { Path.GetFileName(x.Old), Path.GetFileName(x.New), s, Path.GetDirectoryName(x.Old) }, Tag = x, On = s == "" }; }).ToList();
            if (!Quiet) { var p = new PickList { Title = Title, Head = $"{rows.Count(r => r.On)} 个可以改。没勾的看「说明」一列。", Columns = new[] { ("原来", 250), ("改成", 290), ("说明", 150), ("文件夹", 200) }, Rows = rows, Buttons = { ("改名", true) } }; using (var f = p.Create()) if (Ui.Show(f, Id + "-list") != DialogResult.OK) throw new OperationCanceledException(); }
            var go = rows.Where(r => r.On).Select(r => ((string Old, string New))r.Tag).Where(x => x.Old != x.New).ToList(); if (go.Count == 0) return "没有要改的。"; var bad = NameRules.Check(go, File.Exists).FirstOrDefault(s => s != ""); if (bad != null) throw new ToolMsg("勾选的里面有问题：" + bad);
            try { NameRules.Move(go); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { throw new ToolMsg("没改成，已经全部恢复原名：" + x.Message + "\n有没有图纸正开着？"); }
            Directory.CreateDirectory(LogDir); File.WriteAllLines(Path.Combine(LogDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt"), go.Select(x => x.Old + "|" + x.New), Encoding.UTF8); return $"改了 {go.Count} 个文件名。改错了可以用「撤销上次改名」。\n注意：别的图如果参照了这些文件，要重新指定路径。";
        }

        static string CoreExe => Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "accoreconsole.exe");
        string Script(Vals v)
        {
            var fs = In(v).Where(f => f.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)).ToArray(); if (fs.Length == 0) throw new ToolMsg("没有 DWG 文件。"); if (!File.Exists(CoreExe)) throw new ToolMsg("找不到 AutoCAD 的后台程序 accoreconsole.exe。"); var body = v.I("src") == 0 ? v.S("s") : File.ReadAllText(v.S("sf")); if (body.Trim() == "") throw new ToolMsg("脚本是空的。");
            if (!Quiet && MessageBox.Show($"会在 {fs.Length} 张图的副本上跑这段脚本，原图不动。脚本能做的事很多，请确认来源可靠：\n\n" + (body.Length > 600 ? body.Substring(0, 600) + "…" : body), Title, MessageBoxButtons.OKCancel) != DialogResult.OK) throw new OperationCanceledException();
            var root = BatchOut.CommonDir(fs); var dir = Path.Combine(root, "THL-脚本-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); Directory.CreateDirectory(dir); var scr = Path.Combine(dir, "运行的脚本.scr"); body = body.Replace("\r\n", "\n").TrimEnd('\n') + "\n" + (v.B("save") ? "_.QSAVE\n" : ""); File.WriteAllText(scr, body.Replace("\n", "\r\n"), body.All(c => c < 128) ? new UTF8Encoding(false) : Ansi());
            var rows = new List<string[]> { new[] { "图纸", "结果", "用时 s" } }; int ok = 0; foreach (var f in fs)
            {
                var dst = Path.Combine(dir, f.Substring(root.TrimEnd('\\', '/').Length + 1)); Directory.CreateDirectory(Path.GetDirectoryName(dst)); File.Copy(f, dst, true); File.SetAttributes(dst, FileAttributes.Normal); var sw = Stopwatch.StartNew(); string r;
                try
                {
                    var si = new ProcessStartInfo(CoreExe, $"/i \"{dst}\" /s \"{scr}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.Unicode }; var log = new StringBuilder(); using (var p = new Process { StartInfo = si }) { p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.AppendLine(e.Data); }; p.Start(); p.BeginOutputReadLine(); p.ErrorDataReceived += (_, __) => { }; p.BeginErrorReadLine(); if (!p.WaitForExit(v.I("to") * 1000)) { try { p.Kill(); } catch (InvalidOperationException) { } r = "超时，停掉了"; } else { p.WaitForExit(); r = p.ExitCode == 0 ? "完成" : "退出码 " + p.ExitCode; } }
                    lock (log) File.WriteAllText(Path.ChangeExtension(dst, ".log.txt"), log.ToString(), Encoding.UTF8);
                }
                catch (System.ComponentModel.Win32Exception x) { r = "启动不了：" + x.Message; }
                if (r == "完成") ok++; rows.Add(new[] { Path.GetFileName(f), r, sw.Elapsed.TotalSeconds.ToString("0.0", Args.IC) });
            }
            XlsxLite.Write(Path.Combine(dir, "结果.xlsx"), Sheet("结果", rows)); if (!Quiet) Files.Reveal(scr); return $"{ok}/{fs.Length} 张跑完。处理过的图、每张图的命令行记录和结果表都在：\n{dir}";
        }
        static Encoding Ansi()
        {
#if !NETFRAMEWORK
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
#endif
            return Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        }

        string Clean(Vals v)
        {
            var fs = In(v).Where(f => f.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)).ToArray(); if (fs.Length == 0) throw new ToolMsg("没有 DWG 文件。"); var o = new BatchOut(fs, "清信息", v.B("ip")); int ok = 0; var bad = new List<string>(); foreach (var f in fs) try
                {
                    var b = o.Busy(f); if (b != null) { bad.Add(Path.GetFileName(f) + "：" + b); continue; } using (var s = new SideDb(f, true))
                    {
                        var i = new DatabaseSummaryInfoBuilder(s.Db.SummaryInfo); if (v.B("a")) { i.Author = v.S("na"); i.LastSavedBy = v.S("na"); } if (v.B("t")) { i.Title = ""; i.Subject = ""; i.Keywords = ""; i.Comments = ""; i.RevisionNumber = ""; i.HyperlinkBase = ""; } if (v.B("c")) i.CustomPropertyTable.Clear(); s.Db.SummaryInfo = i.ToDatabaseSummaryInfo();
                        if (v.B("x")) using (var tr = s.Db.TransactionManager.StartTransaction()) { foreach (ObjectId id in (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(s.Db), OpenMode.ForRead)) { var e = (Entity)tr.GetObject(id, OpenMode.ForRead); if (e.Hyperlinks.Count > 0) { e.UpgradeOpen(); e.Hyperlinks.Clear(); } } tr.Commit(); } o.Save(s.Db, f);
                    }
                    ok++;
                }
                catch (Exception x) { bad.Add(Path.GetFileName(f) + "：" + x.Message); }
            return $"清好了 {ok} 张。" + (v.B("ip") ? "原图备份在：" : "新图在：") + "\n" + o.OutDir + (bad.Count > 0 ? "\n没做成的：\n" + string.Join("\n", bad) : "");
        }

        string List(Vals v)
        {
            var rows = new List<string[]> { new[] { "文件", "大小 KB", "修改日期", "版本", "作者", "最后保存", "布局数", "外部参照", "文件夹" } }; foreach (var f in In(v)) { var i = new FileInfo(f); var r = new[] { i.Name, (i.Length / 1024).ToString(), i.LastWriteTime.ToString("yyyy-MM-dd HH:mm"), "", "", "", "", "", i.DirectoryName }; if (i.Extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase)) try { using (var s = new SideDb(f, false)) using (var tr = s.Db.TransactionManager.StartOpenCloseTransaction()) { r[3] = Ver(s.Db.OriginalFileVersion); r[4] = s.Db.SummaryInfo.Author; r[5] = s.Db.SummaryInfo.LastSavedBy; r[6] = (((DBDictionary)tr.GetObject(s.Db.LayoutDictionaryId, OpenMode.ForRead)).Count - 1).ToString(); r[7] = string.Join("、", ((BlockTable)tr.GetObject(s.Db.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>().Select(q => (BlockTableRecord)tr.GetObject(q, OpenMode.ForRead)).Where(q => q.IsFromExternalReference).Select(q => q.Name)); } } catch (Exception x) { r[3] = "打不开：" + x.Message; } rows.Add(r); }
            if (Quiet) return $"{rows.Count - 1} 个文件。"; var o = SaveTo("Excel|*.xlsx", "文件清单"); SaveXlsx(o, Sheet("文件清单", rows)); Files.Reveal(o); return $"{rows.Count - 1} 个文件，存到 {o}";
        }
        static string Ver(DwgVersion v) { switch (v) { case DwgVersion.AC1032: return "2018"; case DwgVersion.AC1027: return "2013"; case DwgVersion.AC1024: return "2010"; case DwgVersion.AC1021: return "2007"; case DwgVersion.AC1800: return "2004"; case DwgVersion.AC1015: return "2000"; default: return v.ToString(); } }

        protected override void Define()
        {
            Add("name", "批量改文件名", "不只图纸，别的文件也能改。改之前列清单，新名字重复的会标出来。", Rename).Files("f", "文件", Any, 6).Choice("m", "怎么改", new[] { "替换名字里的字", "按模板起名", "按 Excel 对照表" }).Memo("r", "一行一条：原来=换成", "（送审版）=\nV1=V2", 4).If(v => v.I("m") == 0).Bool("re", "左边是正则表达式", false).If(v => v.I("m") == 0).Text("t", "模板", "{图号} {图名}", "{名} 原名 {号} 序号 {日期} {文件夹}，其他当图框属性").If(v => v.I("m") == 1).Text("b", "图框图块名", "", "空着自动找带这些属性的").If(v => v.I("m") == 1).Num("n0", "序号从", 1, 0).If(v => v.I("m") == 1).Num("nd", "序号几位", 2, 1, 8).If(v => v.I("m") == 1).Open("x", "Excel：第一列原名，第二列新名", "Excel|*.xlsx;*.xlsm;*.csv").If(v => v.I("m") == 2);
            Add("undo", "撤销上次改名", "把最近一次用这个插件改的名字改回去。可以连着按。", v => { var f = Directory.Exists(LogDir) ? Directory.GetFiles(LogDir, "*.txt").OrderBy(x => x).LastOrDefault() : null; if (f == null) return "没有可以撤销的改名。"; var l = File.ReadAllLines(f, Encoding.UTF8).Select(x => x.Split('|')).Where(x => x.Length == 2).Select(x => (Old: x[1], New: x[0])).ToList(); int gone = l.RemoveAll(x => !File.Exists(x.Old)); var e = NameRules.Check(l, File.Exists).FirstOrDefault(s => s != "" && s != "不用改"); if (e != null) throw new ToolMsg("改不回去：" + e); NameRules.Move(l); File.Delete(f); return $"{l.Count} 个文件改回原名。" + (gone > 0 ? $"另有 {gone} 个找不到了。" : ""); });
            Add("scr", "一批图跑脚本", "把命令行脚本（.scr）在很多图上各跑一遍，用 AutoCAD 自带的后台程序，不用一张张打开。在副本上做，原图不动。", Script).Files("f", "图纸", Dwg, 5).Choice("src", "脚本", new[] { "下面写", "选 .scr 文件" }).Memo("s", "一行一步，跟命令行里敲的一样", "_.-PURGE\n_A\n*\n_N\n_.ZOOM\n_E", 6).If(v => v.I("src") == 0).Open("sf", "脚本文件", "脚本|*.scr").If(v => v.I("src") == 1).Bool("save", "跑完保存", true).Num("to", "一张图最多等几秒", 180, 5, 7200);
            Add("info", "清掉个人信息", "发给外面之前，把作者、最后保存的人、标题备注、自定义属性、超链接去掉或换掉。", Clean).Files("f", "图纸", Dwg, 6).Bool("a", "作者和最后保存的人", true).Text("na", "换成", "", "空着就清掉").Bool("t", "标题、主题、关键字、备注", true).Bool("c", "自定义属性", false).Bool("x", "模型里的超链接", false).Bool("ip", "直接改原图（先备份）", false);
            Add("list", "图纸文件清单", "大小、日期、DWG 版本、作者、布局数、外部参照，存成 Excel。", List).Files("f", "文件", Any);
        }
    }
}
