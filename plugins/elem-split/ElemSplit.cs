using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using KaifaTools.ElemSplit;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>构件分段打断：墙柱立管按标高、梁墙按柱墙、楼板按轮廓或线、多层墙板拆单层。</summary>
public class ElemSplitCommand : KitCommand
{
    protected override string Title => "构件分段打断";
    private Ctx _c = null!;
    private Document _d = null!;

    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        switch (Menu.Show(Title, "选要做的动作。可以先选中构件再运行，也可以运行后框选。",
            "墙、柱、立管按标高分段", "梁在柱、墙处断开", "墙在柱、相交墙处断开", "楼板按互不相连的区域拆开", "楼板沿选中的线、轴网切开", "多层墙、楼板拆成单层构件"))
        {
            case 0: ByLevel(); break;
            case 1: Beams(); break;
            case 2: Walls(); break;
            case 3: Floors(false); break;
            case 4: Floors(true); break;
            case 5: Layers(); break;
        }
    }

    // ───────── 按标高 ─────────
    private static bool Vertical(Element e) => e is Pipe or Duct && e.Location is LocationCurve { Curve: Line l } && Math.Abs(l.Direction.Z) > 0.9999;
    private static bool IsColumn(Element e) => e is FamilyInstance && e.Is(BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns) && e.Location is LocationPoint;

    private void ByLevel()
    {
        var es = _c.SelectedOrPick(e => e is Wall w && w.WallType.Kind != WallKind.Curtain || IsColumn(e) || Vertical(e), "墙、直柱、立管");
        var lv = _c.Levels();
        var a = new Ask(Title, $"已选 {es.Count} 个。勾选在哪些标高处断开。墙和柱分段后会改成「本层标高到上层标高」的约束，上面几段是新构件。", "elem-split-level")
            .Checks("lv", "断开的标高", lv.Select(l => $"{l.Name}（{l.ProjectElevation * K.Mm:0}）").ToList(), true, 10)
            .Num("off", "断开位置相对标高偏移 mm", 0, hint: "例如填 -50 就断在建筑标高以下 50 的结构面。")
            .Num("min", "最短一段 mm", 200, 10);
        if (!a.Show()) return;
        double off = K.Ft(a.N("off")), min = K.Ft(a.N("min")); int made = 0;
        var cuts = a.L("lv").Select(i => lv[i]).ToList();
        (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e =>
        {
            var (z0, z1) = Range(e);
            var seg = SplitMath.Cut(z0, z1, cuts.Select(l => l.ProjectElevation + off), min);
            if (seg.Count < 2) return;
            Level At(double z) => cuts.OrderBy(l => Math.Abs(l.ProjectElevation + off - z)).First();
            if (e is Pipe or Duct) { made += Riser((MEPCurve)e, seg.Skip(1).Select(s => s.A)); return; }
            if (e is Wall w0 && HasSketch(w0)) throw new KitException("墙编辑过轮廓，没有动");
            for (int i = 1; i < seg.Count; i++)
            {
                var n = _d.GetElement(ElementTransformUtils.CopyElement(_d, e.Id, XYZ.Zero).First());
                var bottom = At(seg[i].A);
                SetBase(n, bottom, seg[i].A - bottom.ProjectElevation);
                if (i < seg.Count - 1) { var t = At(seg[i].B); SetTop(n, t, seg[i].B - t.ProjectElevation); }
                else SetTopAbs(n, z1);
                if (n is Wall nw) DropInserts(nw, x => Mid(x).Z >= seg[i].A && Mid(x).Z < seg[i].B);
                made++;
            }
            var t0 = At(seg[0].B);
            if (e is Wall w) DropInserts(w, x => Mid(x).Z < seg[0].B);
            SetTop(e, t0, seg[0].B - t0.ProjectElevation);
        }));
        _c.Done($"处理了 {r.Ok} 个构件，新增 {made} 段。", r.Fail);
    }

    private (double, double) Range(Element e)
    {
        if (e is Wall w)
        {
            double b = ((Level)_d.GetElement(w.LevelId)).ProjectElevation + w.Num(BuiltInParameter.WALL_BASE_OFFSET);
            return (b, b + w.Num(BuiltInParameter.WALL_USER_HEIGHT_PARAM));
        }
        if (e.Location is LocationCurve lc) { double p = lc.Curve.GetEndPoint(0).Z, q = lc.Curve.GetEndPoint(1).Z; return (Math.Min(p, q), Math.Max(p, q)); }
        double Z(BuiltInParameter lp, BuiltInParameter op) => (_d.GetElement(e.get_Parameter(lp)?.AsElementId() ?? ElementId.InvalidElementId) as Level ?? throw new KitException("读不到标高约束")).ProjectElevation + e.Num(op);
        return (Z(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM), Z(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM));
    }
    private static void Must(bool ok) { if (!ok) throw new KitException("标高约束改不了（可能附着在别的构件上，或在组里）"); }
    private static void SetBase(Element e, Level l, double off)
    {
        if (e is Wall) { Must(e.Set(BuiltInParameter.WALL_BASE_CONSTRAINT, l.Id)); Must(e.Set(BuiltInParameter.WALL_BASE_OFFSET, off)); }
        else { Must(e.Set(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, l.Id)); Must(e.Set(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, off)); }
    }
    private static void SetTop(Element e, Level l, double off)
    {
        if (e is Wall) { Must(e.Set(BuiltInParameter.WALL_HEIGHT_TYPE, l.Id)); Must(e.Set(BuiltInParameter.WALL_TOP_OFFSET, off)); }
        else { Must(e.Set(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, l.Id)); Must(e.Set(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, off)); }
    }
    /// <summary>最上面一段的顶保持在原来的绝对高度。</summary>
    private void SetTopAbs(Element e, double z)
    {
        if (e is not Wall w) return;                              // 柱的顶部约束没动过
        if (w.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.AsElementId() is { } t && t != ElementId.InvalidElementId) return;
        _d.Regenerate();
        var (b, _) = Range(w); Must(w.Set(BuiltInParameter.WALL_USER_HEIGHT_PARAM, z - b));   // 无连接高度的墙要按新的底重算
    }
    private bool HasSketch(Wall w) => w.GetDependentElements(new ElementClassFilter(typeof(Sketch))).Count > 0;
    private static XYZ Mid(Element e) { var b = e.get_BoundingBox(null); return (b.Min + b.Max) / 2; }
    private void DropInserts(Wall w, Func<Element, bool> keep)
    {
        var del = w.FindInserts(true, false, false, true).Select(i => _d.GetElement(i)).Where(x => x is not null && x.get_BoundingBox(null) != null && !keep(x)).Select(x => x.Id).ToList();
        if (del.Count > 0) _d.Delete(del);
    }
    private int Riser(MEPCurve m, IEnumerable<double> zs)
    {
        int n = 0; var cur = new List<MEPCurve> { m };
        foreach (double z in zs)
        {
            var hit = cur.First(x => { var l = ((LocationCurve)x.Location).Curve; double p = l.GetEndPoint(0).Z, q = l.GetEndPoint(1).Z; return z > Math.Min(p, q) && z < Math.Max(p, q); });
            XYZ o = ((LocationCurve)hit.Location).Curve.GetEndPoint(0), at = new XYZ(o.X, o.Y, z);
            var id = hit is Pipe ? PlumbingUtils.BreakCurve(_d, hit.Id, at) : MechanicalUtils.BreakCurve(_d, hit.Id, at);
            var nw = (MEPCurve)_d.GetElement(id); cur.Add(nw); n++;
            Connector C(MEPCurve x) => x.ConnectorManager.Connectors.Cast<Connector>().Where(k => k.ConnectorType == ConnectorType.End).OrderBy(k => k.Origin.DistanceTo(at)).First();
            _d.Regenerate();
            Connector a = C(hit), b = C(nw);
            try { _d.Create.NewUnionFitting(a, b); } catch (Autodesk.Revit.Exceptions.ApplicationException) { if (!a.IsConnectedTo(b)) a.ConnectTo(b); }
        }
        return n;
    }

    // ───────── 梁 / 墙 在柱、墙处断开 ─────────
    private List<(Element E, double Lo, double Hi, P2 A, P2 B, double Half, bool Col)> Cutters(bool cols, bool walls, HashSet<long> skip)
    {
        var r = new List<(Element, double, double, P2, P2, double, bool)>();
        if (cols)
            foreach (var e in _c.Cat(BuiltInCategory.OST_StructuralColumns).Concat(_c.Cat(BuiltInCategory.OST_Columns)))
                if (e.get_BoundingBox(null) is { } b) { var m = new P2((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2); r.Add((e, b.Min.Z, b.Max.Z, m, m, Math.Max(b.Max.X - b.Min.X, b.Max.Y - b.Min.Y) / 2, true)); }
        if (walls)
            foreach (var w in _c.All<Wall>())
                if (!skip.Contains(w.Id.V()) && w.Location is LocationCurve { Curve: Line l } && w.get_BoundingBox(null) is { } b)
                    r.Add((w, b.Min.Z, b.Max.Z, new P2(l.GetEndPoint(0).X, l.GetEndPoint(0).Y), new P2(l.GetEndPoint(1).X, l.GetEndPoint(1).Y), w.Width / 2, false));
        return r;
    }

    private void Beams()
    {
        var es = _c.SelectedOrPick(e => e is FamilyInstance { StructuralType: StructuralType.Beam } && e.Location is LocationCurve { Curve: Line }, "直梁");
        var a = new Ask(Title, $"已选 {es.Count} 根梁。断在柱中心或墙中心线。", "elem-split-beam").Bool("col", "在柱处断开", true).Bool("wall", "在结构墙处断开（只算勾了「结构」的墙）", true).Num("min", "最短一段 mm", 300, 50);
        if (!a.Show()) return;
        var cut = Cutters(a.B("col"), a.B("wall"), new HashSet<long>()).Where(x => x.Col || x.E.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() == 1).ToList();
        Lines(es, cut, false, K.Ft(a.N("min")), false);
    }

    private void Walls()
    {
        var es = _c.SelectedOrPick(e => e is Wall w && w.WallType.Kind == WallKind.Basic && w.Location is LocationCurve { Curve: Line }, "直墙");
        var a = new Ask(Title, $"已选 {es.Count} 道墙。门窗跟着所在的那一段走；正好压在断口上的门窗会让这道墙跳过。", "elem-split-wall")
            .Bool("col", "在柱处断开", true).Bool("gap", "断到柱边，墙让开柱子", true, "不勾就断在柱中心。").Bool("wall", "在相交的墙处断开（没选中的墙当刀）", false)
            .Bool("join", "断口处不允许墙自动连接", false).Num("min", "最短一段 mm", 100, 20);
        if (!a.Show()) return;
        Lines(es, Cutters(a.B("col"), a.B("wall"), new HashSet<long>(es.Select(e => e.Id.V()))), a.B("gap"), K.Ft(a.N("min")), a.B("join"));
    }

    private void Lines(List<Element> es, List<(Element E, double Lo, double Hi, P2 A, P2 B, double Half, bool Col)> cutters, bool gap, double min, bool noJoin)
    {
        int made = 0, cutN = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e =>
        {
            var lc = (LocationCurve)e.Location; var line = (Line)lc.Curve; var bb = e.get_BoundingBox(null);
            XYZ p = line.GetEndPoint(0), d = line.Direction; double len = line.Length;
            P2 o = new P2(p.X, p.Y), u = new P2(d.X, d.Y); double k = u.Len; if (k < 0.1) return; u = u.Unit(); double flat = len * k;
            var gaps = new List<(double A, double B)>(); var pts = new List<double>();
            foreach (var x in cutters)
            {
                if (x.E.Id == e.Id || x.Hi < bb.Min.Z + 0.05 || x.Lo > bb.Max.Z - 0.05) continue;
                if (x.Col)
                {
                    double s = (x.A - o).Dot(u), off = Math.Abs((x.A - o).Cross(u));
                    if (off > x.Half || s < -x.Half || s > flat + x.Half) continue;
                    if (gap) { if (Extent(x.E, o, u) is var (g0, g1) && g1 > g0) gaps.Add((g0, g1)); } else pts.Add(s);
                }
                else if (Geo.Hit(o, u, x.A, (x.B - x.A).Unit(), out double s, out double t) && t > -x.Half && t < (x.B - x.A).Len + x.Half) pts.Add(s);
            }
            var seg = SplitMath.Remove(0, flat, gaps, min).SelectMany(g => SplitMath.Cut(g.A, g.B, pts.Where(q => q > g.A && q < g.B), min)).ToList();
            if (seg.Count == 0) throw new KitException("整道都在柱子里，没有动");
            if (seg.Count == 1 && seg[0].A < 1e-6 && seg[0].B > flat - 1e-6) return;
            var w = e as Wall;
            if (w != null)
            {
                if (HasSketch(w)) throw new KitException("墙编辑过轮廓，没有动");
                foreach (var id in w.FindInserts(true, false, false, true))
                    if (_d.GetElement(id) is { } ins && Extent(ins, o, u) is var (i0, i1) && !seg.Any(s => i0 > s.A - 0.01 && i1 < s.B + 0.01)) throw new KitException($"门窗 {ins.Id.V()} 压在断口上");
            }
            var items = new List<Element> { e };
            for (int i = 1; i < seg.Count; i++) items.Add(_d.GetElement(ElementTransformUtils.CopyElement(_d, e.Id, XYZ.Zero).First()));
            for (int i = 0; i < seg.Count; i++)
            {
                if (items[i] is Wall wi)
                {
                    DropInserts(wi, x => { var s = (new P2(Mid(x).X, Mid(x).Y) - o).Dot(u); return s >= seg[i].A && s <= seg[i].B; });
                    if (noJoin || gap) { if (i > 0 || seg[i].A > 1e-6) WallUtils.DisallowWallJoinAtEnd(wi, 0); if (i < seg.Count - 1 || seg[i].B < flat - 1e-6) WallUtils.DisallowWallJoinAtEnd(wi, 1); }
                }
                ((LocationCurve)items[i].Location).Curve = Line.CreateBound(p + d * (seg[i].A / k), p + d * (seg[i].B / k));
            }
            made += seg.Count - 1; cutN++;
        }));
        _c.Done($"断开了 {cutN} 个构件，新增 {made} 段。" + (cutN == 0 && r.Fail.Count == 0 ? "\n选中的构件没有穿过柱或墙。" : ""), r.Fail);
    }

    /// <summary>构件沿 u 方向（从 o 起）占的范围，按实体顶点量。</summary>
    private static (double, double) Extent(Element e, P2 o, P2 u)
    {
        double a = double.MaxValue, b = double.MinValue;
        void Add(double x, double y) { double s = (new P2(x, y) - o).Dot(u); a = Math.Min(a, s); b = Math.Max(b, s); }
        foreach (var s in K.Solids(e, null, ViewDetailLevel.Coarse)) foreach (Edge ed in s.Edges) foreach (var q in ed.Tessellate()) Add(q.X, q.Y);
        if (b < a && e.get_BoundingBox(null) is { } bb) { Add(bb.Min.X, bb.Min.Y); Add(bb.Max.X, bb.Min.Y); Add(bb.Min.X, bb.Max.Y); Add(bb.Max.X, bb.Max.Y); }
        return (a, b);
    }

    // ───────── 楼板 ─────────
    private void Floors(bool lines)
    {
        var fs = _c.SelectedOrPick(e => e is Floor, "楼板").Cast<Floor>().ToList();
        var planes = new List<Plane>();
        if (lines)
        {
            foreach (var e in _c.PickMany(e => K.CurveOf(e) is Line && e is CurveElement or Grid, "选切割线（模型线、详图线、轴网都行），点「完成」。线按无限长切"))
            {
                var l = (Line)K.CurveOf(e)!; var n = l.Direction.Flat(); if (n.GetLength() < 1e-6) continue;
                planes.Add(Plane.CreateByNormalAndOrigin(n.Normalize().Left(), l.GetEndPoint(0)));
            }
        }
        int made = 0, same = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(fs, K.Label, f =>
        {
            var parts = new List<Solid>();
            foreach (var rf in HostObjectUtils.GetTopFaces(f))
            {
                if (f.GetGeometryObjectFromReference(rf) is not PlanarFace pf || Math.Abs(pf.FaceNormal.Z) < 0.99999) throw new KitException("有坡度或改过形状的楼板不处理");
                parts.AddRange(SolidUtils.SplitVolumes(GeometryCreationUtilities.CreateExtrusionGeometry(pf.GetEdgesAsCurveLoops(), XYZ.BasisZ, 1)));
            }
            foreach (var pl in planes) parts = parts.SelectMany(s => Halves(s, pl)).SelectMany(s => SolidUtils.SplitVolumes(s)).ToList();
            if (parts.Count < 2) { same++; return; }
            var lv = (Level)_d.GetElement(f.LevelId); double off = f.Num(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM); bool st = f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1;
            foreach (var s in parts)
            {
                var face = s.Faces.OfType<PlanarFace>().First(x => x.FaceNormal.Z > 0.999);
                var loops = face.GetEdgesAsCurveLoops().OrderByDescending(l => Math.Abs(LoopArea(l))).ToList();
                var nf = K.MakeFloor(_d, loops.Select(l => CurveLoop.CreateViaTransform(l, Transform.CreateTranslation(new XYZ(0, 0, lv.ProjectElevation - face.Origin.Z)))).ToList(), f.FloorType, lv, st);
                nf.Set(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, off); CopyParams(f, nf); made++;
            }
            _d.Delete(f.Id);
        }));
        _c.Done($"拆成了 {made} 块楼板。" + (same > 0 ? $"\n{same} 块没有可拆的地方，保持原样。" : "") + "\n原楼板已删除，标记、注释等参数带到了新楼板；标注和钢筋需要重做。", r.Fail);
    }

    private static double LoopArea(CurveLoop l) => Geo.Area(K.Points(l).Select(p => new P2(p.X, p.Y)).ToList());
    private static IEnumerable<Solid> Halves(Solid s, Plane p)
    {
        foreach (var q in new[] { p, Plane.CreateByNormalAndOrigin(p.Normal.Negate(), p.Origin) })
        {
            Solid? h = null;
            try { h = BooleanOperationsUtils.CutWithHalfSpace(s, q); } catch (Autodesk.Revit.Exceptions.InvalidOperationException) { }
            if (h is { Volume: > 1e-4 }) yield return h;
        }
    }
    private static void CopyParams(Element a, Element b)
    {
        foreach (Parameter p in a.Parameters)
        {
            if (p.IsReadOnly || !p.HasValue || p.StorageType == StorageType.ElementId) continue;
            var q = b.get_Parameter(p.Definition); if (q is null || q.IsReadOnly) continue;
            if (p.StorageType == StorageType.String) q.Set(p.AsString() ?? ""); else if (p.StorageType == StorageType.Double) q.Set(p.AsDouble()); else q.Set(p.AsInteger());
        }
    }

    // ───────── 拆单层 ─────────
    private void Layers()
    {
        var es = _c.SelectedOrPick(e => e is Floor || e is Wall w && w.WallType.Kind == WallKind.Basic && w.Location is LocationCurve { Curve: Line }, "多层直墙或楼板");
        var multi = es.Where(e => Cs(e) is { } s && s.GetLayers().Count(l => l.Width > 1e-6) > 1).ToList();
        if (multi.Count == 0) throw new KitException("选中的墙和楼板都只有一层，不用拆。");
        var a = new Ask(Title, $"{multi.Count} 个多层构件会拆开：原构件留作结构层（门窗还在它上面），其他层各建一个新构件，类型名自动起成「原类型_层序_材质」。", "elem-split-layer")
            .Bool("join", "新建的墙面层和原墙连接（门窗洞会跟着开）", true);
        a.OkText = "拆开"; if (!a.Show()) return;
        int made = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(multi, K.Label, e =>
        {
            var cs = Cs(e)!; var ls = cs.GetLayers().Where(l => l.Width > 1e-6).ToList(); double total = ls.Sum(l => l.Width);
            int core = ls.FindIndex(l => l.Function == MaterialFunctionAssignment.Structure); if (core < 0) core = Enumerable.Range(0, ls.Count).OrderByDescending(i => ls[i].Width).First();
            var type = (HostObjAttributes)_d.GetElement(e.GetTypeId());
            var types = ls.Select((l, i) => LayerType(type, cs, l, i + 1)).ToList();
            double before = 0; var pos = ls.Select(l => { double p = before + l.Width / 2; before += l.Width; return p; }).ToList();
            if (e is Wall w)
            {
                if (HasSketch(w)) throw new KitException("墙编辑过轮廓，没有动");
                w.Set(BuiltInParameter.WALL_KEY_REF_PARAM, (int)WallLocationLine.WallCenterline); _d.Regenerate();
                var line = ((LocationCurve)w.Location).Curve; XYZ ext = w.Orientation; double off = w.Num(BuiltInParameter.WALL_BASE_OFFSET), h = w.Num(BuiltInParameter.WALL_USER_HEIGHT_PARAM);
                for (int i = 0; i < ls.Count; i++)
                {
                    if (i == core) continue;
                    var n = Wall.Create(_d, line.CreateTransformed(Transform.CreateTranslation(ext * (total / 2 - pos[i]))), types[i].Id, w.LevelId, h, off, w.Flipped, false);
                    if (w.get_Parameter(BuiltInParameter.WALL_HEIGHT_TYPE)?.AsElementId() is { } top && top != ElementId.InvalidElementId) { n.Set(BuiltInParameter.WALL_HEIGHT_TYPE, top); n.Set(BuiltInParameter.WALL_TOP_OFFSET, w.Num(BuiltInParameter.WALL_TOP_OFFSET)); }
                    n.Set(BuiltInParameter.WALL_ATTR_ROOM_BOUNDING, 0); made++;
                    if (a.B("join")) { _d.Regenerate(); try { JoinGeometryUtils.JoinGeometry(_d, w, n); } catch (Autodesk.Revit.Exceptions.ArgumentException) { } }
                }
                w.ChangeTypeId(types[core].Id);
                ElementTransformUtils.MoveElement(_d, w.Id, ext * (total / 2 - pos[core]));
            }
            else
            {
                var f = (Floor)e; double off = f.Num(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM); var lv = (Level)_d.GetElement(f.LevelId);
                var tops = HostObjectUtils.GetTopFaces(f).Select(x => f.GetGeometryObjectFromReference(x) as PlanarFace).ToList();
                if (tops.Count != 1 || tops[0] is null || tops[0]!.FaceNormal.Z < 0.99999) throw new KitException("有坡度、改过形状或分成几块的楼板不处理");
                var loops = tops[0]!.GetEdgesAsCurveLoops().OrderByDescending(l => Math.Abs(LoopArea(l))).Select(l => CurveLoop.CreateViaTransform(l, Transform.CreateTranslation(new XYZ(0, 0, lv.ProjectElevation - tops[0]!.Origin.Z)))).ToList();
                for (int i = 0; i < ls.Count; i++)
                {
                    if (i == core) continue;
                    var n = K.MakeFloor(_d, loops, (FloorType)types[i], lv);
                    n.Set(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, off - (pos[i] - ls[i].Width / 2)); made++;
                }
                f.ChangeTypeId(types[core].Id); f.Set(BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, off - (pos[core] - ls[core].Width / 2));
            }
        }));
        _c.Done($"拆开了 {r.Ok} 个构件，新建 {made} 个单层构件。", r.Fail);
    }

    private CompoundStructure? Cs(Element e) => (_d.GetElement(e.GetTypeId()) as HostObjAttributes)?.GetCompoundStructure();
    private HostObjAttributes LayerType(HostObjAttributes t, CompoundStructure cs, CompoundStructureLayer l, int no)
    {
        string mat = _d.GetElement(l.MaterialId)?.Name ?? "无材质", name = $"{t.Name}_{no}_{mat}_{l.Width * K.Mm:0.#}";
        foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '-');
        var old = new FilteredElementCollector(_d).OfClass(t.GetType()).Cast<HostObjAttributes>().FirstOrDefault(x => x.Name == name);
        if (old != null) return old;
        var n = (HostObjAttributes)t.Duplicate(name);
        var s = CompoundStructure.CreateSingleLayerCompoundStructure(MaterialFunctionAssignment.Structure, l.Width, l.MaterialId);
        s.EndCap = cs.EndCap; n.SetCompoundStructure(s);
        return n;
    }
}
