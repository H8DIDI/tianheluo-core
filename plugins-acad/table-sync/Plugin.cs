// 天河落 · Excel 表格互通（table-sync）：Excel → CAD 表格、CAD 表格 → Excel、两边改了互相更新；线和文字画的表导出 Excel。
// 参数（THLRUN table-sync?k=v;...）给批处理 / 自动测试：
//   insert=<xlsx> sheet= range= at=x,y height=3.5；update=1 用 Excel 更新全部已关联的表；writeback=1 写回 Excel；export=<xlsx> 导出模型空间里全部 CAD 表格
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Tables
{
    partial class LinkedTable { public ObjectId Id; }

    public class Plugin
    {
        const string Title = "天河落 · Excel 表格互通";
        readonly Kit _kit = new Kit("table-sync");
        Document _doc;
        bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            _doc = doc; _ui = args == null || args.Count == 0;
            if (doc == null) return "Excel 表格互通：请先打开图纸。";
            if (_ui && Ui.IsConsole) return "Excel 表格互通：无界面运行时需要参数。";
            try { return "Excel 表格互通：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show(Explain(ex), Title);
                return "Excel 表格互通出错：" + ex.Message;
            }
        }

        static string Explain(Exception ex) => ex is IOException ? "文件用不了，可能正被 Excel 打开着。关掉以后再试。\n\n" + ex.Message : "没做完，图没有改动：" + ex.Message;

        string DwgDir => Path.IsPathRooted(_doc.Name) ? Path.GetDirectoryName(_doc.Name) : "";

        string Batch(IDictionary<string, string> a)
        {
            var msg = new List<string>();
            if (Args.S(a, "insert").Length > 0)
            {
                var l = new Link { File = Args.S(a, "insert"), Sheet = Args.S(a, "sheet"), Range = Args.S(a, "range") };
                var b = XlsxLite.Read(l.File); if (l.Sheet.Length == 0) l.Sheet = b.Sheets[0].Name;
                var p = Args.S(a, "at", "0,0").Split(',');
                msg.Add(Insert(b, l, new Point3d(double.Parse(p[0], Args.IC), double.Parse(p[1], Args.IC), 0), Args.D(a, "height", 3.5)));
            }
            if (Args.B(a, "update", false)) msg.Add(FromExcel(TableIO.Linked(_doc.Database)));
            if (Args.B(a, "writeback", false)) msg.Add(ToExcel(TableIO.Linked(_doc.Database)));
            if (Args.S(a, "export").Length > 0)
            {
                var gs = new List<Grid>();
                using (var tr = _doc.Database.TransactionManager.StartOpenCloseTransaction())
                {
                    foreach (ObjectId id in (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_doc.Database), OpenMode.ForRead)) if (tr.GetObject(id, OpenMode.ForRead) is Table t) gs.Add(TableIO.Read(t));
                    tr.Commit();
                }
                var f = Files.Free(Args.S(a, "export")); WriteNew(f, gs); msg.Add($"导出 {gs.Count} 张表到 {f}");
            }
            return string.Join("\n", msg);
        }

        string Interactive()
        {
            while (true)
            {
                var m = new MainForm { Tables = TableIO.Linked(_doc.Database), Zoom = t => { try { ViewUtil.Zoom(_doc, t.Space, t.Box[0], t.Box[1], t.Box[2], t.Box[3], 1.5); } catch { } }, Status = t => TableIO.Resolve(t.Link, DwgDir) == null ? "找不到" : "在" };
                using (var f = m.Create()) if (Ui.Show(f, "table-sync") != DialogResult.OK) return "已关闭。";
                string r;
                try
                {
                    switch (m.Action)
                    {
                        case MainForm.Do.Insert: r = InsertUi(); break;
                        case MainForm.Do.FromExcel: r = FromExcel(m.Picked); break;
                        case MainForm.Do.ToExcel: r = ToExcel(m.Picked); break;
                        case MainForm.Do.Export: r = Export(); break;
                        case MainForm.Do.Attach: r = Attach(); break;
                        case MainForm.Do.Detach: r = Detach(m.Picked); break;
                        default: return "已关闭。";
                    }
                }
                catch (Exception ex) { _kit.Log("出错 " + ex); MessageBox.Show(Explain(ex), Title); continue; }
                if (r == null) continue;
                _kit.Log(r.Replace("\n", " "));
                // 插入完直接回到图上；其它操作回到窗口，方便接着做
                if (m.Action == MainForm.Do.Insert) return r;
                MessageBox.Show(r, Title);
            }
        }

        // ---------------------------------------------------------------- 插入
        string InsertUi()
        {
            double h = 0; double.TryParse(_kit.Get("height"), System.Globalization.NumberStyles.Float, Args.IC, out h);
            var s = new SourceForm { TextHeight = h > 0 ? h : Math.Max(_doc.Database.Textsize, 0.1), Link = new Link { File = _kit.Get("file") } };
            using (var f = s.Create()) if (Ui.Show(f, "table-sync-source") != DialogResult.OK) return null;
            var p = _doc.Editor.GetPoint(new PromptPointOptions("\n点表格左上角："));
            if (p.Status != PromptStatus.OK) return null;
            _kit.Set("file", s.Link.File); _kit.Set("height", s.TextHeight); _kit.Save();
            return Insert(s.Book, s.Link, p.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem), s.TextHeight);
        }

        string Insert(XBook book, Link link, Point3d at, double h)
        {
            var sh = book.Sheet(link.Sheet) ?? throw new InvalidOperationException("Excel 里没有工作表「" + link.Sheet + "」。");
            var g = TableRules.FromSheet(sh, XlsxLite.ParseRange(link.Range), out var w);
            using (_doc.LockDocument())
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                TableIO.Create(_doc.Database, tr, (BlockTableRecord)tr.GetObject(_doc.Database.CurrentSpaceId, OpenMode.ForWrite), at, g, w, h, link);
                tr.Commit();
            }
            return $"插入了 {g.Rows} 行 {g.Cols} 列，来自 {link.Text}。";
        }

        // ---------------------------------------------------------------- 两边互相更新
        sealed class Job { public LinkedTable T; public string File; public Grid Cad, Xls; public Diff Diff; public int[] Range; public XSheet Sheet; }

        List<Job> Load(List<LinkedTable> ts, bool toExcel, List<string> notes)
        {
            var books = new Dictionary<string, XBook>(StringComparer.OrdinalIgnoreCase); var res = new List<Job>();
            using (var tr = _doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var t in ts)
                {
                    var file = TableIO.Resolve(t.Link, DwgDir);
                    if (file == null) { notes.Add($"找不到 {t.Link.File}，这张表跳过。"); continue; }
                    if (!books.TryGetValue(file, out var b)) books[file] = b = XlsxLite.Read(file);
                    var sh = b.Sheet(t.Link.Sheet) ?? (Path.GetExtension(file).ToLowerInvariant() == ".csv" ? b.Sheets[0] : null);
                    if (sh == null) { notes.Add($"{Path.GetFileName(file)} 里没有工作表「{t.Link.Sheet}」，这张表跳过。"); continue; }
                    var rg = XlsxLite.ParseRange(t.Link.Range);
                    var j = new Job { T = t, File = file, Range = rg, Sheet = sh, Cad = TableIO.Read((Table)tr.GetObject(t.Id, OpenMode.ForRead)), Xls = TableRules.FromSheet(sh, rg, out _) };
                    j.Diff = toExcel ? TableRules.Compare(j.Cad, j.Xls) : TableRules.Compare(j.Xls, j.Cad);
                    res.Add(j);
                }
                tr.Commit();
            }
            return res;
        }

        bool Confirm(string title, string head, string ok, List<Job> js, List<string> notes, bool excelAddr)
        {
            if (!_ui) return true;
            var d = new DiffForm { Title = title, Head = head, OkText = ok, Notes = notes };
            foreach (var j in js) foreach (var c in j.Diff.Changes) d.Rows.Add((j.T.Link.Text, XlsxLite.Addr((j.Range?[0] ?? 0) + c.R, (j.Range?[1] ?? 0) + c.C), c.Old, c.New));
            using (var f = d.Create()) return Ui.Show(f, "table-sync-diff") == DialogResult.OK;
        }

        string FromExcel(List<LinkedTable> ts)
        {
            var notes = new List<string>();
            var js = Load(ts, false, notes); var todo = js.Where(j => !j.Diff.Same).ToList();
            foreach (var j in todo)
            {
                var d = j.Diff;
                if (d.AddRows != 0) notes.Add($"{j.T.Link.Text}：图上的表{(d.AddRows > 0 ? "末尾加" : "末尾删")} {Math.Abs(d.AddRows)} 行。");
                if (d.AddCols != 0) notes.Add($"{j.T.Link.Text}：图上的表{(d.AddCols > 0 ? "右边加" : "右边删")} {Math.Abs(d.AddCols)} 列。");
                if (d.MergesDiffer) notes.Add($"{j.T.Link.Text}：两边的合并单元格不一样，只更新文字，合并请在图上手动改。");
            }
            if (todo.Count == 0) return (js.Count > 0 ? $"{js.Count} 张表和 Excel 一致，不用更新。" : "没有可以更新的表。") + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
            if (!Confirm("用 Excel 更新图上的表", $"{todo.Count} 张表有差别，共 {todo.Sum(j => j.Diff.Changes.Count)} 个格子要改。只改这些格子的文字，改完可以按 Ctrl+Z 撤销。", "更新图上的表", todo, notes, true)) return null;
            using (_doc.LockDocument())
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                foreach (var j in todo)
                {
                    var t = (Table)tr.GetObject(j.T.Id, OpenMode.ForWrite, false, true);
                    TableIO.Apply(t, j.Xls, j.Diff);
                    TableIO.WriteLink(tr, t, j.T.Link);
                }
                tr.Commit();
            }
            return $"更新了 {todo.Count} 张表，改了 {todo.Sum(j => j.Diff.Changes.Count)} 个格子。" + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
        }

        string ToExcel(List<LinkedTable> ts)
        {
            var notes = new List<string>();
            var js = Load(ts, true, notes);
            foreach (var j in js.Where(j => Path.GetExtension(j.File).ToLowerInvariant() == ".csv")) notes.Add($"{j.T.Link.Text}：CSV 不能写回，请用 .xlsx。");
            js = js.Where(j => Path.GetExtension(j.File).ToLowerInvariant() != ".csv").ToList();
            var todo = js.Where(j => j.Diff.Changes.Count > 0).ToList();
            foreach (var j in js)
            {
                if (j.Diff.AddRows < 0 || j.Diff.AddCols < 0) notes.Add($"{j.T.Link.Text}：Excel 里比图上多出来的行或列不动。");
                if (j.Range != null && (j.Cad.Rows > j.Xls.Rows || j.Cad.Cols > j.Xls.Cols)) notes.Add($"{j.T.Link.Text}：图上的表比记下的范围大，会写到范围外面，请看清楚下面的格子。");
            }
            // 两张表指向同一块、内容又不一样：不知道听谁的
            var clash = todo.SelectMany(j => j.Diff.Changes.Select(c => (k: j.File.ToLowerInvariant() + "|" + j.Sheet.Name + "|" + ((j.Range?[0] ?? 0) + c.R) + "," + ((j.Range?[1] ?? 0) + c.C), c.New))).GroupBy(x => x.k).Where(g => g.Select(x => x.New).Distinct().Count() > 1).ToList();
            if (clash.Count > 0) return $"有两张以上的表指向 Excel 里同一块，{clash.Count} 个格子内容不一样，不知道该写哪个。请只勾选一张再写回。";
            if (todo.Count == 0) return (js.Count > 0 ? "Excel 和图上一致，不用写回。" : "没有可以写回的表。") + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : "");
            if (!Confirm("把图上的改动写回 Excel", $"{todo.Select(j => j.File).Distinct(StringComparer.OrdinalIgnoreCase).Count()} 个 Excel 文件要改 {todo.Sum(j => j.Diff.Changes.Count)} 个格子。写之前先在同一文件夹备份原文件；公式格不改，其它格式保留。", "写回 Excel", todo, notes, true)) return null;
            int wrote = 0; var skip = new List<string>(); var baks = new List<string>();
            foreach (var g in todo.GroupBy(j => j.File, StringComparer.OrdinalIgnoreCase))
            {
                // 先确认没人占着，再备份、改副本、换回去：中间任何一步出错，原文件都还在
                using (new FileStream(g.Key, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                var bak = Files.Free(Path.Combine(Path.GetDirectoryName(g.Key), Path.GetFileNameWithoutExtension(g.Key) + ".THL备份-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(g.Key)));
                File.Copy(g.Key, bak); baks.Add(bak);
                string cur = bak, tmp = null;
                try
                {
                    foreach (var s in g.GroupBy(j => j.Sheet.Name))
                    {
                        var edits = s.SelectMany(j => j.Diff.Changes.Select(c => new XlsxLite.Edit { R = (j.Range?[0] ?? 0) + c.R, C = (j.Range?[1] ?? 0) + c.C, Text = c.New })).GroupBy(e => (e.R, e.C)).Select(e => e.First()).ToList();
                        tmp = Path.Combine(Path.GetTempPath(), "thl-" + Guid.NewGuid().ToString("N") + ".xlsx");
                        var no = XlsxLite.Patch(cur, tmp, s.Key, edits);
                        wrote += edits.Count - no.Count;
                        skip.AddRange(no.Select(x => $"{s.Key} {XlsxLite.Addr(x.edit.R, x.edit.C)}：{x.why}"));
                        if (cur != bak) File.Delete(cur);
                        cur = tmp;
                    }
                    XlsxLite.Read(cur);      // 写坏了就别换上去
                    File.Copy(cur, g.Key, true);
                }
                finally { try { if (cur != bak && File.Exists(cur)) File.Delete(cur); if (tmp != null && File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
            using (_doc.LockDocument())
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                foreach (var j in todo) TableIO.WriteLink(tr, (Table)tr.GetObject(j.T.Id, OpenMode.ForWrite, false, true), j.T.Link);
                tr.Commit();
            }
            return $"写回 {wrote} 个格子。\n原文件备份：" + string.Join("\n", baks) + (skip.Count > 0 ? $"\n\n{skip.Count} 个没改：\n" + string.Join("\n", skip.Take(10)) + (skip.Count > 10 ? "\n……" : "") : "") + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "");
        }

        // ---------------------------------------------------------------- 关联、导出
        string Attach()
        {
            var o = new PromptEntityOptions("\n点一张 CAD 表格："); o.SetRejectMessage("\n这不是 CAD 表格。"); o.AddAllowedClass(typeof(Table), true);
            var r = _doc.Editor.GetEntity(o);
            if (r.Status != PromptStatus.OK) return null;
            var s = new SourceForm { Inserting = false, Link = new Link { File = _kit.Get("file") } };
            using (var f = s.Create()) if (Ui.Show(f, "table-sync-attach") != DialogResult.OK) return null;
            using (_doc.LockDocument())
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                TableIO.WriteLink(tr, (Table)tr.GetObject(r.ObjectId, OpenMode.ForWrite, false, true), s.Link);
                tr.Commit();
            }
            return $"接上了：{s.Link.Text}。\n现在两边的内容都没动，要以哪边为准，点对应的更新按钮。";
        }

        string Detach(List<LinkedTable> ts)
        {
            using (_doc.LockDocument())
            using (var tr = _doc.Database.TransactionManager.StartTransaction())
            {
                foreach (var t in ts) TableIO.WriteLink(tr, (Table)tr.GetObject(t.Id, OpenMode.ForWrite, false, true), null);
                tr.Commit();
            }
            return $"{ts.Count} 张表不再关联 Excel，表格内容没有变。";
        }

        static void WriteNew(string file, List<Grid> gs) =>
            XlsxLite.Write(file, gs.Select((g, i) => new XlsxLite.OutSheet { Name = "表" + (i + 1), Rows = TableRules.ToRows(g), Merges = g.Merges, Header = false }).ToArray());

        string Export()
        {
            var r = _doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n选 CAD 表格（可多张），或框选一张用线和文字画的表：" });
            if (r.Status != PromptStatus.OK) return null;
            var ids = r.Value.GetObjectIds(); var gs = new List<Grid>(); int outside = 0;
            using (var tr = _doc.Database.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in ids) if (tr.GetObject(id, OpenMode.ForRead) is Table t) gs.Add(TableIO.Read(t));
                if (gs.Count == 0) { var g = TableIO.FromSelection(tr, ids, out outside); if (g != null) gs.Add(g); }
                tr.Commit();
            }
            if (gs.Count == 0) return "没认出表格。线画的表要把横线竖线和文字一起框选，而且表格不能是斜着放的。";
            string file;
            using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = Path.GetFileNameWithoutExtension(_doc.Name) + "_表格.xlsx", InitialDirectory = DwgDir })
            {
                if (d.ShowDialog() != DialogResult.OK) return null;
                file = d.FileName;
            }
            WriteNew(file, gs);
            Files.Reveal(file);
            return $"导出 {gs.Count} 张表：" + string.Join("、", gs.Select(g => $"{g.Rows}×{g.Cols}")) + $"\n{file}" + (outside > 0 ? $"\n有 {outside} 段文字在表格外面，没导出。" : "");
        }
    }
}
