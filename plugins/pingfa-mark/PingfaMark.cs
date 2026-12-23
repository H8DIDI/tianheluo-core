using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PingfaMark;

namespace KaifaTools.Commands;

/// <summary>按构件参数在平面上写梁、柱、墙、板的平法集中标注，并检查钢筋写法、配筋率。</summary>
public class PingfaMarkCommand : KitCommand
{
    protected override string Title => "平法标注"; private const string Tag = "THL平法";
    private static readonly (string N, string Tpl, string Need)[] Kinds =
    {
        ("梁集中标注", "{编号}({跨数|1}) {b}×{h}\n{箍筋}\n{上部通长筋};{下部通长筋}\n{腰筋}\n({梁顶高差})", "编号 跨数 箍筋 上部通长筋 下部通长筋 腰筋 梁顶高差"), ("柱截面注写", "{编号}\n{b}×{h}\n{全部纵筋}\n{箍筋}", "编号 全部纵筋 箍筋"), ("剪力墙", "{编号} {墙厚}\n水平 {水平分布筋}\n竖向 {竖向分布筋}\n拉筋 {拉筋}", "编号 水平分布筋 竖向分布筋 拉筋"), ("楼板集中标注", "{编号} h={板厚}\nB:X{底筋X};Y{底筋Y}\nT:X{面筋X};Y{面筋Y}", "编号 底筋X 底筋Y 面筋X 面筋Y")
    };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "标注内容来自构件参数，参数里填 C20、C8@100/200(2) 这种写法。", Kinds.Select(k => k.N).Concat(new[] { "检查钢筋参数的写法和配筋率", "给项目加平法参数（梁、柱、墙、板）" }).ToArray()); if (m < 0) return; if (m == 5) { AddParams(c); return; } if (m == 4) { Check(c); return; }
        if (c.View is not ViewPlan) throw new KitException("请先切换到要标注的平面视图。"); bool Ok(Element e) => m switch { 0 => e.Is(BuiltInCategory.OST_StructuralFraming) && e.Location is LocationCurve { Curve: Line }, 1 => e.Is(BuiltInCategory.OST_StructuralColumns), 2 => e is Wall { Location: LocationCurve { Curve: Line } }, _ => e is Floor }; var es = c.SelectedOrPick(Ok, new[] { "梁", "结构柱", "墙", "楼板" }[m]); var tt = c.Types<TextNoteType>(); if (tt.Count == 0) throw new KitException("项目里没有文字类型。");
        var a = new Ask(Title, $"{es.Count} 个构件。花括号里是参数名，类型和实例参数都能用；{{b}} {{h}} {{墙厚}} {{板厚}} 是截面尺寸。某行的参数没填，这一行就不写。", "pingfa-" + m).Memo("t", "标注模板", Kinds[m].Tpl, 6).Choice("ty", "文字类型", tt.Select(t => t.Name).ToArray()).Num("off", "离构件 mm（图纸上）", 3, 0, 50).Bool("one", "同一编号只标一处", m != 2).Bool("ld", "加引线", m < 2).Bool("sym", "钢筋符号都换成 Φ（没有钢筋字体时用）", true); if (!a.Show()) return;
        var rows = es.Select(e => { string s = PingfaMath.Sym(PingfaMath.Fill(a.S("t"), k => Val(d, e, k)), a.B("sym")); return (E: e, S: s, No: Val(d, e, "编号")); }).ToList(); var seen = new HashSet<string>(); var todo = rows.Where(r => r.S.Length > 0 && (!a.B("one") || r.No.Length == 0 || seen.Add(r.No))).ToList(); if (todo.Count == 0) throw new KitException("这些构件的参数都是空的。可以先用「给项目加平法参数」，填好再标。"); int empty = rows.Count(r => r.S.Length == 0); var pick = Sheet.Pick(Title, $"要写 {todo.Count} 处标注。" + (empty > 0 ? $"{empty} 个构件参数是空的，跳过。" : ""), new[] { "构件 ID", "编号", "标注" }, todo.Select(r => new object[] { r.E.Id.V(), r.No, r.S.Replace("\n", " / ") }).ToList(), "标注"); if (pick is null) return;
        var v = c.View; double sc = v.Scale, th = tt[a.I("ty")].Num(BuiltInParameter.TEXT_SIZE, K.Ft(3)) * sc, off = K.Ft(a.N("off")) * sc; (int Ok, List<string> Fail) res = default;
        c.Tx(Title, () => { double z = v.GenLevel?.ProjectElevation ?? 0; res = c.Each(pick.Select(i => todo[i]), r => K.Label(r.E), r => { var (p, u) = At(r.E); int lines = r.S.Split('\n').Length; XYZ n = u.Left(); if (n.Y < -1e-6 || Math.Abs(n.Y) < 1e-6 && n.X > 0) { u = u.Negate(); n = n.Negate(); } double half = Half(r.E, n); XYZ q = p.At(z) + n * (m == 3 ? lines * th * 0.8 : half + off + lines * th * 1.6); var o = new TextNoteOptions(tt[a.I("ty")].Id) { Rotation = m == 3 ? 0 : Math.Atan2(u.Y, u.X), HorizontalAlignment = HorizontalTextAlignment.Left }; if (Math.Abs(o.Rotation) > Math.PI / 2 + 1e-6) o.Rotation -= Math.PI * Math.Sign(o.Rotation); var t = TextNote.Create(d, v.Id, q, r.S.Replace("\n", "\r"), o); t.Mark(Tag + " " + r.E.Id.V()); if (a.B("ld")) { var a0 = p.At(z) + n * half * 0.5; if (a0.DistanceTo(q) > 0.05) d.Create.NewDetailCurve(v, Line.CreateBound(a0, q)); } }); }); c.Done($"写了 {res.Ok} 处标注。文字和构件没有关联，参数改了请删掉重标。", res.Fail);
    }
    private static (XYZ P, XYZ U) At(Element e) { if (e.Location is LocationCurve { Curve: Line l }) return (l.Evaluate(0.5, true), l.Direction.Flat().Normalize()); if (e.Location is LocationPoint p) return (p.Point, XYZ.BasisX); var b = e.get_BoundingBox(null); return ((b.Min + b.Max) / 2, XYZ.BasisX); }
    private static double Half(Element e, XYZ n) => e is Wall w ? w.Width / 2 : e is FamilyInstance f ? K.Ft(((e.Is(BuiltInCategory.OST_StructuralColumns) ? K.LenMm(f, "h", "H", "高度", "直径", "b") : K.LenMm(f, "b", "B", "宽度", "梁宽")) ?? 300) / 2) : 0;
    private static string Val(Document d, Element e, string k)
    {
        string N(double? v) => v is null ? "" : v.Value.ToString("0"); switch (k) { case "b": return N(K.LenMm(e, "b", "B", "宽度", "截面宽度", "梁宽", "柱宽")); case "h": return N(K.LenMm(e, "h", "H", "高度", "截面高度", "梁高", "柱高")); case "墙厚" when e is Wall w: return N(w.Width * K.Mm); case "板厚" when e is Floor: return N(e.Num(BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM) * K.Mm); }
        var p = e.LookupParameter(k); string s = K.Text(p).Trim(); if (s.Length == 0) s = K.Text(d.GetElement(e.GetTypeId())?.LookupParameter(k)).Trim(); if (s.Length == 0 && k == "编号") s = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString()?.Trim() ?? ""; return s;
    }

    private void Check(Ctx c)
    {
        var d = c.Doc; var names = Kinds.SelectMany(k => k.Need.Split(' ')).Where(n => n.Contains("筋")).Distinct().ToList(); var rows = new List<object[]>(); var ids = new List<ElementId>(); int n = 0; foreach (var e in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors }.SelectMany(b => c.Cat(b)))
        {
            foreach (var k in names) { string v = Val(d, e, k); if (v.Length == 0) continue; n++; if (PingfaMath.Bad(v) is { Length: > 0 } s) { rows.Add(new object[] { e.Id.V(), e.Name, k, v, s }); ids.Add(e.Id); } } double b = K.LenMm(e, "b", "B", "宽度", "梁宽", "柱宽") ?? 0, h = K.LenMm(e, "h", "H", "高度", "梁高", "柱高") ?? 0; if (b <= 0 || h <= 0) continue;
            void Rho(string k, double lo, double hi, double area) { string v = Val(d, e, k); double s = PingfaMath.Area(v); if (s <= 0) return; double r = s / area * 100; if (r < lo || r > hi) { rows.Add(new object[] { e.Id.V(), e.Name, k, v, $"配筋率 {r:0.00}%，常用范围 {lo}%–{hi}%" }); ids.Add(e.Id); } } if (e.Is(BuiltInCategory.OST_StructuralFraming)) { Rho("上部通长筋", 0.2, 2.5, b * (h - 45)); Rho("下部通长筋", 0.2, 2.5, b * (h - 45)); } else if (e.Is(BuiltInCategory.OST_StructuralColumns)) Rho("全部纵筋", 0.6, 5, b * h);
        }
        if (n == 0) throw new KitException("没有构件填了钢筋参数。"); if (rows.Count == 0) { c.Say($"查了 {n} 个钢筋参数，写法都对，配筋率都在常用范围里。"); return; } Sheet.View(Title, $"查了 {n} 个钢筋参数，{rows.Count} 处要看。配筋率只是粗查，以结构计算为准。", new[] { "构件 ID", "类型", "参数", "内容", "问题" }, rows, i => { c.Select(new[] { ids[i] }); c.Ui.ShowElements(ids[i]); });
    }

    private void AddParams(Ctx c)
    {
        var d = c.Doc; var app = c.App.Application; var map = new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors }; string old = app.SharedParametersFilename, tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "thl-pingfa-" + Guid.NewGuid().ToString("N") + ".txt"); int n = 0; System.IO.File.WriteAllText(tmp, "");
        var want = new Dictionary<string, CategorySet>(); for (int i = 0; i < map.Length; i++) foreach (var k in Kinds[i].Need.Split(' ')) { if (!want.TryGetValue(k, out var s)) want[k] = s = app.Create.NewCategorySet(); s.Insert(Category.GetCategory(d, map[i])); }
        try
        {
            app.SharedParametersFilename = tmp; var g = app.OpenSharedParameterFile().Groups.Create("平法"); var have = new HashSet<string>(); for (var it = d.ParameterBindings.ForwardIterator(); it.MoveNext();) have.Add(it.Key.Name);
            c.Tx(Title, () => { foreach (var k in want) { if (have.Contains(k.Key)) continue; var df = g.Definitions.Create(PfCompat.Text(k.Key)); if (PfCompat.Insert(d, df, app.Create.NewInstanceBinding(k.Value))) n++; } });
        }
        finally { app.SharedParametersFilename = old ?? ""; try { System.IO.File.Delete(tmp); } catch (System.IO.IOException) { } }
        c.Done(n > 0 ? $"加了 {n} 个文字参数，在构件属性里填写。" : "这些参数项目里都有了。");
    }
}

/// <summary>共享参数定义在各年份的写法不同（2022 起用 ForgeTypeId），用反射兼容。</summary>
internal static class PfCompat
{
    public static ExternalDefinitionCreationOptions Text(string name)
    {
        var t = typeof(ExternalDefinitionCreationOptions); var pt = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.ParameterType"); if (pt != null && t.GetConstructor(new[] { typeof(string), pt }) is { } c1) return (ExternalDefinitionCreationOptions)c1.Invoke(new[] { name, Enum.Parse(pt, "Text") });
        var spec = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.SpecTypeId")!.GetNestedType("String")!.GetProperty("Text")!.GetValue(null)!; return (ExternalDefinitionCreationOptions)t.GetConstructor(new[] { typeof(string), spec.GetType() })!.Invoke(new[] { name, spec });
    }
    public static bool Insert(Document d, Definition df, Binding b)
    {
        var m = d.ParameterBindings; var pg = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.BuiltInParameterGroup"); if (pg != null && m.GetType().GetMethod("Insert", new[] { typeof(Definition), typeof(Binding), pg }) is { } i1) return (bool)i1.Invoke(m, new[] { df, b, Enum.Parse(pg, "PG_STRUCTURAL") })!;
        var gid = typeof(Document).Assembly.GetType("Autodesk.Revit.DB.GroupTypeId")!.GetProperty("Structural")!.GetValue(null)!; return (bool)m.GetType().GetMethod("Insert", new[] { typeof(Definition), typeof(Binding), gid.GetType() })!.Invoke(m, new[] { df, b, gid })!;
    }
}
