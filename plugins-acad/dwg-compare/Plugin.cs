// 天河落 · 图纸比对（dwg-compare）：当前图和旧版逐个对象比；两个文件夹成对比。
// 参数（THLRUN dwg-compare?k=v;...）：old=<旧版.dwg> [report=<xlsx>] [mark=1]；olddir= newdir= report=<xlsx>；[tol=0.01] [styles=1]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Compare
{
    public class Plugin
    {
        const string Title = "天河落 · 图纸比对", LNew = "THL-比对-新增", LChg = "THL-比对-改动", LDel = "THL-比对-删除";
        readonly Kit _kit = new Kit("dwg-compare");
        Document _doc; Database _db; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "图纸比对：请先打开新版图纸。";
            _doc = doc; _db = doc.Database; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "图纸比对：无界面运行时需要参数 old=<旧版.dwg>。";
            try { return "图纸比对：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完，图没有改动：" + ex.Message, Title);
                return "图纸比对出错：" + ex.Message;
            }
        }

        static CompareOptions Opt(CompareForm f) => new CompareOptions { Tol = f.Tol, Styles = f.Styles, AutoShift = f.Shift, SkipLayers = new HashSet<string>(f.Skip.Split(new[] { ';', '；' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase) };

        string Batch(IDictionary<string, string> a)
        {
            var f = new CompareForm { Tol = Args.D(a, "tol", 0.01), Styles = Args.B(a, "styles", false), Old = Args.S(a, "old"), OldDir = Args.S(a, "olddir"), NewDir = Args.S(a, "newdir") }; var rp = Args.S(a, "report");
            if (f.OldDir.Length > 0) return Folder(f, rp);
            var r = CompareRules.Compare(Load(f.Old), Reader.Read(_db), Opt(f)); if (rp.Length > 0) XlsxLite.Write(Files.Free(rp), Sheet(r.Diffs));
            return Sum(r) + (Args.B(a, "mark", false) ? "\n" + Mark(f.Old, r.Diffs, r) : "");
        }

        static List<Ent> Load(string file) { using (var s = new SideDb(file, true)) return Reader.Read(s.Db); }
        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }
        static string Sum(Result r) => $"新增 {r.Diffs.Count(d => d.Type == Dif.Added)}，删除 {r.Diffs.Count(d => d.Type == Dif.Removed)}，改动 {r.Diffs.Count(d => d.Type == Dif.Changed)}，没变 {r.Same}。";

        string Interactive()
        {
            var o = new CompareForm { Current = Path.GetFileName(_doc.Name), Old = _kit.Get("old"), OldDir = _kit.Get("olddir"), NewDir = _kit.Get("newdir"), Styles = _kit.Get("styles") == "1", Shift = _kit.Get("shift", "1") == "1", Skip = _kit.Get("skip") };
            if (double.TryParse(_kit.Get("tol"), System.Globalization.NumberStyles.Float, Args.IC, out var t) && t > 0) o.Tol = t;
            using (var f = o.Create()) if (Ui.Show(f, "dwg-compare") != DialogResult.OK) return "已关闭。";
            foreach (var (k, v) in new (string, object)[] { ("old", o.Old), ("olddir", o.OldDir), ("newdir", o.NewDir), ("styles", o.Styles ? 1 : 0), ("shift", o.Shift ? 1 : 0), ("skip", o.Skip), ("tol", o.Tol) }) _kit.Set(k, v);
            _kit.Save();
            var r = o.Action == CompareForm.Do.One ? One(o) : o.Action == CompareForm.Do.Folder ? Folder(o, null) : Say($"清掉了 {Clear()} 个比对标记。");
            _kit.Log(r.Replace("\n", " ")); return r;
        }

        static XlsxLite.OutSheet Sheet(IEnumerable<Diff> l, string file = null) => SaveXlsx.Sheet("变更清单", (file == null ? new string[0] : new[] { "图纸" }).Concat(new[] { "变化", "位置", "对象", "说明", "图层", "X", "Y" }), l.Select(d => (file == null ? new object[0] : new object[] { file }).Concat(new object[] { d.TypeText, d.Main.Space.Length == 0 ? "模型" : d.Main.Space, d.Title, d.What, d.Main.Layer, Math.Round(d.Main.X, 3), Math.Round(d.Main.Y, 3) })));

        string One(CompareForm o)
        {
            Result r; using (new Busy(_doc)) r = CompareRules.Compare(Load(o.Old), Reader.Read(_db), Opt(o));
            if (r.Diffs.Count == 0) return Say($"两版一样，{r.Same} 个对象都没变。" + (r.Shifted ? $"\n整张图挪了 X {Args.F(r.Dx)}、Y {Args.F(r.Dy)}。" : ""));
            var p = new PickList { Title = "变更清单", Head = Sum(r) + "双击在图上看位置。勾选的可以画到图上：新增绿色、改动黄色云线，删掉的旧内容用红色画回来。", Columns = new[] { ("变化", 50), ("位置", 70), ("对象", 130), ("说明", 420), ("图层", 120) }, Zoom = w => { var d = (Diff)w.Tag; var b = BoxOf(d, r); if (b != null) ViewUtil.Zoom(_doc, d.Main.Space, b[0], b[1], b[2], b[3], 4); } };
            if (r.Shifted) p.Notes.Add($"新版整张图挪了位置：X {Args.F(r.Dx)}，Y {Args.F(r.Dy)}。已经按这个距离对上再比。");
            if (r.Same < 0.3 * Math.Max(r.OldCount, 1)) p.Notes.Add("大部分内容都对不上，请看看旧版是不是选错了。");
            p.Notes.Add("图块只比位置、大小、属性和参数，不比图块里面的图形；外部参照里的内容要打开原文件比。");
            p.Rows.AddRange(r.Diffs.Select(d => new PickRow { Tag = d, Color = d.Type == Dif.Added ? System.Drawing.Color.FromArgb(21, 128, 61) : d.Type == Dif.Removed ? System.Drawing.Color.FromArgb(185, 28, 28) : System.Drawing.Color.FromArgb(161, 98, 7), Cells = new[] { d.TypeText, d.Main.Space.Length == 0 ? "模型" : d.Main.Space, d.Title, d.What, d.Main.Layer } }));
            p.Buttons.Add(("导出 Excel", false)); p.Buttons.Add(("把勾选的画到图上", true));
            using (var w = p.Create()) if (Ui.Show(w, "compare-list") != DialogResult.OK) return Sum(r);
            if (p.Clicked == 0) return SaveXlsx.Ask(Path.GetFileNameWithoutExtension(_doc.Name) + "_变更清单", Path.GetDirectoryName(o.Old), Sheet(r.Diffs)) ?? "已取消。";
            return Say(Mark(o.Old, p.Picked.Select(x => (Diff)x.Tag).ToList(), r));
        }

        static double[] BoxOf(Diff d, Result r) { var b = d.Main.Box; return b == null ? null : d.New != null ? b : new[] { b[0] + r.Dx, b[1] + r.Dy, b[2] + r.Dx, b[3] + r.Dy }; }

        int Clear() { using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction()) { var n = Erase(tr); tr.Commit(); return n; } }

        int Erase(Transaction tr)
        {
            var l = new List<ObjectId>();
            foreach (ObjectId bid in (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (b.IsLayout) foreach (ObjectId id in b) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && Draw.TagOf(e, Reader.App) != null) l.Add(id); }
            foreach (var id in l) tr.GetObject(id, OpenMode.ForWrite, false, true).Erase();
            return l.Count;
        }

        // ---------------------------------------------------------------- 画到图上
        string Mark(string oldFile, List<Diff> ds, Result r)
        {
            int clouds = 0, back = 0; var miss = 0;
            using (new Busy(_doc)) using (_doc.LockDocument())
            using (var tr = _db.TransactionManager.StartTransaction())
            {
                Erase(tr); Draw.RegApp(_db, tr, Reader.App); var spaces = new Dictionary<string, ObjectId>();
                foreach (ObjectId bid in (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (!b.IsLayout) continue; var lo = (Layout)tr.GetObject(b.LayoutId, OpenMode.ForRead); spaces[lo.ModelType ? "" : lo.LayoutName] = bid; }
                foreach (var g in ds.Where(d => d.Type != Dif.Removed && d.New.Box != null).GroupBy(d => (d.New.Space, d.Type)))
                {
                    var sp = (BlockTableRecord)tr.GetObject(spaces[g.Key.Space], OpenMode.ForWrite); var lay = Draw.Layer(_db, tr, g.Key.Type == Dif.Added ? LNew : LChg, (short)(g.Key.Type == Dif.Added ? 3 : 2));
                    var bs = g.Select(d => d.New.Box).ToList(); var u = Unit(bs);
                    foreach (var b in CompareRules.Group(bs, u * 2)) { var c = Draw.Cloud(b[0], b[1], b[2], b[3], u * 0.6, u * 1.5); c.LayerId = lay; Draw.Add(sp, tr, c, Reader.App, g.Key.Type == Dif.Added ? "新增" : "改动"); clouds++; }
                }
                var del = ds.Where(d => d.Type == Dif.Removed).ToList();
                if (del.Count > 0)
                {
                    var lay = Draw.Layer(_db, tr, LDel, 1);
                    using (var s = new Database(false, true))
                    {
                        s.ReadDwgFile(oldFile, FileOpenMode.OpenForReadAndAllShare, true, ""); s.CloseInput(true);
                        foreach (var g in del.GroupBy(d => d.Old.Space))
                        {
                            if (!spaces.TryGetValue(g.Key, out var spId)) { miss += g.Count(); continue; }
                            var ids = new ObjectIdCollection(); foreach (var d in g) if (s.TryGetObjectId(new Handle(Convert.ToInt64(d.Old.Handle, 16)), out var id) && !id.IsErased) ids.Add(id); else miss++;
                            if (ids.Count == 0) continue;
                            var map = new IdMapping(); s.WblockCloneObjects(ids, spId, map, DuplicateRecordCloning.Ignore, false);
                            foreach (ObjectId id in ids)
                            {
                                if (!map.Contains(id) || !map[id].IsCloned) { miss++; continue; }
                                var e = (Entity)tr.GetObject(map[id].Value, OpenMode.ForWrite, false, true); if (r.Shifted) e.TransformBy(Matrix3d.Displacement(new Vector3d(r.Dx, r.Dy, 0)));
                                e.LayerId = lay; e.ColorIndex = 1; Draw.Tag(e, Reader.App, "删除"); back++;
                            }
                        }
                    }
                }
                tr.Commit();
            }
            try { _doc.Editor.Regen(); } catch { }
            return $"画了 {clouds} 处云线" + (back > 0 ? $"，用红色画回 {back} 个删掉的对象" : "") + "，都在「THL-比对」开头的图层里。" + (miss > 0 ? $"有 {miss} 个没能画回来。" : "") + "\n不要了可以按 Ctrl+Z，或者点「清掉图上画的比对标记」。";
        }

        // 云线圆弧的大小：按差别对象的一般大小来，差得很悬殊时取中位数
        static double Unit(List<double[]> bs) { var l = bs.Select(b => Math.Min(b[2] - b[0], b[3] - b[1])).Where(v => v > 0).OrderBy(v => v).ToList(); if (l.Count == 0) l = bs.Select(b => Math.Max(b[2] - b[0], b[3] - b[1])).Where(v => v > 0).Select(v => v / 10).OrderBy(v => v).ToList(); return l.Count == 0 ? 1 : l[l.Count / 2]; }

        // ---------------------------------------------------------------- 文件夹
        string Folder(CompareForm o, string report)
        {
            List<string> Ls(string d) => Directory.GetFiles(d, "*.dwg", SearchOption.AllDirectories).ToList(); var pairs = CompareRules.PairFiles(Ls(o.OldDir), Ls(o.NewDir)); if (pairs.Count == 0) return Say("两个文件夹里都没有 DWG。");
            var sum = new List<PickRow>(); var all = new XlsxLite.OutSheet { Name = "变更清单", Rows = Sheet(new Diff[0], "").Rows };
            using (new Busy(_doc))
                foreach (var (a, b) in pairs)
                {
                    var n = Path.GetFileName(b ?? a); string st; string[] c = { "", "", "", "" };
                    if (a == null) st = "新增的图纸"; else if (b == null) st = "旧版有，新版没有";
                    else
                        try
                        {
                            var r = CompareRules.Compare(Load(a), Load(b), Opt(o)); int N(Dif t) => r.Diffs.Count(d => d.Type == t); c = new[] { N(Dif.Added).ToString(), N(Dif.Removed).ToString(), N(Dif.Changed).ToString(), r.Same.ToString() }; st = r.Diffs.Count == 0 ? "没有变化" : "有变化";
                            if (r.Shifted) st += "，整张图挪了位置"; all.Rows.AddRange(Sheet(r.Diffs, n).Rows.Skip(1));
                        }
                        catch (Exception ex) { st = "打不开：" + ex.Message; }
                    sum.Add(new PickRow { Color = st == "没有变化" ? System.Drawing.SystemColors.GrayText : (System.Drawing.Color?)null, Cells = new[] { n, st }.Concat(c).Concat(new[] { a == null ? "" : Path.GetFileName(a) }).ToArray() });
                }
            var head = new[] { "图纸", "结果", "新增", "删除", "改动", "没变", "旧版文件" }; object V(string s) => int.TryParse(s, out var i) ? i : (object)s;
            XlsxLite.OutSheet[] Out() => new[] { SaveXlsx.Sheet("汇总", head, sum.Select(r => r.Cells.Select((x, i) => i >= 2 && i <= 5 ? V(x) : x))), all };
            var msg = $"比了 {pairs.Count(p => p.old != null && p.now != null)} 对图纸，{sum.Count(r => r.Cells[1].StartsWith("有变化", StringComparison.Ordinal))} 张有变化。";
            if (!string.IsNullOrEmpty(report)) { XlsxLite.Write(Files.Free(report), Out()); return msg; }
            var w = new PickList { Title = "两版图纸比对", Checks = false, Head = msg + "每张图具体改了什么，导出 Excel 看「变更清单」。", Columns = new[] { ("图纸", 240), ("结果", 160), ("新增", 60), ("删除", 60), ("改动", 60), ("没变", 60), ("旧版文件", 180) }, Rows = sum };
            w.Buttons.Add(("导出 Excel", false)); using (var f = w.Create()) if (Ui.Show(f, "compare-folder") != DialogResult.OK) return msg;
            return SaveXlsx.Ask("图纸变更清单", o.NewDir, Out()) ?? msg;
        }
    }
}
