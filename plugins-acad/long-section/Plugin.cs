// 天河落 · 管道纵断面（long-section）：照 Excel 画纵断面图。
// 参数（THLRUN long-section?k=v;...）：file=<xlsx> [sheet=表名] [h=500] [v=100] [unit=1] [text=3] [max=0] [title=图名] [x=0] [y=0]
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.LongSec
{
    public class Plugin
    {
        const string Title = "天河落 · 管道纵断面", App = "THL_LONGSEC";
        readonly Kit _kit = new Kit("long-section"); Document _doc; Database _db;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "管道纵断面：请先打开一张图。";
            _doc = doc; _db = doc.Database; var ui = args == null || args.Count == 0;
            if (ui && Ui.IsConsole) return "管道纵断面：无界面运行时需要参数 file=<xlsx>。";
            try { return "管道纵断面：" + (ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (ui) MessageBox.Show("没画成，图没有改动：" + ex.Message, Title);
                return "管道纵断面出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var f = new ProfForm { FileName = Args.S(a, "file") }; f.O.H = Args.D(a, "h", 500); f.O.V = Args.D(a, "v", 100); f.O.Unit = Args.D(a, "unit", 1); f.O.Text = Args.D(a, "text", 3); f.O.MaxLen = Args.D(a, "max", 0); f.O.Title = Args.S(a, "title");
            var b = XlsxLite.Read(f.FileName); f.Load(b, Args.S(a, "sheet", b.Sheets[0].Name)); if (!f.Data.Ok) return "表里有要改的地方：" + string.Join(" ", f.Data.Errors); f.Prims = ProfRules.Layout(f.Data, f.O);
            return Put(f, new Point3d(Args.D(a, "x", 0), Args.D(a, "y", 0), 0), Find(f.Key).ids);
        }

        string Interactive()
        {
            double D(string k, double d) => double.TryParse(_kit.Get(k), System.Globalization.NumberStyles.Float, Args.IC, out var v) && v > 0 ? v : d;
            var f = new ProfForm { FileName = _kit.Get("file"), SheetName = _kit.Get("sheet"), Drawn = k => Find(k).ids.Count > 0 }; f.O.H = D("h", 500); f.O.V = D("v", 100); f.O.Unit = D("unit", 1); f.O.Text = D("text", 3); f.O.MaxLen = D("max", 0); f.O.Cover = _kit.Get("cover", "1") == "1"; f.O.MmCoord = _kit.Get("mm") == "1"; f.O.Title = _kit.Get("title");
            using (var w = f.Create()) if (Ui.Show(w, "long-section") != DialogResult.OK) return "已关闭。";
            foreach (var (k, v) in new (string, object)[] { ("file", f.FileName), ("sheet", f.SheetName), ("h", f.O.H), ("v", f.O.V), ("unit", f.O.Unit), ("text", f.O.Text), ("max", f.O.MaxLen), ("cover", f.O.Cover ? 1 : 0), ("mm", f.O.MmCoord ? 1 : 0), ("title", f.O.Title) }) _kit.Set(k, v);
            _kit.Save(); var old = f.Replace ? Find(f.Key) : (new List<ObjectId>(), (Point3d?)null); Point3d at;
            if (old.Item2 != null) at = old.Item2.Value; else { var r = _doc.Editor.GetPoint("\n点纵断面放在哪里（左上角）："); if (r.Status != PromptStatus.OK) return "已取消。"; at = r.Value.TransformBy(_doc.Editor.CurrentUserCoordinateSystem); }
            var s = Put(f, at, old.Item1); _kit.Log(s); return s;
        }

        // 图上这份表画过的纵断面：对象和当时的插入点
        (List<ObjectId> ids, Point3d? at) Find(string key)
        {
            var l = new List<ObjectId>(); Point3d? at = null;
            using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForRead))
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue; var t = Draw.TagOf(e, App); if (t == null) continue; var p = t.Split('|'); if (p.Length < 3 || p[2] != Short(key)) continue; l.Add(id);
                    if (at == null && double.TryParse(p[0], System.Globalization.NumberStyles.Float, Args.IC, out var x) && double.TryParse(p[1], System.Globalization.NumberStyles.Float, Args.IC, out var y)) at = new Point3d(x, y, 0);
                }
                tr.Commit();
            }
            return (l, at);
        }
        static string Short(string k) { k = k.Replace("|", "_"); return k.Length > 150 ? k.Substring(k.Length - 150) : k; }

        string Put(ProfForm f, Point3d at, List<ObjectId> old)
        {
            var colors = new Dictionary<string, short> { [ProfRules.LGround] = 3, [ProfRules.LPipe] = 4, [ProfRules.LWell] = 2, [ProfRules.LTable] = 8, [ProfRules.LText] = 7, [ProfRules.LCross] = 6 }; var k = f.O.Unit; double x0 = f.Prims.Min(p => p.Pts.Where((_, i) => i % 2 == 0).Min()), y1 = f.Prims.Max(p => p.Pts.Where((_, i) => i % 2 == 1).Max()); Extents3d ext = new Extents3d(); var any = false;
            using (new Busy(_doc)) using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction())
            {
                foreach (var id in old) tr.GetObject(id, OpenMode.ForWrite, false, true).Erase(); Draw.RegApp(_db, tr, App); var lay = f.Prims.Select(p => p.Layer).Distinct().ToDictionary(n => n, n => Draw.Layer(_db, tr, n, colors[n])); var sp = (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForWrite); var tag = at.X.ToString("R", Args.IC) + "|" + at.Y.ToString("R", Args.IC) + "|" + Short(f.Key);
                Point3d P(double x, double y) => new Point3d(at.X + (x - x0) * k, at.Y + (y - y1) * k, 0);
                foreach (var p in f.Prims)
                {
                    Entity e;
                    if (p.Text != null)
                    {
                        if (p.Text.Length == 0) continue; var c = P(p.Pts[0], p.Pts[1]); var t = new DBText(); t.SetDatabaseDefaults(_db); t.TextStyleId = _db.Textstyle; t.Height = p.H * k; t.TextString = p.Text; t.Rotation = p.Rot; t.HorizontalMode = p.Align == 0 ? TextHorizontalMode.TextLeft : p.Align == 1 ? TextHorizontalMode.TextCenter : TextHorizontalMode.TextRight; t.VerticalMode = TextVerticalMode.TextVerticalMid; t.AlignmentPoint = c; e = t;
                    }
                    else { var q = new Polyline(); for (int i = 0; i + 1 < p.Pts.Count; i += 2) { var c = P(p.Pts[i], p.Pts[i + 1]); q.AddVertexAt(i / 2, new Point2d(c.X, c.Y), 0, 0, 0); } q.Closed = p.Closed; if (p.Layer == ProfRules.LPipe) q.ConstantWidth = 0.4 * k; e = q; }
                    e.LayerId = lay[p.Layer]; Draw.Add(sp, tr, e, App, tag); try { if (any) ext.AddExtents(e.GeometricExtents); else { ext = e.GeometricExtents; any = true; } } catch { }
                }
                tr.Commit();
            }
            try { if (any && !Ui.IsConsole) { var c = (Layout)null; using (var tr = _db.TransactionManager.StartOpenCloseTransaction()) { c = (Layout)tr.GetObject(((BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForRead)).LayoutId, OpenMode.ForRead); ViewUtil.Zoom(_doc, c.ModelType ? "" : c.LayoutName, ext.MinPoint.X, ext.MinPoint.Y, ext.MaxPoint.X, ext.MaxPoint.Y, 1.1); } } } catch { }
            return $"{f.Data.Nodes.Count} 口井的纵断面{(old.Count > 0 ? "已替换" : "画好了")}，在「THL-纵断」开头的图层里，可以按 Ctrl+Z 撤销。" + (f.Data.Notes.Count > 0 ? $"有 {f.Data.Notes.Count} 条提示请核对。" : "");
        }
    }
}
