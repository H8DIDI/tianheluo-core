using View = Autodesk.Revit.DB.View;
using System.Diagnostics;
using Autodesk.Revit.DB;

namespace KaifaTools.SeasonFx;

/// <summary>
/// Reads the model once (read-only) and keeps only what the weather needs: upward-facing triangles (where snow settles and rain lands)
/// and the side faces of larger elements (which hide things behind them). Runs inside an ExternalEvent; it has a time and triangle budget
/// so a huge model cannot hold Revit for long.
/// </summary>
internal static class SceneBuilder
{
    private const int TopBudget = 260_000, BlockBudget = 120_000, TimeBudgetMs = 8000;

    private static readonly string[] TopNames =
    {
        "OST_Topography", "OST_Toposolid", "OST_Floors", "OST_Roofs", "OST_Site", "OST_Parking", "OST_Roads", "OST_BuildingPad",
        "OST_Walls", "OST_StructuralFoundation", "OST_StructuralFraming", "OST_StructuralColumns", "OST_Columns", "OST_GenericModel",
        "OST_SpecialityEquipment", "OST_ElectricalEquipment", "OST_MechanicalEquipment", "OST_PlumbingFixtures", "OST_Stairs", "OST_Ramps",
    };
    private static readonly string[] FirstPass = { "OST_Topography", "OST_Toposolid", "OST_Floors", "OST_Roofs", "OST_Site", "OST_Parking", "OST_Roads", "OST_BuildingPad" };
    private static readonly string[] NoBlock = { "OST_Topography", "OST_Toposolid", "OST_Site", "OST_Parking", "OST_Roads", "OST_BuildingPad", "OST_Floors" };

    private static HashSet<long> Ids(string[] names)
    {
        var set = new HashSet<long>();
        foreach (var n in names) if (Enum.TryParse(n, out BuiltInCategory bic)) set.Add((long)(int)bic);
        return set;
    }

    public static SceneCache Build(Document doc, View3D view)
    {
        var sw = Stopwatch.StartNew();
        var all = Ids(TopNames); var first = Ids(FirstPass); var noBlock = Ids(NoBlock);
        var elems1 = new List<Element>(); var elems2 = new List<Element>();
        foreach (var e in new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
        {
            var c = e.Category; if (c is null) continue;
            long id = c.Id.V();
            if (!all.Contains(id)) continue;
            (first.Contains(id) ? elems1 : elems2).Add(e);
        }

        var cache = new SceneCache { ViewId = view.Id.V() };
        var top = new List<float>(); var block = new List<float>();
        bool haveO = false;
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        int topN = 0, blockN = 0, used = 0;
        var opt = new Options { View = view, ComputeReferences = false, IncludeNonVisibleObjects = false };

        void Add(List<float> dst, XYZ a, XYZ b, XYZ c)
        {
            if (!haveO) { cache.OX = a.X; cache.OY = a.Y; cache.OZ = a.Z; haveO = true; }
            foreach (var p in new[] { a, b, c })
            {
                dst.Add((float)(p.X - cache.OX)); dst.Add((float)(p.Y - cache.OY)); dst.Add((float)(p.Z - cache.OZ));
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            }
        }

        bool Out() => sw.ElapsedMilliseconds > TimeBudgetMs || (topN >= TopBudget && blockN >= BlockBudget);

        void Faces(GeometryElement ge, bool canBlock, bool isTerrain)
        {
            foreach (GeometryObject go in ge)
            {
                if (Out()) return;
                if (go is Solid s)
                {
                    if (s.Faces.Size == 0) continue;
                    foreach (Face f in s.Faces)
                    {
                        double area = f.Area;
                        bool planar = f is PlanarFace;
                        if (planar)
                        {
                            double nz = ((PlanarFace)f).FaceNormal.Z;
                            if (nz > 0.5)
                            {
                                if (topN >= TopBudget || (area < 0.12 && !isTerrain)) continue;
                            }
                            else
                            {
                                if (!canBlock || blockN >= BlockBudget || area < 1.0 || Math.Abs(nz) > 0.5) continue;
                            }
                        }
                        else if (area < 0.12 && !isTerrain) continue;

                        Mesh m;
                        try { m = f.Triangulate(); } catch { continue; }
                        if (m is null) continue;
                        int n = m.NumTriangles;
                        for (int i = 0; i < n; i++)
                        {
                            var t = m.get_Triangle(i);
                            XYZ a = t.get_Vertex(0), b = t.get_Vertex(1), c = t.get_Vertex(2);
                            var nrm = (b - a).CrossProduct(c - a);
                            double len = nrm.GetLength(); if (len < 1e-9) continue;
                            double nzz = nrm.Z / len;
                            if (nzz > 0.5) { if (topN < TopBudget) { Add(top, a, b, c); topN++; } }
                            else if (canBlock && blockN < BlockBudget && Math.Abs(nzz) <= 0.5) { Add(block, a, b, c); blockN++; }
                        }
                    }
                }
                else if (go is GeometryInstance gi)
                {
                    GeometryElement inst;
                    try { inst = gi.GetInstanceGeometry(); } catch { continue; }
                    if (inst is not null) Faces(inst, canBlock, isTerrain);
                }
            }
        }

        foreach (var list in new[] { elems1, elems2 })
        {
            foreach (var e in list)
            {
                if (Out()) break;
                try
                {
                    var ge = e.get_Geometry(opt);
                    if (ge is null) continue;
                    long id = e.Category!.Id.V();
                    bool terrain = first.Contains(id);
                    Faces(ge, !noBlock.Contains(id), terrain);
                    used++;
                }
                catch { }
            }
        }

        cache.Top = top.ToArray(); cache.TopCount = topN;
        cache.Block = block.ToArray(); cache.BlockCount = blockN;
        cache.Truncated = Out();
        cache.MinX = minX; cache.MinY = minY; cache.MinZ = minZ; cache.MaxX = maxX; cache.MaxY = maxY; cache.MaxZ = maxZ;
        cache.Summary = $"读取 {used} 个构件，顶面 {topN:N0} 个三角形、遮挡面 {blockN:N0} 个，用时 {sw.Elapsed.TotalSeconds:0.0} 秒" + (cache.Truncated ? "（超出预算，只读了一部分）" : "");
        return cache;
    }
}
