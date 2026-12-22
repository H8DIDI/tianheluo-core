using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>地形、楼板、屋面的上表面。地形表面和 2024 起的地形实体都从几何取，不依赖各自的接口。</summary>
internal static class Ground
{
    public static bool IsTopo(Element e) => e.Is(BuiltInCategory.OST_Topography) || e.Category?.Id.V() == -2001352;      // -2001352 = OST_Toposolid（2024 起）

    /// <summary>朝上的三角面（英尺，项目内部坐标）。</summary>
    public static List<Tri> Top(Element e, Transform? link = null)
    {
        var r = new List<Tri>(); var t0 = link ?? Transform.Identity;
        void Add(Mesh m, Transform t) { for (int i = 0; i < m.NumTriangles; i++) { var q = m.get_Triangle(i); XYZ a = t.OfPoint(q.get_Vertex(0)), b = t.OfPoint(q.get_Vertex(1)), c = t.OfPoint(q.get_Vertex(2)); r.Add(new Tri(new P2(a.X, a.Y), a.Z, new P2(b.X, b.Y), b.Z, new P2(c.X, c.Y), c.Z)); } }
        void Walk(GeometryElement? g, Transform t)
        {
            if (g is null) return;
            foreach (var o in g)
                if (o is Mesh m) Add(m, t);
                else if (o is Solid s) { foreach (Face f in s.Faces) { var bb = f.GetBoundingBox(); if (f.ComputeNormal((bb.Min + bb.Max) / 2).Z > 0.02 && f.Triangulate() is { } fm) Add(fm, t); } }
                else if (o is GeometryInstance gi) Walk(gi.GetSymbolGeometry(), t.Multiply(gi.Transform));
        }
        Walk(e.get_Geometry(new Options { DetailLevel = ViewDetailLevel.Fine }), t0); return r;
    }

    /// <summary>本项目和已载入链接里的全部地形。</summary>
    public static List<Tri> All(Ctx c, bool links = true)
    {
        var r = new FilteredElementCollector(c.Doc).WhereElementIsNotElementType().Where(IsTopo).SelectMany(e => Top(e)).ToList();
        if (links) foreach (var (d, t, _) in c.Links()) r.AddRange(new FilteredElementCollector(d).WhereElementIsNotElementType().Where(IsTopo).SelectMany(e => Top(e, t)));
        return r;
    }
}
