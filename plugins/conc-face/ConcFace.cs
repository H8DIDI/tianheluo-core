using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.ConcFace;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>逐面算混凝土构件的外露面积（扣掉和别的构件贴着的部分），出模板量、抹灰量，也可以生成模板面板。</summary>
public class ConcFaceCommand : KitCommand
{
    protected override string Title => "模板与抹灰面积";
    private const string Tag = "THL模板面板"; private const double M2 = 0.09290304;
    private static readonly BuiltInCategory[] Cats = { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Columns };
    private Document _d = null!; private List<Level> _lv = null!;
    private readonly Dictionary<long, List<Solid>> _solid = new Dictionary<long, List<Solid>>(); private readonly Dictionary<long, bool> _conc = new Dictionary<long, bool>();
    private Dictionary<(int, int), List<(Element E, BoundingBoxXYZ B)>>? _grid; private const double Cell = 16;

    internal override void Run(Ctx c)
    {
        _d = c.Doc; _lv = c.Levels(); bool Ok(Element e) => e.Is(Cats) && !(e is Wall { WallType.Kind: WallKind.Curtain }) && e.get_BoundingBox(null) != null;
        var ids = c.Selected(Ok).Select(e => e.Id).ToList(); string scope = "选中的"; if (ids.Count == 0) { ids = Cats.SelectMany(b => c.Cat(b, true)).Where(Ok).Select(e => e.Id).ToList(); scope = "当前视图里的"; }
        for (bool again = true; again;)
        {
            again = false; var parts = new Dictionary<long, Piece>(); var use = ids;
            using var b = ConcBoard.Make(Title, scope, (conc, into) => Load(use, conc, into, parts), K.TextParams(use.Take(300).Select(i => _d.GetElement(i))));
            b.Open = r => c.Select(((List<long>)r.Tag!).Select(EidCompat.MakeEid));
            b.Pick("去图上框选", () => { ids = c.PickMany(Ok, "框选柱、梁、墙、板、基础，然后点选项栏的「完成」").Select(e => e.Id).ToList(); scope = "框选的"; again = true; });
            b.Button("删除面板", _ => { int n = 0; c.Tx("删除模板面板", () => n = K.DeleteMarked(_d, Tag)); return n > 0 ? $"删了 {n} 个面板。" : "模型里没有生成过的面板。"; });
            b.Button("生成面板", rows =>
            {
                int n = 0, bad = 0; var es = rows.SelectMany(r => (List<long>)r.Tag!).ToList();
                c.Tx("生成模板面板", () =>
                {
                    foreach (long id in es)
                    {
                        var e = _d.GetElement(EidCompat.MakeEid(id)); K.DeleteMarked(_d, $"{Tag} {id}（"); var ps = new List<Solid>();
                        foreach (var _ in Faces(e, b.I("nb") == 1, K.Ft(b.N("t")), new Piece(), b.I("use"), b.N("min"), ps)) { }
                        if (ps.Count == 0) continue; using var st = new SubTransaction(_d); st.Start();
                        try { K.Shape(_d, ps.Cast<GeometryObject>().ToList(), "模板面板", $"{Tag} {id}（{ConcBoard.Total(parts[id], b.I("use"), b.N("min")):0.00} m²）"); st.Commit(); n++; }
                        catch (Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); bad++; }
                    }
                });
                return $"给 {n} 个构件生成了面板，可以 Ctrl+Z 撤销。" + (bad > 0 ? $"{bad} 个生成不了。" : "");
            }, true);
            b.Main("面积写进参数", rows =>
            {
                string p = b.S("p"); if (p.Length == 0) throw new KitException("先在左边「面积写进参数」里选一个参数。"); int n = 0, no = 0;
                c.Tx(Title, () => { foreach (long id in rows.SelectMany(r => (List<long>)r.Tag!)) if (_d.GetElement(EidCompat.MakeEid(id)).LookupParameter(p) is { IsReadOnly: false, StorageType: StorageType.String } q && q.Set(ConcBoard.Total(parts[id], b.I("use"), b.N("min")).ToString("0.00"))) n++; else no++; });
                return $"写了 {n} 个构件，可以 Ctrl+Z 撤销。" + (no > 0 ? $"{no} 个没有这个参数或只读，没写。" : "");
            }, rows => $"面积写进 {rows.Sum(r => ((List<long>)r.Tag!).Count)} 个构件");
            b.Show(Owner.Me);
        }
    }

    private List<Solid> Sol(Element e) { if (!_solid.TryGetValue(e.Id.V(), out var s)) _solid[e.Id.V()] = s = K.Solids(e); return s; }

    private static IEnumerable<(int, int)> Cells(BoundingBoxXYZ b, double t) { for (int i = (int)Math.Floor((b.Min.X - t) / Cell); i <= (int)Math.Floor((b.Max.X + t) / Cell); i++) for (int j = (int)Math.Floor((b.Min.Y - t) / Cell); j <= (int)Math.Floor((b.Max.Y + t) / Cell); j++) yield return (i, j); }

    /// <summary>贴着或快贴着 e 的构件。整个项目只建一次平面网格，不用每个都互相比。</summary>
    private List<Element> Near(Element e, double t, bool conc)
    {
        if (_grid == null)
        {
            _grid = new Dictionary<(int, int), List<(Element, BoundingBoxXYZ)>>();
            foreach (var n in new FilteredElementCollector(_d).WherePasses(new ElementMulticategoryFilter(Cats)).WhereElementIsNotElementType()) if (!(n is Wall { WallType.Kind: WallKind.Curtain }) && n.get_BoundingBox(null) is { } b) foreach (var k in Cells(b, 0)) { if (!_grid.TryGetValue(k, out var l)) _grid[k] = l = new List<(Element, BoundingBoxXYZ)>(); l.Add((n, b)); }
        }
        var bb = e.get_BoundingBox(null); var seen = new HashSet<long> { e.Id.V() }; var r = new List<Element>();
        foreach (var k in Cells(bb, t)) if (_grid.TryGetValue(k, out var l)) foreach (var (n, b) in l) if (b.Min.X < bb.Max.X + t && b.Max.X > bb.Min.X - t && b.Min.Y < bb.Max.Y + t && b.Max.Y > bb.Min.Y - t && b.Min.Z < bb.Max.Z + t && b.Max.Z > bb.Min.Z - t && seen.Add(n.Id.V()) && (!conc || IsConc(n))) r.Add(n);
        return r;
    }

    private IEnumerable<string> Load(List<ElementId> ids, bool conc, List<Piece> into, Dictionary<long, Piece> parts)
    {
        int i = 0;
        foreach (var id in ids)
        {
            var e = _d.GetElement(id); i++; if (e == null) continue; double z = e.get_BoundingBox(null).Min.Z; var l = _d.GetElement(e.LevelId) as Level ?? _lv.LastOrDefault(x => x.ProjectElevation <= z + 0.1) ?? _lv.FirstOrDefault();
            var p = new Piece { Id = id.V(), Level = l?.Name ?? "", LevelNo = _lv.FindIndex(x => x.Id == l?.Id), Cat = e.Category.Name, Type = e.Name, Mark = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "" };
            foreach (var _ in Faces(e, conc, K.Ft(5), p, 3, 0, null)) yield return $"正在算第 {i} / {ids.Count} 个：{p.Type}";
            into.Add(p); parts[p.Id] = p; yield return $"正在算第 {i} / {ids.Count} 个：{p.Type}";
        }
    }

    /// <summary>逐面往外推一层薄片，减去相邻构件，剩下紧贴原面的部分就是外露面积。panels 给了就把薄片留下。</summary>
    private IEnumerable<int> Faces(Element e, bool conc, double t, Piece into, int use, double min, List<Solid>? panels)
    {
        var near = Near(e, t, conc);
        foreach (var f in Sol(e).SelectMany(s => s.Faces.Cast<Face>()))
        {
            if (f is not PlanarFace pf) { into.Faces.Add(new FaceArea { Kind = 2, Gross = f.Area * M2, Net = f.Area * M2, Curved = true }); continue; }       // 曲面不扣减，直接计入侧面
            int kind = pf.FaceNormal.Z > 0.7 ? 0 : pf.FaceNormal.Z < -0.7 ? 1 : 2; if (!ConcBoard.Uses(use, kind)) continue;
            double net = f.Area; bool bad = false; Solid? left = null;
            try
            {
                left = GeometryCreationUtilities.CreateExtrusionGeometry(pf.GetEdgesAsCurveLoops(), pf.FaceNormal, t);
                foreach (var n in near.SelectMany(Sol)) { left = BooleanOperationsUtils.ExecuteBooleanOperation(left, n, BooleanOperationsType.Difference); if (left.Volume < 1e-9) break; }
                // 离开一点点的不算贴着
                net = left.Volume < 1e-9 ? 0 : left.Faces.Cast<Face>().OfType<PlanarFace>().Where(q => q.FaceNormal.DotProduct(pf.FaceNormal) < -0.9999 && Math.Abs((q.Origin - pf.Origin).DotProduct(pf.FaceNormal)) < K.Ft(0.5)).Sum(q => q.Area); net = Math.Min(net, f.Area);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { bad = true; left = null; net = f.Area; }
            into.Faces.Add(new FaceArea { Kind = kind, Gross = f.Area * M2, Net = net * M2, Bad = bad });
            if (panels != null && left != null && left.Volume > 1e-9 && net * M2 >= min) panels.Add(left);
            yield return 0;
        }
    }

    private bool IsConc(Element e)
    {
        if (!_conc.TryGetValue(e.Id.V(), out bool v)) _conc[e.Id.V()] = v = e.GetMaterialIds(false).Select(i => _d.GetElement(i)?.Name ?? "").Any(n => n.Contains("混凝土") || n.Contains("砼") || n.IndexOf("concrete", StringComparison.OrdinalIgnoreCase) >= 0) || e is FamilyInstance { StructuralMaterialType: StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete };
        return v;
    }
}
