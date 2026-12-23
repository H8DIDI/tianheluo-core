using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.TowerCrane;

namespace KaifaTools.Commands;

/// <summary>放塔吊并查覆盖、吊重和群塔碰撞。</summary>
public class TowerCraneCommand : KitCommand
{
    protected override string Title => "塔吊布置与吊重"; private const string Tag = "THL塔吊|";
    private const string Note = "塔吊基础、附墙和群塔方案要由专业人员编制，起重性能以设备说明书为准。";
    private static int Col(string k) => k switch { "塔吊基础" => Scene.Concrete, "平衡重" => Scene.Concrete, "起重臂" => Scene.Accent, "塔身" => Scene.Accent, _ => Scene.Steel };
    private sealed class Cr { public string N = ""; public double X, Y, Z, Hook, R, Tail, Head; public List<(double R, double T)> Tb = new List<(double, double)>(); public ElementId Id = ElementId.InvalidElementId; }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, Note, "放一台塔吊", "查选中构件能不能吊、覆盖够不够、几台塔吊会不会碰"); if (m == 0) Place(c); else if (m == 1) Check(c);
    }

    private void Place(Ctx c)
    {
        var d = c.Doc; int no = Load(d).Count + 1; double z = c.Level().ProjectElevation * U.M; var hs = new[] { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralColumns }.SelectMany(b => c.Cat(b)).Select(e => e.get_BoundingBox(null)?.Max.Z ?? -1e9).DefaultIfEmpty(0).Max() * U.M;
        var a = new Ask(Title, "填好以后在平面上点塔身中心。" + Note, "tower-crane").Text("n", "编号", no + "#塔吊", true).Num("r", "臂长 m", 60, 10, 100).Num("tail", "平衡臂长 m", 13, 3, 30).Num("head", "塔帽高出起重臂 m", 8, 0, 20).Num("z", "基础顶标高 m（项目标高）", Math.Round(z, 2)).Num("h", "起升高度 m（吊钩到基础顶）", Math.Round(Math.Max(20, hs - z + 12)), 5, 400, "一般比最高处再高 8–12 m").Num("ang", "起重臂朝向 °", 0, -360, 360).Num("bw", "基础边长 mm", 5500, 1000, 12000).Memo("tb", "起重性能：幅度 m 起重量 t", "3 8\n15 8\n20 5.8\n30 3.6\n40 2.6\n50 1.9\n60 1.4", 8, "照设备说明书填，按幅度插值").Bool("ring", "在平面上画覆盖范围圆", true);
        a.Preview(x => CraneMath.Shape(0, 0, 0, x.N("h"), x.N("r"), x.N("tail"), x.N("head"), x.N("ang") * Math.PI / 180, x.N("bw")).Show(Col, $"臂端起重量 {CraneMath.Cap(CraneMath.Table(x.Lines("tb")), x.N("r")):0.##} t。")); if (!a.Show()) return; var tb = CraneMath.Table(a.Lines("tb")); if (tb[tb.Count - 1].R < a.N("r") - 0.01) throw new KitException("起重性能表要填到臂长那么远。"); var p = c.PickPoint("点塔身中心"); string mark = Tag + string.Join("|", new[] { a.S("n").Replace("|", ""), F(p.X * U.M), F(p.Y * U.M), F(a.N("z")), F(a.N("h")), F(a.N("r")), F(a.N("tail")), F(a.N("head")), string.Join(";", tb.Select(t => F(t.R) + ":" + F(t.T))) });
        c.Tx(Title, () =>
        {
            var l = CraneMath.Shape(p.X * K.Mm, p.Y * K.Mm, a.N("z") * 1000, a.N("h"), a.N("r"), a.N("tail"), a.N("head"), a.N("ang") * Math.PI / 180, a.N("bw")); var s = DirectShape.CreateElement(d, new ElementId(BuiltInCategory.OST_SpecialityEquipment)); s.ApplicationId = "THL"; s.ApplicationDataId = mark; s.SetShape(l.Select(b => (GeometryObject)BarRvt.Solid(b, BarRvt.Mat(d, "THL " + b.Kind, Col(b.Kind)))).ToList()); try { s.Name = a.S("n"); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } s.Mark(a.S("n"));
            if (a.B("ring") && c.View is ViewPlan vp) { var o = new XYZ(p.X, p.Y, vp.GenLevel?.ProjectElevation ?? 0); d.Create.NewDetailCurve(vp, Arc.Create(o, a.N("r") / U.M, 0, 2 * Math.PI, XYZ.BasisX, XYZ.BasisY)); TextNote.Create(d, vp.Id, o, $"{a.S("n")}  R={a.N("r"):0.#}m", d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)); }
        }); var all = Load(d); var pr = Pairs(all).Where(x => x.Contains("太近") || x.Contains("不够")).ToList(); c.Done($"放好了 {a.S("n")}，项目里共 {all.Count} 台。" + (pr.Count > 0 ? "\n要注意：\n" + string.Join("\n", pr) : ""));
    }
    private static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>读回放过的塔吊；搬动过的按移动后的位置算。</summary>
    private static List<Cr> Load(Document d)
    {
        var r = new List<Cr>(); foreach (var s in new FilteredElementCollector(d).OfClass(typeof(DirectShape)).Cast<DirectShape>().Where(s => s.ApplicationId == "THL" && (s.ApplicationDataId ?? "").StartsWith(Tag, StringComparison.Ordinal)))
        {
            var p = s.ApplicationDataId.Split('|'); if (p.Length < 10) continue; double N(int i) => Csv.Num(p[i], out double v) ? v : 0; var k = new Cr { Id = s.Id, N = p[1], X = N(2), Y = N(3), Z = N(4), Hook = N(5), R = N(6), Tail = N(7), Head = N(8), Tb = p[9].Split(';').Select(x => x.Split(':')).Where(x => x.Length == 2).Select(x => (Csv.Num(x[0], out double a) ? a : 0, Csv.Num(x[1], out double b) ? b : 0)).ToList() };
            var low = K.Solids(s).OrderByDescending(x => x.Volume).FirstOrDefault(); if (low != null) { var o = low.ComputeCentroid(); if (new XYZ(o.X * U.M - k.X, o.Y * U.M - k.Y, 0).GetLength() is > 0.05 and var mv && mv < 5000 && K.Solids(s).Count > 1) { k.X = o.X * U.M; k.Y = o.Y * U.M; } } if (k.Tb.Count > 1) r.Add(k);
        }
        return r;
    }
    private static IEnumerable<string> Pairs(List<Cr> l) { for (int i = 0; i < l.Count; i++) for (int j = i + 1; j < l.Count; j++) { double ds = Math.Sqrt(Math.Pow(l[i].X - l[j].X, 2) + Math.Pow(l[i].Y - l[j].Y, 2)); string s = CraneMath.Pair(ds, l[i].R, l[i].Z + l[i].Hook, l[j].R, l[j].Z + l[j].Hook, l[i].Z + l[i].Hook < l[j].Z + l[j].Hook ? l[i].Head : l[j].Head); yield return $"{l[i].N} 和 {l[j].N}：距离 {ds:0.0} m，{s}"; } }

    private void Check(Ctx c)
    {
        var d = c.Doc; var cr = Load(d); if (cr.Count == 0) throw new KitException("项目里还没有用这个插件放的塔吊。"); bool Ok(Element e) => e.Category != null && e.Category.CategoryType == CategoryType.Model && e is not (DirectShape or RevitLinkInstance) && e.get_BoundingBox(null) != null || e is DirectShape { ApplicationId: not "THL" }; var es = c.SelectedOrPick(Ok, "要吊装的构件"); var dens = new List<(string[] K, double D)>();
        var a = new Ask(Title, $"{es.Count} 个构件，{cr.Count} 台塔吊：{string.Join("、", cr.Select(x => x.N))}。重量按实体体积乘密度算。", "tower-crane-ck").Num("den", "混凝土等默认密度 t/m³", 2.5, 0.1, 10).Num("st", "钢构件密度 t/m³", 7.85, 0.1, 10).Text("wp", "有重量参数就读它（kg，参数名）", "").Num("sl", "吊具重 t", 0.3, 0, 5).Num("k", "吊重动力系数", 1.1, 1, 2).Num("clr", "吊钩离构件顶至少 m", 4, 0, 30); if (!a.Show()) return;
        var rows = new List<object[]>(); var ids = new List<ElementId>(); int no = 0; foreach (var e in es)
        {
            var so = K.Solids(e, null, ViewDetailLevel.Coarse); double w = 0; if (a.S("wp").Length > 0 && (e.LookupParameter(a.S("wp")) ?? d.GetElement(e.GetTypeId())?.LookupParameter(a.S("wp"))) is { } q && Csv.Num(new string(K.Text(q).TakeWhile(x => char.IsDigit(x) || x == '.').ToArray()), out double kg)) w = kg / 1000; bool steel = e.GetMaterialIds(false).Any(i => d.GetElement(i)?.Name is { } n && (n.Contains("钢") && !n.Contains("钢筋") || n.IndexOf("steel", StringComparison.OrdinalIgnoreCase) >= 0)); if (w <= 0) w = so.Sum(s => s.Volume) * U.M3 * a.N(steel ? "st" : "den"); var bb = e.get_BoundingBox(null); if (w <= 0 || bb is null) continue; XYZ o = so.Count > 0 ? so.OrderByDescending(s => s.Volume).First().ComputeCentroid() : (bb.Min + bb.Max) / 2; double need = w * a.N("k") + a.N("sl"), top = bb.Max.Z * U.M;
            var best = cr.Select(k => (K: k, R: Math.Sqrt(Math.Pow(o.X * U.M - k.X, 2) + Math.Pow(o.Y * U.M - k.Y, 2)))).Select(x => (x.K, x.R, T: CraneMath.Cap(x.K.Tb, x.R), H: x.K.Z + x.K.Hook - top)).OrderByDescending(x => (x.T >= need && x.H >= a.N("clr") ? 1e6 : 0) + x.T).First(); string r = best.T <= 0 ? "够不着" : best.T < need ? "超重" : best.H < a.N("clr") ? "吊钩高度不够" : "可以吊"; if (r != "可以吊") no++; ids.Add(e.Id); rows.Add(new object[] { e.Id.V(), e.Category!.Name, e.Name, Math.Round(w, 2), Math.Round(need, 2), best.K.N, Math.Round(best.R, 1), Math.Round(best.T, 2), Math.Round(best.H, 1), r });
        }
        if (rows.Count == 0) throw new KitException("选中的构件算不出重量。"); Sheet.View(Title, $"{rows.Count} 个构件，{no} 个有问题。" + (cr.Count > 1 ? "\n" + string.Join("\n", Pairs(cr).Take(6)) : "") + "\n" + Note, new[] { "构件 ID", "类别", "名称", "构件重 t", "计算吊重 t", "用哪台", "幅度 m", "该幅度起重量 t", "吊钩余高 m", "结论" }, rows, i => { c.Select(new[] { ids[i] }); c.Ui.ShowElements(ids[i]); }); if (no > 0) c.Select(rows.Select((r, i) => (r, i)).Where(x => (string)x.r[9] != "可以吊").Select(x => ids[x.i]));
    }
}
