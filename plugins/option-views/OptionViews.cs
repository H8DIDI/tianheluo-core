using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>设计选项：对比工程量、每个选项出一套视图。</summary>
public class OptionViewsCommand : KitCommand
{
    protected override string Title => "设计选项对比出图";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var os = c.All<DesignOption>().ToList(); if (os.Count == 0) throw new KitException("项目里没有设计选项。"); string SetName(DesignOption o) => d.GetElement(o.get_Parameter(BuiltInParameter.OPTION_SET_ID)?.AsElementId() ?? ElementId.InvalidElementId)?.Name ?? "选项集"; var es = new FilteredElementCollector(d).WhereElementIsNotElementType().Where(e => e.DesignOption != null && e.Category is { CategoryType: CategoryType.Model }).ToList(); var opt = os.Select(o => (O: o, Set: SetName(o), Es: es.Where(e => e.DesignOption.Id == o.Id).ToList())).OrderBy(x => x.Set, StringComparer.CurrentCulture).ToList(); string Nm(DesignOption o) => o.Name.Trim() + (o.IsPrimary ? "（主）" : "");
        int m = Menu.Show(Title, string.Join("\n", opt.Select(x => $"{x.Set} / {Nm(x.O)}：{x.Es.Count} 个构件")), "对比各选项的工程量", "把当前视图给每个选项各复制一张", "选中某个选项里的构件"); if (m < 0) return; if (m == 2) { var pk = Sheet.Pick(Title, "勾选设计选项。", new[] { "选项集", "选项", "构件" }, opt.Select(x => new object[] { x.Set, Nm(x.O), x.Es.Count }).ToList(), "选中", _ => false); if (pk != null) c.Select(pk.SelectMany(i => opt[i].Es).Select(e => e.Id)); return; }
        if (m == 0)
        {
            double V(Element e, BuiltInParameter p) => e.get_Parameter(p) is { StorageType: StorageType.Double } q ? q.AsDouble() : 0; var rows = opt.SelectMany(x => x.Es.GroupBy(e => (e.Category.Name, T: K.TypeName(e))).Select(g => new { x.Set, O = Nm(x.O), Cat = g.Key.Name, g.Key.T, N = g.Count(), L = g.Sum(e => K.CurveOf(e)?.Length ?? 0) * K.Mm / 1000, A = g.Sum(e => V(e, BuiltInParameter.HOST_AREA_COMPUTED)) * 0.09290304, Vo = g.Sum(e => V(e, BuiltInParameter.HOST_VOLUME_COMPUTED)) * 0.028316847 })).OrderBy(r => r.Set, StringComparer.CurrentCulture).ThenBy(r => r.Cat, StringComparer.CurrentCulture).ThenBy(r => r.T, StringComparer.CurrentCulture).ToList(); var hd = new[] { "选项集", "选项", "类别", "类型", "数量", "长度 m", "面积 m²", "体积 m³" }; var data = rows.Select(r => new object[] { r.Set, r.O, r.Cat, r.T, r.N, Math.Round(r.L, 2), Math.Round(r.A, 2), Math.Round(r.Vo, 3) }).ToList(); Sheet.View(Title, "每个选项里有什么。面积、体积取自构件自己的参数，没有的是 0。", hd, data); if (c.SaveFile("Excel|*.xlsx", "设计选项对比.xlsx") is { } f) { var sum = opt.GroupBy(x => x.Set).SelectMany(g => { var ks = g.SelectMany(x => x.Es).Select(e => e.Category.Name).Distinct().OrderBy(k => k, StringComparer.CurrentCulture); return ks.Select(k => new object[] { g.Key, k, string.Join("；", g.Select(x => { var q = x.Es.Where(e => e.Category.Name == k).ToList(); return $"{Nm(x.O)} {q.Count} 个 / {q.Sum(e => V(e, BuiltInParameter.HOST_VOLUME_COMPUTED)) * 0.028316847:0.##} m³"; })) }); }); Xlsx.Write(f, ("明细", hd, data), ("按类别对比", new[] { "选项集", "类别", "各选项" }, sum)); } return;
        }
        var v = c.View; if (!v.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing) && !v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate)) throw new KitException("当前视图不能复制，先切换到平面、立面、剖面或三维视图。"); var pick = Sheet.Pick(Title, $"给「{v.Name}」复制几张，每张只显示一个选项（同一选项集里的其他选项隐藏，别的选项集照旧）。", new[] { "选项集", "选项", "构件" }, opt.Select(x => new object[] { x.Set, Nm(x.O), x.Es.Count }).ToList(), "生成视图"); if (pick is null || pick.Count == 0) return; var made = new List<View>(); (int Ok, List<string> Fail) r = (0, new List<string>()); int filt = 0;
        c.Tx(Title, () => r = c.Each(pick, i => Nm(opt[i].O), i =>
        {
            var o = opt[i]; var n = (View)d.GetElement(v.Duplicate(v.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing) ? ViewDuplicateOption.WithDetailing : ViewDuplicateOption.Duplicate)); if (n.ViewTemplateId != ElementId.InvalidElementId) n.ViewTemplateId = ElementId.InvalidElementId; string b = $"{v.Name.Trim('{', '}')} - {o.O.Name.Trim()}", q = b; for (int k = 2; made.Any(x => x.Name == q) || c.All<View>().Any(x => x.Id != n.Id && x.Name == q); k++) q = $"{b} ({k})"; n.Name = q;
            // 视图的「在选项中可见」能写就写；写不了（各年份不一样）就直接隐藏别的选项里的构件
            var p = n.get_Parameter(BuiltInParameter.VIEWER_OPTION_VISIBILITY); bool ok = false; if (p is { IsReadOnly: false, StorageType: StorageType.ElementId }) try { ok = p.Set(o.O.Id); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } if (!ok) { var hide = opt.Where(x => x.Set == o.Set && x.O.Id != o.O.Id).SelectMany(x => x.Es).Where(e => e.CanBeHidden(n)).Select(e => e.Id).ToList(); if (hide.Count > 0) n.HideElements(hide); if (!o.O.IsPrimary) throw new KitException("这个版本的 Revit 不让插件切换视图里的选项，请在视图的可见性设置里手工选"); filt++; } made.Add(n);
        })); if (made.Count > 0) c.Ui.RequestViewChange(made[0]); c.Done($"生成了 {made.Count} 张视图。" + (filt > 0 ? $"其中 {filt} 张是用隐藏构件的办法做的，后来新加的构件不会自动隐藏。" : ""), r.Fail);
    }
}
