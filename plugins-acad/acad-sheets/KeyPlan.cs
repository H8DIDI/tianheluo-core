// 关键图（Key plan）：报审图框右上角的小视口显示全场总图，并把本张图主视口看的范围用红框 + 半透明红色标出来。
// 识别：每个布局里去掉图纸空间总视口后，面积小于图框 6% 的视口 = 关键图视口，其余 = 主视口。
// 全场范围 = 所有布局主视口看到的范围的并集（外扩 5%）。重复运行：先删掉上次画的（图层 THL-关键图），再画。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Sheets
{
    static class KeyPlan
    {
        public const string Layer = "THL-关键图";

        sealed class Lay { public ObjectId Id; public string Name; public ObjectId Key; public List<List<Point2d>> Mains = new List<List<Point2d>>(); }

        /// <summary>视口在模型空间里看到的范围（多边形，非矩形视口按裁剪边界）。</summary>
        static List<Point2d> ModelPoly(Transaction tr, Viewport vp)
        {
            double cs = vp.CustomScale; var vc = vp.ViewCenter; var c = vp.CenterPoint;
            Point2d M(double px, double py) => new Point2d(vc.X + (px - c.X) / cs, vc.Y + (py - c.Y) / cs);
            if (vp.NonRectClipOn && !vp.NonRectClipEntityId.IsNull && tr.GetObject(vp.NonRectClipEntityId, OpenMode.ForRead) is Polyline pl)
                return Enumerable.Range(0, pl.NumberOfVertices).Select(i => { var p = pl.GetPoint2dAt(i); return M(p.X, p.Y); }).ToList();
            double w = vp.Width / 2, h = vp.Height / 2;
            return new List<Point2d> { M(c.X - w, c.Y - h), M(c.X + w, c.Y - h), M(c.X + w, c.Y + h), M(c.X - w, c.Y + h) };
        }

        public static string Update(Document doc, Action<string> log)
        {
            var db = doc.Database;
            var lays = new List<Lay>();
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                foreach (var de in Sheets.Entries(ld))
                {
                    var lo = (Layout)tr.GetObject(de.Value, OpenMode.ForRead);
                    if (lo.ModelType) continue;
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead);
                    var vps = ps.Cast<ObjectId>().Where(i => i.ObjectClass.DxfName == "VIEWPORT").Select(i => (Viewport)tr.GetObject(i, OpenMode.ForRead)).ToList();
                    // 图框大小：打印窗口（没设就用布局范围）
                    var win = lo.PlotWindowArea; double fw = win.MaxPoint.X - win.MinPoint.X, fh = win.MaxPoint.Y - win.MinPoint.Y;
                    if (fw <= 0 || fh <= 0) { fw = lo.Limits.MaxPoint.X - lo.Limits.MinPoint.X; fh = lo.Limits.MaxPoint.Y - lo.Limits.MinPoint.Y; }
                    double frame = Math.Max(1, fw * fh);
                    // 去掉图纸空间总视口：第一个视口，或比例 1:1 且比图框还大的
                    var real = vps.Where((v, i) => i > 0 || vps.Count == 1).Where(v => !(Math.Abs(v.CustomScale - 1) < 1e-9 && v.Width * v.Height > frame * 0.9)).ToList();
                    if (real.Count == 0) continue;
                    var L = new Lay { Id = lo.ObjectId, Name = lo.LayoutName };
                    var small = real.Where(v => v.Width * v.Height < frame * 0.06 && v.Width > 20 && v.Height > 15).OrderBy(v => v.Width * v.Height).FirstOrDefault();
                    if (small != null && real.Count > 1) L.Key = small.ObjectId;
                    foreach (var v in real.Where(v => v.ObjectId != L.Key && v.CustomScale > 0)) L.Mains.Add(ModelPoly(tr, v));
                    lays.Add(L);
                }
                // 全场范围：所有主视口范围的并集（总平面那张也算），外扩 5%
                var all = lays.SelectMany(l => l.Mains).SelectMany(p => p).ToList();
                if (all.Count == 0) { tr.Commit(); return "关键图：没有找到主视口。"; }
                double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y);
                // 总平面视口（比例最小的那个）往往比场地大很多：只用详图视口的范围
                var detail = lays.Where(l => !l.Key.IsNull).SelectMany(l => l.Mains).SelectMany(p => p).ToList();
                if (detail.Count > 0) { x0 = detail.Min(p => p.X); x1 = detail.Max(p => p.X); y0 = detail.Min(p => p.Y); y1 = detail.Max(p => p.Y); }
                double pad = Math.Max(x1 - x0, y1 - y0) * 0.05; x0 -= pad; x1 += pad; y0 -= pad; y1 += pad;
                var siteC = new Point2d((x0 + x1) / 2, (y0 + y1) / 2);

                var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
                if (!lt.Has(Layer))
                {
                    lt.UpgradeOpen();
                    var lr = new LayerTableRecord { Name = Layer, Color = Autodesk.AutoCAD.Colors.Color.FromColorIndex(Autodesk.AutoCAD.Colors.ColorMethod.ByAci, 1), LineWeight = LineWeight.LineWeight035 };
                    lt.Add(lr); tr.AddNewlyCreatedDBObject(lr, true);
                }
                int done = 0;
                foreach (var L in lays.Where(l => !l.Key.IsNull))
                {
                    var lo = (Layout)tr.GetObject(L.Id, OpenMode.ForWrite);
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                    foreach (ObjectId id in ps) { var e = tr.GetObject(id, OpenMode.ForRead) as Entity; if (e != null && e.Layer == Layer) { e.UpgradeOpen(); e.Erase(); } }
                    var kv = (Viewport)tr.GetObject(L.Key, OpenMode.ForWrite);
                    bool wasLocked = kv.Locked; kv.Locked = false;
                    double cs = Math.Min(kv.Width / (x1 - x0), kv.Height / (y1 - y0));
                    kv.ViewDirection = Vector3d.ZAxis; kv.ViewTarget = Point3d.Origin; kv.TwistAngle = 0;
                    kv.ViewCenter = siteC; kv.CustomScale = cs;
                    try { kv.On = true; } catch { }
                    kv.Locked = true;
                    var kc = kv.CenterPoint;
                    Point2d P(Point2d m) => new Point2d(kc.X + (m.X - siteC.X) * cs, kc.Y + (m.Y - siteC.Y) * cs);
                    foreach (var poly in L.Mains)
                    {
                        var pl = new Polyline();
                        pl.SetDatabaseDefaults(db);
                        for (int i = 0; i < poly.Count; i++) pl.AddVertexAt(i, P(poly[i]), 0, 0.6, 0.6);
                        pl.Closed = true; pl.Layer = Layer; pl.ColorIndex = 256;
                        ps.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                        var h = new Hatch();
                        h.SetDatabaseDefaults(db);
                        ps.AppendEntity(h); tr.AddNewlyCreatedDBObject(h, true);
                        // 斜线填充（实体填充在部分打印样式下不透明，会把底下的图盖住）
                        h.PatternScale = Math.Max(0.4, Math.Min(kv.Width, kv.Height) / 60);
                        h.SetHatchPattern(HatchPatternType.PreDefined, "ANSI31");
                        h.Layer = Layer; h.ColorIndex = 256;
                        h.AppendLoop(HatchLoopTypes.Outermost, new ObjectIdCollection { pl.ObjectId });
                        h.EvaluateHatch(true);
                    }
                    lo.PlotTransparency = true;
                    done++;
                }
                tr.Commit();
                log?.Invoke($"关键图：{done} 张图的右上角关键图已显示全场，并用红色标出本张图的范围");
                return $"关键图已更新 {done} 张";
            }
        }
    }
}
