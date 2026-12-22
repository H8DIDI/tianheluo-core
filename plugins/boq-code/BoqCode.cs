using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.BoqCode;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>用自己的清单表给构件挂编码，按编码汇总工程量。</summary>
public class BoqCodeCommand : KitCommand
{
    protected override string Title => "清单编码挂接";
    private sealed class El { public Element E = null!; public string Cat = "", Type = "", Mat = "", Level = ""; public Item? I; }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "清单表由你提供（CSV），一行一条：编码、名称、单位，加上对应哪些构件。插件不内置任何清单或定额。", "按清单表挂编码、出工程量", "存一份清单表模板（按本项目的类型填好）"); if (m < 0) return; var d = c.Doc; var sel = c.Selected(Use); var es = sel.Count > 0 ? sel : new FilteredElementCollector(d).WhereElementIsNotElementType().Where(Use).ToList(); if (es.Count == 0) throw new KitException("没有可以算量的构件。");
        if (m == 1) { Template(c, es); return; } string path = c.OpenFile("CSV 表格|*.csv;*.txt", "清单表"); var items = BoqMath.Parse(Csv.Read(path)); var mats = new Dictionary<long, string>(); string Mat(Element e) { long k = e.GetTypeId().V(); if (e is not FamilyInstance && mats.TryGetValue(k, out var s)) return s; return mats[k] = string.Join(" ", e.GetMaterialIds(false).Select(i => d.GetElement(i)?.Name ?? "")); }
        var ls = es.Select(e => new El { E = e, Cat = e.Category.Name, Type = K.TypeName(e), Mat = Mat(e), Level = Lv(e) }).ToList(); foreach (var l in ls) l.I = BoqMath.Find(items, l.Cat, l.Type, l.Mat, l.Level); var ns = new[] { "（不写）" }.Concat(K.TextParams(ls.GroupBy(l => l.E.GetTypeId().V()).Select(g => g.First().E))).ToList(); int def = Math.Max(0, ns.FindIndex(n => n.Contains("清单编码") || n == "编码")); int hit = ls.Count(l => l.I != null); if (hit == 0) throw new KitException("没有一个构件对得上清单表。请看一下「类别」列是不是 Revit 里显示的类别名称，例如：" + string.Join("、", ls.Select(l => l.Cat).Distinct().Take(8)));
        var a = new Ask(Title, $"{ls.Count} 个构件，{hit} 个对上了清单，{ls.Count - hit} 个没对上。", "boq-code").Combo("p", "编码写进实例参数", ns, ns[def]).Combo("pn", "名称写进实例参数", ns, ns[0]).Bool("over", "已有内容也覆盖", true).Bool("lv", "汇总时按楼层分开", false).Num("den", "按重量计的密度 kg/m³", 7850, 1); if (!a.Show()) return; int n = 0, skip = 0;
        if (a.S("p") != ns[0] || a.S("pn") != ns[0]) c.Tx(Title, () => { foreach (var l in ls.Where(l => l.I != null)) foreach (var (key, val) in new[] { (a.S("p"), l.I!.Code), (a.S("pn"), l.I!.Name) }) { if (key == ns[0]) continue; var p = l.E.LookupParameter(key); if (p is null || p.IsReadOnly || p.StorageType != StorageType.String || !a.B("over") && !string.IsNullOrEmpty(p.AsString())) { skip++; continue; } p.Set(val); n++; } });
        double den = a.N("den"); var zero = new List<object[]>(); double Q(El l) { double k = l.I!.Factor, v = Qty(l.E, BoqMath.Kind(l.I.Unit), den); if (v <= 0) zero.Add(new object[] { l.I.Code, l.E.Id.V(), l.Cat, l.Type, "读不到「" + l.I.Unit + "」的量" }); return v * k; }
        var rows = ls.Where(l => l.I != null).GroupBy(l => (l.I!.Row, L: a.B("lv") ? l.Level : "")).OrderBy(g => g.Key.Row).ThenBy(g => g.Key.L, StringComparer.CurrentCulture).Select(g => { var i = g.First().I!; return new object[] { i.Code, i.Name, string.Join("；", g.Select(l => l.Type).Distinct().Take(6)), i.Unit == "" ? "个" : i.Unit, Math.Round(g.Sum(Q), 3), g.Count(), g.Key.L }; }).ToList(); var none = ls.Where(l => l.I is null).GroupBy(l => (l.Cat, l.Type)).OrderBy(g => g.Key.Cat).Select(g => new object[] { g.Key.Cat, g.Key.Type, g.Count() }).ToList(); var head = new[] { "编码", "名称", "对应的类型", "单位", "工程量", "构件数", "楼层" };
        Sheet.View(Title, $"{rows.Count} 行清单。" + (n > 0 ? $"写了 {n} 处参数。" : "") + (skip > 0 ? $"{skip} 处写不进去。" : "") + (none.Count > 0 ? $"{none.Count} 种类型没对上清单，见 Excel 的「没对上」表。" : "") + (zero.Count > 0 ? $"{zero.Count} 个构件读不到量。" : "") + "关闭后可导出 Excel。", head, rows); if (c.SaveFile("Excel|*.xlsx", "清单工程量.xlsx") is { } f) { Xlsx.Write(f, ("清单工程量", head, rows), ("没对上", new[] { "类别", "类型", "构件数" }, none), ("读不到量", new[] { "编码", "构件 ID", "类别", "类型", "原因" }, zero)); c.Say("已导出：\n" + f); }
    }

    private static bool Use(Element e) => e.Category is { CategoryType: CategoryType.Model } && !(e.Category.Parent != null && e is not FamilyInstance) && e.GetTypeId() != ElementId.InvalidElementId && e is not (RevitLinkInstance or ImportInstance or Group or CurveElement or MEPSystem) && !e.Is(BuiltInCategory.OST_Cameras, BuiltInCategory.OST_Lines, BuiltInCategory.OST_RoomSeparationLines) && e.get_BoundingBox(null) != null;
    private static string Lv(Element e) { var d = e.Document; foreach (var b in new[] { BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM, BuiltInParameter.FAMILY_LEVEL_PARAM, BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, BuiltInParameter.WALL_BASE_CONSTRAINT, BuiltInParameter.RBS_START_LEVEL_PARAM }) if (e.get_Parameter(b)?.AsElementId() is { } i && d.GetElement(i) is Level l) return l.Name; return d.GetElement(e.LevelId)?.Name ?? ""; }

    /// <summary>构件自己的量：先读 Revit 算好的参数，没有再从实体算。</summary>
    private static double Qty(Element e, int kind, double den)
    {
        double Vol() => (e.Num(BuiltInParameter.HOST_VOLUME_COMPUTED) is > 0 and var v ? v : K.Solids(e).Sum(s => s.Volume)) * 0.028316846592;
        switch (kind)
        {
            case 0: return Vol(); case 3: return 1; case 4: return Vol() * den; case 5: return Vol() * den / 1000;
            case 1: if (e.Num(BuiltInParameter.HOST_AREA_COMPUTED) is > 0 and var ar) return ar * 0.09290304; if (e is FamilyInstance { Symbol: { } s } f) { double w = K.LenMm(f, "宽度", "Width", "粗略宽度") ?? 0, h = K.LenMm(f, "高度", "Height", "粗略高度") ?? 0; if (w > 0 && h > 0 && e.Is(BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows)) return w * h / 1e6; } if (e.Num(BuiltInParameter.RBS_CURVE_SURFACE_AREA) is > 0 and var su) return su * 0.09290304; return 0;
            default: foreach (var b in new[] { BuiltInParameter.STRUCTURAL_FRAME_CUT_LENGTH, BuiltInParameter.CURVE_ELEM_LENGTH, BuiltInParameter.INSTANCE_LENGTH_PARAM }) if (e.Num(b) is > 0 and var l) return l * 0.3048; return 0;
        }
    }

    private void Template(Ctx c, List<Element> es)
    {
        string? f = c.SaveFile("CSV 表格|*.csv", "清单表模板.csv"); if (f is null) return; string Unit(Element e) => e.Is(BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows) ? "樘" : e.Num(BuiltInParameter.HOST_VOLUME_COMPUTED) > 0 ? "m3" : e.Num(BuiltInParameter.CURVE_ELEM_LENGTH) > 0 ? "m" : "个"; string E(string s) => "\"" + s.Replace("\"", "\"\"") + "\""; var s2 = new StringBuilder(string.Join(",", BoqMath.Head) + "\r\n"); int n = 0;
        foreach (var g in es.GroupBy(e => (C: e.Category.Name, T: K.TypeName(e))).OrderBy(g => g.Key.C, StringComparer.CurrentCulture).ThenBy(g => g.Key.T, StringComparer.CurrentCulture)) { s2.Append(string.Join(",", new[] { "", "", Unit(g.First()), g.Key.C, g.Key.T, "", "", "1" }.Select(E))).Append("\r\n"); n++; } File.WriteAllText(f, s2.ToString(), new UTF8Encoding(true)); c.Say($"存好了，{n} 种类型各一行。\n用 Excel 打开，填上编码和名称；不用的行删掉，编码空着的行不起作用。「类型包含」可以改短，用 | 隔开几个关键字，例如 C30|C35。\n{f}");
    }
}
