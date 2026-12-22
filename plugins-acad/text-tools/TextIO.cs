// 天河落 · 文字批量处理：把图里各种文字统一读成一份清单，再按清单写回去。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Texts
{
    [Flags] enum Kinds { Text = 1, Attr = 2, Dim = 4, Table = 8, Leader = 16, Blocks = 32, All = 63 }

    /// <summary>图里的一段文字。MText：内容带格式代码。</summary>
    sealed class Target
    {
        public ObjectId Id; public string Kind = "", Space = "", Raw = "", New; public bool MText; public int R = -1, C = -1;
        public double[] Box;
        public string Shown(string s) => MText ? MCode.Plain(s) : s;
    }

    static class TextIO
    {
        /// <summary>only：只看这些对象（选中的）；null = 整张图。fields：因为带字段而跳过的数量。</summary>
        public static List<Target> Collect(Database db, Transaction tr, Kinds k, ICollection<ObjectId> only, out int fields)
        {
            var res = new List<Target>(); int nf = 0;
            void Put(Entity e, string kind, string space, string raw, bool mt, int r = -1, int c = -1)
            {
                if (string.IsNullOrEmpty(raw)) return;
                var t = new Target { Id = e.ObjectId, Kind = kind, Space = space, Raw = raw, MText = mt, R = r, C = c };
                if (space != "块") try { var x = e.GeometricExtents; t.Box = new[] { x.MinPoint.X, x.MinPoint.Y, x.MaxPoint.X, x.MaxPoint.Y }; } catch { }
                res.Add(t);
            }
            void One(Entity e, string space)
            {
                if (e is AttributeDefinition ad) { if ((k & Kinds.Attr) != 0 && ad.Constant && !ad.HasFields) Put(ad, "固定属性", space, ad.TextString, false); return; }   // 普通属性定义的默认值不动
                if (e is DBText t) { if ((k & Kinds.Text) != 0) { if (t.HasFields) nf++; else Put(t, "单行文字", space, t.TextString, false); } }
                else if (e is MText m) { if ((k & Kinds.Text) != 0) { if (m.HasFields) nf++; else Put(m, "多行文字", space, m.Contents, true); } }
                else if (e is Dimension d) { if ((k & Kinds.Dim) != 0 && d.DimensionText.Length > 0) Put(d, "尺寸", space, d.DimensionText, true); }
                else if (e is MLeader l)
                {
                    if ((k & Kinds.Leader) == 0 || l.ContentType != ContentType.MTextContent) return;
                    using (var x = l.MText) if (x != null) { if (l.HasFields || x.HasFields) nf++; else Put(l, "引线", space, x.Contents, true); }
                }
                else if (e is Table tb)
                {
                    if ((k & Kinds.Table) == 0) return;
                    for (int r = 0; r < tb.Rows.Count; r++)
                        for (int c = 0; c < tb.Columns.Count; c++)
                        {
                            var cell = tb.Cells[r, c];
                            if (cell.IsMerged == true) { var g = cell.GetMergeRange(); if (g.TopRow != r || g.LeftColumn != c) continue; }
                            if (cell.Contents.Count != 1) continue;
                            bool fx; try { fx = cell.Contents[0].HasFormula || !cell.FieldId.IsNull; } catch { fx = false; }
                            if (fx) { nf++; continue; }
                            string s; try { s = cell.TextString; } catch { continue; }
                            Put(tb, "表格", space, s, true, r, c);
                        }
                }
                else if (e is BlockReference b)
                {
                    if ((k & Kinds.Attr) == 0) return;
                    foreach (ObjectId aid in b.AttributeCollection)
                    {
                        if (aid.IsNull || aid.IsErased || !(tr.GetObject(aid, OpenMode.ForRead) is AttributeReference a)) continue;
                        if (a.HasFields) { nf++; continue; }
                        if (a.IsMTextAttribute) using (var x = a.MTextAttribute) Put(a, "属性 " + a.Tag, space, x.Contents, true);
                        else Put(a, "属性 " + a.Tag, space, a.TextString, false);
                    }
                }
            }
            if (only != null) { foreach (var id in only) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) One(e, ""); fields = nf; return res; }
            foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
            {
                var b = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead);
                if (b.IsFromExternalReference || b.IsDependent) continue;
                string sp;
                if (b.IsLayout) { var lo = (Layout)tr.GetObject(b.LayoutId, OpenMode.ForRead); sp = lo.ModelType ? "" : lo.LayoutName; }
                else { if ((k & Kinds.Blocks) == 0 || b.IsAnonymous) continue; sp = "块"; }        // 匿名块（尺寸、表格、动态块）由 AutoCAD 自己生成，不能直接改
                foreach (ObjectId id in b) if (tr.GetObject(id, OpenMode.ForRead) is Entity e) One(e, sp);
            }
            fields = nf; return res;
        }

        public static void Write(Database db, Transaction tr, IEnumerable<Target> ts)
        {
            using (new WorkingDbScope(db))
                foreach (var g in ts.Where(t => t.New != null && t.New != t.Raw).GroupBy(t => t.Id))
                {
                    var e = tr.GetObject(g.Key, OpenMode.ForWrite, false, true);
                    foreach (var t in g)
                    {
                        if (e is Table tb) tb.Cells[t.R, t.C].TextString = t.New;
                        else if (e is Dimension d) d.DimensionText = t.New;
                        else if (e is MLeader l) { using (var m = l.MText) { m.Contents = t.New; l.MText = m; } }
                        else if (e is MText mt) mt.Contents = t.New;
                        else if (e is AttributeReference a && a.IsMTextAttribute) { using (var m = a.MTextAttribute) { m.Contents = t.New; a.MTextAttribute = m; } }
                        else if (e is DBText s) { s.TextString = t.New.Replace("\n", " "); Fix(db, s); }
                    }
                    if (e is Table x) x.GenerateLayout();
                }
        }

        /// <summary>居中、右对齐的文字，内容或字高变了以后重新算位置。调用前工作数据库要设成 db。</summary>
        public static void Fix(Database db, DBText t) { if (t.HorizontalMode != TextHorizontalMode.TextLeft || t.VerticalMode != TextVerticalMode.TextBase) try { t.AdjustAlignment(db); } catch { } }

        /// <summary>单行和多行文字转到自己方向上的外框。</summary>
        public static TBox Box(Entity e, double rot)
        {
            var toFlat = Matrix3d.Rotation(-rot, Vector3d.ZAxis, Point3d.Origin); double h;
            using (var c = (Entity)e.Clone())
            {
                c.TransformBy(toFlat);
                if (c is DBText t) h = t.Height; else h = ((MText)c).TextHeight;
                var x = c.GeometricExtents;
                return new TBox { X = x.MinPoint.X, Y = x.MinPoint.Y, W = x.MaxPoint.X - x.MinPoint.X, H = h, Text = Draw.TextOf(e), Ref = e.ObjectId };
            }
        }
    }
}
