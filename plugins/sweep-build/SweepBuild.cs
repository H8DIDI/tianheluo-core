using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SweepBuild;

namespace KaifaTools.Commands;

/// <summary>箱涵、管廊、隧道、挡墙、散水、排水沟等按断面沿线放样，可分节段、放坡，出体积表。</summary>
public class SweepBuildCommand : KitCommand
{
    protected override string Title => "沿线断面放样";
    private const string Tag = "THL放样";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; string[] kinds = { "箱涵、综合管廊（可多孔）", "直墙拱形隧道、通道", "圆形管道、隧道", "重力式挡墙", "悬臂式挡墙", "散水", "排水沟（U 形）", "梯形明渠", "路缘石", "自己画的断面（闭合线）" };
        int m = Menu.Show(Title, "选断面。放样只做几何形状，尺寸、壁厚、配筋以设计为准。", kinds); if (m < 0) return; List<List<P2>>? own = null;
        if (m == 9)
        {
            var cs = c.PickMany(e => e is CurveElement && K.CurveOf(e) is { IsBound: true }, "框选断面的闭合线（外轮廓和孔一起选），然后点「完成」").Select(e => K.CurveOf(e)!).ToList(); XYZ o = c.PickPoint("点断面的基准点（会落在路径上）"), rx = c.View.RightDirection, up = c.View.UpDirection;
            own = K.Chains(cs).Select(ch => K.Points(ch)).Where(p => p.Count > 3 && p[0].DistanceTo(p[p.Count - 1]) < K.Ft(2)).Select(p => p.Take(p.Count - 1).Select(q => new P2((q - o).DotProduct(rx) * K.Mm, (q - o).DotProduct(up) * K.Mm)).ToList()).OrderByDescending(l => Math.Abs(Geo.Area(l))).ToList(); if (own.Count == 0) throw new KitException("没有闭合的断面线。");
            var outer = own[0]; if (own.Skip(1).Any(l => !Geo.Inside(l[0], outer))) throw new KitException("断面只能有一个外轮廓，其余要在它里面。");
        }
        var path = (m == 9 ? c.PickMany(PathOk, "框选路径线，然后点「完成」") : c.SelectedOrPick(PathOk, "路径线")).Select(e => K.CurveOf(e)!).Where(x => x.IsBound).ToList(); var chains = K.Chains(path); var mats = c.All<Material>().OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); var mn = new List<string> { "（不指定）" }; mn.AddRange(mats.Select(x => x.Name)); var lv = c.Levels();
        var a = new Ask(Title, $"{kinds[m]}，{chains.Count} 条路径，总长 {path.Sum(x => x.Length) * 0.3048:0.0} m。左右按路径走向分，反了就勾「左右对调」。", "sweep-build" + m);
        switch (m)
        {
            case 0: a.Text("cells", "各孔净宽 mm（多孔用逗号分开）", "3000", true).Num("h", "净高 mm", 2500, 100).Num("top", "顶板厚", 300, 10).Num("bot", "底板厚", 300, 10).Num("side", "侧墙厚", 300, 10).Num("mid", "中隔墙厚", 250, 10).Num("hn", "内侧倒角", 150, 0); break;
            case 1: a.Num("b", "净宽 mm", 4000, 100).Num("hw", "直墙高 mm", 2500, 10).Num("f", "拱高 mm", 2000, 10).Num("t", "衬砌厚", 300, 10).Num("bot", "底板厚", 300, 10); break;
            case 2: a.Num("dia", "内径 mm", 3000, 50).Num("t", "壁厚", 300, 1); break;
            case 3: a.Num("h", "地面以上高 mm", 2000, 100).Num("e", "埋深 mm", 500, 0).Num("top", "顶宽 mm", 500, 50).Num("m", "背坡（每高 1 加宽多少）", 0.25, 0); break;
            case 4: a.Num("h", "地面以上高 mm", 3000, 100).Num("e", "底板底埋深 mm", 1000, 50).Num("toe", "墙趾长 mm", 600, 0).Num("heel", "墙踵长 mm", 1500, 0).Num("b", "底板厚 mm", 350, 10).Num("t1", "墙顶厚 mm", 200, 10).Num("t2", "墙根厚 mm", 350, 10); break;
            case 5: a.Num("w", "宽 mm", 900, 50).Num("i", "坡度 %", 4, 0).Num("t", "厚 mm", 150, 10); break;
            case 6: a.Num("w", "净宽 mm", 300, 20).Num("dep", "净深 mm", 400, 20).Num("t", "壁厚 mm", 120, 10).Num("b", "底厚 mm", 120, 10); break;
            case 7: a.Num("w", "底宽 mm", 1000, 20).Num("dep", "深 mm", 1000, 20).Num("m", "边坡（每深 1 放宽多少）", 1, 0).Num("t", "衬砌厚 mm", 100, 10); break;
            case 8: a.Num("w", "宽 mm", 150, 10).Num("h", "总高 mm", 350, 10).Num("up", "露出路面 mm", 150, 0).Num("cf", "倒角 mm", 20, 0); break;
        }
        a.Choice("z", "高程", new[] { "用路径线自己的高度", "起点在下面的标高上，按纵坡走" }).Choice("lv", "起点标高", lv.Select(l => l.Name).ToList(), Math.Max(0, lv.FindIndex(l => l.Id == c.Level().Id))).Num("dz", "再抬高 mm", 0).Num("gr", "纵坡 %（正数往终点上坡）", 0).Num("seg", "节段长 mm（0 表示不分）", 0, 0).Num("gap", "节段间缝宽 mm", 20, 0).Bool("rev", "路径反向", false).Bool("flip", "断面左右对调", false).Choice("mat", "材质", mn).Choice("cat", "类别", new[] { "常规模型", "结构基础", "场地", "墙" }).Text("name", "名称", kinds[m].Split('（', '、')[0]);
        List<List<P2>> Sec()
        {
            if (m == 4 && a.N("b") > a.N("e") + a.N("h")) throw new KitException("底板比墙还高。"); if (m == 4 && a.N("t1") > a.N("t2")) throw new KitException("墙顶厚不能大于墙根厚。"); if (m == 8 && a.N("cf") >= Math.Min(a.N("w"), a.N("h"))) throw new KitException("倒角太大。");
            return m switch
            {
                0 => Sections.Box(a.S("cells").Split(',', '，', ' ', '、').Where(x => x.Length > 0).Select(x => Csv.Num(x, out double v) && v > 0 ? v : throw new KitException("孔宽要填正数。")).ToList(), a.N("h"), a.N("top"), a.N("bot"), a.N("side"), a.N("mid"), a.N("hn"), 0), 1 => Sections.Arch(a.N("b"), a.N("hw"), a.N("f"), a.N("t"), a.N("bot")), 2 => Sections.Ring(a.N("dia"), a.N("t")),
                3 => Sections.Gravity(a.N("h"), a.N("e"), a.N("top"), a.N("m")), 4 => Sections.Cantilever(a.N("h"), a.N("e"), a.N("toe"), a.N("heel"), a.N("b"), a.N("t1"), a.N("t2")), 5 => Sections.Apron(a.N("w"), a.N("i"), a.N("t")), 6 => Sections.Ditch(a.N("w"), a.N("dep"), a.N("t"), a.N("b")), 7 => Sections.Canal(a.N("w"), a.N("dep"), a.N("m"), a.N("t")), 8 => Sections.Kerb(a.N("w"), a.N("h"), a.N("up"), a.N("cf")), _ => own!
            };
        }
        a.Preview(x => SweepPreview.Make(Sec(), x.B("flip"))); if (!a.Show()) return; var sec = Sec();
        var ft = sec.Select(l => { var q = l.Select(p => new P2((a.B("flip") ? -p.X : p.X) / K.Mm, p.Y / K.Mm)).ToList(); if (a.B("flip")) q.Reverse(); return q; }).ToList(); var cat = new[] { BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Site, BuiltInCategory.OST_Walls }[a.I("cat")]; ElementId? mat = a.I("mat") > 0 ? mats[a.I("mat") - 1].Id : null; double area = Sections.Net(sec) / 1e6;
        var rows = new List<object[]>(); var ids = new List<ElementId>(); (int Ok, List<string> Fail) r = (0, new List<string>()); int no = 0; string run = DateTime.Now.ToString("MMddHHmmss");
        _c = c; c.Tx(Title, () => r = c.Each(chains, ch => $"第 {++no} 条路径", ch =>
        {
            var pts = K.Points(ch); if (a.B("rev")) pts.Reverse(); bool closed = pts.Count > 3 && pts[0].DistanceTo(pts[pts.Count - 1]) < K.Ft(2); if (closed) pts.RemoveAt(pts.Count - 1); if (a.I("z") == 1) { double z0 = lv[a.I("lv")].ProjectElevation, s = 0; for (int i = 0; i < pts.Count; i++) { if (i > 0) s += pts[i].Flat().DistanceTo(pts[i - 1].Flat()); pts[i] = pts[i].At(z0 + s * a.N("gr") / 100); } if (closed && a.N("gr") != 0) throw new KitException("闭合路径不能带纵坡"); }
            pts = pts.Select(p => p + XYZ.BasisZ * K.Ft(a.N("dz"))).ToList(); double seg = K.Ft(a.N("seg")); int k = 0;
            void Make(List<XYZ> q, bool loop) { double len = 0; for (int i = 1; i < q.Count; i++) len += q[i].DistanceTo(q[i - 1]); if (loop) len += q[0].DistanceTo(q[q.Count - 1]); double L = len * 0.3048; k++; string n = $"{a.S("name")}{no}-{k}"; var ds = K.Shape(d, MeshBuilder.Sweep(q, ft, loop, mat), n, $"{Tag} {run} {n}（长 {L:0.00} m，体积 {L * area:0.00} m³）", cat); ids.Add(ds.Id); rows.Add(new object[] { n, Math.Round(L, 3), Math.Round(area, 4), Math.Round(L * area, 3), Math.Round(q[0].Z * 0.3048, 3), Math.Round(q[q.Count - 1].Z * 0.3048, 3) }); }
            if (seg <= 0) { Make(pts, closed); return; } if (closed) pts.Add(pts[0]); var cum = new List<double> { 0 }; for (int i = 1; i < pts.Count; i++) cum.Add(cum[i - 1] + pts[i].DistanceTo(pts[i - 1])); XYZ At(double s) { int i = 1; while (i < cum.Count - 1 && cum[i] < s) i++; return pts[i - 1] + (pts[i] - pts[i - 1]) * ((s - cum[i - 1]) / (cum[i] - cum[i - 1])); }
            foreach (var (p, q) in Sections.Split(cum.Last(), seg, K.Ft(a.N("gap")))) { var l = new List<XYZ> { At(p) }; for (int i = 0; i < pts.Count; i++) if (cum[i] > p + 0.003 && cum[i] < q - 0.003) l.Add(pts[i]); l.Add(At(q)); Make(l, false); }
        }));
        if (rows.Count == 0) { c.Done("没有生成。", r.Fail); return; } c.Select(ids);
        Sheet.View(Title, $"生成了 {rows.Count} 段，总长 {rows.Sum(x => (double)x[1]):0.00} m，体积约 {rows.Sum(x => (double)x[3]):0.00} m³（断面积×中线长，转角处略有出入）。" + (r.Fail.Count > 0 ? "没做成：" + string.Join("；", r.Fail) : ""), new[] { "名称", "长 m", "断面积 m²", "体积 m³", "起点高程 m", "终点高程 m" }, rows, i => c.Ui.ShowElements(ids[i]));
    }
    private Ctx _c = null!;
    private static bool PathOk(Element e) => K.CurveOf(e) is Curve c && c.IsBound && e is not ReferencePlane;
}
