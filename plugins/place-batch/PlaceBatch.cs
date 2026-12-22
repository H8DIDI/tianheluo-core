using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>批量放置：房间居中、按网格、随机、按 DWG 图块、按链接里的族、柱底柱顶；灯具风口对齐吊顶网格。</summary>
public class PlaceBatchCommand : KitCommand
{
    protected override string Title => "批量放置构件";
    private Ctx _c = null!; private Document _d = null!;
    private static readonly BuiltInCategory[] Cats =
    {
        BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_LightingDevices, BuiltInCategory.OST_ElectricalFixtures, BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_FireAlarmDevices, BuiltInCategory.OST_SecurityDevices,
        BuiltInCategory.OST_CommunicationDevices, BuiltInCategory.OST_DataDevices, BuiltInCategory.OST_DuctTerminal, BuiltInCategory.OST_Sprinklers, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures, BuiltInCategory.OST_Furniture, BuiltInCategory.OST_FurnitureSystems,
        BuiltInCategory.OST_Casework, BuiltInCategory.OST_SpecialityEquipment, BuiltInCategory.OST_Planting, BuiltInCategory.OST_Site, BuiltInCategory.OST_Parking, BuiltInCategory.OST_Entourage, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns
    };
    private List<FamilySymbol> _s = null!;

    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        int m = Menu.Show(Title, "按什么来放？", "房间正中间放一个", "房间里按间距排成网格", "房间里随机撒点（树、人、家具示意）", "DWG 图块的位置", "链接模型里某个族的位置", "柱底或柱顶（柱帽、柱脚、节点）", "把已有的灯具、风口、喷头对齐到吊顶网格");
        if (m < 0) return;
        if (m == 6) { Snap(); return; }
        _s = _c.Symbols(Cats).Where(s => s.Family.FamilyPlacementType is FamilyPlacementType.OneLevelBased or FamilyPlacementType.WorkPlaneBased or FamilyPlacementType.TwoLevelsBased).ToList();
        if (_s.Count == 0) throw new KitException("项目里没有能直接放置的族。请先载入「基于标高」或「基于工作平面」的族。");
        switch (m) { case 0: case 1: case 2: Rooms(m); break; case 3: Blocks(); break; case 4: FromLink(); break; case 5: ColumnEnds(); break; }
    }

    private Ask Sym(Ask a) => a.Choice("s", "放哪个族类型", _s.Select(K.TypeName).ToList());

    private void Put(IList<(XYZ P, double Rot, Level L, string N)> pts, FamilySymbol s, double off, string tail = "")
    {
        if (pts.Count == 0) throw new KitException("没有算出可放的位置。" + tail);
        if (pts.Count > 5000) throw new KitException($"一共 {pts.Count} 个位置，太多了（上限 5000）。请加大间距或少选一些。");
        var ids = new List<ElementId>(); (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => { K.Use(s); r = _c.Each(pts, p => p.N, p =>
        {
            double z = p.L.ProjectElevation; var f = _d.Create.NewFamilyInstance(p.P.At(z), s, p.L, StructuralType.NonStructural);
            double want = p.P.Z + off - z; if (!f.Set(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, want) && !f.Set(BuiltInParameter.INSTANCE_ELEVATION_PARAM, want) && !f.Set(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, want) && Math.Abs(want) > 1e-6) ElementTransformUtils.MoveElement(_d, f.Id, new XYZ(0, 0, want));
            if (Math.Abs(p.Rot) > 1e-6) ElementTransformUtils.RotateElement(_d, f.Id, Line.CreateBound(p.P, p.P + XYZ.BasisZ), p.Rot);
            ids.Add(f.Id);
        }); });
        _c.Select(ids.Where(i => _d.GetElement(i) != null)); _c.Done($"放了 {r.Ok} 个「{K.TypeName(s)}」，已选中。" + tail, r.Fail);
    }

    private List<Room> PickRooms()
    {
        var rs = _c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); if (rs.Count > 0) return rs;
        var id = _c.Level().Id; rs = _c.Cat(BuiltInCategory.OST_Rooms).Cast<Room>().Where(r => r.Area > 0 && r.LevelId == id).ToList();
        return rs.Count > 0 ? rs : throw new KitException("本层没有房间。请先放房间，或在平面里选中房间再运行。");
    }

    private void Rooms(int mode)
    {
        var rs = PickRooms(); var a = Sym(new Ask(Title, $"处理 {rs.Count} 个房间（没有选中房间时用当前楼层的全部）。", "place-batch-room" + mode)).Num("h", "离楼层高度 mm", mode == 1 ? 2800 : 0);
        if (mode == 1) a.Num("dx", "沿长边间距 mm", 2400, 50).Num("dy", "沿短边间距 mm", 2400, 50).Choice("fit", "排法", new[] { "间距不超过上面的数，均匀排满", "严格按上面的间距，居中排" }).Num("edge", "离墙最少 mm", 100, 0).Bool("rot", "族的方向跟着房间长边", true);
        if (mode == 2) a.Num("n", "每个房间放几个", 10, 1, 500).Num("gap", "两两最少相距 mm", 600, 0).Num("edge", "离墙最少 mm", 300, 0).Bool("rot", "随机转方向", true).Num("seed", "随机种子（同一个数结果一样）", 1);
        if (!a.Show()) return; var pts = new List<(XYZ, double, Level, string)>(); var none = new List<string>(); var rnd = new Random(mode == 2 ? (int)a.N("seed") : 0);
        foreach (var r in rs)
        {
            var loops = r.GetBoundarySegments(new SpatialElementBoundaryOptions()).Select(b => K.Points(b.Select(s => s.GetCurve())).Select(p => new P2(p.X, p.Y)).ToList()).Select(l => Geo.Clean(l, K.Ft(1))).Where(l => l.Count > 2).ToList(); if (loops.Count == 0) continue;
            var outer = loops.OrderByDescending(l => Math.Abs(Geo.Area(l))).First(); double z = r.Level.ProjectElevation + K.Ft(a.N("h")); int n0 = pts.Count; string nm = $"{r.Number} {r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()}";
            bool Ok(P2 p, double edge) => Geo.Inside(p, loops.Cast<IList<P2>>()) && loops.All(l => Geo.Dist(p, l) >= edge - 1e-6);
            void Add(P2 p, double rot) => pts.Add((new XYZ(p.X, p.Y, z), rot, r.Level, nm));
            int li = Enumerable.Range(0, outer.Count).OrderByDescending(i => (outer[(i + 1) % outer.Count] - outer[i]).Len).First(); P2 u = (outer[(li + 1) % outer.Count] - outer[li]).Unit(), v = u.Left;
            double u0 = outer.Min(p => p.Dot(u)), u1 = outer.Max(p => p.Dot(u)), v0 = outer.Min(p => p.Dot(v)), v1 = outer.Max(p => p.Dot(v));
            if (mode == 0)
            {
                P2 g = Geo.Centroid(outer);      // 形心落在房间外（L 形）时，取离墙最远的点
                if (!Ok(g, 0)) { double best = -1; for (int i = 1; i < 30; i++) for (int j = 1; j < 30; j++) { P2 q = u * (u0 + (u1 - u0) * i / 30) + v * (v0 + (v1 - v0) * j / 30); if (!Ok(q, 0)) continue; double d = loops.Min(l => Geo.Dist(q, l)); if (d > best) { best = d; g = q; } } }
                Add(g, 0);
            }
            else if (mode == 1)
            {
                List<double> Axis(double s0, double s1, double d)
                {
                    double len = s1 - s0; int n = a.I("fit") == 0 ? Math.Max(1, (int)Math.Ceiling(len / d - 1e-6)) : Math.Max(1, (int)Math.Floor(len / d + 1e-6)); double st = a.I("fit") == 0 ? len / n : d;
                    return Enumerable.Range(0, n).Select(i => (s0 + s1) / 2 + (i - (n - 1) / 2.0) * st).ToList();
                }
                double ang = a.B("rot") ? Math.Atan2(u.Y, u.X) : 0; if (ang > Math.PI / 2 + 1e-6) ang -= Math.PI; if (ang <= -Math.PI / 2 + 1e-6) ang += Math.PI;
                foreach (double y in Axis(v0, v1, K.Ft(a.N("dy")))) foreach (double x in Axis(u0, u1, K.Ft(a.N("dx")))) { P2 q = u * x + v * y; if (Ok(q, K.Ft(a.N("edge")))) Add(q, ang); }
            }
            else
            {
                var got = new List<P2>();
                for (int t = 0; t < a.N("n") * 200 && got.Count < a.N("n"); t++) { P2 q = u * (u0 + (u1 - u0) * rnd.NextDouble()) + v * (v0 + (v1 - v0) * rnd.NextDouble()); if (Ok(q, K.Ft(a.N("edge"))) && got.All(p => (p - q).Len >= K.Ft(a.N("gap")))) got.Add(q); }
                foreach (var q in got) Add(q, a.B("rot") ? rnd.NextDouble() * Math.PI * 2 : 0);
            }
            if (pts.Count == n0) none.Add(nm);
        }
        Put(pts, _s[a.I("s")], 0, none.Count > 0 ? $"\n没放下的房间：{string.Join("、", none.Take(10))}" : "");
    }

    private void Blocks()
    {
        var imp = (ImportInstance)_c.SelectedOrPick(e => e is ImportInstance, "一个 DWG").First(); var by = new Dictionary<string, List<Transform>>();
        void Walk(GeometryElement g, Transform t, bool top)
        {
            foreach (var o in g)
                if (o is GeometryInstance gi)
                {
                    var t2 = t.Multiply(gi.Transform);
                    if (!top) { string n = BlockName(gi); if (!by.TryGetValue(n, out var l)) by[n] = l = new List<Transform>(); l.Add(t2); }
                    Walk(gi.GetSymbolGeometry(), t2, false);
                }
        }
        Walk(imp.get_Geometry(new Options()), Transform.Identity, true); var ns = by.OrderBy(x => x.Key, StringComparer.CurrentCulture).ToList(); if (ns.Count == 0) throw new KitException("这个 DWG 里没有图块。");
        var lv = _c.Levels(); var a = Sym(new Ask(Title, "块名前面常带 DWG 文件名。插入点和旋转角跟图块一致。", "place-batch-cad").Checks("b", "图块（个数）", ns.Select(x => $"{x.Key}（{x.Value.Count}）").ToList(), false, 12)).Choice("lv", "放到标高", lv.Select(l => l.Name).ToList(), Math.Max(0, lv.FindIndex(l => l.Id == _c.Level().Id))).Num("h", "离标高高度 mm", 0).Num("rot", "再多转 度", 0).Bool("dup", "位置相同的只放一个", true);
        if (!a.Show()) return; var L = lv[a.I("lv")]; var pts = new List<(XYZ, double, Level, string)>(); var seen = new HashSet<(long, long)>();
        foreach (var kv in a.L("b").Select(i => ns[i])) foreach (var t in kv.Value) { if (a.B("dup") && !seen.Add(((long)Math.Round(t.Origin.X * 100), (long)Math.Round(t.Origin.Y * 100)))) continue; pts.Add((t.Origin.At(L.ProjectElevation), Math.Atan2(t.BasisX.Y, t.BasisX.X) + a.N("rot") * Math.PI / 180, L, kv.Key)); }
        Put(pts, _s[a.I("s")], K.Ft(a.N("h")));
    }
    private string BlockName(GeometryInstance gi)
    {
        // 2023 起 Symbol 属性弃用，改从几何编号取元素；两种都走反射，一个 DLL 通用
        object? s = typeof(GeometryInstance).GetProperty("Symbol")?.GetValue(gi);
        if (s is null && typeof(GeometryInstance).GetMethod("GetSymbolGeometryId") is { } m) { object id = m.Invoke(gi, null)!; if (id.GetType().GetProperty("SymbolId")?.GetValue(id) is ElementId e) s = _d.GetElement(e); }
        return (s as Element)?.Name is { Length: > 0 } n ? n : "（未命名图块）";
    }

    private void FromLink()
    {
        var links = _c.Links(); if (links.Count == 0) throw new KitException("没有已载入的链接模型。"); int k = links.Count == 1 ? 0 : Menu.Show(Title, "哪个链接？", links.Select(l => l.Doc.Title).ToArray()); if (k < 0) return; var (doc, tr, _) = links[k];
        var g = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(f => f.Location is LocationPoint && f.Category != null).GroupBy(f => $"{f.Category.Name} | {f.Symbol.FamilyName}：{f.Symbol.Name}").OrderBy(x => x.Key, StringComparer.CurrentCulture).ToList(); if (g.Count == 0) throw new KitException("链接里没有点放置的族。");
        var a = Sym(new Ask(Title, "在链接构件的位置放本项目的族，方向和高度跟着链接构件。", "place-batch-link").Checks("f", "链接里的族类型（个数）", g.Select(x => $"{x.Key}（{x.Count()}）").ToList(), false, 12)).Num("h", "再抬高 mm", 0).Bool("skip", "附近 50 mm 内已有同类型的就跳过", true); if (!a.Show()) return;
        var s = _s[a.I("s")]; var have = a.B("skip") ? _c.All<FamilyInstance>().Where(f => f.Symbol.Id == s.Id && f.Location is LocationPoint).Select(f => ((LocationPoint)f.Location).Point).ToList() : new List<XYZ>(); var pts = new List<(XYZ, double, Level, string)>(); int dup = 0; double off = K.Ft(a.N("h"));
        foreach (var f in a.L("f").SelectMany(i => g[i]))
        {
            var t = tr.Multiply(f.GetTransform()); XYZ p = t.Origin; if (have.Any(q => q.DistanceTo(p + XYZ.BasisZ * off) < K.Ft(50))) { dup++; continue; }
            pts.Add((p, Math.Atan2(t.BasisX.Y, t.BasisX.X), _c.LevelBelow(p.Z + 0.03), K.Label(f)));
        }
        Put(pts, s, off, dup > 0 ? $"\n已有而跳过 {dup} 个。" : "");
    }

    private void ColumnEnds()
    {
        var cs = _c.SelectedOrPick(e => e is FamilyInstance && e.Is(BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns) && e.Location is LocationPoint, "柱子").Cast<FamilyInstance>().ToList();
        var a = Sym(new Ask(Title, $"在 {cs.Count} 根柱的端头放构件，方向跟着柱子。", "place-batch-col")).Choice("end", "哪一头", new[] { "柱底", "柱顶", "两头" }).Num("h", "再抬高 mm", 0); if (!a.Show()) return; var pts = new List<(XYZ, double, Level, string)>();
        foreach (var f in cs) { var b = f.get_BoundingBox(null); XYZ p = ((LocationPoint)f.Location).Point; double rot = ((LocationPoint)f.Location).Rotation; if (a.I("end") != 1) pts.Add((p.At(b.Min.Z), rot, _c.LevelBelow(b.Min.Z + 0.03), K.Label(f))); if (a.I("end") != 0) pts.Add((p.At(b.Max.Z), rot, _c.LevelBelow(b.Max.Z + 0.03), K.Label(f))); }
        Put(pts, _s[a.I("s")], K.Ft(a.N("h")));
    }

    private void Snap()
    {
        var es = _c.SelectedOrPick(e => e is FamilyInstance { Location: LocationPoint } && e.Is(Cats), "灯具、风口、喷头等"); var a = new Ask(Title, $"移动 {es.Count} 个构件。填完后在天花板平面里点一个网格交点，再沿网格线方向点第二点。", "place-batch-snap").Num("w", "网格沿点选方向的尺寸 mm", 600, 10).Num("h", "另一个方向的尺寸 mm", 600, 10).Choice("to", "对到", new[] { "格子中心", "网格交点", "格子中心或边线中点（长条灯）" }).Num("max", "移动超过这个数就不动 mm", 600, 0); if (!a.Show()) return;
        XYZ o = _c.PickPoint("点一个网格交点"), q = _c.PickPoint("沿网格线方向再点一点"); XYZ u = (q - o).Flat(); if (u.GetLength() < 0.01) throw new KitException("两点太近。"); u = u.Normalize(); XYZ v = u.Left(); double w = K.Ft(a.N("w")), h = K.Ft(a.N("h")); int still = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e =>
        {
            XYZ p = ((LocationPoint)e.Location).Point; double x = (p - o).DotProduct(u) / w, y = (p - o).DotProduct(v) / h; double Half(double t) => Math.Floor(t) + 0.5;
            var cand = a.I("to") == 0 ? new[] { (Half(x), Half(y)) } : a.I("to") == 1 ? new[] { (Math.Round(x), Math.Round(y)) } : new[] { (Half(x), Half(y)), (Math.Round(x), Half(y)), (Half(x), Math.Round(y)) };
            var (bx, by) = cand.OrderBy(c => Math.Pow((c.Item1 - x) * w, 2) + Math.Pow((c.Item2 - y) * h, 2)).First(); XYZ m = u * ((bx - x) * w) + v * ((by - y) * h);
            if (m.GetLength() < 1e-5) { still++; return; } if (m.GetLength() > K.Ft(a.N("max"))) throw new KitException("要移动太远，没动"); ElementTransformUtils.MoveElement(_d, e.Id, m);
        }));
        _c.Done($"对齐了 {r.Ok - still} 个，{still} 个本来就对齐。", r.Fail);
    }
}
