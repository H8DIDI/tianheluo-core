using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>幕墙嵌板、竖梃按类型和尺寸归类，同尺寸同编号，写进参数并出表。</summary>
public class CurtainSortCommand : KitCommand
{
    protected override string Title => "幕墙板块编号统计";
    private sealed class It { public Element E = null!; public string Type = ""; public double W, H, A; public string Key = ""; public string No = ""; }
    internal override void Run(Ctx c)
    {
        var d = c.Doc; var walls = c.Selected(e => e is Wall { CurtainGrid: not null } || e is CurtainSystem || e.Is(BuiltInCategory.OST_CurtainWallPanels, BuiltInCategory.OST_CurtainWallMullions)); int m = Menu.Show(Title, walls.Count > 0 ? "只统计选中的幕墙。" : "没有选中幕墙，统计整个项目。", "嵌板（玻璃、铝板等）", "竖梃、横梃（按类型和长度）"); if (m < 0) return;
        var ids = new HashSet<ElementId>(); foreach (var e in walls) { var gs = e is Wall w ? new[] { w.CurtainGrid } : e is CurtainSystem s ? s.CurtainGrids.Cast<CurtainGrid>() : Enumerable.Empty<CurtainGrid>(); foreach (var g in gs) foreach (var i in m == 0 ? g.GetPanelIds() : g.GetMullionIds()) ids.Add(i); if (e.Is(BuiltInCategory.OST_CurtainWallPanels, BuiltInCategory.OST_CurtainWallMullions)) ids.Add(e.Id); }
        var es = c.Cat(m == 0 ? BuiltInCategory.OST_CurtainWallPanels : BuiltInCategory.OST_CurtainWallMullions).Where(e => walls.Count == 0 || ids.Contains(e.Id)).ToList(); if (es.Count == 0) throw new KitException("没有找到" + (m == 0 ? "嵌板。" : "竖梃。"));
        var a = new Ask(Title, $"共 {es.Count} 个。同类型、尺寸相差在误差内的编同一个号，按数量从多到少排。", "curtain-sort" + m).Num("tol", "尺寸误差 mm", 1, 0.1).Text("pre", "编号前缀", m == 0 ? "BL-" : "LH-").Num("n0", "起始号", 1, 0).Combo("p", "编号写进参数", K.TextParams(es), "标记").Bool("write", "写入编号（不勾就只统计）", true); if (!a.Show()) return; double tol = a.N("tol"); var its = new List<It>(); int skip = 0;
        foreach (var e in es)
        {
            var it = new It { E = e, Type = K.TypeName(e) };
            if (m == 0) { it.W = e.Num(BuiltInParameter.CURTAIN_WALL_PANELS_WIDTH) * K.Mm; it.H = e.Num(BuiltInParameter.CURTAIN_WALL_PANELS_HEIGHT) * K.Mm; it.A = e.Num(BuiltInParameter.HOST_AREA_COMPUTED) * 0.09290304; if (it.W < 1 || it.H < 1) { skip++; continue; } } else { it.H = (e.Num(BuiltInParameter.CURVE_ELEM_LENGTH) is > 0 and var l ? l : (e as Mullion)?.LocationCurve?.Length ?? 0) * K.Mm; if (it.H < 1) { skip++; continue; } }
            // 斜切的板宽高一样但面积不同，用面积占宽高积的比例区分
            double full = it.W * it.H / 1e6; string cut = m == 0 && it.A > 0 && Math.Abs(it.A - full) / full > 0.02 ? $"异形{Math.Round(it.A, 2):0.00}" : ""; it.Key = $"{it.Type}|{Geo.RoundTo(it.W, tol):0.##}|{Geo.RoundTo(it.H, tol):0.##}|{cut}"; its.Add(it);
        }
        var gs2 = its.GroupBy(x => x.Key).OrderBy(g => g.First().Type).ThenByDescending(g => g.Count()).ToList(); int no = (int)a.N("n0"); foreach (var g in gs2) { foreach (var x in g) x.No = $"{a.S("pre")}{no:00}"; no++; } (int Ok, List<string> Fail) r = (0, new List<string>());
        if (a.B("write")) c.Tx(Title, () => r = c.Each(its, x => K.Label(x.E), x => { if (x.E.LookupParameter(a.S("p")) is not { IsReadOnly: false, StorageType: StorageType.String } q) throw new KitException($"没有「{a.S("p")}」文字参数"); q.Set(x.No); }));
        var rows = gs2.Select(g => { var f = g.First(); return m == 0 ? new object[] { f.No, f.Type, Math.Round(f.W, 1), Math.Round(f.H, 1), f.Key.EndsWith("|") ? "矩形" : "异形", g.Count(), Math.Round(g.Average(x => x.A), 3), Math.Round(g.Sum(x => x.A), 2) } : new object[] { f.No, f.Type, Math.Round(f.H, 1), g.Count(), Math.Round(g.Sum(x => x.H) / 1000, 2) }; }).ToList();
        Sheet.View(Title, $"{its.Count} 个，归成 {gs2.Count} 种。" + (a.B("write") ? $"编号写入 {r.Ok} 个" + (r.Fail.Count > 0 ? $"，失败 {r.Fail.Count} 个（{r.Fail[0]}）" : "") + "，可 Ctrl+Z 撤销。" : "没有写入。") + (skip > 0 ? $"有 {skip} 个读不到尺寸，没有统计。" : "") + " 双击一行选中这一种。", m == 0 ? new[] { "编号", "类型", "宽 mm", "高 mm", "形状", "数量", "单块 m²", "合计 m²" } : new[] { "编号", "类型", "长 mm", "数量", "合计 m" }, rows, i => c.Select(gs2[i].Select(x => x.E.Id)));
    }
}
