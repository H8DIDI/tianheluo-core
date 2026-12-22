using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using KaifaTools.CircuitKit;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>电气回路批量处理：选中设备建回路、回路换箱、设备统计写进回路、画导线、选回路设备。</summary>
public class CircuitKitCommand : KitCommand
{
    protected override string Title => "电气回路批量工具";

    internal override void Run(Ctx c)
    {
        switch (Menu.Show(Title, "先选中设备或配电箱，只处理相关的回路；什么都不选就是全部回路。", "给选中的设备建回路并接到配电箱", "把回路换到另一个配电箱", "把回路里的设备种类和数量写进回路参数", "在平面图上画设备之间的导线", "选中回路里的全部设备"))
        {
            case 0: Create(c); break;
            case 1: Move(c); break;
            case 2: Count(c); break;
            case 3: Wires(c); break;
            case 4: { var s = Pick(c, "选中设备"); if (s != null) c.Select(s.SelectMany(Loads).Select(e => e.Id).Distinct()); break; }
        }
    }

    private static List<FamilyInstance> Panels(Ctx c)
    {
        var r = c.Cat(BuiltInCategory.OST_ElectricalEquipment).OfType<FamilyInstance>().Where(p => p.MEPModel is ElectricalEquipment).OrderBy(PanelName, StringComparer.CurrentCulture).ToList();
        return r.Count > 0 ? r : throw new KitException("项目里没有配电箱（电气设备）。");
    }
    private static string PanelName(Element p) => p.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME)?.AsString() is { Length: > 0 } s ? s : $"{p.Name}（{p.Id.V()}）";
    private static List<Element> Loads(ElectricalSystem s) => s.Elements.Cast<Element>().ToList();
    private static string Num(ElectricalSystem s) => s.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)?.AsString() ?? "";
    private static string LoadName(ElectricalSystem s) => s.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME)?.AsString() ?? "";

    /// <summary>选中设备相关的回路（没选就是全部），再让用户勾。</summary>
    private List<ElectricalSystem>? Pick(Ctx c, string ok)
    {
        var sel = new HashSet<long>(c.Selected().Select(e => e.Id.V()));
        var all = c.All<ElectricalSystem>().Where(s => sel.Count == 0 || sel.Contains(s.Id.V()) || s.BaseEquipment is { } b && sel.Contains(b.Id.V()) || Loads(s).Any(e => sel.Contains(e.Id.V())))
            .OrderBy(s => s.PanelName ?? "", StringComparer.CurrentCulture).ThenBy(s => Num(s).PadLeft(8)).ToList();
        if (all.Count == 0) throw new KitException(sel.Count == 0 ? "项目里没有电气回路。" : "选中的构件不在任何回路里。");
        var rows = all.Select(s => new object[] { s.BaseEquipment is null ? "（没接配电箱）" : s.PanelName, Num(s), LoadName(s), s.Elements.Size }).ToList();
        var ix = Sheet.Pick(Title, $"{all.Count} 条回路，勾选要处理的。", new[] { "配电箱", "回路号", "负荷名称", "设备数" }, rows, ok);
        return ix is null || ix.Count == 0 ? null : ix.Select(i => all[i]).ToList();
    }

    private static Connector? Free(Element e) => Mep.Cons(e).FirstOrDefault(k => k.Domain == Domain.DomainElectrical && k.ConnectorType == ConnectorType.End && !k.IsConnected);

    private void Create(Ctx c)
    {
        var ds = c.SelectedOrPick(e => e is FamilyInstance && Mep.Cons(e).Any(k => k.Domain == Domain.DomainElectrical), "要接回路的灯具、插座等设备");
        var used = new HashSet<long>(c.All<ElectricalSystem>().SelectMany(Loads).Select(e => e.Id.V()));
        var free = ds.Where(e => !used.Contains(e.Id.V()) && e.Location is LocationPoint).ToList();
        if (free.Count == 0) throw new KitException("选中的设备都已经在回路里了，或者没有插入点。");
        var ps = Panels(c);
        var a = new Ask(Title, $"{free.Count} 个设备可以接回路" + (free.Count < ds.Count ? $"，另外 {ds.Count - free.Count} 个已经有回路或没有插入点，跳过" : "") + "。电压、相数不一致的设备不能进同一条回路，会提示出来。", "circuit-kit-new")
            .Choice("g", "分组", new[] { "全部接成一条回路", "每条回路最多几个设备（按位置就近分）", "按族类型分开" }).Num("n", "每条最多设备数", 10, 1, 500)
            .Choice("p", "接到配电箱", new[] { "先不接" }.Concat(ps.Select(PanelName)).ToList()).Text("name", "负荷名称（可空）");
        if (!a.Show()) return;
        var pts = free.Select(e => ((LocationPoint)e.Location).Point).Select(p => new P2(p.X, p.Y)).ToList();
        var groups = a.I("g") switch
        {
            0 => new List<List<Element>> { free },
            1 => CircuitMath.Split(pts, (int)a.N("n"), K.Ft(3000)).Select(g => g.Select(i => free[i]).ToList()).ToList(),
            _ => free.GroupBy(e => e.GetTypeId().V()).Select(g => g.ToList()).ToList()
        };
        var made = new List<string>(); (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(groups, g => $"{K.TypeName(g[0])} 等 {g.Count} 个", g =>
        {
            var s = ElectricalSystem.Create(c.Doc, g.Select(e => e.Id).ToList(), ElectricalSystemType.PowerCircuit) ?? throw new KitException("设备的电压或相数对不上，建不了回路");
            if (a.I("p") > 0) s.SelectPanel(ps[a.I("p") - 1]);
            if (a.S("name") != "") s.Set(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME, a.S("name"));
            c.Doc.Regenerate(); made.Add($"{(a.I("p") > 0 ? s.PanelName + " " : "")}{Num(s)}（{g.Count} 个）");
        }));
        c.Done($"建了 {r.Ok} 条回路。" + (made.Count > 0 ? "\n" + string.Join("\n", made.Take(12)) + (made.Count > 12 ? "\n……" : "") : ""), r.Fail);
    }

    private void Move(Ctx c)
    {
        var s = Pick(c, "下一步"); if (s is null) return; var ps = Panels(c);
        var a = new Ask(Title, $"{s.Count} 条回路换到新的配电箱。电压制式不合适、或者箱里没有空位时，那一条保持原样。", "circuit-kit-move").Choice("p", "新配电箱", ps.Select(PanelName).ToList()); if (!a.Show()) return;
        var to = ps[a.I("p")]; var log = new List<object[]>(); var fail = new List<string>();
        c.Tx(Title, () => fail = c.Each(s, x => $"{x.PanelName} {Num(x)}", x => { string o = $"{x.PanelName} {Num(x)}"; if (x.BaseEquipment?.Id == to.Id) throw new KitException("已经在这个箱里"); if (Loads(x).Any(e => e.Id == to.Id)) throw new KitException("这条回路本身就是给新配电箱供电的"); x.SelectPanel(to); c.Doc.Regenerate(); log.Add(new object[] { o, $"{x.PanelName} {Num(x)}", LoadName(x) }); }).Fail);
        Sheet.View(Title, $"换了 {log.Count} 条。" + (fail.Count > 0 ? "没换成：" + string.Join("；", fail.Take(5)) : "回路号由 Revit 按空位重新分配，核对一下。"), new[] { "原来", "现在", "负荷名称" }, log);
    }

    private void Count(Ctx c)
    {
        var s = Pick(c, "下一步"); if (s is null) return; var ns = K.TextParams(s); if (ns.Count == 0) throw new KitException("回路上没有能写文字的参数。");
        var a = new Ask(Title, "把每条回路里的设备统计成「双管灯×8、开关×2」这样的文字。", "circuit-kit-count").Choice("by", "名称取", new[] { "族名称", "类型名称", "类别名称" }).Combo("p", "写进回路参数", ns, ns.Contains("注释") ? "注释" : ns[0]).Bool("over", "已有内容也覆盖", false); if (!a.Show()) return;
        var rows = new List<object[]>(); int skip = 0;
        c.Tx(Title, () =>
        {
            foreach (var x in s)
            {
                string t = CircuitMath.Count(Loads(x).Select(e => a.I("by") == 0 ? (e as FamilyInstance)?.Symbol.FamilyName ?? e.Name : a.I("by") == 1 ? e.Name : e.Category?.Name ?? "其他")); var p = x.LookupParameter(a.S("p"));
                if (p is null || p.IsReadOnly || !a.B("over") && !string.IsNullOrEmpty(p.AsString()) && p.AsString() != t) { skip++; continue; } p.Set(t); rows.Add(new object[] { x.PanelName ?? "", Num(x), t });
            }
        });
        Sheet.View(Title, $"写了 {rows.Count} 条回路。" + (skip > 0 ? $"有 {skip} 条已有别的内容或参数只读，没动。" : ""), new[] { "配电箱", "回路号", "设备" }, rows);
    }

    private void Wires(Ctx c)
    {
        if (c.View is not ViewPlan v) throw new KitException("请先打开平面图或天花板平面图。"); var types = c.Types<WireType>(); if (types.Count == 0) throw new KitException("项目里没有导线类型。");
        var s = Pick(c, "下一步"); if (s is null) return;
        var a = new Ask(Title, "从离配电箱最近的设备开始，依次连到下一个最近的设备。只连当前视图里看得见的设备。", "circuit-kit-wire").Choice("t", "导线类型", types.Select(t => t.Name).ToList()).Choice("k", "形状", new[] { "圆弧", "直线" }).Num("b", "圆弧鼓出（占两端距离的 %）", 15, 1, 50).Bool("home", "配电箱在本视图里时，也连到配电箱", false); if (!a.Show()) return;
        var seen = new HashSet<long>(new FilteredElementCollector(c.Doc, v.Id).OfClass(typeof(FamilyInstance)).ToElementIds().Select(i => i.V())); int n = 0, few = 0; (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(s, x => $"{x.PanelName} {Num(x)}", x =>
        {
            var ks = Loads(x).Where(e => seen.Contains(e.Id.V())).Select(e => Mep.Cons(e).FirstOrDefault(k => k.Domain == Domain.DomainElectrical && k.ConnectorType == ConnectorType.End)).Where(k => k != null).Select(k => k!).ToList();
            var pc = x.BaseEquipment is { } b && seen.Contains(b.Id.V()) ? Mep.Cons(b).FirstOrDefault(k => k.Domain == Domain.DomainElectrical) : null; bool home = a.B("home") && pc != null; if (ks.Count + (home ? 1 : 0) < 2) { few++; return; }
            var pts = ks.Select(k => new P2(k.Origin.X, k.Origin.Y)).ToList(); P2 st = pc != null ? new P2(pc.Origin.X, pc.Origin.Y) : pts.OrderBy(p => p.X - p.Y).First(); var line = CircuitMath.Chain(st, pts).Select(i => ks[i]).ToList(); if (home) line.Insert(0, pc!);
            for (int i = 1; i < line.Count; i++)
            {
                XYZ p = line[i - 1].Origin, q = line[i].Origin; P2 p2 = new P2(p.X, p.Y), q2 = new P2(q.X, q.Y); if ((q2 - p2).Len < K.Ft(20)) continue; var m = CircuitMath.Mid(p2, q2, a.I("k") == 0 ? a.N("b") / 100 : 0); var mid = a.I("k") == 0 ? new List<XYZ> { new XYZ(m.X, m.Y, p.Z) } : new List<XYZ>();
                Wire.Create(c.Doc, types[a.I("t")].Id, v.Id, a.I("k") == 0 ? WiringType.Arc : WiringType.Chamfer, mid, line[i - 1], line[i]); n++;
            }
        }));
        c.Done($"画了 {n} 根导线。" + (few > 0 ? $"\n有 {few} 条回路在本视图里不到两个设备，没有画。" : ""), r.Fail);
    }
}
