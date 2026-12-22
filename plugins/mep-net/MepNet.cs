using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>点一根管选中整条网；量路由长度和弯头；查类型和系统不匹配；存接口快照，升级或改模后比对。</summary>
public class MepNetCommand : KitCommand
{
    protected override string Title => "管网选择与检查"; private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c) { _c = c; _d = c.Doc; switch (Menu.Show(Title, "选要做的动作。前四项都不改模型。", "选中整条相连的管线", "量一段路由：总长、弯头个数和累计角度", "查管道类型和系统配得对不对", "存一份接口连接快照", "和快照比对：哪些接口断开了、哪些构件没了")) { case 0: Pick(); break; case 1: Route(); break; case 2: Match(); break; case 3: Save(); break; case 4: Compare(); break; } }
    private static bool Any(Element e) => Mep.Cons(e).Count > 0 && e is not MEPSystem; private static bool Equip(Element e) => !Mep.IsCurve(e) && !Mep.Fitting(e) && !Mep.Accessory(e) && e is not (FlexDuct or FlexPipe);

    private void Pick()
    {
        var s = _c.SelectedOrPick(Any, "一根或几根管线"); var a = new Ask(Title, "从选中的管线出发，沿真实连接的接口往外找。", "mep-net-pick").Choice("stop", "找到哪里为止", new[] { "一直找到头（穿过设备）", "碰到设备、末端就停", "碰到设备或三通、四通就停（只选这一段）", "碰到阀门附件也停" }, 1).Bool("fit", "结果里包含管件、附件", true).Bool("eq", "结果里包含设备、末端", false); if (!a.Show()) return; int m = a.I("stop"); var net = Mep.Net(s, e => m > 0 && Equip(e) || m > 1 && Mep.Fitting(e) && Mep.Ends(e).Count >= 3 || m == 3 && Mep.Accessory(e)); var r = net.Where(e => (a.B("fit") || Mep.IsCurve(e) || e is FlexDuct or FlexPipe) && (a.B("eq") || !Equip(e))).ToList(); _c.Select(r.Select(e => e.Id));
        var cs = net.OfType<MEPCurve>().ToList(); _c.Say($"选中了 {r.Count} 个构件，管线总长 {cs.Sum(e => e.Num(BuiltInParameter.CURVE_ELEM_LENGTH)) * 0.3048:0.00} m。\n\n" + string.Join("\n", net.GroupBy(e => e.Category?.Name ?? "其他").OrderByDescending(g => g.Count()).Select(g => $"{g.Key}：{g.Count()} 个")) + (net.Count > 0 && net.SelectMany(Mep.Ends).Count(k => !k.IsConnected && k.Domain != Domain.DomainElectrical) is var open && open > 0 ? $"\n\n这条网上有 {open} 个没接东西的接口。" : ""));
    }

    private void Route()
    {
        var x = _c.PickOne(Any, "点路由的起点构件"); var y = _c.PickOne(e => Any(e) && e.Id != x.Id, "点路由的终点构件"); var prev = new Dictionary<ElementId, ElementId?> { [x.Id] = null }; var dist = new Dictionary<ElementId, double> { [x.Id] = 0 }; var open = new HashSet<ElementId> { x.Id }; double Len(Element e) => e is MEPCurve ? e.Num(BuiltInParameter.CURVE_ELEM_LENGTH) : 0.01;
        while (open.Count > 0) { var id = open.OrderBy(i => dist[i]).First(); open.Remove(id); if (id == y.Id) break; foreach (var n in Mep.Next(_d.GetElement(id))) { double d = dist[id] + Len(n); if (!dist.TryGetValue(n.Id, out double o) || d < o - 1e-9) { dist[n.Id] = d; prev[n.Id] = id; open.Add(n.Id); } } }
        if (!prev.ContainsKey(y.Id)) throw new KitException("这两个构件没有连在一起。"); var path = new List<Element>(); for (ElementId? i = y.Id; i != null; i = prev[i]) path.Insert(0, _d.GetElement(i)); double ang = 0; int bends = 0; var rows = new List<object[]>(); double run = 0;
        for (int i = 0; i < path.Count; i++) { var e = path[i]; double t = 0; if (Mep.Fitting(e) && i > 0 && i < path.Count - 1) { Connector? K1(Element o) => Mep.Ends(e).FirstOrDefault(k => k.IsConnected && k.AllRefs.Cast<Connector>().Any(r => r.Owner.Id == o.Id)); if (K1(path[i - 1]) is { } a && K1(path[i + 1]) is { } b) { t = 180 - a.CoordinateSystem.BasisZ.AngleTo(b.CoordinateSystem.BasisZ) * 180 / Math.PI; if (t > 1) { bends++; ang += t; } } } double l = e is MEPCurve ? Len(e) * 0.3048 : 0; run += l; rows.Add(new object[] { i + 1, e.Category?.Name ?? "", e.Name, Mep.SizeText(e), Math.Round(l, 3), Math.Round(t, 1), Math.Round(run, 3) }); }
        _c.Select(path.Select(e => e.Id)); Sheet.View(Title, $"最短路由：直管总长 {run:0.00} m，拐弯 {bends} 处，累计 {ang:0.#}°。管件自身长度没有计入。双击定位。", new[] { "序号", "类别", "类型", "尺寸", "长 m", "转角 °", "累计 m" }, rows, i => _c.Ui.ShowElements(path[i].Id));
    }

    private void Match()
    {
        var es = _c.Selected(e => e is Pipe or Duct); if (es.Count == 0) es = _c.Cat(BuiltInCategory.OST_PipeCurves).Concat(_c.Cat(BuiltInCategory.OST_DuctCurves)).ToList(); if (es.Count == 0) throw new KitException("没有水管或风管。"); var g = es.GroupBy(e => (S: Mep.SystemType(e), T: e.Name)).ToList(); var tot = es.GroupBy(Mep.SystemType).ToDictionary(x => x.Key, x => x.Count()); var ord = g.OrderBy(x => x.Key.S).ThenByDescending(x => x.Count()).ToList();
        var rows = ord.Select(x => { double share = (double)x.Count() / tot[x.Key.S]; return new object[] { x.Key.S == "" ? "（没有系统）" : x.Key.S, x.Key.T, x.Count(), Math.Round(x.Sum(e => e.Num(BuiltInParameter.CURVE_ELEM_LENGTH)) * 0.3048, 1), Math.Round(share * 100, 1), x.Key.S == "" ? "没有系统" : share < 0.1 ? "很少见，请核对" : "" }; }).ToList(); Sheet.View(Title, "每个系统用了哪些管道类型。同一系统里占比不到 10% 的类型很可能是画错了。双击一行选中这些管。", new[] { "系统类型", "管道类型", "根数", "长度 m", "占该系统 %", "提示" }, rows, i => _c.Select(ord[i].Select(e => e.Id)));
    }

    private List<string[]> Snap() => new FilteredElementCollector(_d).WhereElementIsNotElementType().Where(e => e is MEPCurve or FamilyInstance && Mep.Cons(e).Count > 0).SelectMany(e => Mep.Cons(e).Where(k => k.Domain != Domain.DomainElectrical).Select(k => new[] { e.UniqueId, k.Id.ToString(), e.Category?.Name ?? "", e.Name, Mep.SystemName(e), Mep.Partner(k)?.Owner.UniqueId ?? "" })).ToList();
    private void Save() { string? f = _c.SaveFile("接口快照|*.csv", $"{_d.Title} 接口快照 {DateTime.Now:yyyyMMdd-HHmm}.csv"); if (f is null) return; var s = Snap(); File.WriteAllLines(f, new[] { "UniqueId,接口,类别,类型,系统,接着" }.Concat(s.Select(r => string.Join(",", r.Select(x => "\"" + x.Replace("\"", "\"\"") + "\"")))), new System.Text.UTF8Encoding(true)); _c.Say($"存好了 {s.Count} 个接口，其中 {s.Count(r => r[5] != "")} 个接着东西。\n{f}"); }
    private void Compare()
    {
        var old = Csv.Read(_c.OpenFile("接口快照|*.csv", "选以前存的快照")).Skip(1).Where(r => r.Length >= 6).ToList(); if (old.Count == 0) throw new KitException("快照是空的，或者不是本插件存的文件。"); var now = new Dictionary<string, string[]>(); foreach (var r in Snap()) now[r[0] + "|" + r[1]] = r; var rows = new List<object[]>(); var ids = new List<ElementId?>(); var gone = new HashSet<string>();
        foreach (var r in old) { var e = _d.GetElement(r[0]); if (e is null) { if (gone.Add(r[0])) { rows.Add(new object[] { "构件没了", r[2], r[3], r[4] }); ids.Add(null); } continue; } if (!now.TryGetValue(r[0] + "|" + r[1], out var n)) { rows.Add(new object[] { "接口没了", r[2], r[3], r[4] }); ids.Add(e.Id); } else if (r[5] != "" && n[5] == "") { rows.Add(new object[] { "断开了", r[2], r[3], r[4] }); ids.Add(e.Id); } else if (r[5] != "" && r[5] != n[5]) { rows.Add(new object[] { "改接到别的构件", r[2], r[3], r[4] }); ids.Add(e.Id); } }
        if (rows.Count == 0) { _c.Say("和快照完全一致，没有断开的接口。"); return; } var o = Enumerable.Range(0, rows.Count).OrderBy(i => (string)rows[i][0]).ToList(); Sheet.View(Title, $"和快照相比有 {rows.Count} 处不同。双击定位。", new[] { "变化", "类别", "类型", "系统" }, o.Select(i => rows[i]).ToList(), i => { if (ids[o[i]] is { } id) _c.Ui.ShowElements(id); });
    }
}
