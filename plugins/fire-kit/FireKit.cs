using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.FireKit;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>找出管线穿越防火墙、楼板的位置并列封堵做法；统计钢构件防火涂料面积和用量。</summary>
public class FireKitCommand : KitCommand
{
    protected override string Title => "防火封堵与防火涂料";

    internal override void Run(Ctx c) { int m = Menu.Show(Title, "", "管线穿越防火墙和楼板：列位置和封堵做法", "钢构件防火涂料：面积、形状系数、用量"); if (m == 0) Seal(c); else if (m == 1) Paint(c); }

    private void Seal(Ctx c)
    {
        var a = new Ask(Title, "防火墙按「防火等级」参数或类型名关键字来认。做法是常见建议，以所选封堵产品的检测报告和设计说明为准。", "fire-seal").Text("wk", "防火墙类型名关键字", "防火|FW|FR", false).Bool("fr", "「防火等级」参数不为空的墙也算", true).Bool("fl", "楼板全部算", true).Bool("lk", "链接模型里的墙和楼板也算", true).Bool("mk", "在每个位置放一个小方块标记（常规模型）", false); if (!a.Show()) return; var d = c.Doc;
        bool Fire(Element e) { if (e is Floor) return a.B("fl"); if (e is not Wall w || w.WallType.Kind == WallKind.Curtain) return false; if (a.S("wk").Length > 0 && a.S("wk").Split('|').Any(k => k.Length > 0 && w.WallType.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)) return true; return a.B("fr") && !string.IsNullOrWhiteSpace(K.Text(w.WallType.get_Parameter(BuiltInParameter.FIRE_RATING))); }
        var hosts = new List<(Element E, Solid S, BoundingBoxXYZ B, string Src)>(); void Add(Document doc, Transform t, string src) { foreach (var e in new FilteredElementCollector(doc).WherePasses(new LogicalOrFilter(new ElementClassFilter(typeof(Wall)), new ElementClassFilter(typeof(Floor)))).Where(Fire)) foreach (var s in K.Solids(e, t, ViewDetailLevel.Coarse)) { var b = s.GetBoundingBox(); hosts.Add((e, s, b, src)); } }
        Add(d, Transform.Identity, ""); if (a.B("lk")) foreach (var (ld, t, l) in c.Links()) Add(ld, t, l.Name.Split(':')[0].Trim()); if (hosts.Count == 0) throw new KitException("没有找到防火墙或楼板。请检查墙类型的「防火等级」或关键字。");
        // 实体包围盒换到项目坐标，先粗筛再求交
        var box = hosts.Select(h => { var t = h.B.Transform; var ps = from x in new[] { h.B.Min.X, h.B.Max.X } from y in new[] { h.B.Min.Y, h.B.Max.Y } from z in new[] { h.B.Min.Z, h.B.Max.Z } select t.OfPoint(new XYZ(x, y, z)); var l = ps.ToList(); return (A: new XYZ(l.Min(p => p.X), l.Min(p => p.Y), l.Min(p => p.Z)), B: new XYZ(l.Max(p => p.X), l.Max(p => p.Y), l.Max(p => p.Z))); }).ToList();
        var mep = new FilteredElementCollector(d).OfClass(typeof(MEPCurve)).Cast<MEPCurve>().Where(Mep.Straight).ToList(); var res = new List<(MEPCurve M, int H, XYZ P, object[] R)>(); var opt = new SolidCurveIntersectionOptions();
        foreach (var e in mep)
        {
            var ln = Mep.Ln(e); XYZ p = ln.GetEndPoint(0), q = ln.GetEndPoint(1), lo = new XYZ(Math.Min(p.X, q.X), Math.Min(p.Y, q.Y), Math.Min(p.Z, q.Z)), hi = new XYZ(Math.Max(p.X, q.X), Math.Max(p.Y, q.Y), Math.Max(p.Z, q.Z)); var seen = new HashSet<(long, string)>();
            for (int i = 0; i < hosts.Count; i++)
            {
                var b = box[i]; if (hi.X < b.A.X || hi.Y < b.A.Y || hi.Z < b.A.Z || lo.X > b.B.X || lo.Y > b.B.Y || lo.Z > b.B.Z) continue; SolidCurveIntersection it; try { it = hosts[i].S.IntersectWithCurve(ln, opt); } catch (Autodesk.Revit.Exceptions.ApplicationException) { continue; } if (it is null || it.SegmentCount == 0) continue; var sg = it.GetCurveSegment(0); XYZ mid = sg.Evaluate(0.5, true); if (sg.Length > 3 && sg.Length > 0.5 * ln.Length || !seen.Add((hosts[i].E.Id.V(), hosts[i].Src))) continue;
                string kind = e is Duct ? "风管" : e is CableTray ? "桥架" : e is Conduit ? "线管" : "水管"; var (w, h, rd) = Mep.Size(e); string mat = e is Pipe ? K.TypeName(e) + " " + K.Text(e.get_Parameter(BuiltInParameter.RBS_PIPE_MATERIAL_PARAM)) : ""; bool wall = hosts[i].E is Wall; res.Add((e, i, mid, new object[] { e.Id.V(), kind, Mep.SystemName(e), rd ? $"φ{w * K.Mm:0}" : $"{w * K.Mm:0}×{h * K.Mm:0}", wall ? "墙" : "楼板", hosts[i].E.Name, K.Text(hosts[i].E.Document.GetElement(hosts[i].E.GetTypeId())?.get_Parameter(BuiltInParameter.FIRE_RATING)), hosts[i].Src, c.LevelBelow(mid.Z).Name, FireMath.Seal(kind, FireMath.Plastic(mat), w * K.Mm, wall) }));
            }
        }
        if (res.Count == 0) { c.Say($"查了 {mep.Count} 段管线，没有穿越防火墙或楼板。"); return; }
        if (a.B("mk")) c.Tx(Title, () => { K.DeleteMarked(d, "fire-seal"); foreach (var x in res) { double s = K.Ft(60) + Math.Max(Mep.Size(x.M).W, Mep.Size(x.M).H) / 2; K.Shape(d, new GeometryObject[] { K.Prism(new[] { x.P + new XYZ(-s, -s, -s), x.P + new XYZ(s, -s, -s), x.P + new XYZ(s, s, -s), x.P + new XYZ(-s, s, -s) }, XYZ.BasisZ, 2 * s) }, "防火封堵", "fire-seal " + x.R[9]); } });
        Sheet.View(Title, $"{res.Count} 处穿越，{res.Count(x => (string)x.R[4] == "墙")} 处穿墙、{res.Count(x => (string)x.R[4] == "楼板")} 处穿板。倾斜或顺着墙走的管线请人工看。", new[] { "管线 ID", "种类", "系统", "尺寸", "穿过", "类型", "防火等级", "来自链接", "楼层", "建议做法" }, res.Select(x => x.R).ToList(), i => { c.Select(new[] { res[i].M.Id }); c.Ui.ShowElements(res[i].M.Id); });
    }

    private void Paint(Ctx c)
    {
        bool Steel(Element e) { if (e is not FamilyInstance f || !e.Is(BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns)) return false; return f.StructuralMaterialType == Autodesk.Revit.DB.Structure.StructuralMaterialType.Steel || f.GetMaterialIds(false).Any(i => c.Doc.GetElement(i)?.Name is { } n && (n.Contains("钢") && !n.Contains("钢筋") || n.IndexOf("steel", StringComparison.OrdinalIgnoreCase) >= 0)); }
        var es = c.Selected(Steel); if (es.Count == 0) es = c.Cat(BuiltInCategory.OST_StructuralFraming).Concat(c.Cat(BuiltInCategory.OST_StructuralColumns)).Where(Steel).ToList(); if (es.Count == 0) throw new KitException("没有找到钢梁、钢柱。请检查族的结构材质类型。");
        var a = new Ask(Title, $"{es.Count} 根钢构件。涂层厚度必须由设计按构件荷载比、耐火极限和产品等效热阻算出，下表只是示意，请换成项目的。", "fire-paint").Memo("tc", "柱：形状系数上限(1/m) 厚度 mm", "100 20\n150 25\n200 30\n300 35\n9999 40", 5).Memo("tb", "梁：形状系数上限(1/m) 厚度 mm", "100 15\n150 18\n200 22\n300 26\n9999 30", 5).Num("den", "涂料干密度 kg/m³", 500, 100, 2000).Num("loss", "损耗 %", 10, 0, 100).Num("top", "梁顶被楼板盖住：扣掉梁顶面（1 = 扣，0 = 不扣）", 1, 0, 1); if (!a.Show()) return; var tc = FireMath.Table(a.Lines("tc")); var tb = FireMath.Table(a.Lines("tb")); int bad = 0;
        var ls = es.Select(e => { var ss = K.Solids(e); double v = ss.Sum(s => s.Volume) * U.M3, ar = ss.SelectMany(s => s.Faces.Cast<Face>()).Where(f => !(a.N("top") >= 0.5 && e.Is(BuiltInCategory.OST_StructuralFraming) && f is PlanarFace { FaceNormal.Z: > 0.95 } p && p.Origin.Z > (e.get_BoundingBox(null)?.Max.Z ?? 0) - 0.05)).Sum(f => f.Area) * U.M2; bool col = e.Is(BuiltInCategory.OST_StructuralColumns); double fv = FireMath.Factor(ar, v), t = FireMath.Thick(col ? tc : tb, fv); return (E: e, Col: col, V: v, A: ar, F: fv, T: t); }).Where(x => { if (x.V <= 0) bad++; return x.V > 0; }).ToList();
        var rows = ls.GroupBy(x => (x.Col, T: K.TypeName(x.E), Th: x.T)).OrderBy(g => g.Key.Col).ThenBy(g => g.Key.T, StringComparer.CurrentCulture).Select(g => new object[] { g.Key.Col ? "柱" : "梁、支撑", g.Key.T, g.Count(), Math.Round(g.Average(x => x.F), 1), g.Key.Th, Math.Round(g.Sum(x => x.A), 2), Math.Round(g.Sum(x => x.A) * g.Key.Th / 1000, 3), Math.Round(g.Sum(x => x.A) * g.Key.Th / 1000 * a.N("den") * (1 + a.N("loss") / 100)) }).ToList();
        Sheet.View(Title, $"涂装面积合计 {ls.Sum(x => x.A):0.0} m²，涂料约 {rows.Sum(r => (double)r[7]):0} kg（含损耗）。" + (bad > 0 ? $"{bad} 根读不到实体。" : "") + "面积含构件端面，节点板和螺栓没有计入。厚度以设计为准。", new[] { "构件", "类型", "根数", "平均形状系数 1/m", "厚度 mm", "面积 m²", "涂料体积 m³", "用量 kg" }, rows);
    }
}
