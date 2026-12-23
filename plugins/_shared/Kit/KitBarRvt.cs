using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>把杆件表做成 Revit 实体。</summary>
internal static class BarRvt
{
    public static XYZ X(V3 p) => new XYZ(p.X / K.Mm, p.Y / K.Mm, p.Z / K.Mm);
    public static V3 V(XYZ p) => new V3(p.X * K.Mm, p.Y * K.Mm, p.Z * K.Mm);

    public static Solid Solid(BarItem b, ElementId? mat = null)
    {
        var (u, v) = BarList.Axes(b.B - b.A); XYZ o = X(b.A), U = new XYZ(u.X, u.Y, u.Z), W = new XYZ(v.X, v.Y, v.Z), d = X(b.B) - o; CurveLoop l;
        if (b.H <= 0) { double r = b.W / 2 / K.Mm; l = new CurveLoop(); l.Append(Arc.Create(o, r, 0, Math.PI, U, W)); l.Append(Arc.Create(o, r, Math.PI, 2 * Math.PI, U, W)); }
        else { double x = b.W / 2 / K.Mm, y = b.H / 2 / K.Mm; l = K.Loop(new[] { o - U * x - W * y, o + U * x - W * y, o + U * x + W * y, o - U * x + W * y }); }
        return mat is null ? GeometryCreationUtilities.CreateExtrusionGeometry(new[] { l }, d.Normalize(), d.GetLength()) : GeometryCreationUtilities.CreateExtrusionGeometry(new[] { l }, d.Normalize(), d.GetLength(), new SolidOptions(mat, ElementId.InvalidElementId));
    }

    /// <summary>每个种类做成一个内建模型（每个最多 per 根），名称是 name + 种类，标记以 tag 开头，方便整组删掉。</summary>
    public static List<ElementId> Build(Document d, BarList list, string name, string tag, BuiltInCategory cat = BuiltInCategory.OST_GenericModel, Func<string, int>? color = null, int per = 400)
    {
        var ids = new List<ElementId>();
        foreach (var g in list.GroupBy(b => b.Kind))
        {
            ElementId? mat = color is null ? null : Mat(d, "THL " + g.Key, color(g.Key)); var bs = g.ToList();
            for (int i = 0; i < bs.Count; i += per) ids.Add(K.Shape(d, bs.Skip(i).Take(per).Select(b => (GeometryObject)Solid(b, mat)).ToList(), name + " " + g.Key, tag + " " + g.Key, cat).Id);
        }
        return ids;
    }

    /// <summary>按名字取材质，没有就按颜色建一个。</summary>
    public static ElementId Mat(Document d, string name, int rgb)
    {
        var m = new FilteredElementCollector(d).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == name); if (m != null) return m.Id;
        m = (Material)d.GetElement(Material.Create(d, name)); m.Color = new Color((byte)(rgb >> 16 & 255), (byte)(rgb >> 8 & 255), (byte)(rgb & 255)); return m.Id;
    }
}
