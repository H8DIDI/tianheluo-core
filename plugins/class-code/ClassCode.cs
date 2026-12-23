using Autodesk.Revit.DB;
using KaifaTools.ClassCode;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>给构件类型或实例赋分类编码：用自己的编码表，或联网查 bSDD。</summary>
public class ClassCodeCommand : KitCommand
{
    protected override string Title => "分类编码赋值";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "编码表是两列的 CSV：编码,名称。国标 GB/T 51269、OmniClass、Uniclass 都能整理成这样用。", "用编码表自动配对（按名称找最像的，核对后写入）", "用编码表给选中的构件指定编码", "联网查 bSDD（buildingSMART 数据字典）给选中的构件指定", "检查哪些类型还没有编码"); if (m < 0) return; var types = c.Selected(e => e.Category is { CategoryType: CategoryType.Model } && e is not ElementType).ToList(); if (m is 1 or 2 && types.Count == 0) types = c.SelectedOrPick(e => e.Category is { CategoryType: CategoryType.Model }, "要指定编码的构件"); else if (types.Count == 0) types = new FilteredElementCollector(d).WhereElementIsNotElementType().Where(e => e.Category is { CategoryType: CategoryType.Model } && d.GetElement(e.GetTypeId()) is ElementType && e.get_BoundingBox(null) != null).ToList();
        var ts = types.Select(e => d.GetElement(e.GetTypeId()) as ElementType).Where(t => t != null).GroupBy(t => t!.Id.V()).Select(g => (T: g.First()!, N: g.Count())).OrderBy(x => x.T.Category?.Name, StringComparer.CurrentCulture).ThenBy(x => K.TypeName(x.T), StringComparer.CurrentCulture).ToList(); if (ts.Count == 0) throw new KitException("没有可以编码的类型。"); var ps = ts.Take(80).SelectMany(x => x.T.Parameters.Cast<Parameter>()).Where(p => p.StorageType == StorageType.String && !p.IsReadOnly).Select(p => p.Definition.Name).Distinct().OrderBy(n => n, StringComparer.CurrentCulture).ToList(); if (ps.Count == 0) throw new KitException("类型上没有能写文字的参数，先加一个共享参数。"); string def = ps.FirstOrDefault(p => p.Contains("编码") || p.IndexOf("Classification", StringComparison.OrdinalIgnoreCase) >= 0) ?? ps.FirstOrDefault(p => p is "类型注释" or "Type Comments") ?? ps[0];
        var a = new Ask(Title, "编码写在类型上，同类型的构件一起生效。部件代码（Assembly Code）受 Revit 自带的编码文件限制，请写到自己的参数里。", "class-code-" + m).Combo("p", "编码写进类型参数", ps, def); if (m != 3) a.Combo("n", "名称写进（可不选）", new[] { "不写" }.Concat(ps).ToList(), "不写"); if (m == 0) a.Num("s", "最低相似度（0–1）", 0.5, 0, 1).Bool("skip", "已经有编码的不动", true); if (m == 1) a.Text("q", "在编码表里搜（留空列全部）", ""); if (m == 2) a.Text("q", "搜索词（英文结果多，如 wall、pump）", ts[0].T.Category?.Name ?? "", true).Text("dic", "只看这些字典（名称含，可留空）", ""); if (!a.Show()) return; string Now(ElementType t) => K.Text(t.LookupParameter(a.S("p"))).Trim();
        if (m == 3) { var no = ts.Where(x => Now(x.T).Length == 0).ToList(); Sheet.View(Title, $"{ts.Count} 个类型，{no.Count} 个没有编码。双击选中它的构件。", new[] { "类别", "类型", "构件数" }, no.Select(x => new object[] { x.T.Category?.Name ?? "", K.TypeName(x.T), x.N }).ToList(), i => c.Select(types.Where(e => e.GetTypeId() == no[i].T.Id).Select(e => e.Id))); return; }
        var set = new List<(ElementType T, CodeMath.Item C)>(); if (m == 0)
        {
            string f = c.OpenFile("编码表|*.csv;*.txt", "选编码表"); var l = CodeMath.Read(Csv.Read(f), System.IO.Path.GetFileNameWithoutExtension(f)); var q = ts.Where(x => !a.B("skip") || Now(x.T).Length == 0).Select(x => { var (b, s) = CodeMath.Best(l, $"{x.T.Category?.Name} {x.T.FamilyName} {x.T.Name}"); return (x.T, x.N, B: b, S: s); }).ToList(); if (q.Count == 0) throw new KitException("都已经有编码了。"); var pk = Sheet.Pick(Title, "按名称配出来的，不一定对，请逐行核对。勾上的才写。配不上的用第二项手工指定。", new[] { "类别", "类型", "构件数", "现在的编码", "建议编码", "编码名称", "相似度" }, q.Select(x => new object[] { x.T.Category?.Name ?? "", K.TypeName(x.T), x.N, Now(x.T), x.B?.Code ?? "", x.B?.Name ?? "", Math.Round(x.S, 2) }).ToList(), "写入", i => q[i].B != null && q[i].S >= a.N("s")); if (pk is null) return; set.AddRange(pk.Where(i => q[i].B != null).Select(i => (q[i].T, q[i].B!)));
        }
        else
        {
            List<CodeMath.Item> l; if (m == 1) { string f = c.OpenFile("编码表|*.csv;*.txt", "选编码表"); l = CodeMath.Read(Csv.Read(f), System.IO.Path.GetFileNameWithoutExtension(f)); if (a.S("q").Trim() is { Length: > 0 } k) l = l.Where(x => x.Code.StartsWith(k, StringComparison.OrdinalIgnoreCase) || x.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0).ToList(); string tx = $"{ts[0].T.Category?.Name} {ts[0].T.FamilyName} {ts[0].T.Name}"; l = l.OrderByDescending(x => CodeMath.Score(x.Name, tx)).Take(2000).ToList(); }
            else { if (a.S("q").Trim().Length < 2) throw new KitException("搜索词至少两个字。"); var o = Web.GetJson("https://api.bsdd.buildingsmart.org/api/TextSearch/v1?TypeFilter=Classes&Limit=200&SearchText=" + Uri.EscapeDataString(a.S("q").Trim())); string S(object? x, string k) => Json.Get(x, k)?.ToString() ?? ""; l = (Json.Get(o, "classes") as List<object?> ?? new List<object?>()).Select(x => new CodeMath.Item { Code = S(x, "referenceCode"), Name = S(x, "name"), Uri = S(x, "uri"), Source = S(x, "dictionaryName") }).Where(x => x.Code.Length + x.Uri.Length > 0 && x.Source.IndexOf(a.S("dic").Trim(), StringComparison.OrdinalIgnoreCase) >= 0).ToList(); }
            if (l.Count == 0) throw new KitException("没有搜到。换个词试试。"); var pk = Sheet.Pick(Title, $"要给 {ts.Count} 个类型指定同一个编码：{string.Join("、", ts.Take(3).Select(x => K.TypeName(x.T)))}。请只勾一行。", new[] { "编码", "名称", "来源", "网址" }, l.Select(x => new object[] { x.Code, x.Name, x.Source, x.Uri }).ToList(), "写入", i => i == 0); if (pk is null) return; if (pk.Count != 1) throw new KitException("请只勾一行编码。"); set.AddRange(ts.Select(x => (x.T, l[pk[0]])));
        }
        if (set.Count == 0) return; (int Ok, List<string> Fail) r = (0, new List<string>()); c.Tx(Title, () => r = c.Each(set, x => K.TypeName(x.T), x => { if (x.T.LookupParameter(a.S("p")) is not { IsReadOnly: false } p || !p.Set(x.C.Code.Length > 0 ? x.C.Code : x.C.Uri)) throw new KitException("编码写不进去"); if (a.S("n") != "不写" && x.T.LookupParameter(a.S("n")) is { IsReadOnly: false } q) q.Set(x.C.Name); })); c.Done($"{r.Ok} 个类型写好了编码。", r.Fail);
    }
}
