// 天河落 · 编号与坐标（point-mark）：自动编号、坐标标注、表格导点、桩号标注。只新增对象（除非选了「改掉选中文字」「写进图块属性」），全部可撤销。
// 参数（THLRUN point-mark?k=v;...）给批处理 / 自动测试：import=<xlsx|csv> [survey=1] [factor=1] [height=3.5] [connect=1] [extra=1]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Points
{
    public class Plugin
    {
        const string Title = "天河落 · 编号与坐标", App = "THL_POINT";
        const string LayNo = "THL-编号", LayCo = "THL-坐标", LaySym = "THL-井位", LayPar = "THL-参数", LaySt = "THL-桩号";
        readonly Kit _kit = new Kit("point-mark");
        Document _doc; Database _db; Editor _ed; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "编号与坐标：请先打开图纸。";
            _doc = doc; _db = doc.Database; _ed = doc.Editor; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "编号与坐标：无界面运行时需要参数 import=<表格>。";
            try { return "编号与坐标：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完：" + ex.Message, Title);
                return "编号与坐标出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var f = new MarkForm { TextHeight = Args.D(a, "height", 3.5), Connect = Args.B(a, "connect", false), WriteExtra = Args.B(a, "extra", false), ImportCoord = new CoordOptions { Survey = Args.B(a, "survey", false), Factor = Args.D(a, "factor", 1) } };
            var sh = XlsxLite.Read(Args.S(a, "import")).Sheets[0];
            f.Import = PointRules.Rows(sh, PointRules.Guess(sh));
            return Import(f);
        }

        MarkForm LoadForm()
        {
            double D(string k, double d) => double.TryParse(_kit.Get(k), System.Globalization.NumberStyles.Float, Args.IC, out var v) ? v : d;
            bool B(string k, bool d) => _kit.Get(k, d ? "1" : "0") == "1";
            var f = new MarkForm
            {
                Tab = (int)D("tab", 0), TextHeight = D("height", Math.Max(_db.Textsize, 0.1)), Order = _kit.Get("order", PointRules.Orders[0]), Write = _kit.Get("write", MarkForm.Writes[0]), AttTag = _kit.Get("tag", "编号"), Circle = B("circle", false),
                Num = new NumberOptions { Prefix = _kit.Get("prefix", "W"), Suffix = _kit.Get("suffix"), Start = (int)D("start", 1), Step = (int)D("step", 1), Digits = (int)D("digits", 1) },
                Coord = new CoordOptions { Survey = B("survey", false), Factor = D("factor", _db.Insunits == UnitsValue.Millimeters ? 0.001 : 1), Decimals = (int)D("decimals", 3), OffX = D("offx", 0), OffY = D("offy", 0), LabelX = _kit.Get("lx", "X="), LabelY = _kit.Get("ly", "Y=") },
                WithNo = B("withno", false), ExportXlsx = B("cxlsx", false), Replace = B("replace", true), Connect = B("connect", false), WriteExtra = B("extra", false), SymbolSize = D("symsize", 0), BlockName = _kit.Get("block"),
                StationStart = _kit.Get("ststart", "K0+000"), Interval = D("stint", 20), UnitPerMeter = D("stunit", _db.Insunits == UnitsValue.Millimeters ? 1000 : 1), Vertices = B("stvert", true), StationXlsx = B("stxlsx", false),
            };
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId id in (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (!b.IsLayout && !b.IsAnonymous && !b.IsFromExternalReference && !b.IsDependent) f.Blocks.Add(b.Name);
                }
                tr.Commit();
            }
            f.Blocks.Sort(StringComparer.CurrentCultureIgnoreCase);
            return f;
        }

        void SaveForm(MarkForm f)
        {
            foreach (var (k, v) in new (string, object)[] { ("tab", f.Tab), ("height", f.TextHeight), ("order", f.Order), ("write", f.Write), ("tag", f.AttTag), ("circle", f.Circle ? 1 : 0), ("prefix", f.Num.Prefix), ("suffix", f.Num.Suffix), ("start", f.Num.Start), ("step", f.Num.Step), ("digits", f.Num.Digits),
                ("survey", f.Coord.Survey ? 1 : 0), ("factor", f.Coord.Factor), ("decimals", f.Coord.Decimals), ("offx", f.Coord.OffX), ("offy", f.Coord.OffY), ("lx", f.Coord.LabelX), ("ly", f.Coord.LabelY), ("withno", f.WithNo ? 1 : 0), ("cxlsx", f.ExportXlsx ? 1 : 0),
                ("replace", f.Replace ? 1 : 0), ("connect", f.Connect ? 1 : 0), ("extra", f.WriteExtra ? 1 : 0), ("symsize", f.SymbolSize), ("block", f.BlockName), ("ststart", f.StationStart), ("stint", f.Interval), ("stunit", f.UnitPerMeter), ("stvert", f.Vertices ? 1 : 0), ("stxlsx", f.StationXlsx ? 1 : 0) }) _kit.Set(k, v);
            _kit.Save();
        }

        string Interactive()
        {
            var form = LoadForm();
            using (var f = form.Create()) if (Ui.Show(f, "point-mark") != DialogResult.OK) return "已关闭。";
            SaveForm(form);
            string r;
            switch (form.Action)
            {
                case MarkForm.Do.NumberPick: r = NumberPick(form); break;
                case MarkForm.Do.NumberSelect: r = NumberSelect(form); break;
                case MarkForm.Do.CoordPick: r = Coords(form, PickPoints()); break;
                case MarkForm.Do.CoordSelect: r = CoordSelect(form); break;
                case MarkForm.Do.Import: r = Import(form); if (r.Length > 0) MessageBox.Show(r, Title); break;
                case MarkForm.Do.Station: r = Station(form); break;
                default: return "已关闭。";
            }
            _kit.Log(r.Replace("\n", " "));
            return r;
        }

        // ---------------------------------------------------------------- 画图小工具
        /// <summary>当前坐标系横轴的角度：文字按用户看到的水平方向写。</summary>
        double Rot { get { var x = _ed.CurrentUserCoordinateSystem.CoordinateSystem3d.Xaxis; return Math.Atan2(x.Y, x.X); } }

        static Point3d Off(Point3d p, double dx, double dy, double rot) => new Point3d(p.X + dx * Math.Cos(rot) - dy * Math.Sin(rot), p.Y + dx * Math.Sin(rot) + dy * Math.Cos(rot), p.Z);

        DBText Text(string s, Point3d at, double h, double rot, ObjectId layer, bool middle = false)
        {
            var t = new DBText { TextString = s, Height = h, Rotation = rot, LayerId = layer, TextStyleId = _db.Textstyle, Position = at };
            if (middle) { t.HorizontalMode = TextHorizontalMode.TextCenter; t.VerticalMode = TextVerticalMode.TextVerticalMid; t.AlignmentPoint = at; }
            return t;
        }

        T Write<T>(Func<Transaction, BlockTableRecord, T> act)
        {
            using (_doc.LockDocument())
            using (var tr = _db.TransactionManager.StartTransaction())
            {
                Draw.RegApp(_db, tr, App);
                var r = act(tr, (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForWrite));
                tr.Commit();
                return r;
            }
        }

        List<Pt> PickPoints()
        {
            var res = new List<Pt>(); var m = _ed.CurrentUserCoordinateSystem;
            while (true)
            {
                var r = _ed.GetPoint(new PromptPointOptions($"\n点要标的位置，回车结束（已点 {res.Count} 个）：") { AllowNone = true });
                if (r.Status == PromptStatus.Cancel) return new List<Pt>();
                if (r.Status != PromptStatus.OK) return res;
                var p = r.Value.TransformBy(m); res.Add(new Pt(p.X, p.Y));
            }
        }

        /// <summary>选对象，取代表点：圆心、插入点、点、文字中心。verts：多段线取每个顶点。</summary>
        List<Pt> Select(string msg, bool verts, out int ignored)
        {
            ignored = 0; var res = new List<Pt>();
            var r = _ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n" + msg });
            if (r.Status != PromptStatus.OK) return null;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (var id in r.Value.GetObjectIds())
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e is Circle c) res.Add(new Pt(c.Center.X, c.Center.Y, id));
                    else if (e is BlockReference b) res.Add(new Pt(b.Position.X, b.Position.Y, id));
                    else if (e is DBPoint d) res.Add(new Pt(d.Position.X, d.Position.Y, id));
                    else if (e is DBText || e is MText) { try { var x = e.GeometricExtents; res.Add(new Pt((x.MinPoint.X + x.MaxPoint.X) / 2, (x.MinPoint.Y + x.MaxPoint.Y) / 2, id)); } catch { ignored++; } }
                    else if (verts && e is Polyline p) for (int i = 0; i < p.NumberOfVertices; i++) { var q = p.GetPoint3dAt(i); res.Add(new Pt(q.X, q.Y, id)); }
                    else ignored++;
                }
                tr.Commit();
            }
            return res;
        }

        /// <summary>按窗口里选的顺序排；选了沿线路就再点一条线。返回 null = 用户取消。</summary>
        List<Pt> Ordered(List<Pt> ps, string order)
        {
            if (order != PointRules.Orders[2]) return PointRules.Sort(ps, order);
            var o = new PromptEntityOptions("\n点线路（靠近起点的一头）："); o.SetRejectMessage("\n要点一条线。"); o.AddAllowedClass(typeof(Curve), false);
            var r = _ed.GetEntity(o);
            if (r.Status != PromptStatus.OK) return null;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                var c = (Curve)tr.GetObject(r.ObjectId, OpenMode.ForRead); var len = Length(c); bool rev = FromEnd(c, r.PickedPoint.TransformBy(_ed.CurrentUserCoordinateSystem), len);
                var res = PointRules.Sort(ps, order, p => { var d = c.GetDistAtPoint(c.GetClosestPointTo(new Point3d(p.X, p.Y, c.StartPoint.Z), false)); return rev ? len - d : d; });
                tr.Commit();
                return res;
            }
        }

        static double Length(Curve c) => c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam);
        static bool FromEnd(Curve c, Point3d pick, double len) { try { return c.GetDistAtPoint(c.GetClosestPointTo(pick, false)) > len / 2; } catch { return false; } }

        // ---------------------------------------------------------------- ① 编号
        string NumberPick(MarkForm f)
        {
            int n = 0; var m = _ed.CurrentUserCoordinateSystem; var h = f.TextHeight; var rot = Rot;
            while (true)
            {
                var r = _ed.GetPoint(new PromptPointOptions($"\n点「{f.Num.At(n)}」的位置，回车结束：") { AllowNone = true });
                if (r.Status != PromptStatus.OK) break;
                var p = r.Value.TransformBy(m); var s = f.Num.At(n);
                Write((tr, sp) =>
                {
                    var lay = Draw.Layer(_db, tr, LayNo, 3);
                    Draw.Add(sp, tr, Text(s, p, h, rot, lay, f.Circle), App, "no|" + s);
                    if (f.Circle) Draw.Add(sp, tr, new Circle(p, Vector3d.ZAxis, h * Math.Max(1.1, PointRules.WidthOf(s) / 2 + 0.4)) { LayerId = lay }, App, "no|" + s);
                    return 0;
                });
                n++;
            }
            if (n == 0) return "没有编号。";
            _kit.Set("start", f.Num.Start + n * f.Num.Step); _kit.Save();
            return $"编了 {n} 个：{f.Num.At(0)} 到 {f.Num.At(n - 1)}。";
        }

        string NumberSelect(MarkForm f)
        {
            bool text = f.Write == MarkForm.Writes[2], att = f.Write == MarkForm.Writes[1];
            var ps = Select(text ? "选要改的编号文字：" : att ? "选图块：" : "选圆、图块、点或文字：", false, out var ignored);
            if (ps == null) return "已取消。";
            if (text || att)
                using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
                {
                    var all = ps.Count;
                    ps = ps.Where(p =>
                    {
                        var e = tr.GetObject((ObjectId)p.Ref, OpenMode.ForRead);
                        return text ? e is DBText || e is MText : e is BlockReference b && b.AttributeCollection.Cast<ObjectId>().Any(i => string.Equals(((AttributeReference)tr.GetObject(i, OpenMode.ForRead)).Tag, f.AttTag, StringComparison.OrdinalIgnoreCase));
                    }).ToList();
                    ignored += all - ps.Count; tr.Commit();
                }
            if (ps.Count == 0) { MessageBox.Show(att ? $"选中的图块里没有叫「{f.AttTag}」的属性。" : "没有选到可以编号的对象。", Title); return "没有可以编号的对象。"; }
            var list = Ordered(ps, f.Order);
            if (list == null) return "已取消。";
            var ask = $"给 {list.Count} 个对象编号：{f.Num.At(0)} 到 {f.Num.At(list.Count - 1)}。\n顺序：{f.Order}\n{f.Write}{(att ? "「" + f.AttTag + "」" : "")}" + (text || att ? "，原来的内容会被换掉（可以按 Ctrl+Z 撤销）" : "") + "。" + (ignored > 0 ? $"\n另有 {ignored} 个对象不合适，跳过。" : "");
            if (MessageBox.Show(ask, Title, MessageBoxButtons.OKCancel) != DialogResult.OK) return "已取消。";
            var rot = Rot; var h = f.TextHeight;
            Write((tr, sp) =>
            {
                var lay = text || att ? ObjectId.Null : Draw.Layer(_db, tr, LayNo, 3);
                for (int i = 0; i < list.Count; i++)
                {
                    var id = (ObjectId)list[i].Ref; var s = f.Num.At(i);
                    if (text)
                    {
                        var e = tr.GetObject(id, OpenMode.ForWrite, false, true);
                        if (e is DBText t) { t.TextString = s; Align(t); } else ((MText)e).Contents = Draw.EscapeMText(s);
                    }
                    else if (att)
                    {
                        foreach (ObjectId aid in ((BlockReference)tr.GetObject(id, OpenMode.ForRead)).AttributeCollection)
                        {
                            var a = (AttributeReference)tr.GetObject(aid, OpenMode.ForRead);
                            if (!string.Equals(a.Tag, f.AttTag, StringComparison.OrdinalIgnoreCase)) continue;
                            a = (AttributeReference)tr.GetObject(aid, OpenMode.ForWrite, false, true);
                            if (a.IsMTextAttribute) { var mt = a.MTextAttribute; mt.Contents = Draw.EscapeMText(s); a.MTextAttribute = mt; } else { a.TextString = s; Align(a); }
                        }
                    }
                    else
                    {
                        var e = (Entity)tr.GetObject(id, OpenMode.ForRead); double r = 0;
                        if (e is Circle c) r = c.Radius; else if (e is BlockReference) try { var x = e.GeometricExtents; r = Math.Min(x.MaxPoint.X - x.MinPoint.X, x.MaxPoint.Y - x.MinPoint.Y) / 2; } catch { }
                        Draw.Add(sp, tr, Text(s, Off(new Point3d(list[i].X, list[i].Y, 0), r * 0.75 + h * 0.5, r * 0.75 + h * 0.5, rot), h, rot, lay), App, "no|" + s);
                    }
                }
                return 0;
            });
            _kit.Set("start", f.Num.Start + list.Count * f.Num.Step); _kit.Save();
            return $"编了 {list.Count} 个：{f.Num.At(0)} 到 {f.Num.At(list.Count - 1)}。";
        }

        /// <summary>居中、右对齐的文字改内容后要重新算位置（按文字所在数据库）。</summary>
        void Align(DBText t) { if (t.HorizontalMode != TextHorizontalMode.TextLeft || t.VerticalMode != TextVerticalMode.TextBase) try { using (new WorkingDbScope(_db)) t.AdjustAlignment(_db); } catch { } }

        // ---------------------------------------------------------------- ② 坐标
        string CoordSelect(MarkForm f)
        {
            var ps = Select("选圆、图块、点、多段线：", true, out _);
            if (ps == null) return "已取消。";
            if (ps.Count == 0) { MessageBox.Show("没有选到能标坐标的对象。", Title); return "没有能标坐标的对象。"; }
            var l = Ordered(ps, f.Order);
            return l == null ? "已取消。" : Coords(f, l);
        }

        string Coords(MarkForm f, List<Pt> ps)
        {
            if (ps.Count == 0) return "没有标坐标。";
            var h = f.TextHeight; var rot = Rot;
            Write((tr, sp) =>
            {
                var lay = Draw.Layer(_db, tr, LayCo, 2);
                for (int i = 0; i < ps.Count; i++)
                {
                    var p = new Point3d(ps[i].X, ps[i].Y, 0); var s = f.Coord.Lines(p.X, p.Y); var no = f.WithNo ? f.Num.At(i) : ""; var tag = "xy|" + no;
                    var w = h * s.Max(PointRules.WidthOf); Point3d a = Off(p, h * 2, h * 3, rot), b = Off(p, h * 2 + w, h * 3, rot);
                    var pl = new Polyline { LayerId = lay };
                    pl.AddVertexAt(0, new Point2d(p.X, p.Y), 0, 0, 0); pl.AddVertexAt(1, new Point2d(a.X, a.Y), 0, 0, 0); pl.AddVertexAt(2, new Point2d(b.X, b.Y), 0, 0, 0);
                    Draw.Add(sp, tr, pl, App, tag);
                    Draw.Add(sp, tr, Text(s[0], Off(a, 0, h * 0.35, rot), h, rot, lay), App, tag);
                    Draw.Add(sp, tr, Text(s[1], Off(a, 0, -h * 1.35, rot), h, rot, lay), App, tag);
                    if (no.Length > 0) Draw.Add(sp, tr, Text(no, Off(a, 0, h * 1.75, rot), h, rot, Draw.Layer(_db, tr, LayNo, 3)), App, "no|" + no);
                }
                return 0;
            });
            var msg = $"标了 {ps.Count} 个点的坐标。";
            if (f.WithNo) { _kit.Set("start", f.Num.Start + ps.Count * f.Num.Step); _kit.Save(); }
            if (f.ExportXlsx)
            {
                var rows = new List<List<object>> { new List<object> { "序号", "点号", f.Coord.LabelX.Trim('=', ' '), f.Coord.LabelY.Trim('=', ' '), "图上X", "图上Y" } };
                for (int i = 0; i < ps.Count; i++) { f.Coord.ToLabel(ps[i].X, ps[i].Y, out var x, out var y); rows.Add(new List<object> { i + 1, f.WithNo ? f.Num.At(i) : "", Math.Round(x, f.Coord.Decimals), Math.Round(y, f.Coord.Decimals), ps[i].X, ps[i].Y }); }
                msg += SaveTable("坐标", rows);
            }
            return msg;
        }

        string SaveTable(string what, List<List<object>> rows)
        {
            using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = Path.GetFileNameWithoutExtension(_doc.Name) + "_" + what + ".xlsx", InitialDirectory = Path.IsPathRooted(_doc.Name) ? Path.GetDirectoryName(_doc.Name) : "" })
            {
                if (d.ShowDialog() != DialogResult.OK) return "表格没有导出。";
                try { XlsxLite.Write(d.FileName, new XlsxLite.OutSheet { Name = what, Rows = rows }); }
                catch (IOException ex) { MessageBox.Show("表格没存成，可能正被 Excel 打开着：" + ex.Message, Title); return "表格没存成。"; }
                Files.Reveal(d.FileName);
                return "表格：" + d.FileName;
            }
        }

        // ---------------------------------------------------------------- ③ 导点
        string Import(MarkForm f)
        {
            var rows = f.Import.Where(r => r.Ok).ToList();
            if (rows.Count == 0) return "没有可以导入的点。";
            var ps = rows.Select(r => { f.ImportCoord.ToDrawing(r.X, r.Y, out var x, out var y); return new Point3d(x, y, 0); }).ToList();
            var h = f.TextHeight; var size = f.SymbolSize > 0 ? f.SymbolSize : f.BlockName.Length > 0 ? 1 : h * 1.5; int replaced = 0;
            double x0 = ps.Min(p => p.X), x1 = ps.Max(p => p.X), y0 = ps.Min(p => p.Y), y1 = ps.Max(p => p.Y);
            Write((tr, sp) =>
            {
                if (f.Replace)
                {
                    var nos = new HashSet<string>(rows.Where(r => r.No.Length > 0).Select(r => "pt|" + r.No), StringComparer.OrdinalIgnoreCase); var hit = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (ObjectId id in sp)
                        if (tr.GetObject(id, OpenMode.ForRead) is Entity e && Draw.TagOf(e, App) is string t && (nos.Contains(t) || t == "ptline")) { if (t != "ptline") hit.Add(t); ((Entity)tr.GetObject(id, OpenMode.ForWrite, false, true)).Erase(); }
                    replaced = hit.Count;
                }
                ObjectId ls = Draw.Layer(_db, tr, LaySym, 4), ln = Draw.Layer(_db, tr, LayNo, 3), lp = f.WriteExtra ? Draw.Layer(_db, tr, LayPar, 8) : ObjectId.Null, blk = ObjectId.Null;
                if (f.BlockName.Length > 0) { var bt = (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead); if (bt.Has(f.BlockName)) blk = bt[f.BlockName]; }
                for (int i = 0; i < rows.Count; i++)
                {
                    var tag = "pt|" + rows[i].No; var p = ps[i]; double r = size / 2;
                    if (blk.IsNull) Draw.Add(sp, tr, new Circle(p, Vector3d.ZAxis, r) { LayerId = ls }, App, tag);
                    else
                    {
                        var br = new BlockReference(p, blk) { LayerId = ls, ScaleFactors = new Scale3d(size) };
                        Draw.Add(sp, tr, br, App, tag); r = h;
                        foreach (ObjectId aid in (BlockTableRecord)tr.GetObject(blk, OpenMode.ForRead))
                            if (tr.GetObject(aid, OpenMode.ForRead) is AttributeDefinition ad && !ad.Constant)
                            {
                                var a = new AttributeReference(); a.SetAttributeFromBlock(ad, br.BlockTransform);
                                // 属性名和表头对得上的填进去，编号类属性填点号
                                var ex = rows[i].Extra.FirstOrDefault(k => string.Equals(k.Key, ad.Tag, StringComparison.OrdinalIgnoreCase)).Value;
                                a.TextString = ex ?? (new[] { "编号", "井号", "点号", "桩号", "NO", "NUM", "NAME" }.Contains(ad.Tag.ToUpperInvariant()) ? rows[i].No : ad.TextString);
                                br.AttributeCollection.AppendAttribute(a); tr.AddNewlyCreatedDBObject(a, true);
                            }
                    }
                    if (rows[i].No.Length > 0) Draw.Add(sp, tr, Text(rows[i].No, new Point3d(p.X + r + h * 0.4, p.Y + r + h * 0.2, 0), h, 0, ln), App, tag);
                    if (f.WriteExtra) for (int k = 0; k < rows[i].Extra.Count; k++) Draw.Add(sp, tr, Text(rows[i].Extra[k].Key + "=" + rows[i].Extra[k].Value, new Point3d(p.X + r + h * 0.4, p.Y + r - h * (1 + 1.3 * k), 0), h * 0.8, 0, lp), App, tag);
                }
                if (f.Connect && ps.Count > 1)
                {
                    var pl = new Polyline { LayerId = ls };
                    for (int i = 0; i < ps.Count; i++) pl.AddVertexAt(i, new Point2d(ps[i].X, ps[i].Y), 0, 0, 0);
                    Draw.Add(sp, tr, pl, App, "ptline");
                }
                return 0;
            });
            var bad = f.Import.Count(r => !r.Ok);
            if (_ui) try { ViewUtil.Zoom(_doc, _db.TileMode ? "" : LayoutManager.Current.CurrentLayout, x0 - h * 10, y0 - h * 10, x1 + h * 20, y1 + h * 10); } catch { }
            return $"画了 {rows.Count} 个点" + (replaced > 0 ? $"，其中 {replaced} 个换掉了以前导入的" : "") + (bad > 0 ? $"；跳过 {bad} 行有问题的" : "") + $"。\n图上范围：X {x0:0.###} 到 {x1:0.###}，Y {y0:0.###} 到 {y1:0.###}。\n位置不对的话按 Ctrl+Z 撤销，检查「X 朝北」和单位。";
        }

        // ---------------------------------------------------------------- ④ 桩号
        string Station(MarkForm f)
        {
            var o = new PromptEntityOptions("\n点线路（靠近起点的一头）："); o.SetRejectMessage("\n要点一条线。"); o.AddAllowedClass(typeof(Curve), false);
            var r = _ed.GetEntity(o);
            if (r.Status != PromptStatus.OK) return "已取消。";
            PointRules.ParseStation(f.StationStart, out var start);
            var rows = new List<List<object>> { new List<object> { "序号", "桩号", "图上X", "图上Y" } }; var h = f.TextHeight;
            var n = Write((tr, sp) =>
            {
                var c = (Curve)tr.GetObject(r.ObjectId, OpenMode.ForRead); var len = Length(c);
                if (double.IsInfinity(len) || len <= 0) throw new InvalidOperationException("这条线没有长度。");
                bool rev = FromEnd(c, r.PickedPoint.TransformBy(_ed.CurrentUserCoordinateSystem), len);
                IEnumerable<double> vs = null;
                if (f.Vertices && c is Polyline pl) vs = Enumerable.Range(0, pl.NumberOfVertices).Select(i => pl.GetDistanceAtParameter(i)).Select(d => rev ? len - d : d).ToList();
                var ds = PointRules.Stations(len, start, f.Interval, f.UnitPerMeter, vs);
                if (ds.Count > 5000 && MessageBox.Show($"要标 {ds.Count} 个桩号，确定吗？", Title, MessageBoxButtons.OKCancel) != DialogResult.OK) return 0;
                var lay = Draw.Layer(_db, tr, LaySt, 6); int no = 0;
                foreach (var d in ds)
                {
                    var q = Math.Max(0, Math.Min(len, rev ? len - d : d));
                    var p = q >= len ? c.EndPoint : c.GetPointAtDist(q); var v = c.GetFirstDerivative(q >= len ? c.EndParam : c.GetParameterAtDistance(q));
                    var a = Math.Atan2(v.Y, v.X) + (rev ? Math.PI : 0) + Math.PI / 2;      // 刻度垂直于线路，画在前进方向左侧
                    var s = PointRules.Station(start + d / f.UnitPerMeter, f.StationPrefix); var tag = "st|" + s;
                    var e = new Point3d(p.X + Math.Cos(a) * h * 1.5, p.Y + Math.Sin(a) * h * 1.5, p.Z);
                    Draw.Add(sp, tr, new Line(p, e) { LayerId = lay }, App, tag);
                    // 文字顺着刻度写；朝左的翻过来，不让字倒着
                    bool flip = Math.Cos(a) < -1e-6; var w = h * PointRules.WidthOf(s); var k = h * 1.9 + (flip ? w : 0);
                    var t = Text(s, new Point3d(p.X + Math.Cos(a) * k + Math.Sin(a) * h * (flip ? -0.5 : 0.5), p.Y + Math.Sin(a) * k - Math.Cos(a) * h * (flip ? -0.5 : 0.5), p.Z), h, flip ? a + Math.PI : a, lay);
                    Draw.Add(sp, tr, t, App, tag);
                    rows.Add(new List<object> { ++no, s, Math.Round(p.X, 4), Math.Round(p.Y, 4) });
                }
                return ds.Count;
            });
            if (n == 0) return "已取消。";
            return $"标了 {n} 个桩号。" + (f.StationXlsx ? SaveTable("桩号", rows) : "");
        }
    }
}
