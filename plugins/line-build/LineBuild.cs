using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.LineBuild;

namespace KaifaTools.Commands;

/// <summary>线生构件：沿线、轴网、DWG 图层、坐标文件批量生成墙、梁、楼板、管线；梁下建墙；房间、梁墙围合区建板。</summary>
public class LineBuildCommand : KitCommand
{
    protected override string Title => "线生构件";
    private Ctx _c = null!; private Document _d = null!;

    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        int s = Menu.Show(Title, "从哪里来？", "选中的线、轴网、管线（模型线、详图线、房间分隔线都行）", "DWG 里的某些图层", "坐标文件（CSV / TXT，按顺序连成线）",
            "在梁下面建墙", "按房间轮廓建楼板", "在梁、墙围成的格子里建楼板", "在两条平行线之间建墙");
        if (s < 0) return;
        if (s == 3) { UnderBeams(); return; }
        if (s == 4) { RoomFloors(); return; }
        if (s == 5) { CellFloors(); return; }
        if (s == 6) { Between(); return; }
        var curves = s == 0 ? _c.SelectedOrPick(e => K.CurveOf(e) is Line or Arc && e is not Autodesk.Revit.DB.ReferencePlane, "线、轴网或管线").Select(e => K.CurveOf(e)!).Where(x => x.IsBound).ToList() : s == 1 ? FromCad() : FromFile();
        if (curves.Count == 0) throw new KitException("没有得到可用的直线或圆弧。");
        int t = Menu.Show(Title, $"共 {curves.Count} 条线，总长 {curves.Sum(x => x.Length) * 0.3048:0.0} m。生成什么？", "墙", "梁", "楼板（线要首尾相接围成闭合区域）", "水管", "风管", "电缆桥架", "线管", "模型线", "房间分隔线");
        switch (t)
        {
            case 0: MakeWalls(curves); break;
            case 1: MakeBeams(curves); break;
            case 2: FloorsFrom(ClosedLoops(curves)); break;
            case 3: case 4: case 5: case 6: MakeMep(curves, t - 3); break;
            case 7: MakeLines(curves, false); break;
            case 8: MakeLines(curves, true); break;
        }
    }

    // ───────── 来源 ─────────
    private List<Curve> FromCad()
    {
        var imp = _c.SelectedOrPick(e => e is ImportInstance, "DWG（可多个）");
        var by = new Dictionary<string, List<Curve>>();
        void Walk(GeometryElement g)
        {
            foreach (var o in g)
            {
                if (o is GeometryInstance gi) { Walk(gi.GetInstanceGeometry()); continue; }
                string lay = (_d.GetElement(o.GraphicsStyleId) as GraphicsStyle)?.GraphicsStyleCategory?.Name ?? "（无图层）";
                if (!by.TryGetValue(lay, out var l)) by[lay] = l = new List<Curve>();
                if (o is Line or Arc && ((Curve)o).IsBound) l.Add((Curve)o);
                else if (o is PolyLine pl) { var p = pl.GetCoordinates(); for (int i = 1; i < p.Count; i++) if (p[i].DistanceTo(p[i - 1]) > _d.Application.ShortCurveTolerance) l.Add(Line.CreateBound(p[i - 1], p[i])); }
            }
        }
        foreach (var e in imp) if (e.get_Geometry(new Options()) is { } g) Walk(g);
        var names = by.Where(x => x.Value.Count > 0).OrderBy(x => x.Key, StringComparer.CurrentCulture).ToList();
        if (names.Count == 0) throw new KitException("这个 DWG 里没有读到直线、圆弧或多段线。");
        var a = new Ask(Title, "勾选要用的图层。图层里每条线都会当成中心线，双线墙请用「在两条平行线之间建墙」或翻模插件。", "line-build-cad").Checks("lay", "图层（线条数）", names.Select(x => $"{x.Key}（{x.Value.Count}）").ToList(), false, 14);
        return a.Show() ? a.L("lay").SelectMany(i => names[i].Value).ToList() : throw new OperationCanceledException();
    }

    private List<Curve> FromFile()
    {
        var a = new Ask(Title, "文件每行一个点：X, Y, 可再加 Z。空一行或第一列写不同的线号就另起一条线（列为：线号, X, Y, Z）。", "line-build-csv")
            .Choice("unit", "单位", new[] { "毫米", "米" }, 1).Choice("base", "坐标是", new[] { "项目内部坐标", "测量坐标（共享坐标，X=东 Y=北）" }).Bool("id", "第一列是线号", false);
        if (!a.Show()) throw new OperationCanceledException();
        string path = _c.OpenFile("坐标文件|*.csv;*.txt;*.dat|所有文件|*.*", "选坐标文件");
        double k = a.I("unit") == 0 ? 1 / K.Mm : 1 / 0.3048; int o = a.B("id") ? 1 : 0; string? last = null; XYZ? prev = null; int bad = 0;
        var tr = a.I("base") == 1 ? _d.ActiveProjectLocation.GetTotalTransform() : Transform.Identity;
        var res = new List<Curve>();
        foreach (var r in Csv.Read(path))
        {
            if (r.Length < o + 2 || !Csv.Num(r[o], out double x) || !Csv.Num(r[o + 1], out double y)) { bad++; continue; }
            double z = 0; if (r.Length > o + 2) Csv.Num(r[o + 2], out z);
            XYZ p = tr.OfPoint(new XYZ(x * k, y * k, z * k)); string id = o == 1 ? r[0] : "";
            if (prev != null && id == last && p.DistanceTo(prev) > _d.Application.ShortCurveTolerance) res.Add(Line.CreateBound(prev, p));
            prev = p; last = id;
        }
        if (bad > 1) _c.Say($"有 {bad} 行不是数字，已跳过。");
        return res;
    }

    private List<List<XYZ>> ClosedLoops(List<Curve> cs)
    {
        var res = new List<List<XYZ>>(); int open = 0;
        foreach (var ch in K.Chains(cs.Select(Flatten)))
        {
            var p = K.Points(ch);
            if (p.Count > 3 && p[0].DistanceTo(p[p.Count - 1]) < K.Ft(2)) { p.RemoveAt(p.Count - 1); res.Add(p); } else open++;
        }
        if (res.Count == 0) throw new KitException("这些线没有围成闭合区域。请检查线头是否相接（误差 1 mm 内）。");
        if (open > 0) _c.Say($"有 {open} 条线没闭合，已跳过。");
        return res;
    }
    private static Curve Flatten(Curve c)
    {
        XYZ a = c.GetEndPoint(0).Flat(), b = c.GetEndPoint(1).Flat();
        return c is Arc ar && Math.Abs(ar.Normal.Z) > 0.999 ? Arc.Create(a, b, ar.Evaluate(0.5, true).Flat()) : a.DistanceTo(b) > 0.003 ? Line.CreateBound(a, b) : throw new KitException("有竖直的线，不能用来做平面轮廓。");
    }
    private static Curve ToZ(Curve c, double z) => Flatten(c).CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, z)));

    // ───────── 生成 ─────────
    private List<WallType> WallTypes() => _c.Types<WallType>().Where(t => t.Kind == WallKind.Basic).ToList();
    private (List<Level> L, int Def, List<string> Names) Lv() { var l = _c.Levels(); int d = Math.Max(0, l.FindIndex(x => x.Id == _c.Level().Id)); return (l, d, l.Select(x => $"{x.Name}（{x.ProjectElevation * K.Mm:0}）").ToList()); }

    private void MakeWalls(List<Curve> cs)
    {
        var ts = WallTypes(); var (lv, def, nm) = Lv(); var top = new List<string> { "（按下面的高度）" }; top.AddRange(nm);
        var a = new Ask(Title, $"沿 {cs.Count} 条线建墙。", "line-build-wall").Choice("t", "墙类型", ts.Select(t => t.Name).ToList()).Choice("lv", "底部标高", nm, def).Num("b", "底部偏移 mm", 0)
            .Choice("top", "顶部到标高", top).Num("h", "墙高 mm（没选顶部标高时用）", 3000, 10).Num("to", "顶部偏移 mm", 0).Num("off", "往线左侧偏移 mm（负数往右）", 0).Bool("st", "结构墙", false);
        if (!a.Show()) return;
        var l = lv[a.I("lv")]; var t = ts[a.I("t")];
        Each(cs, c0 =>
        {
            var c1 = ToZ(c0, l.ProjectElevation); if (Math.Abs(a.N("off")) > 0.01) c1 = c1.CreateOffset(-K.Ft(a.N("off")), XYZ.BasisZ);
            var w = Wall.Create(_d, c1, t.Id, l.Id, K.Ft(a.N("h")), K.Ft(a.N("b")), false, a.B("st"));
            if (a.I("top") > 0) { var u = lv[a.I("top") - 1]; if (u.ProjectElevation <= l.ProjectElevation) throw new KitException("顶部标高要高于底部标高"); w.Set(BuiltInParameter.WALL_HEIGHT_TYPE, u.Id); w.Set(BuiltInParameter.WALL_TOP_OFFSET, K.Ft(a.N("to"))); }
        }, "墙");
    }

    private void MakeBeams(List<Curve> cs)
    {
        var ts = _c.Symbols(BuiltInCategory.OST_StructuralFraming); var (lv, def, nm) = Lv();
        var a = new Ask(Title, $"沿 {cs.Count} 条线建梁。", "line-build-beam").Family(_c, "t", "梁类型", ts, new[] { BuiltInCategory.OST_StructuralFraming }, why: "请选结构框架（梁）族。").Choice("lv", "标高", nm, def).Num("z", "梁顶相对标高偏移 mm", 0).Bool("keep", "保留线自己的高度（忽略上面两项）", false);
        if (!a.Show()) return;
        var s = ts[a.I("t")]; var l = lv[a.I("lv")];
        Each(cs, c0 => { K.Use(s); _d.Create.NewFamilyInstance(a.B("keep") ? c0 : ToZ(c0, l.ProjectElevation + K.Ft(a.N("z"))), s, l, StructuralType.Beam); }, "梁");
    }

    private void FloorsFrom(List<List<XYZ>> loops, Func<int, string>? name = null)
    {
        var ts = _c.Types<FloorType>().ToList(); var (lv, def, nm) = Lv();
        var a = new Ask(Title, $"{loops.Count} 个闭合区域，总面积约 {loops.Sum(l => Math.Abs(Geo.Area(l.Select(p => new P2(p.X, p.Y)).ToList()))) * 0.09290304:0.0} m²。", "line-build-floor")
            .Choice("t", "楼板类型", ts.Select(t => t.Name).ToList()).Choice("lv", "标高", nm, def).Num("z", "板顶偏移 mm", 0).Num("in", "轮廓往里收 mm（负数往外放）", 0).Bool("hole", "大轮廓里面的小轮廓当洞口", true).Bool("st", "结构楼板", false);
        if (!a.Show()) return;
        var l = lv[a.I("lv")]; var ps = loops.Select(x => x.Select(p => new P2(p.X, p.Y)).ToList()).ToList();
        var groups = Enumerable.Range(0, ps.Count).Select(i => new List<int> { i }).ToList();
        if (a.B("hole"))       // 奇数层嵌套的是洞，挂到直接包着它的那个轮廓上
        {
            int Depth(int i) => Enumerable.Range(0, ps.Count).Count(j => j != i && Math.Abs(Geo.Area(ps[j])) > Math.Abs(Geo.Area(ps[i])) && Geo.Inside(ps[i][0], ps[j]));
            var dep = Enumerable.Range(0, ps.Count).Select(Depth).ToList(); groups.Clear();
            for (int i = 0; i < ps.Count; i++) if (dep[i] % 2 == 0) { var g = new List<int> { i }; g.AddRange(Enumerable.Range(0, ps.Count).Where(j => dep[j] == dep[i] + 1 && Geo.Inside(ps[j][0], ps[i]))); groups.Add(g); }
        }
        Each(groups, g =>
        {
            var ls = g.Select((i, n) => { var q = Math.Abs(a.N("in")) > 0.01 ? Geo.Offset(ps[i], K.Ft(n == 0 ? -a.N("in") : a.N("in"))) : ps[i]; return K.Loop(Geo.Clean(q, K.Ft(1)).Select(p => new XYZ(p.X, p.Y, l.ProjectElevation)).ToList()); }).ToList();
            K.MakeFloor(_d, ls, ts[a.I("t")], l, a.B("st")).Set(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, K.Ft(a.N("z")));
        }, "楼板");
    }

    private void MakeMep(List<Curve> cs, int kind)
    {
        string what = new[] { "水管", "风管", "电缆桥架", "线管" }[kind]; var (lv, def, nm) = Lv();
        var ts = kind switch { 0 => _c.Types<PipeType>().Cast<ElementType>().ToList(), 1 => _c.Types<DuctType>().Cast<ElementType>().ToList(), 2 => _c.Types<CableTrayType>().Cast<ElementType>().ToList(), _ => _c.Types<ConduitType>().Cast<ElementType>().ToList() };
        var ss = kind == 0 ? _c.Types<PipingSystemType>().Cast<ElementType>().ToList() : kind == 1 ? _c.Types<MechanicalSystemType>().Cast<ElementType>().ToList() : new List<ElementType>();
        var a = new Ask(Title, $"沿 {cs.Count} 条线建{what}。首尾相接的线会自动加弯头。圆弧按弦折成直段。", "line-build-mep" + kind).Choice("t", what + "类型", ts.Select(t => K.TypeName(t)).ToList());
        if (ss.Count > 0 || kind < 2) a.Choice("s", "系统类型", ss.Select(t => t.Name).ToList());
        a.Choice("lv", "参照标高", nm, def).Num("z", "中心线相对标高 mm", 2800).Bool("keep", "保留线自己的高度（忽略中心线高度）", false);
        if (kind is 0 or 3) a.Num("d", "公称直径 mm", kind == 0 ? 100 : 25, 1); else a.Num("w", "宽 mm（圆风管填直径）", 300, 1).Num("h", "高 mm", kind == 1 ? 200 : 100, 1);
        if (!a.Show()) return;
        var l = lv[a.I("lv")]; var t = ts[a.I("t")]; double z = l.ProjectElevation + K.Ft(a.N("z")); int seg = 0, noFit = 0;
        var chains = K.Chains(cs.Select(x => a.B("keep") ? x : ToZ(x, z)));
        Each(chains, ch =>
        {
            var pts = new List<XYZ>();
            foreach (var x in ch) { int n = x is Arc ar ? Math.Max(1, (int)Math.Ceiling((ar.Length / ar.Radius) / (Math.PI / 6))) : 1; for (int i = pts.Count == 0 ? 0 : 1; i <= n; i++) pts.Add(x.Evaluate((double)i / n, true)); }
            MEPCurve? prev = null; var made = new List<MEPCurve>();
            for (int i = 1; i < pts.Count; i++)
            {
                MEPCurve m = kind switch
                {
                    0 => Pipe.Create(_d, ss[a.I("s")].Id, t.Id, l.Id, pts[i - 1], pts[i]),
                    1 => Duct.Create(_d, ss[a.I("s")].Id, t.Id, l.Id, pts[i - 1], pts[i]),
                    2 => CableTray.Create(_d, t.Id, pts[i - 1], pts[i], l.Id),
                    _ => Conduit.Create(_d, t.Id, pts[i - 1], pts[i], l.Id)
                };
                if (kind == 0) m.Set(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM, K.Ft(a.N("d")));
                else if (kind == 3) m.Set(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, K.Ft(a.N("d")));
                else if (kind == 2) { m.Set(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM, K.Ft(a.N("w"))); m.Set(BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM, K.Ft(a.N("h"))); }
                else if (!m.Set(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, K.Ft(a.N("w")))) { m.Set(BuiltInParameter.RBS_CURVE_WIDTH_PARAM, K.Ft(a.N("w"))); m.Set(BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, K.Ft(a.N("h"))); }
                made.Add(m); seg++;
            }
            _d.Regenerate();
            foreach (var m in made)
            {
                if (prev != null)
                {
                    int i = made.IndexOf(m); XYZ at = pts[i];
                    Connector C(MEPCurve x) => x.ConnectorManager.Connectors.Cast<Connector>().Where(k => k.ConnectorType == ConnectorType.End).OrderBy(k => k.Origin.DistanceTo(at)).First();
                    using var st = new SubTransaction(_d); st.Start();
                    try
                    {
                        if ((pts[i] - pts[i - 1]).Normalize().DotProduct((pts[i + 1] - pts[i]).Normalize()) > 0.99999) C(prev).ConnectTo(C(m)); else _d.Create.NewElbowFitting(C(prev), C(m));
                        st.Commit();
                    }
                    catch (Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); noFit++; }
                }
                prev = m;
            }
        }, what, () => $"共 {seg} 段。" + (noFit > 0 ? $"有 {noFit} 处弯头没接上，请检查管件配置。" : ""));
    }

    private void MakeLines(List<Curve> cs, bool room)
    {
        if (room && _c.View is not ViewPlan) throw new KitException("画房间分隔线请先打开楼层平面。");
        Each(new[] { cs }, all =>
        {
            if (!room)
            {
                foreach (var g in cs.GroupBy(x => Math.Round((x.GetEndPoint(0).Z), 4)))
                    foreach (var x in g)
                    {
                        XYZ dir = (x.GetEndPoint(1) - x.GetEndPoint(0)).Normalize(), n = x is Arc ar ? ar.Normal : Math.Abs(dir.Z) > 0.999 ? XYZ.BasisX : dir.CrossProduct(XYZ.BasisZ).Normalize().CrossProduct(dir).Normalize();
                        _d.Create.NewModelCurve(x, SketchPlane.Create(_d, Plane.CreateByNormalAndOrigin(n, x.GetEndPoint(0))));
                    }
                return;
            }
            double z = _c.Level().ProjectElevation; var arr = new CurveArray(); foreach (var x in cs) arr.Append(ToZ(x, z));
            _d.Create.NewRoomBoundaryLines(SketchPlane.Create(_d, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, new XYZ(0, 0, z))), arr, _c.View);
        }, room ? "组房间分隔线" : "组模型线", () => $"共 {cs.Count} 条。");
    }

    private void UnderBeams()
    {
        var bs = _c.SelectedOrPick(e => e is FamilyInstance { StructuralType: StructuralType.Beam } && e.Location is LocationCurve, "梁"); var ts = WallTypes(); var (lv, _, _) = Lv();
        var a = new Ask(Title, $"在 {bs.Count} 根梁下面建墙，墙顶贴梁底，斜梁下的墙顶跟着斜。", "line-build-under").Choice("t", "墙类型", ts.Select(t => t.Name).ToList())
            .Num("b", "墙底相对下一层标高偏移 mm", 0).Num("gap", "墙顶离梁底 mm", 0, 0).Num("off", "往梁左侧偏移 mm", 0);
        if (!a.Show()) return;
        Each(bs, e =>
        {
            var c = ((LocationCurve)e.Location).Curve; var bb = e.get_BoundingBox(null); XYZ p = c.GetEndPoint(0), q = c.GetEndPoint(1); double drop;
            double slope = Math.Abs(p.Z - q.Z); drop = Math.Min(p.Z, q.Z) - bb.Min.Z;      // 定位线低端到梁底
            var l = lv.LastOrDefault(x => x.ProjectElevation < bb.Min.Z - K.Ft(300)) ?? throw new KitException("梁下面没有标高");
            double z0 = l.ProjectElevation + K.Ft(a.N("b")), z1 = bb.Min.Z - K.Ft(a.N("gap")); if (z1 - z0 < K.Ft(100)) throw new KitException("梁底到楼面不足 100");
            var f = Flatten(c); if (Math.Abs(a.N("off")) > 0.01) f = f.CreateOffset(-K.Ft(a.N("off")), XYZ.BasisZ);
            if (slope < K.Ft(1) || c is not Line) { Wall.Create(_d, f.CreateTransformed(Transform.CreateTranslation(new XYZ(0, 0, l.ProjectElevation))), ts[a.I("t")].Id, l.Id, z1 - z0, K.Ft(a.N("b")), false, false); return; }
            XYZ a0 = f.GetEndPoint(0), b0 = f.GetEndPoint(1); double g = K.Ft(a.N("gap")) + drop;
            Wall.Create(_d, new List<Curve> { Line.CreateBound(a0.At(z0), b0.At(z0)), Line.CreateBound(b0.At(z0), b0.At(q.Z - g)), Line.CreateBound(b0.At(q.Z - g), a0.At(p.Z - g)), Line.CreateBound(a0.At(p.Z - g), a0.At(z0)) }, ts[a.I("t")].Id, l.Id, false);
        }, "墙");
    }

    private void RoomFloors()
    {
        var rs = _c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList();
        if (rs.Count == 0) { var id = _c.Level().Id; rs = _c.Cat(BuiltInCategory.OST_Rooms).Cast<Room>().Where(r => r.Area > 0 && r.LevelId == id).ToList(); }
        if (rs.Count == 0) throw new KitException("本层没有已放置的房间。请先放房间，或选中要处理的房间。");
        var loops = rs.SelectMany(r => r.GetBoundarySegments(new SpatialElementBoundaryOptions()).Select(b => { var p = K.Points(b.Select(s => s.GetCurve())); if (p[0].DistanceTo(p[p.Count - 1]) < K.Ft(1)) p.RemoveAt(p.Count - 1); return p; })).Where(p => p.Count > 2).ToList();
        FloorsFrom(loops);
    }

    private void CellFloors()
    {
        var es = _c.SelectedOrPick(e => e is Wall && e.Location is LocationCurve { Curve: Line } || e is FamilyInstance { StructuralType: StructuralType.Beam } && e.Location is LocationCurve { Curve: Line }, "围成格子的梁和墙");
        var seg = es.Select(e => { var l = ((LocationCurve)e.Location).Curve; XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); return (new P2(a.X, a.Y), new P2(b.X, b.Y)); }).ToList();
        var r = LineMath.Regions(seg, K.Ft(300));      // 梁头离主梁中心线常差半个梁宽，300 以内都算接上
        if (r.Count == 0) throw new KitException("选中的梁和墙没有围成闭合的格子。");
        FloorsFrom(r.Select(l => l.Select(p => new XYZ(p.X, p.Y, 0)).ToList()).ToList());
    }

    private void Between()
    {
        var es = _c.SelectedOrPick(e => e is CurveElement && K.CurveOf(e) is Line, "两条一组的平行线"); var lines = es.Select(e => { var l = K.CurveOf(e)!; XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); return (A: new P2(a.X, a.Y), B: new P2(b.X, b.Y)); }).ToList();
        var (lv, def, nm) = Lv(); var ts = WallTypes();
        var a = new Ask(Title, $"{lines.Count} 条线，按「平行、有重叠、间距最近」两两配对，墙厚等于线间距。没有这个厚度的墙类型会用下面的类型复制一个。", "line-build-between").Choice("t", "以哪个墙类型为样板", ts.Select(t => t.Name).ToList())
            .Choice("lv", "底部标高", nm, def).Num("h", "墙高 mm", 3000, 10).Num("max", "最大墙厚 mm", 500, 10);
        if (!a.Show()) return;
        var l = lv[a.I("lv")]; var used = new HashSet<int>(); var pairs = new List<(P2 A, P2 B, double W)>();
        var cand = new List<(int I, int J, P2 A, P2 B, double W)>();
        for (int i = 0; i < lines.Count; i++) for (int j = i + 1; j < lines.Count; j++) if (LineMath.Between(lines[i], lines[j], out var p, out var q, out double w) && w <= K.Ft(a.N("max"))) cand.Add((i, j, p, q, w));
        foreach (var x in cand.OrderBy(x => x.W)) if (!used.Contains(x.I) && !used.Contains(x.J)) { used.Add(x.I); used.Add(x.J); pairs.Add((x.A, x.B, x.W)); }
        if (pairs.Count == 0) throw new KitException("没有找到成对的平行线。");
        Each(pairs, p =>
        {
            double mm = Math.Round(p.W * K.Mm, 1); var cand2 = WallTypes().Where(t => Math.Abs(t.Width * K.Mm - mm) < 0.6).ToList(); var src = ts[a.I("t")]; var tp = cand2.FirstOrDefault(t => t.Id == src.Id) ?? cand2.FirstOrDefault(t => t.Name == $"{src.Name}-{mm:0.#}");
            if (tp is null)
            {
                tp = (WallType)src.Duplicate($"{src.Name}-{mm:0.#}"); var cs = tp.GetCompoundStructure(); var big = cs.GetLayers().OrderByDescending(x => x.Width).First();
                var one = CompoundStructure.CreateSingleLayerCompoundStructure(big.Function, K.Ft(mm), big.MaterialId); one.EndCap = cs.EndCap; tp.SetCompoundStructure(one);
            }
            Wall.Create(_d, Line.CreateBound(new XYZ(p.A.X, p.A.Y, l.ProjectElevation), new XYZ(p.B.X, p.B.Y, l.ProjectElevation)), tp.Id, l.Id, K.Ft(a.N("h")), 0, false, false);
        }, "墙", () => used.Count < lines.Count ? $"有 {lines.Count - used.Count} 条线没配上对。" : "");
    }

    private void Each<T>(IEnumerable<T> items, Action<T> act, string what, Func<string>? tail = null)
    {
        (int Ok, List<string> Fail) r = (0, new List<string>()); int n = 0;
        _c.Tx(Title, () => r = _c.Each(items, _ => $"第 {++n} 个", x => act(x)));
        _c.Done($"生成了 {r.Ok} 个{what}。" + (tail?.Invoke() ?? ""), r.Fail);
    }
}
