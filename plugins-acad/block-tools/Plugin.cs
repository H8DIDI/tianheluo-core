// 天河落 · 图块批量处理（block-tools）：属性和 Excel 互导、统计数量、批量替换、改名、改基点。
// 参数（THLRUN block-tools?k=v;...）：export=<xlsx>（全部有属性的图块）；import=<xlsx>（用 Excel 更新，不再询问）；count=<xlsx>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Blocks
{
    public class Plugin
    {
        const string Title = "天河落 · 图块批量处理";
        readonly Kit _kit = new Kit("block-tools");
        Document _doc; Database _db; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "图块批量处理：请先打开图纸。";
            _doc = doc; _db = doc.Database; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "图块批量处理：无界面运行时需要参数。";
            try { return "图块批量处理：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show(ex is IOException ? "文件用不了，可能正被 Excel 打开着：" + ex.Message : "没做完，图没有改动：" + ex.Message, Title);
                return "图块批量处理出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var msg = new List<string>();
            if (Args.S(a, "export").Length > 0) { var l = Read(null, false).Where(i => i.Keys.Count > 0).ToList(); if (l.Count > 0) XlsxLite.Write(Files.Free(Args.S(a, "export")), BlockRules.ToSheets(l)); msg.Add($"导出 {l.Count} 个图块。"); }
            if (Args.S(a, "count").Length > 0) { var t = BlockRules.Count(Read(null, false), new BlockRules.CountOptions()); XlsxLite.Write(Files.Free(Args.S(a, "count")), CountSheet(t)); msg.Add($"统计了 {t.Count - 2} 种图块。"); }
            if (Args.S(a, "import").Length > 0) msg.Add(Import(Args.S(a, "import"), Read(null, false)));
            return string.Join("\n", msg);
        }

        List<Ins> Read(ICollection<ObjectId> only, bool nested)
        {
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction()) { var l = BlockIO.Read(_db, tr, only, nested); tr.Commit(); return l; }
        }

        T Write<T>(Func<Transaction, T> act)
        {
            using (_doc.LockDocument())
            using (new WorkingDbScope(_db))
            using (var tr = _db.TransactionManager.StartTransaction()) { var r = act(tr); tr.Commit(); return r; }
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }
        string Dir => Path.IsPathRooted(_doc.Name) ? Path.GetDirectoryName(_doc.Name) : "";
        string Stem => Path.GetFileNameWithoutExtension(_doc.Name);

        string Interactive()
        {
            HashSet<ObjectId> only = null; List<string> off = new List<string>(); var last = "已关闭。";
            var form = new BlockForm { ByLayer = _kit.Get("layer") == "1", ByState = _kit.Get("state") == "1", Nested = _kit.Get("nested") == "1", TextHeight = double.TryParse(_kit.Get("height"), System.Globalization.NumberStyles.Float, Args.IC, out var h0) && h0 > 0 ? h0 : Math.Max(_db.Textsize, 0.1) };
            while (true)
            {
                var all = Read(only, false);
                form.Selected = only != null;
                form.Blocks = all.GroupBy(i => i.Name).OrderBy(g => g.Key, StringComparer.CurrentCulture).Select(g => new BlockRow { Name = g.Key, Count = g.Count(), Keys = string.Join("、", g.SelectMany(i => i.Keys).Distinct()), On = !off.Contains(g.Key) }).ToList();
                form.Tags = all.SelectMany(i => i.Keys).Distinct().OrderBy(s => s, StringComparer.CurrentCulture).ToList();
                form.AllNames = Names();
                using (var f = form.Create()) if (Ui.Show(f, "block-tools") != DialogResult.OK) return last;
                off = form.Blocks.Where(b => !b.On).Select(b => b.Name).ToList();
                foreach (var (k, v) in new (string, object)[] { ("layer", form.ByLayer ? 1 : 0), ("state", form.ByState ? 1 : 0), ("nested", form.Nested ? 1 : 0), ("height", form.TextHeight) }) _kit.Set(k, v);
                _kit.Save();
                var pick = new HashSet<string>(form.Picked); var ins = all.Where(i => pick.Contains(i.Name)).ToList(); string r = null;
                switch (form.Action)
                {
                    case BlockForm.Do.Pick:
                        var s = _doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n选图块（可以框选一大片）：" }, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, "INSERT") }));
                        if (s.Status == PromptStatus.OK) { only = new HashSet<ObjectId>(s.Value.GetObjectIds()); off.Clear(); }
                        continue;
                    case BlockForm.Do.All: only = null; off.Clear(); continue;
                    case BlockForm.Do.Export:
                        ins = ins.Where(i => i.Keys.Count > 0).ToList();
                        r = ins.Count == 0 ? Say("勾选的图块都没有属性，也没有动态参数。") : SaveXlsx.Ask(Stem + "_图块属性", Dir, BlockRules.ToSheets(ins)); break;
                    case BlockForm.Do.Import:
                        using (var d = new OpenFileDialog { Filter = "Excel 表格|*.xlsx;*.xlsm", InitialDirectory = Dir }) if (d.ShowDialog() == DialogResult.OK) try { r = Import(d.FileName, Read(null, false)); } catch (FormatException ex) { Say(ex.Message); }
                        break;
                    case BlockForm.Do.CountDraw: case BlockForm.Do.CountExcel: r = CountUi(form, only, pick); if (r != null && form.Action == BlockForm.Do.CountDraw) return r; break;
                    case BlockForm.Do.Replace: r = Replace(form, ins); break;
                    case BlockForm.Do.Rename: r = Rename(form); break;
                    case BlockForm.Do.Base: r = Base(form); break;
                    default: return last;
                }
                if (r != null) { last = r; _kit.Log(r.Replace("\n", " ")); }
            }
        }

        List<string> Names()
        {
            var l = new List<string>();
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (!b.IsLayout && !b.IsAnonymous && !b.IsFromExternalReference && !b.IsDependent) l.Add(b.Name); }
                tr.Commit();
            }
            l.Sort(StringComparer.CurrentCulture); return l;
        }

        void Zoom(Ins i)
        {
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                try { var x = ((Entity)tr.GetObject((ObjectId)i.Ref, OpenMode.ForRead)).GeometricExtents; ViewUtil.Zoom(_doc, i.Space, x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y, 4); } catch { }
                tr.Commit();
            }
        }

        string Import(string file, List<Ins> cur)
        {
            var notes = new List<string>(); var ch = BlockRules.Diff(XlsxLite.Read(file), cur, notes);
            ch.RemoveAll(c => { if (!c.Old.StartsWith("（字段）", StringComparison.Ordinal)) return false; return true; });
            if (ch.Count == 0) return Say("Excel 和图上一致，不用改。" + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""));
            if (_ui)
            {
                var p = new PickList { Title = "用 Excel 更新图块属性", Head = $"有 {ch.Count} 处不一样，涉及 {ch.Select(c => c.Ins).Distinct().Count()} 个图块。双击在图上看位置；改完可以按 Ctrl+Z 撤销。", Columns = new[] { ("图块", 180), ("属性", 130), ("原来", 230), ("改成", 230) }, Notes = notes, Zoom = r => Zoom(((Change)r.Tag).Ins) };
                p.Buttons.Add(("更新勾选的", true)); p.Rows.AddRange(ch.Select(c => new PickRow { Tag = c, Cells = new[] { c.Ins.Name, c.Key, c.Old, c.New } }));
                using (var w = p.Create()) if (Ui.Show(w, "block-diff") != DialogResult.OK) return null;
                ch = p.Picked.Select(r => (Change)r.Tag).ToList();
            }
            var bad = new List<string>();
            Write(tr =>
            {
                foreach (var g in ch.GroupBy(c => c.Ins))
                {
                    var b = (BlockReference)tr.GetObject((ObjectId)g.Key.Ref, OpenMode.ForWrite, false, true);
                    // 先改动态参数再写属性：改参数会让属性重新排位置
                    foreach (var c in g.OrderBy(c => c.Key.StartsWith(BlockRules.Param, StringComparison.Ordinal) ? 0 : 1)) { var why = BlockIO.Apply(_db, tr, b, c.Key, c.New); if (why != null) bad.Add($"{c.Ins.Name} 的「{c.Key}」：{why}"); }
                    b.RecordGraphicsModified(true);
                }
                return 0;
            });
            return Say($"更新了 {ch.Count - bad.Count} 处。" + (bad.Count > 0 ? $"\n\n{bad.Count} 处没改：\n" + string.Join("\n", bad.Take(12)) : ""));
        }

        static XlsxLite.OutSheet CountSheet(List<string[]> t) => new XlsxLite.OutSheet { Name = "图块数量", Rows = t.Select((r, i) => r.Select((c, k) => i > 0 && k == r.Length - 1 ? (object)int.Parse(c, Args.IC) : c).ToList()).ToList() };

        string CountUi(BlockForm f, ICollection<ObjectId> only, HashSet<string> pick)
        {
            // 套在里面的图块外面看不到名字，勾了「套着的也算上」就把它们全部算进来
            var top = new HashSet<string>(f.Blocks.Select(b => b.Name));
            var l = Read(only, f.Nested).Where(i => pick.Contains(i.Name) || f.Nested && !top.Contains(i.Name)).ToList();
            var t = BlockRules.Count(l, new BlockRules.CountOptions { ByLayer = f.ByLayer, ByState = f.ByState, ByKey = f.ByKey });
            if (f.Action == BlockForm.Do.CountExcel) return SaveXlsx.Ask(Stem + "_图块数量", Dir, CountSheet(t));
            var p = _doc.Editor.GetPoint($"\n点表格左上角（{t.Count} 行）："); if (p.Status != PromptStatus.OK) return null;
            var at = p.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem);
            Write(tr => Draw.Table(_db, tr, (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForWrite), at, t, f.TextHeight));
            return $"{l.Count} 个图块，画成了 {t.Count} 行的表格。";
        }

        string Replace(BlockForm f, List<Ins> ins)
        {
            ins = ins.Where(i => i.Name != f.To).ToList();
            var ask = $"把 {ins.Count} 个图块换成「{f.To}」：\n" + string.Join("\n", ins.GroupBy(i => i.Name).Take(12).Select(g => $"  {g.Key}　{g.Count()} 个")) + "\n\n新图块里没有的属性，内容会丢掉。换完可以按 Ctrl+Z 撤销。";
            if (MessageBox.Show(ask, Title, MessageBoxButtons.OKCancel) != DialogResult.OK) return null;
            int arr = 0;
            Write(tr =>
            {
                var def = ((BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead))[f.To];
                foreach (var i in ins)
                {
                    var b = (BlockReference)tr.GetObject((ObjectId)i.Ref, OpenMode.ForWrite, false, true);
                    if (b is MInsertBlock) { arr++; continue; }        // 阵列插入的图块，换掉会丢阵列
                    BlockIO.Replace(_db, tr, b, def, f.KeepScale);
                }
                return 0;
            });
            return Say($"换了 {ins.Count - arr} 个图块。套在别的图块里面的没有换。" + (arr > 0 ? $"有 {arr} 个是阵列插入的，没动。" : ""));
        }

        string Rename(BlockForm f)
        {
            var l = BlockRules.Rename(f.Picked, f.AllNames, f.Find, f.With, f.Prefix, f.Suffix);
            if (l.Count == 0) return Say("勾选的图块名字都不用改。");
            var p = new PickList { Title = "图块改名", Head = "确认后改名。图上的图块不会动，改完可以按 Ctrl+Z 撤销。", Columns = new[] { ("原来", 280), ("改成", 280), ("说明", 220) }, Width = 860, Height = 420 };
            p.Buttons.Add(("改名", true)); p.Rows.AddRange(l.Select(x => new PickRow { Tag = x, On = x.why == null, Cells = new[] { x.old, x.now, x.why ?? "" }, Color = x.why == null ? (System.Drawing.Color?)null : System.Drawing.Color.Firebrick }));
            using (var w = p.Create()) if (Ui.Show(w, "block-rename") != DialogResult.OK) return null;
            var todo = p.Picked.Select(r => ((string old, string now, string why))r.Tag).Where(x => x.why == null).ToList();
            Write(tr =>
            {
                var bt = (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead); var ids = todo.Select(x => bt[x.old]).ToList();
                // 先全部换成临时名字：A 改成 B、B 改成 C 时不会撞名
                for (int i = 0; i < ids.Count; i++) ((BlockTableRecord)tr.GetObject(ids[i], OpenMode.ForWrite)).Name = "THL-TMP-" + Guid.NewGuid().ToString("N");
                for (int i = 0; i < ids.Count; i++) ((BlockTableRecord)tr.GetObject(ids[i], OpenMode.ForWrite)).Name = todo[i].now;
                return 0;
            });
            return Say($"改了 {todo.Count} 个图块的名字。");
        }

        string Base(BlockForm f)
        {
            var o = new PromptEntityOptions("\n点一个要改基点的图块："); o.SetRejectMessage("\n这不是图块。"); o.AddAllowedClass(typeof(BlockReference), false);
            var e = _doc.Editor.GetEntity(o); if (e.Status != PromptStatus.OK) return null;
            ObjectId def; Matrix3d inv; string name; Point3d old;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                var b = (BlockReference)tr.GetObject(e.ObjectId, OpenMode.ForRead); var d = BlockIO.Def(tr, b);
                if (b.IsDynamicBlock || d.IsAnonymous || d.IsFromExternalReference || d.IsDependent) return Say("动态图块、外部参照和没有名字的图块不能在这里改基点。");
                def = d.ObjectId; name = d.Name; inv = b.BlockTransform.Inverse(); old = b.Position; tr.Commit();
            }
            var ucs = _doc.Editor.CurrentUserCoordinateSystem;
            var p = _doc.Editor.GetPoint(new PromptPointOptions("\n点新的基点：") { UseBasePoint = true, BasePoint = old.TransformBy(ucs.Inverse()) }); if (p.Status != PromptStatus.OK) return null;
            var n = Write(tr => BlockIO.Rebase(tr, def, p.Value.TransformBy(ucs).TransformBy(inv), f.KeepLook));
            try { _doc.Editor.Regen(); } catch { }
            return Say($"「{name}」的基点改好了，图上 {n} 个" + (f.KeepLook ? "看起来都没动。" : "都跟着挪了位置。") + "可以按 Ctrl+Z 撤销。");
        }
    }
}
