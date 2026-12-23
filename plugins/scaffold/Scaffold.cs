using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.Scaffold;

namespace KaifaTools.Commands;

/// <summary>沿外墙或闭合线搭落地双排脚手架，出杆件、扣件数量并验算。</summary>
public class ScaffoldCommand : KitCommand
{
    protected override string Title => "双排脚手架"; private const string Tag = "THL脚手架";
    private const string Note = "验算是按 JGJ 130-2011 的手算，专项方案要由专业人员编制和审核，超过 24 m 或 50 m 还有专门要求。";
    private static int Col(string k) => k switch { "脚手板" => Scene.Wood, "剪刀撑" => 0xC0392B, "连墙件" => Scene.Rebar2, "栏杆" => Scene.Accent, _ => Scene.Steel };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, Note, "沿选中的外墙或闭合线搭架子", "删除生成过的脚手架"); if (m < 0) return; if (m == 1) { int k = 0; c.Tx(Title, () => k = K.DeleteMarked(d, Tag)); c.Done($"删了 {k} 个。"); return; }
        var es = c.SelectedOrPick(e => e is Wall { Location: LocationCurve } || e is CurveElement, "首尾相接的外墙或线"); var walls = es.OfType<Wall>().ToList(); var ch = K.Chains(es.Select(e => K.CurveOf(e)!)); if (ch.Count != 1) throw new KitException($"选中的墙或线接成了 {ch.Count} 段，要首尾相接成一条。可以先画一圈模型线再选。");
        var raw = K.Points(ch[0]).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList(); bool closed = raw.Count > 3 && (raw[0] - raw[raw.Count - 1]).Len < 5; var path = closed ? Geo.Clean(raw.Take(raw.Count - 1).ToList(), 1) : raw; if (closed && Geo.Area(path) < 0) path.Reverse(); double half = walls.Count > 0 ? walls.Max(w => w.Width) * K.Mm / 2 : 0;
        double z0 = c.Level().ProjectElevation * K.Mm, h0 = walls.Count > 0 ? walls.Max(w => w.get_BoundingBox(null)?.Max.Z ?? 0) * K.Mm - z0 : 20000; var a = new Ask(Title, $"{(closed ? "闭合" : "不闭合")}，总长 {ch[0].Sum(x => x.Length) * U.M:0.0} m。" + Note, "scaffold"); if (!closed) a.Choice("side", "架子在走向的", new[] { "右边", "左边" });
        a.Num("z0", "架子底标高 m（项目标高）", Math.Round(z0 / 1000, 3)).Num("h", "搭设高度 m", Math.Max(3, Math.Round((h0 + 1500) / 1000, 1)), 2, 50).Num("la", "立杆纵距 mm", 1500, 600, 2000).Num("lb", "立杆横距 mm", 1050, 600, 1550).Num("st", "步距 mm", 1800, 900, 2000).Num("in", "内立杆离墙面 mm", 300, 50, 1000).Num("dia", "钢管外径 mm", 48.3, 30, 100).Num("t", "钢管壁厚 mm", 3.6, 2, 8, "旧管按实测壁厚填").Num("ts", "连墙件竖向几步一设", 2, 1, 3).Num("tj", "连墙件水平几跨一设", 3, 1, 3).Num("bd", "铺脚手板的层数", 2, 1, 20).Bool("br", "外立面设剪刀撑", true)
            .Num("q", "施工均布活荷载 kN/m²", 3, 1, 5, "结构架 3，装修架 2").Num("live", "同时施工层数", 1, 1, 4).Num("w0", "基本风压 kN/m²（10 年一遇）", 0.3, 0, 2).Num("uz", "风压高度变化系数", 1.23, 0.5, 4, "B 类：10 m 1.00，20 m 1.23，30 m 1.39，50 m 1.62").Num("us", "风荷载体型系数", 1.0, 0.1, 2, "密目网全封闭时按 1.0φ–1.3φ").Num("cap", "一个连墙件能承受的力 kN", 12, 1, 100, "单扣件 8，双扣件 12").Num("fg", "地基承载力特征值 kPa", 120, 20, 1000).Num("pad", "每根立杆垫板面积 m²", 0.2, 0.02, 2);
        ScaffoldMath.Set S() => new ScaffoldMath.Set { La = a.N("la"), Lb = a.N("lb"), H = a.N("st"), In = a.N("in") + half, Height = a.N("h") * 1000, Z0 = a.N("z0") * 1000, Dia = a.N("dia"), Thick = a.N("t"), TieStep = (int)a.N("ts"), TieSpan = (int)a.N("tj"), Boards = (int)a.N("bd"), Brace = a.B("br"), Closed = closed }; IList<P2> Path() => !closed && a.I("side") == 1 ? Enumerable.Reverse(path).ToList() : path;
        a.Preview(_ => { var l = ScaffoldMath.Make(Path(), S()); return l.Show(Col, $"立杆 {l.Count(b => b.Kind.EndsWith("立杆", StringComparison.Ordinal))} 根。"); }); if (!a.Show()) return; var s = S(); var list = ScaffoldMath.Make(Path(), s); if (list.Count > 20000) throw new KitException($"有 {list.Count} 根杆件，太多了。请分段搭。");
        var chk = ScaffoldMath.Check(s, a.N("q"), (int)a.N("live"), a.N("w0"), a.N("uz"), a.N("us"), a.N("cap"), a.N("fg"), a.N("pad")); double kg = ScaffoldMath.Tube(s.Dia, s.Thick).KgM; int Cnt(string k) => list.Count(b => b.Kind == k); int right = Cnt("横向水平杆") * 2 + Cnt("内立杆") * (int)(s.Height / s.H) + Cnt("外立杆") * (int)(s.Height / s.H) * 3, spin = (int)Math.Ceiling(list.Where(b => b.Kind == "剪刀撑").Sum(b => b.Len) / 2500), butt = list.Where(b => b.Kind != "脚手板").Sum(b => (int)(b.Len / 6000)); double net = list.Where(b => b.Kind == "栏杆").GroupBy(b => (b.A.X, b.A.Y, b.B.X, b.B.Y)).Sum(g => g.First().Len) / 1000 * s.Height / 1000;
        var rows = chk.Select(x => new object[] { "验算", x.Item, Math.Round(x.Value, 2), Math.Round(x.Limit, 2), x.Unit, x.Value <= x.Limit ? "满足" : "不满足" }).Concat(list.Total().Select(t => new object[] { "材料", t.Kind + " " + t.Size, t.N, Math.Round(t.M, 1), "根 / m", t.Kind == "脚手板" ? "" : $"{t.M * kg:0} kg" })).Concat(new[] { new object[] { "材料", "直角扣件", right, "", "个", "估算" }, new object[] { "材料", "旋转扣件", spin, "", "个", "估算" }, new object[] { "材料", "对接扣件（按 6 m 管）", butt, "", "个", "估算" }, new object[] { "材料", "密目安全网", Math.Round(net, 1), "", "m²", "" } }).ToList();
        int bad = chk.Count(x => x.Value > x.Limit); if (Sheet.Pick(Title, (bad == 0 ? "验算各项都满足。" : $"有 {bad} 项验算不满足，建议返回调整间距。") + "确定后生成模型。\n" + Note, new[] { "类别", "项目", "数值 / 根数", "限值 / 总长", "单位", "结论 / 重量" }, rows, "生成") is null) return;
        c.Tx(Title, () => BarRvt.Build(d, list, "脚手架", Tag + DateTime.Now.ToString("HHmmss"), BuiltInCategory.OST_GenericModel, Col)); c.Done($"生成了 {list.Count} 根杆件，按种类分组。重新搭之前可以用「删除生成过的脚手架」清掉。");
    }
}
