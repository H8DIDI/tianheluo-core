using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SiteLayout;

namespace KaifaTools.Commands;

/// <summary>施工场地布置：围挡、道路、活动房、加工棚、堆场、大门、洗车台，并汇总数量。</summary>
public class SiteLayoutCommand : KitCommand
{
    protected override string Title => "施工场地布置"; private const string Tag = "THL场布"; private static readonly string[] Kinds = { "围挡（沿选中的线）", "临时道路（沿选中的线）", "活动房", "加工棚", "材料堆场", "大门", "洗车台" };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "生成的都是示意体块，尺寸按填的来。", Kinds.Concat(new[] { "统计已放的临时设施" }).ToArray()); if (m < 0) return; if (m == 7) { Count(c); return; }
        List<P2>? path = null; double z0 = c.Level().ProjectElevation * K.Mm; if (m < 2) { var ch = K.Chains(c.SelectedOrPick(e => e is CurveElement, "首尾相接的线").Select(e => K.CurveOf(e)!)); if (ch.Count != 1) throw new KitException($"选中的线接成了 {ch.Count} 段，要首尾相接。"); path = K.Points(ch[0]).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList(); }
        var a = new Ask(Title, Kinds[m] + (m >= 2 ? "：填好后点一个角，再点一下朝向（沿长边方向）。" : "，会顺着折线走，弧线自动分段。"), "site-" + m).Num("z", "地面标高 m（项目标高）", Math.Round(z0 / 1000, 3));
        switch (m) { case 0: a.Num("h", "高度 mm", 2500, 1000, 6000, "市区主要路段一般不低于 2500，一般路段 1800").Num("g", "立柱间距 mm", 3000, 500, 6000).Num("w", "面板厚 mm", 50, 5, 300); break; case 1: a.Num("w", "路宽 mm", 4000, 2000, 15000, "消防车道净宽不小于 4000").Num("t", "路面厚 mm", 200, 50, 500); break; case 2: a.Num("n", "每层间数", 8, 1, 40).Num("f", "层数", 2, 1, 3, "GB 50720：宿舍、办公用房不超过 3 层").Num("b", "开间 mm", 3640, 2000, 6000).Num("dep", "进深 mm", 5460, 3000, 9000).Num("h", "层高 mm", 2900, 2500, 4000).Num("per", "每间住几人（算人数）", 0, 0, 16); break; case 3: a.Num("w", "长 mm", 12000, 2000, 60000).Num("dep", "宽 mm", 6000, 2000, 30000).Num("h", "净高 mm", 4500, 2500, 12000).Num("g", "柱距 mm", 6000, 2000, 12000); break; case 4: a.Num("w", "长 mm", 15000, 1000, 200000).Num("dep", "宽 mm", 8000, 1000, 100000).Num("t", "地面厚 mm", 150, 50, 500); break; case 5: a.Num("w", "门洞宽 mm", 8000, 3000, 20000).Num("h", "门洞高 mm", 5000, 3000, 10000); break; default: a.Num("w", "车道宽 mm", 3500, 2500, 6000).Num("len", "长度 mm", 8000, 3000, 20000); break; }
        a.Text("n", "名称", m switch { 0 => "围挡", 1 => "临时道路", 2 => "宿舍", 3 => "钢筋加工棚", 4 => "材料堆场", 5 => "大门", _ => "洗车台" }, true);
        BarList Make(P2 o, double g) { double z = a.N("z") * 1000; return m switch { 0 => SiteMath.Fence(path!, z, a.N("h"), a.N("g"), a.N("w")), 1 => SiteMath.Road(path!, z, a.N("w"), a.N("t")), 2 => SiteMath.House(o, g, z, (int)a.N("n"), (int)a.N("f"), a.N("b"), a.N("dep"), a.N("h")), 3 => SiteMath.Shed(o, g, z, a.N("w"), a.N("dep"), a.N("h"), a.N("g")), 4 => SiteMath.Yard(o, g, z, a.N("w"), a.N("dep"), a.N("t")), 5 => SiteMath.Gate(o, g, z, a.N("w"), a.N("h")), _ => SiteMath.Wash(o, g, z, a.N("w"), a.N("len")) }; }
        a.Preview(_ => Make(new P2(0, 0), 0).Show(SiteMath.Col, "")); a.OkText = m < 2 ? "生成" : "去放置"; if (!a.Help(Clips).Show()) return; double A(string k) => a.N(k) / 1000; double len = path is null ? 0 : Enumerable.Range(0, path.Count - 1).Sum(i => (path[i + 1] - path[i]).Len) / 1000;
        var (qty, unit) = m switch { 0 => (len, "m"), 1 => (len * A("w"), "m²"), 2 => (a.N("n") * a.N("f") * A("b") * A("dep"), "m²"), 3 => (A("w") * A("dep"), "m²"), 4 => (A("w") * A("dep"), "m²"), _ => (1.0, "座") }; string extra = m == 2 && a.N("per") > 0 ? $"{a.N("n") * a.N("f") * a.N("per"):0} 人" : ""; string mark = $"{Tag}|{Kinds[m].Split('（')[0]}|{a.S("n").Replace("|", "")}|{Math.Round(qty, 1)}|{unit}|{extra}";
        void Put(P2 o, double g) => c.Tx(Title, () => { var s = K.Shape(d, Make(o, g).Select(b => (GeometryObject)BarRvt.Solid(b, BarRvt.Mat(d, "THL " + b.Kind, SiteMath.Col(b.Kind)))).ToList(), a.S("n"), mark, BuiltInCategory.OST_Site); s.Mark(a.S("n")); });
        if (m < 2) { Put(default, 0); c.Done($"放好了 {a.S("n")}，{qty:0.0} {unit}。"); return; }
        int k = 0; while (true) { XYZ p, q; try { p = c.PickPoint(k == 0 ? "点一个角" : "继续点下一个，按 Esc 结束"); q = c.PickPoint("点朝向（沿长边）"); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) when (k > 0) { break; } if (p.DistanceTo(q) < 0.1) continue; Put(new P2(p.X * K.Mm, p.Y * K.Mm), Math.Atan2(q.Y - p.Y, q.X - p.X)); k++; } c.Done($"放了 {k} 个 {a.S("n")}，每个 {qty:0.#} {unit}。");
    }

    private static readonly Clip[] Clips =
    {
        new Clip("房子和棚：点两下", "先点一个角，再点一下朝向；接着点可以连续放，按 Esc 结束。", (s, t) =>
        {
            if (t > 0.3f) s.Dot(Stage.Orange, 60, 80, 4);
            if (t > 0.55f) { s.Dash(Stage.Mute, 1.5f, 60, 80, 180, 80); }
            if (t > 0.65f) { s.Box(Stage.Blue, 60, 40, 110, 40); s.Frame(Stage.Ink, 60, 40, 110, 40); }
            s.Mouse(t, 0, 30, 110, 0.25f, 60, 80, 0.4f, 60, 80, 0.55f, 180, 80); s.Click(t, 0.27f, 60, 80); s.Click(t, 0.58f, 180, 80); s.Done(t);
        }),
        new Clip("围挡和道路：沿线走", "先画好首尾相接的线并选中，再点插件，会顺着线生成。", (s, t) =>
        {
            s.Pipe(Stage.Gray, 2, 30, 100, 90, 40, 190, 40, 250, 90);
            float k = Stage.Ease(t, 0.3f, 0.8f);
            if (k > 0) s.Pipe(Stage.Blue, 7, 30, 100, 30 + 60 * Math.Min(1, k * 3), 100 - 60 * Math.Min(1, k * 3));
            if (k > 0.33f) s.Pipe(Stage.Blue, 7, 90, 40, 90 + 100 * Math.Min(1, (k - 0.33f) * 3), 40);
            if (k > 0.66f) s.Pipe(Stage.Blue, 7, 190, 40, 190 + 60 * Math.Min(1, (k - 0.66f) * 3), 40 + 50 * Math.Min(1, (k - 0.66f) * 3));
            s.Done(t);
        }),
    };

    private void Count(Ctx c)
    {
        var l = c.All<DirectShape>().Where(s => s.ApplicationId == "THL" && (s.ApplicationDataId ?? "").StartsWith(Tag + "|", StringComparison.Ordinal)).Select(s => (S: s, P: s.ApplicationDataId.Split('|'))).Where(x => x.P.Length >= 6).ToList(); if (l.Count == 0) throw new KitException("还没有放过临时设施。"); var g = l.GroupBy(x => (x.P[1], x.P[2], x.P[4])).OrderBy(x => x.Key).ToList();
        Sheet.View(Title, $"{l.Count} 个临时设施，双击一行选中它们。", new[] { "种类", "名称", "个数", "数量合计", "单位", "说明" }, g.Select(x => new object[] { x.Key.Item1, x.Key.Item2, x.Count(), Math.Round(x.Sum(y => Csv.Num(y.P[3], out double v) ? v : 0), 1), x.Key.Item3, string.Join("、", x.Select(y => y.P[5]).Where(y => y.Length > 0).Distinct()) }).ToList(), i => c.Select(g[i].Select(x => x.S.Id)));
    }
}
