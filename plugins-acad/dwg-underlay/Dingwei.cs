// 报审图框的「定位」线对位：图框模型空间里「定位」图层上的一条线 A→B，两端是要套的图上两个特征点（在图框坐标里的位置）。
// 在要套的图里所有线段端点 / 圆心 / 块插入点（含一层块内，换到模型坐标）里找一对点 P、Q，使 Q - P = B - A（容差 tol），
// 找到就是一个纯平移：图框坐标 = 原坐标 + (A - P)。距离加方向一起比，偶然撞上的概率极低。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Underlay
{
    static class Dingwei
    {
        public sealed class Hit { public Point2d P, Q; public double Err; public double Dx, Dy; }

        /// <summary>模型空间「定位」图层上的直线（直接画的，或块里只有一条线的块）。</summary>
        public static (Point2d a, Point2d b)? FindLine(Database db)
        {
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e) || e.Layer.IndexOf("定位", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (e is Line l) return (new Point2d(l.StartPoint.X, l.StartPoint.Y), new Point2d(l.EndPoint.X, l.EndPoint.Y));
                    if (e is Polyline pl && pl.NumberOfVertices >= 2) return (pl.GetPoint2dAt(0), pl.GetPoint2dAt(pl.NumberOfVertices - 1));
                    if (e is BlockReference br)
                    {
                        var b = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                        foreach (ObjectId cid in b)
                            if (tr.GetObject(cid, OpenMode.ForRead) is Line cl)
                            {
                                var p = cl.StartPoint.TransformBy(br.BlockTransform); var q = cl.EndPoint.TransformBy(br.BlockTransform);
                                return (new Point2d(p.X, p.Y), new Point2d(q.X, q.Y));
                            }
                    }
                }
            }
            return null;
        }

        public static List<Hit> Find(Database src, Point2d a, Point2d b, double tol, Action<string> log)
        {
            var pts = new List<Point2d>();
            using (var tr = src.TransactionManager.StartOpenCloseTransaction())
            {
                void Take(Entity e, Matrix3d xf)
                {
                    void A(Point3d q) { var w = q.TransformBy(xf); pts.Add(new Point2d(w.X, w.Y)); }
                    switch (e)
                    {
                        case Line l: A(l.StartPoint); A(l.EndPoint); break;
                        case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) A(pl.GetPoint3dAt(i)); break;
                        case Circle c: A(c.Center); break;
                        case DBPoint dp: A(dp.Position); break;
                        case BlockReference br: A(br.Position); break;
                    }
                }
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(src), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                    Take(e, Matrix3d.Identity);
                    if (e is BlockReference br)
                    {
                        var bb = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                        if (bb.IsFromExternalReference) continue;
                        int k = 0;
                        foreach (ObjectId cid in bb) { if (k++ > 400) break; if (tr.GetObject(cid, OpenMode.ForRead) is Entity ce && !(ce is BlockReference)) Take(ce, br.BlockTransform); }
                    }
                }
                tr.Commit();
            }
            log?.Invoke($"要套的图里取了 {pts.Count} 个特征点，找和定位线对应的两点…");
            double cell = Math.Max(tol * 2, 1);
            var grid = new Dictionary<(long, long), List<int>>();
            (long, long) Key(Point2d p) => ((long)Math.Floor(p.X / cell), (long)Math.Floor(p.Y / cell));
            for (int i = 0; i < pts.Count; i++) { var k = Key(pts[i]); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>(); l.Add(i); }
            var d = b - a;
            var hits = new List<Hit>();
            for (int i = 0; i < pts.Count && hits.Count < 50; i++)
            {
                var q = pts[i] + d;
                var (kx, ky) = Key(q);
                for (long x = kx - 1; x <= kx + 1; x++)
                    for (long y = ky - 1; y <= ky + 1; y++)
                        if (grid.TryGetValue((x, y), out var lst))
                            foreach (var j in lst)
                            {
                                var err = pts[j].GetDistanceTo(q);
                                if (err <= tol) hits.Add(new Hit { P = pts[i], Q = pts[j], Err = err, Dx = a.X - pts[i].X, Dy = a.Y - pts[i].Y });
                            }
            }
            return hits.OrderBy(h => h.Err).ToList();
        }
    }
}
