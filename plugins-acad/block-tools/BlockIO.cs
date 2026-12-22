// 天河落 · 图块批量处理：读写图上的图块。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Blocks
{
    static class BlockIO
    {
        public static BlockTableRecord Def(Transaction tr, BlockReference b) => (BlockTableRecord)tr.GetObject(b.IsDynamicBlock ? b.DynamicBlockTableRecord : b.BlockTableRecord, OpenMode.ForRead);

        /// <summary>图上直接放着的图块（不含外部参照、匿名块）。only：只看选中的。nested：把图块里面套着的也算上（只用来数数量）。</summary>
        public static List<Ins> Read(Database db, Transaction tr, ICollection<ObjectId> only, bool nested)
        {
            var res = new List<Ins>(); var inner = new Dictionary<ObjectId, List<(BlockReference b, BlockTableRecord d)>>();
            List<(BlockReference, BlockTableRecord)> Inner(ObjectId btr)
            {
                if (inner.TryGetValue(btr, out var l)) return l;
                inner[btr] = l = new List<(BlockReference, BlockTableRecord)>();
                foreach (ObjectId id in (BlockTableRecord)tr.GetObject(btr, OpenMode.ForRead)) if (tr.GetObject(id, OpenMode.ForRead) is BlockReference b) l.Add((b, Def(tr, b)));
                return l;
            }
            void One(BlockReference b, string space, int depth)
            {
                var d = Def(tr, b); if (d.IsFromExternalReference || d.IsLayout) return;
                if (!d.IsAnonymous && !d.IsDependent) res.Add(Make(tr, b, d, space, depth == 0));
                if (nested && depth < 12) foreach (var (c, _) in Inner(b.BlockTableRecord)) One(c, space, depth + 1);
            }
            foreach (ObjectId bid in (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead))
            {
                var s = (BlockTableRecord)tr.GetObject(bid, OpenMode.ForRead); if (!s.IsLayout) continue;
                var lo = (Layout)tr.GetObject(s.LayoutId, OpenMode.ForRead); var sp = lo.ModelType ? "" : lo.LayoutName;
                foreach (ObjectId id in s) if ((only == null || only.Contains(id)) && tr.GetObject(id, OpenMode.ForRead) is BlockReference b && !(b is Table)) One(b, sp, 0);
            }
            return res;
        }

        static Ins Make(Transaction tr, BlockReference b, BlockTableRecord d, string space, bool full)
        {
            var i = new Ins { Handle = b.Handle.ToString(), Name = d.Name, Space = space, Layer = b.Layer, X = b.Position.X, Y = b.Position.Y, Rot = b.Rotation * 180 / Math.PI, Scale = b.ScaleFactors.X, Ref = b.ObjectId };
            foreach (var a in Atts(tr, b)) i.Put(a.Tag, a.HasFields ? "（字段）" + ValueOf(a) : ValueOf(a));
            if (b.IsDynamicBlock)
                foreach (DynamicBlockReferenceProperty p in b.DynamicBlockReferencePropertyCollection)
                {
                    if (p.ReadOnly || !p.Show || p.PropertyName == "Origin" || p.PropertyName.Length == 0) continue;
                    var v = Text(p); if (v == null) continue;
                    if (full) i.Put(BlockRules.Param + p.PropertyName, v);
                    if (p.Value is string s) i.State = i.State.Length > 0 ? i.State + " / " + s : s;          // 可见性、查询这类文字参数
                }
            return i;
        }

        public static List<AttributeReference> Atts(Transaction tr, BlockReference b) => b.AttributeCollection.Cast<ObjectId>().Where(x => !x.IsNull && !x.IsErased).Select(x => tr.GetObject(x, OpenMode.ForRead) as AttributeReference).Where(a => a != null && !a.IsConstant).ToList();

        static string ValueOf(AttributeReference a) { if (!a.IsMTextAttribute) return a.TextString; using (var m = a.MTextAttribute) return m.Text.Replace("\r\n", "\n"); }

        static bool Angle(DynamicBlockReferenceProperty p) => p.UnitsType == DynamicBlockReferencePropertyUnitsType.Angular;

        static string Text(DynamicBlockReferenceProperty p)
        {
            var v = p.Value;
            if (v is double d) return (Angle(p) ? Math.Round(d * 180 / Math.PI, 6) : Math.Round(d, 6)).ToString(Args.IC);
            if (v is short || v is int || v is string) return Convert.ToString(v, Args.IC);
            return null;       // 点一类的参数不好在 Excel 里改
        }

        public static void SetAtt(Database db, AttributeReference a, string v)
        {
            if (a.IsMTextAttribute) { using (var m = a.MTextAttribute) { m.Contents = Draw.EscapeMText(v); a.MTextAttribute = m; } return; }
            a.TextString = v.Replace("\n", " ");
            if (a.HorizontalMode != TextHorizontalMode.TextLeft || a.VerticalMode != TextVerticalMode.TextBase) try { a.AdjustAlignment(db); } catch { }
        }

        /// <summary>写回一处。成功返回 null，否则返回原因。</summary>
        public static string Apply(Database db, Transaction tr, BlockReference b, string key, string v)
        {
            if (!key.StartsWith(BlockRules.Param, StringComparison.Ordinal))
            {
                var seen = new Dictionary<string, int>();
                foreach (var a in Atts(tr, b))
                {
                    seen.TryGetValue(a.Tag, out var n); seen[a.Tag] = ++n;
                    if ((n == 1 ? a.Tag : a.Tag + "#" + n) != key) continue;
                    if (a.HasFields) return "带字段，会自动更新";
                    SetAtt(db, (AttributeReference)tr.GetObject(a.ObjectId, OpenMode.ForWrite, false, true), v); return null;
                }
                return "找不到这个属性";
            }
            var name = key.Substring(BlockRules.Param.Length);
            foreach (DynamicBlockReferenceProperty p in b.DynamicBlockReferencePropertyCollection)
            {
                if (p.PropertyName != name || p.ReadOnly) continue;
                object o;
                if (p.Value is string) o = v;
                else if (!double.TryParse(v, System.Globalization.NumberStyles.Float, Args.IC, out var d)) return "要填数字";
                else if (p.Value is short) o = (short)Math.Round(d); else if (p.Value is int) o = (int)Math.Round(d); else o = Angle(p) ? d * Math.PI / 180 : d;
                var ok = p.GetAllowedValues();
                if (ok != null && ok.Length > 0)
                {
                    var hit = ok.FirstOrDefault(x => x is double q && o is double w ? Math.Abs(q - w) < 1e-6 : Convert.ToString(x, Args.IC) == Convert.ToString(o, Args.IC));
                    if (hit == null) return "这个参数没有「" + v + "」这一档";
                    o = hit;
                }
                try { p.Value = o; return null; } catch (Exception ex) { return "这个值设不进去（" + ex.Message + "）"; }
            }
            return "找不到这个参数";
        }

        /// <summary>原位置换成另一种图块（old 要已可写）：保留位置、比例、角度、图层；标记名相同的属性、名字相同的参数照搬。</summary>
        public static void Replace(Database db, Transaction tr, BlockReference old, ObjectId def, bool keepScale)
        {
            var sp = (BlockTableRecord)tr.GetObject(old.OwnerId, OpenMode.ForWrite);
            var vals = Atts(tr, old).GroupBy(a => a.Tag, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => ValueOf(g.First()), StringComparer.OrdinalIgnoreCase);
            var ps = new Dictionary<string, object>();
            if (old.IsDynamicBlock) foreach (DynamicBlockReferenceProperty p in old.DynamicBlockReferencePropertyCollection) if (!p.ReadOnly && p.PropertyName != "Origin") ps[p.PropertyName] = p.Value;
            var n = new BlockReference(old.Position, def);
            n.SetDatabaseDefaults(db); n.SetPropertiesFrom(old); n.Normal = old.Normal; n.Position = old.Position; n.Rotation = old.Rotation;
            var s = old.ScaleFactors; n.ScaleFactors = keepScale ? s : new Scale3d(Math.Sign(s.X), Math.Sign(s.Y), Math.Sign(s.Z));
            sp.AppendEntity(n); tr.AddNewlyCreatedDBObject(n, true);
            if (n.IsDynamicBlock) foreach (DynamicBlockReferenceProperty p in n.DynamicBlockReferencePropertyCollection) if (!p.ReadOnly && ps.TryGetValue(p.PropertyName, out var v) && v != null && p.Value != null && v.GetType() == p.Value.GetType()) try { p.Value = v; } catch { }
            foreach (ObjectId id in (BlockTableRecord)tr.GetObject(def, OpenMode.ForRead))
            {
                if (!(tr.GetObject(id, OpenMode.ForRead) is AttributeDefinition ad) || ad.Constant) continue;
                var a = new AttributeReference(); a.SetAttributeFromBlock(ad, n.BlockTransform);
                n.AttributeCollection.AppendAttribute(a); tr.AddNewlyCreatedDBObject(a, true);
                SetAtt(db, a, vals.TryGetValue(ad.Tag, out var t) ? t : ad.IsMTextAttributeDefinition ? a.TextString : ad.TextString);
            }
            old.Erase();
        }

        /// <summary>把基点挪到图块里的 to（图块自己的坐标）；keep：图上所有这种图块看起来不动。返回改了多少处。</summary>
        public static int Rebase(Transaction tr, ObjectId def, Point3d to, bool keep)
        {
            var d = (BlockTableRecord)tr.GetObject(def, OpenMode.ForRead); var v = to - Point3d.Origin; var m = Matrix3d.Displacement(-v);
            foreach (ObjectId id in d) ((Entity)tr.GetObject(id, OpenMode.ForWrite, false, true)).TransformBy(m);
            var refs = d.GetBlockReferenceIds(true, true);
            foreach (ObjectId id in refs)
            {
                var b = (BlockReference)tr.GetObject(id, OpenMode.ForWrite, false, true); var mv = v.TransformBy(b.BlockTransform);
                // 只改插入点，属性留在原地，图面不变；不保持图面时，属性要跟着图形一起走
                if (keep) b.Position += mv;
                else { foreach (ObjectId a in b.AttributeCollection) if (!a.IsErased) ((Entity)tr.GetObject(a, OpenMode.ForWrite, false, true)).TransformBy(Matrix3d.Displacement(-mv)); }
                b.RecordGraphicsModified(true);
            }
            return refs.Count;
        }
    }
}
