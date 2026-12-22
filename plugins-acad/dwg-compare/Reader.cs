// 天河落 · 图纸比对：把图里的对象读成可以比的样子。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Compare
{
    static class Reader
    {
        public const string App = "THL_COMPARE";

        public static List<Ent> Read(Database db)
        {
            var res = new List<Ent>();
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
                {
                    var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (!b.IsLayout) continue;
                    var lo = (Layout)tr.GetObject(b.LayoutId, OpenMode.ForRead); var sp = lo.ModelType ? "" : lo.LayoutName;
                    foreach (ObjectId id in b) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && !(e is Viewport) && Draw.TagOf(e, App) == null) try { var x = One(tr, e); x.Space = sp; res.Add(x); } catch { }
                }
                tr.Commit();
            }
            return res;
        }

        static Ent One(Transaction tr, Entity e)
        {
            var r = new Ent { Handle = e.Handle.ToString(), Layer = e.Layer, Style = e.Color.ToString() + "/" + e.Linetype, Ref = e.ObjectId };
            try { var x = e.GeometricExtents; r.Box = new[] { x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y }; } catch { }
            double A(double v) { v %= Math.PI * 2; if (v < -1e-9) v += Math.PI * 2; return Math.PI * 2 - v < 1e-6 ? 0 : v * 100; }      // 角度放大，按同一个误差取格时才够细
            void P(params Point3d[] ps) => r.Pts = ps.SelectMany(p => new[] { p.X, p.Y }).ToArray();
            if (e is Line l)
            {
                r.Kind = "直线"; var s = l.StartPoint; var t = l.EndPoint; if (s.X > t.X + 1e-6 || Math.Abs(s.X - t.X) <= 1e-6 && s.Y > t.Y) { var q = s; s = t; t = q; } P(s, t);   // 起点终点对调不算改动
            }
            else if (e is Polyline p) { r.Kind = "多段线"; P(Enumerable.Range(0, p.NumberOfVertices).Select(p.GetPoint3dAt).ToArray()); r.Nums = new[] { p.Closed ? 1000.0 : 0 }.Concat(Enumerable.Range(0, p.NumberOfVertices).Select(i => p.GetBulgeAt(i) * 100)).ToArray(); }
            else if (e is Circle c) { r.Kind = "圆"; P(c.Center); r.Nums = new[] { c.Radius }; }
            else if (e is Arc a) { r.Kind = "圆弧"; P(a.Center); r.Nums = new[] { a.Radius, A(a.StartAngle), A(a.EndAngle) }; }
            else if (e is DBText t) { r.Kind = "文字"; r.Text = t.TextString; P(t.HorizontalMode == TextHorizontalMode.TextLeft && t.VerticalMode == TextVerticalMode.TextBase ? t.Position : t.AlignmentPoint); r.Nums = new[] { t.Height, A(t.Rotation) }; }
            else if (e is MText m) { r.Kind = "文字"; r.Text = m.Text.Replace("\r\n", "\n").Trim(); P(m.Location); r.Nums = new[] { m.TextHeight, A(m.Rotation) }; }
            else if (e is Table tb)
            {
                r.Kind = "表格"; P(tb.Position); r.Text = string.Join("\n", Enumerable.Range(0, tb.Rows.Count).Select(i => string.Join(" | ", Enumerable.Range(0, tb.Columns.Count).Select(j => { try { return tb.Cells[i, j].GetTextString(FormatOption.IgnoreMtextFormat); } catch { return ""; } }))));
            }
            else if (e is BlockReference b)
            {
                var d = (BlockTableRecord)tr.GetObject(b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord, OpenMode.ForRead);
                r.Kind = d.IsFromExternalReference ? "外部参照" : "图块"; r.Name = d.IsAnonymous ? "" : d.Name; P(b.Position); r.Nums = new[] { b.ScaleFactors.X, b.ScaleFactors.Y, A(b.Rotation) };
                var at = b.AttributeCollection.Cast<ObjectId>().Where(i => !i.IsErased).Select(i => (AttributeReference)tr.GetObject(i, OpenMode.ForRead)).Select(x => x.Tag + "=" + x.TextString).ToList();
                if (b.IsDynamicBlock) foreach (DynamicBlockReferenceProperty q in b.DynamicBlockReferencePropertyCollection) if (q.Show && !q.ReadOnly && (q.Value is string || q.Value is double)) at.Add(q.PropertyName + "=" + (q.Value is double v ? Args.F(v) : (string)q.Value));
                r.Text = string.Join("；", at);
            }
            else if (e is Dimension dm) { r.Kind = "尺寸"; r.Text = dm.DimensionText.Length > 0 ? dm.DimensionText : Args.F(dm.Measurement); Ext(); }
            else if (e is MLeader ml) { r.Kind = "引线"; if (ml.ContentType == ContentType.MTextContent) using (var x = ml.MText) r.Text = x?.Text ?? ""; Ext(); }
            else if (e is Hatch h) { r.Kind = "填充"; r.Name = h.PatternName; Ext(); double ar = 0; try { ar = h.Area; } catch { } r.Nums = new[] { Math.Sqrt(Math.Abs(ar)) }; }
            else { r.Kind = Kind(e); Ext(); }
            return r;
            void Ext() { if (r.Box != null) r.Pts = r.Box; }
        }

        static string Kind(Entity e) { if (e is Ellipse) return "椭圆"; if (e is Spline) return "样条曲线"; if (e is DBPoint) return "点"; if (e is Leader) return "引线"; if (e is RasterImage) return "图片"; if (e is Wipeout) return "遮罩"; if (e is Curve) return "曲线"; return e.GetRXClass().DxfName ?? "对象"; }
    }
}
