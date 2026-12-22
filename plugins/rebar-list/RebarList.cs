using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.RebarList;

namespace KaifaTools.Commands;

/// <summary>钢筋按形状尺寸归并编号，出带简图的料表，把所在构件写进钢筋参数。</summary>
public class RebarListCommand : KitCommand
{
    protected override string Title => "钢筋编号与料表";
    private sealed class Row { public Rebar B = null!; public string Key = "", Spec = "", Host = "", Cat = "", Level = "", No = ""; public double Dia, Cut; public List<(double X, double Y, double Z)> P = new List<(double X, double Y, double Z)>(); }

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "先选中钢筋或带钢筋的构件，只处理它们；不选就是整个项目。只处理单独的钢筋和钢筋组，区域配筋、路径配筋里的不算。", "相同的钢筋归并，重新编号", "出钢筋料表（带简图的绘图视图，加 Excel）", "把所在构件的标记、类别、楼层写进钢筋参数"); if (m < 0) return;
        var sel = new HashSet<long>(c.Selected().Select(e => e.Id.V())); var all = c.All<Rebar>().Where(r => sel.Count == 0 || sel.Contains(r.Id.V()) || sel.Contains(r.GetHostId().V())).ToList(); if (all.Count == 0) throw new KitException(sel.Count == 0 ? "项目里没有钢筋。" : "选中的构件里没有钢筋。");
        if (m == 2) Hosts(c, all); else { var rows = Read(c, all, out int bad); if (rows.Count == 0) throw new KitException("读不到钢筋的形状。"); if (m == 0) Number(c, rows, bad); else Table(c, rows, bad); }
    }

    private static List<Row> Read(Ctx c, List<Rebar> all, out int bad)
    {
        var r = new List<Row>(); bad = 0;
        foreach (var b in all)
        {
            if (b.Quantity < 1 || c.Doc.GetElement(b.GetTypeId()) is not RebarBarType t) { bad++; continue; } IList<Curve> cs; try { cs = b.GetCenterlineCurves(false, false, true, MultiplanarOption.IncludeAllMultiplanarCurves, 0); } catch (Autodesk.Revit.Exceptions.ApplicationException) { bad++; continue; }
            var p = K.Points(cs).Select(q => (q.X * K.Mm, q.Y * K.Mm, q.Z * K.Mm)).ToList(); if (p.Count < 2) { bad++; continue; } var h = c.Doc.GetElement(b.GetHostId()); double d = Rb.Dia(t);
            r.Add(new Row { B = b, Dia = d, Spec = t.Name, Cut = b.Num(BuiltInParameter.REBAR_ELEM_LENGTH) * K.Mm, P = p, Host = h?.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } k ? k : h?.Name ?? "", Cat = h?.Category?.Name ?? "", Level = Lv(h), No = b.get_Parameter(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK)?.AsString() ?? "" });
        }
        return r;
    }
    private static string Lv(Element? h) => h is null ? "" : (h.Document.GetElement(h.LevelId) ?? h.Document.GetElement(h.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId() ?? h.LevelId))?.Name ?? "";

    private void Number(Ctx c, List<Row> rows, int bad)
    {
        var a = new Ask(Title, $"{rows.Count} 组钢筋。直径、各段长度、折角都一样的算同一种。编号写进钢筋的「明细表标记」。", "rebar-list-no").Choice("by", "编号范围", new[] { "全部一起编", "每个构件标记各自从头编", "每个楼层各自从头编", "每个构件类别各自从头编" }).Text("pre", "前缀（可空）").Num("from", "从几开始", 1, 0).Num("pad", "补足位数（1 表示不补零）", 1, 1, 6).Num("step", "长度相差多少 mm 以内算一样", 5, 0.1).Bool("keep", "已有编号的种类保留原号", false); if (!a.Show()) return;
        foreach (var r in rows) r.Key = RebarMath.Key(r.Dia, r.P, a.N("step")) + "|" + r.Spec; var prev = new List<object[]>(); var set = new List<(Row R, string No)>();
        foreach (var g in rows.GroupBy(r => a.I("by") switch { 1 => r.Host, 2 => r.Level, 3 => r.Cat, _ => "" }).OrderBy(g => g.Key, StringComparer.CurrentCulture))
        {
            int n = (int)a.N("from"); var ks = g.GroupBy(r => r.Key).OrderByDescending(k => k.First().Dia).ThenByDescending(k => k.First().Cut).ToList(); var used = new HashSet<string>(a.B("keep") ? ks.Select(k => k.First().No).Where(x => x != "") : new string[0]); var got = new HashSet<string>();
            foreach (var k in ks) { string old = k.First().No, no; if (a.B("keep") && old != "" && got.Add(old)) no = old; else { do no = a.S("pre") + (n++).ToString().PadLeft((int)a.N("pad"), '0'); while (used.Contains(no)); } foreach (var r in k) set.Add((r, no)); prev.Add(new object[] { g.Key == "" ? "全部" : g.Key, no, k.First().Spec, Math.Round(k.First().Cut), k.Sum(r => r.B.Quantity), string.Join("、", k.Select(r => r.No).Where(x => x != "").Distinct().Take(4)) }); }
        }
        var pick = Sheet.Pick(Title, $"归并成 {prev.Count} 种。" + (bad > 0 ? $"{bad} 组读不到形状，不编。" : ""), new[] { "范围", "新编号", "规格", "下料长 mm", "根数", "原编号" }, prev, "写入"); if (pick is null || pick.Count == 0) return; var on = new HashSet<string>(pick.Select(i => prev[i][0] + "|" + prev[i][1])); int done = 0, ro = 0;
        c.Tx(Title, () => { foreach (var (r, no) in set) { string sc = a.I("by") switch { 1 => r.Host, 2 => r.Level, 3 => r.Cat, _ => "" }; if (!on.Contains((sc == "" ? "全部" : sc) + "|" + no)) continue; if (r.B.Set(BuiltInParameter.REBAR_ELEM_SCHEDULE_MARK, no)) done++; else ro++; } }); c.Done($"写了 {done} 组钢筋的编号。" + (ro > 0 ? $"有 {ro} 组写不进去（可能在组里或被别人占用）。" : ""));
    }

    private void Table(Ctx c, List<Row> rows, int bad)
    {
        var a = new Ask(Title, $"{rows.Count} 组钢筋。相同的合并成一行，重量按 0.00617 d² 算。", "rebar-list-tab").Choice("by", "合并方式", new[] { "同一构件标记里相同的合并", "整个范围里相同的合并" }).Num("step", "长度相差多少 mm 以内算一样", 5, 0.1).Bool("view", "画带简图的料表（绘图视图）", true).Num("max", "每个视图最多几行", 40, 5).Bool("xl", "导出 Excel", true); if (!a.Show()) return;
        foreach (var r in rows) r.Key = RebarMath.Key(r.Dia, r.P, a.N("step")) + "|" + r.Spec; var ls = rows.GroupBy(r => (H: a.I("by") == 0 ? r.Host : "", r.No, r.Key)).OrderBy(g => g.Key.H, StringComparer.CurrentCulture).ThenBy(g => g.Key.No.PadLeft(8)).ThenByDescending(g => g.First().Dia).Select(g => { var r = g.First(); int n = g.Sum(x => x.B.Quantity); double tot = g.Sum(x => x.Cut * x.B.Quantity) / 1000; return (R: r, H: g.Key.H, N: n, Tot: tot, Kg: tot * Rb.KgM(r.Dia)); }).ToList(); var head = new[] { "构件", "编号", "规格", "简图", "下料长 mm", "根数", "总长 m", "重量 kg" }; double[] w = { 26, 14, 20, 62, 20, 14, 20, 20 }; const double rh = 16; int pages = 0; ViewDrafting? first = null;
        if (a.B("view")) c.Tx(Title, () =>
        {
            foreach (var pg in ls.Select((l, i) => (l, i)).GroupBy(x => x.i / (int)a.N("max")))
            {
                var v = K.Drafting(c.Doc, "钢筋料表 " + (pg.Key + 1), 1); first ??= v; pages++; var pen = new Pen(v); int n = pg.Count(); double W = w.Sum(); double[] xs = new double[w.Length + 1]; for (int i = 0; i < w.Length; i++) xs[i + 1] = xs[i] + w[i]; foreach (double x in xs) pen.Line(x, 8, x, -n * rh); pen.Line(0, 8, W, 8, true); for (int i = 0; i <= n; i++) pen.Line(0, -i * rh, W, -i * rh, i == 0 || i == n); for (int i = 0; i < head.Length; i++) pen.Text(xs[i] + w[i] / 2, 6, head[i], true); int k = 0;
                foreach (var (l, _) in pg)
                {
                    double y = -k++ * rh - rh / 2; var t = new[] { l.H, l.R.No, l.R.Spec, "", l.R.Cut.ToString("0"), l.N.ToString(), l.Tot.ToString("0.00"), l.Kg.ToString("0.0") }; for (int i = 0; i < t.Length; i++) pen.Text(xs[i] + w[i] / 2, y + 2, t[i], true);
                    var f = RebarMath.Flat(l.R.P); var q = RebarMath.Fit(f, w[3] - 16, rh - 9); var o = new P2(xs[3] + w[3] / 2, y - 0.5); for (int i = 1; i < q.Count; i++) { P2 p0 = q[i - 1] + o, p1 = q[i] + o; pen.Line(p0.X, p0.Y, p1.X, p1.Y, true); double seg = (f[i] - f[i - 1]).Len; if (q.Count > 12 || (p1 - p0).Len < 0.5) continue; P2 u = (p1 - p0).Unit(), mp = (p0 + p1) * 0.5; if (Math.Abs(u.X) > 0.5) pen.Text(mp.X, mp.Y + 3, seg.ToString("0"), true); else pen.Text(mp.X + (mp.X > o.X ? 4 : -4), mp.Y + 1.2, seg.ToString("0"), true); }
                }
            }
        });
        if (first != null) c.Ui.ActiveView = first; string note = $"{ls.Count} 行，合计 {ls.Sum(l => l.Kg) / 1000:0.000} t。" + (pages > 0 ? $"料表画在 {pages} 个绘图视图里。" : "") + (bad > 0 ? $"\n{bad} 组读不到形状，没有算。" : "") + "\n简图标的是中心线各段长度，不成比例；下料长取 Revit 算的钢筋长度。";
        if (a.B("xl") && c.SaveFile("Excel|*.xlsx", "钢筋料表.xlsx") is { } file) { Xlsx.Write(file, ("料表", new[] { "构件", "编号", "规格", "直径 mm", "各段长 mm", "下料长 mm", "根数", "总长 m", "重量 kg" }, ls.Select(l => new object[] { l.H, l.R.No, l.R.Spec, l.R.Dia, l.R.P.Count > 12 ? "圆弧形" : string.Join(" + ", Enumerable.Range(1, l.R.P.Count - 1).Select(i => RebarMath.Dist(l.R.P[i], l.R.P[i - 1]).ToString("0"))), Math.Round(l.R.Cut), l.N, Math.Round(l.Tot, 3), Math.Round(l.Kg, 2) })), ("按规格汇总", new[] { "规格", "总长 m", "重量 kg" }, ls.GroupBy(l => l.R.Spec).OrderBy(g => g.First().R.Dia).Select(g => new object[] { g.Key, Math.Round(g.Sum(l => l.Tot), 2), Math.Round(g.Sum(l => l.Kg), 1) }))); note += "\n" + file; } c.Done(note);
    }

    private void Hosts(Ctx c, List<Rebar> all)
    {
        var ns = new[] { "（不写）" }.Concat(K.TextParams(all.Cast<Element>())).ToList(); if (ns.Count < 2) throw new KitException("钢筋上没有能写文字的参数。"); int D(string s) => Math.Max(0, ns.IndexOf(s)); var a = new Ask(Title, $"{all.Count} 组钢筋。选每项写到哪个参数；同一个参数选了几项时，用「-」连起来。", "rebar-list-host").Choice("k", "构件标记", ns, D("注释")).Choice("t", "构件类别和类型", ns).Choice("l", "楼层", ns).Bool("over", "已有内容也覆盖", true); if (!a.Show()) return; if (a.I("k") + a.I("t") + a.I("l") == 0) throw new KitException("至少选一项。"); int n = 0, skip = 0;
        c.Tx(Title, () => { foreach (var b in all) { var h = c.Doc.GetElement(b.GetHostId()); if (h is null) { skip++; continue; } foreach (var g in new[] { (a.I("k"), h.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? ""), (a.I("t"), $"{h.Category?.Name} {h.Name}".Trim()), (a.I("l"), Lv(h)) }.Where(x => x.Item1 > 0 && x.Item2 != "").GroupBy(x => x.Item1)) { var p = b.LookupParameter(ns[g.Key]); if (p is null || p.IsReadOnly || !a.B("over") && !string.IsNullOrEmpty(p.AsString())) { skip++; continue; } p.Set(string.Join("-", g.Select(x => x.Item2))); n++; } } }); c.Done($"写了 {n} 处。" + (skip > 0 ? $"跳过 {skip} 处（只读、已有内容或没有所在构件）。" : ""));
    }
}
