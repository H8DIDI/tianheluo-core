// 天河落 · 长度面积统计（quantity）：汇总长度和面积、标注面积、图中数字求和。只新增表格和文字，不改原来的对象。
// 参数（THLRUN quantity?k=v;...）：sum=<xlsx> [factor=0.001] [unit=m] [mark=1] 统计整个模型空间
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Qty
{
    public class Plugin
    {
        const string Title = "天河落 · 长度面积统计", Lay = "THL-面积标注", App = "THL_QTY";
        readonly Kit _kit = new Kit("quantity");
        Document _doc; Database _db; Editor _ed; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "长度面积统计：请先打开图纸。";
            _doc = doc; _db = doc.Database; _ed = doc.Editor; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "长度面积统计：无界面运行时需要参数 sum=<xlsx>。";
            try { return "长度面积统计：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完：" + ex.Message, Title);
                return "长度面积统计出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var f = new QtyForm { Sum = new SumOptions { Factor = Args.D(a, "factor", 1), Unit = Args.S(a, "unit", "m"), ByMark = Args.B(a, "mark", false) } };
            var l = Read(Model(), f, out _); XlsxLite.Write(Files.Free(Args.S(a, "sum")), Sheets(l, f.Sum)); return $"统计了 {l.Count} 个对象。";
        }

        ObjectId[] Model()
        {
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction()) { var r = ((BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(_db), OpenMode.ForRead)).Cast<ObjectId>().ToArray(); tr.Commit(); return r; }
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }
        string Dir => Path.IsPathRooted(_doc.Name) ? Path.GetDirectoryName(_doc.Name) : "";

        T Write<T>(Func<Transaction, BlockTableRecord, T> act)
        {
            using (_doc.LockDocument())
            using (var tr = _db.TransactionManager.StartTransaction()) { Draw.RegApp(_db, tr, App); var r = act(tr, (BlockTableRecord)tr.GetObject(_db.CurrentSpaceId, OpenMode.ForWrite)); tr.Commit(); return r; }
        }

        string Interactive()
        {
            double D(string k, double d) => double.TryParse(_kit.Get(k), System.Globalization.NumberStyles.Float, Args.IC, out var v) ? v : d; bool B(string k, bool d) => _kit.Get(k, d ? "1" : "0") == "1";
            var mm = _db.Insunits == UnitsValue.Millimeters || _db.Insunits == UnitsValue.Undefined;
            var o = new QtyForm
            {
                Tab = (int)D("tab", 0), TextHeight = D("height", Math.Max(_db.Textsize, 0.1)), LabelArea = B("la", true), LabelLen = B("ll", false), Live = B("live", true), Total = B("total", true), AreaPrefix = _kit.Get("pa", "S="), LenPrefix = _kit.Get("pl", "L="), Take = (int)D("take", 0), MarkRx = _kit.Get("rx", QtyRules.DefaultMark), MarkDist = D("dist", 0),
                Sum = new SumOptions { Factor = D("factor", mm ? 0.001 : 1), Unit = _kit.Get("unit", "m"), Decimals = (int)D("dec", 2), ByLayer = B("g1", true), ByKind = B("g2", false), ByColor = B("g3", false), ByLinetype = B("g4", false), ByMark = B("g5", false), Lengths = B("len", true), Areas = B("area", true) },
            };
            using (var f = o.Create()) if (Ui.Show(f, "quantity") != DialogResult.OK) return "已关闭。";
            var s = o.Sum; int I(bool b) => b ? 1 : 0;
            foreach (var (k, v) in new (string, object)[] { ("tab", o.Tab), ("height", o.TextHeight), ("la", I(o.LabelArea)), ("ll", I(o.LabelLen)), ("live", I(o.Live)), ("total", I(o.Total)), ("pa", o.AreaPrefix), ("pl", o.LenPrefix), ("take", o.Take), ("rx", o.MarkRx), ("dist", o.MarkDist), ("factor", s.Factor), ("unit", s.Unit), ("dec", s.Decimals), ("g1", I(s.ByLayer)), ("g2", I(s.ByKind)), ("g3", I(s.ByColor)), ("g4", I(s.ByLinetype)), ("g5", I(s.ByMark)), ("len", I(s.Lengths)), ("area", I(s.Areas)) }) _kit.Set(k, v);
            _kit.Save();
            string r;
            switch (o.Action)
            {
                case QtyForm.Do.SumSelect: { var ids = Pick("选要统计的线、填充（按规格分开时，把旁边的文字也选上）："); r = ids == null ? "已取消。" : Sum(ids, o); break; }
                case QtyForm.Do.SumAll: r = Sum(Model(), o); break;
                case QtyForm.Do.LabelSelect: { var ids = Pick("选要标注的线、填充："); r = ids == null ? "已取消。" : Label(ids, o); break; }
                case QtyForm.Do.LabelPick: r = PickArea(o); break;
                case QtyForm.Do.Numbers: r = Numbers(o); break;
                default: return "已关闭。";
            }
            _kit.Log(r.Replace("\n", " ")); return r;
        }

        ObjectId[] Pick(string msg) { var r = _ed.GetSelection(new PromptSelectionOptions { MessageForAdding = "\n" + msg }); return r.Status == PromptStatus.OK ? r.Value.GetObjectIds() : null; }

        // ---------------------------------------------------------------- ① 汇总
        static string KindOf(Entity e) => e is Line ? "直线" : e is Polyline || e is Polyline2d || e is Polyline3d ? "多段线" : e is Arc ? "圆弧" : e is Circle ? "圆" : e is Ellipse ? "椭圆" : e is Spline ? "样条曲线" : e is Hatch ? "填充" : e is Region ? "面域" : null;

        static bool Measure(Entity e, out double len, out double area, out bool closed)
        {
            len = area = 0; closed = false;
            try
            {
                if (e is Hatch h) { area = Math.Abs(h.Area); closed = true; return true; }
                if (e is Region g) { area = g.Area; len = g.Perimeter; closed = true; return true; }
                if (!(e is Curve c) || KindOf(e) == null) return false;
                len = c.GetDistanceAtParameter(c.EndParam) - c.GetDistanceAtParameter(c.StartParam);
                closed = c.Closed || !(c is Line) && len > 0 && c.StartPoint.DistanceTo(c.EndPoint) < len * 1e-6;
                if (closed && !(c is Polyline3d)) area = Math.Abs(c.Area);
                return true;
            }
            catch { return false; }
        }

        List<Item> Read(ObjectId[] ids, QtyForm o, out int skipped)
        {
            var res = new List<Item>(); skipped = 0;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                var marks = new List<(Point3d p, double h, string m)>();
                if (o.Sum.ByMark)
                {
                    var rx = new Regex(o.MarkRx, RegexOptions.IgnoreCase);
                    foreach (var id in ids)
                        if (tr.GetObject(id, OpenMode.ForRead) is Entity t && Draw.TextOf(t) is string s && QtyRules.Mark(s, rx) is string m)
                            try { var x = t.GeometricExtents; marks.Add((new Point3d((x.MinPoint.X + x.MaxPoint.X) / 2, (x.MinPoint.Y + x.MaxPoint.Y) / 2, 0), t is DBText d ? d.Height : ((MText)t).TextHeight, m)); } catch { }
                }
                foreach (var id in ids)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                    if (!Measure(e, out var len, out var area, out _)) { if (!(e is DBText || e is MText)) skipped++; continue; }
                    if (!o.Sum.Lengths && area == 0) continue; if (!o.Sum.Areas && len == 0) continue;
                    var i = new Item { Kind = KindOf(e), Layer = e.Layer, Linetype = e.Linetype == "ByLayer" ? "随图层" : e.Linetype, Color = e.Color.IsByLayer ? "随图层" : e.Color.IsByBlock ? "随图块" : e.Color.IsByAci ? "颜色 " + e.Color.ColorIndex : e.Color.ToString(), Length = len, Area = area, Ref = id };
                    if (marks.Count > 0 && e is Curve c)
                    {
                        var best = double.MaxValue; Extents3d? ex = null; try { ex = c.GeometricExtents; } catch { }
                        foreach (var (p, h, m) in marks)
                        {
                            var lim = Math.Min(best, o.MarkDist > 0 ? o.MarkDist : h * 5);
                            if (ex.HasValue) { var q = ex.Value; if (p.X < q.MinPoint.X - lim || p.X > q.MaxPoint.X + lim || p.Y < q.MinPoint.Y - lim || p.Y > q.MaxPoint.Y + lim) continue; }
                            try { var n = c.GetClosestPointTo(p, false); var d = Math.Sqrt((n.X - p.X) * (n.X - p.X) + (n.Y - p.Y) * (n.Y - p.Y)); if (d < lim) { best = d; i.Mark = m; } } catch { }
                        }
                    }
                    res.Add(i);
                }
                tr.Commit();
            }
            return res;
        }

        static XlsxLite.OutSheet[] Sheets(List<Item> l, SumOptions o)
        {
            object V(string s) => double.TryParse(s, System.Globalization.NumberStyles.Float, Args.IC, out var d) ? d : (object)s;
            var t = QtyRules.Sum(l, o); int nk = t[0].Length - 1 - (o.Lengths ? 1 : 0) - (o.Areas ? 1 : 0);
            return new[]
            {
                new XlsxLite.OutSheet { Name = "汇总", Rows = t.Select((r, i) => r.Select((c, k) => i > 0 && (k == 0 || k >= nk) ? V(c) : c).ToList()).ToList() },
                SaveXlsx.Sheet("明细", new[] { "图中编号", "类型", "图层", "规格", "颜色", "线型", $"长度（{o.Unit}）", $"面积（{o.Unit}²）" }, l.Select(i => new object[] { "#" + ((ObjectId)i.Ref).Handle, i.Kind, i.Layer, i.Mark, i.Color, i.Linetype, Math.Round(i.Length * o.Factor, 6), Math.Round(i.Area * o.Factor * o.Factor, 6) })),
            };
        }

        string Sum(ObjectId[] ids, QtyForm o)
        {
            var l = Read(ids, o, out var sk); if (l.Count == 0) return Say("没有可以统计的线或填充。");
            var t = QtyRules.Sum(l, o.Sum);
            var p = new PickList { Title = "统计结果", Head = $"{l.Count} 个对象，合计" + (o.Sum.Lengths ? $"长度 {t.Last()[t[0].Length - (o.Sum.Areas ? 2 : 1)]} {o.Sum.Unit}" : "") + (o.Sum.Lengths && o.Sum.Areas ? "，" : "") + (o.Sum.Areas ? $"面积 {t.Last().Last()} {o.Sum.Unit}²" : "") + "。", Checks = false, Columns = t[0].Select((h, i) => (h, i == 0 ? 50 : h == "图层" || h == "规格" ? 200 : 110)).ToArray(), Width = 760, Height = 460 };
            p.Rows.AddRange(t.Skip(1).Select(r => new PickRow { Cells = r }));
            if (sk > 0) p.Notes.Add($"有 {sk} 个对象不是线也不是填充（图块、尺寸等），没有算。");
            var nm = l.Count(i => i.Mark.Length == 0); if (o.Sum.ByMark && nm > 0) p.Notes.Add($"有 {nm} 条线旁边没找到规格文字，单独列了一行。一条线旁边有好几个规格时，取离得最近的那个，请核对。");
            p.Buttons.Add(("导出 Excel", false)); p.Buttons.Add(("画成表格放图上", false));
            using (var w = p.Create()) if (Ui.Show(w, "quantity-sum") != DialogResult.OK) return "已关闭。";
            if (p.Clicked == 0) return SaveXlsx.Ask(Path.GetFileNameWithoutExtension(_doc.Name) + "_长度面积", Dir, Sheets(l, o.Sum)) ?? "已取消。";
            var pt = _ed.GetPoint($"\n点表格左上角（{t.Count} 行）："); if (pt.Status != PromptStatus.OK) return "已取消。";
            var at = pt.Value.TransformBy(_ed.CurrentUserCoordinateSystem);
            Write((tr, sp) => Draw.Table(_db, tr, sp, at, t, o.TextHeight));
            return $"{l.Count} 个对象的汇总画在图上了。";
        }

        // ---------------------------------------------------------------- ② 标注
        static List<(double, double)> Sample(Curve c, int n = 96)
        {
            var l = new List<(double, double)>(); double s = c.GetDistanceAtParameter(c.StartParam), len = c.GetDistanceAtParameter(c.EndParam) - s;
            if (c is Polyline p && !p.HasBulges) { for (int i = 0; i < p.NumberOfVertices; i++) { var q = p.GetPoint3dAt(i); l.Add((q.X, q.Y)); } return l; }
            for (int i = 0; i < n; i++) { var q = c.GetPointAtDist(s + len * i / n); l.Add((q.X, q.Y)); }
            return l;
        }

        // 长度字段的属性名：没有长度属性的（样条、椭圆）返回 null，写固定数字
        static string LenProp(Entity e) => e is Arc ? "ArcLength" : e is Circle ? "Circumference" : e is Line || e is Polyline ? "Length" : e is Region ? "Perimeter" : null;
        static bool AreaProp(Entity e) => e is Polyline || e is Circle || e is Ellipse || e is Hatch || e is Region || e is Arc;
        static string Field(ObjectId id, string prop, double f, int d) => $"%<\\AcObjProp Object(%<\\_ObjId {id.OldIdPtr.ToInt64()}>%).{prop} \\f \"%lu2%pr{d}%ct8[{f.ToString("0.############", Args.IC)}]\">%";

        MText Mt(string s, Point3d at, double h, double rot, ObjectId layer)
        {
            var m = new MText(); m.SetDatabaseDefaults(_db); m.TextStyleId = _db.Textstyle; m.TextHeight = h; m.Rotation = rot; m.Attachment = AttachmentPoint.MiddleCenter; m.Location = at; m.LayerId = layer; m.Contents = s; return m;
        }

        string Label(ObjectId[] ids, QtyForm o)
        {
            double tl = 0, ta = 0, h = o.TextHeight, k = o.Sum.Factor; int n = 0, sk = 0, fixedN = 0; int d = o.Sum.Decimals;
            var x = _ed.CurrentUserCoordinateSystem.CoordinateSystem3d.Xaxis; var ur = Math.Atan2(x.Y, x.X);
            Write((tr, sp) =>
            {
                var lay = Draw.Layer(_db, tr, Lay, 4);
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (e == null || !Measure(e, out var len, out var area, out var closed) || !(o.LabelLen && len > 0) && !(o.LabelArea && closed && area > 0)) { sk++; continue; }
                    Point3d at; double rot = ur;
                    if (closed && e is Curve c) { var (px, py) = QtyRules.Inside(Sample(c)); at = new Point3d(px, py, 0); }
                    else if (e is Curve c2)
                    {
                        var m = c2.GetPointAtDist(len / 2); var v = c2.GetFirstDerivative(m); rot = Math.Atan2(v.Y, v.X);
                        if (Math.Cos(rot - ur) < -1e-6 || Math.Abs(Math.Cos(rot - ur)) <= 1e-6 && Math.Sin(rot - ur) < 0) rot += Math.PI;      // 字不倒着写
                        at = new Point3d(m.X - Math.Sin(rot) * h * 0.9, m.Y + Math.Cos(rot) * h * 0.9, 0);
                    }
                    else { var q = e.GeometricExtents; at = new Point3d((q.MinPoint.X + q.MaxPoint.X) / 2, (q.MinPoint.Y + q.MaxPoint.Y) / 2, 0); }
                    var parts = new List<string>(); var u = o.Sum.Unit;
                    if (o.LabelArea && closed && area > 0) { var live = o.Live && AreaProp(e); if (o.Live && !live) fixedN++; parts.Add(Draw.EscapeMText(o.AreaPrefix) + (live ? Field(id, "Area", k * k, d) : QtyRules.Num(area * k * k, d)) + u + "²"); ta += area; }
                    if (o.LabelLen && len > 0) { var pr = LenProp(e); if (o.Live && pr == null) fixedN++; parts.Add(Draw.EscapeMText(o.LenPrefix) + (o.Live && pr != null ? Field(id, pr, k, d) : QtyRules.Num(len * k, d)) + u); tl += len; }
                    Draw.Add(sp, tr, Mt(string.Join("\\P", parts), at, h, rot, lay), App, "label|" + e.Handle); n++;
                }
                return 0;
            });
            if (n == 0) return Say("选中的对象里没有能标的。面积要闭合的线、填充或面域。");
            if (o.Total && n > 1)
            {
                var pt = _ed.GetPoint(new PromptPointOptions("\n点合计写在哪里，回车不写：") { AllowNone = true });
                if (pt.Status == PromptStatus.OK) TotalText(pt.Value, (o.LabelArea && ta > 0 ? "合计" + o.AreaPrefix + QtyRules.Num(ta * k * k, d) + o.Sum.Unit + "²" : "") + (o.LabelLen && tl > 0 ? (o.LabelArea && ta > 0 ? "　" : "") + "合计" + o.LenPrefix + QtyRules.Num(tl * k, d) + o.Sum.Unit : ""), h);
            }
            try { _ed.Regen(); } catch { }
            return $"标了 {n} 个。" + (sk > 0 ? $"跳过 {sk} 个没有闭合或不能量的。" : "") + (fixedN > 0 ? $"有 {fixedN} 处是固定数字，不会自动更新（样条曲线这类没有可用的属性）。" : "");
        }

        void TotalText(Point3d ucs, string s, double h)
        {
            var m = _ed.CurrentUserCoordinateSystem; var x = m.CoordinateSystem3d.Xaxis;
            Write((tr, sp) => Draw.Add(sp, tr, new DBText { TextString = s, Height = h, Position = ucs.TransformBy(m), Rotation = Math.Atan2(x.Y, x.X), LayerId = Draw.Layer(_db, tr, Lay, 4), TextStyleId = _db.Textstyle }, App, "total"));
        }

        string PickArea(QtyForm o)
        {
            double sum = 0, k = o.Sum.Factor; int n = 0; var m = _ed.CurrentUserCoordinateSystem; var x = m.CoordinateSystem3d.Xaxis; var rot = Math.Atan2(x.Y, x.X);
            while (true)
            {
                var r = _ed.GetPoint(new PromptPointOptions($"\n点区域里面，回车结束（已标 {n} 个，合计 {QtyRules.Num(sum * k * k, o.Sum.Decimals)} {o.Sum.Unit}²）：") { AllowNone = true });
                if (r.Status != PromptStatus.OK) break;
                double area = 0; List<(double, double)> pts = null;
                using (var bs = _ed.TraceBoundary(r.Value, true))
                {
                    // 有孤岛时：最大的是外边界，其余的减掉
                    var cs = bs.Cast<DBObject>().OfType<Curve>().Select(c => { double a; try { a = Math.Abs(c.Area); } catch { a = 0; } return (c, a); }).OrderByDescending(t => t.a).ToList();
                    if (cs.Count > 0) { area = cs[0].a - cs.Skip(1).Sum(t => t.a); if (cs[0].a > 0) pts = Sample(cs[0].c); }
                    foreach (DBObject b in bs) b.Dispose();
                }
                if (pts == null || area <= 0) { _ed.WriteMessage("\n找不到封闭的边界。边界要在屏幕上都看得见，而且没有缺口。"); continue; }
                var at = r.Value.TransformBy(m); var s = o.AreaPrefix + QtyRules.Num(area * k * k, o.Sum.Decimals) + o.Sum.Unit + "²";
                Write((tr, sp) => Draw.Add(sp, tr, Mt(Draw.EscapeMText(s), at, o.TextHeight, rot, Draw.Layer(_db, tr, Lay, 4)), App, "pick"));
                n++; sum += area;
            }
            if (n > 1 && o.Total) { var pt = _ed.GetPoint(new PromptPointOptions("\n点合计写在哪里，回车不写：") { AllowNone = true }); if (pt.Status == PromptStatus.OK) TotalText(pt.Value, "合计" + o.AreaPrefix + QtyRules.Num(sum * k * k, o.Sum.Decimals) + o.Sum.Unit + "²", o.TextHeight); }
            return n == 0 ? "没有标注。" : $"标了 {n} 个区域，合计 {QtyRules.Num(sum * k * k, o.Sum.Decimals)} {o.Sum.Unit}²。";
        }

        // ---------------------------------------------------------------- ③ 求和
        string Numbers(QtyForm o)
        {
            var ids = Pick("选带数字的文字："); if (ids == null) return "已取消。";
            var rows = new List<PickRow>(); int none = 0;
            using (var tr = _db.TransactionManager.StartOpenCloseTransaction())
            {
                void One(string s) { var v = QtyRules.Numbers(s, o.Take); if (v.Count == 0) { none++; return; } rows.Add(new PickRow { Tag = v, Cells = new[] { s, string.Join("、", v.Select(q => q.ToString("0.############", Args.IC))) } }); }
                foreach (var id in ids)
                {
                    var e = tr.GetObject(id, OpenMode.ForRead) as Entity; if (e == null) continue;
                    if (Draw.TextOf(e) is string s) One(s);
                    else if (e is BlockReference b) foreach (ObjectId a in b.AttributeCollection) { if (!a.IsErased && tr.GetObject(a, OpenMode.ForRead) is AttributeReference r && Regex.IsMatch(r.TextString, @"\d")) One(r.TextString); }
                }
                tr.Commit();
            }
            if (rows.Count == 0) return Say("选中的文字里没有数字。");
            string Tot(IEnumerable<PickRow> l) => QtyRules.Total(l.SelectMany(r => (List<double>)r.Tag));
            var p = new PickList { Title = "图中数字求和", Head = $"{rows.Count} 段文字，全部加起来是 {Tot(rows)}。不要的取消勾选，再点下面的按钮。", Columns = new[] { ("文字", 380), ("取到的数", 200) }, Rows = rows, Width = 680, Height = 460 };
            if (none > 0) p.Notes.Add($"有 {none} 段文字里没有数字。");
            p.Buttons.Add(("只看合计", true)); p.Buttons.Add(("把合计写到图上", true));
            using (var w = p.Create()) if (Ui.Show(w, "quantity-num") != DialogResult.OK) return "已关闭。";
            var tot = Tot(p.Picked); var msg = $"{p.Picked.Count()} 段文字合计 {tot}。";
            if (p.Clicked == 0) return Say(msg);
            var at = _ed.GetPoint("\n点合计写在哪里："); if (at.Status != PromptStatus.OK) return msg;
            TotalText(at.Value, tot, o.TextHeight); return msg;
        }
    }
}
