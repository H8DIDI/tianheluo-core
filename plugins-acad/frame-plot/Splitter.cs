// 天河落 · 图框批量打印：按图框把模型空间拆成单个 DWG。只写新文件，原图不改。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Frames
{
    static class Splitter
    {
        public sealed class Result { public string Path; public int Count, Crossing; public string Error; }

        /// <summary>origin：true = 图框左下角移到原点；false = 坐标不变。</summary>
        public static List<Result> Run(Database db, string sourceDir, List<Frame> frames, List<string> paths, bool origin, DwgVersion version, Action<int> progress)
        {
            var items = new List<(ObjectId id, double x0, double y0, double x1, double y1)>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                // 按显示顺序拷贝，填充盖住文字之类的前后关系才不会乱
                var order = new List<ObjectId>();
                try { order.AddRange(((DrawOrderTable)tr.GetObject(ms.DrawOrderTableId, OpenMode.ForRead)).GetFullDrawOrder(0).Cast<ObjectId>()); } catch { }
                if (order.Count == 0) order.AddRange(ms.Cast<ObjectId>());
                foreach (var id in order)
                {
                    if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                    try { var x = e.GeometricExtents; items.Add((id, x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y)); } catch { }
                }
                tr.Commit();
            }
            var res = new List<Result>();
            for (int i = 0; i < frames.Count; i++)
            {
                progress?.Invoke(i);
                var f = frames[i];
                var r = new Result { Path = paths[i] };
                res.Add(r);
                try
                {
                    // 往里收一点，挨着的两张图共用一条边时不会互相带进来
                    double t = Math.Max(f.W, f.H) * 1e-3;
                    var ids = new ObjectIdCollection();
                    foreach (var o in items)
                    {
                        if (o.x1 < f.X0 + t || o.x0 > f.X1 - t || o.y1 < f.Y0 + t || o.y0 > f.Y1 - t) continue;
                        ids.Add(o.id);
                        if (o.x0 < f.X0 - t || o.x1 > f.X1 + t || o.y0 < f.Y0 - t || o.y1 > f.Y1 + t) r.Crossing++;
                    }
                    if (ids.Count == 0) { r.Error = "图框里没有东西"; continue; }
                    r.Count = ids.Count;
                    Directory.CreateDirectory(Path.GetDirectoryName(paths[i]));
                    using (var nd = db.Wblock(ids, origin ? new Point3d(f.X0, f.Y0, 0) : Point3d.Origin))
                    {
                        nd.Insunits = db.Insunits; nd.Ltscale = db.Ltscale; nd.Measurement = db.Measurement;
                        FixPaths(nd, sourceDir, Path.GetDirectoryName(paths[i]));
                        using (new WorkingDbScope(nd)) nd.UpdateExt(true);
                        // 打开时直接看到整张图
                        using (var tr = nd.TransactionManager.StartTransaction())
                        {
                            var vt = (ViewportTable)tr.GetObject(nd.ViewportTableId, OpenMode.ForRead);
                            if (vt.Has("*Active"))
                            {
                                var vp = (ViewportTableRecord)tr.GetObject(vt["*Active"], OpenMode.ForWrite);
                                double ox = origin ? f.X0 : 0, oy = origin ? f.Y0 : 0;
                                vp.CenterPoint = new Point2d((f.X0 + f.X1) / 2 - ox, (f.Y0 + f.Y1) / 2 - oy);
                                vp.Height = Math.Max(f.H, f.W / 1.6) * 1.05; vp.Width = vp.Height * 1.6;
                            }
                            tr.Commit();
                        }
                        nd.SaveAs(paths[i], version);
                    }
                }
                catch (Exception ex) { r.Error = ex.Message; }
            }
            return res;
        }

        /// <summary>外部参照写的是相对路径时，新文件换了文件夹就找不到了：改成绝对路径。</summary>
        static void FixPaths(Database nd, string from, string to)
        {
            if (string.IsNullOrEmpty(from) || string.Equals(from.TrimEnd('\\'), to.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            using (var tr = nd.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in (BlockTable)tr.GetObject(nd.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (!b.IsFromExternalReference || string.IsNullOrEmpty(b.PathName) || Path.IsPathRooted(b.PathName)) continue;
                    var full = Path.GetFullPath(Path.Combine(from, b.PathName));
                    if (!File.Exists(full)) continue;
                    b.UpgradeOpen();
                    b.PathName = full;
                }
                tr.Commit();
            }
        }
    }
}
