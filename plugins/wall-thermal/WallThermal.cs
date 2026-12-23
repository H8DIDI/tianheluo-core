using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.WallThermal;

namespace KaifaTools.Commands;

/// <summary>按构造层算墙、屋面、楼板类型的传热系数、热惰性指标和内表面结露。</summary>
public class WallThermalCommand : KitCommand
{
    protected override string Title => "围护构造热工计算";
    private const string Note = "主体部位一维稳态计算，没有计入梁柱、窗洞等热桥，正式节能计算书要由建筑或暖通专业复核。";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var sel = c.Selected().Select(e => d.GetElement(e.GetTypeId())).OfType<HostObjAttributes>().GroupBy(t => t.Id).Select(g => g.First()).ToList(); var used = sel.Count > 0 ? sel : new[] { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Floors }.SelectMany(b => c.Cat(b)).Select(e => e.GetTypeId()).Distinct().Select(i => d.GetElement(i)).OfType<HostObjAttributes>().ToList(); used = used.Where(t => t.GetCompoundStructure()?.LayerCount > 0).OrderBy(t => t.Category.Name).ThenBy(t => t.Name, StringComparer.CurrentCulture).ToList(); if (used.Count == 0) throw new KitException("没有找到带构造层的墙、屋面或楼板类型。");
        var ps = new[] { "（不写）" }.Concat(used.Take(1).SelectMany(t => t.Parameters.Cast<Parameter>()).Where(p => p.StorageType == StorageType.String && !p.IsReadOnly).Select(p => p.Definition.Name).Distinct()).ToList();
        var a = new Ask(Title, $"{used.Count} 个类型" + (sel.Count > 0 ? "（来自选中的构件）" : "（项目里用到的）") + "。" + Note, "wall-thermal").Num("ti", "室内温度 ℃", 18, 5, 35).Num("rh", "室内相对湿度 %", 60, 20, 95).Num("te", "室外计算温度 ℃", -5, -45, 15).Num("ri", "内表面换热阻 Ri", 0.11, 0.04, 0.3).Num("re", "外表面换热阻 Re", 0.04, 0.01, 0.2).Num("fix", "保温材料导热系数修正", 1.2, 1, 1.6, "λ ≤ 0.06 的材料乘这个数").Num("kw", "外墙 K 限值", 0.6, 0.05, 5, "按项目气候区和 GB 55015 填").Num("kr", "屋面 K 限值", 0.4, 0.05, 5).Num("kf", "楼板 K 限值", 1.0, 0.05, 5).Memo("tb", "材料表：关键字 = λ S（按材质名找，从上往下）", ThermalMath.Table, 10).Combo("p", "K 值写进类型参数", ps, ps[0]); if (!a.Show()) return;
        var tb = ThermalMath.Parse(a.Lines("tb")); var rows = new List<object[]>(); var ks = new List<(HostObjAttributes T, double K)>(); var det = new List<object[]>(); double dew = ThermalMath.Dew(a.N("ti"), a.N("rh"));
        foreach (var t in used)
        {
            var miss = new List<string>(); var ls = new List<(double D, double L, double S)>(); double air = 0;
            foreach (var l in t.GetCompoundStructure().GetLayers())
            {
                if (l.Width < 1e-6) continue; string mn = d.GetElement(l.MaterialId)?.Name ?? "（按类别）"; double w = l.Width * U.M; if (l.Function == MaterialFunctionAssignment.StructuralDeck) continue; if (mn.Contains("空气")) { air += 0.18; det.Add(new object[] { t.Name, mn, Math.Round(w * 1000, 1), "", 0.18 }); continue; }
                var hit = tb.FirstOrDefault(x => x.Keys.Any(k => mn.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)); double lam = hit.Keys is null ? Thermal(d, l.MaterialId) : hit.L * (hit.L <= 0.06 ? a.N("fix") : 1), s = hit.Keys is null ? 10 : hit.S; if (lam <= 0) { miss.Add(mn); continue; } ls.Add((w, lam, s)); det.Add(new object[] { t.Name, mn, Math.Round(w * 1000, 1), Math.Round(lam, 3), Math.Round(w / lam, 3) });
            }
            if (ls.Count == 0) { rows.Add(new object[] { t.Category.Name, t.Name, "", "", "", "", "", "材料都没对上：" + string.Join("、", miss) }); ks.Add((t, 0)); continue; }
            double k = ThermalMath.K(ls.Select(x => (x.D, x.L)), a.N("ri"), a.N("re"), air), D = ls.Sum(x => x.D / x.L * x.S), th = ThermalMath.Inner(a.N("ti"), a.N("te"), a.N("ri"), k), lim = t is WallType ? a.N("kw") : t is RoofType ? a.N("kr") : a.N("kf"); ks.Add((t, k));
            rows.Add(new object[] { t.Category.Name, t.Name, Math.Round(ls.Sum(x => x.D) * 1000), Math.Round(1 / k, 3), Math.Round(k, 3), Math.Round(D, 2), Math.Round(th, 1), (k <= lim ? "K 满足" : $"K 超过 {lim}") + (th <= dew ? $"；内表面低于露点 {dew:0.0} ℃，会结露" : "") + (miss.Count > 0 ? "；没对上：" + string.Join("、", miss.Distinct()) : "") });
        }
        Sheet.View(Title, $"室内露点温度 {dew:0.0} ℃。K 单位 W/(m²·K)，总热阻单位 m²·K/W。关闭后可导出每层明细。\n" + Note, new[] { "类别", "类型", "厚度 mm", "总热阻", "传热系数 K", "热惰性 D", "内表面温度 ℃", "判断" }, rows); if (a.S("p") != ps[0]) { (int Ok, List<string> Fail) r = default; c.Tx(Title, () => r = c.Each(ks.Where(x => x.K > 0), x => x.T.Name, x => { if (x.T.LookupParameter(a.S("p"))?.Set($"K={x.K:0.00}") != true) throw new KitException("参数写不进去"); })); c.Done($"写了 {r.Ok} 个类型。", r.Fail); }
        if (c.SaveFile("Excel|*.xlsx", "围护构造热工.xlsx") is { } f) Xlsx.Write(f, ("汇总", new[] { "类别", "类型", "厚度 mm", "总热阻", "传热系数 K", "热惰性 D", "内表面温度 ℃", "判断" }, rows), ("各层", new[] { "类型", "材质", "厚度 mm", "λ", "热阻" }, det));
    }

    /// <summary>材质自带热物性里的导热系数 W/(m·K)，没有返回 0。</summary>
    private static double Thermal(Document d, ElementId id)
    {
        if (d.GetElement(id) is not Material m || d.GetElement(m.ThermalAssetId) is not PropertySetElement p) return 0; var t = p.GetThermalAsset(); return t.ThermalConductivity * U.M;      // 内部单位 kg·ft/(K·s³) → W/(m·K)
    }
}
