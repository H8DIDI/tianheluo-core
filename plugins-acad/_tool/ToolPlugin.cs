// 天河落 · AutoCAD 工具框架：插件只写「有哪些功能、要什么参数、怎么做」，窗口、存参数、命令行运行、出错处理都在这里。
// 命令行：THLRUN <插件>?do=功能编号;参数=值;...  （没写的参数用默认值；要在图上点选的功能不能这样跑）
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad
{
    public abstract class ToolPlugin
    {
        protected abstract string Id { get; } protected abstract string Name { get; } protected virtual string Note => "做完可以按 Ctrl+Z 撤销。试用版，请先在图纸副本上试。"; protected abstract void Define();
        protected Document Doc; protected Database Db; protected Editor Ed; protected bool Quiet; readonly List<Act> _acts = new List<Act>(); Kit _kit; internal Kit Set => _kit;
        protected string Title => "天河落 · " + Name;
        protected Act Add(string id, string name, string intro, Func<Vals, string> run) { var a = new Act { Id = id, Name = name, Intro = intro, Run = run }; _acts.Add(a); return a; }
        public IList<Act> Acts { get { if (_acts.Count == 0) Define(); return _acts; } }

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return Name + "：请先打开一张图。"; Doc = doc; Db = doc.Database; Ed = doc.Editor; _kit = new Kit(Id); Quiet = args != null && args.Count > 0; if (!Quiet && Ui.IsConsole) return Name + "：无界面运行时需要参数 do=，可以写 " + string.Join("、", Acts.Select(a => a.Id)) + "。";
            Act act = null; try
            {
                Vals v; if (Quiet) { act = Acts.FirstOrDefault(a => a.Id == Args.S(args, "do")); if (act == null) return Name + "：do= 要写 " + string.Join("、", Acts.Select(a => a.Id)) + "。"; v = act.Defaults(_ => null); foreach (var f in act.F) if (args.TryGetValue(f.Key, out var s)) v.D[f.Key] = f.Kind == "files" ? s.Replace('|', '\n') : f.Kind == "open" || f.Kind == "dir" ? s : s.Replace("\\n", "\n"); var e = act.Check(v); if (e != null) return Name + "：" + e; }
                else { var w = new ToolForm(Title, Note, Acts, k => _kit.Values.TryGetValue(k, out var x) ? x : null) { First = _kit.Get("last"), Id = Id }; using (var f = w.Create()) if (Ui.Show(f, Id) != DialogResult.OK || w.Picked == null) return Name + "：已关闭。"; act = w.Picked; v = w.V; foreach (var p in w.All) foreach (var q in p.Value.D) _kit.Set(p.Key + "." + q.Key, q.Value); _kit.Set("last", act.Id); _kit.Save(); }
                string r; using (new Busy(doc)) r = act.Run(v); _kit.Log(act.Name + "：" + r.Replace("\n", " ")); if (!Quiet && r.Length > 0) MessageBox.Show(r, Title); return Name + "：" + r;
            }
            catch (OperationCanceledException) { return Name + "：已取消。"; }
            catch (ToolMsg ex) { if (!Quiet) MessageBox.Show(ex.Message, Title); return Name + "：" + ex.Message; }
            catch (Exception ex) when (ex.GetType().Name == "KitException") { if (!Quiet) MessageBox.Show(ex.Message, Title); return Name + "：" + ex.Message; }
            catch (Exception ex) { _kit.Log("出错 " + act?.Id + " " + ex); if (!Quiet) MessageBox.Show("没做完，这一步没有改动图纸：" + ex.Message, Title); return Name + "出错：" + ex.Message; }
        }

        // ---------------------------------------------------------------- 选取
        /// <summary>选对象。kinds 是 DXF 类型，如 "LINE,ARC"，空 = 都行。命令行方式下取整张图（模型空间）的。</summary>
        protected ObjectId[] Pick(string msg, string kinds = null, bool must = true)
        {
            PromptSelectionResult r; var f = kinds == null ? null : new List<TypedValue> { new TypedValue((int)DxfCode.Start, kinds) }; if (Quiet) { f = f ?? new List<TypedValue>(); f.Add(new TypedValue((int)DxfCode.LayoutName, "Model")); r = Ed.SelectAll(new SelectionFilter(f.ToArray())); } else { var o = new PromptSelectionOptions { MessageForAdding = "\n" + msg + "：" }; r = f == null ? Ed.GetSelection(o) : Ed.GetSelection(o, new SelectionFilter(f.ToArray())); }
            if (r.Status == PromptStatus.OK) return r.Value.GetObjectIds(); if (must) { if (Quiet) throw new ToolMsg("图里没有合适的对象。"); throw new OperationCanceledException(); } return new ObjectId[0];
        }
        /// <summary>点一点，返回世界坐标。命令行方式下是原点。</summary>
        protected Point3d At(string msg, Point3d? from = null) { if (Quiet) return Point3d.Origin; var o = new PromptPointOptions("\n" + msg + "："); if (from is Point3d b) { o.BasePoint = b.TransformBy(Ed.CurrentUserCoordinateSystem.Inverse()); o.UseBasePoint = true; } var r = Ed.GetPoint(o); if (r.Status != PromptStatus.OK) throw new OperationCanceledException(); return r.Value.TransformBy(Ed.CurrentUserCoordinateSystem); }
        protected bool Try(Func<Point3d> f, out Point3d p) { try { p = f(); return true; } catch (OperationCanceledException) { p = Point3d.Origin; return false; } }
        protected ObjectId One(string msg, params Type[] kinds) { if (Quiet) throw new ToolMsg("这一项要在图上点选，不能用命令行方式。"); var o = new PromptEntityOptions("\n" + msg + "："); if (kinds.Length > 0) { o.SetRejectMessage("\n这种对象不行，换一个。"); foreach (var k in kinds) o.AddAllowedClass(k, false); } var r = Ed.GetEntity(o); if (r.Status != PromptStatus.OK) throw new OperationCanceledException(); return r.ObjectId; }

        // ---------------------------------------------------------------- 改图
        protected string Tx(Func<Transaction, BlockTableRecord, string> f) { string s; using (Doc.LockDocument()) using (var tr = Db.TransactionManager.StartTransaction()) { s = f(tr, (BlockTableRecord)tr.GetObject(Db.CurrentSpaceId, OpenMode.ForWrite)); tr.Commit(); } return s; }
        protected static bool Locked(Transaction tr, Entity e) => ((LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead)).IsLocked;
        /// <summary>把图形清单画到图上。返回画了几个；group 不为空时编成一组，点一个就选中全部。</summary>
        protected int Put(Transaction tr, BlockTableRecord sp, Sketch s, Point3d at, double scale = 1, string group = null)
        {
            var ids = new ObjectIdCollection(); var lay = new Dictionary<string, ObjectId>(); var lts = (LinetypeTable)tr.GetObject(Db.LinetypeTableId, OpenMode.ForRead); foreach (var i in s.Items)
            {
                if (!lay.TryGetValue(i.Layer, out var lid)) lay[i.Layer] = lid = Draw.Layer(Db, tr, i.Layer, i.Color); Point3d P(Pt p, double z = 0) => new Point3d(at.X + p.X * scale, at.Y + p.Y * scale, at.Z + z); Entity e; if (i.Kind == Item.K.Circle) e = new Circle(P(i.P[0], i.Z), Vector3d.ZAxis, i.R * scale); else if (i.Kind == Item.K.Point) e = new DBPoint(P(i.P[0], i.Z)); else if (i.Kind == Item.K.Text)
                {
                    if (i.Text.Length == 0) continue; var t = new DBText { TextString = i.Text, Height = Math.Max(1e-6, i.H * scale), Rotation = i.Angle * Math.PI / 180, TextStyleId = Db.Textstyle }; t.SetDatabaseDefaults(Db); t.TextStyleId = Db.Textstyle; t.Height = Math.Max(1e-6, i.H * scale); var p = P(i.P[0], i.Z); if (i.Align == 0) t.Position = p; else { t.HorizontalMode = i.Align % 3 == 0 ? TextHorizontalMode.TextLeft : i.Align % 3 == 1 ? TextHorizontalMode.TextCenter : TextHorizontalMode.TextRight; t.VerticalMode = i.Align >= 3 ? TextVerticalMode.TextVerticalMid : TextVerticalMode.TextBase; t.AlignmentPoint = p; t.AdjustAlignment(Db); } e = t;
                }
                else if (i.Zs != null) { var c = new Point3dCollection(); for (int k = 0; k < i.P.Count; k++) c.Add(P(i.P[k], i.Zs[k])); e = new Polyline3d(Poly3dType.SimplePoly, c, i.Closed); }
                else if (i.P.Count == 2 && !i.Closed && i.Width == 0 && Math.Abs(i.P[0].B) < 1e-12) e = new Line(P(i.P[0], i.Z), P(i.P[1], i.Z)); else { var q = new Polyline(i.P.Count); for (int k = 0; k < i.P.Count; k++) q.AddVertexAt(k, new Point2d(at.X + i.P[k].X * scale, at.Y + i.P[k].Y * scale), i.P[k].B, i.Width * scale, i.Width * scale); q.Closed = i.Closed; q.Elevation = at.Z + i.Z; e = q; }
                e.LayerId = lid; e.ColorIndex = 256; if (i.LineType.Length > 0 && lts.Has(i.LineType)) e.LinetypeId = lts[i.LineType]; var id = sp.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true);
                if (i.Kind == Item.K.Fill) { var h = new Hatch(); h.SetDatabaseDefaults(Db); var hid = sp.AppendEntity(h); tr.AddNewlyCreatedDBObject(h, true); h.LayerId = lid; h.SetHatchPattern(HatchPatternType.PreDefined, "SOLID"); h.Associative = false; h.AppendLoop(HatchLoopTypes.External, new ObjectIdCollection { id }); h.EvaluateHatch(true); e.Erase(); id = hid; } ids.Add(id);
            }
            if (group != null && ids.Count > 1) { var gd = (DBDictionary)tr.GetObject(Db.GroupDictionaryId, OpenMode.ForWrite); var g = new Group(group, true); gd.SetAt("*", g); tr.AddNewlyCreatedDBObject(g, true); g.Append(ids); } return ids.Count;
        }
        /// <summary>点位置再画出来，是最常用的一套。</summary>
        protected string Place(Sketch s, string what, double scale = 1) { if (s.Items.Count == 0) throw new ToolMsg("没有可以画的内容。"); var p = At("点放在哪里（左下角）"); var b = s.Box(); return Tx((tr, sp) => $"{what}画好了，{Put(tr, sp, s, new Point3d(p.X - b[0] * scale, p.Y - b[1] * scale, p.Z), scale, what)} 个对象，编成了一组。"); }

        // ---------------------------------------------------------------- 读图
        /// <summary>曲线变成点；弧按 tol 展开。</summary>
        protected static List<Point3d> Points(Curve c, double tol = 0)
        {
            var r = new List<Point3d>(); if (c is Polyline p) { for (int i = 0; i < p.NumberOfVertices; i++) { r.Add(p.GetPoint3dAt(i)); var b = i < p.NumberOfVertices - 1 || p.Closed ? p.GetBulgeAt(i) : 0; if (Math.Abs(b) > 1e-9) { int n = Seg(4 * Math.Atan(Math.Abs(b)), p.GetArcSegmentAt(i).Radius, tol); for (int k = 1; k < n; k++) r.Add(p.GetPointAtParameter(i + (double)k / n)); } } return r; }
            if (c is Line l) return new List<Point3d> { l.StartPoint, l.EndPoint }; if (c is Polyline3d q) { using (var tr = q.Database.TransactionManager.StartOpenCloseTransaction()) foreach (ObjectId v in q) r.Add(((PolylineVertex3d)tr.GetObject(v, OpenMode.ForRead)).Position); return r; } double a = c.StartParam, z = c.EndParam; int m = c is Arc k1 ? Seg(k1.TotalAngle, k1.Radius, tol) : c is Circle k2 ? Seg(Math.PI * 2, k2.Radius, tol) : 100; for (int i = 0; i <= m - (c.Closed ? 1 : 0); i++) r.Add(c.GetPointAtParameter(a + (z - a) * i / m)); return r;
        }
        static int Seg(double ang, double r, double tol) => Math.Max(2, tol > 0 && tol < r ? (int)Math.Ceiling(ang / (2 * Math.Acos(1 - tol / r))) : (int)Math.Ceiling(ang / 0.13));
        protected static List<Pt> Flat(IEnumerable<Point3d> p) => p.Select(q => new Pt(q.X, q.Y)).ToList();
        /// <summary>数字文字，比如高程点旁边的 45.32；读不出返回 null。</summary>
        protected static double? NumOf(string s) { var m = System.Text.RegularExpressions.Regex.Match(s ?? "", @"[-+]?\d+(\.\d+)?"); return m.Success ? double.Parse(m.Value, Args.IC) : (double?)null; }
        protected static string SaveTo(string filter, string name) { if (Ui.IsConsole) throw new ToolMsg("要选保存位置，不能用命令行方式。"); using (var d = new SaveFileDialog { Filter = filter, FileName = Files.Safe(name) }) return d.ShowDialog() == DialogResult.OK ? d.FileName : throw new OperationCanceledException(); }
        internal void SaveXlsx(string file, params XlsxLite.OutSheet[] sheets) => XlsxLite.Write(file, sheets);
        internal static XlsxLite.OutSheet Sheet(string name, IEnumerable<object[]> rows) { var o = new XlsxLite.OutSheet { Name = name }; foreach (var r in rows) o.Rows.Add(r.ToList()); return o; }
        /// <summary>数字文字在 Excel 里存成数字。</summary>
        internal static XlsxLite.OutSheet Sheet(string name, IEnumerable<string[]> rows) => Sheet(name, rows.Select((r, i) => r.Select(c => i > 0 && double.TryParse(c, System.Globalization.NumberStyles.Float, Args.IC, out var d) && !(c.Length > 1 && c[0] == '0' && c[1] != '.') ? (object)d : c ?? "").ToArray()));
        /// <summary>结果表：画到图上、存 Excel 或都要（参数由 Act.Out 加）。</summary>
        protected string Table(Vals v, string title, IList<string[]> rows)
        {
            int m = v.I("out"); var r = $"{title}：{rows.Count - 1} 行。"; if (m != 1) { var s = new Sketch(); s.On("THL-表格", 7); double h = v.N("oh"); s.Text(title, 0, h * 1.2, h * 1.4); s.Table(rows, 0, 0, h); var p = At("点表格左上角"); r += "\n" + Tx((tr, sp) => { Put(tr, sp, s, p, 1, title); return "表画好了。"; }); }
            if (m != 0 && !Quiet) { try { var f = SaveTo("Excel|*.xlsx", title); SaveXlsx(f, Sheet(title, rows)); r += "\n存到 " + f; } catch (OperationCanceledException) { r += "\n没有存 Excel。"; } } return r;
        }
        /// <summary>读 Excel 第一张表（或 CSV），每行取前 cols 列，第一列空的行跳过。skip 是跳过几行表头。</summary>
        internal static List<string[]> Excel(string file, int cols, int skip, bool needFirst = true)
        {
            if (!System.IO.File.Exists(file)) throw new ToolMsg("请选 Excel 文件。"); XSheet sh; try { sh = XlsxLite.Read(file).Sheets[0]; } catch (System.IO.IOException) { throw new ToolMsg("读不了这个文件，可能正被 Excel 打开着，先关掉。"); }
            var o = new List<string[]>(); for (int r = skip; r < sh.Rows; r++) { var a = Enumerable.Range(0, Math.Min(cols, Math.Max(1, sh.Cols))).Select(c => (sh.At(r, c)?.Text ?? "").Trim()).ToArray(); if (needFirst ? a[0].Length > 0 : a.Any(x => x.Length > 0)) o.Add(a); } return o;
        }
        internal static Sketch TablePic(IList<string[]> rows, double h = 3) { var s = new Sketch(); s.On("THL-表格", 7); s.Table(rows, 0, 0, h); return s; }
    }
}
