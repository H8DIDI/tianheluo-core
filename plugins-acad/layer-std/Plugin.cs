// 天河落 · 图层标准化（layer-std）：按 Excel 标准表改图层，对象改成随层，按图层拆图。
// 参数（THLRUN layer-std?k=v;...）：std=<标准表> [files=a.dwg|b.dwg] [out=文件夹] [inplace=1]；export=<xlsx> 导出当前图的图层
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Layers
{
    public class Plugin
    {
        const string Title = "天河落 · 图层标准化";
        readonly Kit _kit = new Kit("layer-std");
        Document _doc; Database _db; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "图层标准化：请先打开图纸。";
            _doc = doc; _db = doc.Database; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "图层标准化：无界面运行时需要参数 std=<标准表>。";
            try { return "图层标准化：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show(ex is FormatException ? ex.Message : ex is IOException ? "文件用不了，可能正被 Excel 打开着：" + ex.Message : "没做完，当前图没有改动：" + ex.Message, Title);
                return "图层标准化出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            if (Args.S(a, "export").Length > 0) { XlsxLite.Write(Files.Free(Args.S(a, "export")), LayerRules.ToSheet(Read(_db))); return "导出了图层表。"; }
            var fs = Args.S(a, "files").Split('|').Where(s => s.Length > 0).ToList();
            return Check(new LayerForm { Std = Args.S(a, "std"), Scope = fs.Count > 0 ? 1 : 0, Files = fs, InPlace = Args.B(a, "inplace", false) }, Args.S(a, "out"));
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }
        string Dir => Path.IsPathRooted(_doc.Name) ? Path.GetDirectoryName(_doc.Name) : "";
        static List<LayerDef> Read(Database db) { using (var tr = db.TransactionManager.StartOpenCloseTransaction()) { var l = LayerIO.Read(db, tr); tr.Commit(); return l; } }
        T Write<T>(Func<Transaction, T> act) { using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction()) { var r = act(tr); tr.Commit(); return r; } }

        string Interactive()
        {
            bool B(string k, bool d) => _kit.Get(k, d ? "1" : "0") == "1";
            var o = new LayerForm { Std = _kit.Get("std"), Scope = _kit.Get("scope") == "1" ? 1 : 0, InPlace = B("inplace", false), Color = B("c", true), Ltype = B("t", true), Weight = B("w", true), Blocks = B("b", true) };
            using (var f = o.Create()) if (Ui.Show(f, "layer-std") != DialogResult.OK) return "已关闭。";
            foreach (var (k, v) in new (string, object)[] { ("std", o.Std), ("scope", o.Scope), ("inplace", o.InPlace ? 1 : 0), ("c", o.Color ? 1 : 0), ("t", o.Ltype ? 1 : 0), ("w", o.Weight ? 1 : 0), ("b", o.Blocks ? 1 : 0) }) _kit.Set(k, v);
            _kit.Save();
            string r;
            switch (o.Action)
            {
                case LayerForm.Do.Check: r = Check(o, null); break;
                case LayerForm.Do.Export: r = SaveXlsx.Ask("图层标准表", Dir, LayerRules.ToSheet(Read(_db))) ?? "已取消。"; if (r[0] != '已' || r.Length > 4) Say(r + "\n\n在 Excel 里改好以后，回来选它作为标准表。"); break;
                case LayerForm.Do.ByLayerSel: case LayerForm.Do.ByLayerAll: r = ByLayer(o); break;
                case LayerForm.Do.Split: r = Split(); break;
                default: return "已关闭。";
            }
            _kit.Log(r.Replace("\n", " ")); return r;
        }

        // ---------------------------------------------------------------- 按标准表改
        string Check(LayerForm o, string outDir)
        {
            var notes = new List<string>(); var std = LayerRules.FromSheet(XlsxLite.Read(o.Std).Sheets[0], notes);
            var plans = new List<(string file, List<Step> steps)>();
            if (o.Scope == 0) plans.Add((null, LayerRules.Plan(Read(_db), std)));
            else using (new Busy(_doc)) foreach (var f in o.Files) try { using (var s = new SideDb(f, true)) plans.Add((f, LayerRules.Plan(Read(s.Db), std))); } catch (Exception ex) { notes.Add($"{Path.GetFileName(f)} 打不开：{ex.Message}"); }
            var rows = plans.SelectMany(p => p.steps.Select(s => new PickRow { Tag = (p.file, s), On = s.Act != Act.Unknown, Color = s.Act == Act.Unknown ? System.Drawing.Color.FromArgb(180, 83, 9) : (System.Drawing.Color?)null, Cells = new[] { p.file == null ? "当前图" : Path.GetFileName(p.file), s.From.Name, s.From.Count.ToString(), s.Kind, s.Act == Act.Unknown ? "不会改。要处理就在标准表里加上，或写进某个图层的「原来的图层名」" : s.Text } })).ToList();
            var fix = rows.Count(r => r.On);
            if (rows.Count == 0) return Say("图层都符合标准，不用改。" + (notes.Count > 0 ? "\n" + string.Join("\n", notes) : ""));
            var bo = o.Scope == 1 ? new BatchOut(o.Files, "图层标准化", o.InPlace, outDir) : null;
            if (_ui)
            {
                var p = new PickList { Title = "图层检查结果", Head = $"{fix} 个图层要改，{rows.Count - fix} 个标准里没有。" + (bo == null ? "改完可以按 Ctrl+Z 撤销。" : (o.InPlace ? "先备份原图再改，备份在：" : "改好的图存到新文件夹：") + bo.OutDir), Columns = new[] { ("图纸", 130), ("图层", 160), ("对象数", 60), ("怎么改", 80), ("内容", 360) }, Rows = rows, Notes = notes };
                p.Buttons.Add(("导出 Excel", false)); p.Buttons.Add(("改勾选的", true));
                using (var w = p.Create()) if (Ui.Show(w, "layer-check") != DialogResult.OK) return "已关闭。";
                if (p.Clicked == 0) return SaveXlsx.Ask("图层检查结果", Dir, SaveXlsx.Sheet("图层检查", new[] { "图纸", "图层", "对象数", "怎么改", "内容" }, rows.Select(r => r.Cells.Cast<object>()))) ?? "已取消。";
            }
            var todo = rows.Where(r => r.On).Select(r => ((string file, Step s))r.Tag).Where(t => t.s.Act != Act.Unknown).ToList();
            if (todo.Count == 0) return Say("勾选的图层标准里都没有，没有改动。");
            var bad = new List<string>(); int done = 0;
            if (bo == null) { Write(tr => { LayerIO.Apply(_db, tr, todo.Select(t => t.s).ToList(), bad); return 0; }); try { _doc.Editor.Regen(); } catch { } return Say($"改了 {todo.Count} 个图层。" + Tail(bad)); }
            using (new Busy(_doc))
                foreach (var g in todo.GroupBy(t => t.file))
                {
                    var n = Path.GetFileName(g.Key); var why = bo.Busy(g.Key); if (why != null) { bad.Add($"{n}：{why}，没改"); continue; }
                    try
                    {
                        using (var s = new SideDb(g.Key, true))
                        {
                            var b = new List<string>(); using (var tr = s.Db.TransactionManager.StartTransaction()) { LayerIO.Apply(s.Db, tr, g.Select(t => t.s).ToList(), b); tr.Commit(); }
                            bo.Save(s.Db, g.Key); bad.AddRange(b.Select(x => n + "　" + x)); done++;
                        }
                    }
                    catch (Exception ex) { _kit.Log(n + " " + ex); bad.Add($"{n}：没改成，{ex.Message}"); }
                }
            return Say($"改了 {done} 张图。\n{(o.InPlace ? "原图备份" : "改好的图")}在：{bo.OutDir}" + Tail(bad));
        }

        static string Tail(List<string> bad) => bad.Count == 0 ? "" : "\n\n" + string.Join("\n", bad.Take(15)) + (bad.Count > 15 ? $"\n……还有 {bad.Count - 15} 条" : "");

        // ---------------------------------------------------------------- 随层
        string ByLayer(LayerForm o)
        {
            HashSet<ObjectId> sel = null;
            if (o.Action == LayerForm.Do.ByLayerSel) { var r = _doc.Editor.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n选要改成随图层的对象：" }); if (r.Status != PromptStatus.OK) return "已取消。"; sel = new HashSet<ObjectId>(r.Value.GetObjectIds()); }
            IEnumerable<Entity> Src(Transaction tr)
            {
                if (sel == null) return LayerIO.Entities(_db, tr, o.Blocks);
                var res = new List<Entity>(); var seen = new HashSet<ObjectId>();
                void Def(ObjectId bid)
                {
                    if (!seen.Add(bid)) return; var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (b.IsFromExternalReference || b.IsDependent) return;
                    foreach (ObjectId id in b) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) { res.Add(e); if (e is BlockReference q) Def(q.BlockTableRecord); }
                }
                foreach (var id in sel) if (tr.GetObject(id, OpenMode.ForRead) is Entity e)
                    {
                        res.Add(e);
                        if (!(e is BlockReference b)) continue;
                        foreach (ObjectId a in b.AttributeCollection) if (!a.IsErased && tr.GetObject(a, OpenMode.ForRead) is Entity x) res.Add(x);
                        if (o.Blocks) { Def(b.BlockTableRecord); if (b.IsDynamicBlock) Def(b.DynamicBlockTableRecord); }
                    }
                return res;
            }
            int n; using (var tr = _db.TransactionManager.StartOpenCloseTransaction()) { n = LayerIO.ByLayer(tr, Src(tr), o.Color, o.Ltype, o.Weight, true); tr.Commit(); }
            if (n == 0) return Say("都已经是随图层，不用改。");
            if (MessageBox.Show($"有 {n} 个对象单独设了{string.Join("、", new[] { o.Color ? "颜色" : "", o.Ltype ? "线型" : "", o.Weight ? "线宽" : "" }.Where(s => s.Length > 0))}，改成随图层。" + (o.Blocks ? "\n包括图块里面的，用到这些图块的地方都会变。" : "") + "\n改完可以按 Ctrl+Z 撤销。", Title, MessageBoxButtons.OKCancel) != DialogResult.OK) return "已取消。";
            Write(tr => LayerIO.ByLayer(tr, Src(tr), o.Color, o.Ltype, o.Weight, false)); try { _doc.Editor.Regen(); } catch { }
            return $"{n} 个对象改成了随图层。";
        }

        // ---------------------------------------------------------------- 拆
        string Split()
        {
            var by = new Dictionary<string, ObjectIdCollection>();
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_db), OpenMode.ForRead)) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) { if (!by.TryGetValue(e.Layer, out var c)) by[e.Layer] = c = new ObjectIdCollection(); c.Add(id); }
                tr.Commit();
            }
            if (by.Count == 0) return Say("模型空间是空的。");
            var p = new PickList { Title = "按图层拆成单个文件", Head = "勾选要拆出来的图层。图块按它自己所在的图层算，图块里面的内容一起带走。", Columns = new[] { ("图层", 320), ("对象数", 100) }, Width = 620, Height = 480 };
            p.Rows.AddRange(by.OrderBy(k => k.Key, StringComparer.CurrentCultureIgnoreCase).Select(k => new PickRow { Tag = k.Key, Cells = new[] { k.Key, k.Value.Count.ToString() } })); p.Buttons.Add(("选文件夹，拆图", true));
            using (var w = p.Create()) if (Ui.Show(w, "layer-split") != DialogResult.OK) return "已关闭。";
            string dir; using (var d = new FolderBrowserDialog { Description = "拆出来的图存到哪里", SelectedPath = Dir }) { if (d.ShowDialog() != DialogResult.OK) return "已取消。"; dir = d.SelectedPath; }
            int n = 0; var bad = new List<string>(); var stem = Path.GetFileNameWithoutExtension(_doc.Name);
            using (new Busy(_doc)) using (_doc.LockDocument())
                foreach (var l in p.Picked.Select(r => (string)r.Tag))
                    try
                    {
                        using (var nd = _db.Wblock(by[l], Point3d.Origin)) { nd.Insunits = _db.Insunits; nd.Ltscale = _db.Ltscale; nd.SaveAs(Files.Free(Path.Combine(dir, Files.Safe(stem + "_" + l) + ".dwg")), BatchOut.Keep(_db)); }
                        n++;
                    }
                    catch (Exception ex) { _kit.Log(l + " " + ex); bad.Add($"{l}：{ex.Message}"); }
            return Say($"拆出 {n} 个文件，在 {dir}" + Tail(bad));
        }
    }
}
