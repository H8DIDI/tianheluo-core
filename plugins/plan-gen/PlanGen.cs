using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;
using KaifaTools.PlanGen;

namespace KaifaTools.Commands;

/// <summary>房间面积表直接排成平面：生成墙、门和房间。</summary>
public class PlanGenCommand : KitCommand
{
    protected override string Title => "面积表生成平面";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not ViewPlan { ViewType: ViewType.FloorPlan }) throw new KitException("请先打开一个楼层平面。"); var wt = c.Types<WallType>().Where(t => t.Kind == WallKind.Basic).ToList(); if (wt.Count == 0) throw new KitException("项目里没有基本墙类型。"); var dt = c.Symbols(BuiltInCategory.OST_Doors); var wn = wt.Select(t => t.Name).ToArray();
        var a = new Ask(Title, "方案阶段用：按面积表排一个矩形平面，当作起点再改。面积按墙中心线算。", "plan-gen").Memo("tb", "面积表：名称 面积㎡ 数量", "办公室 25 6\n会议室 45 2\n经理室 30\n茶水间 15\n卫生间 20 2", 7, "可以从 Excel 里直接粘贴三列").Choice("m", "排法", new[] { "中间走廊，两边房间", "单边走廊", "方块图（没有走廊，看面积关系）" }).Num("dep", "房间进深 mm", 6600, 1500, 30000).Num("cor", "走廊宽 mm", 2100, 900, 10000).Num("stp", "开间模数 mm（0 = 按面积精确）", 300, 0, 3000).Num("rt", "方块图长宽比", 1.6, 0.2, 10).Choice("wt", "墙类型", wn).Num("h", "墙高 mm", 3600, 1000, 20000).Family(c, "dt", "门", dt, new[] { BuiltInCategory.OST_Doors }, new[] { "不放门" }, dt.Count > 0 ? 1 : 0, why: "请选门族。").Bool("rm", "放房间并写名称", true);
        double DoorW() => a.I("dt") == 0 ? 900 : K.LenMm(dt[a.I("dt") - 1], "宽度", "Width") ?? 900;
        List<PlanMath.Room> Make() { var ns = PlanMath.Read(a.Lines("tb")); return a.I("m") == 2 ? PlanMath.Tree(ns, a.N("rt")) : PlanMath.Corridor(ns, a.N("dep"), a.N("cor"), a.I("m") == 0, a.N("stp"), DoorW()); }
        a.Preview(_ => { var rs = Make(); var s = new Scene(); double t = wt[a.I("wt")].Width * K.Mm; int[] col = { 0xCFE3F1, 0xDDEBD0, 0xF6E3C5, 0xE6D8EC, 0xF3D3CF }; int i = 0; foreach (var r in rs) s.Box(r.Name == "走廊" ? 0xE8E8E8 : col[i++ % 5], r.X0, r.Y0, 0, r.X1, r.Y1, 40); foreach (var (p, q) in PlanMath.Walls(rs)) s.Box(Scene.Concrete, Math.Min(p.X, q.X) - t / 2, Math.Min(p.Y, q.Y) - t / 2, 40, Math.Max(p.X, q.X) + t / 2, Math.Max(p.Y, q.Y) + t / 2, 1200); s.Note = $"{rs.Count(r => r.Want > 0)} 间，总面积 {rs.Sum(r => r.Area):0.#} m²，{(rs.Max(r => r.X1) - rs.Min(r => r.X0)) / 1000:0.#}×{(rs.Max(r => r.Y1) - rs.Min(r => r.Y0)) / 1000:0.#} m。墙只画到 1.2 m 高。"; return s; });
        if (!a.Show()) return; var rooms = Make(); double x0 = rooms.Min(r => r.X0), y0 = rooms.Min(r => r.Y0); var o = c.PickPoint("点平面左下角的位置"); var lv = c.Level(); XYZ P(double x, double y) => new XYZ(o.X + K.Ft(x - x0), o.Y + K.Ft(y - y0), lv.ProjectElevation); var bad = new List<string>(); int nd = 0;
        c.Tx(Title, () =>
        {
            var ws = new List<(Wall W, P2 A, P2 B)>(); foreach (var (p, q) in PlanMath.Walls(rooms)) ws.Add((Wall.Create(d, Line.CreateBound(P(p.X, p.Y), P(q.X, q.Y)), wt[a.I("wt")].Id, lv.Id, K.Ft(a.N("h")), 0, false, false), p, q)); d.Regenerate();
            if (a.I("dt") > 0 && a.I("m") != 2) { var sym = dt[a.I("dt") - 1]; K.Use(sym); foreach (var r in rooms.Where(r => r.Door != null)) { var h = ws.FirstOrDefault(w => Geo.Dist(r.Door!.Value, w.A, w.B, out _) < 1 && Math.Abs(w.A.Y - w.B.Y) < 1); if (h.W is null) { bad.Add(r.Name + "：没找到放门的墙"); continue; } d.Create.NewFamilyInstance(P(r.Door!.Value.X, r.Door.Value.Y), sym, h.W, lv, StructuralType.NonStructural); nd++; } }
            if (a.B("rm")) { d.Regenerate(); foreach (var r in rooms) { var p = P((r.X0 + r.X1) / 2, (r.Y0 + r.Y1) / 2); var rm = d.Create.NewRoom(lv, new UV(p.X, p.Y)); if (rm is null) { bad.Add(r.Name + "：没放上房间"); continue; } rm.Name = r.Name; } }
        });
        Sheet.View(Title, $"生成好了，{nd} 个门。" + (bad.Count > 0 ? "\n没做成的：" + string.Join("；", bad.Take(5)) : ""), new[] { "房间", "要求 m²", "排出来 m²", "开间 mm", "进深 mm" }, rooms.Select(r => new object[] { r.Name, r.Want, Math.Round(r.Area, 2), Math.Round(r.X1 - r.X0), Math.Round(r.Y1 - r.Y0) }).ToList());
    }
}
