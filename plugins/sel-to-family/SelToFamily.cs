using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>把选中的构件（含导入的 CAD、体量、内建模型）做成一个可载入族，可替换原构件。</summary>
public class SelToFamilyCommand : KitCommand
{
    protected override string Title => "选中内容做成族";
    private static readonly (string N, string[] T)[] Cats = { ("常规模型", new[] { "公制常规模型", "Metric Generic Model" }), ("家具", new[] { "公制家具", "Metric Furniture" }), ("专用设备", new[] { "公制专用设备", "Metric Specialty Equipment" }), ("机械设备", new[] { "公制机械设备", "Metric Mechanical Equipment" }), ("场地", new[] { "公制场地", "Metric Site" }), ("橱柜", new[] { "公制橱柜", "Metric Casework" }), ("结构框架以外的钢构件（常规模型）", new[] { "公制常规模型", "Metric Generic Model" }) };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var es = c.SelectedOrPick(e => e.Category != null && e is not (RevitLinkInstance or ElementType) && (e is ImportInstance || e.Category.CategoryType == CategoryType.Model || e is CurveElement), "要做成族的构件或线"); var lines = es.OfType<CurveElement>().ToList(); var solidEs = es.Where(e => e is not CurveElement).ToList(); if (solidEs.Count == 0) { Detail(c, lines); return; }
        var ss = solidEs.SelectMany(e => K.Solids(e).Select(s => (E: e, S: s))).ToList(); if (ss.Count == 0) throw new KitException("选中的构件没有实体。网格类的模型（比如导入的三角面）请用「三维模型导入」处理。"); if (ss.Count > 2000) throw new KitException($"有 {ss.Count} 个实体，太多了，请分开做。");
        var pts = ss.SelectMany(x => x.S.Edges.Cast<Edge>()).SelectMany(x => x.Tessellate()).ToList(); XYZ lo = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Min(p => p.Z)), hi = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), pts.Max(p => p.Z)); var a = new Ask(Title, $"{solidEs.Count} 个构件，{ss.Count} 个实体，大小 {(hi.X - lo.X) * K.Mm:0}×{(hi.Y - lo.Y) * K.Mm:0}×{(hi.Z - lo.Z) * K.Mm:0} mm。" + (lines.Count > 0 ? $"{lines.Count} 条线不会放进去。" : ""), "sel-to-family").Text("n", "族名称", "自制族", true).Choice("cat", "类别", Cats.Select(x => x.N).ToArray()).Choice("o", "插入点", new[] { "底面中心", "底面左下角", "第一个构件的插入点" }).Bool("mat", "保留材质", true).Choice("rep", "原来的构件", new[] { "保留不动", "在原位放一个新族，原构件保留", "换成新族（删掉原构件）" }); if (!a.Show()) return;
        XYZ o = a.I("o") switch { 1 => lo, 2 when solidEs[0].Location is LocationPoint lp => lp.Point, _ => new XYZ((lo.X + hi.X) / 2, (lo.Y + hi.Y) / 2, lo.Z) }; var tr = Transform.CreateTranslation(o.Negate()); string tpl = FamilyKit.Template(c, Cats[a.I("cat")].T); int bad = 0;
        var f = FamilyKit.Make(c, tpl, a.S("n"), fd => { foreach (var (e, s) in ss) { Material? mt = null; if (a.B("mat")) { var id = s.Faces.Cast<Face>().OrderByDescending(x => x.Area).Select(x => x.MaterialElementId).FirstOrDefault(i => i != ElementId.InvalidElementId); mt = id is null ? null : d.GetElement(id) as Material; } try { FamilyKit.Put(fd, SolidUtils.CreateTransformed(s, tr), mt?.Name ?? "", mt is null ? 0 : mt.Color.IsValid ? mt.Color.Red << 16 | mt.Color.Green << 8 | mt.Color.Blue : 0xB0B0B0); } catch (Autodesk.Revit.Exceptions.ApplicationException) { bad++; } } if (bad == ss.Count) throw new KitException("这些实体放不进族里"); });
        string note = bad > 0 ? $"{bad} 个实体放不进去，跳过了。" : ""; if (a.I("rep") > 0) { var sym = FamilyKit.Types(f).First(); c.Tx(Title, () => { K.Use(sym); var lv = c.LevelBelow(o.Z); var fi = d.Create.NewFamilyInstance(o, sym, lv, StructuralType.NonStructural); d.Regenerate(); if (fi.Location is LocationPoint p && p.Point.DistanceTo(o) > 1e-4) ElementTransformUtils.MoveElement(d, fi.Id, o - p.Point); if (a.I("rep") == 2) { var k = c.Each(solidEs.Where(e => e.IsValidObject), K.Label, e => { if (e.IsValidObject) d.Delete(e.Id); }); if (k.Fail.Count > 0) note += $"{k.Fail.Count} 个原构件删不掉。"; } }); }
        c.Done($"族「{f.Name}」已载入，{note}" + (a.I("rep") == 0 ? "可以在项目浏览器里拖出来用。" : "已放在原来的位置。") + "几何是固定的，没有参数。");
    }

    /// <summary>只选了线：做成详图项目族。</summary>
    private void Detail(Ctx c, List<CurveElement> ls)
    {
        var v = c.View; if (v is View3D) throw new KitException("线要在平面、立面、剖面或绘图视图里选。"); var a = new Ask(Title, $"只选了 {ls.Count} 条线，做成「详图项目」族。插入点是图形中心。", "sel-to-family-d").Text("n", "族名称", "自制详图", true); if (!a.Show()) return; var cs = ls.Select(l => l.GeometryCurve).ToList(); var pts = cs.SelectMany(x => x.Tessellate()).ToList(); XYZ rx = v.RightDirection, uy = v.UpDirection, n = rx.CrossProduct(uy); double Mid(XYZ q) => (pts.Max(p => p.DotProduct(q)) + pts.Min(p => p.DotProduct(q))) / 2; var tr = Transform.Identity; tr.BasisX = new XYZ(rx.X, uy.X, n.X); tr.BasisY = new XYZ(rx.Y, uy.Y, n.Y); tr.BasisZ = new XYZ(rx.Z, uy.Z, n.Z); tr.Origin = new XYZ(-Mid(rx), -Mid(uy), -pts[0].DotProduct(n));
        var f = FamilyKit.Make(c, FamilyKit.Template(c, "公制详图项目", "Metric Detail Item", "公制详图构件", "Metric Detail Component"), a.S("n"), fd => { var fv = new FilteredElementCollector(fd).OfClass(typeof(ViewPlan)).Cast<View>().FirstOrDefault(x => !x.IsTemplate) ?? throw new KitException("样板里没有平面视图"); foreach (var x in cs) fd.FamilyCreate.NewDetailCurve(fv, x.CreateTransformed(tr)); }); c.Done($"详图族「{f.Name}」已载入，在「注释 → 构件 → 详图构件」里用。");
    }
}
