using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.CutList;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>钢筋、型钢、管材按定尺套裁下料，出切割方案和利用率。</summary>
public class CutListCommand : KitCommand
{
    protected override string Title => "定尺下料优化";
    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "只读，不改模型。", "选中的钢筋、型钢、管材", "整个项目的钢筋", "整个项目的型钢（梁、柱、支撑）", "从 CSV 读长度（名称, 长度 mm, 根数）"); if (m < 0) return;
        var list = new List<(string Spec, string Name, double Len, int N)>(); int skip = 0;
        if (m == 3) { foreach (var r in Csv.Read(c.OpenFile("CSV 表格|*.csv;*.txt", "名称, 长度, 根数"))) if (r.Length > 1 && Csv.Num(r[1], out double l) && l > 0) list.Add((r[0].Trim(), "", l, r.Length > 2 && int.TryParse(r[2], out int n) && n > 0 ? n : 1)); else skip++; }
        else
        {
            var es = m == 0 ? c.SelectedOrPick(Ok, "钢筋、梁柱、管线") : m == 1 ? c.All<Rebar>().Cast<Element>().ToList() : c.Cat(BuiltInCategory.OST_StructuralFraming).Concat(c.Cat(BuiltInCategory.OST_StructuralColumns)).ToList();
            foreach (var e in es)
            {
                if (e is Rebar b) { double l = b.Num(BuiltInParameter.REBAR_ELEM_LENGTH) * K.Mm; if (l > 0 && b.Quantity > 0) list.Add((c.Doc.GetElement(b.GetTypeId()).Name, c.Doc.GetElement(b.GetHostId())?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "", l, b.Quantity)); else skip++; continue; }
                double len = (e.Num(BuiltInParameter.STRUCTURAL_FRAME_CUT_LENGTH) is > 0 and var x ? x : e.Num(BuiltInParameter.INSTANCE_LENGTH_PARAM) is > 0 and var y ? y : e.Num(BuiltInParameter.CURVE_ELEM_LENGTH)) * K.Mm;
                if (len > 1) list.Add((Mep.IsCurve(e) ? $"{K.TypeName(e)} {Mep.SizeText(e)}" : K.TypeName(e), e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? "", len, 1)); else skip++;
            }
        }
        if (list.Count == 0) throw new KitException("没有读到长度。"); int total = list.Sum(x => x.N); if (total > 50000) throw new KitException($"有 {total} 根，太多了，请分批做。");
        var gs = list.GroupBy(x => x.Spec).OrderBy(g => g.Key, StringComparer.CurrentCulture).ToList(); var pick = Sheet.Pick(Title, $"{gs.Count} 种规格，{total} 根。勾选要套裁的。", new[] { "规格", "根数", "最长 mm", "总长 m" }, gs.Select(g => new object[] { g.Key, g.Sum(x => x.N), Math.Round(g.Max(x => x.Len)), Math.Round(g.Sum(x => x.Len * x.N) / 1000, 1) }).ToList(), "下一步"); if (pick is null || pick.Count == 0) return;
        var a = new Ask(Title, "定尺可以填几种，用逗号隔开，每根会自动换成装得下的最短定尺。", "cut-list").Text("s", "定尺长度 mm", "12000, 9000", true).Num("k", "锯缝 mm", 3, 0, 50).Num("e", "每段另加余量 mm", 0, 0).Num("keep", "余料长于多少 mm 算可以再用", 500, 0); if (!a.Show()) return;
        var st = a.S("s").Split(',', '，', ' ', ';').Where(x => x.Trim() != "").Select(x => Csv.Num(x.Trim(), out double v) && v > 0 ? v : throw new KitException("定尺长度看不懂：" + x)).ToList(); if (st.Count == 0) throw new KitException("请填定尺长度。");
        var sum = new List<object[]>(); var plan = new List<object[]>(); var over = new List<object[]>();
        foreach (int i in pick)
        {
            var g = gs[i]; var bars = g.SelectMany(x => Enumerable.Range(0, x.N).Select(_ => new Bar { Name = x.Name, Len = x.Len + a.N("e") })).ToList(); var r = CutMath.Nest(bars, st, a.N("k"), out var big); foreach (var b in big.GroupBy(b => Math.Round(b.Len, 1))) over.Add(new object[] { g.Key, b.Key, b.Count() });
            if (r.Count == 0) continue; double use = r.Sum(s => s.Cuts.Sum(b => b.Len)), buy = r.Sum(s => s.Len), re = r.Where(s => s.Len - s.Used >= a.N("keep")).Sum(s => s.Len - s.Used);
            sum.Add(new object[] { g.Key, bars.Count - big.Count, string.Join("、", r.GroupBy(s => s.Len).OrderByDescending(x => x.Key).Select(x => $"{x.Key:0}×{x.Count()}")), Math.Round(buy / 1000, 2), Math.Round(use / buy * 100, 1), Math.Round(re / 1000, 2) });
            int no = 0; foreach (var p in r.GroupBy(s => (s.Len, T: CutMath.Text(s))).OrderByDescending(p => p.Count())) { var s0 = p.First(); plan.Add(new object[] { g.Key, ++no, s0.Len, p.Count(), p.Key.T, Math.Round(s0.Len - s0.Used, 1), string.Join("、", p.SelectMany(s => s.Cuts).Select(b => b.Name).Where(n => n != "").Distinct().Take(12)) }); }
        }
        var h1 = new[] { "规格", "根数", "定尺×根数", "用料 m", "利用率 %", "可再用余料 m" }; Sheet.View(Title, $"共 {plan.Count} 种切法。" + (over.Count > 0 ? $"有 {over.Sum(o => (int)o[2])} 根比最长定尺还长，没有排，见 Excel 的「超长」表。" : "") + (skip > 0 ? $"{skip} 个读不到长度，跳过。" : "") + "关闭后可以导出 Excel。", h1, sum);
        string? f = c.SaveFile("Excel|*.xlsx", "下料方案.xlsx"); if (f is null) return; Xlsx.Write(f, ("汇总", h1, sum), ("切割方案", new[] { "规格", "切法编号", "定尺 mm", "根数", "切法（根数×长度）", "每根余料 mm", "用在哪些构件" }, plan), ("超长", new[] { "规格", "长度 mm", "根数" }, over)); c.Say("已导出：\n" + f);
    }
    private static bool Ok(Element e) => e is Rebar || Mep.IsCurve(e) || e.Is(BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns);
}
