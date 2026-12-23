using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PitEarth;

namespace KaifaTools.Commands;

/// <summary>按基础、集水井或闭合线算基坑挖方、回填，可生成坑面示意。</summary>
public class PitEarthCommand : KitCommand
{
    protected override string Title => "基坑土方量"; private const string Tag = "THL基坑"; private const double M3 = 0.028316846592, M2 = 0.09290304, Mt = 0.3048;

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "挖方按网格逐点算，几个坑重叠的部分只算一次。", "按选中的基础、底板、集水井算", "按选中的闭合线（坑底轮廓）算", "删除生成过的坑面示意"); if (m < 0) return; var d = c.Doc; if (m == 2) { int k = 0; c.Tx(Title, () => k = K.DeleteMarked(d, Tag)); c.Done($"删了 {k} 个。"); return; }
        var es = m == 0 ? c.SelectedOrPick(e => e.Is(BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Floors, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_Walls, BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_PlumbingFixtures), "基础、底板、井") : c.SelectedOrPick(e => e is CurveElement, "首尾相接的闭合线"); var topo = Ground.All(c);
        var a = new Ask(Title, $"{es.Count} 个{(m == 0 ? "构件" : "线段")}。标高按项目标高（m）。" + (topo.Count > 0 ? "" : "项目里没有地形，自然地面按下面填的标高算。"), "pit-earth" + m).Choice("g", "自然地面", topo.Count > 0 ? new[] { "用模型里的地形", "用下面的标高" } : new[] { "用下面的标高" }).Num("gz", "自然地面标高 m", 0); if (m == 1) a.Num("bz", "坑底标高 m", -3); else a.Num("pad", "底下再挖深 mm（垫层等）", 100, 0); a.Num("w", "工作面宽 mm", m == 0 ? 300 : 0, 0).Num("s", "放坡系数（1:k 里的 k，0 为直壁）", 0.33, 0, 5).Num("cell", "计算网格 mm", 250, 20).Num("ks", "可松性系数（外运虚方 = 挖方 × 系数）", 1.2, 1, 2).Bool("show", "生成坑面示意（实体）", false).Preview(x => PitPreview.Make(m == 1 ? (x.N("gz") - x.N("bz")) * 1000 : 2000 + x.N("pad"), x.N("w"), x.N("s"), x.N("ks"), m == 0)); if (!a.Show()) return;
        double wk = K.Ft(a.N("w")), sl = a.N("s"); bool useTopo = topo.Count > 0 && a.I("g") == 0; double gz = a.N("gz") / Mt; var tin = useTopo ? new Tin(topo) : null; Func<P2, double?> gnd = tin is null ? _ => gz : tin.Z; var pits = new List<Pit>(); var bad = new List<string>(); var solids = new List<(Pit P, List<Solid> S)>();
        if (m == 0) foreach (var e in es)
        {
            var so = K.Solids(e); if (so.Count == 0) { bad.Add(K.Label(e) + "：没有实体"); continue; } var pts = so.SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(x => x.Tessellate()).ToList(); double bot = pts.Min(p => p.Z); var hull = Geo.Hull(pts.Select(p => new P2(p.X, p.Y))); if (hull.Count < 3) { bad.Add(K.Label(e) + "：轮廓太小"); continue; }
            var pit = new Pit { Name = $"{(e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mk ? mk : e.Name)}（{e.Id.V()}）", Base = wk > 0 ? Grow(hull, wk) : hull, Bottom = bot - K.Ft(a.N("pad")), Slope = sl }; pits.Add(pit); solids.Add((pit, so));
        }
        else { int n = 0; foreach (var ch in K.Chains(es.Select(e => K.CurveOf(e)!))) { var pts = K.Points(ch); n++; if (pts.Count < 4 || pts[0].DistanceTo(pts[pts.Count - 1]) > K.Ft(5)) { bad.Add($"第 {n} 圈线没有闭合"); continue; } var poly = Geo.Clean(pts.Take(pts.Count - 1).Select(p => new P2(p.X, p.Y)).ToList()); if (Geo.Area(poly) < 0) poly.Reverse(); pits.Add(new Pit { Name = $"坑 {n}", Base = wk > 0 ? Geo.Offset(poly, wk) : poly, Bottom = a.N("bz") / Mt, Slope = sl }); } }
        if (pits.Count == 0) throw new KitException("没有能算的基坑。\n" + string.Join("\n", bad.Take(5))); double top = tin is null ? gz : topo.Max(t => Math.Max(t.Za, Math.Max(t.Zb, t.Zc))), reach = Math.Max(0, top - pits.Min(p => p.Bottom)); if (reach <= 0) throw new KitException("坑底都在自然地面以上，没有挖方。"); double cell = K.Ft(a.N("cell")), area = pits.Sum(p => (p.Base.Max(q => q.X) - p.Base.Min(q => q.X) + 2 * reach * sl) * (p.Base.Max(q => q.Y) - p.Base.Min(q => q.Y) + 2 * reach * sl)); if (area / (cell * cell) > 1.5e6) { cell = Math.Sqrt(area / 1.5e6); bad.Add($"范围大，网格自动放大到 {cell * K.Mm:0} mm"); }
        int miss = PitMath.Dig(pits, gnd, cell, reach); foreach (var (p, so) in solids) { double z = tin is null ? gz : p.AvgZ; foreach (var s in so) p.Fill += Below(s, z); }
        double body = solids.Sum(s => s.P.Fill), dig = pits.Sum(p => p.Vol) * M3; var rows = pits.Select(p => new object[] { p.Name, Math.Round(Math.Abs(Geo.Area(p.Base)) * M2, 2), Math.Round(p.Area * M2, 2), Math.Round(p.Bottom * Mt, 3), Math.Round(p.AvgZ * Mt, 3), Math.Round(p.MaxDepth * Mt, 2), Math.Round(p.Vol * M3, 2), Math.Round(p.Fill * M3, 2) }).ToList();
        if (a.B("show")) c.Tx(Title, () => { foreach (var p in pits.Where(p => p.Vol > 0)) { double h = p.AvgZ - p.Bottom; if (h < K.Ft(20)) continue; try { K.Shape(d, Bowl(p, h), "基坑 " + p.Name, Tag + " " + p.Name, BuiltInCategory.OST_Site); } catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { bad.Add(p.Name + "：坑面没有生成"); } } });
        var head = new[] { "基坑", "坑底面积 m²", "开挖上口面积 m²", "坑底标高 m", "平均地面标高 m", "最大挖深 m", "挖方 m³", "地下结构体积 m³" }; string note = $"挖方 {dig:0.0} m³，外运虚方约 {dig * a.N("ks"):0.0} m³。" + (m == 0 ? $"地面以下结构 {body * M3:0.0} m³，回填约 {Math.Max(0, dig - body * M3):0.0} m³（没有扣垫层）。" : "") + (miss > 0 ? "有一部分坑在地形范围以外，没有算进去。" : "") + (bad.Count > 0 ? "\n" + string.Join("；", bad.Take(4)) : ""); Sheet.View(Title, note + "\n关闭后可以导出 Excel。", head, rows); if (c.SaveFile("Excel|*.xlsx", "基坑土方量.xlsx") is { } f) { Xlsx.Write(f, ("基坑", head, rows.Concat(new[] { new object[] { "合计", "", "", "", "", "", Math.Round(dig, 2), Math.Round(body * M3, 2) } })), ("说明", new[] { "项目", "值" }, new List<object[]> { new object[] { "工作面 mm", a.N("w") }, new object[] { "放坡系数", sl }, new object[] { "网格 mm", Math.Round(cell * K.Mm) }, new object[] { "可松性系数", a.N("ks") }, new object[] { "外运虚方 m³", Math.Round(dig * a.N("ks"), 2) }, new object[] { "回填 m³", Math.Round(Math.Max(0, dig - body * M3), 2) } })); c.Say("已导出：\n" + f); }
    }

    /// <summary>外扩轮廓；圆形等点很多的先抽稀，免得偏移后自相交。</summary>
    private static List<P2> Grow(List<P2> p, double w) { var q = new List<P2>(); foreach (var v in p) if (q.Count == 0 || (v - q[q.Count - 1]).Len > w * 0.05) q.Add(v); return Geo.Offset(q.Count >= 3 ? q : p, w); }
    private static double Below(Solid s, double z) { var bb = s.GetBoundingBox(); double lo = bb.Transform.OfPoint(bb.Min).Z, hi = bb.Transform.OfPoint(bb.Max).Z; if (hi <= z) return s.Volume; if (lo >= z) return 0; try { return BooleanOperationsUtils.CutWithHalfSpace(s, Plane.CreateByNormalAndOrigin(XYZ.BasisZ.Negate(), new XYZ(0, 0, z)))?.Volume ?? 0; } catch (Autodesk.Revit.Exceptions.ApplicationException) { return s.Volume * (z - lo) / (hi - lo); } }
    private static IList<GeometryObject> Bowl(Pit p, double h)
    {
        var b = p.Base.ToList(); if (Geo.Area(b) < 0) b.Reverse(); var t = p.Slope > 0 ? Geo.Offset(b, h * p.Slope) : b; if (t.Count != b.Count) throw new KitException("放坡后轮廓变了"); var m = new MeshBuilder(); XYZ B(int i) => new XYZ(b[i % b.Count].X, b[i % b.Count].Y, p.Bottom); XYZ T(int i) => new XYZ(t[i % b.Count].X, t[i % b.Count].Y, p.Bottom + h); for (int i = 0; i < b.Count; i++) m.Quad(B(i), B(i + 1), T(i + 1), T(i)); m.Face(Enumerable.Range(0, b.Count).Select(i => B(b.Count - 1 - i)).ToArray()); m.Face(Enumerable.Range(0, b.Count).Select(T).ToArray()); return m.Build();
    }
}
