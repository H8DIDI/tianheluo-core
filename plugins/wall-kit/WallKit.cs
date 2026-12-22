using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>墙柱梁调整：墙角切角倒圆、墙面齐柱边梁边、墙端梁端连接开关、相邻墙开洞、梁端缩进、柱到轴线距离。</summary>
public class WallKitCommand : KitCommand
{
    protected override string Title => "墙柱梁调整";
    private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        switch (Menu.Show(Title, "选要做的动作。", "墙角切角或倒圆（点两道墙）", "墙面对齐到柱、梁的边", "墙端、梁端允许或禁止连接", "门窗位置在贴着的平行墙上也开洞", "梁端缩进（留缝）", "柱到最近轴线的距离写进参数"))
        {
            case 0: Corner(); break;
            case 1: Flush(); break;
            case 2: Joins(); break;
            case 3: Through(); break;
            case 4: BeamGap(); break;
            case 5: ColumnGrid(); break;
        }
    }
    private static bool Straight(Element e) => e is Wall && e.Location is LocationCurve { Curve: Line };
    private static bool Beam(Element e) => e is FamilyInstance { StructuralType: StructuralType.Beam } && e.Location is LocationCurve;
    private static P2 P(XYZ p) => new P2(p.X, p.Y);
    private static Line Ln(Element w) => (Line)((LocationCurve)w.Location).Curve;

    private void Corner()
    {
        var a = new Ask(Title, "填完后依次点两道相交的直墙，可以连续点几组，按 Esc 结束。", "wall-kit-corner").Choice("how", "形式", new[] { "切角（直线）", "倒圆（圆弧）" }).Num("d", "切角边长或圆弧半径 mm", 500, 10);
        if (!a.Show()) return;
        for (int n = 0; ; n++)
        {
            Wall w1, w2;
            try { w1 = (Wall)_c.PickOne(Straight, "点第一道墙（Esc 结束）"); w2 = (Wall)_c.PickOne(e => Straight(e) && e.Id != w1.Id, "点第二道墙"); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { if (n > 0) _c.Done($"处理了 {n} 个墙角。"); return; }
            Line l1 = Ln(w1), l2 = Ln(w2); double z = l1.GetEndPoint(0).Z;
            if (!Geo.Hit(P(l1.GetEndPoint(0)), P(l1.Direction), P(l2.GetEndPoint(0)), P(l2.Direction), out double t, out _)) { _c.Say("两道墙平行，做不了切角。"); n--; continue; }
            XYZ x = l1.GetEndPoint(0) + l1.Direction * t;
            XYZ Far(Line l) => l.GetEndPoint(0).At(z).DistanceTo(x) > l.GetEndPoint(1).At(z).DistanceTo(x) ? l.GetEndPoint(0).At(z) : l.GetEndPoint(1).At(z);
            XYZ f1 = Far(l1), f2 = Far(l2), u1 = (f1 - x).Normalize(), u2 = (f2 - x).Normalize(); double ang = u1.AngleTo(u2), back = a.I("how") == 0 ? K.Ft(a.N("d")) : K.Ft(a.N("d")) / Math.Tan(ang / 2);
            if (back > f1.DistanceTo(x) - 0.01 || back > f2.DistanceTo(x) - 0.01) { _c.Say("切角比墙还长，请改小尺寸。"); n--; continue; }
            XYZ p = x + u1 * back, q = x + u2 * back;
            _c.Tx(Title, () =>
            {
                WallUtils.DisallowWallJoinAtEnd(w1, End(l1, x)); WallUtils.DisallowWallJoinAtEnd(w2, End(l2, x));
                Trim(w1, l1, x, p); Trim(w2, l2, x, q);
                var nw = (Wall)_d.GetElement(ElementTransformUtils.CopyElement(_d, w1.Id, XYZ.Zero).First());
                foreach (var h in nw.FindInserts(true, false, false, false)) _d.Delete(h);
                Curve c;
                if (a.I("how") == 0) c = Line.CreateBound(p, q);
                else { double r = K.Ft(a.N("d")); XYZ bis = (u1 + u2).Normalize(), ctr = x + bis * (r / Math.Sin(ang / 2)); c = Arc.Create(p, q, ctr - bis * r); }
                if (w1.Flipped != nw.Flipped) nw.Flip();
                // 新墙的走向要和第一道墙一致，内外面才不会反
                bool toCorner = End(l1, x) == 1; ((LocationCurve)nw.Location).Curve = toCorner ? c : c.CreateReversed();
                foreach (var w in new[] { w1, w2, nw }) for (int i = 0; i < 2; i++) WallUtils.AllowWallJoinAtEnd(w, i);
            });
        }
    }
    private static int End(Line l, XYZ x) => l.GetEndPoint(0).DistanceTo(x) < l.GetEndPoint(1).DistanceTo(x) ? 0 : 1;
    private static void Trim(Wall w, Line l, XYZ x, XYZ p) => ((LocationCurve)w.Location).Curve = End(l, x) == 0 ? Line.CreateBound(p, l.GetEndPoint(1)) : Line.CreateBound(l.GetEndPoint(0), p);

    /// <summary>墙所在直线左侧、右侧墙面到定位线的距离（左为正）。</summary>
    private static (double L, double R) Faces(Wall w)
    {
        Line l = Ln(w); XYZ o = l.GetEndPoint(0), n = l.Direction.Left(); double hi = double.MinValue, lo = double.MaxValue;
        foreach (var side in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            foreach (var r in HostObjectUtils.GetSideFaces(w, side))
                if (w.GetGeometryObjectFromReference(r) is PlanarFace f) { double d = (f.Origin - o).DotProduct(n); hi = Math.Max(hi, d); lo = Math.Min(lo, d); }
        if (hi < lo) { hi = w.Width / 2; lo = -hi; }
        return (hi, lo);
    }

    private void Flush()
    {
        var ws = _c.SelectedOrPick(Straight, "要移动的直墙").Cast<Wall>().ToList();
        var a = new Ask(Title, $"{ws.Count} 道墙会平移，让墙面和旁边柱子或梁的侧面齐平。只找和墙重叠的柱、梁。", "wall-kit-flush").Choice("to", "对齐到", new[] { "柱边", "梁边" }).Choice("side", "齐哪一侧", new[] { "离得近的一侧", "墙外侧", "墙内侧" }).Num("max", "最多移动 mm", 400, 1);
        if (!a.Show()) return;
        var cats = a.I("to") == 0 ? new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns } : new[] { BuiltInCategory.OST_StructuralFraming };
        var targets = cats.SelectMany(b => _c.Cat(b)).Where(e => e.get_BoundingBox(null) != null).ToList(); int same = 0;
        (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(ws, K.Label, w =>
        {
            Line l = Ln(w); XYZ o = l.GetEndPoint(0), n = l.Direction.Left(), u = l.Direction; var (hi, lo) = Faces(w); var bb = w.get_BoundingBox(null); double best = double.MaxValue; int extSide = Math.Sign(w.Orientation.DotProduct(n));
            foreach (var e in targets)
            {
                var b = e.get_BoundingBox(null); double m = K.Ft(a.N("max"));
                if (b.Min.X > bb.Max.X + m || b.Max.X < bb.Min.X - m || b.Min.Y > bb.Max.Y + m || b.Max.Y < bb.Min.Y - m || b.Min.Z > bb.Max.Z + 0.1 || b.Max.Z < bb.Min.Z - 0.1) continue;
                foreach (var s in K.Solids(e))
                    foreach (Face f in s.Faces)
                    {
                        if (f is not PlanarFace pf || Math.Abs(Math.Abs(pf.FaceNormal.DotProduct(n)) - 1) > 1e-4) continue;
                        var pts = pf.EdgeLoops.get_Item(0).Cast<Edge>().Select(q => (q.AsCurve().GetEndPoint(0) - o).DotProduct(u)).ToList(); if (pts.Max() < -0.1 || pts.Min() > l.Length + 0.1) continue;
                        double d = (pf.Origin - o).DotProduct(n); int sd = Math.Sign(pf.FaceNormal.DotProduct(n));
                        if (a.I("side") == 1 && sd != extSide || a.I("side") == 2 && sd == extSide) continue;
                        double mv = d - (sd > 0 ? hi : lo); if (Math.Abs(mv) < Math.Abs(best)) best = mv;
                    }
            }
            if (Math.Abs(best) > K.Ft(a.N("max"))) throw new KitException("范围内没找到能对齐的边");
            if (Math.Abs(best) < K.Ft(0.1)) { same++; return; }
            ElementTransformUtils.MoveElement(_d, w.Id, n * best);
        }));
        _c.Done($"对齐了 {r.Ok - same} 道墙，{same} 道原本就齐。", r.Fail);
    }

    private void Joins()
    {
        var es = _c.SelectedOrPick(e => e is Wall || Beam(e), "墙和梁");
        var a = new Ask(Title, $"已选 {es.Count(e => e is Wall)} 道墙、{es.Count(e => e is not Wall)} 根梁。", "wall-kit-join").Choice("on", "改成", new[] { "禁止连接", "允许连接" }).Choice("end", "哪一端", new[] { "两端", "起点", "终点" });
        if (!a.Show()) return; var ends = a.I("end") == 0 ? new[] { 0, 1 } : new[] { a.I("end") - 1 }; bool on = a.I("on") == 1; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(es, K.Label, e =>
        {
            foreach (int i in ends)
                if (e is Wall w) { if (on) WallUtils.AllowWallJoinAtEnd(w, i); else WallUtils.DisallowWallJoinAtEnd(w, i); }
                else if (on) StructuralFramingUtils.AllowJoinAtEnd((FamilyInstance)e, i); else StructuralFramingUtils.DisallowJoinAtEnd((FamilyInstance)e, i);
        }));
        _c.Done($"改了 {r.Ok} 个构件。", r.Fail);
    }

    private void Through()
    {
        var fs = _c.SelectedOrPick(e => e is FamilyInstance { Host: Wall } && e.Is(BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows), "门窗").Cast<FamilyInstance>().ToList(); var walls = _c.All<Wall>().Where(Straight).Where(w => w.WallType.Kind != WallKind.Curtain).ToList();
        var a = new Ask(Title, $"检查 {fs.Count} 个门窗。旁边平行、又没有连接几何形体的墙（面层墙、保温墙）会在同样位置开矩形洞。", "wall-kit-through").Num("gap", "两道墙的面最多相距 mm", 100, 0).Num("ex", "洞口每边多开 mm", 0, 0);
        if (!a.Show()) return; int made = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(fs, K.Label, f =>
        {
            var host = (Wall)f.Host; if (!Straight(host)) throw new KitException("只处理直墙上的门窗"); Line l = Ln(host); XYZ n = l.Direction.Left(), u = l.Direction, c = ((LocationPoint)f.Location).Point;
            double w = K.LenMm(f, "粗略宽度", "宽度", "Rough Width", "Width") ?? throw new KitException("读不到宽度"), h = K.LenMm(f, "粗略高度", "高度", "Rough Height", "Height") ?? throw new KitException("读不到高度");
            double sill = f.Num(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM), z = ((Level)_d.GetElement(f.LevelId)).ProjectElevation + sill, ex = K.Ft(a.N("ex")); var (hi, lo) = Faces(host);
            foreach (var o in walls)
            {
                if (o.Id == host.Id) continue; Line m = Ln(o); if (Math.Abs(m.Direction.DotProduct(n)) > 0.002 || JoinGeometryUtils.AreElementsJoined(_d, o, host)) continue;
                double d = (m.GetEndPoint(0) - l.GetEndPoint(0)).DotProduct(n), gap = Math.Max(d - o.Width / 2 - hi, lo - (d + o.Width / 2)); if (gap > K.Ft(a.N("gap")) || gap < -Math.Min(o.Width, host.Width)) continue;
                double s = (c - m.GetEndPoint(0)).DotProduct(m.Direction), hw = K.Ft(w) / 2 + ex; if (s - hw < 0 || s + hw > m.Length) continue;
                var ob = o.get_BoundingBox(null); if (ob is null || z + K.Ft(h) < ob.Min.Z + 0.01 || z > ob.Max.Z - 0.01) continue;
                XYZ q = m.GetEndPoint(0) + m.Direction * s; if (o.FindInserts(true, false, false, false).Select(i => _d.GetElement(i)).Any(e => e?.get_BoundingBox(null) is { } b && Near(b, q, z + K.Ft(h) / 2))) continue;
                _d.Create.NewOpening(o, (q - m.Direction * hw).At(Math.Max(z - ex, ob.Min.Z)), (q + m.Direction * hw).At(Math.Min(z + K.Ft(h) + ex, ob.Max.Z))); made++;
            }
        }));
        _c.Done($"开了 {made} 个洞。" + (made == 0 ? "旁边没有找到平行的墙，或者洞已经有了。" : ""), r.Fail);
    }
    private static bool Near(BoundingBoxXYZ b, XYZ q, double z) => q.X > b.Min.X - 0.1 && q.X < b.Max.X + 0.1 && q.Y > b.Min.Y - 0.1 && q.Y < b.Max.Y + 0.1 && z > b.Min.Z && z < b.Max.Z;

    private void BeamGap()
    {
        var bs = _c.SelectedOrPick(Beam, "梁").Cast<FamilyInstance>().ToList();
        var a = new Ask(Title, $"{bs.Count} 根梁的端头往里缩，常用于钢梁、预制梁留安装缝。改的是梁的「起点/终点延伸」参数，会先禁止端部连接。", "wall-kit-gap").Num("d", "每端缩进 mm（负数是伸出）", 20).Choice("end", "哪一端", new[] { "两端", "起点", "终点" });
        if (!a.Show()) return; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(bs, K.Label, b =>
        {
            foreach (int i in a.I("end") == 0 ? new[] { 0, 1 } : new[] { a.I("end") - 1 }) { StructuralFramingUtils.DisallowJoinAtEnd(b, i); if (!b.Set(i == 0 ? BuiltInParameter.START_EXTENSION : BuiltInParameter.END_EXTENSION, -K.Ft(a.N("d")))) throw new KitException("这种梁不能改端部延伸"); }
        }));
        _c.Done($"改了 {r.Ok} 根梁。", r.Fail);
    }

    private void ColumnGrid()
    {
        var cs = _c.SelectedOrPick(e => e.Is(BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns) && e.Location is LocationPoint, "柱子"); var gs = _c.All<Grid>().Where(g => g.Curve is Line).ToList(); if (gs.Count == 0) throw new KitException("项目里没有直线轴网。");
        var rows = cs.Select(e =>
        {
            XYZ p = ((LocationPoint)e.Location).Point;
            var near = gs.Select(g => { var l = (Line)g.Curve; XYZ u = l.Direction, n = Math.Abs(u.Y) >= Math.Abs(u.X) ? (u.Y > 0 ? new XYZ(u.Y, -u.X, 0) : new XYZ(-u.Y, u.X, 0)) : (u.X > 0 ? new XYZ(-u.Y, u.X, 0) : new XYZ(u.Y, -u.X, 0)); return (g, n, d: (p - l.GetEndPoint(0)).DotProduct(n) * K.Mm); }).OrderBy(x => Math.Abs(x.d)).ToList();
            var g1 = near[0]; var g2 = near.FirstOrDefault(x => Math.Abs(x.n.DotProduct(g1.n)) < 0.7); string F((Grid g, XYZ n, double d) x) => x.g is null ? "" : $"{x.g.Name}轴{(Math.Abs(x.d) < 0.5 ? "居中" : (x.d > 0 ? "+" : "") + Math.Round(x.d))}";
            var pair = new[] { g1, g2 }.Where(x => x.g != null).OrderByDescending(x => Math.Abs(x.n.X)).Select(F); return string.Join("，", pair);
        }).ToList();
        var a = new Ask(Title, "柱中心相对最近两根轴线的距离：往右、往上为正。例：3轴+200，B轴-150。", "wall-kit-col").Combo("p", "写进哪个参数", K.TextParams(cs), "注释"); if (!a.Show()) return;
        var keep = Sheet.Pick(Title, "请核对。", new[] { "柱", "位置" }, cs.Select((e, i) => new object[] { K.Label(e), rows[i] }).ToList(), "写入"); if (keep is null || keep.Count == 0) return; (int Ok, List<string> Fail) r = (0, new List<string>());
        _c.Tx(Title, () => r = _c.Each(keep, i => K.Label(cs[i]), i => { if (cs[i].LookupParameter(a.S("p")) is not { IsReadOnly: false, StorageType: StorageType.String } q) throw new KitException("没有这个文字参数"); q.Set(rows[i]); }));
        _c.Done($"写了 {r.Ok} 根柱。", r.Fail);
    }
}
