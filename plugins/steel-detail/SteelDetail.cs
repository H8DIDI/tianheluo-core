using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SteelDetail;

namespace KaifaTools.Commands;

/// <summary>工字钢梁柱上批量加加劲肋、端板（实体板件），出板件清单。</summary>
public class SteelDetailCommand : KitCommand
{
    protected override string Title => "加劲肋与端板"; private const string Tag = "THL板件";
    /// <summary>构件局部坐标：O 起点，X 横向，Y 截面高度方向，Z 沿长度；T0、T1 是实体两端。</summary>
    private sealed class Mem { public FamilyInstance E = null!; public XYZ O = XYZ.Zero, X = XYZ.BasisX, Y = XYZ.BasisY, Z = XYZ.BasisZ; public double T0, T1; public ISec S = null!; public XYZ P(P2 p, double t) => O + X * p.X + Y * p.Y + Z * t; }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "用在工字形、H 形的钢梁钢柱上。只做板件几何，不做节点验算。", "次梁搭接处加加劲肋", "按间距加加劲肋", "梁端加端板（可带螺栓孔）", "板件清单（导出 Excel）", "删除本插件生成的板件"); if (m < 0) return; var d = c.Doc;
        if (m == 4) { int n = 0; c.Tx(Title, () => n = K.DeleteMarked(d, Tag)); c.Done($"删了 {n} 块。"); return; } if (m == 3) { List(c); return; }
        var es = c.SelectedOrPick(e => e is FamilyInstance && e.Is(BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns), "工字形钢梁、钢柱"); var bad = new List<string>(); var ms = new List<Mem>(); foreach (var e in es) { try { ms.Add(Read((FamilyInstance)e)); } catch (KitException ex) { bad.Add($"{K.Label(e)}：{ex.Message}"); } } if (ms.Count == 0) throw new KitException("选中的构件都不能处理。\n" + string.Join("\n", bad.Take(5))); var mats = c.All<Material>().OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); if (mats.Count == 0) throw new KitException("项目里没有材质。"); int m0 = Math.Max(0, mats.FindIndex(x => x.Name.Contains("钢") && !x.Name.Contains("混凝土")));
        var a = new Ask(Title, $"{ms.Count} 根工字形构件。" + (bad.Count > 0 ? $"{bad.Count} 根不是工字形，跳过。" : ""), "steel-detail" + m).Num("t", "板厚 mm", m == 2 ? 16 : 10, 1, 200).Choice("mat", "材质", mats.Select(x => x.Name).ToList(), m0); if (m < 2) a.Num("gap", "离翼缘边退让 mm", 5, 0).Num("r", "内角切角 mm", 25, 0).Choice("side", "加在腹板哪侧", new[] { "两侧", "只加一侧", "只加另一侧" }).Bool("half", "做成半高（只到腹板中间）", false); if (m == 1) a.Num("sp", "间距 mm", 1500, 50).Num("e", "第一道离端头 mm", 300, 0); if (m == 2) a.Choice("end", "哪一端", new[] { "两端", "起点", "终点" }).Num("oh", "上下伸出 mm", 0, -500).Num("ow", "左右伸出 mm", 0, -500).Num("rows", "螺栓行数（两列，0 不开孔）", 3, 0, 30).Num("g", "两列间距 mm", 100, 10).Num("ed", "第一行离板边 mm", 50, 5).Num("dh", "孔径 mm", 22, 1); var q0 = ms[0].S; var q1 = new ISec { H = q0.H * K.Mm, B = q0.B * K.Mm, Tw = q0.Tw * K.Mm, Tf = q0.Tf * K.Mm }; double len0 = (ms[0].T1 - ms[0].T0) * K.Mm;
        a.Preview(x =>
        {
            double L = Math.Min(len0, m == 1 ? 6000 : Math.Max(q1.H, q1.B) * 3); if (m == 2) return SteelPreview.EndPlate(q1, L, x.N("t"), x.N("oh"), x.N("ow"), (int)x.N("rows"), x.N("g"), x.N("ed"), x.N("dh"), x.I("end")); var at = new List<double>(); if (m == 0) at.Add(L / 2); else for (double z = x.N("e"); z <= L - Math.Min(x.N("e"), 50); z += x.N("sp")) at.Add(z);
            return SteelPreview.Ribs(q1, L, x.N("t"), x.N("gap"), x.N("r"), x.I("side"), x.B("half"), at);
        }); if (!a.Show()) return;
        double t = K.Ft(a.N("t")); var mat = mats[a.I("mat")].Id; int n0 = 0, dup = 0; (int Ok, List<string> Fail) r = (0, bad); var joins = m == 0 ? c.Cat(BuiltInCategory.OST_StructuralFraming).Where(e => K.CurveOf(e) is Line).ToList() : new List<Element>(); var old = new HashSet<string>(c.All<DirectShape>().Where(s => s.ApplicationId == "THL" && (s.ApplicationDataId ?? "").StartsWith(Tag, StringComparison.Ordinal)).Select(s => s.ApplicationDataId));
        c.Tx(Title, () => r = c.Each(ms, x => K.Label(x.E), x =>
        {
            void Put(string kind, double at, List<P2> poly, List<P2> holes, double hr)
            {
                string id = $"{Tag}|{kind}|{x.E.UniqueId}|{at * K.Mm:0}|{Geo.Centroid(poly).X * K.Mm:0}"; if (!old.Add(id)) { dup++; return; } var ls = new List<CurveLoop> { K.Loop(poly.Select(p => x.P(p, at)).ToList()) }; foreach (var h in holes) { var cl = new CurveLoop(); var o = x.P(h, at); cl.Append(Arc.Create(o, hr, 0, Math.PI, x.X, x.Y)); cl.Append(Arc.Create(o, hr, Math.PI, Math.PI * 2, x.X, x.Y)); ls.Add(cl); }
                var s = GeometryCreationUtilities.CreateExtrusionGeometry(ls, x.Z, t, new SolidOptions(mat, ElementId.InvalidElementId)); double w = poly.Max(p => p.X) - poly.Min(p => p.X), hh = poly.Max(p => p.Y) - poly.Min(p => p.Y); var ds = K.Shape(d, new List<GeometryObject> { s }, kind, id); ds.Mark($"{kind} -{t * K.Mm:0.#}×{w * K.Mm:0}×{hh * K.Mm:0}" + (holes.Count > 0 ? $" {holes.Count}×φ{hr * 2 * K.Mm:0.#}" : "")); n0++;
            }
            if (m == 2) { double w = x.S.B + 2 * K.Ft(a.N("ow")), h = x.S.H + 2 * K.Ft(a.N("oh")); if (w <= 0 || h <= 0) throw new KitException("端板尺寸不对"); var q = new List<P2> { new P2(x.S.Xc - w / 2, x.S.Yc - h / 2), new P2(x.S.Xc + w / 2, x.S.Yc - h / 2), new P2(x.S.Xc + w / 2, x.S.Yc + h / 2), new P2(x.S.Xc - w / 2, x.S.Yc + h / 2) }; double hr = K.Ft(a.N("dh")) / 2; int rows = (int)a.N("rows"); double g = K.Ft(a.N("g")), ed = K.Ft(a.N("ed")); if (rows > 0 && (g / 2 + hr >= w / 2 || ed <= hr || rows > 1 && (h - 2 * ed) / (rows - 1) <= hr * 2)) throw new KitException("螺栓孔排不下"); var hs = SteelMath.Holes(x.S.Xc, x.S.Yc, h, g, rows, ed); if (a.I("end") != 2) Put("端板", x.T0 - t, q, hs, hr); if (a.I("end") != 1) Put("端板", x.T1, q, hs, hr); return; }
            var at2 = new List<double>(); if (m == 1) for (double z = x.T0 + K.Ft(a.N("e")); z <= x.T1 - K.Ft(Math.Min(a.N("e"), 50)); z += K.Ft(a.N("sp"))) at2.Add(z); else foreach (var j in joins) { if (j.Id == x.E.Id) continue; var l = (Line)K.CurveOf(j)!; if (Math.Abs(l.Direction.DotProduct(x.Z)) > 0.9) continue; foreach (var p in new[] { l.GetEndPoint(0), l.GetEndPoint(1) }) { XYZ v = p - x.O; double z = v.DotProduct(x.Z); if (z > x.T0 + K.Ft(20) && z < x.T1 - K.Ft(20) && Math.Abs(v.DotProduct(x.X) - x.S.Xc) < x.S.B / 2 + K.Ft(100) && Math.Abs(v.DotProduct(x.Y) - x.S.Yc) < x.S.H) at2.Add(z); } } at2 = at2.OrderBy(z => z).Aggregate(new List<double>(), (l, z) => { if (l.Count == 0 || z - l[l.Count - 1] > t * 2) l.Add(z); return l; }); if (at2.Count == 0) throw new KitException(m == 0 ? "没有找到搭在它上面的次梁" : "太短，放不下");
            foreach (double z in at2) foreach (bool right in new[] { true, false }) if (a.I("side") == 0 || a.I("side") == 1 == right) Put("加劲肋", z - t / 2, SteelMath.Rib(x.S, right, K.Ft(a.N("gap")), K.Ft(a.N("r")), a.B("half")), new List<P2>(), 0);
        })); c.Done($"在 {r.Ok} 根构件上加了 {n0} 块板。" + (dup > 0 ? $"\n{dup} 块原位置已经有了，没有重复加。" : "") + "\n板件是实体，构件改了不会跟着变；重做前先用「删除」清掉。", r.Fail.Concat(bad).Distinct().ToList());
    }

    /// <summary>从族的原始几何（没有被剪切过的）读截面，长度范围用实际实体。</summary>
    private static Mem Read(FamilyInstance f)
    {
        var tr = f.GetTransform(); XYZ z = f.Location is LocationCurve { Curve: Line l } ? l.Direction : f.Location is LocationCurve ? throw new KitException("弧形构件不处理") : tr.BasisZ; var so = new List<Solid>(); void Walk(GeometryElement? g) { if (g != null) foreach (var o in g) if (o is Solid s && s.Volume > 1e-6) so.Add(s); else if (o is GeometryInstance gi) Walk(gi.GetInstanceGeometry()); } Walk(f.GetOriginalGeometry(new Options { DetailLevel = ViewDetailLevel.Fine })); if (so.Count == 0) throw new KitException("没有几何");
        PlanarFace? End(Transform t) => so.SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(x => Math.Abs(t.OfVector(x.FaceNormal).DotProduct(z)) > 0.999).OrderByDescending(x => x.EdgeLoops.Size == 1 ? x.Area : 0).FirstOrDefault(); var tf = tr; var face = End(tf); if (face is null) { tf = Transform.Identity; face = End(tf); } if (face is null) throw new KitException("端头不是平的，读不出截面");      // 原始几何通常在族坐标里；个别族已经是项目坐标
        XYZ y = Math.Abs(tr.BasisZ.DotProduct(z)) < 0.5 ? tr.BasisZ : tr.BasisY; y = (y - z * y.DotProduct(z)).Normalize(); var m = new Mem { E = f, O = tr.Origin, Z = z, Y = y, X = y.CrossProduct(z).Normalize() }; var poly = face.GetEdgesAsCurveLoops().Select(l2 => l2.SelectMany(q => { var t = q.Tessellate(); return t.Take(t.Count - 1); }).Select(q => tf.OfPoint(q)).Select(p => new P2((p - m.O).DotProduct(m.X), (p - m.O).DotProduct(m.Y))).ToList()).OrderByDescending(p => Math.Abs(Geo.Area(p))).First();
        var sec = SteelMath.Read(poly); if (sec is null) { (m.X, m.Y) = (m.Y.Negate(), m.X); sec = SteelMath.Read(poly.Select(p => new P2(-p.Y, p.X)).ToList()); } m.S = sec ?? throw new KitException("截面不是工字形"); var pts = K.Solids(f).SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(e => e.Tessellate()).Select(p => (p - m.O).DotProduct(z)).ToList(); if (pts.Count == 0) throw new KitException("没有几何"); m.T0 = pts.Min(); m.T1 = pts.Max(); return m;
    }

    private void List(Ctx c)
    {
        var ds = c.All<DirectShape>().Where(s => s.ApplicationId == "THL" && (s.ApplicationDataId ?? "").StartsWith(Tag, StringComparison.Ordinal)).ToList(); if (ds.Count == 0) throw new KitException("还没有用本插件加过板件。"); var h = new[] { "板件（厚×宽×高）", "数量", "单重 kg", "总重 kg", "所在构件" }; var rows = ds.GroupBy(s => s.Comment()).OrderBy(g => g.Key, StringComparer.CurrentCulture).Select(g => { double kg = K.Solids(g.First()).Sum(s => s.Volume) * 0.028316846592 * 7850; return new object[] { g.Key, g.Count(), Math.Round(kg, 2), Math.Round(kg * g.Count(), 2), string.Join("、", g.Select(s => c.Doc.GetElement(s.ApplicationDataId.Split('|')[2])).Where(e => e != null).Select(e => e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } k ? k : e.Name).Distinct().Take(8)) }; }).ToList();
        Sheet.View(Title, $"{ds.Count} 块，共 {rows.Sum(r => (double)r[3]):0.0} kg（密度按 7850 kg/m³）。关闭后可导出 Excel。", h, rows); if (c.SaveFile("Excel|*.xlsx", "板件清单.xlsx") is { } f) { Xlsx.Write(f, ("板件", h, rows)); c.Say("已导出：\n" + f); }
    }
}
