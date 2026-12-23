using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.EgressCheck;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>疏散：算人数和各层所需疏散宽度，和疏散门、楼梯比较；无障碍：门净宽、走道净宽、回转空间、坡道坡度。</summary>
public class EgressCheckCommand : KitCommand
{
    protected override string Title => "疏散与无障碍检查";
    private const string Note = "数值都可以改，默认取常用条文；条文适用条件要由建筑专业逐项核对。";

    internal override void Run(Ctx c) { int m = Menu.Show(Title, Note, "疏散人数和疏散宽度", "无障碍：门、走道、回转空间、坡道"); if (m == 0) Egress(c); else if (m == 1) Access(c); }

    private static List<Room> Rooms(Ctx c) { var s = c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); if (s.Count == 0) s = c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>().Where(r => r.Area > 0).ToList(); return s.Count > 0 ? s : throw new KitException("项目里没有已放置的房间。"); }
    private static bool Has(string n, string keys) => keys.Split('|', ' ').Any(k => k.Length > 0 && n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
    private static Phase Ph(Document d) => d.Phases.get_Item(d.Phases.Size - 1);
    private static string Nm(Room? r) => r?.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
    /// <summary>门扇能走过去的净宽 mm：洞宽减门框和门扇。</summary>
    private static double Clear(FamilyInstance f, double sub) => (K.LenMm(f, "净宽", "通行净宽") is { } n) ? n : Math.Max(0, (K.LenMm(f, "宽度", "Width", "粗略宽度") ?? 0) - sub);

    private void Egress(Ctx c)
    {
        var d = c.Doc; var rooms = Rooms(c); int fl = rooms.Where(r => r.Level != null && r.Level.ProjectElevation > -0.5).Select(r => r.Level.Id).Distinct().Count();
        var a = new Ask(Title, $"{rooms.Count} 个房间。人数 = 面积 × 人员密度，按 GB 50016 5.5.21 用百人宽度指标算每层所需疏散总净宽。\n" + Note, "egress").Memo("tb", "人员密度：关键字 = 人/m²（* 是其他）", EgressMath.Density, 10, "商业各层密度不同，见 GB 50016 表 5.5.21-2；有固定座位的按座位数 1.1 倍").Num("p100", "百人疏散净宽 m", EgressMath.Per100(fl), 0.3, 2, "一、二级耐火：1–2 层 0.65，3 层 0.75，4 层及以上 1.00").Num("min", "每层最少总净宽 m", 1.1, 0, 10).Text("st", "楼梯间房间名关键字", "楼梯|前室", true).Num("sub", "门洞宽减多少是净宽 mm", 100, 0, 400).Num("d", "疏散门最小净宽 mm", 800, 500, 2000, "GB 55037：疏散门净宽不应小于 0.80 m"); if (!a.Show()) return;
        var tb = a.Lines("tb").Select(l => { int i = l.IndexOf('='); return i > 0 && Csv.Num(l.Substring(i + 1).Trim(), out double v) && v >= 0 ? (K: l.Substring(0, i).Trim(), V: v) : throw new KitException($"人员密度这行看不懂：{l}"); }).ToList(); double Den(string n) => tb.Where(x => x.K != "*" && Has(n, x.K)).Concat(tb.Where(x => x.K == "*")).Select(x => x.V).DefaultIfEmpty(0).First();
        var info = rooms.Select(r => (R: r, N: Nm(r), A: r.Area * U.M2, P: Math.Ceiling(r.Area * U.M2 * Den(Nm(r)) - 1e-9))).ToList(); var ph = Ph(d); var exits = c.Cat(BuiltInCategory.OST_Doors).OfType<FamilyInstance>().Select(f => (F: f, A: f.get_FromRoom(ph), B: f.get_ToRoom(ph))).Where(x => Has(Nm(x.A), a.S("st")) != Has(Nm(x.B), a.S("st")) || (x.A is null) != (x.B is null) && x.F.Host is Wall { WallType.Function: WallFunction.Exterior }).Select(x => (x.F, L: (x.A ?? x.B)?.Level, W: Clear(x.F, a.N("sub")), To: Nm(x.A) + " → " + (x.B is null ? "室外" : Nm(x.B)))).ToList();
        var rows = info.GroupBy(x => x.R.Level.Id).OrderBy(g => g.First().R.Level.ProjectElevation).Select(g => { double p = g.Sum(x => x.P), need = p <= 0 ? 0 : EgressMath.Need(p, a.N("p100"), a.N("min")), have = exits.Where(e => e.L?.Id == g.Key).Sum(e => e.W) / 1000; int k = exits.Count(e => e.L?.Id == g.Key); return new object[] { g.First().R.Level.Name, Math.Round(g.Sum(x => x.A), 1), p, Math.Round(need, 2), k, Math.Round(have, 2), p <= 0 ? "没有人员" : have < need ? "宽度不够" : k < 2 ? "只有一个出口，核对能否设一个" : "满足" }; }).ToList(); double run = 0; for (int i = rows.Count - 1; i >= 0; i--) run = Math.Max(run, (double)rows[i][3]);
        var narrow = exits.Where(e => e.W < a.N("d") - 0.5).ToList(); Sheet.View(Title, $"总人数 {info.Sum(x => x.P):0}。首层外门总净宽应按人数最多的一层算，至少 {run:0.00} m。{(narrow.Count > 0 ? narrow.Count + $" 樘疏散门净宽小于 {a.N("d")} mm，已在模型里选中。" : "")}\n出口按「通向楼梯间或前室的门」和「外墙上通室外的门」统计，没有按楼梯梯段宽度取小值。" + Note, new[] { "楼层", "面积 m²", "人数", "需要净宽 m", "出口数", "现有净宽 m", "判断" }, rows); if (narrow.Count > 0) c.Select(narrow.Select(e => e.F.Id));
        if (c.SaveFile("Excel|*.xlsx", "疏散计算.xlsx") is { } f) Xlsx.Write(f, ("各层", new[] { "楼层", "面积 m²", "人数", "需要净宽 m", "出口数", "现有净宽 m", "判断" }, rows), ("房间", new[] { "楼层", "编号", "房间", "面积 m²", "人/m²", "人数" }, info.Select(x => new object[] { x.R.Level.Name, x.R.Number, x.N, Math.Round(x.A, 1), Den(x.N), x.P })), ("出口", new[] { "构件 ID", "楼层", "类型", "通向", "净宽 mm" }, exits.Select(e => new object[] { e.F.Id.V(), e.L?.Name ?? "", K.TypeName(e.F), e.To, Math.Round(e.W) })));
    }

    private void Access(Ctx c)
    {
        var d = c.Doc; var a = new Ask(Title, "只检查名字里有关键字的房间和相关的门。\n" + Note, "access").Text("keys", "要检查的房间名关键字（空 = 全部）", "无障碍|走廊|走道|大堂|门厅|卫生间").Num("door", "门通行净宽 mm", 800, 500, 2000, "GB 55019：新建门不应小于 900，改建不应小于 800").Num("sub", "门洞宽减多少是净宽 mm", 100, 0, 400).Text("cor", "走道关键字", "走廊|走道").Num("corw", "走道净宽 mm", 1200, 600, 5000, "GB 55019：无障碍通道不应小于 1200，人流多的宜 1800").Text("turn", "要有回转空间的房间关键字", "无障碍|门厅|大堂").Num("dia", "回转直径 mm", 1500, 900, 3000).Num("slope", "坡道最大坡度 1:", 12, 6, 50); if (!a.Show()) return;
        var rooms = Rooms(c).Where(r => a.S("keys").Length == 0 || Has(Nm(r), a.S("keys"))).ToList(); var ids = new HashSet<ElementId>(rooms.Select(r => r.Id)); var rows = new List<object[]>(); var es = new List<Element>(); void Add(Element e, string what, string name, double v, double lim, string unit) { rows.Add(new object[] { e.Id.V(), what, name, Math.Round(v, 1), lim, unit }); es.Add(e); } var ph = Ph(d); int nd = 0, nr = 0, np = 0;
        foreach (var f in c.Cat(BuiltInCategory.OST_Doors).OfType<FamilyInstance>()) { Room? A = f.get_FromRoom(ph), B = f.get_ToRoom(ph); if (!(A != null && ids.Contains(A.Id) || B != null && ids.Contains(B.Id))) continue; nd++; double w = Clear(f, a.N("sub")); if (w < a.N("door") - 0.5) Add(f, "门净宽不够", K.TypeName(f) + "，" + Nm(A) + "–" + Nm(B), w, a.N("door"), "mm"); }
        foreach (var r in rooms)
        {
            var loops = (r.GetBoundarySegments(new SpatialElementBoundaryOptions()) ?? new List<IList<BoundarySegment>>()).Select(l => Geo.Clean(l.SelectMany(s => s.GetCurve().Tessellate().Skip(1)).Select(p => new P2(p.X * K.Mm, p.Y * K.Mm)).ToList())).Where(l => l.Count > 2).ToList(); if (loops.Count == 0) continue; nr++; var (_, R) = EgressMath.Circle(loops);
            if (a.S("cor").Length > 0 && Has(Nm(r), a.S("cor"))) { double area = r.Area * U.M2 * 1e6, per = r.Perimeter * K.Mm, q = per * per / 4 - 4 * area, w = q > 0 ? (per / 2 - Math.Sqrt(q)) / 2 : R * 2; if (Math.Min(w, R * 2) < a.N("corw") - 1) Add(r, "走道偏窄（平均净宽）", r.Number + " " + Nm(r), Math.Min(w, R * 2), a.N("corw"), "mm"); }
            if (a.S("turn").Length > 0 && Has(Nm(r), a.S("turn")) && R * 2 < a.N("dia") - 1) Add(r, "放不下回转圆", r.Number + " " + Nm(r), R * 2, a.N("dia"), "mm");
        }
        foreach (var e in c.Cat(BuiltInCategory.OST_Ramps)) { var top = K.Solids(e).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.FaceNormal.Z is > 0.5 and < 0.99995 && f.Area > 2).ToList(); if (top.Count == 0) continue; np++; double t = top.Max(f => Math.Sqrt(1 - f.FaceNormal.Z * f.FaceNormal.Z) / f.FaceNormal.Z); if (t > 1 / a.N("slope") + 1e-4) Add(e, "坡道太陡（1:X）", K.TypeName(e), 1 / t, a.N("slope"), "1:X"); }
        if (rows.Count == 0) { c.Say($"查了 {nd} 樘门、{nr} 个房间、{np} 条坡道，没有发现问题。\n没有考虑家具和卫生洁具占的位置，扶手、低位设施、提示盲道也要人工看。"); return; }
        Sheet.View(Title, $"查了 {nd} 樘门、{nr} 个房间、{np} 条坡道，{rows.Count} 处要看。没有考虑家具洁具占的位置，扶手、低位设施、盲道要人工看。\n" + Note, new[] { "构件 ID", "问题", "位置", "实际", "要求", "单位" }, rows, i => { c.Select(new[] { es[i].Id }); c.Ui.ShowElements(es[i].Id); }); c.Select(es.Select(e => e.Id));
    }
}
