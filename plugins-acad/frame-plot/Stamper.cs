// 天河落 · 图框批量打印：打印前把水印和签名图片临时画到图上，打完删掉。
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Colors;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace Thl.Acad.Frames
{
    sealed class Stamper : IDisposable
    {
        readonly Document _doc; readonly List<ObjectId> _ids = new List<ObjectId>(); object _frame;

        /// <summary>没有要加的就什么都不做。用完 Dispose，会把临时加的都删掉。</summary>
        public Stamper(Document doc, List<Frame> frames, List<FrameText> texts, StampSet set, List<string> warn)
        {
            _doc = doc; if (!set.Any) return; var db = doc.Database; var miss = new List<string>();
            using (doc.LockDocument()) using (var tr = db.TransactionManager.StartTransaction())
            {
                var spaces = new Dictionary<string, ObjectId>(); foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead)) { var lo = (Layout)tr.GetObject(e.Value, OpenMode.ForRead); spaces[lo.ModelType ? "" : lo.LayoutName] = lo.BlockTableRecordId; }
                var defs = new Dictionary<string, (ObjectId id, double ratio)>(StringComparer.OrdinalIgnoreCase); var style = ObjectId.Null;
                foreach (var f in frames)
                {
                    var sp = (BlockTableRecord)tr.GetObject(spaces[f.Space], OpenMode.ForWrite);
                    if (set.Water.Length > 0)
                    {
                        if (style.IsNull) style = Style(db, tr); var (x, y, h, rot) = StampRules.Water(f, set.Water);
                        var m = new MText { Contents = Draw.EscapeMText(set.Water), TextHeight = h, Rotation = rot, Attachment = AttachmentPoint.MiddleCenter, Location = new Point3d(x, y, 0), TextStyleId = style, LayerId = db.LayerZero, Color = Color.FromRgb(150, 150, 150), Transparency = new Transparency((byte)110) }; _ids.Add(Draw.Add(sp, tr, m));
                    }
                    foreach (var p in StampRules.Place(f, texts, set.Items, miss))
                    {
                        if (!defs.TryGetValue(p.Item.File, out var d)) defs[p.Item.File] = d = Def(db, tr, p.Item.File, warn); if (d.id.IsNull) continue;
                        var h = p.W * d.ratio; var im = new RasterImage { ImageDefId = d.id, LayerId = db.LayerZero, Orientation = new CoordinateSystem3d(new Point3d(p.X, p.Bottom ? p.Y : p.Y - h / 2, 0), Vector3d.XAxis * p.W, Vector3d.YAxis * h), ShowImage = true, ImageTransparency = true };
                        _ids.Add(Draw.Add(sp, tr, im)); im.AssociateRasterDef((RasterImageDef)tr.GetObject(d.id, OpenMode.ForWrite));
                    }
                }
                tr.Commit();
            }
            if (miss.Count > 0) warn.Add("有的图签里没找到这几个字，没放签名：" + string.Join("、", miss));
            // 不印图片的边框
            if (set.Items.Count > 0) try { _frame = AcApp.GetSystemVariable("IMAGEFRAME"); AcApp.SetSystemVariable("IMAGEFRAME", 0); } catch { _frame = null; }
        }

        ObjectId Style(Database db, Transaction tr)
        {
            var t = (TextStyleTable)tr.GetObject(db.TextStyleTableId, OpenMode.ForRead); const string n = "THL-水印"; if (t.Has(n)) return t[n]; t.UpgradeOpen();
            var s = new TextStyleTableRecord { Name = n, Font = new Autodesk.AutoCAD.GraphicsInterface.FontDescriptor("Microsoft YaHei", true, false, 134, 0) }; var id = t.Add(s); tr.AddNewlyCreatedDBObject(s, true); _ids.Insert(0, id); return id;
        }

        (ObjectId, double) Def(Database db, Transaction tr, string file, List<string> warn)
        {
            try
            {
                var dic = RasterImageDef.GetImageDictionary(db); if (dic.IsNull) dic = RasterImageDef.CreateImageDictionary(db); var d = (DBDictionary)tr.GetObject(dic, OpenMode.ForWrite);
                var def = new RasterImageDef { SourceFileName = file }; def.Load(); var name = "THL_" + Guid.NewGuid().ToString("N"); var id = d.SetAt(name, def); tr.AddNewlyCreatedDBObject(def, true); _ids.Insert(0, id); return (id, def.Size.Y / Math.Max(1, def.Size.X));
            }
            catch (Exception ex) { warn.Add($"图片「{Path.GetFileName(file)}」用不了：{ex.Message}"); return (ObjectId.Null, 1); }
        }

        public void Dispose()
        {
            if (_frame != null) try { AcApp.SetSystemVariable("IMAGEFRAME", _frame); } catch { } if (_ids.Count == 0) return;
            using (_doc.LockDocument()) using (var tr = _doc.Database.TransactionManager.StartTransaction()) { foreach (var id in Enumerable.Reverse(_ids)) if (!id.IsErased) tr.GetObject(id, OpenMode.ForWrite, false, true).Erase(); tr.Commit(); }
            _ids.Clear();
        }
    }
}
