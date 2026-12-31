using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PitEarth;

namespace KaifaTools.Commands;

/// <summary>按基础、集水井或闭合线算基坑挖方、回填，可生成坑面示意。</summary>
public class PitEarthCommand : KitCommand
{
    protected override string Title => "基坑土方量"; private const string Tag = "THL基坑";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; bool IsBody(Element e) => e.Is(BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Floors, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Walls, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures) && !IsMine(e);
        var topo = Ground.All(c); var tin = topo.Count > 0 ? new Tin(topo) : null; double top = topo.Count > 0 ? topo.Max(t => Math.Max(t.Za, Math.Max(t.Zb, t.Zc))) : 0;
        var es = c.Selected(e => IsBody(e) || e is CurveElement); var pits = new List<Pit>();
        for (bool again = true; again;)
        {
            again = false; var bad = new List<string>(); var src = Bodies(es.Where(e => e is not CurveElement), bad).Concat(Loops(es.OfType<CurveElement>().ToList(), bad)).ToList();
            using var b = PitBoard.Make(Title, src, bad, tin, top, pits);
            b.Open = r => c.Select(((List<long>)r.Tag!).Select(EidCompat.MakeEid));
            b.Pick("选坑底轮廓线", () => { es = c.PickMany(e => e is CurveElement, "框选首尾相接的闭合线（坑底轮廓），然后点选项栏的「完成」"); again = true; });
            b.Pick("选基础、集水井", () => { es = c.PickMany(IsBody, "框选基础、底板、集水井，然后点选项栏的「完成」"); again = true; });
            b.Button("删除坑面", _ => { int n = 0; c.Tx("删除坑面", () => n = K.DeleteMarked(d, Tag)); return n > 0 ? $"删了 {n} 个坑面。" : "模型里没有生成过的坑面。"; });
            b.Main("生成坑面", _ =>
            {
                int n = 0; var no = new List<string>();
                c.Tx("生成坑面", () => { K.DeleteMarked(d, Tag); foreach (var p in pits.Where(p => p.Vol > 0)) { double h = p.AvgZ - p.Bottom; if (h < K.Ft(20)) continue; try { K.Shape(d, Bowl(p, h), "基坑 " + p.Name, Tag + " " + p.Name, BuiltInCategory.OST_Site); n++; } catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { no.Add(p.Name); } } });
                return $"生成了 {n} 个坑面（以前生成的已换掉），可以 Ctrl+Z 撤销。" + (no.Count > 0 ? "没生成：" + string.Join("、", no.Take(4)) : "");
            }, rows => $"生成 {rows.Count} 个坑面");
            b.Show(Owner.Me);
        }
    }

    private static bool IsMine(Element e) => e is DirectShape { ApplicationId: "THL" } s && (s.ApplicationDataId ?? "").StartsWith(Tag, StringComparison.Ordinal);

    private static IEnumerable<Dug> Bodies(IEnumerable<Element> es, List<string> bad)
    {
        foreach (var e in es)
        {
            var so = K.Solids(e); if (so.Count == 0) { bad.Add(K.Label(e) + "没有实体"); continue; }
            var pts = so.SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(x => x.Tessellate()).ToList(); var hull = Geo.Hull(pts.Select(p => new P2(p.X, p.Y))); if (hull.Count < 3) { bad.Add(K.Label(e) + "轮廓太小"); continue; }
            yield return new Dug { Name = $"{(e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mk ? mk : e.Name)}（{e.Id.V()}）", Ids = new List<long> { e.Id.V() }, Hull = hull, Bottom = pts.Min(p => p.Z), Below = z => so.Sum(s => Below(s, z)) };
        }
    }

    private static IEnumerable<Dug> Loops(List<CurveElement> es, List<string> bad)
    {
        int n = 0; if (es.Count == 0) yield break; var ids = es.Select(e => e.Id.V()).ToList();
        foreach (var ch in K.Chains(es.Select(e => K.CurveOf(e)!)))
        {
            var pts = K.Points(ch); n++; if (pts.Count < 4 || pts[0].DistanceTo(pts[pts.Count - 1]) > K.Ft(5)) { bad.Add($"第 {n} 圈线没有闭合"); continue; }
            var poly = Geo.Clean(pts.Take(pts.Count - 1).Select(p => new P2(p.X, p.Y)).ToList()); if (Geo.Area(poly) < 0) poly.Reverse(); yield return new Dug { Name = $"坑 {n}", Ids = ids, Hull = poly, Lines = true };
        }
    }

    private static double Below(Solid s, double z) { var bb = s.GetBoundingBox(); double lo = bb.Transform.OfPoint(bb.Min).Z, hi = bb.Transform.OfPoint(bb.Max).Z; if (hi <= z) return s.Volume; if (lo >= z) return 0; try { return BooleanOperationsUtils.CutWithHalfSpace(s, Plane.CreateByNormalAndOrigin(XYZ.BasisZ.Negate(), new XYZ(0, 0, z)))?.Volume ?? 0; } catch (Autodesk.Revit.Exceptions.ApplicationException) { return s.Volume * (z - lo) / (hi - lo); } }
    private static IList<GeometryObject> Bowl(Pit p, double h)
    {
        var b = p.Base.ToList(); if (Geo.Area(b) < 0) b.Reverse(); var t = p.Slope > 0 ? Geo.Offset(b, h * p.Slope) : b; if (t.Count != b.Count) throw new KitException("放坡后轮廓变了"); var m = new MeshBuilder(); XYZ B(int i) => new XYZ(b[i % b.Count].X, b[i % b.Count].Y, p.Bottom); XYZ T(int i) => new XYZ(t[i % b.Count].X, t[i % b.Count].Y, p.Bottom + h); for (int i = 0; i < b.Count; i++) m.Quad(B(i), B(i + 1), T(i + 1), T(i)); m.Face(Enumerable.Range(0, b.Count).Select(i => B(b.Count - 1 - i)).ToArray()); m.Face(Enumerable.Range(0, b.Count).Select(T).ToArray()); return m.Build();
    }
}
