using Autodesk.Revit.DB;

namespace KaifaTools.Kit;

/// <summary>用三角面拼实体（拼不成闭合实体时自动退成网格）。</summary>
internal sealed class MeshBuilder
{
    private readonly TessellatedShapeBuilder _b = new TessellatedShapeBuilder();
    private readonly ElementId _mat; private int _n;
    public MeshBuilder(ElementId? mat = null) { _mat = mat ?? ElementId.InvalidElementId; _b.OpenConnectedFaceSet(true); }

    public void Face(params XYZ[] pts) => Loops(new IList<XYZ>[] { pts });
    public void Loops(IList<IList<XYZ>> loops)
    {
        var f = loops.Count == 1 ? new TessellatedFace(loops[0], _mat) : new TessellatedFace(loops, _mat);
        if (!_b.DoesFaceHaveEnoughLoopsAndVertices(f)) return;      // 退化成线的面不要
        _b.AddFace(f); _n++;
    }
    public void Quad(XYZ a, XYZ b, XYZ c, XYZ d) { Face(a, b, c); Face(a, c, d); }

    public IList<GeometryObject> Build()
    {
        if (_n == 0) throw new KitException("没有生成任何面。");
        _b.CloseConnectedFaceSet();
        _b.Target = TessellatedShapeBuilderTarget.AnyGeometry;
        _b.Fallback = TessellatedShapeBuilderFallback.Mesh;
        _b.Build();
        return _b.GetBuildResult().GetGeometricalObjects();
    }

    /// <summary>沿折线放样：section 是断面的环（第一条外轮廓，其余是孔），坐标 (向右, 向上) 英尺。断面始终竖直，拐角按斜接。</summary>
    public static IList<GeometryObject> Sweep(IList<XYZ> path, IList<List<P2>> section, bool closed = false, ElementId? mat = null)
    {
        int n = path.Count; if (n < 2) throw new KitException("路径太短。");
        var m = new MeshBuilder(mat);
        var rings = new List<List<XYZ[]>>();      // [环][路径点] → 断面点
        foreach (var raw in section.Select((l, i) => (l, i)))
        {
            var loop = Geo.Clean(raw.l); if (Geo.Area(loop) > 0 != (raw.i == 0)) loop.Reverse();
            var r = new List<XYZ[]>();
            for (int i = 0; i < n; i++)
            {
                XYZ a = (i > 0 ? path[i] - path[i - 1] : closed ? path[0] - path[n - 1] : path[1] - path[0]).Flat(), b = (i < n - 1 ? path[i + 1] - path[i] : closed ? path[0] - path[n - 1] : path[i] - path[i - 1]).Flat();
                if (a.GetLength() < 1e-9 || b.GetLength() < 1e-9) throw new KitException("路径里有竖直的一段，断面没法沿它放样。");
                XYZ ra = a.Normalize().Left().Negate(), rb = b.Normalize().Left().Negate();
                double k = 1 + ra.DotProduct(rb); if (k < 0.1) throw new KitException("路径里有接近掉头的急弯。");
                XYZ right = (ra + rb) / k;
                r.Add(loop.Select(p => path[i] + right * p.X + XYZ.BasisZ * p.Y).ToArray());
            }
            rings.Add(r);
        }
        foreach (var r in rings)
            for (int i = 0; i < (closed ? n : n - 1); i++)
                for (int j = 0; j < r[i].Length; j++)
                {
                    int q = (j + 1) % r[i].Length, i2 = (i + 1) % n;
                    m.Quad(r[i][j], r[i][q], r[i2][q], r[i2][j]);
                }
        if (!closed)
        {
            m.Loops(rings.Select(r => (IList<XYZ>)Enumerable.Reverse(r[0]).ToArray()).ToList());
            m.Loops(rings.Select(r => (IList<XYZ>)r[n - 1]).ToList());
        }
        return m.Build();
    }

    /// <summary>圆管沿任意空间折线（可以有竖直段），拐角斜接。</summary>
    public static IList<GeometryObject> Tube(IList<XYZ> path, double r, int sides = 10, ElementId? mat = null)
    {
        var p = new List<XYZ>(); foreach (var q in path) if (p.Count == 0 || p[p.Count - 1].DistanceTo(q) > 0.003) p.Add(q); if (p.Count < 2) throw new KitException("路径太短。"); var m = new MeshBuilder(mat); var rings = new List<XYZ[]>();
        XYZ d = (p[1] - p[0]).Normalize(), u = Math.Abs(d.Z) < 0.9 ? d.CrossProduct(XYZ.BasisZ).Normalize() : d.CrossProduct(XYZ.BasisX).Normalize(), v = d.CrossProduct(u);
        var ring = Enumerable.Range(0, sides).Select(i => p[0] + u * (r * Math.Cos(2 * Math.PI * i / sides)) + v * (r * Math.Sin(2 * Math.PI * i / sides))).ToArray(); rings.Add(ring);
        for (int i = 1; i < p.Count; i++)
        {
            d = (p[i] - p[i - 1]).Normalize(); XYZ n = i < p.Count - 1 ? d + (p[i + 1] - p[i]).Normalize() : d; if (n.GetLength() < 0.2) throw new KitException("路径里有接近掉头的急弯。"); n = n.Normalize();
            ring = ring.Select(q => q + d * ((p[i] - q).DotProduct(n) / d.DotProduct(n))).ToArray(); rings.Add(ring);      // 每条母线沿当前段推到斜接面上
        }
        for (int i = 1; i < rings.Count; i++) for (int j = 0; j < sides; j++) { int k = (j + 1) % sides; m.Quad(rings[i - 1][j], rings[i - 1][k], rings[i][k], rings[i][j]); }
        m.Face(Enumerable.Reverse(rings[0]).ToArray()); m.Face(rings[rings.Count - 1]); return m.Build();
    }
}
