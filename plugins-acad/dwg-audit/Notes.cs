// 天河落 · 规范审图：手动批注。云线和文字带扩展数据 THL_NOTE，只动自己画的；审图自动画的云线（THL_AUDIT）是另一套，互不影响。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Audit
{
    sealed class NoteAt { public Note N; public string File = "", Space = ""; public List<ObjectId> Ids = new List<ObjectId>(); public ObjectId TextId; public double[] Box; }

    sealed class Notes
    {
        public const string App = "THL_NOTE", LayerName = "THL-批注"; const string Title = "天河落 · 手动批注";
        readonly Document _doc; readonly Database _db; readonly Kit _kit = new Kit("dwg-audit-notes");
        public Notes(Document doc) { _doc = doc; _db = doc.Database; }
        static short ColorOf(string state) => (short)(state == "已改" ? 3 : state == "不改" ? 8 : 1);

        /// <summary>读一张图里的全部批注。文字被删掉、只剩云线的不算。</summary>
        public static List<NoteAt> Read(Database db, string file = "")
        {
            var by = new Dictionary<string, NoteAt>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (!b.IsLayout) continue; var lo = (Layout)tr.GetObject(b.LayoutId, OpenMode.ForRead); var sp = lo.ModelType ? "" : lo.LayoutName;
                    foreach (ObjectId id in b)
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue; var tag = Draw.TagOf(e, App); if (tag == null) continue;
                        // 复制出来的批注带着同样的标记：不同空间分开算
                        var key = sp + "/" + tag.Split('|')[0]; if (!by.TryGetValue(key, out var a)) by[key] = a = new NoteAt { File = file, Space = sp }; a.Ids.Add(id);
                        if (e is MText m) { a.N = Note.Parse(tag, m.Text); a.TextId = id; }
                        try { var x = e.GeometricExtents; a.Box = a.Box == null ? new[] { x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y } : new[] { Math.Min(a.Box[0], x.MinPoint.X), Math.Min(a.Box[1], x.MinPoint.Y), Math.Max(a.Box[2], x.MaxPoint.X), Math.Max(a.Box[3], x.MaxPoint.Y) }; } catch { }
                    }
                }
                tr.Commit();
            }
            return by.Values.Where(a => a.N != null).OrderBy(a => a.N.No).ToList();
        }

        public string Run()
        {
            var made = 0; var o = new NoteForm { Major = _kit.Get("major"), By = _kit.Get("by"), LibFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "AutoCAD", "审图常用意见.txt") }; if (double.TryParse(_kit.Get("h"), System.Globalization.NumberStyles.Float, Args.IC, out var h)) o.H = h;
            while (true)
            {
                var all = Locked(() => Read(_db)); o.Next = Note.Next(all.Select(a => a.N)); using (var f = o.Create()) if (Ui.Show(f, "dwg-audit-note") != DialogResult.OK) return made > 0 ? $"加了 {made} 条批注，在图层「{LayerName}」。" : "已关闭。";
                _kit.Set("major", o.Major); _kit.Set("by", o.By); _kit.Set("h", o.H); _kit.Save(); if (o.Action == NoteForm.Do.List) { List(); continue; }
                var ed = _doc.Editor; var p = ed.GetPoint("\n框出有问题的地方，第一个角："); if (p.Status != PromptStatus.OK) continue; var q = ed.GetCorner("\n另一个角：", p.Value); if (q.Status != PromptStatus.OK) continue;
                Put(o, p.Value, q.Value); made++; o.Text = "";
            }
        }

        T Locked<T>(Func<T> f) { using (_doc.LockDocument()) return f(); }

        void Put(NoteForm o, Point3d a, Point3d b)
        {
            var ucs = _doc.Editor.CurrentUserCoordinateSystem; var c = new[] { a, b, new Point3d(a.X, b.Y, a.Z), new Point3d(b.X, a.Y, a.Z) }.Select(p => p.TransformBy(ucs)).ToList(); double x0 = c.Min(p => p.X), x1 = c.Max(p => p.X), y0 = c.Min(p => p.Y), y1 = c.Max(p => p.Y); var h = o.H; if (h <= 0) using (var v = _doc.Editor.GetCurrentView()) h = v.Height / 60;
            var n = new Note { Id = Guid.NewGuid().ToString("N").Substring(0, 12), No = o.Next, Major = o.Major, By = o.By, Date = DateTime.Now.ToString("yyyy-MM-dd"), Text = o.Text };
            using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction())
            {
                Draw.RegApp(_db, tr, App); var lay = Draw.Layer(_db, tr, LayerName, 1); var sp = (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForWrite);
                var pl = Draw.Cloud(x0, y0, x1, y1, 0, Math.Max(h * 1.5, (x1 - x0 + y1 - y0) / 40)); pl.LayerId = lay; Draw.Add(sp, tr, pl, App, n.Tag);
                var m = new MText { TextHeight = h, Contents = Body(n), TextStyleId = _db.Textstyle, Attachment = AttachmentPoint.BottomLeft, Location = new Point3d(x0, y1 + h, 0), LayerId = lay, Width = Math.Max(x1 - x0, h * 24) }; Draw.Add(sp, tr, m, App, n.Tag); tr.Commit();
            }
            try { _doc.Editor.UpdateScreen(); } catch { }
        }

        static string Body(Note n) => string.Join("\\P", n.Shown.Replace("\r\n", "\n").Split('\n').Select(Draw.EscapeMText));

        void Change(IEnumerable<NoteAt> l, string state)
        {
            using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction())
            {
                foreach (var a in l)
                {
                    if (state != null) a.N.State = state;
                    foreach (var id in a.Ids) { if (id.IsErased) continue; var e = (Entity)tr.GetObject(id, OpenMode.ForWrite, false, true); if (state == null) { e.Erase(); continue; } e.ColorIndex = ColorOf(state) == 1 ? 256 : ColorOf(state); if (e is MText m && id == a.TextId) m.Contents = Body(a.N); Draw.Tag(e, App, a.N.Tag); }
                }
                tr.Commit();
            }
            try { _doc.Editor.UpdateScreen(); } catch { }
        }

        public static XlsxLite.OutSheet Sheet(IEnumerable<NoteAt> l) => SaveXlsx.Sheet("批注清单", new[] { "图纸", "编号", "状态", "专业", "意见", "提出人", "日期", "位置", "X", "Y" }, l.Select(a => new object[] { a.File, a.N.No, a.N.State, a.N.Major, a.N.Text, a.N.By, a.N.Date, a.Space.Length == 0 ? "模型" : a.Space, a.Box == null ? "" : (object)Math.Round(a.Box[0], 2), a.Box == null ? "" : (object)Math.Round(a.Box[1], 2) }));

        static PickRow Row(NoteAt a, bool file) => new PickRow { Tag = a, On = false, Color = a.N.State == "待改" ? System.Drawing.Color.FromArgb(185, 28, 28) : a.N.State == "已改" ? System.Drawing.Color.FromArgb(21, 128, 61) : System.Drawing.SystemColors.GrayText, Cells = (file ? new[] { a.File } : new string[0]).Concat(new[] { "批" + a.N.No, a.N.State, a.N.Major, a.N.Text.Replace("\n", " "), a.N.By, a.N.Date, a.Space.Length == 0 ? "模型" : a.Space }).ToArray() };
        static readonly (string, int)[] Cols = { ("编号", 54), ("状态", 50), ("专业", 60), ("意见", 330), ("提出人", 70), ("日期", 84), ("位置", 70) };
        static string Sum(List<NoteAt> l) => $"一共 {l.Count} 条：" + string.Join("，", Note.States.Select(s => $"{s} {l.Count(a => a.N.State == s)}")) + "。";

        void List()
        {
            while (true)
            {
                var name = Path.GetFileName(_doc.Name); var all = Locked(() => Read(_db, name)); var p = new PickList { Title = "批注清单", Head = Sum(all) + "双击在图上看位置。勾选后可以改状态，图上的字和颜色跟着变。", Columns = Cols, Zoom = r => { var a = (NoteAt)r.Tag; if (a.Box != null) ViewUtil.Zoom(_doc, a.Space, a.Box[0], a.Box[1], a.Box[2], a.Box[3], 2); } }; p.Rows.AddRange(all.Select(a => Row(a, false)));
                foreach (var b in new[] { ("已改", true), ("不改", true), ("待改", true), ("删掉", true), ("汇总多张图…", false), ("导出 Excel…", false) }) p.Buttons.Add(b); using (var f = p.Create()) if (Ui.Show(f, "dwg-audit-notes") != DialogResult.OK) return;
                var sel = p.Picked.Select(r => (NoteAt)r.Tag).ToList(); if (p.Clicked < 3) Change(sel, new[] { "已改", "不改", "待改" }[p.Clicked]); else if (p.Clicked == 3) { if (MessageBox.Show($"从图上删掉勾选的 {sel.Count} 条批注？可以按 Ctrl+Z 撤销。", Title, MessageBoxButtons.OKCancel) == DialogResult.OK) Change(sel, null); }
                else if (p.Clicked == 4) Many(); else SaveXlsx.Ask(Path.GetFileNameWithoutExtension(_doc.Name) + "_批注清单", null, Sheet(all));
            }
        }

        void Many()
        {
            Func<List<string>> get; using (var f = NoteForm.Files(new string[0], out get)) if (Ui.Show(f, "dwg-audit-files") != DialogResult.OK) return; var files = get(); var all = Collect(files, _doc, out var bad);
            var p = new PickList { Title = "多张图的批注", Checks = false, Head = $"{files.Count} 张图。" + Sum(all), Columns = new[] { ("图纸", 150) }.Concat(Cols).ToArray() }; p.Rows.AddRange(all.Select(a => Row(a, true))); p.Notes.AddRange(bad); p.Buttons.Add(("导出 Excel…", false)); using (var f = p.Create()) if (Ui.Show(f, "dwg-audit-many") == DialogResult.OK) SaveXlsx.Ask("批注汇总", BatchOut.CommonDir(files), Sheet(all));
        }

        public static List<NoteAt> Collect(List<string> files, Document doc, out List<string> bad)
        {
            var all = new List<NoteAt>(); bad = new List<string>(); using (new Busy(doc)) foreach (var x in files) try { using (var s = new SideDb(x, true)) all.AddRange(Read(s.Db, Path.GetFileName(x))); } catch (Exception ex) { bad.Add("打不开 " + Path.GetFileName(x) + "：" + ex.Message); }
            return all;
        }
    }
}
