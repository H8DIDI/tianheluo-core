// 天河落 · 图框批量打印（frame-plot）：找出图里的图框，逐个打成 PDF 或送打印机；也能按图框拆成单个 DWG。不改原图。
// 参数（THLRUN frame-plot?k=v;...）给批处理 / 自动测试：
//   list=<csv> 只列出识别结果；pdf=<路径.pdf> 合成一个；pdfdir=<目录> 每张一个；split=<目录> 拆图；
//   files=<文件夹，或用 | 隔开的多个 DWG> 配合 pdfdir= 一次打多个文件；water=<水印文字>
//   device= ctb= paper=A3 rule={图号} {图名} block=<图框块名> origin=1 version=2013
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Thl.Acad.Frames
{
    public class Plugin
    {
        const string Title = "天河落 · 图框批量打印";
        readonly Kit _kit = new Kit("frame-plot");

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            try
            {
                if (doc == null) return "图框批量打印：请先打开图纸。";
                bool auto = args != null && args.Count > 0;
                if (!auto && Ui.IsConsole) return "图框批量打印：无界面运行时需要参数，比如 pdf=<路径.pdf>。";
                if (auto && Args.S(args, "files").Length > 0) return "图框批量打印：" + BatchFiles(doc, args);
                Reader rd;
                using (doc.LockDocument()) rd = Reader.Read(doc.Database);
                return auto ? Batch(doc, rd, args) : Interactive(doc, rd);
            }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (!Ui.IsConsole && (args == null || args.Count == 0)) MessageBox.Show("没做完：" + ex.Message, Title);
                return "图框批量打印出错：" + ex.Message;
            }
        }

        static string BaseName(Document doc) => Path.GetFileNameWithoutExtension(doc.Name);
        // 没保存过的图 doc.Name 只有文件名
        static string SourceDir(Document doc) => Path.IsPathRooted(doc.Name) ? Path.GetDirectoryName(doc.Name) : "";

        static DwgVersion Ver(string s) => s == "2018" ? DwgVersion.AC1032 : s == "2010" ? DwgVersion.AC1024 : s == "2007" ? DwgVersion.AC1021 : s == "2004" ? DwgVersion.AC1800 : DwgVersion.AC1027;

        string Batch(Document doc, Reader rd, IDictionary<string, string> a)
        {
            var block = Args.S(a, "block");
            var fs = FrameRules.Sort(FrameRules.Detect(rd.Cands, rd.Texts, block.Length > 0 ? new Cand { Block = block } : null), FrameRules.Orders[0], rd.Layouts);
            var res = new StringBuilder($"图框批量打印：找到 {fs.Count} 个图框，默认打 {fs.Count(f => f.Use)} 个。");
            var list = Args.S(a, "list");
            if (list.Length > 0)
            {
                var sb = new StringBuilder("打印,位置,图号,图名,图幅,比例,X0,Y0,X1,Y1,依据\r\n");
                foreach (var f in fs)
                    sb.AppendLine(string.Join(",", new[] { f.Use ? "1" : "0", f.SpaceText, f.Number, f.Title, f.Paper, f.ScaleText, Args.F(f.X0), Args.F(f.Y0), Args.F(f.X1), Args.F(f.Y1), f.Basis }.Select(v => "\"" + v.Replace("\"", "\"\"") + "\"")));
                File.WriteAllText(list, sb.ToString(), new UTF8Encoding(true));
            }
            var use = fs.Where(f => f.Use).ToList();
            if (use.Count == 0) return res.ToString();
            var rule = Args.S(a, "rule", "{图号} {图名}");
            var job = new PlotJob { Frames = use, Device = Args.S(a, "device", "DWG To PDF.pc3"), Ctb = Args.S(a, "ctb"), PaperOverride = Args.S(a, "paper"), Stamp = Water(a), Texts = rd.Texts };
            if (Args.S(a, "pdf").Length > 0) { job.PdfPath = Files.Free(Args.S(a, "pdf")); res.Append("\n" + Print(doc, job, out _)); }
            if (Args.S(a, "pdfdir").Length > 0) { job.PdfPaths = Paths(use, rule, doc, Args.S(a, "pdfdir"), ".pdf"); res.Append("\n" + Print(doc, job, out _)); }
            if (Args.S(a, "split").Length > 0) res.Append("\n" + Split(doc, use, rule, Args.S(a, "split"), Args.B(a, "origin", false), Args.S(a, "version", "2013")));
            return res.ToString();
        }

        static StampSet Water(IDictionary<string, string> a) => new StampSet { Water = Args.S(a, "water"), On = true };

        // ---------------------------------------------------------------- 一次打多个文件
        readonly Dictionary<string, (List<FrameText> texts, List<string> layouts)> _files = new Dictionary<string, (List<FrameText>, List<string>)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>后台读每个文件，认图框。读不了的写进 bad。</summary>
        List<Frame> ReadFiles(List<string> files, string order, List<string> bad)
        {
            var all = new List<Frame>(); _files.Clear();
            foreach (var p in files)
                try
                {
                    using (var s = new SideDb(p, true))
                    {
                        try { s.Db.ResolveXrefs(true, false); } catch { }      // 图框常在外部参照里
                        var r = Reader.Read(s.Db); var fs = FrameRules.Sort(FrameRules.Detect(r.Cands, r.Texts), order, r.Layouts); if (fs.Count == 0) bad.Add(Path.GetFileName(p) + "：没认出图框");
                        foreach (var f in fs) f.File = p; all.AddRange(fs); _files[p] = (r.Texts, r.Layouts);
                    }
                }
                catch (Exception ex) { bad.Add(Path.GetFileName(p) + "：" + ex.Message); }
            return all;
        }

        List<Frame> SortFiles(List<Frame> fs, string order) => fs.GroupBy(f => f.File).SelectMany(g => FrameRules.Sort(g.ToList(), order, _files.TryGetValue(g.Key, out var x) ? x.layouts : new List<string>())).ToList();

        string BatchFiles(Document doc, IDictionary<string, string> a)
        {
            var src = Args.S(a, "files"); var files = Directory.Exists(src) ? Directory.GetFiles(src, "*.dwg").OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList() : src.Split('|').Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); var bad = new List<string>(); var fs = ReadFiles(files, FrameRules.Orders[0], bad).Where(f => f.Use).ToList(); var dir = Args.S(a, "pdfdir"); if (dir.Length == 0) return "files= 要和 pdfdir= 一起用。";
            return $"{files.Count} 个文件里找到 {fs.Count} 个图框。\n" + PrintFiles(doc, fs, new PlotJob { Device = Args.S(a, "device", "DWG To PDF.pc3"), Ctb = Args.S(a, "ctb"), PaperOverride = Args.S(a, "paper"), Stamp = Water(a) }, !Args.B(a, "each", false), Args.S(a, "rule", "{图号} {图名}"), dir, bad, out _);
        }

        /// <summary>逐个打开（只读）、打印、不保存关掉。本来就开着的直接打，不关。</summary>
        string PrintFiles(Document back, List<Frame> fs, PlotJob set, bool one, string rule, string dir, List<string> bad, out string first)
        {
            var dm = AcApp.DocumentManager; int n = 0, ok = 0; var warn = new List<string>(); first = null; var stop = false;
            foreach (var g in fs.GroupBy(f => f.File))
            {
                if (stop) break; var name = Path.GetFileNameWithoutExtension(g.Key); Document d = null; var mine = false;
                try
                {
                    d = dm.Cast<Document>().FirstOrDefault(x => string.Equals(x.Name, g.Key, StringComparison.OrdinalIgnoreCase)); if (d == null) { d = dm.Open(g.Key, true); mine = true; } dm.MdiActiveDocument = d; var l = g.ToList();
                    var job = new PlotJob { Frames = l, Device = set.Device, Ctb = set.Ctb, PaperOverride = set.PaperOverride, Stamp = set.Stamp, Texts = _files[g.Key].texts };
                    if (Plotter.IsPdf(job.Device)) { if (one) job.PdfPath = Files.Free(Path.Combine(dir, Files.Safe(name) + ".pdf")); else job.PdfPaths = FrameRules.Names(rule, l, name, Files.Safe).Select(x => Files.Free(Path.Combine(dir, x + ".pdf"))).ToList(); }
                    var w = new List<string>(); int k; using (new Stamper(d, l, job.Texts, job.Stamp, w)) k = Plotter.Run(d, job, w, out stop); n += k; ok++; warn.AddRange(w.Select(x => name + "：" + x));
                    var made = job.PdfPath != null ? new List<string> { job.PdfPath } : job.PdfPaths != null ? job.PdfPaths.Take(k).ToList() : new List<string>(); foreach (var p in made) if (!File.Exists(p)) bad.Add(Path.GetFileName(p) + "：没有生成"); else if (first == null) first = p;
                }
                catch (Exception ex) { _kit.Log(g.Key + " " + ex); bad.Add(name + "：" + ex.Message); }
                finally { if (mine && d != null) try { dm.MdiActiveDocument = back; d.CloseAndDiscard(); } catch (Exception ex) { _kit.Log("关不掉 " + g.Key + " " + ex.Message); } }
            }
            try { dm.MdiActiveDocument = back; } catch { }
            var msg = (stop ? "已停止，" : "") + $"打了 {ok} 个文件，{n} 张。" + (Plotter.IsPdf(set.Device) ? "\n存在 " + dir : $"\n已送到「{set.Device}」。") + (bad.Count > 0 ? "\n\n有问题的：\n" + string.Join("\n", bad.Take(12)) + (bad.Count > 12 ? "\n……" : "") : "") + (warn.Count > 0 ? "\n\n" + string.Join("\n", warn.Distinct().Take(12)) + (warn.Distinct().Count() > 12 ? "\n……" : "") : "");
            _kit.Log(msg.Replace("\n", " ")); return msg;
        }

        string SplitFiles(List<Frame> fs, PlotForm form)
        {
            int n = 0; var bad = new List<string>(); foreach (var g in fs.Where(f => f.Space.Length == 0).GroupBy(f => f.File))
                try
                {
                    var l = g.ToList(); var paths = FrameRules.Names(form.Rule, l, Path.GetFileNameWithoutExtension(g.Key), Files.Safe).Select(x => Files.Free(Path.Combine(form.Dir, x + ".dwg"))).ToList();
                    using (var s = new SideDb(g.Key, true)) foreach (var r in Splitter.Run(s.Db, Path.GetDirectoryName(g.Key), l, paths, form.Origin, Ver(form.Version), null)) if (r.Error == null) n++; else bad.Add(Path.GetFileName(r.Path) + "：" + r.Error);
                }
                catch (Exception ex) { bad.Add(Path.GetFileName(g.Key) + "：" + ex.Message); }
            var msg = $"拆出 {n} 个 DWG，存在 {form.Dir}\n原图没有改动。" + (bad.Count > 0 ? "\n\n没拆成的：\n" + string.Join("\n", bad.Take(12)) : ""); _kit.Log(msg.Replace("\n", " ")); return msg;
        }

        static List<string> Paths(List<Frame> fs, string rule, Document doc, string dir, string ext) =>
            FrameRules.Names(rule, fs, BaseName(doc), Files.Safe).Select(n => Files.Free(Path.Combine(dir, n + ext))).ToList();

        string Interactive(Document doc, Reader rd)
        {
            var src = SourceDir(doc);
            var form = new PlotForm
            {
                Layouts = rd.Layouts, Devices = Plotter.Devices(), Styles = Plotter.Styles(), FileName = BaseName(doc),
                DefaultDir = src.Length > 0 ? Path.Combine(src, "PDF") : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Device = _kit.Get("device"), Ctb = _kit.Get("ctb", "monochrome.ctb"), Paper = _kit.Get("paper"), Order = _kit.Get("order", FrameRules.Orders[0]), Rule = _kit.Get("rule", "{图号} {图名}"),
                OneFile = _kit.Get("one", "1") == "1", Origin = _kit.Get("origin") == "1", Version = _kit.Get("version", "2013"),
                ShowDialog = Ui.Show, Zoom = f => { try { ViewUtil.Zoom(doc, f.Space, f.X0, f.Y0, f.X1, f.Y1); } catch (Exception ex) { _kit.Log("定位失败 " + ex.Message); } },
            };
            form.Stamp = StampSet.Load(_kit.Get("stamp")); form.Sorter = (l, o) => form.Multi ? SortFiles(l, o) : FrameRules.Sort(l, o, rd.Layouts); var list = _kit.Get("files").Split('\n').Where(x => x.Length > 0).ToList();
            form.Frames = FrameRules.Sort(FrameRules.Detect(rd.Cands, rd.Texts), form.Order, rd.Layouts);
            while (true)
            {
                var act = form.Run();
                if (act == PlotForm.Do.Close) return "图框批量打印：已关闭。";
                if (act == PlotForm.Do.Sample) { PickSample(doc, rd, form); continue; }
                if (act == PlotForm.Do.Files)
                {
                    Func<List<string>> get; using (var w = StampForm.Files(list, out get)) if (Ui.Show(w, "frame-plot-files") != DialogResult.OK) continue; list = get(); _kit.Set("files", string.Join("\n", list)); _kit.Save(); var bad = new List<string>(); List<Frame> fs; using (new Busy(doc)) fs = ReadFiles(list, form.Order, bad);
                    if (bad.Count > 0) MessageBox.Show("这些文件没有放进列表：\n" + string.Join("\n", bad.Take(15)) + (bad.Count > 15 ? "\n……" : ""), Title); if (fs.Count > 0) { form.Frames = fs; form.Multi = true; form.DefaultDir = Path.Combine(BatchOut.CommonDir(list), "PDF"); form.Dir = ""; } continue;
                }
                if (act == PlotForm.Do.Auto) { form.Multi = false; form.Frames = FrameRules.Sort(FrameRules.Detect(rd.Cands, rd.Texts), form.Order, rd.Layouts); continue; }
                foreach (var (k, v) in new[] { ("device", form.Device), ("ctb", form.Ctb), ("paper", form.Paper), ("order", form.Order), ("rule", form.Rule), ("one", form.OneFile ? "1" : "0"), ("origin", form.Origin ? "1" : "0"), ("version", form.Version), ("stamp", form.Stamp.Save()) }) _kit.Set(k, v);
                _kit.Save();
                var sel = form.Selected;
                string msg, show = null;
                try
                {
                    if (form.Multi)
                        msg = act == PlotForm.Do.Print ? PrintFiles(doc, sel, new PlotJob { Device = form.Device, Ctb = form.Ctb, PaperOverride = form.Paper, Stamp = form.Stamp }, form.OneFile, form.Rule, form.Dir, new List<string>(), out show) : SplitFiles(sel, form);
                    else if (act == PlotForm.Do.Print)
                    {
                        var job = new PlotJob { Frames = sel, Device = form.Device, Ctb = form.Ctb, PaperOverride = form.Paper, Stamp = form.Stamp, Texts = rd.Texts };
                        if (Plotter.IsPdf(form.Device))
                        {
                            if (form.OneFile) job.PdfPath = Files.Free(Path.Combine(form.Dir, Files.Safe(BaseName(doc)) + ".pdf"));
                            else job.PdfPaths = Paths(sel, form.Rule, doc, form.Dir, ".pdf");
                        }
                        msg = Print(doc, job, out show);
                    }
                    else
                    {
                        var dir = form.Dir;
                        msg = Split(doc, sel.Where(f => f.Space.Length == 0).ToList(), form.Rule, dir, form.Origin, form.Version);
                        show = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.dwg").OrderByDescending(File.GetLastWriteTime).FirstOrDefault() : null;
                    }
                }
                catch (Exception ex) { _kit.Log("出错 " + ex); MessageBox.Show("没做完：" + ex.Message, Title); continue; }
                MessageBox.Show(msg, Title);
                if (show != null && File.Exists(show)) Files.Reveal(show);
                return "图框批量打印：" + msg;
            }
        }

        void PickSample(Document doc, Reader rd, PlotForm form)
        {
            var r = doc.Editor.GetEntity(new PromptEntityOptions("\n点一个图框（图块，或图框的边线）："));
            if (r.Status != PromptStatus.OK) return;
            Cand s;
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                var e = (Entity)tr.GetObject(r.ObjectId, OpenMode.ForRead);
                var owner = (BlockTableRecord)tr.GetObject(e.OwnerId, OpenMode.ForRead);
                var space = owner.IsLayout ? ((Layout)tr.GetObject(owner.LayoutId, OpenMode.ForRead)) : null;
                s = rd.Sample(e, space == null || space.ModelType ? "" : space.LayoutName);
                tr.Commit();
            }
            if (s == null) { MessageBox.Show("点到的不是矩形图框。请点图框的图块，或矩形图框的边。", Title); return; }
            if (s.Block.Length > 0 && !rd.Cands.Any(c => c.Block == s.Block)) rd.Cands.Add(s);
            var fs = FrameRules.Detect(rd.Cands, rd.Texts, s);
            if (fs.Count == 0) { MessageBox.Show("没找到同样的图框。", Title); return; }
            form.Frames = FrameRules.Sort(fs, form.Order, rd.Layouts);
        }

        string Print(Document doc, PlotJob job, out string first)
        {
            var warn = new List<string>();
            int n; bool cancelled; using (new Stamper(doc, job.Frames, job.Texts, job.Stamp, warn)) n = Plotter.Run(doc, job, warn, out cancelled);
            first = job.PdfPath ?? job.PdfPaths?.FirstOrDefault();
            var missing = job.PdfPaths == null ? (job.PdfPath != null && !File.Exists(job.PdfPath) ? 1 : 0) : job.PdfPaths.Take(n).Count(p => !File.Exists(p));
            var msg = (cancelled ? $"已停止，打了 {n}/{job.Frames.Count} 张。" : $"打完 {n} 张。")
                + (job.PdfPath != null ? "\n" + job.PdfPath : job.PdfPaths != null ? "\n存在 " + Path.GetDirectoryName(first) : $"\n已送到「{job.Device}」。")
                + (missing > 0 ? $"\n注意：有 {missing} 个 PDF 没有生成，请看一下打印机设置。" : "")
                + (warn.Count > 0 ? "\n\n" + string.Join("\n", warn.Distinct().Take(12)) + (warn.Distinct().Count() > 12 ? "\n……" : "") : "");
            _kit.Log(msg.Replace("\n", " "));
            return msg;
        }

        string Split(Document doc, List<Frame> fs, string rule, string dir, bool origin, string version)
        {
            fs = fs.Where(f => f.Space.Length == 0).ToList();
            var paths = Paths(fs, rule, doc, dir, ".dwg");
            List<Splitter.Result> rs;
            using (doc.LockDocument())
                rs = Splitter.Run(doc.Database, SourceDir(doc), fs, paths, origin, Ver(version), i => { try { doc.Editor.WriteMessage($"\n拆图 {i + 1}/{fs.Count}：{Path.GetFileName(paths[i])}"); } catch { } });
            var bad = rs.Where(r => r.Error != null).ToList(); var cross = rs.Where(r => r.Error == null && r.Crossing > 0).ToList();
            var msg = $"拆出 {rs.Count - bad.Count} 个 DWG，存在 {dir}\n原图没有改动。"
                + (cross.Count > 0 ? $"\n\n{cross.Count} 张里有跨出图框的对象，整个带过去了：\n" + string.Join("\n", cross.Take(8).Select(r => $"{Path.GetFileName(r.Path)}：{r.Crossing} 个")) : "")
                + (bad.Count > 0 ? $"\n\n{bad.Count} 张没拆成：\n" + string.Join("\n", bad.Take(8).Select(r => $"{Path.GetFileName(r.Path)}：{r.Error}")) : "");
            _kit.Log(msg.Replace("\n", " "));
            return msg;
        }
    }
}
