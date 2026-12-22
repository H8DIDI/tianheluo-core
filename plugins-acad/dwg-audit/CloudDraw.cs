// 天河落 · DWG 规范审图：把审图结果画成云线留在图上，以及清除。
// 只动自己画的东西：每个对象都带扩展数据 THL_AUDIT，清除和重画按这个标记找，不按图层找，用户自己画在同一图层上的东西不会被删。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Audit
{
    static class CloudDraw
    {
        public const string AppName = "THL_AUDIT", LayerName = "THL-审图";

        public static bool IsOurs(Entity e)
        {
            using (var rb = e.GetXDataForApplication(AppName)) return rb != null;
        }

        /// <summary>图上现有多少个审图标记对象。</summary>
        public static int Count(Database db)
        {
            int n = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                Each(db, tr, _ => n++);
                tr.Commit();
            }
            return n;
        }

        static void Each(Database db, Transaction tr, Action<Entity> act)
        {
            var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
            foreach (ObjectId bid in bt)
            {
                var btr = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                if (!btr.IsLayout) continue;
                foreach (ObjectId id in btr)
                    if (tr.GetObject(id, OpenMode.ForRead) is Entity e && IsOurs(e)) act(e);
            }
        }

        static int Erase(Database db, Transaction tr)
        {
            var ours = new List<ObjectId>();
            Each(db, tr, e => ours.Add(e.ObjectId));
            foreach (var id in ours)
                ((Entity)tr.GetObject(id, OpenMode.ForWrite, false, true)).Erase();
            return ours.Count;
        }

        public static int Clear(Document doc)
        {
            using (doc.LockDocument())
            using (var tr = doc.Database.TransactionManager.StartTransaction())
            {
                var n = Erase(doc.Database, tr);
                tr.Commit();
                return n;
            }
        }

        static ObjectId EnsureLayer(Database db, Transaction tr, bool plot)
        {
            var lt = (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead);
            if (lt.Has(LayerName))
            {
                var old = (LayerTableRecord)tr.GetObject(lt[LayerName], OpenMode.ForWrite);
                old.IsPlottable = plot;
                old.IsOff = false;
                if (old.IsFrozen && db.Clayer != old.ObjectId) old.IsFrozen = false;
                return old.ObjectId;
            }
            lt.UpgradeOpen();
            var l = new LayerTableRecord { Name = LayerName, Color = Color.FromColorIndex(ColorMethod.ByAci, 1), IsPlottable = plot };
            var id = lt.Add(l);
            tr.AddNewlyCreatedDBObject(l, true);
            return id;
        }

        static void EnsureApp(Database db, Transaction tr)
        {
            var rt = (RegAppTable)tr.GetObject(db.RegAppTableId, OpenMode.ForRead);
            if (rt.Has(AppName)) return;
            rt.UpgradeOpen();
            var r = new RegAppTableRecord { Name = AppName };
            rt.Add(r);
            tr.AddNewlyCreatedDBObject(r, true);
        }

        /// <summary>上一次画的先清掉，再按 found 画。整个过程是一个事务，出错就什么都不改；成功后可以用 U 撤销。</summary>
        public static string Draw(Document doc, List<Found> found, bool note, bool clause, bool plot)
        {
            var db = doc.Database;
            var marks = Cloud.Merge(found.Select(f => f.Id.IsNull ? "" : f.Handle).ToList());
            int drawn = 0, gone = 0, old;
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                old = Erase(db, tr);
                EnsureApp(db, tr);
                var layer = EnsureLayer(db, tr, plot);
                foreach (var m in marks)
                {
                    var f = found[m.Issues[0]];
                    if (f.Id.IsErased || !(tr.GetObject(f.Id, OpenMode.ForRead) is Entity src)) { gone++; continue; }
                    // 审图以后对象可能被移动过，重新取一次范围
                    Extents3d box;
                    try { box = src.GeometricExtents; } catch { box = f.Box ?? new Extents3d(f.Pos, f.Pos); }
                    double h = TextHeight(tr, src, box), w = box.MaxPoint.X - box.MinPoint.X, bh = box.MaxPoint.Y - box.MinPoint.Y;
                    var space = (BlockTableRecord)tr.GetObject(src.OwnerId, OpenMode.ForWrite);
                    var pl = new Polyline { LayerId = layer, ColorIndex = 256, Elevation = box.MinPoint.Z, Closed = true };
                    var vs = Cloud.Rect(box.MinPoint.X, box.MinPoint.Y, box.MaxPoint.X, box.MaxPoint.Y, h * 0.6, h * 1.2);
                    for (int i = 0; i < vs.Count; i++) pl.AddVertexAt(i, new Point2d(vs[i].X, vs[i].Y), vs[i].Bulge, 0, 0);
                    Add(space, tr, pl, m.No);
                    var lines = note ? Cloud.NoteLines(m.No, m.Issues.Select(i => found[i].Issue), clause) : new List<string> { "审" + m.No };
                    var mt = new MText
                    {
                        Contents = string.Join("\\P", lines.Select(Cloud.MTextEscape)), TextHeight = h * 0.8, LayerId = layer, ColorIndex = 256,
                        TextStyleId = TextStyle(src, db), Attachment = AttachmentPoint.BottomLeft,
                        Location = new Point3d(box.MinPoint.X - h * 0.6, box.MaxPoint.Y + h * 1.6, box.MinPoint.Z),
                    };
                    Add(space, tr, mt, m.No);
                    drawn++;
                }
                tr.Commit();
            }
            try { doc.Editor.UpdateScreen(); } catch { }
            int whole = found.Count(f => f.Id.IsNull);
            return $"画了 {drawn} 处云线，在图层「{LayerName}」。" + (old > 0 ? "上一次画的已换掉。" : "")
                 + (gone > 0 ? $"\n{gone} 处原来的文字已经删掉，没画。" : "") + (whole > 0 ? $"\n{whole} 条是整张图的问题，没有具体位置，没画。" : "")
                 + "\n不想要可以按 Ctrl+Z 撤销，或点「清除云线」。";
        }

        static void Add(BlockTableRecord space, Transaction tr, Entity e, int no)
        {
            space.AppendEntity(e);
            tr.AddNewlyCreatedDBObject(e, true);
            using (var rb = new ResultBuffer(new TypedValue((int)DxfCode.ExtendedDataRegAppName, AppName), new TypedValue((int)DxfCode.ExtendedDataInteger32, no)))
                e.XData = rb;
        }

        static ObjectId TextStyle(Entity e, Database db) => e is DBText t ? t.TextStyleId : e is MText m ? m.TextStyleId : db.Textstyle;

        static double TextHeight(Transaction tr, Entity e, Extents3d box)
        {
            double h = 0;
            if (e is DBText t) h = t.Height;
            else if (e is MText m) h = m.TextHeight;
            else if (e is BlockReference br)
                foreach (ObjectId id in br.AttributeCollection)
                    if (tr.GetObject(id, OpenMode.ForRead) is AttributeReference a && !a.Invisible && a.Height > h) h = a.Height;
            if (h <= 0) h = Math.Max(box.MaxPoint.Y - box.MinPoint.Y, box.MaxPoint.X - box.MinPoint.X) / 10;
            return h > 0 ? h : 1;
        }
    }
}
