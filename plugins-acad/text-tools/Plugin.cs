// 天河落 · 文字批量处理（text-tools）：多组查找替换（可跨文件）、改内容、对齐合并、统一样式、找手改的尺寸。
// 参数（THLRUN text-tools?k=v;...）：rules=<对照表.xlsx> [mode=plain|wild|regex] [case=1] [files=a.dwg|b.dwg] [out=文件夹] [inplace=1]；不写 files 就改当前图
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Texts
{
    public class Plugin
    {
        const string Title = "天河落 · 文字批量处理";
        readonly Kit _kit = new Kit("text-tools");
        Document _doc; Database _db; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "文字批量处理：请先打开图纸。";
            _doc = doc; _db = doc.Database; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "文字批量处理：无界面运行时需要参数 rules=<对照表>。";
            try { return "文字批量处理：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完，当前图没有改动：" + ex.Message, Title);
                return "文字批量处理出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var m = Args.S(a, "mode", "plain");
            var f = new TextForm { Rules = TextRules.FromSheet(XlsxLite.Read(Args.S(a, "rules")).Sheets[0]), Mode = m == "regex" ? FindMode.Regex : m == "wild" ? FindMode.Wildcard : FindMode.Plain, MatchCase = Args.B(a, "case", false), InPlace = Args.B(a, "inplace", false), Files = Args.S(a, "files").Split('|').Where(s => s.Length > 0).ToList() };
            f.Scope = f.Files.Count > 0 ? 2 : 0;
            return f.Scope == 2 ? ReplaceFiles(f, Args.S(a, "out")) : ReplaceHere(f);
        }

        // ---------------------------------------------------------------- 窗口
        TextForm Load()
        {
            var ic = Args.IC; double D(string k, double d) => double.TryParse(_kit.Get(k), System.Globalization.NumberStyles.Float, ic, out var v) ? v : d; bool B(string k) => _kit.Get(k) == "1";
            var f = new TextForm { Tab = (int)D("tab", 0), Mode = (FindMode)(int)D("mode", 0), MatchCase = B("case"), Whole = B("whole"), KindBits = (int)D("kinds", 63), Scope = (int)D("scope", 0), InPlace = B("inplace"), AlignMode = (int)D("align", 0), Spacing = D("spacing", 1.8), Flow = B("flow"), KeepOld = B("keep") };
            var p = _kit.Get("rules").Split('\u0001'); for (int i = 0; i + 1 < p.Length; i += 2) f.Rules.Add(new Rule { Find = p[i], To = p[i + 1] });
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (TextStyleTable)tr.GetObject(_db.TextStyleTableId, OpenMode.ForRead)) { var s = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForRead); if (!s.IsShapeFile && !s.IsDependent) f.Styles.Add(s.Name); }
                tr.Commit();
            }
            return f;
        }

        void Save(TextForm f)
        {
            foreach (var (k, v) in new (string, object)[] { ("tab", f.Tab), ("mode", (int)f.Mode), ("case", f.MatchCase ? 1 : 0), ("whole", f.Whole ? 1 : 0), ("kinds", f.KindBits), ("scope", f.Scope), ("inplace", f.InPlace ? 1 : 0), ("align", f.AlignMode), ("spacing", f.Spacing), ("flow", f.Flow ? 1 : 0), ("keep", f.KeepOld ? 1 : 0),
                ("rules", string.Join("\u0001", f.Rules.Take(200).SelectMany(r => new[] { r.Find, r.To }))) }) _kit.Set(k, v);
            _kit.Save();
        }

        string Interactive()
        {
            var form = Load();
            using (var f = form.Create()) if (Ui.Show(f, "text-tools") != DialogResult.OK) return "已关闭。";
            Save(form);
            string r;
            switch (form.Action)
            {
                case TextForm.Do.Replace: r = form.Scope == 2 ? ReplaceFiles(form, null) : ReplaceHere(form); break;
                case TextForm.Do.Edit: r = EditSel(form); break;
                case TextForm.Do.Merge: r = Merge(form); break;
                case TextForm.Do.Split: r = Split(form); break;
                case TextForm.Do.Align: r = Align(form); break;
                case TextForm.Do.Style: r = Style(form); break;
                case TextForm.Do.Dims: r = Dims(); break;
                default: return "已关闭。";
            }
            _kit.Log(r.Replace("\n", " "));
            return r;
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }

        ObjectId[] Pick(string msg, string dxf = null)
        {
            var o = new PromptSelectionOptions { MessageForAdding = "\n" + msg };
            var r = dxf == null ? _doc.Editor.GetSelection(o) : _doc.Editor.GetSelection(o, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, dxf) }));
            return r.Status == PromptStatus.OK ? r.Value.GetObjectIds() : null;
        }

        T Write<T>(Func<Transaction, T> act)
        {
            using (_doc.LockDocument())
            using (var tr = _db.TransactionManager.StartTransaction()) { var r = act(tr); tr.Commit(); return r; }
        }

        void Zoom(Target t) { if (t?.Box != null) ViewUtil.Zoom(_doc, t.Space, t.Box[0], t.Box[1], t.Box[2], t.Box[3], 8); }

        // ---------------------------------------------------------------- ① 替换
        static List<Target> Find(Database db, TextForm f, ICollection<ObjectId> only, out int fields)
        {
            var rep = new Replacer(f.Rules, f.Mode, f.MatchCase, f.Whole);
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var l = TextIO.Collect(db, tr, (Kinds)f.KindBits, only, out fields);
                foreach (var t in l) { var n = t.MText ? rep.MText(t.Raw) : rep.Plain(t.Raw); if (n != t.Raw) t.New = n; }
                tr.Commit();
                return l.Where(t => t.New != null).ToList();
            }
        }

        static string Where(Target t) => t.Space == "" ? "模型" : t.Space == "块" ? "图块里" : t.Space;

        string ReplaceHere(TextForm f)
        {
            ObjectId[] only = null;
            if (f.Scope == 1 && (only = Pick("选要替换的文字、图块、尺寸、表格、引线：")) == null) return "已取消。";
            var hits = Find(_db, f, only, out var nf);
            return Apply(hits, nf, "查找替换");
        }

        /// <summary>当前图：列出原来和改成，确认后写。</summary>
        string Apply(List<Target> hits, int fields, string title)
        {
            var note = fields > 0 ? $"有 {fields} 处文字带字段或公式，会自动更新，没有列进来。" : "";
            if (hits.Count == 0) return Say("没有要改的文字。" + note);
            if (_ui)
            {
                var p = new PickList { Title = title, Head = $"找到 {hits.Count} 处。双击在图上看位置，点最左边一列取消勾选。改完可以按 Ctrl+Z 撤销。", Columns = new[] { ("位置", 80), ("类型", 110), ("原来", 300), ("改成", 300) }, Zoom = r => Zoom((Target)r.Tag) };
                if (note.Length > 0) p.Notes.Add(note);
                if (hits.Any(h => h.Space == "块")) p.Notes.Add("「图块里」的文字改了以后，用到这个图块的地方都会变。");
                p.Buttons.Add(("改掉勾选的", true));
                p.Rows.AddRange(hits.Select(t => new PickRow { Tag = t, Cells = new[] { Where(t), t.Kind, t.Shown(t.Raw), t.Shown(t.New) } }));
                using (var w = p.Create()) if (Ui.Show(w, "text-diff") != DialogResult.OK) return "已取消。";
                hits = p.Picked.Select(r => (Target)r.Tag).ToList();
            }
            Write(tr => { TextIO.Write(_db, tr, hits); return 0; });
            try { _doc.Editor.Regen(); } catch { }
            return Say($"改了 {hits.Count} 处文字。");
        }

        sealed class FileHits { public string File; public List<Target> Hits; }

        string ReplaceFiles(TextForm f, string outDir)
        {
            var all = new List<FileHits>(); var notes = new List<string>(); int nf = 0;
            using (new Busy(_doc))
                foreach (var file in f.Files)
                {
                    try { using (var s = new SideDb(file, true)) { all.Add(new FileHits { File = file, Hits = Find(s.Db, f, null, out var n) }); nf += n; } }
                    catch (Exception ex) { notes.Add($"{Path.GetFileName(file)} 打不开：{ex.Message}"); }
                }
            var todo = all.Where(x => x.Hits.Count > 0).ToList(); int total = todo.Sum(x => x.Hits.Count);
            if (total == 0) return Say($"{all.Count} 张图里没有要改的文字。" + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""));
            if (nf > 0) notes.Add($"有 {nf} 处文字带字段或公式，会自动更新，没有列进来。");
            var rows = todo.SelectMany(x => x.Hits.Select((t, i) => new PickRow { Tag = (x, i), Cells = new[] { Path.GetFileName(x.File), Where(t), t.Kind, t.Shown(t.Raw), t.Shown(t.New) } })).ToList();
            var bo = new BatchOut(todo.Select(x => x.File), "替换文字", f.InPlace, outDir);
            if (_ui)
            {
                var p = new PickList { Title = "查找替换", Head = $"{todo.Count} 张图里找到 {total} 处。" + (f.InPlace ? "确认后先备份原图，再改原图。备份在：" : "确认后把改好的图存到新文件夹，原图不动：") + bo.OutDir, Columns = new[] { ("图纸", 170), ("位置", 70), ("类型", 90), ("原来", 230), ("改成", 230) }, Rows = rows, Notes = notes };
                p.Buttons.Add(("只导出清单", false)); p.Buttons.Add((f.InPlace ? "备份并改原图" : "改好另存", true));
                using (var w = p.Create()) if (Ui.Show(w, "text-files") != DialogResult.OK) return "已取消。";
                if (p.Clicked == 0) return Export("替换清单", new[] { "图纸", "位置", "类型", "原来", "改成" }, rows.Select(r => r.Cells));
            }
            int done = 0, cnt = 0; notes.Clear();
            using (new Busy(_doc))
                foreach (var g in rows.Where(r => r.On).Select(r => ((FileHits, int))r.Tag).GroupBy(t => t.Item1))
                {
                    var name = Path.GetFileName(g.Key.File); var busy = bo.Busy(g.Key.File);
                    if (busy != null) { notes.Add($"{name}：{busy}，没改。"); continue; }
                    try
                    {
                        using (var s = new SideDb(g.Key.File, true))
                        {
                            // 预览时的对象编号只在那次打开里有效，重新找一遍；对不上说明文件刚被别人改过
                            var hits = Find(s.Db, f, null, out _);
                            if (hits.Count != g.Key.Hits.Count || hits.Where((h, i) => h.Raw != g.Key.Hits[i].Raw).Any()) { notes.Add($"{name}：刚刚被改过，没动，请重新查找。"); continue; }
                            using (var tr = s.Db.TransactionManager.StartTransaction()) { TextIO.Write(s.Db, tr, g.Select(x => hits[x.Item2])); tr.Commit(); }
                            bo.Save(s.Db, g.Key.File);
                        }
                        done++; cnt += g.Count();
                    }
                    catch (Exception ex) { _kit.Log(name + " " + ex); notes.Add($"{name}：没改成，{ex.Message}"); }
                }
            if (_ui && done > 0 && !f.InPlace) try { System.Diagnostics.Process.Start("explorer.exe", "\"" + bo.OutDir + "\""); } catch { }
            return Say($"改了 {done} 张图，{cnt} 处文字。\n{(f.InPlace ? "原图备份" : "改好的图")}在：{bo.OutDir}" + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes.Take(15)) : ""));
        }

        string Export(string name, string[] head, IEnumerable<string[]> rows)
        {
            using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = name + ".xlsx" })
            {
                if (d.ShowDialog() != DialogResult.OK) return "已取消。";
                XlsxLite.Write(d.FileName, new XlsxLite.OutSheet { Name = name, Rows = new[] { head.Cast<object>().ToList() }.Concat(rows.Select(r => r.Cast<object>().ToList())).ToList() });
                Files.Reveal(d.FileName);
                return "清单存到 " + d.FileName;
            }
        }

        // ---------------------------------------------------------------- ② 改内容
        string EditSel(TextForm f)
        {
            var ids = Pick("选要改的文字、图块属性、引线、表格："); if (ids == null) return "已取消。";
            List<Target> l; int nf;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction()) { l = TextIO.Collect(_db, tr, Kinds.All, ids, out nf); tr.Commit(); }
            foreach (var t in l) { var n = t.MText ? MCode.Map(t.Raw, s => TextRules.Edit(s, f.Edit)) : TextRules.Edit(t.Raw, f.Edit); if (n != t.Raw) t.New = n; }
            return Apply(l.Where(t => t.New != null).ToList(), nf, "批量改内容");
        }

        // ---------------------------------------------------------------- ③ 排版
        static double RotOf(Entity e) => e is DBText t ? t.Rotation : e is MText m ? m.Rotation : 0;

        /// <summary>选中的单行和多行文字，按第一段文字的方向取外框；方向不同的跳过。</summary>
        List<TBox> Boxes(Transaction tr, ObjectId[] ids, out double rot, out int skipped)
        {
            var es = ids.Select(i => tr.GetObject(i, OpenMode.ForRead) as Entity).Where(e => e is DBText && !(e is AttributeDefinition) || e is MText).ToList();
            skipped = 0; rot = 0; var res = new List<TBox>(); if (es.Count == 0) return res;
            // 出现最多的方向为准
            double r0 = es.GroupBy(e => Math.Round(RotOf(e), 3)).OrderByDescending(g => g.Count()).First().Key; rot = r0;
            using (new WorkingDbScope(_db))
                foreach (var e in es)
                {
                    if (Math.Abs(Math.Sin((RotOf(e) - r0) / 2)) > 0.002) { skipped++; continue; }
                    try { res.Add(TextIO.Box(e, r0)); } catch { skipped++; }
                }
            return res;
        }

        static string Skip(int n) => n > 0 ? $"有 {n} 段文字方向不一样或是空的，没动。" : "";

        string Align(TextForm f)
        {
            var ids = Pick("选要对齐的文字：", "TEXT,MTEXT"); if (ids == null) return "已取消。";
            return Write(tr =>
            {
                var bs = Boxes(tr, ids, out var rot, out var sk); if (bs.Count < 2) return Say("至少要选两段方向一样的文字。");
                foreach (var (t, dx, dy) in TextRules.Align(bs, f.AlignMode, f.Spacing))
                    if (Math.Abs(dx) + Math.Abs(dy) > 1e-9) ((Entity)tr.GetObject((ObjectId)t.Ref, OpenMode.ForWrite, false, true)).TransformBy(Matrix3d.Displacement(new Vector3d(dx, dy, 0).RotateBy(rot, Vector3d.ZAxis)));
                return $"对齐了 {bs.Count} 段文字。" + Skip(sk);
            });
        }

        string Merge(TextForm f)
        {
            var ids = Pick("选要合并的文字：", "TEXT,MTEXT"); if (ids == null) return "已取消。";
            return Write(tr =>
            {
                var bs = Boxes(tr, ids, out var rot, out var sk); if (bs.Count < 2) return Say("至少要选两段方向一样的文字。");
                var rows = TextRules.Rows(bs); var first = (Entity)tr.GetObject((ObjectId)rows[0][0].Ref, OpenMode.ForRead); var h = rows[0][0].H;
                double left = bs.Min(b => b.X), top = bs.Max(b => b.Y + b.H), w = bs.Max(b => b.X + b.W) - left;
                var m = new MText();
                m.SetDatabaseDefaults(_db); m.SetPropertiesFrom(first);
                m.TextStyleId = first is DBText d ? d.TextStyleId : ((MText)first).TextStyleId; m.TextHeight = h; m.Rotation = rot; m.Attachment = AttachmentPoint.TopLeft;
                m.Location = new Point3d(left, top, 0).RotateBy(rot, Vector3d.ZAxis, Point3d.Origin); m.Width = f.Flow ? w + h * 0.5 : 0;
                m.Contents = MCode.Esc(TextRules.Join(rows, f.Flow));
                Draw.Add((BlockTableRecord)tr.GetObject(first.OwnerId, OpenMode.ForWrite), tr, m);
                if (!f.KeepOld) foreach (var b in bs) tr.GetObject((ObjectId)b.Ref, OpenMode.ForWrite, false, true).Erase();
                return $"{bs.Count} 段文字合并成一个多行文字。" + Skip(sk);
            });
        }

        string Split(TextForm f)
        {
            var ids = Pick("选要拆开的多行文字：", "MTEXT"); if (ids == null) return "已取消。";
            return Write(tr =>
            {
                int made = 0, src = 0;
                foreach (var id in ids)
                {
                    var m = (MText)tr.GetObject(id, OpenMode.ForWrite, false, true); var sp = (BlockTableRecord)tr.GetObject(m.OwnerId, OpenMode.ForWrite);
                    using (var parts = new DBObjectCollection())
                    {
                        m.Explode(parts); if (parts.Count == 0) continue;
                        foreach (DBObject o in parts) if (o is Entity e) { Draw.Add(sp, tr, e); made++; } else o.Dispose();
                    }
                    src++; if (!f.KeepOld) m.Erase();
                }
                return $"{src} 个多行文字拆成了 {made} 段单行文字。";
            });
        }

        string Style(TextForm f)
        {
            var ids = Pick("选要统一的文字（可以框选一大片）："); if (ids == null) return "已取消。";
            int n = 0, sk = 0;
            Write(tr =>
            {
                var st = ObjectId.Null; if (f.Style.Length > 0) st = ((TextStyleTable)tr.GetObject(_db.TextStyleTableId, OpenMode.ForRead))[f.Style];
                using (new WorkingDbScope(_db))
                    foreach (var id in ids.ToList())
                    {
                        var e = tr.GetObject(id, OpenMode.ForRead);
                        IEnumerable<ObjectId> each = e is BlockReference b ? b.AttributeCollection.Cast<ObjectId>() : e is DBText || e is MText ? new[] { id } : null;
                        if (each == null) { sk++; continue; }
                        foreach (var i in each)
                        {
                            var x = tr.GetObject(i, OpenMode.ForWrite, false, true);
                            if (x is DBText t)
                            {
                                if (!st.IsNull) t.TextStyleId = st; if (f.Height > 0) t.Height = f.Height; if (f.WidthFactor > 0) t.WidthFactor = f.WidthFactor; TextIO.Fix(_db, t); n++;
                            }
                            else if (x is MText m)
                            {
                                if (f.ClearFormat && !m.HasFields) m.Contents = MCode.Esc(MCode.Plain(m.Contents));
                                if (!st.IsNull) m.TextStyleId = st; if (f.Height > 0) m.TextHeight = f.Height;
                                if (f.Mask == 1) { m.BackgroundFill = true; m.UseBackgroundColor = true; m.BackgroundScaleFactor = 1.2; } else if (f.Mask == 2) m.BackgroundFill = false;
                                n++;
                            }
                        }
                    }
                return 0;
            });
            return $"统一了 {n} 段文字。" + (sk > 0 ? $"跳过 {sk} 个不是文字的对象。" : "") + (f.WidthFactor > 0 ? "多行文字的宽度比例要在文字样式里改。" : "");
        }

        // ---------------------------------------------------------------- ④ 手改过的尺寸
        string Dims()
        {
            var l = new List<(Target t, double real, double? gap)>();
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var t in TextIO.Collect(_db, tr, Kinds.Dim, null, out _))
                {
                    if (!TextRules.Overridden(t.Raw)) continue;
                    var d = (Dimension)tr.GetObject(t.Id, OpenMode.ForRead); bool ang = d is LineAngularDimension2 || d is Point3AngularDimension;
                    var v = ang ? d.Measurement * 180 / Math.PI : d.Measurement * (d.Dimlfac > 0 ? d.Dimlfac : d.Dimlfac < 0 && t.Space != "" ? -d.Dimlfac : 1);
                    l.Add((t, v, TextRules.Gap(t.Raw, v)));
                }
                tr.Commit();
            }
            if (l.Count == 0) return Say("没有找到手改过的尺寸。");
            var p = new PickList { Title = "手改过的尺寸", Head = $"找到 {l.Count} 个。红色的手写数字和实际相差超过 1%。双击在图上看位置；恢复后可以按 Ctrl+Z 撤销。", Columns = new[] { ("位置", 100), ("手写的", 260), ("实际", 130), ("相差", 130) }, Zoom = r => Zoom((Target)r.Tag) };
            p.Buttons.Add(("导出 Excel", false)); p.Buttons.Add(("恢复勾选的", true));
            foreach (var (t, v, g) in l.OrderByDescending(x => Math.Abs(x.gap ?? 0)))
                p.Rows.Add(new PickRow { Tag = t, On = false, Color = g.HasValue && Math.Abs(g.Value) > Math.Abs(v) * 0.01 ? System.Drawing.Color.FromArgb(185, 28, 28) : (System.Drawing.Color?)null, Cells = new[] { Where(t), t.Shown(t.Raw), Args.F(v), g.HasValue ? Args.F(g.Value) : "没有数字" } });
            using (var w = p.Create()) if (Ui.Show(w, "text-dims") != DialogResult.OK) return "已关闭。";
            if (p.Clicked == 0) return Export("手改过的尺寸", new[] { "位置", "手写的", "实际", "相差" }, p.Rows.Select(r => r.Cells));
            var ts = p.Picked.Select(r => (Target)r.Tag).ToList(); foreach (var t in ts) t.New = "";
            Write(tr => { TextIO.Write(_db, tr, ts); return 0; });
            return Say($"{ts.Count} 个尺寸恢复成实际数值。");
        }
    }
}
