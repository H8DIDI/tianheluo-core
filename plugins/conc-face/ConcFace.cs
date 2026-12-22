using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>逐面算混凝土构件的外露面积（扣掉和别的构件贴着的部分），出模板量、抹灰量，也可以生成模板面板。</summary>
public class ConcFaceCommand : KitCommand
{
    protected override string Title => "模板与抹灰面积";
    private Ctx _c = null!; private Document _d = null!;
    private static readonly BuiltInCategory[] Cats = { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_Columns };
    private sealed class Res { public Element E = null!; public double Side, Bottom, Top, Deduct; public List<Solid> Panels = new List<Solid>(); public int Curved, Bad; }

    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc; var es = c.SelectedOrPick(e => e.Is(Cats) && !(e is Wall w && w.WallType.Kind == WallKind.Curtain), "柱、梁、墙、板、基础"); var lv = c.Levels();
        var a = new Ask(Title, $"{es.Count} 个构件。逐个面计算，和相邻构件贴着的部分扣掉。相邻构件取整个项目里的柱、梁、墙、板、基础，不限于选中的。", "conc-face").Choice("use", "算什么", new[] { "模板：侧面 + 底面", "抹灰、涂料：侧面 + 底面", "只算侧面", "侧面 + 底面 + 顶面" })
            .Choice("nb", "扣哪些相邻构件", new[] { "全部", "只扣混凝土构件（按材质名含「混凝土 / 砼 / Concrete」判断）" }).Num("min", "小于这个面积的面不算 m²", 0.005, 0).Bool("panel", "生成模板面板（常规模型，方便查看）", false).Num("t", "面板厚 mm", 15, 1, 100).Combo("p", "面积写进参数（可留空）", K.TextParams(es), "", false).Num("k", "损耗系数（汇总用）", 1, 1); if (!a.Show()) return;
        bool conc = a.I("nb") == 1; var nbr = Cats.SelectMany(b => c.Cat(b)).Where(e => e.get_BoundingBox(null) != null && !(e is Wall { WallType.Kind: WallKind.Curtain }) && (!conc || IsConc(e))).ToList(); var cache = new Dictionary<ElementId, List<Solid>>(); List<Solid> Sol(Element e) { if (!cache.TryGetValue(e.Id, out var s)) cache[e.Id] = s = K.Solids(e); return s; }
        double t = K.Ft(a.B("panel") ? a.N("t") : 5), min = a.N("min") / 0.09290304; int use = a.I("use"); var res = new List<Res>();
        foreach (var e in es)
        {
            var bb = e.get_BoundingBox(null); var near = nbr.Where(n => n.Id != e.Id && n.get_BoundingBox(null) is { } b && b.Min.X < bb.Max.X + t && b.Max.X > bb.Min.X - t && b.Min.Y < bb.Max.Y + t && b.Max.Y > bb.Min.Y - t && b.Min.Z < bb.Max.Z + t && b.Max.Z > bb.Min.Z - t).ToList(); var r = new Res { E = e };
            foreach (var f in Sol(e).SelectMany(s => s.Faces.Cast<Face>()))
            {
                if (f is not PlanarFace pf) { if (f.Area < min) continue; r.Side += f.Area; r.Curved++; continue; }       // 曲面不扣减，直接计入侧面
                int kind = pf.FaceNormal.Z > 0.7 ? 0 : pf.FaceNormal.Z < -0.7 ? 1 : 2; if (kind == 0 && use != 3 || kind == 1 && use == 2) continue;
                double net = f.Area; Solid? left = null;
                try
                {
                    left = GeometryCreationUtilities.CreateExtrusionGeometry(pf.GetEdgesAsCurveLoops(), pf.FaceNormal, t);
                    foreach (var n in near.SelectMany(Sol)) { left = BooleanOperationsUtils.ExecuteBooleanOperation(left, n, BooleanOperationsType.Difference); if (left.Volume < 1e-9) break; }
                    // 剩下的薄片里，紧贴原来那个面的部分才是外露面；离开一点点的不算贴着
                    net = left.Volume < 1e-9 ? 0 : left.Faces.Cast<Face>().OfType<PlanarFace>().Where(q => q.FaceNormal.DotProduct(pf.FaceNormal) < -0.9999 && Math.Abs((q.Origin - pf.Origin).DotProduct(pf.FaceNormal)) < K.Ft(0.5)).Sum(q => q.Area); net = Math.Min(net, f.Area);
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { r.Bad++; left = null; }
                r.Deduct += f.Area - net; if (net < min) continue; if (kind == 0) r.Top += net; else if (kind == 1) r.Bottom += net; else r.Side += net; if (a.B("panel") && left != null && left.Volume > 1e-9) r.Panels.Add(left);
            }
            res.Add(r);
        }
        const double M2 = 0.09290304; double Sum(Res r) => (r.Side + r.Bottom + r.Top) * M2; string mark = "THL模板面板";
        if (a.B("panel") || a.S("p") != "") _c.Tx(Title, () =>
        {
            foreach (var r in res)
            {
                if (a.S("p") != "" && r.E.LookupParameter(a.S("p")) is { IsReadOnly: false, StorageType: StorageType.String } q) q.Set(Sum(r).ToString("0.00"));
                if (!a.B("panel")) continue; K.DeleteMarked(_d, $"{mark} {r.E.Id.V()}（"); if (r.Panels.Count > 0) { using var st = new SubTransaction(_d); st.Start(); try { K.Shape(_d, r.Panels.Cast<GeometryObject>().ToList(), "模板面板", $"{mark} {r.E.Id.V()}（{Sum(r):0.00} m²）"); st.Commit(); } catch (Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); r.Bad++; } }
            }
        });
        string Lv(Element e) => (_d.GetElement(e.LevelId) as Level ?? lv.LastOrDefault(l => l.ProjectElevation <= e.get_BoundingBox(null).Min.Z + 0.1) ?? lv.First()).Name;
        string note = (res.Sum(r => r.Curved) > 0 ? $"有 {res.Sum(r => r.Curved)} 个曲面按全面积计入，没有扣贴着的部分。" : "") + (res.Sum(r => r.Bad) > 0 ? $"有 {res.Sum(r => r.Bad)} 个面算扣减时失败，按全面积计入。" : "");
        var sum = res.GroupBy(r => (L: Lv(r.E), C: r.E.Category.Name, T: r.E.Name)).OrderBy(g => lv.FindIndex(l => l.Name == g.Key.L)).ThenBy(g => g.Key.C).ToList(); string tail = a.N("k") > 1 ? $"，乘损耗 {a.N("k")} 后 {res.Sum(Sum) * a.N("k"):0.00} m²" : "";
        var rows = sum.Select(g => new object[] { g.Key.L, g.Key.C, g.Key.T, g.Count(), g.Sum(r => r.Side) * M2, g.Sum(r => r.Bottom) * M2, g.Sum(r => r.Top) * M2, g.Sum(r => r.Deduct) * M2, g.Sum(Sum) }).ToList();
        Sheet.View(Title, $"合计 {res.Sum(Sum):0.00} m²{tail}。{note}可导出 Excel；双击一行选中这组构件。", new[] { "楼层", "类别", "类型", "个数", "侧面 m²", "底面 m²", "顶面 m²", "已扣贴合 m²", "合计 m²" }, rows, i => _c.Select(sum[i].Select(r => r.E.Id)));
    }

    private bool IsConc(Element e) => e.GetMaterialIds(false).Select(i => _d.GetElement(i)?.Name ?? "").Any(n => n.Contains("混凝土") || n.Contains("砼") || n.IndexOf("concrete", StringComparison.OrdinalIgnoreCase) >= 0) || e is FamilyInstance { StructuralMaterialType: StructuralMaterialType.Concrete or StructuralMaterialType.PrecastConcrete };
}
