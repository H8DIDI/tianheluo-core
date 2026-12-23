using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>苗木表：乔灌木按类型数棵数，地被按面积，编号、画表、导出 Excel。</summary>
public class PlantListCommand : KitCommand
{
    protected override string Title => "苗木表";
    private sealed class R { public string No = "", Name = "", Dbh = "", H = "", Crown = "", Note = ""; public int N; public double Area, Den, Price; public List<Element> Es = new List<Element>(); public bool Ground; }
    private static string Get(Element e, params string[] ns) { foreach (var x in new[] { e, e.Document.GetElement(e.GetTypeId()) }) if (x != null) foreach (var n in ns) if (K.Text(x.LookupParameter(n)).Trim() is { Length: > 0 } s) return s; return ""; }

    internal override void Run(Ctx c)
    {
        var a = new Ask(Title, "乔木、灌木取「植物」类别的构件，按类型归类；地被草坪取楼板或填充区域，按名称里的关键字认。规格从族参数里读，读不到就留空。", "plant-list").Choice("rg", "范围", new[] { "整个项目", "当前视图", "已选中的" }).Bool("lk", "包括链接模型（只统计，不编号）", false).Text("kw", "地被的类型名关键字（用 | 分开）", "草|地被|花|绿化|苔|竹").Text("dn", "地被默认密度 株/m²（0 = 只算面积）", "0").Choice("ord", "编号顺序", new[] { "按数量从多到少", "按名称" }).Text("p1", "乔灌木编号前缀", "T").Text("p2", "地被编号前缀", "G").Bool("tag", "在当前视图里给每株写编号", false).Bool("wr", "把编号写进「标记」", false).Bool("tb", "画成绘图视图里的表", true).Num("sc", "表的视图比例 1:", 1, 1, 500); if (!a.Show()) return;
        if (!Csv.Num(a.S("dn"), out double den) || den < 0) throw new KitException("密度要是数字。"); Regex kw; try { kw = new Regex(a.S("kw").Trim() is { Length: > 0 } k ? k : "$^"); } catch (ArgumentException) { throw new KitException("关键字写法不对。"); }
        var src = new List<(Element E, bool Own)>(); bool OkP(Element e) => e.Is(BuiltInCategory.OST_Planting); bool OkG(Element e) => e is Floor or FilledRegion && kw.IsMatch(K.TypeName(e)); if (a.I("rg") == 2) src.AddRange(c.Selected(e => OkP(e) || OkG(e)).Select(e => (e, true))); else { bool v = a.I("rg") == 1; src.AddRange(c.Cat(BuiltInCategory.OST_Planting, v).Where(e => e is FamilyInstance).Select(e => (e, true))); foreach (var t in new[] { typeof(Floor), typeof(FilledRegion) }) src.AddRange((v ? new FilteredElementCollector(c.Doc, c.View.Id) : new FilteredElementCollector(c.Doc)).OfClass(t).Where(OkG).Select(e => (e, true))); }
        if (a.B("lk")) foreach (var l in c.Links()) { src.AddRange(new FilteredElementCollector(l.Doc).OfCategory(BuiltInCategory.OST_Planting).OfClass(typeof(FamilyInstance)).Select(e => (e, false))); src.AddRange(new FilteredElementCollector(l.Doc).OfClass(typeof(Floor)).Where(OkG).Select(e => (e, false))); } if (src.Count == 0) throw new KitException("没有找到植物。");
        var rows = src.GroupBy(x => K.TypeName(x.E)).Select(g =>
        {
            var e = g.First().E; bool gr = !OkP(e); var r = new R { Name = Get(e, "植物名称", "中文名", "名称", "Common Name") is { Length: > 0 } n ? n : gr ? e.Document.GetElement(e.GetTypeId())?.Name ?? "" : g.Key, Ground = gr, Dbh = Get(e, "胸径", "地径", "DBH", "Caliper"), H = Get(e, "高度", "苗高", "株高", "Height"), Crown = Get(e, "冠幅", "蓬径", "冠径", "Spread", "Crown"), Note = Get(e, "备注", "类型注释", "Type Comments"), Es = g.Where(x => x.Own).Select(x => x.E).ToList() };
            Csv.Num(Regex.Match(Get(e, "成本", "单价", "Cost"), @"[\d.]+").Value, out r.Price); if (gr) { r.Area = g.Sum(x => x.E.Num(BuiltInParameter.HOST_AREA_COMPUTED)) * U.M2; r.Den = Csv.Num(Regex.Match(Get(e, "种植密度", "密度", "Density"), @"[\d.]+").Value, out double d) ? d : den; r.N = (int)Math.Ceiling(r.Area * r.Den - 1e-6); } else r.N = g.Count(); return r;
        }).OrderBy(r => r.Ground).ThenByDescending(r => a.I("ord") == 0 ? r.Ground ? r.Area : r.N : 0).ThenBy(r => r.Name, StringComparer.CurrentCulture).ToList(); int i1 = 0, i2 = 0; foreach (var r in rows) r.No = r.Ground ? a.S("p2") + ++i2 : a.S("p1") + ++i1;
        ViewDrafting? dv = null; int bad = 0; if (a.B("tag") || a.B("wr") || a.B("tb")) c.Tx(Title, () =>
        {
            if (a.B("wr")) foreach (var r in rows) foreach (var e in r.Es) if (!e.Set(BuiltInParameter.ALL_MODEL_MARK, r.No)) bad++;
            if (a.B("tag")) { if (c.View is not ViewPlan) throw new KitException("要在平面视图里写编号。"); var tt = c.Doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType); var vis = new HashSet<long>(new FilteredElementCollector(c.Doc, c.View.Id).ToElementIds().Select(x => x.V())); foreach (var r in rows) foreach (var e in r.Es.Where(e => vis.Contains(e.Id.V()))) if (e.get_BoundingBox(c.View) is { } b) TextNote.Create(c.Doc, c.View.Id, (b.Min + b.Max) / 2, r.No, new TextNoteOptions(tt) { HorizontalAlignment = HorizontalTextAlignment.Center }); }
            if (a.B("tb"))
            {
                double q = a.N("sc"); dv = K.Drafting(c.Doc, "苗木表", (int)q); var p = new Pen(dv); double[] w = { 12, 18, 45, 22, 22, 22, 18, 22, 20, 40 }; string[] hd = { "序号", "编号", "名称", "胸径", "高度", "冠幅", "数量", "面积 m²", "密度", "备注" }; var x = new List<double> { 0 }; foreach (var z in w) x.Add(x[x.Count - 1] + z * q); double h = 8 * q; int n = rows.Count + 1;
                for (int i = 0; i <= n; i++) p.Line(0, -i * h, x[x.Count - 1], -i * h, i is 0 or 1 || i == n); foreach (var z in x) p.Line(z, 0, z, -n * h, z == 0 || z == x[x.Count - 1]); for (int i = 0; i < n; i++) { var t = i == 0 ? hd : Line(rows[i - 1], i).Select(o => o.ToString() ?? "").ToArray(); for (int j = 0; j < 10; j++) p.Text((x[j] + x[j + 1]) / 2, -i * h - 2 * q, t[j], true); }
            }
        });
        if (dv != null) c.Ui.ActiveView = dv; var heads = new[] { "序号", "编号", "名称", "胸径", "高度", "冠幅", "数量", "面积 m²", "密度 株/m²", "备注", "单价", "合价" }; var data = rows.Select((r, i) => Line(r, i + 1).Concat(new object[] { r.Price > 0 ? r.Price : (object)"", r.Price > 0 ? Math.Round(r.Price * (r.Ground && r.Den <= 0 ? r.Area : r.N), 2) : "" }).ToArray()).ToList();
        Sheet.View(Title, $"{rows.Count(r => !r.Ground)} 种乔灌木共 {rows.Where(r => !r.Ground).Sum(r => r.N)} 株，{rows.Count(r => r.Ground)} 种地被共 {rows.Where(r => r.Ground).Sum(r => r.Area):0.#} m²。" + (bad > 0 ? $"{bad} 株的标记写不进去。" : ""), heads, data, i => c.Select(rows[i].Es.Select(e => e.Id))); if (c.SaveFile("Excel|*.xlsx", "苗木表.xlsx") is { } f) Xlsx.Write(f, ("苗木表", heads, data));
    }
    private static object[] Line(R r, int i) => new object[] { i, r.No, r.Name, r.Dbh, r.H, r.Crown, r.Ground && r.Den <= 0 ? "" : r.N, r.Ground ? Math.Round(r.Area, 1) : (object)"", r.Ground && r.Den > 0 ? r.Den : (object)"", r.Note };
}
