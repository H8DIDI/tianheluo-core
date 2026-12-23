using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.QuotaPrice;

namespace KaifaTools.Commands;

/// <summary>用自己的定额表给模型套价、取费，出计价表。</summary>
public class QuotaPriceCommand : KitCommand
{
    protected override string Title => "自备定额套价"; private const string Note = "定额内容由你自己提供，插件不带任何地区的定额。工程量按模型几何算，没有按定额规则逐条扣减，正式计价要由造价人员复核。";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, Note, "读定额表，给模型套价", "存一份定额表样板"); if (m < 0) return;
        if (m == 1) { if (c.SaveFile("表格|*.csv", "定额表样板.csv") is { } s) { File.WriteAllText(s, "编号,名称,单位,人工费,材料费,机械费,类别,关键字,工程量\r\n示例-1,混凝土墙,10m³,800,4200,60,墙,混凝土|剪力墙,体积\r\n示例-2,砌块墙,10m³,1300,2600,30,墙,砌块|加气,体积\r\n示例-3,现浇板,10m³,700,4100,60,楼板,,体积\r\n示例-4,给水管,10m,120,260,5,管道,,长度\r\n示例-5,木门,樘,60,900,0,门,,个数\r\n", new UTF8Encoding(true)); c.Say("样板已存，数字都是示例，请换成你自己的：\n" + s); } return; }
        var bad = new List<string>(); var qs = PriceMath.Read(Csv.Read(c.OpenFile("定额表|*.csv;*.txt", "选定额表")), bad); if (qs.Count == 0) throw new KitException("定额表里没有能用的子目。\n" + string.Join("\n", bad.Take(5))); var es = c.Selected(e => e.Category != null && e.Category.CategoryType == CategoryType.Model); bool sel = es.Count > 0; if (!sel) es = new FilteredElementCollector(d).WhereElementIsNotElementType().Where(e => e.Category != null && e.Category.CategoryType == CategoryType.Model && e.Category.Parent is null && e is not (RevitLinkInstance or ImportInstance or Group) && qs.Any(q => q.Cat.Length == 0 && q.Keys.Length > 0 || q.Cat.Split('|', '、').Contains(e.Category.Name))).ToList();
        string Tx(Element e) => K.TypeName(e) + " " + string.Join(" ", e.GetMaterialIds(false).Select(i => d.GetElement(i)?.Name ?? "")) + " " + K.Text(d.GetElement(e.GetTypeId())?.LookupParameter("部件代码") ?? d.GetElement(e.GetTypeId())?.LookupParameter("Assembly Code")) + " " + K.Text(d.GetElement(e.GetTypeId())?.get_Parameter(BuiltInParameter.KEYNOTE_PARAM)); var hit = new Dictionary<PriceMath.Quota, List<Element>>(); var miss = new List<Element>();
        // 一个构件能挂多条（比如混凝土和模板），条件是工程量种类不同；同一种工程量只取关键字最长的那条
        foreach (var e in es) { string tx = Tx(e); var ok = qs.Where(q => (q.Cat.Length == 0 || q.Cat.Split('|', '、').Contains(e.Category!.Name)) && (q.Keys.Length == 0 ? q.Cat.Length > 0 : q.Keys.Any(k => tx.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0))).GroupBy(q => q.Unit).Select(g => g.OrderByDescending(q => q.Keys.Where(k => tx.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0).Select(k => k.Length).DefaultIfEmpty(0).Max()).First()).ToList(); if (ok.Count == 0) miss.Add(e); foreach (var q in ok) { if (!hit.TryGetValue(q, out var l)) hit[q] = l = new List<Element>(); l.Add(e); } } if (hit.Count == 0) throw new KitException("没有构件和定额对上。请检查「类别」列和 Revit 里的类别名是不是一样。");
        var a = new Ask(Title, $"{(sel ? "选中的" : "项目里")} {es.Count} 个构件，{es.Count - miss.Count} 个套上了 {hit.Count} 条子目。\n" + Note, "quota-price").Num("st", "钢材密度 t/m³（单位是 t、kg 的子目用）", 7.85, 0.1, 20).Num("ms", "措施费（占直接费）%", 5, 0, 100).Num("mg", "管理费（占人工 + 机械）%", 15, 0, 200).Num("pf", "利润（占人工 + 机械）%", 10, 0, 200).Num("gf", "规费（占人工）%", 0, 0, 200).Num("tax", "税率 %", 9, 0, 30); if (!a.Show()) return;
        double Vol(Element e) => (e.Num(BuiltInParameter.HOST_VOLUME_COMPUTED) is > 0 and var v ? v : K.Solids(e).Sum(s => s.Volume)) * U.M3; double Qty(PriceMath.Quota q, Element e) => q.Unit switch { "m³" => Vol(e), "m²" => (e.Num(BuiltInParameter.HOST_AREA_COMPUTED) is > 0 and var s ? s : e.get_Parameter(BuiltInParameter.RBS_CURVE_SURFACE_AREA)?.AsDouble() ?? K.Solids(e).SelectMany(x => x.Faces.Cast<Face>()).Select(f => f.Area).DefaultIfEmpty(0).Max()) * U.M2, "m" => (e.Num(BuiltInParameter.CURVE_ELEM_LENGTH) is > 0 and var l ? l : K.CurveOf(e)?.Length ?? 0) * U.M, "t" => Vol(e) * a.N("st"), "kg" => Vol(e) * a.N("st") * 1000, _ => 1 };
        var rs = hit.OrderBy(x => qs.IndexOf(x.Key)).Select(x => { double q = x.Value.Sum(e => Qty(x.Key, e)); return (Q: x.Key, E: x.Value, N: q, K: q / x.Key.Factor); }).ToList(); double L = rs.Sum(r => r.K * r.Q.Labor), M = rs.Sum(r => r.K * r.Q.Mat), J = rs.Sum(r => r.K * r.Q.Mach); var fee = PriceMath.Fees(L, M, J, a.N("mg"), a.N("pf"), a.N("gf"), a.N("ms"), a.N("tax")); var heads = new[] { "定额编号", "名称", "单位", "工程量", "单价", "合价", "人工费", "材料费", "机械费", "构件数" };
        var rows = rs.Select(r => new object[] { r.Q.Code, r.Q.Name, (r.Q.Factor == 1 ? "" : r.Q.Factor.ToString("0.##")) + r.Q.Unit, Math.Round(r.K, 3), Math.Round(r.Q.Price, 2), Math.Round(r.K * r.Q.Price, 2), Math.Round(r.K * r.Q.Labor, 2), Math.Round(r.K * r.Q.Mat, 2), Math.Round(r.K * r.Q.Mach, 2), r.E.Count }).ToList(); Sheet.View(Title, $"直接费 {L + M + J:0.00}，工程造价 {fee[fee.Count - 1].V:0.00}。{miss.Count} 个构件没套上：{string.Join("、", miss.GroupBy(e => e.Category!.Name).Take(6).Select(g => $"{g.Key} {g.Count()}"))}" + (bad.Count > 0 ? "\n定额表里跳过：" + string.Join("；", bad.Take(4)) : "") + "\n" + Note, heads, rows, i => c.Select(rs[i].E.Select(e => e.Id)));
        if (c.SaveFile("Excel|*.xlsx", "套价表.xlsx") is { } f) Xlsx.Write(f, ("分项套价", heads, rows), ("取费", new[] { "项目", "金额" }, fee.Select(x => new object[] { x.Name, Math.Round(x.V, 2) })), ("明细", new[] { "定额编号", "构件 ID", "类别", "类型", "工程量", "单位" }, rs.SelectMany(r => r.E.Select(e => new object[] { r.Q.Code, e.Id.V(), e.Category!.Name, K.TypeName(e), Math.Round(Qty(r.Q, e), 3), r.Q.Unit }))), ("没套上", new[] { "构件 ID", "类别", "类型" }, miss.Select(e => new object[] { e.Id.V(), e.Category!.Name, K.TypeName(e) })));
    }
}
