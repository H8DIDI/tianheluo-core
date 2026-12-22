// 天河落 · 图纸批量处理（batch-files）：一批 DWG 转版本、清理、修参照路径、绑定参照、出检查报告、合并到当前图。
// 参数（THLRUN batch-files?k=v;...）：files=a.dwg|b.dwg（或 dir=文件夹） [ver=2010|dxf2010] [purge=1] [bind=1] [relative=1] [from= to=] [search=文件夹] [out=文件夹] [inplace=1]；report=<xlsx> 只出报告
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Batch
{
    public class Plugin
    {
        const string Title = "天河落 · 图纸批量处理";
        readonly Kit _kit = new Kit("batch-files");
        Document _doc; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "图纸批量处理：请先打开任意一张图纸。";
            _doc = doc; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "图纸批量处理：无界面运行时需要参数 files=。";
            try { return "图纸批量处理：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完：" + ex.Message, Title);
                return "图纸批量处理出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var fs = Args.S(a, "files").Split('|').Where(s => s.Length > 0).ToList(); if (Args.S(a, "dir").Length > 0) fs.AddRange(Directory.GetFiles(Args.S(a, "dir"), "*.dwg", SearchOption.AllDirectories));
            if (fs.Count == 0) return "没有要处理的图纸。";
            if (Args.S(a, "report").Length > 0) { XlsxLite.Write(Files.Free(Args.S(a, "report")), ReportSheets(fs.Select(Look).ToList())); return $"检查了 {fs.Count} 张图。"; }
            var v = Args.S(a, "ver").ToUpperInvariant(); var i = v.Length == 0 ? 0 : Array.FindIndex(BatchForm.Versions, s => v.StartsWith("DXF", StringComparison.Ordinal) ? s.StartsWith("DXF", StringComparison.Ordinal) && s.Contains(v.Substring(3)) : s.StartsWith(v, StringComparison.Ordinal));
            if (i < 0) return "不认识的版本 " + v;
            var o = new BatchForm { Files = fs, Version = i, Purge = Args.B(a, "purge", false), Bind = Args.B(a, "bind", false), InPlace = Args.B(a, "inplace", false) && i < 7, Path = new PathOptions { Relative = Args.B(a, "relative", false), From = Args.S(a, "from"), To = Args.S(a, "to"), SearchDir = Args.S(a, "search") } };
            o.FixPath = o.Path.Any; return Run(o, Args.S(a, "out"));
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }

        string Interactive()
        {
            bool B(string k, bool d) => _kit.Get(k, d ? "1" : "0") == "1"; int.TryParse(_kit.Get("ver", "0"), out var ver);
            var o = new BatchForm { Version = ver, Purge = B("purge", true), Bind = B("bind", false), BindInsert = B("insert", true), FixPath = B("fix", false), InPlace = B("inplace", false), Path = new PathOptions { From = _kit.Get("from"), To = _kit.Get("to"), SearchDir = _kit.Get("search"), Relative = B("rel", false) } };
            using (var f = o.Create()) if (Ui.Show(f, "batch-files") != DialogResult.OK) return "已关闭。";
            foreach (var (k, v) in new (string, object)[] { ("ver", o.Version), ("purge", o.Purge ? 1 : 0), ("bind", o.Bind ? 1 : 0), ("insert", o.BindInsert ? 1 : 0), ("fix", o.FixPath ? 1 : 0), ("inplace", o.InPlace ? 1 : 0), ("from", o.Path.From), ("to", o.Path.To), ("search", o.Path.SearchDir), ("rel", o.Path.Relative ? 1 : 0) }) _kit.Set(k, v);
            _kit.Save();
            var r = o.Action == BatchForm.Do.Report ? Report(o) : o.Action == BatchForm.Do.Merge ? Merge(o) : Run(o, null);
            _kit.Log(r.Replace("\n", " ")); return r;
        }

        // ---------------------------------------------------------------- 参照
        static List<RefItem> Refs(Database db, Transaction tr)
        {
            var res = new List<RefItem>();
            foreach (ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (b.IsFromExternalReference && !b.IsDependent) res.Add(new RefItem { Kind = "外部参照", Name = b.Name, Path = b.PathName, Ref = id }); }
            var im = RasterImageDef.GetImageDictionary(db);
            if (!im.IsNull) foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(im, OpenMode.ForRead)) if (tr.GetObject(e.Value, OpenMode.ForRead) is RasterImageDef d && !d.IsEmbedded) res.Add(new RefItem { Kind = "图片", Name = e.Key, Path = d.SourceFileName, Ref = e.Value });
            var nod = (DBDictionary)tr.GetObject(db.NamedObjectsDictionaryId, OpenMode.ForRead);
            foreach (var (key, kind) in new[] { ("ACAD_PDFDEFINITIONS", "PDF 底图"), ("ACAD_DWFDEFINITIONS", "DWF 底图"), ("ACAD_DGNDEFINITIONS", "DGN 底图") })
                if (nod.Contains(key)) foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(nod.GetAt(key), OpenMode.ForRead)) if (tr.GetObject(e.Value, OpenMode.ForRead) is UnderlayDefinition u) res.Add(new RefItem { Kind = kind, Name = e.Key, Path = u.SourceFileName, Ref = e.Value });
            return res;
        }

        static void SetPath(Transaction tr, RefItem r, string p)
        {
            var o = tr.GetObject((ObjectId)r.Ref, OpenMode.ForWrite);
            if (o is BlockTableRecord b) b.PathName = p; else if (o is RasterImageDef d) d.SourceFileName = p; else ((UnderlayDefinition)o).SourceFileName = p;
        }

        // ---------------------------------------------------------------- 报告
        sealed class Info { public string File, Error, Version = ""; public long Size; public int Layouts, Objects, Blocks, Layers; public List<RefItem> Refs = new List<RefItem>(); public List<string> Fonts = new List<string>(); }

        static string VerText(DwgVersion v) { switch (v) { case DwgVersion.AC1032: return "2018"; case DwgVersion.AC1027: return "2013"; case DwgVersion.AC1024: return "2010"; case DwgVersion.AC1021: return "2007"; case DwgVersion.AC1800: return "2004"; case DwgVersion.AC1015: return "2000"; default: return v.ToString(); } }

        static readonly Lazy<HashSet<string>> Tt = new Lazy<HashSet<string>>(() => { using (var c = new System.Drawing.Text.InstalledFontCollection()) return new HashSet<string>(c.Families.SelectMany(f => new[] { f.Name, f.GetName(0x409) }), StringComparer.OrdinalIgnoreCase); });

        static Info Look(string file)
        {
            var i = new Info { File = file };
            try
            {
                i.Size = new FileInfo(file).Length; var dir = Path.GetDirectoryName(Path.GetFullPath(file));
                using (var s = new SideDb(file, true))
                using (var tr = s.Db.TransactionManager.StartOpenCloseTransaction())
                {
                    i.Version = VerText(s.Db.OriginalFileVersion);
                    foreach (ObjectId id in (BlockTable)tr.GetObject(s.Db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (b.IsLayout) { i.Layouts++; i.Objects += b.Cast<ObjectId>().Count(); } else if (!b.IsAnonymous && !b.IsFromExternalReference && !b.IsDependent) i.Blocks++; }
                    i.Layers = ((LayerTable)tr.GetObject(s.Db.LayerTableId, OpenMode.ForRead)).Cast<ObjectId>().Count(); i.Layouts--;
                    i.Refs = Refs(s.Db, tr); foreach (var r in i.Refs) r.Found = File.Exists(PathRules.Full(dir, r.Path)) || File.Exists(Path.Combine(dir, PathRules.FileName(r.Path)));
                    foreach (ObjectId id in (TextStyleTable)tr.GetObject(s.Db.TextStyleTableId, OpenMode.ForRead))
                    {
                        var t = (TextStyleTableRecord)tr.GetObject(id, OpenMode.ForRead); if (t.IsDependent) continue;
                        if (!string.IsNullOrEmpty(t.Font.TypeFace)) { if (!Tt.Value.Contains(t.Font.TypeFace.TrimStart('@'))) i.Fonts.Add(t.Font.TypeFace); continue; }
                        foreach (var n in new[] { t.FileName, t.BigFontFileName }) if (!string.IsNullOrEmpty(n) && !Has(n, s.Db)) i.Fonts.Add(n);
                    }
                    i.Fonts = i.Fonts.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); tr.Commit();
                }
            }
            catch (Exception ex) { i.Error = ex.Message; }
            return i;
        }

        static bool Has(string font, Database db)
        {
            var n = Path.GetExtension(font).Length == 0 ? font + ".shx" : font;
            try { return !string.IsNullOrEmpty(HostApplicationServices.Current.FindFile(n, db, n.EndsWith(".shx", StringComparison.OrdinalIgnoreCase) ? FindFileHint.CompiledShapeFile : FindFileHint.TrueTypeFontFile)); } catch { return false; }
        }

        static XlsxLite.OutSheet[] ReportSheets(List<Info> l) => new[]
        {
            SaveXlsx.Sheet("图纸检查", new[] { "图纸", "版本", "大小（KB）", "布局", "对象", "图块", "图层", "参照", "断掉的参照", "缺的字体", "问题", "所在文件夹" }, l.Select(i => new object[] { Path.GetFileName(i.File), i.Version, (int)(i.Size / 1024), i.Layouts, i.Objects, i.Blocks, i.Layers, i.Refs.Count, string.Join("；", i.Refs.Where(r => !r.Found).Select(r => r.Name)), string.Join("；", i.Fonts), i.Error ?? "", Path.GetDirectoryName(i.File) })),
            SaveXlsx.Sheet("参照清单", new[] { "图纸", "类型", "名字", "路径", "文件在不在" }, l.SelectMany(i => i.Refs.Select(r => new object[] { Path.GetFileName(i.File), r.Kind, r.Name, r.Path, r.Found ? "在" : "找不到" }))),
        };

        string Report(BatchForm o)
        {
            List<Info> l; using (new Busy(_doc)) l = o.Files.Select(Look).ToList();
            int bad = l.Count(i => i.Error != null || i.Refs.Any(r => !r.Found) || i.Fonts.Count > 0);
            var p = new PickList { Title = "图纸检查报告", Checks = false, Head = $"检查了 {l.Count} 张图，{bad} 张有问题（红色）。没有改动任何文件。", Columns = new[] { ("图纸", 220), ("版本", 50), ("大小 KB", 70), ("对象", 60), ("断掉的参照", 200), ("缺的字体", 200) } };
            p.Rows.AddRange(l.Select(i => new PickRow { Color = i.Error != null || i.Refs.Any(r => !r.Found) || i.Fonts.Count > 0 ? System.Drawing.Color.FromArgb(185, 28, 28) : (System.Drawing.Color?)null, Cells = new[] { Path.GetFileName(i.File), i.Version, (i.Size / 1024).ToString(), i.Objects.ToString(), i.Error != null ? "打不开：" + i.Error : string.Join("、", i.Refs.Where(r => !r.Found).Select(r => r.Name)), string.Join("、", i.Fonts) } }));
            p.Buttons.Add(("导出 Excel", false));
            using (var w = p.Create()) if (Ui.Show(w, "batch-report") != DialogResult.OK) return "已关闭。";
            return SaveXlsx.Ask("图纸检查报告", BatchOut.CommonDir(o.Files), ReportSheets(l)) ?? "已取消。";
        }

        // ---------------------------------------------------------------- 处理
        static readonly DwgVersion[] Vs = { DwgVersion.Current, DwgVersion.AC1032, DwgVersion.AC1027, DwgVersion.AC1024, DwgVersion.AC1021, DwgVersion.AC1800, DwgVersion.AC1015, DwgVersion.AC1032, DwgVersion.AC1024, DwgVersion.AC1015 };

        string Run(BatchForm o, string outDir)
        {
            var notes = new List<string>(); var fix = new Dictionary<string, List<PickRow>>(StringComparer.OrdinalIgnoreCase); var rows = new List<PickRow>(); var bo = new BatchOut(o.Files, "批量处理", o.InPlace, outDir);
            var what = new List<string>(); if (o.FixPath) what.Add("修参照路径"); if (o.Bind) what.Add("绑定外部参照"); if (o.Purge) what.Add("清理没用到的内容"); if (o.Version > 0) what.Add("存成 " + BatchForm.Versions[o.Version]);
            var where = o.InPlace ? "先备份原图再改原图，备份在：" : "处理好的图存到新文件夹，原图不动：";
            if (o.FixPath)
            {
                Dictionary<string, List<string>> index = null;
                List<string> Find(string n)
                {
                    if (index == null) { index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase); foreach (var f in Walk(o.Path.SearchDir)) { var k = Path.GetFileName(f); if (!index.TryGetValue(k, out var q)) index[k] = q = new List<string>(); q.Add(f); } }
                    return index.TryGetValue(n, out var l) ? l : new List<string>();
                }
                using (new Busy(_doc))
                    foreach (var f in o.Files)
                        try
                        {
                            var dir = Path.GetDirectoryName(Path.GetFullPath(f));
                            using (var s = new SideDb(f, true)) using (var tr = s.Db.TransactionManager.StartOpenCloseTransaction())
                            {
                                foreach (var r in Refs(s.Db, tr))
                                {
                                    var p = PathRules.Fix(dir, r.Path, o.Path, File.Exists, Find, out var why); if (p == null && why == null) continue;
                                    r.New = p; var row = new PickRow { Tag = r, On = p != null && why == null, Color = why != null ? System.Drawing.Color.FromArgb(180, 83, 9) : (System.Drawing.Color?)null, Cells = new[] { Path.GetFileName(f), r.Kind, r.Path, p ?? "（不改）", why ?? "" } };
                                    rows.Add(row); if (!fix.TryGetValue(f, out var q)) fix[f] = q = new List<PickRow>(); q.Add(row);
                                }
                                tr.Commit();
                            }
                        }
                        catch (Exception ex) { notes.Add($"{Path.GetFileName(f)} 打不开：{ex.Message}"); }
                if (o.Path.Relative && !o.InPlace) notes.Add("相对路径是按原图所在的位置算的。处理好的图放回原来的文件夹，参照才对得上。");
                if (_ui && rows.Count > 0)
                {
                    var p = new PickList { Title = "参照路径怎么改", Head = $"{o.Files.Count} 张图，要做：{string.Join("、", what)}。{where}{bo.OutDir}", Columns = new[] { ("图纸", 130), ("类型", 70), ("原来的路径", 250), ("改成", 250), ("说明", 180) }, Rows = rows, Notes = notes, Width = 960 };
                    p.Buttons.Add(("开始处理", false)); using (var w = p.Create()) if (Ui.Show(w, "batch-path") != DialogResult.OK) return "已取消。";
                }
                else if (what.Count == 1 && rows.Count == 0) return Say("参照路径都不用改。" + Tail(notes));
            }
            if (_ui && rows.Count == 0 && MessageBox.Show($"{o.Files.Count} 张图，要做：{string.Join("、", what)}。\n{where}\n{bo.OutDir}", Title, MessageBoxButtons.OKCancel) != DialogResult.OK) return "已取消。";

            notes.Clear(); int done = 0, skip = 0; long before = 0, after = 0; var log = new List<object[]>();
            using (new Busy(_doc))
                foreach (var f in o.Files)
                {
                    var n = Path.GetFileName(f); string msg = "";
                    var pick = fix.TryGetValue(f, out var fr) ? fr.Where(r => r.On && ((RefItem)r.Tag).New != null).Select(r => (RefItem)r.Tag).ToList() : new List<RefItem>();
                    // 只修路径而这张图没有要改的：不用原样再存一份
                    if (what.Count == 1 && o.FixPath && pick.Count == 0) { skip++; continue; }
                    try
                    {
                        var busy = bo.Busy(f); if (busy != null) throw new IOException(busy);
                        var size = new FileInfo(f).Length; string dst;
                        using (var s = new SideDb(f, true))
                        {
                            if (pick.Count > 0)
                                using (var tr = s.Db.TransactionManager.StartTransaction())
                                {
                                    var now = Refs(s.Db, tr);
                                    foreach (var r in pick) { var t = now.FirstOrDefault(x => x.Kind == r.Kind && x.Name == r.Name && x.Path == r.Path); if (t != null) SetPath(tr, t, r.New); }
                                    tr.Commit(); msg += $"改了 {pick.Count} 条路径。";
                                }
                            if (o.Bind) msg += Bind(s.Db, o.BindInsert);
                            if (o.Purge) msg += $"清理 {PurgeAll(s.Db)} 项。";
                            dst = bo.Save(s.Db, f, o.Version == 0 ? (DwgVersion?)null : Vs[o.Version], o.Version >= 7 ? ".dxf" : null);
                        }
                        done++; before += size; after += new FileInfo(dst).Length; log.Add(new object[] { n, "完成", msg, (int)(size / 1024), (int)(new FileInfo(dst).Length / 1024), dst });
                        if (msg.Contains("没绑定")) notes.Add(n + "：" + msg);
                    }
                    catch (Exception ex) { _kit.Log(n + " " + ex); notes.Add($"{n}：没处理成，{ex.Message}"); log.Add(new object[] { n, "没处理成", ex.Message, "", "", f }); }
                }
            if (log.Count > 0) try { Directory.CreateDirectory(bo.OutDir); XlsxLite.Write(Files.Free(Path.Combine(bo.OutDir, "处理记录.xlsx")), SaveXlsx.Sheet("处理记录", new[] { "图纸", "结果", "说明", "原来 KB", "现在 KB", "文件" }, log)); } catch { }
            if (_ui && done > 0) try { System.Diagnostics.Process.Start("explorer.exe", "\"" + bo.OutDir + "\""); } catch { }
            return Say($"处理了 {done} 张图，{before / 1024.0 / 1024:0.0} MB 变成 {after / 1024.0 / 1024:0.0} MB。" + (skip > 0 ? $"{skip} 张不用改。" : "") + $"\n{(o.InPlace ? "原图备份" : "处理好的图")}和处理记录在：{bo.OutDir}" + Tail(notes));
        }

        static IEnumerable<string> Walk(string dir)
        {
            string[] fs, ds; try { fs = Directory.GetFiles(dir); ds = Directory.GetDirectories(dir); } catch { yield break; }
            foreach (var f in fs) yield return f;
            foreach (var d in ds) if (!Path.GetFileName(d).StartsWith("THL-", StringComparison.Ordinal)) foreach (var f in Walk(d)) yield return f;
        }

        static string Tail(List<string> l) => l.Count == 0 ? "" : "\n\n" + string.Join("\n", l.Take(15)) + (l.Count > 15 ? $"\n……还有 {l.Count - 15} 条" : "");

        static string Bind(Database db, bool insert)
        {
            db.ResolveXrefs(true, false); var ok = new ObjectIdCollection(); var miss = new List<string>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (!b.IsFromExternalReference || b.IsDependent) continue;
                    if (b.XrefStatus == XrefStatus.Resolved) ok.Add(id); else miss.Add(b.Name);
                }
                tr.Commit();
            }
            if (ok.Count > 0) db.BindXrefs(ok, insert);
            return (ok.Count > 0 ? $"绑定了 {ok.Count} 个参照。" : "") + (miss.Count > 0 ? $"有 {miss.Count} 个参照找不到或已卸载，没绑定（{string.Join("、", miss.Take(5))}）。" : "");
        }

        /// <summary>反复清理到没有可清的为止：符号表，加上表格、引线样式和材质这些字典。</summary>
        static int PurgeAll(Database db)
        {
            int total = 0;
            for (int pass = 0; pass < 10; pass++)
            {
                var ids = new ObjectIdCollection();
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    foreach (var t in new[] { db.BlockTableId, db.LayerTableId, db.TextStyleTableId, db.LinetypeTableId, db.DimStyleTableId, db.RegAppTableId }) foreach (ObjectId id in (SymbolTable)tr.GetObject(t, OpenMode.ForRead)) { var r = (SymbolTableRecord)tr.GetObject(id, OpenMode.ForRead); if (!r.IsDependent && !(r is BlockTableRecord b && b.IsFromExternalReference)) ids.Add(id); }
                    foreach (var d in new[] { db.TableStyleDictionaryId, db.MLeaderStyleDictionaryId, db.MLStyleDictionaryId, db.MaterialDictionaryId }) if (!d.IsNull) foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(d, OpenMode.ForRead)) if (e.Key != "Standard" && e.Key != "STANDARD" && e.Key != "ByLayer" && e.Key != "ByBlock" && e.Key != "Global") ids.Add(e.Value);
                    tr.Commit();
                }
                foreach (var cur in new[] { db.Tablestyle, db.MLeaderstyle, db.CmlstyleID }) if (ids.Contains(cur)) ids.Remove(cur);
                db.Purge(ids); if (ids.Count == 0) break; int n = 0;
                using (var tr = db.TransactionManager.StartTransaction()) { foreach (ObjectId id in ids) try { tr.GetObject(id, OpenMode.ForWrite).Erase(); n++; } catch { } tr.Commit(); }
                total += n; if (n == 0) break;
            }
            return total;
        }

        // ---------------------------------------------------------------- 合并
        string Merge(BatchForm o)
        {
            var db = _doc.Database; var p = _doc.Editor.GetPoint($"\n点第一张图左下角放在哪里（共 {o.Files.Count} 张，从左到右排）："); if (p.Status != PromptStatus.OK) return "已取消。";
            var at = p.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem); double x = at.X; int n = 0; var bad = new List<string>();
            using (new Busy(_doc)) using (_doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var sp = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForWrite);
                foreach (var f in o.Files)
                    try
                    {
                        using (var s = new Database(false, true))
                        {
                            s.ReadDwgFile(f, FileOpenMode.OpenForReadAndAllShare, true, ""); s.CloseInput(true);
                            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead); var bn = Files.Safe(Path.GetFileNameWithoutExtension(f)).Replace(';', '_').Replace(',', '_').Replace('=', '_').Replace('`', '_'); var nm = bn; for (int k = 2; bt.Has(nm); k++) nm = bn + "(" + k + ")";
                            var b = new BlockReference(Point3d.Origin, db.Insert(nm, s, true)); var id = Draw.Add(sp, tr, b);
                            Extents3d e; try { e = b.GeometricExtents; } catch { b.Erase(); bad.Add(Path.GetFileName(f) + "：模型空间是空的"); continue; }
                            b.Position = new Point3d(x - e.MinPoint.X, at.Y - e.MinPoint.Y, 0); x += (e.MaxPoint.X - e.MinPoint.X) * 1.05; n++;
                        }
                    }
                    catch (Exception ex) { bad.Add($"{Path.GetFileName(f)}：{ex.Message}"); }
                tr.Commit();
            }
            return Say($"合并了 {n} 张图，每张是一个图块，要改里面的内容可以炸开。可以按 Ctrl+Z 撤销。布局没有带过来。" + Tail(bad));
        }
    }
}
