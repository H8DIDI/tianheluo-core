using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SizeTypes;

namespace KaifaTools.Commands;

/// <summary>按尺寸清单批量新建族类型（梁、柱、基础、门窗等）和墙、楼板厚度类型。</summary>
public class SizeTypesCommand : KitCommand
{
    protected override string Title => "截面类型批量建";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; var fams = c.All<FamilySymbol>().Where(s => s.Category is { CategoryType: CategoryType.Model }).GroupBy(s => s.Family.Id).Select(g => g.OrderBy(s => s.Name).First()).OrderBy(s => s.Category.Name + s.FamilyName, StringComparer.CurrentCulture).ToList(); var walls = c.Types<WallType>().Where(t => t.Kind == WallKind.Basic).Cast<HostObjAttributes>().ToList(); var floors = c.Types<FloorType>().Cast<HostObjAttributes>().ToList();
        var sel = c.Selected().Select(e => d.GetElement(e.GetTypeId())).OfType<ElementType>().FirstOrDefault(); int def = sel is FamilySymbol fs ? fams.FindIndex(f => f.Family.Id == fs.Family.Id) : -1;
        int m = def >= 0 ? 0 : sel is WallType ? 1 : sel is FloorType ? 2 : Menu.Show(Title, "建哪种类型？（先选中一个构件再运行，会直接用它的族）", "可载入族：梁、柱、基础、门窗等", "墙厚度", "楼板厚度"); if (m < 0) return; if (m > 0) { Layers(c, m == 1 ? walls : floors, sel as HostObjAttributes); return; }
        if (fams.Count == 0) throw new KitException("项目里没有可载入族。"); var a = new Ask(Title, "先选族。下一步选哪些参数是截面尺寸。", "size-types-fam").Choice("f", "族", fams.Select(s => $"{s.Category.Name}：{s.FamilyName}").ToList(), Math.Max(0, def)); if (def < 0) { if (!a.Show()) return; def = a.I("f"); }
        var fam = fams[def].Family; var types = fam.GetFamilySymbolIds().Select(i => (FamilySymbol)d.GetElement(i)).OrderBy(s => s.Name, StringComparer.CurrentCulture).ToList(); var ps = types[0].Parameters.Cast<Parameter>().Where(p => p.StorageType == StorageType.Double && !p.IsReadOnly && p.AsDouble() > K.Ft(1) && IsLen(types[0], p)).Select(p => p.Definition.Name).Distinct().ToList(); if (ps.Count == 0) throw new KitException("这个族没有能改的长度类型参数。");
        string Def(int i, params string[] n) => n.FirstOrDefault(ps.Contains) ?? (i < ps.Count ? ps[i] : ps[0]); var none = new List<string> { "（不用）" }; none.AddRange(ps); int D(string s) => none.IndexOf(s);
        var b = new Ask(Title, $"族「{fam.Name}」，现有 {types.Count} 个类型。尺寸每行一个，如 300x600；也可以写范围 200~400/50x500~800/100，会展开成全部组合。", "size-types-" + fam.Name).Choice("t", "以哪个类型为样板", types.Select(t => t.Name).ToList(), Math.Max(0, sel is null ? 0 : types.FindIndex(t => t.Id == sel.Id)))
            .Choice("p1", "第 1 个数对应参数", none, D(Def(0, "b", "宽度", "Width", "直径"))).Choice("p2", "第 2 个数对应参数", none, ps.Count > 1 ? D(Def(1, "h", "高度", "Height", "长度", "Length", "深度")) : 0).Choice("p3", "第 3 个数对应参数", none, 0).Memo("s", "尺寸 mm", "300x600\n300x700", 8).Text("n", "类型名称（{1}{2}{3} 是各个数）", "{1}x{2}", true); if (!b.Show()) return;
        var use = new[] { "p1", "p2", "p3" }.Select(b.I).TakeWhile(i => i > 0).Select(i => none[i]).ToList(); if (use.Count == 0) throw new KitException("至少选一个尺寸参数。"); if (use.Distinct().Count() < use.Count) throw new KitException("同一个参数选了两次。"); var sizes = SizeMath.Parse(b.S("s"), use.Count); Go(c, sizes, b.S("n"), new HashSet<string>(types.Select(t => t.Name)), (v, n) => { var t = (FamilySymbol)types[b.I("t")].Duplicate(n); for (int i = 0; i < use.Count; i++) if (t.LookupParameter(use[i]) is not { IsReadOnly: false } p || !p.Set(K.Ft(v[i]))) throw new KitException($"写不了「{use[i]}」"); }, use.ToArray());
    }

    private static bool IsLen(Element e, Parameter p)      // 长度参数：显示值换算成毫米后和内部值一致。避开按年份变化的单位接口
    {
        string s = p.AsValueString() ?? ""; var m = System.Text.RegularExpressions.Regex.Match(s.Replace(",", ""), @"^-?\d+(\.\d+)?"); if (!m.Success) return s.Contains("'") || s.Contains("\""); double v = double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture), mm = p.AsDouble() * K.Mm; return new[] { 1, 10, 1000, 304.8, 25.4 }.Any(k => Math.Abs(v * k - mm) <= Math.Max(0.6 * k * (m.Value.Contains(".") ? 0.1 : 1), 0.01));
    }

    private void Go(Ctx c, List<double[]> sizes, string pat, HashSet<string> used, Action<double[], string> make, string[] heads)
    {
        var rows = sizes.Select(v => (V: v, N: SizeMath.Name(pat, v))).ToList(); if (rows.Select(r => r.N).Distinct().Count() < rows.Count) throw new KitException("有重名，请在名称里把每个尺寸都写上，例如 {1}x{2}。"); foreach (char ch in "\\:{}[]|;<>?`~") if (rows.Any(r => r.N.Contains(ch))) throw new KitException($"名称里不能有「{ch}」。");
        var keep = Sheet.Pick(Title, "请核对。名称已存在的默认不勾选，勾上也会跳过。", new[] { "名称" }.Concat(heads).Concat(new[] { "状态" }).ToArray(), rows.Select(r => new object[] { r.N }.Concat(r.V.Cast<object>()).Concat(new object[] { used.Contains(r.N) ? "已有" : "新建" }).ToArray()).ToList(), "新建", i => !used.Contains(rows[i].N)); if (keep is null) return; var todo = keep.Where(i => !used.Contains(rows[i].N)).ToList(); if (todo.Count == 0) { c.Say("这些类型都已经有了。"); return; } (int Ok, List<string> Fail) q = (0, new List<string>());
        c.Tx(Title, () => q = c.Each(todo, i => rows[i].N, i => make(rows[i].V, rows[i].N))); c.Done($"新建了 {q.Ok} 个类型。", q.Fail);
    }

    private void Layers(Ctx c, List<HostObjAttributes> ts, HostObjAttributes? sel)
    {
        var b = new Ask(Title, "改的是最厚的那一层（通常是结构层），面层厚度不变。填的是总厚度。每行一个数，或写范围 100~300/50。", "size-types-layer").Choice("t", "以哪个类型为样板", ts.Select(t => t.Name).ToList(), sel is null ? 0 : Math.Max(0, ts.FindIndex(t => t.Id == sel.Id))).Memo("s", "总厚度 mm", "100\n120\n150", 6).Text("n", "类型名称（{1} 是厚度）", "厚{1}", true); if (!b.Show()) return; var src = ts[b.I("t")]; if (src.GetCompoundStructure() is null) throw new KitException("这个类型没有构造层。");
        Go(c, SizeMath.Parse(b.S("s"), 1), b.S("n"), new HashSet<string>(ts.Select(t => t.Name)), (v, n) => { var t = (HostObjAttributes)src.Duplicate(n); var cs = t.GetCompoundStructure(); int k = Enumerable.Range(0, cs.LayerCount).OrderByDescending(i => cs.GetLayerWidth(i)).First(); double w = cs.GetLayerWidth(k) + K.Ft(v[0]) - cs.GetWidth(); if (w < K.Ft(1)) throw new KitException("比面层总厚还薄"); cs.SetLayerWidth(k, w); t.SetCompoundStructure(cs); }, new[] { "总厚 mm" });
    }
}
