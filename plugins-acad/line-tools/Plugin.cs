// 天河落 · 线条批量处理（line-tools）：连成多段线、删多余顶点、转多段线、交叉处断开或跳弧、中线、双线、压平。
// 参数（THLRUN line-tools?k=v;...）：do=join|clean|topoly|cross|double|flat [layer=图层] [gap=1] [tol=0.1] [width=200] [arc=1] [who=0|1]
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Lines
{
    public class Plugin
    {
        const string Title = "天河落 · 线条批量处理", Lines = "LINE,ARC,LWPOLYLINE", Curves = "LINE,ARC,LWPOLYLINE,POLYLINE,SPLINE,ELLIPSE,CIRCLE";
        readonly Kit _kit = new Kit("line-tools");
        Document _doc; Database _db; Editor _ed; bool _ui;

        public string Execute(Document doc, IDictionary<string, string> args)
        {
            if (doc == null) return "线条批量处理：请先打开一张图。";
            _doc = doc; _db = doc.Database; _ed = doc.Editor; _ui = args == null || args.Count == 0;
            if (_ui && Ui.IsConsole) return "线条批量处理：无界面运行时需要参数 do=。";
            try { return "线条批量处理：" + (_ui ? Interactive() : Batch(args)); }
            catch (Exception ex)
            {
                _kit.Log("出错 " + ex);
                if (_ui) MessageBox.Show("没做完，图没有改动：" + ex.Message, Title);
                return "线条批量处理出错：" + ex.Message;
            }
        }

        string Batch(IDictionary<string, string> a)
        {
            var o = new LineForm { Gap = Args.D(a, "gap", 1), Tol = Args.D(a, "tol", 0.1), Break = Args.D(a, "width", 200), Width = Args.D(a, "width", 200), Arc = Args.B(a, "arc", false), Who = (int)Args.D(a, "who", 0) == 1 ? 1 : 0, All = true };
            var act = Args.S(a, "do"); if (!Enum.TryParse(act == "clean" ? "Clean" : act, true, out LineForm.Do d) || d == LineForm.Do.Close || d == LineForm.Do.Middle) return "do= 要写 join、clean、topoly、cross、double 或 flat。";
            var lay = Args.S(a, "layer"); var f = new List<TypedValue> { new TypedValue((int)DxfCode.Start, d == LineForm.Do.ToPoly || d == LineForm.Do.Double ? Curves : Lines), new TypedValue((int)DxfCode.LayoutName, "Model") }; if (lay.Length > 0) f.Add(new TypedValue((int)DxfCode.LayerName, lay));
            var ids = new ObjectId[0]; if (d != LineForm.Do.Flat) { var r = _ed.SelectAll(new SelectionFilter(f.ToArray())); if (r.Status != PromptStatus.OK) return "没有找到线。"; ids = r.Value.GetObjectIds(); }
            return Run(o, d, ids, null);
        }

        string Interactive()
        {
            double D(string k, double d) => double.TryParse(_kit.Get(k), System.Globalization.NumberStyles.Float, Args.IC, out var v) && v > 0 ? v : d; bool B(string k, bool d) => _kit.Get(k, d ? "1" : "0") == "1";
            var o = new LineForm { Gap = D("gap", 1), Tol = D("tol", 0.1), Break = D("break", 200), Width = D("width", 200), Who = Math.Min(2, (int)D("who", 0)), Arc = B("arc", false), SameLayer = B("same", true), KeepMid = B("mid", true), Cap = B("cap", false), All = B("all", false) };
            using (var f = o.Create()) if (Ui.Show(f, "line-tools") != DialogResult.OK) return "已关闭。";
            foreach (var (k, v) in new (string, object)[] { ("gap", o.Gap), ("tol", o.Tol), ("break", o.Break), ("width", o.Width), ("who", o.Who), ("arc", o.Arc ? 1 : 0), ("same", o.SameLayer ? 1 : 0), ("mid", o.KeepMid ? 1 : 0), ("cap", o.Cap ? 1 : 0), ("all", o.All ? 1 : 0) }) _kit.Set(k, v);
            _kit.Save(); ObjectId[] ids = new ObjectId[0], stay = null;
            if (o.Action == LineForm.Do.Middle)
            {
                ids = new ObjectId[2];
                for (int i = 0; i < 2; i++) { var q = new PromptEntityOptions(i == 0 ? "\n点第一条线：" : "\n点第二条线：") { AllowNone = false }; q.SetRejectMessage("\n要点直线、圆弧或多段线。"); foreach (var t in new[] { typeof(Line), typeof(Arc), typeof(Polyline) }) q.AddAllowedClass(t, true); var r = _ed.GetEntity(q); if (r.Status != PromptStatus.OK) return "已取消。"; ids[i] = r.ObjectId; }
                if (ids[0] == ids[1]) return Say("两次点的是同一条线。");
            }
            else if (o.Action == LineForm.Do.Cross && o.Who == 2) { ids = Pick("选要断开或跳弧的线", Lines); if (ids == null) return "已取消。"; stay = Pick("选不动的线", Curves); if (stay == null) return "已取消。"; }
            else if (!(o.Action == LineForm.Do.Flat && o.All)) { ids = Pick(o.Action == LineForm.Do.Flat ? "选要压平的对象" : "选线", o.Action == LineForm.Do.Flat ? null : o.Action == LineForm.Do.ToPoly || o.Action == LineForm.Do.Double ? Curves : Lines); if (ids == null) return "已取消。"; }
            var s = Run(o, o.Action, ids, stay); _kit.Log(s.Replace("\n", " ")); return Say(s);
        }

        string Say(string s) { if (_ui) MessageBox.Show(s, Title); return s; }

        ObjectId[] Pick(string msg, string kinds)
        {
            var q = new PromptSelectionOptions { MessageForAdding = "\n" + msg + "：", RejectObjectsOnLockedLayers = true }; var r = kinds == null ? _ed.GetSelection(q) : _ed.GetSelection(q, new SelectionFilter(new[] { new TypedValue((int)DxfCode.Start, kinds) }));
            return r.Status == PromptStatus.OK ? r.Value.GetObjectIds() : null;
        }

        string Run(LineForm o, LineForm.Do d, ObjectId[] ids, ObjectId[] stay)
        {
            using (new Busy(_doc)) using (_doc.LockDocument()) using (var tr = _db.TransactionManager.StartTransaction())
            {
                var s = d == LineForm.Do.Join ? Join(tr, ids, o) : d == LineForm.Do.Clean ? Clean(tr, ids, o.Tol) : d == LineForm.Do.ToPoly ? ToPoly(tr, ids, o.Tol) : d == LineForm.Do.Cross ? Cross(tr, ids, stay, o) : d == LineForm.Do.Middle ? Middle(tr, ids) : d == LineForm.Do.Double ? Double(tr, ids, o) : Flat(tr, ids, o.All);
                tr.Commit(); return s;
            }
        }

        // ---------------------------------------------------------------- 读写
        // 只处理画在水平面上的线；镜像翻过来的（法线朝下）和立着的不动
        static bool Read(Entity e, out Path2 p, out double z)
        {
            p = new Path2(); z = 0;
            if (e is Line l) { if (Math.Abs(l.StartPoint.Z - l.EndPoint.Z) > 1e-6) return false; z = l.StartPoint.Z; p = new Path2(l.StartPoint.X, l.StartPoint.Y, l.EndPoint.X, l.EndPoint.Y); return l.Length > 1e-9; }
            if (e is Arc a) { if (!a.Normal.IsEqualTo(Vector3d.ZAxis)) return false; z = a.Center.Z; p.P.Add(new V(a.StartPoint.X, a.StartPoint.Y, Math.Tan(a.TotalAngle / 4))); p.P.Add(new V(a.EndPoint.X, a.EndPoint.Y)); return true; }
            if (e is Circle c) { if (!c.Normal.IsEqualTo(Vector3d.ZAxis)) return false; z = c.Center.Z; p.P.Add(new V(c.Center.X - c.Radius, c.Center.Y, 1)); p.P.Add(new V(c.Center.X + c.Radius, c.Center.Y, 1)); p.Closed = true; return true; }
            if (e is Polyline q) { if (!q.Normal.IsEqualTo(Vector3d.ZAxis) || q.NumberOfVertices < 2) return false; z = q.Elevation; for (int i = 0; i < q.NumberOfVertices; i++) { var v = q.GetPoint2dAt(i); p.P.Add(new V(v.X, v.Y, q.GetBulgeAt(i))); } p.Closed = q.Closed; if (!p.Closed) { var t = p.P[p.P.Count - 1]; t.B = 0; p.P[p.P.Count - 1] = t; } return true; }
            return false;
        }

        // 各段宽度不一样的多段线改了会丢宽度，跳过
        static bool Uneven(Entity e, out double w) { w = 0; if (!(e is Polyline p)) return false; try { w = p.ConstantWidth; return false; } catch { return true; } }

        static Polyline Make(Path2 p, double z, Entity like, double w) { var q = new Polyline(p.P.Count); for (int i = 0; i < p.P.Count; i++) q.AddVertexAt(i, new Point2d(p.P[i].X, p.P[i].Y), p.P[i].B, w, w); q.SetPropertiesFrom(like); q.Closed = p.Closed; q.Elevation = z; if (like is Polyline o) q.Plinegen = o.Plinegen; return q; }

        static ObjectId Put(Transaction tr, Entity like, Entity e) => Draw.Add((BlockTableRecord)tr.GetObject(like.OwnerId, OpenMode.ForWrite), tr, e);

        List<(Entity e, Path2 p, double z, double w)> Load(Transaction tr, IEnumerable<ObjectId> ids, out int skip)
        {
            var l = new List<(Entity, Path2, double, double)>(); skip = 0;
            foreach (var id in ids) { if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue; if (Locked(tr, e) || !Read(e, out var p, out var z) || Uneven(e, out var w)) { skip++; continue; } l.Add((e, p, z, w)); }
            return l;
        }

        static bool Locked(Transaction tr, Entity e) => ((LayerTableRecord)tr.GetObject(e.LayerId, OpenMode.ForRead)).IsLocked;
        static string Sk(int n) => n > 0 ? $"\n跳过 {n} 个：图层锁着、不在水平面上，或者各段宽度不一样。" : "";

        // ---------------------------------------------------------------- 各项
        string Join(Transaction tr, ObjectId[] ids, LineForm o)
        {
            var src = Load(tr, ids, out var sk); int made = 0, used = 0;
            foreach (var g in src.GroupBy(t => (t.e.OwnerId, z: Math.Round(t.z, 4), w: Math.Round(t.w, 4), lay: o.SameLayer ? t.e.Layer : "")))
            {
                var l = g.ToList(); foreach (var j in LineRules.Join(l.Select(t => t.p).ToList(), o.Gap))
                {
                    if (j.From.Count < 2) continue;      // 单根首尾碰在一起的不动
                    var f = l[j.From[0]]; Put(tr, f.e, Make(j.Path, f.z, f.e, f.w)); foreach (var i in j.From) { var e = (Entity)tr.GetObject(l[i].e.ObjectId, OpenMode.ForWrite); e.Erase(); used++; } made++;
                }
            }
            return (made == 0 ? "没有能连上的线，可以把距离加大再试。" : $"{used} 条线连成了 {made} 条多段线，还有 {src.Count - used} 条没有可连的。") + Sk(sk);
        }

        string Clean(Transaction tr, ObjectId[] ids, double tol)
        {
            int n = 0, k = 0; var src = Load(tr, ids, out var sk);
            foreach (var t in src) if (t.e is Polyline p) { var c = LineRules.Clean(t.p, tol); if (c <= 0 || t.p.P.Count < 2) continue; Rewrite(p, t.p, t.w); n += c; k++; }
            return (k == 0 ? "没有多余的顶点。" : $"{k} 条多段线，一共删掉 {n} 个顶点。") + Sk(sk);
        }

        static void Rewrite(Polyline p, Path2 q, double w)
        {
            p.UpgradeOpen(); for (int i = 0; i < q.P.Count; i++) { p.SetPointAt(i, new Point2d(q.P[i].X, q.P[i].Y)); p.SetBulgeAt(i, q.P[i].B); p.SetStartWidthAt(i, w); p.SetEndWidthAt(i, w); }
            for (int i = p.NumberOfVertices - 1; i >= q.P.Count; i--) p.RemoveVertexAt(i);
        }

        string ToPoly(Transaction tr, ObjectId[] ids, double tol)
        {
            int n = 0, sk = 0, was = 0;
            foreach (var id in ids)
            {
                var e = (Entity)tr.GetObject(id, OpenMode.ForRead); if (e is Polyline) { was++; continue; } if (Locked(tr, e)) { sk++; continue; }
                if (!Read(e, out var p, out var z)) { if (e is Line || e is Arc || e is Circle || !Sample((Curve)e, tol, out p, out z)) { sk++; continue; } }
                Put(tr, e, Make(p, z, e, 0)); e.UpgradeOpen(); e.Erase(); n++;
            }
            return $"转好 {n} 条。" + (was > 0 ? $"\n{was} 条本来就是多段线。" : "") + (sk > 0 ? $"\n跳过 {sk} 条：图层锁着，或者高度有起伏（可以先压平）。" : "");
        }

        // 曲线取点：先密后稀，和原曲线最多差 tol
        static bool Sample(Curve c, double tol, out Path2 p, out double z)
        {
            p = new Path2(); z = 0; double a, b; try { a = c.StartParam; b = c.EndParam; z = c.StartPoint.Z; } catch { return false; }
            int seg = c is Polyline2d || c is Polyline3d ? Math.Max(1, (int)Math.Round(b - a)) : 16; var pts = new List<V>(); var flat = true; var z0 = z;
            V At(double t) { var q = c.GetPointAtParameter(Math.Max(a, Math.Min(b, t))); if (Math.Abs(q.Z - z0) > 1e-4) flat = false; return new V(q.X, q.Y); }
            void Go(double t0, V p0, double t1, V p1, int deep)
            {
                double Off(V m) { double dx = p1.X - p0.X, dy = p1.Y - p0.Y, l = Math.Sqrt(dx * dx + dy * dy); return l < 1e-12 ? m.To(p0) : Math.Abs((m.X - p0.X) * dy - (m.Y - p0.Y) * dx) / l; }
                var tm = (t0 + t1) / 2; var pm = At(tm); if (deep < 12 && (Off(pm) > tol / 2 || Off(At((t0 + tm) / 2)) > tol / 2 || Off(At((tm + t1) / 2)) > tol / 2)) { Go(t0, p0, tm, pm, deep + 1); Go(tm, pm, t1, p1, deep + 1); } else pts.Add(p1);
            }
            try { var last = At(a); pts.Add(last); for (int i = 0; i < seg; i++) { double t0 = a + (b - a) * i / seg, t1 = a + (b - a) * (i + 1) / seg; var q = At(t1); Go(t0, last, t1, q, 0); last = q; } } catch { return false; }
            if (!flat) return false; p.P = pts; p.Closed = c.Closed && pts.Count > 3; if (p.Closed && pts[0].To(pts[pts.Count - 1]) < 1e-6) pts.RemoveAt(pts.Count - 1); LineRules.Clean(p, tol / 2); return p.P.Count > 1;
        }

        string Cross(Transaction tr, ObjectId[] ids, ObjectId[] stay, LineForm o)
        {
            var a = Load(tr, ids, out var sk); var two = stay != null; var b = two ? Load(tr, stay.Except(ids), out var s2) : a; var at = a.Select(_ => new List<double>()).ToList(); int total = 0, near = 0, done = 0;
            var ba = a.Select(t => Box(t.e)).ToList(); var bb = two ? b.Select(t => Box(t.e)).ToList() : ba;
            // 按左边排序，只比可能碰到的
            var ord = Enumerable.Range(0, b.Count).OrderBy(i => bb[i][0]).ToList(); var wide = b.Count == 0 ? 0 : bb.Max(x => x[2] - x[0]); var left = ord.Select(i => bb[i][0]).ToList();
            for (int i = 0; i < a.Count; i++)
            {
                int s = left.BinarySearch(ba[i][0] - wide); if (s < 0) s = ~s; while (s > 0 && left[s - 1] >= ba[i][0] - wide) s--;
                for (; s < ord.Count && left[s] <= ba[i][2]; s++)
                {
                    var j = ord[s]; if (!two && j <= i || a[i].e.OwnerId != b[j].e.OwnerId || bb[j][2] < ba[i][0] || bb[j][1] > ba[i][3] || bb[j][3] < ba[i][1]) continue; double la = a[i].p.Length, lb = b[j].p.Length;
                    foreach (var (da, db, vert) in LineRules.Hits(a[i].p, b[j].p))
                    {
                        // 有一条正好在线头碰上，是丁字口，不算交叉
                        if (!a[i].p.Closed && (da < 1e-6 || da > la - 1e-6) || !b[j].p.Closed && (db < 1e-6 || db > lb - 1e-6)) continue; total++;
                        if (two || vert == (o.Who == 0)) at[i].Add(da); else at[j].Add(db);
                    }
                }
            }
            for (int i = 0; i < a.Count; i++)
            {
                if (at[i].Count == 0) continue; var (e, p, z, w) = a[i]; var r = LineRules.Cut(p, at[i], o.Break, o.Arc, out var n); near += at[i].Count - n; done += n; if (n == 0) continue;
                foreach (var q in r)
                {
                    Entity ne = e is Line && q.P.Count == 2 && Math.Abs(q.P[0].B) < 1e-9 ? new Line(new Point3d(q.P[0].X, q.P[0].Y, z), new Point3d(q.P[1].X, q.P[1].Y, z)) : (Entity)Make(q, z, e, w); if (ne is Line) ne.SetPropertiesFrom(e); Put(tr, e, ne);
                }
                e.UpgradeOpen(); e.Erase();
            }
            return (total == 0 ? "这些线没有交叉。" : $"找到 {total} 处交叉，{(o.Arc ? "跳弧" : "断开")} {done} 处。") + (near > 0 ? $"\n{near} 处离线头太近，没动。" : "") + Sk(sk);
        }

        static double[] Box(Entity e) { var x = e.GeometricExtents; return new[] { x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y }; }

        string Middle(Transaction tr, ObjectId[] ids)
        {
            var l = new List<(Entity e, Path2 p, double z)>(); foreach (var id in ids) { var e = (Entity)tr.GetObject(id, OpenMode.ForRead); if (!Read(e, out var p, out var z)) return "这两条线里有一条不在水平面上，可以先压平。"; l.Add((e, p, z)); }
            var x = Box(l[0].e); var size = Math.Max(x[2] - x[0], x[3] - x[1]); var m = LineRules.Middle(l[0].p, l[1].p, size / 5000); if (m.P.Count < 2) return "这两条线中间画不出线。";
            var q = Make(m, l[0].z, l[0].e, 0); q.LayerId = _db.Clayer; q.ColorIndex = 256; Put(tr, l[0].e, q); return $"中线画好了，长 {q.Length:0.##}，在当前图层。";
        }

        string Double(Transaction tr, ObjectId[] ids, LineForm o)
        {
            int n = 0, bad = 0;
            foreach (var id in ids)
            {
                var c = (Curve)tr.GetObject(id, OpenMode.ForRead); if (Locked(tr, c)) { bad++; continue; } var made = new List<Entity>(); var ok = true;
                foreach (var s in new[] { 1, -1 }) try { using (var r = c.GetOffsetCurves(s * o.Width / 2)) { if (r.Count == 0) ok = false; foreach (DBObject x in r) made.Add((Entity)x); } } catch { ok = false; }
                if (!ok) { foreach (var x in made) x.Dispose(); bad++; continue; }
                foreach (var x in made) { x.SetPropertiesFrom(c); if (x is Polyline p) try { p.ConstantWidth = 0; } catch { } Put(tr, c, x); }
                if (o.Cap && !c.Closed && made.Count == 2 && made[0] is Curve a && made[1] is Curve b) foreach (var (p, q) in new[] { (a.StartPoint, b.StartPoint), (a.EndPoint, b.EndPoint) }) { var k = new Line(p, q); k.SetPropertiesFrom(c); Put(tr, c, k); }
                if (!o.KeepMid) { c.UpgradeOpen(); c.Erase(); } n++;
            }
            return $"{n} 条线画成了双线，总宽 {Args.F(o.Width)}。" + (bad > 0 ? $"\n{bad} 条没画：图层锁着，或者弯太急偏移不出来。" : "");
        }

        // ---------------------------------------------------------------- 压平
        string Flat(Transaction tr, ObjectId[] ids, bool all)
        {
            var l = new List<ObjectId>(ids); if (all) foreach (ObjectId bid in (BlockTable)tr.GetObject(_db.BlockTableId, OpenMode.ForRead)) { var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (b.IsLayout) l.AddRange(b.Cast<ObjectId>()); }
            int n = 0, bad = 0;
            foreach (var id in l)
            {
                if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e is Viewport) continue;
                double z0, z1; try { var x = e.GeometricExtents; z0 = x.MinPoint.Z; z1 = x.MaxPoint.Z; } catch { continue; } if (Math.Abs(z0) < 1e-9 && Math.Abs(z1) < 1e-9) continue; if (Locked(tr, e)) { bad++; continue; }
                e.UpgradeOpen();
                if (z1 - z0 < 1e-6) e.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, -z0)));
                else if (e is Line g) { g.StartPoint = new Point3d(g.StartPoint.X, g.StartPoint.Y, 0); g.EndPoint = new Point3d(g.EndPoint.X, g.EndPoint.Y, 0); }
                else if (e is Polyline3d p) { foreach (ObjectId v in p) { var q = (PolylineVertex3d)tr.GetObject(v, OpenMode.ForWrite); q.Position = new Point3d(q.Position.X, q.Position.Y, 0); } }
                else if (e is Spline s) { if (s.NumFitPoints > 0) { for (int i = 0; i < s.NumFitPoints; i++) { var q = s.GetFitPointAt(i); s.SetFitPointAt(i, new Point3d(q.X, q.Y, 0)); } } else for (int i = 0; i < s.NumControlPoints; i++) { var q = s.GetControlPointAt(i); s.SetControlPointAt(i, new Point3d(q.X, q.Y, 0)); } }
                else if (e is BlockReference r && Math.Abs(r.Position.Z) > 1e-9) r.TransformBy(Matrix3d.Displacement(new Vector3d(0, 0, -r.Position.Z)));
                else { bad++; continue; }
                n++;
            }
            return (n == 0 && bad == 0 ? "都已经在 0 高度上。" : $"压平了 {n} 个对象。") + (bad > 0 ? $"\n{bad} 个没动：图层锁着，或者是三维实体、立着的图形、里面带高度的图块。" : "");
        }
    }
}
