// 报审图框视口重排：所有详图布局统一一个标准比例（默认 1:300），按场地内容自动切块，每张一个主视口。
// - 画图区 = 模板布局（第一个有关键图的布局）里主视口的外包矩形；关键图小视口占的角从主视口里挖掉（非矩形视口）。
// - 场地范围 = 原来各详图视口看的范围的并集里、外部参照/模型里真正有图形的部分（10 m 网格统计）。
// - 切块：横竖按等距铺满，相邻块重叠 ov（默认横 45 m、竖 30 m，保证被关键图角挡住的部分在邻图上能看到）；没有图形的块跳过。
// - 布局不够就复制模板布局补上，多了删掉；总图布局（比例最小、没有关键图的那张）换成标准比例并画上各张图的索引框。
// - 每张主视口四边标「接 XX」；最后调用关键图更新。重复运行会先删掉上次生成的视口和标注。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Geometry;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace Thl.Acad.Sheets
{
    static class Relayout
    {
        public const string MarkLayer = "THL-接图";
        public const string IndexLayer = "THL-索引";
        const string Tag = "THL_RELAYOUT";

        public sealed class Opts { public int Scale = 300; public double OvX = 10000, OvY = 30000; public int MinPts = 30; public int[] OverviewScales = { 1000, 1250, 1500, 2000, 2500, 3000, 4000, 5000 };
            public List<(string layout, Point2d from, Point2d to)> Moves = new List<(string, Point2d, Point2d)>();
            /// <summary>「2|1000,2000|1500,2000/5|…」（布局|原视口中心|新中心）；原中心可空（「2||1500,2000」= 这张图最大的主视口）</summary>
            public static List<(string, Point2d, Point2d)> ParseMoves(string s)
            {
                var r = new List<(string, Point2d, Point2d)>();
                foreach (var part in (s ?? "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = part.Split('|'); if (p.Length != 3) continue;
                    Point2d P(string xy) { if (xy.Trim().Length == 0) return new Point2d(double.NaN, double.NaN); var a = xy.Split(','); return new Point2d(double.Parse(a[0], CultureInfo.InvariantCulture), double.Parse(a[1], CultureInfo.InvariantCulture)); }
                    r.Add((p[0].Trim(), P(p[1]), P(p[2])));
                }
                return r;
            }
        }

        sealed class Tile { public double X0, Y0, X1, Y1; public int Row, Col, Pts; public int No; public string Layout; }

        static bool IsOverall(Viewport v, int idx, double frame) => idx == 0 || (Math.Abs(v.CustomScale - 1) < 1e-9 && v.Width * v.Height > frame * 0.9);

        static readonly System.Text.RegularExpressions.Regex ScaleText = new System.Text.RegularExpressions.Regex(@"^(AS SHOWN?|1\s*:\s*\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>保持原排法：每个视口位置、大小、看的中心都不变，只把比例统一成标准比例（详图 scale，总图取不小于原比例的最近标准比例）。</summary>
        public static string Keep(Document doc, Opts o, Action<string> log)
        {
            var db = doc.Database;
            int nDetail = 0; var report = new List<string>();
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var los = Sheets.Entries(ld).Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).Where(l => !l.ModelType).OrderBy(l => l.TabOrder).ToList();
                foreach (var lo in los)
                {
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead);
                    var vps = ps.Cast<ObjectId>().Where(i => i.ObjectClass.DxfName == "VIEWPORT").Select(i => (Viewport)tr.GetObject(i, OpenMode.ForRead)).ToList();
                    var win = lo.PlotWindowArea; double fw = win.MaxPoint.X - win.MinPoint.X, fh = win.MaxPoint.Y - win.MinPoint.Y;
                    if (fw <= 0 || fh <= 0) { fw = lo.Limits.MaxPoint.X - lo.Limits.MinPoint.X; fh = lo.Limits.MaxPoint.Y - lo.Limits.MinPoint.Y; }
                    double frame = Math.Max(1, fw * fh);
                    var real = vps.Where((v, i) => !IsOverall(v, i, frame) && v.CustomScale > 0).ToList();
                    if (real.Count == 0) continue;
                    var key = real.Count > 1 ? real.Where(v => v.Width * v.Height < frame * 0.06 && v.Width > 20 && v.Height > 15).OrderBy(v => v.Width * v.Height).FirstOrDefault() : null;
                    var mains = real.Where(v => key == null || v.ObjectId != key.ObjectId).ToList();
                    int target;
                    if (key == null)
                    {
                        // 总图：取不小于原比例的最近标准比例（看到的范围不缩小）
                        double orig = 1 / mains.Min(v => v.CustomScale);
                        target = o.OverviewScales.Where(s => s >= orig * 0.98).DefaultIfEmpty(o.OverviewScales.Last()).First();
                    }
                    else { target = o.Scale; nDetail++; }
                    var olds = new List<string>();
                    foreach (var v in mains)
                    {
                        olds.Add("1:" + Math.Round(1 / v.CustomScale));
                        v.UpgradeOpen(); bool lk = v.Locked; v.Locked = false;
                        v.CustomScale = 1.0 / target;     // 视图中心不变
                        // 指定挪中心：布局名|原中心x,y|新中心x,y（模板里没对准的视口）
                        // 原中心不填（NaN）= 这张图最大的那个主视口
                        var biggest = mains.OrderByDescending(x => x.Width * x.Height).First().ObjectId;
                        foreach (var mv in o.Moves.Where(m => m.layout == lo.LayoutName))
                        {
                            bool hit = double.IsNaN(mv.from.X) ? v.ObjectId == biggest : Math.Abs(v.ViewCenter.X - mv.from.X) < 50 && Math.Abs(v.ViewCenter.Y - mv.from.Y) < 50;
                            if (!hit) continue;
                            var was = v.ViewCenter; v.ViewCenter = mv.to;
                            report.Add($"布局「{lo.LayoutName}」视口中心 ({was.X:0},{was.Y:0}) → ({mv.to.X:0},{mv.to.Y:0})");
                        }
                        v.Locked = true;
                    }
                    report.Add($"布局「{lo.LayoutName}」{string.Join("/", olds)} → 1:{target}");
                    foreach (ObjectId id in ps)
                    {
                        var e = tr.GetObject(id, OpenMode.ForRead);
                        if (e is MText mt && ScaleText.IsMatch(mt.Text.Trim())) { mt.UpgradeOpen(); mt.Contents = mt.Contents.Replace(mt.Text.Trim(), "1:" + target); }
                        else if (e is DBText dt && ScaleText.IsMatch(dt.TextString.Trim())) { dt.UpgradeOpen(); dt.TextString = "1:" + target; }
                    }
                }
                tr.Commit();
            }
            foreach (var r in report) log(r);
            KeyPlan.Update(doc, log);
            return $"统一比例完成：{nDetail} 张详图 1:{o.Scale}，视口位置和排法不变";
        }

        /// <summary>
        /// 图例：从 Revit 导出的图例 DWG 里取最左边那一栏（按横向空隙自动切开，右边的井类型表不要），
        /// 做成块插到每张详图的指定框里（图纸空间，按框缩放，左上角对齐）。重复运行会替换。
        /// </summary>
        public static string Legend(Document doc, string dwg, Extents2d box, Action<string> log)
        {
            var db = doc.Database;
            const string LegLayer = "THL-图例";
            string bname = "THL-图例-" + System.IO.Path.GetFileNameWithoutExtension(dwg);
            double w, h; int nsel;
            using (var src = new Database(false, true))
            {
                src.ReadDwgFile(dwg, System.IO.FileShare.ReadWrite, true, null); src.CloseInput(true);
                var items = new List<(ObjectId id, Extents3d ex, bool text)>();
                using (var tr = src.TransactionManager.StartOpenCloseTransaction())
                {
                    var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(src), OpenMode.ForRead);
                    foreach (ObjectId id in ms)
                    {
                        if (!(tr.GetObject(id, OpenMode.ForRead) is Entity e)) continue;
                        try { var b = e.GeometricExtents; items.Add((id, b, e is DBText || e is MText)); } catch { }
                    }
                    tr.Commit();
                }
                if (items.Count == 0) return "图例：DWG 里没有图形。";
                double gx0 = items.Min(i => i.ex.MinPoint.X), gx1 = items.Max(i => i.ex.MaxPoint.X);
                // 横向扫：非文字图形按左边排序，第一个大于总宽 0.3% 的空隙就是第一栏的右边界
                var geo = items.Where(i => !i.text).OrderBy(i => i.ex.MinPoint.X).ToList();
                double cut = gx1, cur = double.MinValue, gap = (gx1 - gx0) * 0.003;
                foreach (var g in geo)
                {
                    if (cur > double.MinValue && g.ex.MinPoint.X > cur + gap) { cut = cur; break; }
                    cur = Math.Max(cur, g.ex.MaxPoint.X);
                }
                var sel = items.Where(i => i.text ? i.ex.MinPoint.X < cut : i.ex.MaxPoint.X <= cut + 1e-6).ToList();
                nsel = sel.Count;
                double sx0 = sel.Min(i => i.ex.MinPoint.X), sx1 = sel.Max(i => i.ex.MaxPoint.X), sy0 = sel.Min(i => i.ex.MinPoint.Y), sy1 = sel.Max(i => i.ex.MaxPoint.Y);
                w = sx1 - sx0; h = sy1 - sy0;
                using (doc.LockDocument())
                {
                    ObjectId btrId;
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                        BlockTableRecord btr;
                        if (bt.Has(bname))
                        {
                            btr = (BlockTableRecord)tr.GetObject(bt[bname], OpenMode.ForWrite);
                            foreach (ObjectId id in btr) tr.GetObject(id, OpenMode.ForWrite).Erase();
                        }
                        else
                        {
                            bt.UpgradeOpen(); btr = new BlockTableRecord { Name = bname };
                            bt.Add(btr); tr.AddNewlyCreatedDBObject(btr, true);
                        }
                        btr.Origin = new Point3d(sx0, sy1, 0);   // 左上角做基点
                        btrId = btr.ObjectId;
                        tr.Commit();
                    }
                    var map = new IdMapping();
                    src.WblockCloneObjects(new ObjectIdCollection(sel.Select(i => i.id).ToArray()), btrId, map, DuplicateRecordCloning.Ignore, false);
                    double s = Math.Min((box.MaxPoint.X - box.MinPoint.X) / w, (box.MaxPoint.Y - box.MinPoint.Y) / h);
                    int n = 0;
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        Zones.EnsureLayer(db, tr, LegLayer, 7, true);
                        var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        foreach (var de in Sheets.Entries(ld))
                        {
                            var lo = (Layout)tr.GetObject(de.Value, OpenMode.ForRead);
                            if (lo.ModelType) continue;
                            var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                            // 只放有关键图的详图布局（有 THL-关键图 标记的）
                            bool detail = ps.Cast<ObjectId>().Any(i => tr.GetObject(i, OpenMode.ForRead) is Entity e && e.Layer == KeyPlan.Layer);
                            foreach (ObjectId id in ps) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer == LegLayer) { e.UpgradeOpen(); e.Erase(); }
                            if (!detail) continue;
                            var br = new BlockReference(new Point3d(box.MinPoint.X, box.MaxPoint.Y, 0), btrId) { ScaleFactors = new Scale3d(s) };
                            br.SetDatabaseDefaults(db); br.Layer = LegLayer;
                            ps.AppendEntity(br); tr.AddNewlyCreatedDBObject(br, true);
                            n++;
                        }
                        tr.Commit();
                    }
                    log?.Invoke($"图例：取了最左边一栏 {nsel} 个图形，缩放到 {w * s:0}×{h * s:0} mm，放进 {n} 张详图");
                    return $"图例已放 {n} 张";
                }
            }
        }

        public static string Run(Document doc, Opts o, Action<string> log)
        {
            var db = doc.Database;
            double mpu = 1.0;   // 图纸 mm : 模型 mm
            string tplName = null, ovName = null;
            Extents2d region = default, keyRect = default; bool hasKey = false;
            string vpLayer = "0";
            var detailLayouts = new List<string>();
            var roi = new List<Point2d>();
            double frameArea = 0;

            // ---------- 1. 读现状：模板布局、画图区、关键图位置、原视口看的范围 ----------
            using (doc.LockDocument())
            using (var tr = db.TransactionManager.StartTransaction())
            {
                var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                var los = Sheets.Entries(ld).Select(e => (Layout)tr.GetObject(e.Value, OpenMode.ForRead)).Where(l => !l.ModelType).OrderBy(l => l.TabOrder).ToList();
                double ovScale = double.MaxValue;
                foreach (var lo in los)
                {
                    var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForRead);
                    var vps = ps.Cast<ObjectId>().Where(i => i.ObjectClass.DxfName == "VIEWPORT").Select(i => (Viewport)tr.GetObject(i, OpenMode.ForRead)).ToList();
                    var win = lo.PlotWindowArea; double fw = win.MaxPoint.X - win.MinPoint.X, fh = win.MaxPoint.Y - win.MinPoint.Y;
                    if (fw <= 0 || fh <= 0) { fw = lo.Limits.MaxPoint.X - lo.Limits.MinPoint.X; fh = lo.Limits.MaxPoint.Y - lo.Limits.MinPoint.Y; }
                    double frame = Math.Max(1, fw * fh); frameArea = Math.Max(frameArea, frame);
                    var real = vps.Where((v, i) => !IsOverall(v, i, frame) && v.CustomScale > 0).ToList();
                    if (real.Count == 0) continue;
                    var key = real.Count > 1 ? real.Where(v => v.Width * v.Height < frame * 0.06 && v.Width > 20 && v.Height > 15).OrderBy(v => v.Width * v.Height).FirstOrDefault() : null;
                    var mains = real.Where(v => key == null || v.ObjectId != key.ObjectId).ToList();
                    if (key == null)
                    {
                        // 没有关键图 = 总图那张（取比例最小的）
                        double s = mains.Min(v => v.CustomScale);
                        if (s < ovScale) { ovScale = s; ovName = lo.LayoutName; }
                        continue;
                    }
                    detailLayouts.Add(lo.LayoutName);
                    foreach (var v in mains)
                    {
                        double cs = v.CustomScale; var vc = v.ViewCenter; var c = v.CenterPoint;
                        double w = v.Width / 2, h = v.Height / 2;
                        foreach (var (px, py) in new[] { (c.X - w, c.Y - h), (c.X + w, c.Y + h) })
                            roi.Add(new Point2d(vc.X + (px - c.X) / cs, vc.Y + (py - c.Y) / cs));
                    }
                    if (tplName == null)
                    {
                        tplName = lo.LayoutName;
                        double x0 = mains.Min(v => v.CenterPoint.X - v.Width / 2), x1 = mains.Max(v => v.CenterPoint.X + v.Width / 2);
                        double y0 = mains.Min(v => v.CenterPoint.Y - v.Height / 2), y1 = mains.Max(v => v.CenterPoint.Y + v.Height / 2);
                        region = new Extents2d(x0, y0, x1, y1);
                        keyRect = new Extents2d(key.CenterPoint.X - key.Width / 2, key.CenterPoint.Y - key.Height / 2, key.CenterPoint.X + key.Width / 2, key.CenterPoint.Y + key.Height / 2);
                        hasKey = true;
                        vpLayer = mains[0].Layer;
                    }
                }
                tr.Commit();
            }
            if (tplName == null) return "视口重排：没找到带关键图的详图布局（右上角小视口），不知道画图区在哪。";
            double rw = region.MaxPoint.X - region.MinPoint.X, rh = region.MaxPoint.Y - region.MinPoint.Y;
            log($"模板布局「{tplName}」：画图区 {rw:0}×{rh:0} mm，关键图 {keyRect.MaxPoint.X - keyRect.MinPoint.X:0}×{keyRect.MaxPoint.Y - keyRect.MinPoint.Y:0} mm；原详图布局 {detailLayouts.Count} 张，总图布局「{ovName ?? "无"}」");

            // ---------- 2. 场地内容：10 m 网格统计外部参照 + 模型空间的图形点 ----------
            double rx0 = roi.Min(p => p.X), rx1 = roi.Max(p => p.X), ry0 = roi.Min(p => p.Y), ry1 = roi.Max(p => p.Y);
            double padR = Math.Max(rx1 - rx0, ry1 - ry0) * 0.03; rx0 -= padR; rx1 += padR; ry0 -= padR; ry1 += padR;
            const double cell = 10000;
            var grid = new Dictionary<(int, int), int>();
            int Cx(double x) => (int)Math.Floor((x - rx0) / cell); int Cy(double y) => (int)Math.Floor((y - ry0) / cell);
            int total = 0;
            using (var tr = db.TransactionManager.StartOpenCloseTransaction())
            {
                void Add(Point3d q, Matrix3d xf)
                {
                    var w = q.TransformBy(xf);
                    if (w.X < rx0 || w.X > rx1 || w.Y < ry0 || w.Y > ry1) return;
                    var k = (Cx(w.X), Cy(w.Y)); grid.TryGetValue(k, out var n); grid[k] = n + 1; total++;
                }
                void Take(Entity e, Matrix3d xf, int depth)
                {
                    switch (e)
                    {
                        case Line l: Add(l.StartPoint, xf); Add(l.EndPoint, xf); break;
                        case Polyline pl: for (int i = 0; i < pl.NumberOfVertices; i++) Add(pl.GetPoint3dAt(i), xf); break;
                        case Circle c: Add(c.Center, xf); break;
                        case Arc a: Add(a.Center, xf); break;
                        case DBText t: Add(t.Position, xf); break;
                        case MText m: Add(m.Location, xf); break;
                        case BlockReference br:
                            Add(br.Position, xf);
                            if (depth < 2)
                            {
                                var b = (BlockTableRecord)tr.GetObject(br.BlockTableRecord, OpenMode.ForRead);
                                var x2 = xf * br.BlockTransform; int k = 0;
                                foreach (ObjectId cid in b) { if (++k > 20000) break; if (tr.GetObject(cid, OpenMode.ForRead) is Entity ce) Take(ce, x2, depth + 1); }
                            }
                            break;
                    }
                }
                var ms = (BlockTableRecord)tr.GetObject(SymbolUtilityServices.GetBlockModelSpaceId(db), OpenMode.ForRead);
                foreach (ObjectId id in ms)
                    if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer != "定位" && e.Layer != MarkLayer && e.Layer != IndexLayer && e.Layer != KeyPlan.Layer && e.Layer != Zones.Layer) Take(e, Matrix3d.Identity, 0);
                tr.Commit();
            }
            var occ = grid.Where(kv => kv.Value >= 2).Select(kv => kv.Key).ToList();
            if (occ.Count == 0) return "视口重排：原视口范围里没有图形（外部参照没加载？）。";
            // 边上零星的几格（围墙外的文字、坐标点）不算：两边各去掉累计不到 0.3% 点数的列/行
            int Trim(IEnumerable<IGrouping<int, KeyValuePair<(int, int), int>>> groups, bool fromLow)
            {
                var g = (fromLow ? groups.OrderBy(x => x.Key) : groups.OrderByDescending(x => x.Key)).ToList();
                long acc = 0, lim = (long)(total * 0.003);
                foreach (var x in g) { acc += x.Sum(kv => kv.Value); if (acc > lim) return x.Key; }
                return g.Last().Key;
            }
            var occG = grid.Where(kv => kv.Value >= 2).ToList();
            int ix0 = Trim(occG.GroupBy(kv => kv.Key.Item1), true), ix1 = Trim(occG.GroupBy(kv => kv.Key.Item1), false);
            int iy0 = Trim(occG.GroupBy(kv => kv.Key.Item2), true), iy1 = Trim(occG.GroupBy(kv => kv.Key.Item2), false);
            double cx0 = rx0 + ix0 * cell, cx1 = rx0 + (ix1 + 1) * cell;
            double cy0 = ry0 + iy0 * cell, cy1 = ry0 + (iy1 + 1) * cell;
            log($"场地图形范围 {(cx1 - cx0) / 1000:0}×{(cy1 - cy0) / 1000:0} m（{total} 个点）");

            // ---------- 3. 切块 ----------
            double tw = rw * o.Scale / mpu, th = rh * o.Scale / mpu;
            (int n, double step) Split(double len, double tile, double ov)
            {
                if (len <= tile) return (1, 0);
                int n = (int)Math.Ceiling((len - ov) / (tile - ov));
                return (n, (len - tile) / (n - 1));
            }
            // 关键图挡住每张右上角：上下重叠至少要比关键图高，被挡的那块在上一张图里能看到；最上一排再往上让出关键图的高度
            double keyH = hasKey ? Math.Max(0, region.MaxPoint.Y - keyRect.MinPoint.Y) * o.Scale / mpu + 2000 : 0;
            o.OvY = Math.Max(o.OvY, keyH);
            cy1 += keyH;
            var (nx, sx) = Split(cx1 - cx0, tw, o.OvX);
            var (ny, sy) = Split(cy1 - cy0, th, o.OvY);
            double bx = nx == 1 ? (cx0 + cx1 - tw) / 2 : cx0, by = ny == 1 ? (cy0 + cy1 + th) / 2 : cy1;   // 从左上开始
            var tiles = new List<Tile>();
            for (int r = 0; r < ny; r++)
                for (int c = 0; c < nx; c++)
                {
                    var t = new Tile { Row = r, Col = c, X0 = bx + c * sx, Y1 = by - r * sy };
                    t.X1 = t.X0 + tw; t.Y0 = t.Y1 - th;
                    t.Pts = grid.Where(kv => { double gx = rx0 + (kv.Key.Item1 + 0.5) * cell, gy = ry0 + (kv.Key.Item2 + 0.5) * cell; return gx > t.X0 && gx < t.X1 && gy > t.Y0 && gy < t.Y1; }).Sum(kv => kv.Value);
                    tiles.Add(t);
                }
            var keep = tiles.Where(t => t.Pts >= o.MinPts).ToList();
            log($"1:{o.Scale} 每张看 {tw / 1000:0}×{th / 1000:0} m，铺 {nx} 列 × {ny} 行，有图形的 {keep.Count} 张（跳过 {tiles.Count - keep.Count} 张空白）");
            for (int i = 0; i < keep.Count; i++) keep[i].No = i;

            // ---------- 4. 布局：清空模板主视口 → 补/删布局 ----------
            var lm = LayoutManager.Current;
            using (doc.LockDocument())
            {
                using (var tr = db.TransactionManager.StartTransaction())
                {
                    var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                    foreach (var name in detailLayouts)
                    {
                        var lo = (Layout)tr.GetObject(ld.GetAt(name), OpenMode.ForRead);
                        var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                        var vps = ps.Cast<ObjectId>().Where(i => i.ObjectClass.DxfName == "VIEWPORT").Select(i => (Viewport)tr.GetObject(i, OpenMode.ForRead)).ToList();
                        foreach (var (v, i) in vps.Select((v, i) => (v, i)))
                        {
                            if (IsOverall(v, i, frameArea)) continue;
                            bool isKey = Math.Abs(v.CenterPoint.X - (keyRect.MinPoint.X + keyRect.MaxPoint.X) / 2) < 1 && Math.Abs(v.CenterPoint.Y - (keyRect.MinPoint.Y + keyRect.MaxPoint.Y) / 2) < 1;
                            if (isKey) continue;
                            var clip = v.NonRectClipOn ? v.NonRectClipEntityId : ObjectId.Null;
                            v.UpgradeOpen(); v.Locked = false; v.Erase();
                            if (!clip.IsNull) { var ce = tr.GetObject(clip, OpenMode.ForWrite, true); if (!ce.IsErased) ce.Erase(); }
                        }
                        foreach (ObjectId id in ps)
                            if (tr.GetObject(id, OpenMode.ForRead) is Entity e && (e.Layer == MarkLayer || e.Layer == KeyPlan.Layer)) { e.UpgradeOpen(); e.Erase(); }
                    }
                    tr.Commit();
                }
                // 补布局：复制模板（这时模板里只剩图框 + 关键图视口）
                var names = new List<string>(detailLayouts);
                int next = 1;
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                    var allNames = Sheets.Entries(ld).Select(e => e.Key).ToList();
                    while (names.Count < keep.Count)
                    {
                        string nn; do nn = (detailLayouts.Count + next++).ToString(CultureInfo.InvariantCulture); while (allNames.Contains(nn) || names.Contains(nn));
                        names.Add(nn);
                    }
                    tr.Commit();
                }
                int tab = 0;
                using (var tr = db.TransactionManager.StartOpenCloseTransaction())
                {
                    var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                    tab = Sheets.Entries(ld).Select(e => ((Layout)tr.GetObject(e.Value, OpenMode.ForRead)).TabOrder).Max();
                    tr.Commit();
                }
                foreach (var nn in names.Skip(detailLayouts.Count)) lm.CloneLayout(tplName, nn, ++tab);
                foreach (var extra in names.Skip(keep.Count).ToList()) { lm.DeleteLayout(extra); names.Remove(extra); }
                for (int i = 0; i < keep.Count; i++) keep[i].Layout = names[i];
                if (names.Count != detailLayouts.Count) log($"布局：原 {detailLayouts.Count} 张 → 现 {names.Count} 张");

                // ---------- 5. 每张建主视口 ----------
                foreach (var t in keep)
                {
                    lm.CurrentLayout = t.Layout;
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        var lo = (Layout)tr.GetObject(ld.GetAt(t.Layout), OpenMode.ForRead);
                        var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                        Zones.EnsureLayer(db, tr, MarkLayer, 1, true);
                        var vp = new Viewport();
                        vp.SetDatabaseDefaults(db);
                        vp.CenterPoint = new Point3d((region.MinPoint.X + region.MaxPoint.X) / 2, (region.MinPoint.Y + region.MaxPoint.Y) / 2, 0);
                        vp.Width = rw; vp.Height = rh; vp.Layer = vpLayer;
                        ps.AppendEntity(vp); tr.AddNewlyCreatedDBObject(vp, true);
                        vp.ViewDirection = Vector3d.ZAxis; vp.ViewTarget = Point3d.Origin; vp.TwistAngle = 0;
                        vp.ViewCenter = new Point2d((t.X0 + t.X1) / 2, (t.Y0 + t.Y1) / 2);
                        vp.CustomScale = mpu / o.Scale;
                        try { vp.On = true; } catch { }
                        // 关键图压住的角挖掉
                        if (hasKey && keyRect.MinPoint.X < region.MaxPoint.X && keyRect.MinPoint.Y < region.MaxPoint.Y)
                        {
                            double x0 = region.MinPoint.X, y0 = region.MinPoint.Y, x1 = region.MaxPoint.X, y1 = region.MaxPoint.Y;
                            double kx = keyRect.MinPoint.X - 2, ky = keyRect.MinPoint.Y - 2;
                            var pl = new Polyline(); pl.SetDatabaseDefaults(db);
                            var pts = new[] { (x0, y0), (x1, y0), (x1, ky), (kx, ky), (kx, y1), (x0, y1) };
                            for (int i = 0; i < pts.Length; i++) pl.AddVertexAt(i, new Point2d(pts[i].Item1, pts[i].Item2), 0, 0, 0);
                            pl.Closed = true; pl.Layer = vpLayer;
                            ps.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                            vp.NonRectClipEntityId = pl.ObjectId; vp.NonRectClipOn = true;
                        }
                        vp.Locked = true;
                        // 接图标注
                        void Mark(Tile nb, double x, double y, double rot, AttachmentPoint ap)
                        {
                            if (nb == null) return;
                            var m = new MText(); m.SetDatabaseDefaults(db);
                            m.Contents = $"接 {nb.No + 1:00} / SEE SHEET {nb.No + 1:00}"; m.TextHeight = 3.5; m.Location = new Point3d(x, y, 0);
                            m.Attachment = ap; m.Rotation = rot; m.Layer = MarkLayer; m.ColorIndex = 256;
                            m.BackgroundFill = true; m.UseBackgroundColor = true; m.BackgroundScaleFactor = 1.2;
                            ps.AppendEntity(m); tr.AddNewlyCreatedDBObject(m, true);
                        }
                        Tile Nb(int dr, int dc) => keep.FirstOrDefault(k => k.Row == t.Row + dr && k.Col == t.Col + dc);
                        double mx = (region.MinPoint.X + region.MaxPoint.X) / 2, my = (region.MinPoint.Y + region.MaxPoint.Y) / 2;
                        Mark(Nb(-1, 0), mx, region.MaxPoint.Y - 3, 0, AttachmentPoint.TopCenter);
                        Mark(Nb(1, 0), mx, region.MinPoint.Y + 3, 0, AttachmentPoint.BottomCenter);
                        Mark(Nb(0, -1), region.MinPoint.X + 3, my, Math.PI / 2, AttachmentPoint.TopCenter);
                        Mark(Nb(0, 1), region.MaxPoint.X - 3, my, -Math.PI / 2, AttachmentPoint.TopCenter);
                        // 图签比例
                        foreach (ObjectId id in ps)
                        {
                            var e = tr.GetObject(id, OpenMode.ForRead);
                            if (e is MText mt && System.Text.RegularExpressions.Regex.IsMatch(mt.Text.Trim(), @"^(AS SHOWN?|1\s*:\s*\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                            { mt.UpgradeOpen(); mt.Contents = mt.Contents.Replace(mt.Text.Trim(), "1:" + o.Scale); }
                            else if (e is DBText dt && System.Text.RegularExpressions.Regex.IsMatch(dt.TextString.Trim(), @"^(AS SHOWN?|1\s*:\s*\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                            { dt.UpgradeOpen(); dt.TextString = "1:" + o.Scale; }
                        }
                        tr.Commit();
                    }
                }

                // ---------- 6. 总图：标准比例 + 索引框 ----------
                if (ovName != null)
                {
                    lm.CurrentLayout = ovName;
                    using (var tr = db.TransactionManager.StartTransaction())
                    {
                        var ld = (DBDictionary)tr.GetObject(db.LayoutDictionaryId, OpenMode.ForRead);
                        var lo = (Layout)tr.GetObject(ld.GetAt(ovName), OpenMode.ForRead);
                        var ps = (BlockTableRecord)tr.GetObject(lo.BlockTableRecordId, OpenMode.ForWrite);
                        var vps = ps.Cast<ObjectId>().Where(i => i.ObjectClass.DxfName == "VIEWPORT").Select(i => (Viewport)tr.GetObject(i, OpenMode.ForRead)).ToList();
                        var ov = vps.Where((v, i) => !IsOverall(v, i, frameArea) && v.CustomScale > 0).OrderBy(v => v.CustomScale).FirstOrDefault();
                        if (ov != null)
                        {
                            foreach (ObjectId id in ps) if (tr.GetObject(id, OpenMode.ForRead) is Entity e && e.Layer == IndexLayer) { e.UpgradeOpen(); e.Erase(); }
                            double ax0 = keep.Min(k => k.X0), ax1 = keep.Max(k => k.X1), ay0 = keep.Min(k => k.Y0), ay1 = keep.Max(k => k.Y1);
                            int s = o.OverviewScales.FirstOrDefault(sc => (ax1 - ax0) / sc <= ov.Width * 0.97 && (ay1 - ay0) / sc <= ov.Height * 0.97);
                            if (s == 0) s = o.OverviewScales.Last();
                            ov.UpgradeOpen(); bool lk = ov.Locked; ov.Locked = false;
                            ov.ViewDirection = Vector3d.ZAxis; ov.ViewTarget = Point3d.Origin; ov.TwistAngle = 0;
                            var c = new Point2d((ax0 + ax1) / 2, (ay0 + ay1) / 2);
                            ov.ViewCenter = c; ov.CustomScale = 1.0 / s; ov.Locked = true;
                            Zones.EnsureLayer(db, tr, IndexLayer, 1, true);
                            var pc = ov.CenterPoint;
                            Point2d P(double x, double y) => new Point2d(pc.X + (x - c.X) / s, pc.Y + (y - c.Y) / s);
                            foreach (var t in keep)
                            {
                                var pl = new Polyline(); pl.SetDatabaseDefaults(db);
                                var a = P(t.X0, t.Y0); var b = P(t.X1, t.Y1);
                                pl.AddVertexAt(0, a, 0, 0.5, 0.5); pl.AddVertexAt(1, new Point2d(b.X, a.Y), 0, 0.5, 0.5); pl.AddVertexAt(2, b, 0, 0.5, 0.5); pl.AddVertexAt(3, new Point2d(a.X, b.Y), 0, 0.5, 0.5);
                                pl.Closed = true; pl.Layer = IndexLayer; pl.ColorIndex = 256;
                                ps.AppendEntity(pl); tr.AddNewlyCreatedDBObject(pl, true);
                                var m = new MText(); m.SetDatabaseDefaults(db);
                                m.Contents = $"{t.No + 1:00}"; m.TextHeight = 8; m.Location = new Point3d(a.X + 3, b.Y - 3, 0); m.Attachment = AttachmentPoint.TopLeft;
                                m.Layer = IndexLayer; m.ColorIndex = 256; m.BackgroundFill = true; m.UseBackgroundColor = true;
                                ps.AppendEntity(m); tr.AddNewlyCreatedDBObject(m, true);
                            }
                            foreach (ObjectId id in ps)
                                if (tr.GetObject(id, OpenMode.ForRead) is MText mt && System.Text.RegularExpressions.Regex.IsMatch(mt.Text.Trim(), @"^(AS SHOWN?|1\s*:\s*\d+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                                { mt.UpgradeOpen(); mt.Contents = mt.Contents.Replace(mt.Text.Trim(), "1:" + s); }
                            log($"总图「{ovName}」：1:{s}，画了 {keep.Count} 个索引框");
                        }
                        tr.Commit();
                    }
                }
            }
            var kp = KeyPlan.Update(doc, log);
            return $"视口重排完成：{keep.Count} 张详图，统一 1:{o.Scale}";
        }
    }
}
