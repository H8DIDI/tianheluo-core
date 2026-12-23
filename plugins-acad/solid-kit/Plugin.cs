// 天河落 · 三维实体工具（solid-kit）
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.SolidKit
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "solid-kit"; protected override string Name => "三维实体工具";
        const string S3 = "3DSOLID"; static string F(double v) => v.ToString("0.###", Args.IC); static readonly string[] Units = { "毫米", "米", "厘米", "英寸" }; static double M(Vals v) => new[] { .001, 1, .01, .0254 }[v.I("u")];
        static IEnumerable<Solid3d> Solids(Transaction tr, IEnumerable<ObjectId> ids) => ids.Select(i => (Solid3d)tr.GetObject(i, OpenMode.ForRead)); static Extents3d Box(IEnumerable<Entity> l) { var x = new Extents3d(); foreach (var e in l) x.AddExtents(e.GeometricExtents); return x; }

        protected override void Define()
        {
            Add("props", "体积、重量、质心", "选实体，出体积、表面积、重量、质心、外框尺寸表，能按图层合计。", v =>
            {
                var ids = Pick("选三维实体", S3); double m = M(v); var rows = new List<string[]> { new[] { "序号", "图层", "个数", "体积 m³", "表面积 m²", "重量 kg", "质心 X,Y,Z", "外框 长×宽×高" } }; Tx((tr, sp) =>
                {
                    var l = Solids(tr, ids).Select(s => { var p = s.MassProperties; var x = s.GeometricExtents; return (s.Layer, V: p.Volume * m * m * m, A: s.Area * m * m, p.Centroid, X: x); }).ToList(); if (v.B("g")) { int i = 1; foreach (var g in l.GroupBy(q => q.Layer).OrderBy(q => q.Key)) { double t = g.Sum(q => q.V); var x = new Extents3d(); foreach (var q in g) x.AddExtents(q.X); var c = t > 0 ? new Point3d(g.Sum(q => q.Centroid.X * q.V) / t, g.Sum(q => q.Centroid.Y * q.V) / t, g.Sum(q => q.Centroid.Z * q.V) / t) : Point3d.Origin; rows.Add(Row(i++, g.Key, g.Count(), t, g.Sum(q => q.A), v.N("d"), c, x)); } }
                    else { int i = 1; foreach (var q in l) rows.Add(Row(i++, q.Layer, 1, q.V, q.A, v.N("d"), q.Centroid, q.X)); } rows.Add(new[] { "合计", "", l.Count.ToString(), F(l.Sum(q => q.V)), F(l.Sum(q => q.A)), F(l.Sum(q => q.V) * v.N("d")), "", "" }); return "";
                }); return Table(v, "实体统计", rows);
            }).Choice("u", "图纸单位", Units).Num("d", "密度 kg/m³", 7850, 0, double.MaxValue, "钢 7850，混凝土 2500").Bool("g", "按图层合计", false).Out(250);
            Add("cut", "切片出断面", "沿一个方向每隔一段切一刀，断面线留在原位，或者排开放平并写上位置和面积。", v =>
            {
                var ids = Pick("选三维实体", S3); int ax = v.I("ax"); var at = v.I("w") == 1 ? At("点断面放哪里（左下角）") : Point3d.Origin; return Tx((tr, sp) =>
                {
                    var l = Solids(tr, ids).ToList(); var x = Box(l); double C(Point3d p) => ax == 0 ? p.Z : ax == 1 ? p.X : p.Y; var n = ax == 0 ? Vector3d.ZAxis : ax == 1 ? Vector3d.XAxis : Vector3d.YAxis; var cuts = v.S("at").Trim() != "" ? v.Nums("at") : MeshRules.Cuts(C(x.MinPoint), C(x.MaxPoint), v.N("s"), v.B("r"));
                    var lay = Draw.Layer(Db, tr, "THL-断面", 1); var txt = Draw.Layer(Db, tr, "THL-断面文字", 7); double W = ax == 1 ? x.MaxPoint.Y - x.MinPoint.Y : x.MaxPoint.X - x.MinPoint.X, H = ax == 0 ? x.MaxPoint.Y - x.MinPoint.Y : x.MaxPoint.Z - x.MinPoint.Z, h = v.N("h"); int k = 0, per = v.I("p");
                    // 把断面放平：切面的左下角搬到目标点
                    Matrix3d Flat(double q, double tx, double ty) { var o = ax == 0 ? new Point3d(x.MinPoint.X, x.MinPoint.Y, q) : ax == 1 ? new Point3d(q, x.MinPoint.Y, x.MinPoint.Z) : new Point3d(x.MinPoint.X, q, x.MinPoint.Z); var u = ax == 1 ? Vector3d.YAxis : Vector3d.XAxis; var w = ax == 0 ? Vector3d.YAxis : Vector3d.ZAxis; return Matrix3d.AlignCoordinateSystem(o, u, w, u.CrossProduct(w), new Point3d(tx, ty, at.Z), Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis); }
                    foreach (var q in cuts)
                    {
                        double area = 0; var es = new List<Entity>(); using (var pl = new Plane(Point3d.Origin + n * q, n)) foreach (var s in l) { Region r; try { r = s.GetSection(pl); } catch (Autodesk.AutoCAD.Runtime.Exception) { continue; } if (r == null || r.IsNull) continue; area += r.Area; if (v.B("reg")) es.Add(r); else { var o = new DBObjectCollection(); r.Explode(o); var parts = o.Cast<DBObject>().ToList(); while (parts.OfType<Region>().Any()) { var g = parts.OfType<Region>().First(); parts.Remove(g); var o2 = new DBObjectCollection(); g.Explode(o2); parts.AddRange(o2.Cast<DBObject>()); g.Dispose(); } es.AddRange(parts.OfType<Entity>()); r.Dispose(); } }
                        if (es.Count == 0) continue; double tx = at.X + k % per * (W + h * 6), ty = at.Y - k / per * (H + h * 8); foreach (var e in es) { if (v.I("w") == 1) e.TransformBy(Flat(q, tx, ty)); e.LayerId = lay; sp.AppendEntity(e); tr.AddNewlyCreatedDBObject(e, true); }
                        if (v.I("w") == 1) { var t = new DBText { TextString = $"{"ZXY"[ax]}={F(q)}  面积 {F(area)}", Height = h, Position = new Point3d(tx, ty - h * 2, at.Z) }; t.SetDatabaseDefaults(Db); t.Height = h; t.LayerId = txt; sp.AppendEntity(t); tr.AddNewlyCreatedDBObject(t, true); } k++;
                    }
                    return k == 0 ? "一个断面都没切出来。" : $"切了 {k} 个断面。";
                });
            }).Choice("ax", "沿哪个方向", new[] { "Z（水平切）", "X", "Y" }).Num("s", "间隔", 1000, 0.0001).Bool("r", "位置取整（间隔的整倍数）", true).Text("at", "或者直接写位置", "", "几个数用逗号隔开，写了就不按间隔").Choice("w", "断面放哪", new[] { "留在原位", "排开放平" }, 1).Num("p", "一排几个", 5, 1, 1000).If(v => v.I("w") == 1).Num("h", "字高", 250, 0.0001).If(v => v.I("w") == 1).Bool("reg", "保留成面域", false);
            Add("level", "各标高以下的体积", "水池、基坑、储罐：每个标高以下有多少体积，出表。复制一份来切，原实体不动。", v =>
            {
                var ids = Pick("选三维实体", S3); double m = M(v); var rows = new List<string[]> { new[] { "标高", "以下体积 m³", "这一层 m³" } }; Tx((tr, sp) =>
                {
                    var l = Solids(tr, ids).ToList(); var x = Box(l); double z0 = x.MinPoint.Z, z1 = x.MaxPoint.Z, last = 0; foreach (var q in MeshRules.Cuts(z0, z1, v.N("s"), v.B("r")).Concat(new[] { z1 })) { double sum = 0; using (var pl = new Plane(new Point3d(0, 0, q), Vector3d.ZAxis)) foreach (var s in l) { var b = s.GeometricExtents; if (b.MinPoint.Z >= q) continue; if (b.MaxPoint.Z <= q) { sum += s.MassProperties.Volume; continue; } using (var c = (Solid3d)s.Clone()) using (var up = c.Slice(pl, true)) sum += (c.GeometricExtents.MinPoint.Z < up.GeometricExtents.MinPoint.Z ? c : up).MassProperties.Volume; } sum *= m * m * m; if (rows.Count > 1 && Math.Abs(Vals.Num(rows[rows.Count - 1][0], "") - Math.Round(q, 3)) < 1e-9) continue; rows.Add(new[] { F(q), F(sum), F(sum - last) }); last = sum; } return "";
                }); return Table(v, "分层体积", rows);
            }).Choice("u", "图纸单位", Units).Num("s", "每隔多高", 500, 0.0001).Bool("r", "标高取整", true).Out(250);
            Add("up", "封闭线拉成实体", "选封闭多段线，按统一高度或线里面的数字文字拉高。文字写层数时乘层高，做体块模型很快。", v =>
            {
                var ids = Pick("选封闭线和里面的文字", "LWPOLYLINE,CIRCLE,ELLIPSE,TEXT,MTEXT"); return Tx((tr, sp) =>
                {
                    var es = ids.Select(i => (Entity)tr.GetObject(i, OpenMode.ForRead)).ToList(); var tx = es.Where(e => !(e is Curve)).Select(e => (P: Mid(e), H: NumOf(Draw.TextOf(e)))).Where(t => t.H.HasValue).ToList(); int n = 0, miss = 0; var lay = v.S("l").Trim() == "" ? ObjectId.Null : Draw.Layer(Db, tr, v.S("l").Trim(), 4);
                    foreach (var c in es.OfType<Curve>()) { if (!c.Closed) continue; var pg = Flat(Points(c)); double h = v.N("h"); if (v.I("m") > 0) { var t = tx.Where(q => In(pg, q.P)).Take(1).ToList(); if (t.Count == 0) { miss++; continue; } h = t[0].H.Value * (v.I("m") == 2 ? v.N("fh") : 1); } if (Math.Abs(h) < 1e-9) { miss++; continue; } using (var cs = new DBObjectCollection { c }) using (var rs = Region.CreateFromCurves(cs)) foreach (Region r in rs) { var s = new Solid3d(); s.SetDatabaseDefaults(Db); s.Extrude(r, r.Normal.Z < 0 ? -h : h, 0); if (lay.IsNull) s.LayerId = c.LayerId; else s.LayerId = lay; sp.AppendEntity(s); tr.AddNewlyCreatedDBObject(s, true); r.Dispose(); n++; } }
                    return $"做了 {n} 个实体。" + (miss > 0 ? $"\n{miss} 条线里没找到数字，跳过了。" : "");
                });
            }).Choice("m", "高度", new[] { "都一样", "里面的数字就是高度", "里面的数字是层数" }).Num("h", "高度", 3000).If(v => v.I("m") == 0).Num("fh", "层高", 3000, 0.0001).If(v => v.I("m") == 2).Text("l", "图层", "", "空着跟原线一样");
            Add("pipe", "沿线做管子、杆件", "给三维线、多段线、圆弧配圆管或方管，管线、栏杆、钢架很快出来。", v =>
            {
                var ids = Pick("选线", "LINE,ARC,LWPOLYLINE,POLYLINE,SPLINE"); return Tx((tr, sp) =>
                {
                    int n = 0, bad = 0; var lay = Draw.Layer(Db, tr, v.S("l").Trim() == "" ? "THL-管" : v.S("l").Trim(), 3); foreach (var id in ids) { var c = (Curve)tr.GetObject(id, OpenMode.ForRead); try { var s = Sweep(c, v, 0); if (v.N("t") > 0) { double w = v.I("k") == 0 ? v.N("d") : Math.Min(v.N("d"), v.N("b")); if (v.N("t") * 2 < w) using (var i = Sweep(c, v, v.N("t"))) s.BooleanOperation(BooleanOperationType.BoolSubtract, i); } s.LayerId = lay; sp.AppendEntity(s); tr.AddNewlyCreatedDBObject(s, true); n++; } catch (Autodesk.AutoCAD.Runtime.Exception) { bad++; } }
                    return $"做了 {n} 根。" + (bad > 0 ? $"\n{bad} 条线做不成，多半是转弯太急或自己交叉。" : "");
                });
            }).Choice("k", "截面", new[] { "圆", "方" }).Num("d", "外径或宽", 100, 0.0001).Num("b", "高", 100, 0.0001).If(v => v.I("k") == 1).Num("t", "壁厚", 5, 0, double.MaxValue, "0 = 实心").Text("l", "图层", "THL-管");
            Add("stl", "导出 STL", "选中的实体导出给三维打印或别的软件。可以每个一份，也可以合成一份。", v =>
            {
                var ids = Pick("选三维实体", S3); var f = SaveTo("STL|*.stl", Path.GetFileNameWithoutExtension(Doc.Name)); int n = 0; Tx((tr, sp) => { var l = Solids(tr, ids).ToList(); if (v.B("one") && l.Count > 1) using (var all = (Solid3d)l[0].Clone()) { foreach (var s in l.Skip(1)) using (var c = (Solid3d)s.Clone()) all.BooleanOperation(BooleanOperationType.BoolUnite, c); all.StlOut(f, v.B("a")); n = 1; } else foreach (var s in l) { s.StlOut(l.Count == 1 ? f : Path.Combine(Path.GetDirectoryName(f), Path.GetFileNameWithoutExtension(f) + "-" + (n + 1) + ".stl"), v.B("a")); n++; } return ""; }); if (!Quiet) Files.Reveal(f); return $"导出了 {n} 个文件。\n" + Path.GetDirectoryName(f);
            }).Bool("one", "合成一个文件", true).Bool("a", "文本格式（能看懂，文件大）", false);
            Add("in", "读入 STL", "把 STL 放进图里，成为网格对象，并算出体积和表面积。", v =>
            {
                var (p, t) = MeshRules.ReadStl(File.ReadAllBytes(v.S("f"))); if (t.Count / 3 > 400000) throw new ToolMsg($"有 {t.Count / 3} 个面，太多了，先在别的软件里减面。"); var (vol, area) = MeshRules.Measure(p, t); var at = v.B("o") ? Point3d.Origin : At("点放在哪里"); double k = v.N("k"); var c = v.B("o") ? new Pt3(0, 0, 0) : new Pt3(p.Min(q => q.X), p.Min(q => q.Y), p.Min(q => q.Z));
                return Tx((tr, sp) => { var ps = new Point3dCollection(); foreach (var q in p) ps.Add(new Point3d(at.X + (q.X - c.X) * k, at.Y + (q.Y - c.Y) * k, at.Z + (q.Z - c.Z) * k)); var fs = new Int32Collection(); for (int i = 0; i < t.Count; i += 3) { fs.Add(3); fs.Add(t[i]); fs.Add(t[i + 1]); fs.Add(t[i + 2]); } var m = new SubDMesh(); m.SetDatabaseDefaults(Db); m.SetSubDMesh(ps, fs, 0); m.LayerId = Draw.Layer(Db, tr, "THL-网格", 4); sp.AppendEntity(m); tr.AddNewlyCreatedDBObject(m, true); return $"{t.Count / 3} 个面。封闭网格的体积 {F(vol * k * k * k)}，表面积 {F(area * k * k)}（图纸单位）。"; });
            }).Open("f", "STL 文件", "STL|*.stl").Num("k", "放大倍数", 1, 1e-9).Bool("o", "放在文件自己的坐标上", false);
        }
        string[] Row(int i, string lay, int n, double vol, double area, double d, Point3d c, Extents3d x) => new[] { i.ToString(), lay, n.ToString(), F(vol), F(area), F(vol * d), $"{F(c.X)}, {F(c.Y)}, {F(c.Z)}", $"{F(x.MaxPoint.X - x.MinPoint.X)}×{F(x.MaxPoint.Y - x.MinPoint.Y)}×{F(x.MaxPoint.Z - x.MinPoint.Z)}" };
        static Pt Mid(Entity e) { var x = e.GeometricExtents; return new Pt((x.MinPoint.X + x.MaxPoint.X) / 2, (x.MinPoint.Y + x.MaxPoint.Y) / 2); }
        static bool In(List<Pt> p, Pt q) { bool r = false; for (int i = 0, j = p.Count - 1; i < p.Count; j = i++) if (p[i].Y > q.Y != p[j].Y > q.Y && q.X < (p[j].X - p[i].X) * (q.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) r = !r; return r; }
        /// <summary>截面放到起点、垂直于线，再沿线扫过去。inset 是往里缩多少（做内壁用）。</summary>
        Solid3d Sweep(Curve c, Vals v, double inset)
        {
            var o = c.StartPoint; var d = c.GetFirstDerivative(c.StartParam).GetNormal(); Entity sec; if (v.I("k") == 0) sec = new Circle(o, d, v.N("d") / 2 - inset); else
            {
                double w = v.N("d") / 2 - inset, h = v.N("b") / 2 - inset; var x = d.IsParallelTo(Vector3d.ZAxis) ? Vector3d.XAxis : Vector3d.ZAxis.CrossProduct(d).GetNormal(); var pl = new Polyline(4); pl.AddVertexAt(0, new Point2d(-w, -h), 0, 0, 0); pl.AddVertexAt(1, new Point2d(w, -h), 0, 0, 0); pl.AddVertexAt(2, new Point2d(w, h), 0, 0, 0); pl.AddVertexAt(3, new Point2d(-w, h), 0, 0, 0); pl.Closed = true; pl.TransformBy(Matrix3d.AlignCoordinateSystem(Point3d.Origin, Vector3d.XAxis, Vector3d.YAxis, Vector3d.ZAxis, o, x, d.CrossProduct(x), d)); sec = pl;
            }
            using (sec) { var s = new Solid3d(); s.SetDatabaseDefaults(Db); s.CreateSweptSolid(sec, c, new SweepOptionsBuilder { Align = SweepOptionsAlignOption.NoAlignment, Bank = v.I("k") == 0 }.ToSweepOptions()); return s; }
        }
    }
}
