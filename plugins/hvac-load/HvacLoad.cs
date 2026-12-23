using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.HvacLoad;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按房间估算冷热负荷和新风量：指标法，或按外墙外窗屋面算稳态热负荷。</summary>
public class HvacLoadCommand : KitCommand
{
    protected override string Title => "房间冷热负荷估算";
    private const string Note = "这是方案和初步设计阶段的估算，不能代替逐时冷负荷计算书，正式图纸要由暖通专业复核。";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, Note, "按面积指标估算：冷、热、新风", "按围护结构算冬季热负荷（外墙、外窗、屋面、地面、冷风渗透）"); if (m < 0) return; var d = c.Doc;
        var rooms = c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); if (rooms.Count == 0) rooms = c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>().Where(r => r.Area > 0).ToList(); if (rooms.Count == 0) throw new KitException("项目里没有已放置的房间。");
        rooms = rooms.OrderBy(r => r.Level?.ProjectElevation ?? 0).ThenBy(r => r.Number, StringComparer.CurrentCulture).ToList(); var ps = new[] { "（不写）" }.Concat(NumParams(rooms)).ToList(); string intro = $"{rooms.Count} 个房间" + (c.Selected(e => e is Room).Count > 0 ? "（已选中的）" : "（全部）") + "。" + Note; List<object[]> rows; string[] heads; double[] cool, heat;
        if (m == 0)
        {
            var a = new Ask(Title, intro, "hvac-load-0").Memo("tb", "指标表：关键字 = 冷 W/m² 热 W/m² 人/m² 新风 m³/(h·人)", LoadMath.Default, 11, "从上往下找，先对上的先用；* 是其他房间。指标是常用范围的中间值，请改成项目所在地的").Num("ks", "同时使用系数（汇总用）", 0.85, 0.1, 1).Combo("pc", "冷负荷写进参数（W）", ps, ps[0]).Combo("ph", "热负荷写进参数（W）", ps, ps[0]); if (!a.Show()) return;
            var tb = LoadMath.Parse(a.Lines("tb")); var rs = rooms.Select(r => LoadMath.Find(tb, r.Name) ?? throw new KitException($"房间「{r.Name}」没有对上指标，请在表里加一行 *。")).ToList(); var ar = rooms.Select(r => r.Area * U.M2).ToArray(); cool = rooms.Select((_, i) => ar[i] * rs[i].Cool).ToArray(); heat = rooms.Select((_, i) => ar[i] * rs[i].Heat).ToArray();
            heads = new[] { "楼层", "编号", "房间", "面积 m²", "冷指标", "冷负荷 W", "热指标", "热负荷 W", "人数", "新风 m³/h" }; rows = rooms.Select((r, i) => { double p = Math.Ceiling(ar[i] * rs[i].Density - 1e-9); return new object[] { r.Level?.Name ?? "", r.Number, Name(r), Math.Round(ar[i], 1), rs[i].Cool, Math.Round(cool[i]), rs[i].Heat, Math.Round(heat[i]), p, Math.Round(p * rs[i].Fresh) }; }).ToList();
            Sheet.View(Title, $"冷负荷合计 {cool.Sum() / 1000:0.0} kW，乘同时使用系数后 {cool.Sum() * a.N("ks") / 1000:0.0} kW；热负荷合计 {heat.Sum() / 1000:0.0} kW；新风 {rows.Sum(x => (double)x[9]):0} m³/h。" + Note, heads, rows); Write(c, rooms, (a.S("pc"), cool), (a.S("ph"), heat)); return;
        }
        var b = new Ask(Title, intro + "\n外墙按墙类型的「功能 = 外部」来认。", "hvac-load-1").Num("tn", "室内设计温度 ℃", 20, 5, 30).Num("tw", "供暖室外计算温度 ℃", -5, -45, 15, "按 GB 50736 附录 A 查项目所在地").Num("kw", "外墙传热系数 W/(m²·K)", 0.6, 0.05, 5).Num("kg", "外窗、外门、幕墙", 2.2, 0.3, 7).Num("kr", "屋面（顶层房间）", 0.4, 0.05, 5).Num("kf", "底层地面（折算）", 0.3, 0, 3).Num("n", "冷风渗透换气次数 次/h", 0.5, 0, 5).Bool("or", "按朝向修正", true).Bool("top", "最高一层房间按屋面算", true).Bool("bot", "最低一层房间按地面算", true).Combo("ph", "热负荷写进参数（W）", ps, ps[0]); if (!b.Show()) return;
        double dt = b.N("tn") - b.N("tw"); if (dt <= 0) throw new KitException("室内温度要高于室外温度。"); double top = rooms.Max(r => r.Level?.ProjectElevation ?? 0), bot = rooms.Min(r => r.Level?.ProjectElevation ?? 0); XYZ o = Shared(d, XYZ.Zero); double north = Math.Atan2(Shared(d, XYZ.BasisY * 100).X - o.X, Shared(d, XYZ.BasisY * 100).Y - o.Y);
        var wins = new[] { BuiltInCategory.OST_Windows, BuiltInCategory.OST_Doors }.SelectMany(x => c.Cat(x)).OfType<FamilyInstance>().Where(f => f.Host is Wall).GroupBy(f => f.Host.Id).ToDictionary(g => g.Key, g => g.ToList()); cool = heat = new double[rooms.Count]; rows = new List<object[]>(); heads = new[] { "楼层", "编号", "房间", "面积 m²", "外墙 W", "外窗门 W", "屋面 W", "地面 W", "渗透 W", "合计 W", "W/m²" }; int noExt = 0;
        for (int i = 0; i < rooms.Count; i++)
        {
            var r = rooms[i]; double h = (r.UnboundedHeight > 0.1 ? r.UnboundedHeight : K.Ft(3000)) * U.M, ar = r.Area * U.M2, qw = 0, qg = 0; int ext = 0; var used = new HashSet<ElementId>();
            foreach (var loop in r.GetBoundarySegments(new SpatialElementBoundaryOptions()) ?? new List<IList<BoundarySegment>>())
                foreach (var s in loop)
                {
                    if (d.GetElement(s.ElementId) is not Wall w || w.WallType.Function != WallFunction.Exterior) continue; ext++; var cv = s.GetCurve(); XYZ dir = (cv.GetEndPoint(1) - cv.GetEndPoint(0)).Flat(); if (dir.GetLength() < 1e-6) continue; XYZ mid = cv.Evaluate(0.5, true), nrm = dir.Normalize().Left(); if (r.IsPointInRoom((mid + nrm * 0.5).At(((r.Location as LocationPoint)?.Point.Z ?? mid.Z) + 1))) nrm = nrm.Negate();
                    double az = (Math.Atan2(nrm.X, nrm.Y) + north) * 180 / Math.PI, fa = 1 + (b.B("or") ? LoadMath.Orient(az) : 0), gross = cv.Length * U.M * h, g = 0;
                    if (w.WallType.Kind == WallKind.Curtain) g = gross;
                    else if (wins.TryGetValue(w.Id, out var fs)) foreach (var f in fs) if (f.Location is LocationPoint lp && cv.Project(lp.Point.At(cv.GetEndPoint(0).Z)) is { } pj && pj.Distance < w.Width + 0.5 && lp.Point.At(0).DistanceTo(pj.XYZPoint.At(0)) < w.Width + 0.5 && used.Add(f.Id)) g += (K.LenMm(f, "宽度", "Width", "粗略宽度") ?? 0) * (K.LenMm(f, "高度", "Height", "粗略高度") ?? 0) / 1e6;
                    g = Math.Min(g, gross); qg += LoadMath.Loss(b.N("kg"), g, dt, fa); qw += LoadMath.Loss(b.N("kw"), gross - g, dt, fa);
                }
            if (ext == 0) noExt++; double el = r.Level?.ProjectElevation ?? 0, qr = b.B("top") && Math.Abs(el - top) < 0.01 ? LoadMath.Loss(b.N("kr"), ar, dt) : 0, qf = b.B("bot") && Math.Abs(el - bot) < 0.01 ? LoadMath.Loss(b.N("kf"), ar, dt) : 0, qi = ext > 0 ? LoadMath.Infiltration(b.N("n"), ar * h, dt, b.N("tw")) : 0; heat[i] = qw + qg + qr + qf + qi;
            rows.Add(new object[] { r.Level?.Name ?? "", r.Number, Name(r), Math.Round(ar, 1), Math.Round(qw), Math.Round(qg), Math.Round(qr), Math.Round(qf), Math.Round(qi), Math.Round(heat[i]), Math.Round(heat[i] / ar, 1) });
        }
        Sheet.View(Title, $"热负荷合计 {heat.Sum() / 1000:0.0} kW，平均 {heat.Sum() / rooms.Sum(r => r.Area * U.M2):0} W/m²。" + (noExt > 0 ? $"{noExt} 个房间没找到外墙，如果不对请检查墙类型的「功能」。" : "") + "\n" + Note, heads, rows); Write(c, rooms, (b.S("ph"), heat));
    }

    private static string Name(Room r) => r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? r.Name;
    private static XYZ Shared(Document d, XYZ p) { var q = d.ActiveProjectLocation.GetProjectPosition(p); return new XYZ(q.EastWest, q.NorthSouth, q.Elevation); }
    private static List<string> NumParams(IEnumerable<Room> rs) => rs.Take(1).SelectMany(r => r.Parameters.Cast<Parameter>()).Where(p => !p.IsReadOnly && p.StorageType is StorageType.Double or StorageType.String && !p.IsReadOnly).Select(p => p.Definition.Name).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList();
    private void Write(Ctx c, List<Room> rooms, params (string P, double[] V)[] what)
    {
        what = what.Where(w => w.P != "（不写）" && w.P.Length > 0).ToArray(); if (what.Length == 0) return; int n = 0, bad = 0;
        c.Tx(Title, () => { foreach (var (p, v) in what) for (int i = 0; i < rooms.Count; i++) { var q = rooms[i].LookupParameter(p); bool ok = q is { IsReadOnly: false } && (q.StorageType == StorageType.String ? q.Set(v[i].ToString("0")) : q.StorageType == StorageType.Double && (q.SetValueString(v[i].ToString("0") + " W") || q.SetValueString(v[i].ToString("0")))); if (ok) n++; else bad++; } }); c.Done($"写了 {n} 个房间参数。" + (bad > 0 ? $"{bad} 个写不进去。" : ""));
    }
}
