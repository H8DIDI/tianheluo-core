using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>沿构件在当前视图里的外轮廓生成填充区域、遮罩或详图线。</summary>
public class OutlineFillCommand : KitCommand
{
    protected override string Title => "构件轮廓填充";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var v = c.View; if (v is View3D or ViewSchedule or ViewSheet || v.ViewType is ViewType.DraftingView or ViewType.Legend) throw new KitException("请在平面、立面或剖面里用。"); var es = c.SelectedOrPick(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) != null, "构件"); var fs = c.All<FilledRegionType>().OrderBy(t => t.Name, StringComparer.CurrentCulture).ToList(); if (fs.Count == 0) throw new KitException("项目里没有填充区域类型。"); var fn = fs.Select(t => t.Name).ToList(); var ls = d.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories.Cast<Category>().OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); var ln = ls.Select(x => x.Name).ToList();
        var a = new Ask(Title, $"{es.Count} 个构件。轮廓是构件从看图方向投影下来的外形，画好后是二维图形，不跟着构件变。", "outline-fill").Choice("k", "生成", new[] { "填充区域", "只画轮廓线" }).Combo("f", "填充类型", fn, fn[0]).Combo("l", "轮廓线线型", ln, ln[0]).Num("o", "往外扩 mm（负数往里收）", 0, -5000, 5000).Bool("hole", "保留洞口", true).Bool("one", "合成一个填充区域", false); if (!a.Show()) return; XYZ dir = v.ViewDirection; var pl = Plane.CreateByNormalAndOrigin(dir, v.Origin); var ft = fs[fn.IndexOf(a.S("f"))]; var lt = ls[ln.IndexOf(a.S("l"))]; var all = new List<CurveLoop>(); int made = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        void Draw(IList<CurveLoop> lp) { if (a.I("k") == 0) { var g = FilledRegion.Create(d, ft.Id, v.Id, lp); if (lt.GetGraphicsStyle(GraphicsStyleType.Projection) is { } gs && FilledRegion.IsValidLineStyleIdForFilledRegion(d, gs.Id)) g.SetLineStyleId(gs.Id); made++; } else foreach (var q in lp.SelectMany(x => x)) { var x = d.Create.NewDetailCurve(v, q); x.LineStyle = lt.GetGraphicsStyle(GraphicsStyleType.Projection); made++; } }
        c.Tx(Title, () => { r = c.Each(es, K.Label, e => { Solid? u = null; foreach (var s in K.Solids(e)) { var flat = Flat(s, pl, dir); if (flat is null) continue; try { u = u is null ? flat : BooleanOperationsUtils.ExecuteBooleanOperation(u, flat, BooleanOperationsType.Union); } catch (Autodesk.Revit.Exceptions.InvalidOperationException) { } } if (u is null) throw new KitException("取不到轮廓"); var lp = Loops(u, dir, a.B("hole")); if (Math.Abs(a.N("o")) > 0.01) lp = lp.Select(x => Off(x, K.Ft(a.N("o")), dir)).ToList(); if (a.B("one") && a.I("k") == 0) all.AddRange(lp); else Draw(lp); }); if (all.Count > 0) Draw(all); }); c.Done($"处理了 {r.Ok} 个构件，画了 {made} 个{(a.I("k") == 0 ? "填充区域" : "线段")}。", r.Fail);
    }

    /// <summary>实体沿看图方向压成薄片：薄片之间能可靠地做并集。</summary>
    private static Solid? Flat(Solid s, Plane pl, XYZ dir)
    {
        try { using var x = ExtrusionAnalyzer.Create(s, pl, dir); var f = x.GetExtrusionBase(); var lp = f.GetEdgesAsCurveLoops(); double d = (lp[0].First().GetEndPoint(0) - pl.Origin).DotProduct(dir); if (Math.Abs(d) > 1e-9) { var t = Transform.CreateTranslation(dir * -d); lp = lp.Select(q => CurveLoop.CreateViaTransform(q, t)).ToList(); } return GeometryCreationUtilities.CreateExtrusionGeometry(lp, dir, 0.1); }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return null; }
    }
    private static List<CurveLoop> Loops(Solid s, XYZ dir, bool hole) { var r = new List<CurveLoop>(); foreach (var f in s.Faces.Cast<Face>().OfType<PlanarFace>().Where(f => f.FaceNormal.IsAlmostEqualTo(-dir))) { var l = f.GetEdgesAsCurveLoops().ToList(); if (!hole) l = l.OrderByDescending(q => q.GetExactLength()).Take(1).ToList(); r.AddRange(l); } return r.Count > 0 ? r : throw new KitException("取不到轮廓"); }
    private static CurveLoop Off(CurveLoop l, double o, XYZ dir) { try { return CurveLoop.CreateViaOffset(l, l.IsCounterclockwise(dir) ? o : -o, dir); } catch (Autodesk.Revit.Exceptions.ApplicationException) { throw new KitException("轮廓太碎，扩不了，把外扩改成 0 试试"); } }
}
