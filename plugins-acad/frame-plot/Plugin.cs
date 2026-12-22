// 天河落 · 图框批量打印（frame-plot）：找出图里的图框，逐个打成 PDF 或送打印机；也能按图框拆成单个 DWG。不改原图。
// 参数（THLRUN frame-plot?k=v;...）给批处理 / 自动测试：
//   list=<csv> 只列出识别结果；pdf=<路径.pdf> 合成一个；pdfdir=<目录> 每张一个；split=<目录> 拆图；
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
            var job = new PlotJob { Frames = use, Device = Args.S(a, "device", "DWG To PDF.pc3"), Ctb = Args.S(a, "ctb"), PaperOverride = Args.S(a, "paper") };
            if (Args.S(a, "pdf").Length > 0) { job.PdfPath = Files.Free(Args.S(a, "pdf")); res.Append("\n" + Print(doc, job, out _)); }
            if (Args.S(a, "pdfdir").Length > 0) { job.PdfPaths = Paths(use, rule, doc, Args.S(a, "pdfdir"), ".pdf"); res.Append("\n" + Print(doc, job, out _)); }
            if (Args.S(a, "split").Length > 0) res.Append("\n" + Split(doc, use, rule, Args.S(a, "split"), Args.B(a, "origin", false), Args.S(a, "version", "2013")));
            return res.ToString();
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
            form.Frames = FrameRules.Sort(FrameRules.Detect(rd.Cands, rd.Texts), form.Order, rd.Layouts);
            while (true)
            {
                var act = form.Run();
                if (act == PlotForm.Do.Close) return "图框批量打印：已关闭。";
                if (act == PlotForm.Do.Sample) { PickSample(doc, rd, form); continue; }
                if (act == PlotForm.Do.Auto) { form.Frames = FrameRules.Sort(FrameRules.Detect(rd.Cands, rd.Texts), form.Order, rd.Layouts); continue; }
                foreach (var (k, v) in new[] { ("device", form.Device), ("ctb", form.Ctb), ("paper", form.Paper), ("order", form.Order), ("rule", form.Rule), ("one", form.OneFile ? "1" : "0"), ("origin", form.Origin ? "1" : "0"), ("version", form.Version) }) _kit.Set(k, v);
                _kit.Save();
                var sel = form.Selected;
                string msg, show = null;
                try
                {
                    if (act == PlotForm.Do.Print)
                    {
                        var job = new PlotJob { Frames = sel, Device = form.Device, Ctb = form.Ctb, PaperOverride = form.Paper };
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
            var n = Plotter.Run(doc, job, warn, out var cancelled);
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
