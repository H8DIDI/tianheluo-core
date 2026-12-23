// 天河落 · 图块库（block-lib）：把自己常用的图块攒成库，看着缩略图挑。库就是普通文件夹加 DWG，放共享盘大家都能用。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.BlockLib
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "block-lib"; protected override string Name => "图块库"; protected override string Note => "库就是普通文件夹，里面放 DWG。放到共享盘，大家都能用。";
        static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "图块库"); static string Root(Vals v) { var d = v.S("d").Trim(); if (d == "") Directory.CreateDirectory(d = Default); if (!Directory.Exists(d)) throw new ToolMsg("找不到图块库文件夹：" + d); return d; } const string DH = "空着用「文档\\KaifaTools\\图块库」";

        // ---------------------------------------------------------------- 缩略图
        /// <summary>把图块内容抄成简单图形，嵌套的图块也展开。</summary>
        static void Grab(Transaction tr, BlockTableRecord b, Matrix3d m, Sketch s, int depth)
        {
            foreach (ObjectId id in b)
            {
                if (s.Items.Count > 3000) return; if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || !e.Visible) continue; try
                {
                    if (e is BlockReference r) { if (depth < 5) Grab(tr, (BlockTableRecord)tr.GetObject(r.BlockTableRecord, OpenMode.ForRead), m * r.BlockTransform, s, depth + 1); }
                    else if (e is Curve c && !(e is Ray) && !(e is Xline)) { var p = Points(c).Select(q => q.TransformBy(m)).ToList(); if (p.Count > 1) s.Poly(Flat(p), c.Closed); }
                    else if (e is AttributeDefinition) { }
                    else if (e is DBText t) { var p = t.Position.TransformBy(m); s.Text(t.TextString, p.X, p.Y, t.Height * m.GetScale()); }
                }
                catch (Autodesk.AutoCAD.Runtime.Exception) { }
            }
        }
        Bitmap Thumb(string f)
        {
            var png = LibRules.ThumbOf(f); try { if (File.Exists(png) && File.GetLastWriteTimeUtc(png) >= File.GetLastWriteTimeUtc(f)) using (var ms = new MemoryStream(File.ReadAllBytes(png))) using (var b = new Bitmap(ms)) return new Bitmap(b); } catch (Exception x) when (x is IOException || x is ArgumentException) { }
            try { using (var d = new SideDb(f, false)) using (var tr = d.Db.TransactionManager.StartOpenCloseTransaction()) { var s = new Sketch(); Grab(tr, (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(d.Db), OpenMode.ForRead), Matrix3d.Identity, s, 0); var b = LibRules.Render(s, 96); Keep(b, png); return b; } } catch (Exception x) { Set.Log("缩略图 " + f + " " + x.Message); return null; }
        }
        static void Keep(Bitmap b, string png) { try { var d = Directory.CreateDirectory(Path.GetDirectoryName(png)); d.Attributes |= FileAttributes.Hidden; b.Save(png, ImageFormat.Png); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException || x is System.Runtime.InteropServices.ExternalException) { } }      // 只读的共享盘存不了就算了

        // ---------------------------------------------------------------- 放
        ObjectId Define(string file, out bool had) { var name = SymbolUtilityServices.RepairSymbolName(Path.GetFileNameWithoutExtension(file), false); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) { var bt = (BlockTable)tr.GetObject(Db.BlockTableId, OpenMode.ForRead); had = bt.Has(name); if (had) return bt[name]; } using (Doc.LockDocument()) using (var d = new SideDb(file, false)) return Db.Insert(name, d.Db, true); }
        ObjectId Put(Transaction tr, BlockTableRecord sp, ObjectId def, Point3d p, double k, double a)
        {
            var r = new BlockReference(p, def); r.SetDatabaseDefaults(Db); r.ScaleFactors = new Scale3d(k); r.Rotation = a; var id = sp.AppendEntity(r); tr.AddNewlyCreatedDBObject(r, true); var b = (BlockTableRecord)tr.GetObject(def, OpenMode.ForRead); if (b.HasAttributeDefinitions) foreach (ObjectId i in b) if (tr.GetObject(i, OpenMode.ForRead) is AttributeDefinition d && !d.Constant) { var t = new AttributeReference(); t.SetAttributeFromBlock(d, r.BlockTransform); t.TextString = d.TextString; r.AttributeCollection.AppendAttribute(t); tr.AddNewlyCreatedDBObject(t, true); } return id;
        }
        string Browse(Vals v)
        {
            if (Quiet) throw new ToolMsg("这一项要开窗口挑，不能用命令行方式。"); var w = new LibForm(Set.Get("root") is var r0 && r0.Length > 0 && v.S("d").Trim() == "" && Directory.Exists(r0) ? r0 : Root(v), Thumb) { Scale = Ui1("k", 1), Angle = Ui1("a", 0), Many = Set.Get("m", "1") == "1", Ask = Set.Get("q") == "1", Query = Set.Get("find") }; int n = 0; string last = "";
            while (true)
            {
                using (var f = w.Create(Title)) if (Ui.Show(f, Id + "-pick") != DialogResult.OK) break; Set.Set("root", w.Root); Set.Set("k", w.Scale); Set.Set("a", w.Angle); Set.Set("m", w.Many ? 1 : 0); Set.Set("q", w.Ask ? 1 : 0); Set.Set("find", w.Query); Set.Save(); ObjectId def; bool had; try { def = Define(w.Picked, out had); } catch (Exception x) when (x is Autodesk.AutoCAD.Runtime.Exception || x is IOException) { MessageBox.Show("这个图块读不了：" + x.Message, Title); continue; }
                last = Path.GetFileNameWithoutExtension(w.Picked); if (had) Ed.WriteMessage($"\n图里已经有「{last}」，用的是图里那个。"); while (Try(() => At($"点放「{last}」的位置（回车换一个）"), out var p)) { double a = w.Angle * Math.PI / 180; if (w.Ask) { var o = new PromptAngleOptions("\n转角：") { BasePoint = p.TransformBy(Ed.CurrentUserCoordinateSystem.Inverse()), UseBasePoint = true, DefaultValue = a, UseDefaultValue = true }; var g = Ed.GetAngle(o); if (g.Status != PromptStatus.OK) break; a = g.Value; } Tx((tr, sp) => { Put(tr, sp, def, p, w.Scale, a); return ""; }); n++; if (!w.Many) break; }
            }
            return n == 0 ? "" : $"放了 {n} 个。";
        }
        double Ui1(string k, double d) => double.TryParse(Set.Get(k), System.Globalization.NumberStyles.Float, Args.IC, out var v) && v != 0 ? v : d;

        // ---------------------------------------------------------------- 存
        string Save(Vals v)
        {
            var dir = Path.Combine(Root(v), v.S("sub").Trim()); Directory.CreateDirectory(dir); HashSet<ObjectId> defs; if (v.I("w") == 0) { var ids = Pick("选要存进库的图块", "INSERT"); using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) defs = new HashSet<ObjectId>(ids.Select(i => (BlockReference)tr.GetObject(i, OpenMode.ForRead)).Select(b => b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord)); } else using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) defs = new HashSet<ObjectId>(((BlockTable)tr.GetObject(Db.BlockTableId, OpenMode.ForRead)).Cast<ObjectId>());
            int n = 0, skip = 0; var names = new List<string>(); foreach (var id in defs)
            {
                Bitmap pic; string name; using (var tr = Db.TransactionManager.StartOpenCloseTransaction()) { var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead); if (b.IsLayout || b.IsAnonymous || b.IsFromExternalReference || b.IsDependent || b.Name.StartsWith("_") || b.Name.StartsWith("*")) { skip++; continue; } name = b.Name; var s = new Sketch(); Grab(tr, b, Matrix3d.Identity, s, 0); pic = LibRules.Render(s, 96); }
                using (pic) { var f = Path.Combine(dir, Files.Safe(name) + ".dwg"); if (File.Exists(f)) { if (v.I("same") == 0) { skip++; continue; } if (v.I("same") == 2) f = Files.Free(f); } using (var d = Db.Wblock(id)) d.SaveAs(f, BatchOut.Keep(Db)); Keep(pic, LibRules.ThumbOf(f)); n++; names.Add(name); }
            }
            return $"存了 {n} 个到\n{dir}" + (skip > 0 ? $"\n跳过 {skip} 个（库里已有、匿名块或外部参照）。" : "");
        }

        // ---------------------------------------------------------------- 目录图
        string Sheet1(Vals v)
        {
            var dir = Path.Combine(Root(v), v.S("sub").Trim()); if (!Directory.Exists(dir)) throw new ToolMsg("没有这个文件夹：" + dir); var fs = Directory.GetFiles(dir, "*.dwg", v.B("all") ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList(); if (fs.Count == 0) throw new ToolMsg("文件夹里没有 DWG。"); if (fs.Count > 1000) throw new ToolMsg($"有 {fs.Count} 个，太多了，换小一点的文件夹。"); var o = At("点目录图左上角"); double w = v.N("w"), h = v.N("h"); int per = v.I("p"), i = 0; var bad = new List<string>(); var defs = new List<(string, ObjectId)>(); foreach (var f in fs) try { defs.Add((Path.GetFileNameWithoutExtension(f), Define(f, out _))); } catch (Exception x) when (x is Autodesk.AutoCAD.Runtime.Exception || x is IOException) { bad.Add(Path.GetFileName(f)); }
            return Tx((tr, sp) => { var s = new Sketch(); s.On("THL-图块目录", 8); foreach (var (n, def) in defs) { var c = LibRules.Cell(i++, per, w, w + h * 3); s.Rect(c.X, c.Y, w, w + h * 3); s.Text(n, c.X + w / 2, c.Y + h, h, 1); var r = (BlockReference)tr.GetObject(Put(tr, sp, def, o, 1, 0), OpenMode.ForWrite); try { var x = r.GeometryExtentsBestFit(); double k = w * .84 / Math.Max(1e-9, Math.Max(x.MaxPoint.X - x.MinPoint.X, x.MaxPoint.Y - x.MinPoint.Y)); if (v.B("one")) k = Math.Min(k, 1); r.TransformBy(Matrix3d.Scaling(k, o)); var m = o + ((x.MinPoint - o) + (x.MaxPoint - o)) * (k / 2); r.TransformBy(Matrix3d.Displacement(new Point3d(o.X + c.X + w / 2, o.Y + c.Y + h * 3 + w / 2, o.Z) - m)); } catch (Autodesk.AutoCAD.Runtime.Exception) { r.Erase(); } } Put(tr, sp, s, o); return $"目录画好了，{defs.Count} 个图块。" + (bad.Count > 0 ? "\n读不了的：" + string.Join("、", bad) : ""); });
        }

        protected override void Define()
        {
            Add("put", "挑图块放到图上", "打开图块库，看缩略图、搜名字，双击放到图上。带属性的图块会带出默认内容。", Browse).Folder("d", "图块库文件夹", DH);
            Add("save", "把图块存进库", "选图上的图块，每种存成一个 DWG，缩略图一起做好。也可以把这张图里的图块全存进去。", Save).Folder("d", "图块库文件夹", DH).Text("sub", "放进哪个子文件夹", "", "比如 给排水\\阀门，没有会新建").Choice("w", "存哪些", new[] { "在图上选", "这张图里全部" }).Choice("same", "库里已经有同名的", new[] { "跳过", "换成新的", "都留着，加编号" });
            Add("sheet", "画图块目录", "把一个文件夹里的图块排成表，带名字，打印出来就是图例。", Sheet1).Folder("d", "图块库文件夹", DH).Text("sub", "哪个子文件夹", "", "空着就是最上层").Bool("all", "连下面的子文件夹一起", false).Num("w", "格子宽", 2000, 0.001).Num("p", "一排几个", 6, 1, 200).Num("h", "字高", 150, 0.001).Bool("one", "小图块不放大", false);
        }
    }
}
