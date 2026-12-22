// 天河落 · 图框批量打印：从当前图读候选矩形和文字（模型空间 + 各布局，含图块和外部参照里面的）。只读。
using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;

namespace Thl.Acad.Frames
{
    sealed class Reader
    {
        sealed class DefInfo
        {
            public List<Point3d[]> Rects = new List<Point3d[]>();
            public List<(string s, Point3d[] box)> Texts = new List<(string, Point3d[])>();
            public bool HasLabel;
        }

        readonly Transaction _tr;
        readonly Dictionary<ObjectId, DefInfo> _defs = new Dictionary<ObjectId, DefInfo>();
        readonly HashSet<ObjectId> _hidden = new HashSet<ObjectId>();
        public readonly List<Cand> Cands = new List<Cand>();
        public readonly List<FrameText> Texts = new List<FrameText>();
        public readonly List<string> Layouts = new List<string>();

        Reader(Transaction tr) { _tr = tr; }

        public static Reader Read(Database db)
        {
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                var r = new Reader(tr);
                foreach (ObjectId id in (LayerTable)tr.GetObject(db.LayerTableId, OpenMode.ForRead))
                {
                    var l = (LayerTableRecord)tr.GetObject(id, OpenMode.ForRead);
                    if (l.IsOff || l.IsFrozen) r._hidden.Add(id);
                }
                r.Space(SymbolUtilityServices.GetBlockModelSpaceId(db), "");
                var lays = new List<Layout>();
                foreach (DBDictionaryEntry e in (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead))
                {
                    var lo = (Layout)tr.GetObject(e.Value, OpenMode.ForRead);
                    if (!lo.ModelType) lays.Add(lo);
                }
                foreach (var lo in lays.OrderBy(l => l.TabOrder))
                {
                    r.Layouts.Add(lo.LayoutName);
                    r.Space(lo.BlockTableRecordId, lo.LayoutName);
                }
                tr.Commit();
                return r;
            }
        }

        /// <summary>用户点的样例：在哪个块里 / 哪个图层的哪个矩形。</summary>
        public Cand Sample(Entity e, string space)
        {
            Extents3d x;
            try { x = e.GeometricExtents; } catch { return null; }
            if (e is BlockReference br)
            {
                var name = NameOf(br);
                return Cands.Where(c => c.Space == space && c.Block == name).OrderByDescending(c => c.Area).FirstOrDefault()
                       ?? new Cand { Space = space, Block = name, Layer = e.Layer, X0 = x.MinPoint.X, Y0 = x.MinPoint.Y, X1 = x.MaxPoint.X, Y1 = x.MaxPoint.Y };
            }
            double w = x.MaxPoint.X - x.MinPoint.X, h = x.MaxPoint.Y - x.MinPoint.Y, tol = Math.Max(w, h) * 0.002;
            // 点到的是四条线中的一条：找边和它重合的最大的矩形
            return Cands.Where(c => c.Space == space && c.Block.Length == 0 && c.X0 <= x.MinPoint.X + tol && c.X1 >= x.MaxPoint.X - tol && c.Y0 <= x.MinPoint.Y + tol && c.Y1 >= x.MaxPoint.Y - tol
                                    && (Math.Abs(c.X0 - x.MinPoint.X) < tol || Math.Abs(c.X1 - x.MaxPoint.X) < tol || Math.Abs(c.Y0 - x.MinPoint.Y) < tol || Math.Abs(c.Y1 - x.MaxPoint.Y) < tol))
                        .OrderBy(c => c.Area).FirstOrDefault();
        }

        string NameOf(BlockReference br)
        {
            try { return ((BlockTableRecord)_tr.GetObject(br.IsDynamicBlock ? br.DynamicBlockTableRecord : br.BlockTableRecord, OpenMode.ForRead)).Name; }
            catch { try { return br.Name; } catch { return "?"; } }
        }

        void Space(ObjectId btrId, string space)
        {
            var btr = (BlockTableRecord)_tr.GetObject(btrId, OpenMode.ForRead);
            var lines = new Dictionary<string, List<Seg>>();
            foreach (ObjectId id in btr)
            {
                var e = _tr.GetObject(id, OpenMode.ForRead) as Entity;
                if (e == null || !e.Visible || _hidden.Contains(e.LayerId)) continue;
                if (e is Polyline pl)
                {
                    var q = RectOf(pl);
                    if (q != null) AddCand(space, q, "", pl.Layer);
                    else Segs(pl, lines);
                }
                else if (e is Line ln) AddSeg(lines, ln.Layer, ln.StartPoint, ln.EndPoint);
                else if (e is DBText || e is MText) AddText(space, Draw.TextOf(e), BoxOf(e), "");
                else if (e is BlockReference br)
                {
                    foreach (ObjectId aid in br.AttributeCollection)
                        if (_tr.GetObject(aid, OpenMode.ForRead) is AttributeReference a && !a.Invisible) AddText(space, a.TextString, BoxOf(a), a.Tag);
                    var d = Def(br.BlockTableRecord, 0);
                    if (d.Rects.Count == 0 && !d.HasLabel) continue;
                    var name = NameOf(br);
                    var m = br.BlockTransform;
                    foreach (var q in d.Rects) AddCand(space, q.Select(p => p.TransformBy(m)).ToArray(), name, br.Layer);
                    foreach (var t in d.Texts) AddText(space, t.s, t.box.Select(p => p.TransformBy(m)).ToArray(), "");
                }
            }
            foreach (var kv in lines)
                foreach (var s in FrameRules.RectsFromLines(kv.Value))
                    Cands.Add(new Cand { Space = space, Layer = kv.Key, X0 = s.X0, Y0 = s.Y0, X1 = s.X1, Y1 = s.Y1 });
        }

        /// <summary>图块定义里的矩形和文字（定义坐标），嵌套最多 4 层。只留最大的几个矩形；没有图签标签的块不留文字。</summary>
        DefInfo Def(ObjectId id, int depth)
        {
            if (_defs.TryGetValue(id, out var d)) return d;
            d = new DefInfo();
            _defs[id] = d;
            BlockTableRecord btr;
            try { btr = (BlockTableRecord)_tr.GetObject(id, OpenMode.ForRead); } catch { return d; }
            var lines = new Dictionary<string, List<Seg>>();
            foreach (ObjectId eid in btr)
            {
                Entity e;
                try { e = _tr.GetObject(eid, OpenMode.ForRead) as Entity; } catch { continue; }
                if (e == null || !e.Visible) continue;
                if (e is Polyline pl) { var q = RectOf(pl); if (q != null) d.Rects.Add(q); else Segs(pl, lines); }
                else if (e is Line ln) AddSeg(lines, "", ln.StartPoint, ln.EndPoint);
                else if (e is AttributeDefinition ad) { if (ad.Constant) AddDefText(d, ad.TextString, BoxOf(ad)); }
                else if (e is DBText || e is MText) AddDefText(d, Draw.TextOf(e), BoxOf(e));
                else if (e is BlockReference br && depth < 3)
                {
                    var k = Def(br.BlockTableRecord, depth + 1);
                    var m = br.BlockTransform;
                    foreach (var q in k.Rects) d.Rects.Add(q.Select(p => p.TransformBy(m)).ToArray());
                    if (k.HasLabel) foreach (var t in k.Texts) AddDefText(d, t.s, t.box.Select(p => p.TransformBy(m)).ToArray());
                    foreach (ObjectId aid in br.AttributeCollection)
                        if (_tr.GetObject(aid, OpenMode.ForRead) is AttributeReference a && !a.Invisible) AddDefText(d, a.TextString, BoxOf(a));
                }
            }
            foreach (var kv in lines)
                foreach (var s in FrameRules.RectsFromLines(kv.Value))
                    d.Rects.Add(new[] { new Point3d(s.X0, s.Y0, 0), new Point3d(s.X1, s.Y0, 0), new Point3d(s.X1, s.Y1, 0), new Point3d(s.X0, s.Y1, 0) });
            double Area(Point3d[] q) => q[0].DistanceTo(q[1]) * q[1].DistanceTo(q[2]);
            // 普通图框块只有几个大矩形；整张图做成的参照里可能有几十个图框，多留一些
            d.Rects = d.Rects.OrderByDescending(Area).Take(btr.IsFromExternalReference || d.Rects.Count > 200 ? 400 : 8).ToList();
            if (!d.HasLabel) d.Texts.Clear();
            return d;
        }

        static void AddDefText(DefInfo d, string s, Point3d[] box)
        {
            if (box == null || string.IsNullOrWhiteSpace(s) || d.Texts.Count > 20000) return;
            d.Texts.Add((s, box));
            if (!d.HasLabel && (FrameRules.LabelOf(s) == "图号" || FrameRules.LabelOf(s) == "图名" || s.Contains("图号") || s.Contains("图名"))) d.HasLabel = true;
        }

        void AddText(string space, string s, Point3d[] box, string tag)
        {
            if (box == null || string.IsNullOrWhiteSpace(s)) return;
            Texts.Add(new FrameText { Space = space, S = s, Tag = tag, X0 = box.Min(p => p.X), Y0 = box.Min(p => p.Y), X1 = box.Max(p => p.X), Y1 = box.Max(p => p.Y) });
        }

        void AddCand(string space, Point3d[] q, string block, string layer)
        {
            double x0 = q.Min(p => p.X), x1 = q.Max(p => p.X), y0 = q.Min(p => p.Y), y1 = q.Max(p => p.Y), tol = Math.Max(x1 - x0, y1 - y0) * 1e-4;
            // 变换之后还和坐标轴平行才要
            if (!q.All(p => (Math.Abs(p.X - x0) < tol || Math.Abs(p.X - x1) < tol) && (Math.Abs(p.Y - y0) < tol || Math.Abs(p.Y - y1) < tol))) return;
            if (x1 - x0 < 1e-9 || y1 - y0 < 1e-9) return;
            Cands.Add(new Cand { Space = space, Block = block, Layer = layer, X0 = x0, Y0 = y0, X1 = x1, Y1 = y1 });
        }

        static Point3d[] BoxOf(Entity e)
        {
            try
            {
                var x = e.GeometricExtents;
                return new[] { x.MinPoint, new Point3d(x.MaxPoint.X, x.MinPoint.Y, 0), x.MaxPoint, new Point3d(x.MinPoint.X, x.MaxPoint.Y, 0) };
            }
            catch { return null; }
        }

        /// <summary>闭合（或首尾重合）的四边形，邻边垂直；不是返回 null。</summary>
        static Point3d[] RectOf(Polyline pl)
        {
            int n = pl.NumberOfVertices;
            if (n < 4 || n > 6 || pl.HasBulges) return null;
            var ps = Enumerable.Range(0, n).Select(pl.GetPoint3dAt).ToList();
            var tol = ps[0].DistanceTo(ps[2]) * 1e-4;
            if (tol <= 0) return null;
            bool closed = pl.Closed;
            for (int i = ps.Count - 1; i > 0; i--) if (ps[i].DistanceTo(ps[i - 1]) < tol) ps.RemoveAt(i);
            if (ps.Count > 4 && ps[0].DistanceTo(ps[ps.Count - 1]) < tol) { ps.RemoveAt(ps.Count - 1); closed = true; }
            if (ps.Count != 4 || !closed) return null;
            for (int i = 0; i < 4; i++)
            {
                var a = ps[(i + 1) % 4] - ps[i]; var b = ps[(i + 2) % 4] - ps[(i + 1) % 4];
                if (a.Length < tol || b.Length < tol || Math.Abs(a.GetNormal().DotProduct(b.GetNormal())) > 1e-3) return null;
            }
            return ps.ToArray();
        }

        static void Segs(Polyline pl, Dictionary<string, List<Seg>> to)
        {
            int n = pl.NumberOfVertices;
            if (n > 8 || pl.HasBulges) return;
            for (int i = 0; i + 1 < n + (pl.Closed ? 1 : 0); i++) AddSeg(to, pl.Layer, pl.GetPoint3dAt(i), pl.GetPoint3dAt((i + 1) % n));
        }

        static void AddSeg(Dictionary<string, List<Seg>> to, string layer, Point3d a, Point3d b)
        {
            if (!to.TryGetValue(layer, out var l)) to[layer] = l = new List<Seg>();
            l.Add(new Seg { X0 = a.X, Y0 = a.Y, X1 = b.X, Y1 = b.Y });
        }
    }
}
