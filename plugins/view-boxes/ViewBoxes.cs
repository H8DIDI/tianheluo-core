using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>把视图的范围画成三维体块或平面里的框，看清剖面、详图、平面分区各管到哪里。</summary>
public class ViewBoxesCommand : KitCommand
{
    protected override string Title => "视图范围体块";
    private const string Mk = "THL视图范围";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "把剖面、立面、平面、三维剖切框的范围画成半透明体块，一眼看出哪里重叠、哪里漏了。体块是临时的，看完删掉。", "画体块", "按图纸检查：哪些楼层范围没有平面图覆盖", "删掉画过的体块"); if (m < 0) return; if (m == 2) { int n = 0; c.Tx(Title, () => n = K.DeleteMarked(d, Mk)); c.Done($"删掉了 {n} 个体块。"); return; }
        var vs = c.All<View>().Where(v => !v.IsTemplate && (v is View3D { IsSectionBoxActive: true } || v is ViewPlan or ViewSection && v.CropBoxActive)).OrderBy(v => v.ViewType.ToString()).ThenBy(v => v.Name, StringComparer.CurrentCulture).ToList(); if (vs.Count == 0) throw new KitException("没有打开裁剪或剖切框的视图。"); var on = new HashSet<long>(new FilteredElementCollector(d).OfClass(typeof(Viewport)).Cast<Viewport>().Select(p => p.ViewId.V()));
        if (m == 1)
        {
            var rows = new List<object[]>(); var id = new List<ElementId>(); foreach (var l in c.Levels()) { var es = new FilteredElementCollector(d).WherePasses(new ElementLevelFilter(l.Id)).WhereElementIsNotElementType().Where(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) != null).ToList(); if (es.Count == 0) continue; var pl = c.All<ViewPlan>().Where(v => !v.IsTemplate && v.GenLevel?.Id == l.Id && on.Contains(v.Id.V())).ToList(); var miss = es.Where(e => { var b = e.get_BoundingBox(null); var p = (b.Min + b.Max) / 2; return !pl.Any(v => !v.CropBoxActive || In(v, p)); }).ToList(); rows.Add(new object[] { l.Name, es.Count, pl.Count, miss.Count }); id.Add(l.Id); } Sheet.View(Title, "只算已经放到图纸上的平面。没覆盖 = 构件中心不在任何一张平面的裁剪范围里。", new[] { "标高", "构件", "图纸上的平面", "没覆盖的构件" }, rows, i => c.Select(new FilteredElementCollector(d).WherePasses(new ElementLevelFilter(id[i])).WhereElementIsNotElementType().Where(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) is { } b && !c.All<ViewPlan>().Any(v => !v.IsTemplate && v.GenLevel?.Id == id[i] && on.Contains(v.Id.V()) && (!v.CropBoxActive || In(v, (b.Min + b.Max) / 2)))).Select(e => e.Id))); return;
        }
        var sel = new HashSet<long>(c.Selected().Select(e => e.Id.V())); var pick = Sheet.Pick(Title, "勾选要画的视图。", new[] { "视图", "种类", "在图纸上", "比例" }, vs.Select(v => new object[] { v.Name, v.ViewType switch { ViewType.Section => "剖面", ViewType.Elevation => "立面", ViewType.Detail => "详图", ViewType.ThreeD => "三维", _ => "平面" }, on.Contains(v.Id.V()) ? "是" : "", "1:" + v.Scale }).ToList(), "画体块", i => sel.Contains(vs[i].Id.V())); if (pick is null || pick.Count == 0) return; (int Ok, List<string> Fail) r = (0, new List<string>()); var made = new List<ElementId>(); c.Tx(Title, () => r = c.Each(pick, i => vs[i].Name, i => { var v = vs[i]; var (b, t) = Box(v); XYZ P(double x, double y, double z) => t.OfPoint(new XYZ(x, y, z)); var pts = new[] { P(b.Min.X, b.Min.Y, b.Min.Z), P(b.Max.X, b.Min.Y, b.Min.Z), P(b.Max.X, b.Max.Y, b.Min.Z), P(b.Min.X, b.Max.Y, b.Min.Z) }; var lp = new CurveLoop(); for (int k = 0; k < 4; k++) lp.Append(Line.CreateBound(pts[k], pts[(k + 1) % 4])); var s = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { lp }, t.BasisZ, Math.Max(0.05, b.Max.Z - b.Min.Z)); made.Add(K.Shape(d, new[] { s }, Mk, v.Name).Id); })); if (made.Count > 0 && c.View is not ViewSheet) c.Tx("半透明显示", () => { var col = new[] { new Color(66, 133, 244), new Color(234, 88, 12), new Color(22, 163, 74), new Color(168, 85, 247), new Color(219, 39, 119), new Color(202, 138, 4) }; for (int i = 0; i < made.Count; i++) { var g = new OverrideGraphicSettings(); g.SetSurfaceTransparency(75); g.SetProjectionLineColor(col[i % col.Length]); g.SetProjectionLineWeight(4); c.View.SetElementOverrides(made[i], g); } }); c.Done($"画了 {r.Ok} 个体块，名称写在注释里。看完用第三项删掉。", r.Fail);
    }

    private static (BoundingBoxXYZ B, Transform T) Box(View v)
    {
        if (v is View3D v3) { var s = v3.GetSectionBox(); return (s, s.Transform); } var b = v.CropBox; if (v is ViewPlan p) { var r = p.GetViewRange(); double Z(PlanViewPlane k, double or) => v.Document.GetElement(r.GetLevelId(k)) is Level l ? l.ProjectElevation + r.GetOffset(k) : or; double cut = Z(PlanViewPlane.CutPlane, (v.GenLevel?.ProjectElevation ?? 0) + 4), lo = Z(PlanViewPlane.ViewDepthPlane, cut - 5), hi = Z(PlanViewPlane.TopClipPlane, cut + 3); if (lo > hi) (lo, hi) = (hi, lo); var t = b.Transform; double z = t.Origin.Z; var n = new BoundingBoxXYZ { Min = new XYZ(b.Min.X, b.Min.Y, t.BasisZ.Z > 0 ? lo - z : z - hi), Max = new XYZ(b.Max.X, b.Max.Y, t.BasisZ.Z > 0 ? hi - z : z - lo) }; return (n, t); } return (b, b.Transform);
    }
    private static bool In(View v, XYZ p) { var b = v.CropBox; var q = b.Transform.Inverse.OfPoint(p); return q.X >= b.Min.X && q.X <= b.Max.X && q.Y >= b.Min.Y && q.Y <= b.Max.Y; }
}
