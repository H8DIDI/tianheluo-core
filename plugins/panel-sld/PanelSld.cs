using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using KaifaTools.Kit;
using KaifaTools.PanelSld;

namespace KaifaTools.Commands;

/// <summary>按模型里的回路画配电箱系统图、配电干线图，批量建配电盘明细表，导出 Excel。</summary>
public class PanelSldCommand : KitCommand
{
    protected override string Title => "配电箱系统图";
    private static string Txt(Element e, BuiltInParameter b) => K.Text(e.get_Parameter(b)).Trim();
    private static string PanelName(Element p) => Txt(p, BuiltInParameter.RBS_ELEC_PANEL_NAME) is { Length: > 0 } s ? s : $"{p.Name}（{p.Id.V()}）";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "数据全部取自模型里的配电箱和回路，先在 Revit 里把回路接好。", "画配电箱系统图（每个箱一张绘图视图）", "画配电干线图（谁给谁供电）", "批量建配电盘明细表", "配电箱和回路导出 Excel"); if (m < 0) return;
        var cs = c.All<ElectricalSystem>().Where(s => s.BaseEquipment != null).ToList(); var by = cs.GroupBy(s => s.BaseEquipment.Id.V()).ToDictionary(g => g.Key, g => g.OrderBy(s => SldMath.Key(Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)), StringComparer.Ordinal).ToList());
        var ps = c.Cat(BuiltInCategory.OST_ElectricalEquipment).OfType<FamilyInstance>().Where(p => p.MEPModel is ElectricalEquipment).OrderBy(PanelName, StringComparer.CurrentCulture).ToList(); if (ps.Count == 0) throw new KitException("项目里没有配电箱（电气设备）。");
        var idx = ps.Select((p, i) => (p, i)).ToDictionary(x => x.p.Id.V(), x => x.i); var up = new Dictionary<int, ElectricalSystem>(); foreach (var s in cs) foreach (Element e in s.Elements) if (idx.TryGetValue(e.Id.V(), out int k) && s.BaseEquipment.Id != e.Id) up[k] = s;
        List<ElectricalSystem> Of(Element p) => by.TryGetValue(p.Id.V(), out var l) ? l : new List<ElectricalSystem>(); string From(int i) => up.TryGetValue(i, out var s) ? $"{PanelName(s.BaseEquipment)} {Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)}" : "";
        if (m == 1) { Trunk(c, ps, up, idx); return; }
        var sel = new HashSet<long>(c.Selected().Select(e => e.Id.V())); var pick = Sheet.Pick(Title, $"{ps.Count} 个配电箱，勾选要做的。", new[] { "配电箱", "类型", "上级", "回路数" }, ps.Select((p, i) => new object[] { PanelName(p), K.TypeName(p), From(i), Of(p).Count }).ToList(), "下一步", i => sel.Count > 0 ? sel.Contains(ps[i].Id.V()) : Of(ps[i]).Count > 0); if (pick is null || pick.Count == 0) return;
        if (m == 0) Draw(c, pick.Select(i => (ps[i], From(i), Of(ps[i]))).ToList()); else if (m == 2) Schedules(c, pick.Select(i => ps[i]).ToList()); else Export(c, pick.Select(i => (ps[i], From(i), Of(ps[i]))).ToList());
    }

    private void Draw(Ctx c, List<(FamilyInstance P, string From, List<ElectricalSystem> Cs)> ps)
    {
        var a = new Ask(Title, "每条回路一行：开关、线缆、回路号、负荷。文字用项目默认的文字类型，行距按图纸毫米算。", "panel-sld").Num("scale", "视图比例 1:", 1, 1).Num("row", "行距 mm（图纸上）", 8, 4).Num("w", "每列文字宽 mm（图纸上）", 32, 10).Text("sw", "开关文字前缀（接在额定电流前面）", "MCB-").Bool("len", "写线缆长度", true).Bool("va", "写视在负荷", true); if (!a.Show()) return;
        double q = a.N("scale"), h = a.N("row") * q, w = a.N("w") * q; ViewDrafting? last = null; (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(ps, x => PanelName(x.P), x =>
        {
            if (x.Cs.Count == 0) throw new KitException("没有回路"); var v = K.Drafting(c.Doc, "系统图 " + PanelName(x.P), (int)q); var pen = new Pen(v); int n = x.Cs.Count; double top = h, bus = w * 1.6, bot = -(n - 1) * h - h, right = bus + 12 * q + w * 5.2; void T(double tx, double ty, string s) => pen.Text(tx, ty + 4 * q, s);
            pen.Rect(0, bot, right, top + h * 1.5); pen.Line(0, top + h * 0.5, right, top + h * 0.5); T(2 * q, top + h * 0.6 + q, PanelName(x.P) + "    " + K.TypeName(x.P)); pen.Line(bus, top - h * 0.5, bus, bot + h * 0.5, true); double my = (top + bot) / 2; pen.Line(4 * q, my, bus, my, true); Break(pen, 4 * q + (bus - 4 * q) / 2, my, q); T(4 * q, my + 2 * q, x.From == "" ? "进线" : "进线 " + x.From); T(4 * q, my - h, Txt(x.P, BuiltInParameter.RBS_ELEC_PANEL_TOTALLOAD_PARAM) is { Length: > 0 } tl ? "总负荷 " + tl : "");
            for (int i = 0; i < n; i++)
            {
                var s = x.Cs[i]; double y = -i * h, x0 = bus + 12 * q; pen.Line(bus, y, right - w * 0.1, y); Break(pen, bus + 7 * q, y, q); string rate = Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM), pole = Txt(s, BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES);
                T(x0, y, $"{a.S("sw")}{rate}{(pole != "" ? "/" + pole + "P" : "")}"); T(x0 + w, y, Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_WIRE_SIZE_PARAM) + (a.B("len") && Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_LENGTH_PARAM) is { Length: > 0 } l ? " L=" + l : "")); T(x0 + w * 2.6, y, Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)); T(x0 + w * 3.1, y, Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_NAME)); if (a.B("va")) T(x0 + w * 4.5, y, Txt(s, BuiltInParameter.RBS_ELEC_APPARENT_LOAD));
            }
            last = v;
        })); if (last != null) c.Ui.ActiveView = last; c.Done($"画了 {r.Ok} 张系统图，在绘图视图里，名称以「系统图」开头。\n开关额定值和线缆规格是模型里回路的参数，没有做选型计算，出图前要核对。", r.Fail);
    }

    /// <summary>断路器符号：斜线加叉。</summary>
    private static void Break(Pen p, double x, double y, double q) { p.Line(x - 2 * q, y, x + 2 * q, y + 1.8 * q); p.Line(x - 2.6 * q, y - 0.6 * q, x - 1.4 * q, y + 0.6 * q); p.Line(x - 2.6 * q, y + 0.6 * q, x - 1.4 * q, y - 0.6 * q); }

    private void Trunk(Ctx c, List<FamilyInstance> ps, Dictionary<int, ElectricalSystem> up, Dictionary<long, int> idx)
    {
        var kids = up.GroupBy(x => idx.TryGetValue(x.Value.BaseEquipment.Id.V(), out int k) ? k : -1).ToDictionary(g => g.Key, g => g.Select(x => x.Key).OrderBy(i => PanelName(ps[i]), StringComparer.CurrentCulture).ToList()); if (kids.Count == 0) throw new KitException("还没有配电箱之间的供电回路，画不出干线图。");
        var a = new Ask(Title, $"{ps.Count} 个配电箱，{up.Count} 个有上级。", "panel-sld-tree").Num("scale", "视图比例 1:", 1, 1).Bool("alone", "上下级都没有的箱也画出来", false).Bool("lv", "写所在标高", true); if (!a.Show()) return; double q = a.N("scale"), bw = 40 * q, bh = 10 * q, dx = 85 * q, dy = 16 * q;
        var roots = Enumerable.Range(0, ps.Count).Where(i => !up.ContainsKey(i) && (a.B("alone") || kids.ContainsKey(i))).ToList(); if (roots.Count == 0) roots.Add(kids.Keys.First(k => k >= 0)); var pos = SldMath.Tree(roots, i => kids.TryGetValue(i, out var l) ? l : new List<int>()); ViewDrafting? v = null;
        c.Tx(Title, () =>
        {
            v = K.Drafting(c.Doc, "配电干线图", (int)q); var pen = new Pen(v); foreach (var kv in pos)
            {
                double x = kv.Value.Col * dx, y = -kv.Value.Row * dy; pen.Rect(x, y - bh / 2, x + bw, y + bh / 2, kv.Value.Col == 0); pen.Text(x + 2 * q, y + bh / 2 - q, PanelName(ps[kv.Key]) + (a.B("lv") && c.Doc.GetElement(ps[kv.Key].LevelId) is Level l ? "\n" + l.Name : ""));
                var ch = (kids.TryGetValue(kv.Key, out var ks) ? ks : new List<int>()).Where(k => pos.TryGetValue(k, out var pk) && pk.Col == kv.Value.Col + 1).ToList(); if (ch.Count == 0) continue; double bx = x + bw + 6 * q; pen.Line(x + bw, y, bx, y); double y0 = ch.Max(k => -pos[k].Row * dy), y1 = ch.Min(k => -pos[k].Row * dy); pen.Line(bx, Math.Max(y, y0), bx, Math.Min(y, y1), true);
                foreach (int k in ch) { double ky = -pos[k].Row * dy; pen.Line(bx, ky, x + dx, ky); var s = up[k]; pen.Text(bx + 2 * q, ky + 5 * q, $"{Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER)} {Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM)}\n{Txt(s, BuiltInParameter.RBS_ELEC_CIRCUIT_WIRE_SIZE_PARAM)}".Trim()); }
            }
        }); c.Ui.ActiveView = v!; c.Done($"画好了，{pos.Count} 个配电箱，在绘图视图「{v!.Name}」。");
    }

    private void Schedules(Ctx c, List<FamilyInstance> ps)
    {
        var had = new HashSet<long>(c.All<PanelScheduleView>().Where(v => !v.IsPanelScheduleTemplate()).Select(v => v.GetPanel().V())); int old = ps.Count(p => had.Contains(p.Id.V())); (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(ps.Where(p => !had.Contains(p.Id.V())), PanelName, p => { if (PanelScheduleView.CreateInstanceView(c.Doc, p.Id) is null) throw new KitException("Revit 没有建出来，检查这个箱的配电系统"); })); c.Done($"建了 {r.Ok} 张配电盘明细表，用的是项目默认样板。" + (old > 0 ? $"\n{old} 个配电箱原来就有，没有重建。" : ""), r.Fail);
    }

    private void Export(Ctx c, List<(FamilyInstance P, string From, List<ElectricalSystem> Cs)> ps)
    {
        string? f = c.SaveFile("Excel|*.xlsx", "配电箱与回路.xlsx"); if (f is null) return; BuiltInParameter[] bs = { BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER, BuiltInParameter.RBS_ELEC_CIRCUIT_NAME, BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM, BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES, BuiltInParameter.RBS_ELEC_VOLTAGE, BuiltInParameter.RBS_ELEC_CIRCUIT_WIRE_SIZE_PARAM, BuiltInParameter.RBS_ELEC_CIRCUIT_LENGTH_PARAM, BuiltInParameter.RBS_ELEC_APPARENT_LOAD };
        Xlsx.Write(f, ("配电箱", new[] { "配电箱", "类型", "标高", "上级", "配电系统", "回路数", "总负荷" }, ps.Select(x => new object[] { PanelName(x.P), K.TypeName(x.P), c.Doc.GetElement(x.P.LevelId)?.Name ?? "", x.From, (x.P.MEPModel as ElectricalEquipment)?.DistributionSystem?.Name ?? "", x.Cs.Count, Txt(x.P, BuiltInParameter.RBS_ELEC_PANEL_TOTALLOAD_PARAM) })), ("回路", new[] { "配电箱", "回路号", "负荷名称", "额定值", "极数", "电压", "线缆", "长度", "视在负荷", "设备数" }, ps.SelectMany(x => x.Cs.Select(s => new object[] { PanelName(x.P) }.Concat(bs.Select(b => (object)Txt(s, b))).Concat(new object[] { s.Elements.Size }).ToArray()))));
        c.Say($"导出了 {ps.Count} 个配电箱、{ps.Sum(x => x.Cs.Count)} 条回路。\n{f}");
    }
}
