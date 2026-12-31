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
        var ids = c.Selected().Select(e => e.Id.V()).ToList(); var ps = Panels(c); var types = c.Types<WireType>(); int first = 0;
        string why = c.View is not ViewPlan ? "画导线要先打开平面图或天花板平面图。" : types.Count == 0 ? "项目里没有导线类型。" : "";
        for (bool again = true; again;)
        {
            again = false; var seen = c.View is ViewPlan vp ? new HashSet<long>(new FilteredElementCollector(c.Doc, vp.Id).OfClass(typeof(FamilyInstance)).ToElementIds().Select(i => i.V())) : new HashSet<long>();
            var texts = K.TextParams(c.All<ElectricalSystem>().Take(50)); if (first == 0 && ids.Count == 0 && c.All<ElectricalSystem>().Any()) first = 1;
            using var b = CircuitBoard.Make(Title, first, ps.Select(PanelName).ToList(), texts, types.Select(t => t.Name).ToList(), why, (x, j) => { if (j == Job.New) Devices(c, x, ids, ps); else Circuits(c, x, j, ids); });
            b.Open = r => c.Select(j(b) == Job.New ? ((List<long>)r.Tag!).Select(EidCompat.MakeEid) : Loads(Sys(c, r)).Select(e => e.Id));
            b.Pick("去图上选设备", () => { ids = c.PickMany(e => e is FamilyInstance && Mep.Cons(e).Any(k => k.Domain == Domain.DomainElectrical), "框选灯具、插座、配电箱等，然后点选项栏的「完成」").Select(e => e.Id.V()).ToList(); first = -1; again = true; });
            b.Main("先勾选", rows => j(b) switch { Job.New => Create(c, b, rows, ps), Job.Move => Move(c, b, rows, ps), Job.Count => Count(c, b, rows), Job.Wire => Wires(c, b, rows, types, seen), _ => Pick(c, b, rows) }, rows => CircuitBoard.Button(j(b), rows.Count));
            b.Show(Owner.Me);
        }
        static Job j(KitBoard b) => (Job)b.I("job");
    }

    private static List<FamilyInstance> Panels(Ctx c)
    {
        return c.Cat(BuiltInCategory.OST_ElectricalEquipment).OfType<FamilyInstance>().Where(p => p.MEPModel is ElectricalEquipment).OrderBy(PanelName, StringComparer.CurrentCulture).ToList();
    }
    private static string PanelName(Element p) => p.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME)?.AsString() is { Length: > 0 } s ? s : $"{p.Name}（{p.Id.V()}）";
    private static List<Element> Loads(ElectricalSystem s) => s.Elements.Cast<Element>().ToList();
    private static string Num(ElectricalSystem s) => s.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)?.AsString() ?? "";
    private static string LoadName(ElectricalSystem s) => s.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME)?.AsString() ?? "";


    private static ElectricalSystem Sys(Ctx c, BoardRow r) => (ElectricalSystem)c.Doc.GetElement(EidCompat.MakeEid((long)r.Tag!));
    private static string Where(ElectricalSystem s) => s.BaseEquipment is null ? "（没接配电箱）" : s.PanelName;
    private static string Dev(Element e, int by) => by == 0 ? (e as FamilyInstance)?.Symbol.FamilyName ?? e.Name : by == 1 ? e.Name : e.Category?.Name ?? "其他";
    private static string End((int Ok, List<string> Fail) r, string text) => text + (r.Ok > 0 ? "，可以 Ctrl+Z 撤销。" : "。") + (r.Fail.Count > 0 ? $"{r.Fail.Count} 条没做成：" + string.Join("；", r.Fail.Take(3)) : "");

    // ───────── 清单 ─────────
    /// <summary>选中设备相关的回路；什么都没选就是全部。</summary>
    private static void Circuits(Ctx c, KitBoard b, Job j, List<long> ids)
    {
        var sel = new HashSet<long>(ids);
        var all = c.All<ElectricalSystem>().Select(s => (S: s, D: Loads(s))).Where(x => sel.Count == 0 || sel.Contains(x.S.Id.V()) || x.S.BaseEquipment is { } q && sel.Contains(q.Id.V()) || x.D.Any(e => sel.Contains(e.Id.V())))
            .OrderBy(x => x.S.PanelName ?? "", StringComparer.CurrentCulture).ThenBy(x => Num(x.S).PadLeft(8)).ToList(); int skip = 0;
        foreach (var (s, d) in all)
        {
            string text = CircuitMath.Count(d.Select(e => Dev(e, j == Job.Count ? b.I("by") : 0))), then = ""; bool on = true;
            if (j == Job.Move) then = b.S2("to") + "，回路号由 Revit 排";
            if (j == Job.Count) { var p = b.S("par").Length > 0 ? s.LookupParameter(b.S("par")) : null; string old = p?.AsString() ?? ""; if (p is null || p.IsReadOnly) { on = false; then = "没有这个参数或只读"; } else if (old.Length > 0 && old != text && !b.B("over")) { on = false; then = "已有：" + old; } else then = text; }
            if (!on) skip++; b.Rows.Add(new BoardRow(s.Id.V(), Where(s), Num(s), LoadName(s), d.Count, text, then) { Group = Where(s), On = on && (j != Job.Move || sel.Count > 0) });
        }
        b.Head = (sel.Count > 0 ? "选中设备相关的 " : "全部 ") + $"{all.Count} 条回路" + (skip > 0 ? $"　　{skip} 条没勾，原因在最后一列" : "");
    }

    private static void Devices(Ctx c, KitBoard b, List<long> ids, List<FamilyInstance> ps)
    {
        var ds = ids.Select(i => c.Doc.GetElement(EidCompat.MakeEid(i))).Where(e => e is FamilyInstance && !ps.Any(p => p.Id == e.Id) && Mep.Cons(e).Any(k => k.Domain == Domain.DomainElectrical)).ToList();
        var used = new HashSet<long>(c.All<ElectricalSystem>().SelectMany(Loads).Select(e => e.Id.V())); var free = ds.Where(e => !used.Contains(e.Id.V()) && e.Location is LocationPoint).ToList();
        var pts = free.Select(e => ((LocationPoint)e.Location).Point).Select(p => new P2(p.X, p.Y)).ToList();
        var gs = free.Count == 0 ? new List<List<Element>>() : b.I("g") switch { 0 => new List<List<Element>> { free }, 1 => CircuitMath.Split(pts, (int)b.N("n"), K.Ft(3000)).Select(g => g.Select(i => free[i]).ToList()).ToList(), _ => free.GroupBy(e => e.GetTypeId().V()).Select(g => g.ToList()).ToList() };
        int n = 0; foreach (var g in gs) b.Rows.Add(new BoardRow(g.Select(e => e.Id.V()).ToList(), "", "", b.S("name"), g.Count, CircuitMath.Count(g.Select(e => Dev(e, 0))), $"新回路 {++n}" + (b.I("p") > 0 ? "，接 " + b.S2("p") : "，先不接箱")));
        if (ds.Count > 0) b.Head = $"{free.Count} 个设备分成 {gs.Count} 条回路"; if (free.Count < ds.Count) b.Note = $"另外 {ds.Count - free.Count} 个已经在回路里，或没有插入点，没有列入。";
    }

    // ───────── 执行 ─────────
    private static string Create(Ctx c, KitBoard b, List<BoardRow> rows, List<FamilyInstance> ps)
    {
        (int Ok, List<string> Fail) r = default; var made = new List<string>();
        c.Tx("批量建回路", () => r = c.Each(rows, x => (string)x.V[5]!, x =>
        {
            var s = ElectricalSystem.Create(c.Doc, ((List<long>)x.Tag!).Select(EidCompat.MakeEid).ToList(), ElectricalSystemType.PowerCircuit) ?? throw new KitException("设备的电压或相数对不上，建不了回路");
            if (b.I("p") > 0) s.SelectPanel(ps[b.I("p") - 1]); if (b.S("name").Length > 0) s.Set(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME, b.S("name"));
            c.Doc.Regenerate(); made.Add($"{(b.I("p") > 0 ? s.PanelName + " " : "")}{Num(s)}");
        }));
        return End(r, $"建了 {r.Ok} 条回路" + (made.Count > 0 ? "：" + string.Join("、", made.Take(6)) + (made.Count > 6 ? "……" : "") : ""));
    }

    private static string Move(Ctx c, KitBoard b, List<BoardRow> rows, List<FamilyInstance> ps)
    {
        if (ps.Count == 0) throw new KitException("项目里没有配电箱（电气设备）。"); var to = ps[b.I("to")]; (int Ok, List<string> Fail) r = default; var log = new List<string>();
        c.Tx("回路换箱", () => r = c.Each(rows, x => $"{x.V[0]} {x.V[1]}", x => { var s = Sys(c, x); if (s.BaseEquipment?.Id == to.Id) throw new KitException("已经在这个箱里"); if (Loads(s).Any(e => e.Id == to.Id)) throw new KitException("它就是给这个配电箱供电的"); s.SelectPanel(to); c.Doc.Regenerate(); log.Add($"{x.V[0]} {x.V[1]} → {s.PanelName} {Num(s)}"); }));
        return End(r, $"换了 {r.Ok} 条" + (log.Count > 0 ? "：" + string.Join("、", log.Take(4)) + (log.Count > 4 ? "……" : "") : ""));
    }

    private static string Count(Ctx c, KitBoard b, List<BoardRow> rows)
    {
        if (b.S("par").Length == 0) throw new KitException("先在左边选写进哪个参数。"); (int Ok, List<string> Fail) r = default;
        c.Tx("设备统计写进回路", () => r = c.Each(rows, x => $"{x.V[0]} {x.V[1]}", x => { if (Sys(c, x).LookupParameter(b.S("par")) is not { IsReadOnly: false } p || !p.Set((string)x.V[4]!)) throw new KitException("参数写不进去"); }));
        return End(r, $"写了 {r.Ok} 条回路");
    }

    private static string Pick(Ctx c, KitBoard b, List<BoardRow> rows) { var ids = rows.SelectMany(r => Loads(Sys(c, r))).Select(e => e.Id).Distinct().ToList(); c.Select(ids); b.Keep = true; return $"选中了 {ids.Count} 个设备，关掉窗口就能接着改。"; }

    private static string Wires(Ctx c, KitBoard b, List<BoardRow> rows, List<WireType> types, HashSet<long> seen)
    {
        int n = 0, few = 0; (int Ok, List<string> Fail) r = default; var v = c.View; bool arc = b.I("k") == 0;
        c.Tx("画导线", () => r = c.Each(rows, x => $"{x.V[0]} {x.V[1]}", x =>
        {
            var s = Sys(c, x); static Connector? Con(Element e) => Mep.Cons(e).FirstOrDefault(k => k.Domain == Domain.DomainElectrical && k.ConnectorType == ConnectorType.End);
            var ks = Loads(s).Where(e => seen.Contains(e.Id.V())).Select(Con).Where(k => k != null).Select(k => k!).ToList(); var pc = s.BaseEquipment is { } q && seen.Contains(q.Id.V()) ? Mep.Cons(q).FirstOrDefault(k => k.Domain == Domain.DomainElectrical) : null;
            bool home = b.B("home") && pc != null; if (ks.Count + (home ? 1 : 0) < 2) { few++; return; }
            var pts = ks.Select(k => new P2(k.Origin.X, k.Origin.Y)).ToList(); P2 st = pc != null ? new P2(pc.Origin.X, pc.Origin.Y) : pts.OrderBy(p => p.X - p.Y).First(); var line = CircuitMath.Chain(st, pts).Select(i => ks[i]).ToList(); if (home) line.Insert(0, pc!);
            for (int i = 1; i < line.Count; i++)
            {
                XYZ p = line[i - 1].Origin, q2 = line[i].Origin; P2 u = new P2(p.X, p.Y), w = new P2(q2.X, q2.Y); if ((w - u).Len < K.Ft(20)) continue; var m = CircuitMath.Mid(u, w, arc ? b.N("bend") / 100 : 0);
                Wire.Create(c.Doc, types[b.I("t")].Id, v.Id, arc ? WiringType.Arc : WiringType.Chamfer, arc ? new List<XYZ> { new XYZ(m.X, m.Y, p.Z) } : new List<XYZ>(), line[i - 1], line[i]); n++;
            }
        }));
        return End(r, $"画了 {n} 根导线") + (few > 0 ? $"{few} 条回路在这个视图里不到两个设备，没画。" : "");
    }
}
