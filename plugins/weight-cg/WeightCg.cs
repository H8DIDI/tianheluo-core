using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>重心与重量：按实体体积和材质密度算每个构件的重量、重心，以及整组的合重心。</summary>
public class WeightCgCommand : KitCommand
{
    private const string Mark = "THL重心";
    protected override string Title => "重心与重量";

    private sealed class Item { public Element E = null!; public double Vol, Kg; public XYZ Cg = XYZ.Zero; public string Note = ""; }

    internal override void Run(Ctx c)
    {
        var es = c.SelectedOrPick(e => e.Category != null && e.get_BoundingBox(null) != null && e.Category.CategoryType == CategoryType.Model, "要算重量的构件");
        var ps = new List<string> { "（不写）" }; ps.AddRange(K.TextParams(es));
        var a = new Ask(Title, $"已选 {es.Count} 个构件。材质里有密度就用材质的，没有的按下面的默认值。风管按展开面积乘板厚，水管按管壁算，其余按实体体积算。", "weight-cg")
            .Num("steel", "钢构件默认密度 kg/m³", 7850, 1).Num("conc", "其他构件默认密度 kg/m³", 2500, 1)
            .Num("duct", "风管板厚 mm", 0.75, 0.1, 20).Num("pipe", "管材密度 kg/m³（水管管壁）", 7850, 1)
            .Bool("mark", "在重心位置放标记（小十字，整组合重心放大的）", true).Num("size", "标记大小 mm", 150, 20)
            .Choice("par", "把重量写到文字参数", ps);
        if (!a.Show()) return;
        var items = new List<Item>(); var skip = new List<string>();
        foreach (var e in es)
        {
            var i = Measure(e, a);
            if (i is null) skip.Add(K.Label(e) + "：没有实体"); else items.Add(i);
        }
        if (items.Count == 0) throw new KitException("选中的构件都没有实体几何，算不了重量。");
        double kg = items.Sum(i => i.Kg);
        XYZ cg = items.Aggregate(XYZ.Zero, (s, i) => s + i.Cg * i.Kg) / kg;
        if (a.B("mark") || a.I("par") > 0)
            c.Tx(Title, () =>
            {
                if (a.B("mark"))
                {
                    K.DeleteMarked(c.Doc, Mark);
                    double r = K.Ft(a.N("size")) / 2;
                    foreach (var i in items) K.Shape(c.Doc, Cross(i.Cg, r), "重心", $"{Mark}:{i.E.Id.V()} {i.Kg:0.#}kg");
                    if (items.Count > 1) K.Shape(c.Doc, Cross(cg, r * 2.5), "合重心", $"{Mark}:合计 {kg:0.#}kg");
                }
                if (a.I("par") > 0)
                {
                    var r = c.Each(items, i => K.Label(i.E), i => { if (i.E.LookupParameter(ps[a.I("par")]) is not { IsReadOnly: false } p) throw new KitException("没有这个参数"); p.Set($"{i.Kg:0.#}"); });
                    skip.AddRange(r.Fail);
                }
            });
        var rows = items.Select(i => new object[] { i.E.Id.V(), i.E.Category.Name, i.E.Name, i.Vol, Math.Round(i.Kg, 1), Mm(i.Cg.X), Mm(i.Cg.Y), Mm(i.Cg.Z), i.Note }).ToList();
        rows.Add(new object[] { "合计", "", items.Count + " 个", items.Sum(i => i.Vol), Math.Round(kg, 1), Mm(cg.X), Mm(cg.Y), Mm(cg.Z), "合重心" });
        Sheet.View(Title, $"共 {items.Count} 个构件，总重 {kg / 1000:0.###} t。合重心（项目内部坐标）X {Mm(cg.X):0} Y {Mm(cg.Y):0} Z {Mm(cg.Z):0} mm。" + (skip.Count > 0 ? $"\n跳过 {skip.Count} 个：{string.Join("；", skip.Take(3))}" : ""),
            new[] { "ID", "类别", "类型", "体积 m³", "重量 kg", "重心 X mm", "重心 Y mm", "重心 Z mm", "说明" }, rows, i => { if (i < items.Count) c.Select(new[] { items[i].E.Id }); });
    }

    private static double Mm(double ft) => Math.Round(ft * K.Mm, 0);

    private static Item? Measure(Element e, Ask a)
    {
        const double M3 = 0.3048 * 0.3048 * 0.3048;
        if (e is Duct d && d.Location is LocationCurve lc)
        {
            double per = 0;
            var con = d.ConnectorManager.Connectors.Cast<Connector>().FirstOrDefault(x => x.ConnectorType == ConnectorType.End);
            if (con != null) per = con.Shape == ConnectorProfileType.Round ? Math.PI * d.Diameter : con.Shape == ConnectorProfileType.Rectangular ? 2 * (d.Width + d.Height) : Math.PI * (d.Width + d.Height) / 2;
            double v = per * 0.3048 * lc.Curve.Length * 0.3048 * a.N("duct") / 1000;
            return new Item { E = e, Vol = v, Kg = v * 7850, Cg = lc.Curve.Evaluate(0.5, true), Note = "按板厚算" };
        }
        if (e is Pipe p && p.Location is LocationCurve pc)
        {
            double od = p.Num(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER), id = p.Num(BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM);
            double v = Math.PI / 4 * (od * od - id * id) * pc.Curve.Length * M3;
            return new Item { E = e, Vol = v, Kg = v * a.N("pipe"), Cg = pc.Curve.Evaluate(0.5, true), Note = "按管壁算，不含水" };
        }
        double vol = 0, kg = 0; XYZ s = XYZ.Zero; bool guess = false;
        foreach (var so in K.Solids(e))
        {
            Face big = so.Faces.Cast<Face>().OrderByDescending(f => f.Area).First();
            double? den = Density(e.Document, big.MaterialElementId);
            if (den is null) { guess = true; den = LooksSteel(e, big) ? a.N("steel") : a.N("conc"); }
            double v = so.Volume * M3; vol += v; kg += v * den.Value; s += so.ComputeCentroid() * (v * den.Value);
        }
        return kg <= 0 ? null : new Item { E = e, Vol = vol, Kg = kg, Cg = s / kg, Note = guess ? "用了默认密度" : "" };
    }

    private static bool LooksSteel(Element e, Face f)
    {
        if (e is FamilyInstance { StructuralMaterialType: Autodesk.Revit.DB.Structure.StructuralMaterialType.Steel }) return true;
        string n = (e.Document.GetElement(f.MaterialElementId)?.Name ?? "") + K.TypeName(e);
        return n.Contains("钢") && !n.Contains("钢筋") && !n.Contains("混凝土") || n.IndexOf("steel", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>材质的结构资源密度，kg/m³（Revit 内部是 kg/ft³）。</summary>
    private static double? Density(Document doc, ElementId mat)
    {
        if (doc.GetElement(mat) is not Material m || doc.GetElement(m.StructuralAssetId) is not PropertySetElement p) return null;
        double d = p.GetStructuralAsset().Density / (0.3048 * 0.3048 * 0.3048);
        return d > 1 ? d : null;
    }

    private static IList<GeometryObject> Cross(XYZ o, double r)
    {
        double t = r / 8; var l = new List<GeometryObject>();
        foreach (var (x, y, z) in new[] { (XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ), (XYZ.BasisY, XYZ.BasisZ, XYZ.BasisX), (XYZ.BasisZ, XYZ.BasisX, XYZ.BasisY) })
        {
            XYZ b = o - x * r;
            l.Add(K.Prism(new[] { b - y * t - z * t, b + y * t - z * t, b + y * t + z * t, b - y * t + z * t }, x, 2 * r));
        }
        return l;
    }
}
