using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.LuxCalc;

namespace KaifaTools.Commands;

/// <summary>利用系数法算房间平均照度，和标准值比较；不够时算要几盏灯，并可按行列布灯。</summary>
public class LuxCalcCommand : KitCommand
{
    protected override string Title => "照度计算与布灯";
    private const string Note = "用利用系数法算平均照度，没有考虑遮挡和灯具实际配光，正式图纸要由电气专业复核。";
    private sealed class R { public Room M = null!; public double A, Per, H, Ri, Ut, Flux, E, Std, W; public int N, Need; public List<FamilyInstance> L = new List<FamilyInstance>(); }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var rooms = c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); if (rooms.Count == 0) rooms = c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>().Where(r => r.Area > 0).ToList(); if (rooms.Count == 0) throw new KitException("项目里没有已放置的房间。");
        var lamps = c.Cat(BuiltInCategory.OST_LightingFixtures).OfType<FamilyInstance>().ToList(); var syms = c.Symbols(BuiltInCategory.OST_LightingFixtures);
        var a = new Ask(Title, $"{rooms.Count} 个房间，模型里有 {lamps.Count} 盏灯。" + Note, "lux-calc").Text("fp", "灯具光通量参数名（lm）", "光通量", false, "实例或类型上的参数；读不到就用下面的默认值").Num("fd", "默认每盏光通量 lm", 3600, 1, 200000).Num("pw", "默认每盏功率 W", 36, 0).Num("work", "工作面高度 mm", 750, 0, 2000).Num("hang", "灯具安装高度 mm（0 = 按灯具实际位置或房间高度）", 0, 0, 30000).Num("k", "维护系数 K", 0.8, 0.3, 1, "GB 50034：清洁 0.8，一般 0.7，污染严重 0.6").Memo("u", "利用系数表：室形指数 利用系数", LuxMath.UTable, 6, "默认是直接型灯具、反射比 0.7/0.5/0.2 的常见值，请换成所选灯具样本里的").Memo("std", "照度标准：关键字 = lx（* 是其他）", LuxMath.Std, 8).Family(c, "sym", "照度不够的房间补灯，用", syms, new[] { BuiltInCategory.OST_LightingFixtures }, new[] { "（只算，不布灯）" }, why: "请选照明设备族。"); if (!a.Show()) return;
        var ut = LuxMath.Parse(a.Lines("u")); var std = a.Lines("std").Select(l => { int i = l.IndexOf('='); return i > 0 && Csv.Num(l.Substring(i + 1).Trim(), out double v) && v > 0 ? (K: l.Substring(0, i).Split('|').Select(x => x.Trim()).ToArray(), V: v) : throw new KitException($"照度标准这行看不懂：{l}"); }).ToList();
        double Flux(FamilyInstance f) { foreach (var o in new Element[] { f, f.Symbol }) if (a.S("fp").Length > 0 && o.LookupParameter(a.S("fp")) is { } p) { if (p.StorageType == StorageType.Double) { string s = new string((p.AsValueString() ?? "").TakeWhile(ch => char.IsDigit(ch) || ch == '.' || ch == ',').ToArray()).Replace(",", ""); if (Csv.Num(s, out double v) && v > 0) return v; } else if (p.StorageType == StorageType.String && Csv.Num((p.AsString() ?? "").Replace("lm", "").Trim(), out double q) && q > 0) return q; else if (p.StorageType == StorageType.Integer && p.AsInteger() > 0) return p.AsInteger(); } return a.N("fd"); }
        double Watt(FamilyInstance f) { foreach (var o in new Element[] { f, f.Symbol }) if (o.Num(BuiltInParameter.RBS_ELEC_APPARENT_LOAD) * U.Watt is > 0 and var w) return w; return a.N("pw"); }
        var list = new List<R>();
        foreach (var r in rooms)
        {
            double h = (r.UnboundedHeight > 0.1 ? r.UnboundedHeight : K.Ft(3000)) * U.M; var x = new R { M = r, A = r.Area * U.M2, Per = r.Perimeter * U.M, Std = std.Where(s => s.K.Any(k => k != "*" && r.Name.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).Concat(std.Where(s => s.K.Contains("*"))).Select(s => s.V).DefaultIfEmpty(200).First() }; double z0 = (r.Location as LocationPoint)?.Point.Z ?? r.Level.ProjectElevation;
            x.L = lamps.Where(f => f.Location is LocationPoint lp && r.IsPointInRoom(new XYZ(lp.Point.X, lp.Point.Y, z0 + 1))  && lp.Point.Z > z0 - 0.5 && lp.Point.Z < z0 + Math.Max(r.UnboundedHeight, 6) + 5).ToList(); x.N = x.L.Count; x.Flux = x.L.Sum(Flux); x.W = x.L.Sum(Watt);
            double mount = a.N("hang") > 0 ? a.N("hang") / 1000 : x.N > 0 ? Math.Min(h, x.L.Average(f => (((LocationPoint)f.Location).Point.Z - z0) * U.M)) : h; x.H = Math.Max(0.3, mount - a.N("work") / 1000); x.Ri = LuxMath.Ri(x.A, x.Per, x.H); x.Ut = LuxMath.Util(ut, x.Ri); x.E = LuxMath.E(x.Flux, x.Ut, a.N("k"), x.A); double one = x.N > 0 ? x.Flux / x.N : a.N("fd"); x.Need = LuxMath.Need(x.Std, one, x.Ut, a.N("k"), x.A); list.Add(x);
        }
        var heads = new[] { "楼层", "编号", "房间", "面积 m²", "计算高度 m", "室形指数", "利用系数", "灯具数", "总光通量 lm", "平均照度 lx", "标准 lx", "判断", "需要灯数", "功率密度 W/m²" };
        var rows = list.Select(x => new object[] { x.M.Level?.Name ?? "", x.M.Number, x.M.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "", Math.Round(x.A, 1), Math.Round(x.H, 2), Math.Round(x.Ri, 2), Math.Round(x.Ut, 2), x.N, Math.Round(x.Flux), Math.Round(x.E), x.Std, x.N == 0 ? "没有灯" : x.E < x.Std * 0.9 ? "不够" : x.E > x.Std * 1.1 ? "偏高" : "合适", x.Need, Math.Round(x.W / x.A, 1) }).ToList(); string intro = $"{list.Count(x => x.E < x.Std * 0.9)} 个房间照度不够（低于标准值 10% 以上）。" + Note;
        if (a.I("sym") == 0) { Sheet.View(Title, intro, heads, rows, i => { c.Select(new[] { list[i].M.Id }); c.Ui.ShowElements(list[i].M.Id); }); return; }
        var sym = syms[a.I("sym") - 1]; if (sym.Family.FamilyPlacementType is not (FamilyPlacementType.OneLevelBased or FamilyPlacementType.WorkPlaneBased or FamilyPlacementType.OneLevelBasedHosted)) throw new KitException("这个灯具族的放置方式不支持批量布置，请换一个。");
        var pick = Sheet.Pick(Title, intro + "\n勾选要布灯的房间。只给没有灯的房间按行列布置；已经有灯的不动，请自己加。", heads, rows, "布灯", i => list[i].N == 0); if (pick is null) return; var todo = pick.Select(i => list[i]).Where(x => x.N == 0).ToList(); if (todo.Count == 0) { c.Say("勾选的房间都已经有灯了。"); return; }
        int n = 0; (int Ok, List<string> Fail) res = default;
        c.Tx(Title, () =>
        {
            K.Use(sym); res = c.Each(todo, x => x.M.Name, x =>
            {
                var bb = x.M.get_BoundingBox(null); double w = bb.Max.X - bb.Min.X, h = bb.Max.Y - bb.Min.Y; var (nx, ny) = LuxMath.Grid(x.Need, w, h); double z0 = x.M.Level.ProjectElevation, mz = a.N("hang") > 0 ? K.Ft(a.N("hang")) : x.M.UnboundedHeight > 0.1 ? x.M.UnboundedHeight : K.Ft(3000); int k = 0;
                Reference? ceil = null; if (sym.Family.FamilyPlacementType != FamilyPlacementType.OneLevelBased) ceil = Ceiling(c, x.M);
                for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) { var p = new XYZ(bb.Min.X + w * (i + 0.5) / nx, bb.Min.Y + h * (j + 0.5) / ny, z0 + 1); if (!x.M.IsPointInRoom(p)) continue; FamilyInstance f; if (ceil != null) { var face = (d.GetElement(ceil).GetGeometryObjectFromReference(ceil) as PlanarFace)!; f = d.Create.NewFamilyInstance(ceil, p.At(face.Origin.Z), XYZ.BasisX, sym); } else { f = d.Create.NewFamilyInstance(p.At(z0), sym, x.M.Level, StructuralType.NonStructural); if (!f.Set(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, mz)) f.Set(BuiltInParameter.INSTANCE_ELEVATION_PARAM, mz); } k++; }
                if (k == 0) throw new KitException("没有落在房间里的点"); n += k;
            });
        });
        c.Done($"在 {res.Ok} 个房间放了 {n} 盏灯。房间不是矩形时会少几盏，请再算一遍核对。", res.Fail);
    }

    /// <summary>房间上方平吊顶的底面。</summary>
    private static Reference Ceiling(Ctx c, Room r)
    {
        var p = ((LocationPoint)r.Location).Point;
        foreach (var e in c.Cat(BuiltInCategory.OST_Ceilings)) { var b = e.get_BoundingBox(null); if (b is null || p.X < b.Min.X || p.X > b.Max.X || p.Y < b.Min.Y || p.Y > b.Max.Y || b.Min.Z < p.Z || b.Min.Z > p.Z + 30) continue; foreach (var g in e.get_Geometry(new Options { ComputeReferences = true })) if (g is Solid s) foreach (Face f in s.Faces) if (f is PlanarFace { FaceNormal.Z: < -0.99 } pf && pf.Reference != null && pf.Project(p.At(pf.Origin.Z)) != null) return pf.Reference; }
        throw new KitException("这个灯具族要贴在吊顶上，房间里没找到平吊顶");
    }
}
