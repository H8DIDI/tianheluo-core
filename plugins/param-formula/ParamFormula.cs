using System.Reflection;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.ParamFormula;

namespace KaifaTools.Commands;

/// <summary>写公式算出每个构件的参数值，先列表预览再写回。</summary>
public class ParamFormulaCommand : KitCommand
{
    protected override string Title => "参数公式计算";
    private static readonly string[] Extra = { "ID", "GUID", "类别", "族", "类型", "楼层", "工作集", "序号", "日期", "创建人", "修改人" };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var es = c.SelectedOrPick(e => e.Category != null && e is not ElementType, "要计算的构件"); var ns = es.Take(60).SelectMany(e => e.Parameters.Cast<Parameter>()).Select(p => p.Definition.Name).Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList(); var wr = es.Take(60).SelectMany(e => e.Parameters.Cast<Parameter>()).Where(p => !p.IsReadOnly && p.StorageType is StorageType.String or StorageType.Double or StorageType.Integer).Select(p => p.Definition.Name).Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList(); if (wr.Count == 0) throw new KitException("这些构件没有能写的参数。");
        var a = new Ask(Title, $"{es.Count} 个构件。参数写在大括号里，文字加引号，例如：\n{{长度}}/1000*2.5    if({{宽度}}>300, \"大\", \"小\")    {{楼层}} & \"-\" & pad({{序号}}, 3)\n带单位的参数按项目里显示的单位取数。", "param-formula").Memo("f", "公式", "{长度} / 1000", 3).Combo("t", "写进参数", wr, wr.Contains("注释") ? "注释" : wr[0]).Choice("o", "{序号} 的顺序", new[] { "选择顺序", "从左到右、从上到下", "按楼层再按位置", "按类型再按位置" }).Bool("skip", "已经有值的不改", false).Combo("see", "可用参数（只供查看和复制）", Extra.Concat(ns).Select(n => "{" + n + "}").ToList(), "", false).Combo("fn", "可用函数（只供查看和复制）", Formula.Functions, "", false); if (!a.Show()) return; string f = a.S("f").Trim(); if (f.Length == 0) throw new KitException("公式是空的。"); foreach (var n in Formula.Names(f)) if (!Extra.Contains(n) && !es.Any(e => Find(e, n) != null)) throw new KitException($"这些构件都没有「{n}」这个参数。");
        XYZ At(Element e) => e.Location is LocationPoint p ? p.Point : e.get_BoundingBox(null) is { } b ? (b.Min + b.Max) / 2 : XYZ.Zero; string Lv(Element e) => (d.GetElement(e.LevelId) as Level ?? d.GetElement(e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as Level ?? d.GetElement(e.get_Parameter(BuiltInParameter.RBS_START_LEVEL_PARAM)?.AsElementId() ?? ElementId.InvalidElementId) as Level)?.Name ?? ""; if (a.I("o") > 0) { var q = es.Select(e => (e, p: At(e))); es = (a.I("o") switch { 2 => q.OrderBy(x => Math.Round(x.p.Z)), 3 => q.OrderBy(x => K.TypeName(x.e), StringComparer.Ordinal), _ => q.OrderBy(_ => 0) }).ThenBy(x => Math.Round(-x.p.Y / 3)).ThenBy(x => x.p.X).Select(x => x.e).ToList(); }
        var rows = new List<object[]>(); var vals = new object?[es.Count]; for (int i = 0; i < es.Count; i++)
        {
            var e = es[i]; var tp = e.LookupParameter(a.S("t")); string old = tp is null ? "" : K.Text(tp), now, note = ""; object Get(string n) { switch (n) { case "ID": return e.Id.V().ToString(); case "GUID": return e.UniqueId; case "类别": return e.Category!.Name; case "族": return (d.GetElement(e.GetTypeId()) as ElementType)?.FamilyName ?? ""; case "类型": return d.GetElement(e.GetTypeId())?.Name ?? e.Name; case "楼层": return Lv(e); case "序号": return (double)(i + 1); case "日期": return DateTime.Today.ToString("yyyy-MM-dd"); case "工作集": return d.IsWorkshared ? d.GetWorksetTable().GetWorkset(e.WorksetId)?.Name ?? "" : ""; case "创建人": return d.IsWorkshared ? WorksharingUtils.GetWorksharingTooltipInfo(d, e.Id).Creator : ""; case "修改人": return d.IsWorkshared ? WorksharingUtils.GetWorksharingTooltipInfo(d, e.Id).LastChangedBy : ""; } return Value(Find(e, n)); }
            try { if (tp is null) throw new KitException("没有目标参数"); if (tp.IsReadOnly) throw new KitException("目标参数是只读的"); if (a.B("skip") && old.Length > 0 && !(tp.StorageType != StorageType.String && Formula.Num(Value(tp)) == 0)) { rows.Add(new object[] { K.Label(e), old, old, "已有值，不改" }); continue; } var v = Formula.Eval(f, Get); if (tp.StorageType != StorageType.String) v = Formula.Num(v); vals[i] = v; now = Formula.Txt(v); if (now == old) { vals[i] = null; note = "没有变化"; } } catch (KitException ex) { now = ""; note = ex.Message; } rows.Add(new object[] { K.Label(e), old, now, note });
        }
        int bad = rows.Count(r => vals[rows.IndexOf(r)] is null); var pick = Sheet.Pick(Title, $"公式：{f}\n{vals.Count(v => v != null)} 个要写进「{a.S("t")}」" + (bad > 0 ? $"，{bad} 个不写（看说明列）。" : "。"), new[] { "构件", "现在的值", "新的值", "说明" }, rows, "写入", i => vals[i] != null); if (pick is null) return; (int Ok, List<string> Fail) r2 = (0, new List<string>());
        c.Tx(Title, () => r2 = c.Each(pick.Where(i => vals[i] != null), i => K.Label(es[i]), i => { var p = es[i].LookupParameter(a.S("t")); if (!Put(p, vals[i]!)) throw new KitException("参数不接受这个值"); })); c.Done($"写好了 {r2.Ok} 个构件。", r2.Fail);
    }

    private static Parameter? Find(Element e, string n) => e.LookupParameter(n) ?? e.Document.GetElement(e.GetTypeId())?.LookupParameter(n);
    /// <summary>参数值：长度等按项目显示单位换成数字。</summary>
    private static object Value(Parameter? p) { if (p is null || !p.HasValue) return ""; switch (p.StorageType) { case StorageType.Double: return Units(p) is { } u ? (double)u.From.Invoke(null, new[] { p.AsDouble(), u.Unit })! : p.AsDouble(); case StorageType.Integer: { string s = p.AsValueString() ?? ""; return Csv.Num(s, out _) || s.Length == 0 ? (double)p.AsInteger() : s; } default: return K.Text(p); } }
    private static bool Put(Parameter p, object v) => p.StorageType switch { StorageType.String => p.Set(Formula.Txt(v)), StorageType.Integer => p.Set((int)Math.Round(Formula.Num(v))), StorageType.Double => p.Set(Units(p) is { } u ? (double)u.To.Invoke(null, new[] { Formula.Num(v), u.Unit })! : Formula.Num(v)), _ => false };
    /// <summary>参数的显示单位：2021 起是 GetUnitTypeId，之前是 DisplayUnitType。没有单位的数返回 null。</summary>
    private static (object Unit, MethodInfo From, MethodInfo To)? Units(Parameter p)
    {
        object? u; try { u = typeof(Parameter).GetMethod("GetUnitTypeId")?.Invoke(p, null) ?? typeof(Parameter).GetProperty("DisplayUnitType")?.GetValue(p); } catch (TargetInvocationException) { return null; } if (u is null) return null; MethodInfo M(string n) => typeof(UnitUtils).GetMethod(n, new[] { typeof(double), u.GetType() })!; return M("ConvertFromInternalUnits") is { } a && M("ConvertToInternalUnits") is { } b ? (u, a, b) : null;
    }
}
