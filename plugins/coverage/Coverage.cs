using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Coverage;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>在平面图上画摄像头、探测器、无线点位的覆盖范围，按房间算覆盖率。</summary>
public class CoverageCommand : KitCommand
{
    protected override string Title => "点位覆盖范围"; private const string Tag = "THL覆盖";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not ViewPlan v) throw new KitException("请先打开平面图。"); int m = Menu.Show(Title, "按平面上的直线距离和墙的遮挡算，不考虑安装高度、俯角和信号穿墙。", "画覆盖范围，并按房间算覆盖率", "清除本视图里画过的覆盖范围"); if (m < 0) return;
        if (m == 1) { var ids = new FilteredElementCollector(d, v.Id).OfClass(typeof(FilledRegion)).Where(e => e.Comment().StartsWith(Tag, StringComparison.Ordinal)).Select(e => e.Id).ToList(); c.Tx(Title, () => { if (ids.Count > 0) d.Delete(ids); }); c.Done($"清除了 {ids.Count} 个。"); return; }
        var es = c.SelectedOrPick(e => e is FamilyInstance { Location: LocationPoint }, "摄像头、探测器、无线点位等").Cast<FamilyInstance>().ToList(); var ts = c.Types<FilledRegionType>(); if (ts.Count == 0) throw new KitException("项目里没有填充区域类型。");
        var a = new Ask(Title, $"{es.Count} 个点位。朝向取族的正面方向，方向不对就填修正角。", "coverage").Num("r", "覆盖半径 m", 10, 0.1).Num("fov", "水平视角 °（360 为全向）", 360, 1, 360).Num("near", "近处盲区 m（只影响覆盖率，图上不画）", 0, 0).Num("rot", "朝向修正 °（逆时针）", 0).Bool("wall", "墙挡住视线", true).Bool("col", "柱子也挡", true).Bool("glass", "幕墙不挡", true).Bool("link", "算上链接模型里的墙和柱", true).Choice("t", "填充样式（选半透明或稀疏的图案）", ts.Select(t => t.Name).ToList()).Choice("t2", "未覆盖处填充样式", new[] { "不画" }.Concat(ts.Select(t => t.Name)).ToList()).Num("grid", "算覆盖率的网格 mm", 300, 50); if (!a.Show()) return;
        Level lv = v.GenLevel ?? throw new KitException("这个平面图没有对应的标高。"); double z = lv.ProjectElevation + K.Ft(1200); var walls = a.B("wall") || a.B("col") ? Blocks(c, z, a.B("wall"), a.B("col"), a.B("glass"), a.B("link")) : new List<(P2, P2)>();
        var eyes = es.Select(e => { var p = ((LocationPoint)e.Location).Point; var f = e.FacingOrientation; return new Eye { At = new P2(p.X, p.Y), Dir = (Math.Abs(f.X) + Math.Abs(f.Y) < 1e-6 ? 0 : Math.Atan2(f.Y, f.X)) + a.N("rot") * Math.PI / 180, Fov = a.N("fov") * Math.PI / 180, Near = a.N("near") * 1000 / K.Mm, Far = a.N("r") * 1000 / K.Mm }; }).ToList(); (int Ok, List<string> Fail) r = (0, new List<string>());
        // 吸墙安装的点位在墙芯里或贴着墙面：先往正面挪出墙外，免得自己被那道墙挡住
        foreach (var e in eyes) { var w = walls.Where(s => Geo.Dist(e.At, s.Item1, s.Item2, out _) < K.Ft(60)).ToList(); if (w.Count > 0) e.At += new P2(Math.Cos(e.Dir), Math.Sin(e.Dir)) * K.Ft(130); }
        var rooms = new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_Rooms).OfType<Room>().Where(x => x.LevelId == lv.Id && x.Area > 0.1).ToList(); var rows = new List<object[]>(); var miss = new List<IList<P2>>(); double g = K.Ft(a.N("grid"));
        foreach (var x in rooms)
        {
            var loops = x.GetBoundarySegments(new SpatialElementBoundaryOptions()).Select(l => (IList<P2>)l.SelectMany(s => { var t = s.GetCurve().Tessellate(); return t.Take(t.Count - 1); }).Select(p => new P2(p.X, p.Y)).ToList()).Where(l => l.Count > 2).ToList(); if (loops.Count == 0) continue; var all = loops.SelectMany(l => l).ToList(); double x0 = all.Min(p => p.X), x1 = all.Max(p => p.X), y0 = all.Min(p => p.Y), y1 = all.Max(p => p.Y); if (!eyes.Any(e => e.At.X + e.Far > x0 && e.At.X - e.Far < x1 && e.At.Y + e.Far > y0 && e.At.Y - e.Far < y1)) continue;
            double st = Math.Max(g, Math.Sqrt((x1 - x0) * (y1 - y0) / 40000)); var near = eyes.Where(e => e.At.X + e.Far > x0 && e.At.X - e.Far < x1 && e.At.Y + e.Far > y0 && e.At.Y - e.Far < y1).ToList(); int n = 0, hit = 0; for (double y = y0 + st / 2; y < y1; y += st) { double? from = null; double to = 0; void End() { if (from is { } f0) miss.Add(new[] { new P2(f0 - st * 0.48, y - st * 0.48), new P2(to + st * 0.48, y - st * 0.48), new P2(to + st * 0.48, y + st * 0.48), new P2(f0 - st * 0.48, y + st * 0.48) }); from = null; } for (double px = x0 + st / 2; px < x1; px += st) { var p = new P2(px, y); if (!Geo.Inside(p, loops)) { End(); continue; } n++; if (near.Any(e => CoverMath.Sees(e, p, walls))) { hit++; End(); } else { from ??= px; to = px; } } End(); }
            if (n > 0) rows.Add(new object[] { x.Number, x.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "", Math.Round(x.Area * 0.09290304, 2), Math.Round(100.0 * hit / n, 1), Math.Round(x.Area * 0.09290304 * (n - hit) / n, 2) });
        }
        bool part = false; c.Tx(Title, () =>
        {
            double h = lv.ProjectElevation; XYZ P(P2 p) => new XYZ(p.X, p.Y, h); int i = 0; r = c.Each(eyes, _ => K.Label(es[i]), e => { i++; var fr = FilledRegion.Create(d, ts[a.I("t")].Id, v.Id, new List<CurveLoop> { K.Loop(CoverMath.See(e, walls).Select(P).ToList()) }); fr.Mark($"{Tag} {es[i - 1].Id.V()}"); });
            if (a.I("t2") > 0 && miss.Count > 0) { part = miss.Count > 3000; foreach (var ch in miss.Take(3000).Select((q, k) => (q, k)).GroupBy(q => q.k / 200)) FilledRegion.Create(d, ts[a.I("t2") - 1].Id, v.Id, ch.Select(q => K.Loop(q.q.Select(P).ToList())).ToList()).Mark(Tag + " 未覆盖"); }
        }); string note = $"画了 {r.Ok} 个点位的范围。" + (part ? "未覆盖的格子太多，只画了一部分，把网格调大些。" : "") + (r.Fail.Count > 0 ? "没画成：" + string.Join("；", r.Fail.Take(3)) : ""); if (rows.Count == 0) { c.Done(note + "\n附近没有房间，没有算覆盖率。"); return; } Sheet.View(Title, note + $"覆盖率按 {a.N("grid"):0} mm 网格估算，门洞按墙挡住算。", new[] { "房间编号", "房间名称", "面积 m²", "覆盖率 %", "未覆盖 m²" }, rows.OrderBy(x => (double)x[3]).ToList());
    }

    /// <summary>标高以上 1.2 m 处的墙、柱轮廓线段。墙取两侧面线，柱取外包矩形。</summary>
    private static List<(P2, P2)> Blocks(Ctx c, double z, bool wall, bool col, bool glass, bool link)
    {
        var r = new List<(P2, P2)>(); var docs = new List<(Document D, Transform T)> { (c.Doc, Transform.Identity) }; if (link) docs.AddRange(c.Links().Select(l => (l.Doc, l.T))); void Add(IList<P2> p) { for (int i = 0; i < p.Count; i++) r.Add((p[i], p[(i + 1) % p.Count])); }
        foreach (var (d, t) in docs)
        {
            bool Cut(Element e) => e.get_BoundingBox(null) is { } b && t.OfPoint(b.Min).Z < z && t.OfPoint(b.Max).Z > z; P2 F(XYZ p) { var q = t.OfPoint(p); return new P2(q.X, q.Y); }
            if (wall) foreach (var w in new FilteredElementCollector(d).OfClass(typeof(Wall)).Cast<Wall>()) if (w.Location is LocationCurve lc && !(glass && w.WallType.Kind == WallKind.Curtain) && Cut(w)) { var p = lc.Curve.Tessellate().Select(F).ToList(); if (p.Count < 2) continue; double hw = Math.Max(w.Width, K.Ft(20)) / 2; Add(Geo.OffsetLine(p, hw).Concat(Enumerable.Reverse(Geo.OffsetLine(p, -hw))).ToList()); }
            if (col) foreach (var e in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns }.SelectMany(b => new FilteredElementCollector(d).OfCategory(b).WhereElementIsNotElementType())) if (Cut(e)) { var b = e.get_BoundingBox(null); Add(new[] { F(b.Min), F(new XYZ(b.Max.X, b.Min.Y, 0)), F(b.Max), F(new XYZ(b.Min.X, b.Max.Y, 0)) }); }
        }
        return r;
    }
}
