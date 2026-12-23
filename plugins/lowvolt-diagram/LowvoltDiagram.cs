using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>弱电系统图：按楼层和设备类型数末端，画成竖向系统图，并出点位表。</summary>
public class LowvoltDiagramCommand : KitCommand
{
    protected override string Title => "弱电系统图与点位表";
    private static readonly (string N, BuiltInCategory C)[] Cats = { ("数据（网络）", BuiltInCategory.OST_DataDevices), ("通讯（广播等）", BuiltInCategory.OST_CommunicationDevices), ("电话", BuiltInCategory.OST_TelephoneDevices), ("安防（监控、门禁）", BuiltInCategory.OST_SecurityDevices), ("火警", BuiltInCategory.OST_FireAlarmDevices), ("护理呼叫", BuiltInCategory.OST_NurseCallDevices) };

    internal override void Run(Ctx c)
    {
        var src = new List<(int K, string Type, double Z, FamilyInstance E, bool Own)>(); void One(Document d, Transform t, bool own) { for (int k = 0; k < Cats.Length; k++) foreach (var f in new FilteredElementCollector(d).OfCategory(Cats[k].C).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()) { if (f.SuperComponent != null) continue; var p = f.Location is LocationPoint l ? l.Point : f.get_BoundingBox(null) is { } b ? (b.Min + b.Max) / 2 : null; if (p != null) src.Add((k, K.TypeName(f), t.OfPoint(p).Z, f, own)); } } One(c.Doc, Transform.Identity, true); foreach (var l in c.Links()) One(l.Doc, l.T, false); if (src.Count == 0) throw new KitException("项目和链接里都没有数据、通讯、电话、安防、火警、护理呼叫这几类设备。");
        var have = Enumerable.Range(0, Cats.Length).Where(k => src.Any(s => s.K == k)).ToList(); var a = new Ask(Title, $"共 {src.Count} 个末端（含链接）。每个系统画一张：一层一行，一种设备一格，竖线是主干。主干线缆规格是你填的文字，不做选型。", "lowvolt-diagram").Checks("ks", "要画的系统", have.Select(k => $"{Cats[k].N}：{src.Count(s => s.K == k)} 个").ToList(), true, 6).Combo("room", "机房（主机）名称", new[] { "弱电机房", "消防控制室", "网络机房" }, "弱电机房").Num("rl", "机房在第几个标高（从下往上数）", 1, 1, 200).Text("tr", "主干线缆文字", "主干").Text("br", "支线文字", "").Num("per", "每层接线箱最多带几个点（0 = 不算箱）", 24, 0, 1000).Text("bx", "接线箱名称", "弱电箱").Bool("emp", "没有设备的楼层也画", false).Num("sc", "视图比例 1:", 1, 1, 500); if (!a.Show()) return; var ks = a.L("ks").Select(i => have[i]).ToList(); if (ks.Count == 0) throw new KitException("至少勾一个系统。");
        var lv = c.Levels(); int L(double z) { int i = lv.FindLastIndex(l => l.ProjectElevation <= z + K.Ft(50)); return Math.Max(0, i); } var data = src.Where(s => ks.Contains(s.K)).Select(s => (s.K, s.Type, L: L(s.Z), s.E, s.Own)).ToList(); double q = a.N("sc"); View? last = null; int root = Math.Min(lv.Count, (int)a.N("rl")) - 1, per = (int)a.N("per");
        c.Tx(Title, () =>
        {
            foreach (int k in ks)
            {
                var ds = data.Where(x => x.K == k).ToList(); var ty = ds.GroupBy(x => x.Type).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList(); var fl = Enumerable.Range(0, lv.Count).Where(i => a.B("emp") || i == root || ds.Any(x => x.L == i)).ToList(); var v = K.Drafting(c.Doc, "弱电系统图 " + Cats[k].N, (int)q); last = v; var p = new Pen(v); double h = 24 * q, w = 34 * q, x0 = 30 * q, bx = x0 + 22 * q, dx = bx + 34 * q, right = dx + w * Math.Max(1, ty.Count);
                p.Text(x0, fl.Count * h + 12 * q, Cats[k].N + "系统图"); for (int r = 0; r < fl.Count; r++)
                {
                    double y = r * h, my = y + h * 0.45; int f = fl[r]; p.Line(0, y, right, y); p.Text(2 * q, y + h - 4 * q, lv[f].Name); var here = ds.Where(x => x.L == f).ToList(); if (f == root) { p.Rect(x0 - 2 * q, y + 2 * q, x0 + 14 * q, y + 7 * q, true); p.Text(x0 - 2 * q, y + 12 * q, a.S("room")); } if (here.Count == 0) continue; p.Line(x0 + 6 * q, my, bx, my); double boxR = bx; if (per > 0) { int nb = (here.Count + per - 1) / per; p.Rect(bx, my - 4 * q, bx + 16 * q, my + 4 * q); p.Text(bx + q, my + 8 * q, $"{a.S("bx")}×{nb}"); boxR = bx + 16 * q; }
                    if (a.S("br").Length > 0) p.Text(boxR + q, my + 4 * q, a.S("br")); double end = dx; for (int t = 0; t < ty.Count; t++) { int n = here.Count(x => x.Type == ty[t]); if (n == 0) continue; double cx = dx + t * w + 6 * q; p.Line(cx, my, cx, my - 4 * q); p.Circle(cx, my - 6 * q, 2 * q); p.Text(cx + 3 * q, my - 4 * q, "×" + n); end = cx; } p.Line(boxR, my, end, my);
                }
                p.Line(0, fl.Count * h, right, fl.Count * h); int rr = fl.IndexOf(root), top = fl.FindLastIndex(f => ds.Any(x => x.L == f)), low = fl.FindIndex(f => ds.Any(x => x.L == f)); double ry = rr * h + 7 * q; p.Line(x0 + 6 * q, Math.Min(ry, low * h + h * 0.45), x0 + 6 * q, Math.Max(ry, top * h + h * 0.45), true); p.Text(x0 + 7 * q, Math.Max(ry, top * h + h * 0.45) + 4 * q, a.S("tr")); for (int t = 0; t < ty.Count; t++) p.Text(dx + t * w, -4 * q, ty[t].Split('：') is { Length: 2 } z ? z[0] + "\n" + z[1] : ty[t]);
            }
        }); if (last != null) c.Ui.ActiveView = last; var hd = new[] { "系统", "设备" }.Concat(lv.Select(l => l.Name)).Concat(new[] { "合计" }).ToArray(); var gs = data.GroupBy(x => (x.K, x.Type)).OrderBy(g => g.Key.K).ThenBy(g => g.Key.Type, StringComparer.CurrentCulture).ToList(); var rows = gs.Select(g => new object[] { Cats[g.Key.K].N, g.Key.Type }.Concat(Enumerable.Range(0, lv.Count).Select(i => g.Count(x => x.L == i) is var n && n > 0 ? n : (object)"")).Concat(new object[] { g.Count() }).ToArray()).ToList();
        Sheet.View(Title, $"画了 {ks.Count} 张系统图，下面是点位表。只反映设备数量和楼层，线路走向和设备选型要自己补。", hd, rows, i => c.Select(gs[i].Where(x => x.Own).Select(x => x.E.Id))); if (c.SaveFile("Excel|*.xlsx", "弱电点位表.xlsx") is { } fn) Xlsx.Write(fn, ("点位表", hd, rows));
    }
}
