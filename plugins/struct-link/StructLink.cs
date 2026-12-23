using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.StructLink;

namespace KaifaTools.Commands;

/// <summary>梁柱墙板写成 ETABS、SAP2000、STAAD、MIDAS 的文本模型，也能把这些文件里的杆件读回来建梁柱。</summary>
public class StructLinkCommand : KitCommand
{
    protected override string Title => "结构计算模型互导";

    internal override void Run(Ctx c) { int m = Menu.Show(Title, "只传几何、截面和材料，不传荷载和配筋。导出后要在计算软件里核对连接、偏心和支座。", "导出：Revit 梁柱墙板 → ETABS / SAP2000 / STAAD / MIDAS", "导入：计算模型的杆件 → Revit 梁柱"); if (m == 0) Out(c); else if (m == 1) In(c); }
    private static V3 P(XYZ p) => new V3(p.X * K.Mm, p.Y * K.Mm, p.Z * K.Mm);

    private void Out(Ctx c)
    {
        var d = c.Doc; bool Ok(Element e) => e.Is(BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns) && e is FamilyInstance || e is Wall || e is Floor; var es = c.Selected(Ok); if (es.Count == 0) es = new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors }.SelectMany(b => c.Cat(b)).Where(Ok).ToList(); if (es.Count == 0) throw new KitException("没有结构梁、柱、墙、板。"); var a = new Ask(Title, $"{es.Count(e => e.Is(BuiltInCategory.OST_StructuralFraming))} 根梁和支撑，{es.Count(e => e.Is(BuiltInCategory.OST_StructuralColumns))} 根柱，{es.Count(e => e is Wall)} 面墙，{es.Count(e => e is Floor)} 块板。计算结果需要专业复核。", "struct-link-out").Checks("f", "格式", StructIO.Formats.Select(f => f.Name).ToList(), false, 4).Bool("wall", "导出结构墙", true).Bool("slab", "导出楼板（四边形以上的板只进 ETABS、SAP2000）", false).Num("tol", "节点合并距离 mm", 50, 1, 500).Num("snap", "梁端对到柱中心、主梁的最大距离 mm", 400, 0, 2000, "Revit 里梁端常停在柱边，这里拉到轴线上").Text("mat", "没写材质时按", "C30").Bool("fix", "最底下的柱脚设为固接", true); if (!a.Show()) return; var fs = a.L("f").Select(i => StructIO.Formats[i]).ToList(); if (fs.Count == 0) throw new KitException("至少勾一种格式。"); var fn = c.SaveFile("按勾选的格式自动加后缀|*.*", d.Title); if (fn is null) return;
        var m = new StModel { Tol = a.N("tol") }; var bad = new List<string>(); string Mt(Element e) { var id = e.get_Parameter(BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId(); var s = (id is null ? null : d.GetElement(id) as Material)?.Name ?? ""; var q = System.Text.RegularExpressions.Regex.Match(s + " " + e.Name, @"C\d{2}|Q\d{3}[A-Z]?", System.Text.RegularExpressions.RegexOptions.IgnoreCase); return q.Success ? q.Value.ToUpperInvariant() : a.S("mat"); }
        foreach (var e in es) try
            {
                if (e is FamilyInstance fi)
                {
                    bool col = e.Is(BuiltInCategory.OST_StructuralColumns); XYZ p, q; if (col && e.Location is LocationPoint lp) { var bb = e.get_BoundingBox(null); double Lv(BuiltInParameter l, BuiltInParameter o, double def) => d.GetElement(e.get_Parameter(l)?.AsElementId() ?? ElementId.InvalidElementId) is Level x ? x.ProjectElevation + e.Num(o) : def; p = lp.Point.At(Lv(BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, bb.Min.Z)); q = lp.Point.At(Lv(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, bb.Max.Z)); } else if (e.Location is LocationCurve lc) { if (lc.Curve is not Line) { bad.Add($"{K.Label(e)}：弧形构件按直线算"); } p = lc.Curve.GetEndPoint(0); q = lc.Curve.GetEndPoint(1); } else throw new KitException("没有定位线");
                    var s = Sec(fi, Mt(e)); if (!m.Secs.ContainsKey(s.Name)) m.Secs[s.Name] = s; bool br = !col && (fi.StructuralType == StructuralType.Brace || Math.Abs((q - p).Normalize().Z) > 0.2); m.Nodes.Add(P(p)); m.Nodes.Add(P(q)); m.Frames.Add(new StModel.Frame { I = m.Nodes.Count - 2, J = m.Nodes.Count - 1, Sec = s.Name, Kind = col ? "柱" : br ? "支撑" : "梁", Id = e.Id.V().ToString() });
                }
            }
            catch (Exception ex) when (ex is KitException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add($"{K.Label(e)}：{ex.Message}"); }
        if (m.Frames.Count == 0) throw new KitException("没有能导出的梁柱。\n" + string.Join("\n", bad.Take(5))); m.Connect(a.N("snap")); m.Levels = c.Levels().Select(l => (l.Name, l.ProjectElevation * K.Mm)).ToList();
        foreach (var e in es) try
            {
                if (e is Wall w && a.B("wall") && w.get_Parameter(BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)?.AsInteger() == 1) { if (((LocationCurve)w.Location).Curve is not Line ln) { bad.Add($"{K.Label(e)}：弧墙没有导出"); continue; } var bb = w.get_BoundingBox(null); XYZ p = ln.GetEndPoint(0), q = ln.GetEndPoint(1); m.Areas.Add(new StModel.Area { Wall = true, T = Math.Round(w.Width * K.Mm), Mat = Mt(e), N = new[] { p.At(bb.Min.Z), q.At(bb.Min.Z), q.At(bb.Max.Z), p.At(bb.Max.Z) }.Select(x => m.Node(P(x))).ToList() }); }
                else if (e is Floor f && a.B("slab") && f.get_Parameter(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)?.AsInteger() == 1) { var face = K.Solids(f).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(x => x.FaceNormal.Z > 0.99).OrderByDescending(x => x.Area).FirstOrDefault() ?? throw new KitException("不是平板"); var lp = Geo.Clean(face.GetEdgesAsCurveLoops().OrderByDescending(x => x.GetExactLength()).First().SelectMany(x => x.Tessellate().Skip(1)).Select(x => new P2(x.X * K.Mm, x.Y * K.Mm)).ToList(), 5); var nn = lp.Select(x => m.Node(new V3(x.X, x.Y, face.Origin.Z * K.Mm))).Distinct().ToList(); if (nn.Count > 2) m.Areas.Add(new StModel.Area { T = Math.Round(f.Num(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM) * K.Mm), Mat = Mt(e), N = nn }); }
            }
            catch (Exception ex) when (ex is KitException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add($"{K.Label(e)}：{ex.Message}"); }
        if (a.B("fix")) { double z = m.Nodes.Min(n => n.Z); foreach (var f in m.Frames.Where(f => f.Kind == "柱")) foreach (int i in new[] { f.I, f.J }) if (m.Nodes[i].Z < z + 500) m.Fixed.Add(i); foreach (int i in m.Areas.Where(x => x.Wall).SelectMany(x => x.N)) if (m.Nodes[i].Z < z + 500) m.Fixed.Add(i); }
        string dir = Path.GetDirectoryName(fn)!, stem = Path.GetFileNameWithoutExtension(fn); foreach (var f in fs) File.WriteAllText(Path.Combine(dir, stem + "." + f.Ext), StructIO.Write(m, f.Ext), new UTF8Encoding(false)); int poly = m.Areas.Count(x => x.N.Count > 4); if (poly > 0 && fs.Any(f => f.Ext is "std" or "mgt")) bad.Add($"{poly} 块多边形楼板没有写进 STAAD、MIDAS"); int loose = m.Loose();
        c.Done($"导出了 {string.Join("、", fs.Select(f => stem + "." + f.Ext))}，在 {dir}。\n{m.Nodes.Count} 个节点，{m.Frames.Count} 段杆件，{m.Areas.Count} 块墙板，{m.Secs.Count} 种截面。" + (loose > 0 ? $"\n有 {loose} 个杆端没有和别的杆件相连（悬挑也算），请在计算软件里检查。" : "") + "\n没有荷载、没有偏心和刚域，计算模型需要专业复核。", bad);
    }

    private static StModel.Sec Sec(FamilyInstance f, string mat)
    {
        var t = f.Symbol; double? L(params string[] n) => K.LenMm(t, n) ?? K.LenMm(f, n); double? h = L("h", "H", "高度", "Height", "d", "D", "截面高度", "梁高"), b = L("b", "B", "宽度", "Width", "bf", "截面宽度", "梁宽"), tw = L("tw", "s", "腹板厚度", "Web Thickness"), tf = L("tf", "t", "翼缘厚度", "翼缘板厚度", "Flange Thickness"), dia = L("直径", "Diameter", "外径", "圆柱直径"); string nm = f.Symbol.FamilyName + " " + t.Name; double[] N() => System.Text.RegularExpressions.Regex.Matches(t.Name, @"\d+(\.\d+)?").Cast<System.Text.RegularExpressions.Match>().Select(x => double.Parse(x.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray(); var num = N(); var s = new StModel.Sec { Mat = mat }; bool steel = !StructIO.Mat(mat).Con || System.Text.RegularExpressions.Regex.IsMatch(nm, "钢|型钢|HW|HN|HM|工字|Steel");
        if (dia != null || nm.Contains("圆")) { s.Shape = 'O'; s.H = dia ?? num.DefaultIfEmpty(0).First(); if (steel && num.Length > 1) s.Tw = num[num.Length - 1]; } else if (steel && System.Text.RegularExpressions.Regex.IsMatch(nm, "箱|方管|矩形管|Tube|Box")) { s.Shape = 'B'; if (num.Length >= 3) { s.H = num[0]; s.B = num[1]; s.Tw = s.Tf = num[2]; } else { s.H = h ?? 0; s.B = b ?? s.H; s.Tw = s.Tf = tw ?? tf ?? 0; } } else if (steel && tw != null && tf != null && h != null && b != null || steel && num.Length >= 4) { s.Shape = 'I'; bool p = num.Length >= 4; s.H = p ? num[0] : h!.Value; s.B = p ? num[1] : b!.Value; s.Tw = p ? num[2] : tw!.Value; s.Tf = p ? num[3] : tf!.Value; } else { s.H = h ?? 0; s.B = b ?? 0; if ((s.H <= 0 || s.B <= 0) && num.Length >= 2) { s.B = num[0]; s.H = num[1]; } } if (s.H <= 0 || s.Shape != 'O' && s.B <= 0) throw new KitException("读不出截面尺寸"); s.Name = (s.Shape switch { 'O' => $"D{s.H:0.#}", 'I' => $"H{s.H:0.#}X{s.B:0.#}X{s.Tw:0.#}X{s.Tf:0.#}", 'B' => $"BOX{s.H:0.#}X{s.B:0.#}X{s.Tw:0.#}", _ => $"B{s.B:0.#}X{s.H:0.#}" }) + "_" + mat; return s;
    }

    private void In(Ctx c)
    {
        var d = c.Doc; var f = c.OpenFile("计算模型|*.e2k;*.s2k;*.std;*.mgt|$ET 文本|*.$et", "选文件"); string ext = Path.GetExtension(f).TrimStart('.', '$').ToLowerInvariant(); if (ext == "et") ext = "e2k"; var m = StructIO.Read(Csv.Decode(File.ReadAllBytes(f)), ext); var bs = c.Symbols(BuiltInCategory.OST_StructuralFraming); var cs = c.Symbols(BuiltInCategory.OST_StructuralColumns); if (bs.Count == 0 && cs.Count == 0) throw new KitException("项目里没有结构梁、柱族，先载入。"); var a = new Ask(Title, $"读到 {m.Frames.Count} 段杆件，{m.Frames.Select(x => x.Sec).Distinct().Count()} 种截面。截面名和项目里的类型名一样的直接用那个类型，对不上的用下面选的。", "struct-link-in"); if (bs.Count > 0) a.Choice("b", "梁、支撑默认类型", bs.Select(K.TypeName).ToArray()); if (cs.Count > 0) a.Choice("c", "柱默认类型", cs.Select(K.TypeName).ToArray()); a.Choice("o", "位置", new[] { "计算模型的原点对项目内部原点", "点一个位置放计算模型的原点" }); if (!a.Show()) return; var o = a.I("o") == 1 ? c.PickPoint("点计算模型原点的位置").Flat() : XYZ.Zero; string Norm(string s) => System.Text.RegularExpressions.Regex.Replace(s.ToUpperInvariant().Replace('×', 'X').Replace('*', 'X'), @"[\s_]|[CQ]\d{2,3}[A-Z]?$", ""); int hit = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(m.Frames, x => $"杆件 {x.Id}", x => { bool col = x.Kind == "柱"; var list = col ? cs : bs; if (list.Count == 0) throw new KitException(col ? "没有柱族" : "没有梁族"); var s = x.Sec.Length == 0 ? null : list.FirstOrDefault(t => Norm(t.Name) == Norm(x.Sec)); if (s != null) hit++; s ??= list[a.I(col ? "c" : "b")]; K.Use(s); V3 p = m.Nodes[x.I], q = m.Nodes[x.J]; if (col && p.Z > q.Z) (p, q) = (q, p); XYZ A = o + BarRvt.X(p), B = o + BarRvt.X(q); if (A.DistanceTo(B) < 0.05) throw new KitException("太短"); var lv = c.LevelBelow(Math.Min(A.Z, B.Z)); var fi = d.Create.NewFamilyInstance(Line.CreateBound(A, B), s, lv, col ? StructuralType.Column : x.Kind == "梁" ? StructuralType.Beam : StructuralType.Brace); if (!col) { StructuralFramingUtils.DisallowJoinAtEnd(fi, 0); StructuralFramingUtils.DisallowJoinAtEnd(fi, 1); } fi.Mark(x.Sec); })); c.Done($"建了 {r.Ok} 根，其中 {hit} 根按截面名对上了类型。原截面名写在「注释」里。", r.Fail);
    }
}
