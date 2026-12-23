using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.UnitPlan;

namespace KaifaTools.Commands;

/// <summary>按房间里填的户号汇总户型面积，批量裁出每户的平面。</summary>
public class UnitPlanCommand : KitCommand
{
    protected override string Title => "户型汇总与户型图";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var rooms = c.Cat(BuiltInCategory.OST_Rooms).OfType<Room>().Where(r => r.Area > 0).ToList(); if (rooms.Count == 0) throw new KitException("项目里没有已放置的房间。"); int m = Menu.Show(Title, "先在每个房间的一个参数里填户号，比如「1-A」。同一户的房间填一样的。", "给选中的房间填户号", "汇总户型面积（套内、公摊、几室几厅）", "批量生成每户的平面图"); if (m < 0) return;
        var ps = new[] { "部门", "占用者", "注释", "Department", "Occupancy", "Comments" }.Where(n => rooms[0].LookupParameter(n) is { StorageType: StorageType.String }).Concat(K.TextParams(rooms.Cast<Element>().Take(20).ToList())).Distinct().ToList(); if (ps.Count == 0) throw new KitException("房间没有能写文字的参数。");
        if (m == 0) { var rs = c.SelectedOrPick(e => e is Room, "同一户的房间"); var q = new Ask(Title, $"{rs.Count} 个房间，合计 {rs.Sum(r => ((Room)r).Area) * U.M2:0.##} m²。", "unit-plan-0").Combo("p", "写进参数", ps, ps[0]).Text("v", "户号", "A", true); if (!q.Show()) return; (int Ok, List<string> Fail) k = (0, new List<string>()); c.Tx(Title, () => k = c.Each(rs, K.Label, r => { if (r.LookupParameter(q.S("p")) is not { IsReadOnly: false } x || !x.Set(q.S("v"))) throw new KitException("写不进去"); })); c.Done($"{k.Ok} 个房间填好了。", k.Fail); return; }
        var a = new Ask(Title, m == 1 ? "套内面积 = 房间面积合计 ×（1 + 墙体系数）+ 阳台面积 × 阳台系数，公摊按套内面积比例分。这是方案阶段的估算，和测绘报告的算法不同，需要专业复核。" : "每户复制一张平面，裁剪到这一户的房间范围。", "unit-plan-" + m).Combo("p", "户号所在参数", ps, ps[0]); if (m == 1) a.Num("wl", "墙体系数 %（房间面积是净面积时补墙）", 8, 0, 50).Num("ba", "阳台系数", 0.5, 0, 1).Num("sh", "每个标高要分摊的公共面积 m²", 0, 0, 100000).Text("pub", "公共房间的户号写成（会自动加进公摊）", "公共"); else a.Choice("lv", "哪些标高", new[] { "当前视图所在标高", "全部标高" }).Num("pad", "四周多留 mm", 600, 0, 10000).Num("sc", "视图比例 1:", 50, 1, 500).Combo("tp", "视图样板", new[] { "不套" }.Concat(c.All<View>().Where(v => v.IsTemplate && v.ViewType == ViewType.FloorPlan).Select(v => v.Name)).ToList(), "不套").Bool("tx", "图上写户型和套内净面积", true).Bool("dup", "同名视图已有时先删旧的", true); if (!a.Show()) return;
        string Unit(Room r) => K.Text(r.LookupParameter(a.S("p"))).Trim(); var has = rooms.Where(r => Unit(r).Length > 0).ToList(); if (has.Count == 0) throw new KitException($"还没有房间填了「{a.S("p")}」。先用第一项填户号。"); static string Nm(Room r) => r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? r.Name;
        if (m == 1)
        {
            var rows = new List<object[]>(); var ids = new List<List<ElementId>>(); foreach (var g in has.GroupBy(r => r.LevelId.V()).OrderBy(g => (d.GetElement(g.First().LevelId) as Level)?.ProjectElevation ?? 0)) { var pub = g.Where(r => Unit(r) == a.S("pub").Trim()).ToList(); foreach (var u in UnitMath.Sum(g.Except(pub).Select(r => new UnitMath.Room { Unit = Unit(r), Name = Nm(r), Area = r.Area * U.M2 }), a.N("ba"), a.N("wl") / 100, a.N("sh") + pub.Sum(r => r.Area) * U.M2)) { rows.Add(new object[] { g.First().Level?.Name ?? "", u.Unit, u.Label, Math.Round(u.Inner, 2), Math.Round(u.Balcony, 2), Math.Round(u.Share, 2), Math.Round(u.Build, 2), Math.Round(u.Rate * 100, 1) }); ids.Add(g.Where(r => Unit(r) == u.Unit).Select(r => r.Id).ToList()); } }
            var hd = new[] { "标高", "户号", "户型", "套内 m²", "阳台 m²", "公摊 m²", "建筑面积 m²", "得房率 %" }; Sheet.View(Title, $"{rows.Count} 户。估算值，需要专业复核。", hd, rows, i => c.Select(ids[i])); var det = has.OrderBy(Unit, StringComparer.CurrentCulture).Select(r => new object[] { r.Level?.Name ?? "", Unit(r), r.Number, Nm(r), Math.Round(r.Area * U.M2, 2) }).ToList(); if (c.SaveFile("Excel|*.xlsx", "户型面积表.xlsx") is { } f) Xlsx.Write(f, ("户型", hd, rows), ("房间", new[] { "标高", "户号", "房间编号", "房间名称", "面积 m²" }, det)); return;
        }
        if (c.View is not ViewPlan src || src.IsTemplate) throw new KitException("请先打开一张楼层平面，用它当底图。"); var lv = src.GenLevel; var use = a.I("lv") == 0 ? has.Where(r => r.LevelId == lv?.Id).ToList() : has; var plans = c.All<ViewPlan>().Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan && v.GenLevel != null).ToList(); var gs = use.GroupBy(r => (L: r.LevelId.V(), N: Unit(r))).ToList(); if (gs.Count == 0) throw new KitException("这个标高没有填了户号的房间。"); var made = new List<ElementId>(); (int Ok, List<string> Fail) q2 = (0, new List<string>()); var tpl = c.All<View>().FirstOrDefault(v => v.IsTemplate && v.Name == a.S("tp"));
        c.Tx(Title, () => q2 = c.Each(gs, g => g.Key.N, g =>
        {
            var r0 = g.First(); var b = r0.LevelId == lv?.Id ? src : plans.FirstOrDefault(v => v.GenLevel.Id == r0.LevelId) ?? throw new KitException("这个标高没有平面视图"); string name = $"户型 {g.Key.N} {r0.Level?.Name}"; foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '-'); if (a.B("dup")) foreach (var o in c.All<ViewPlan>().Where(v => v.Name == name && v.Id != src.Id).Select(v => v.Id).ToList()) d.Delete(o); var used = new HashSet<string>(c.All<View>().Select(v => v.Name)); string nn = name; for (int i = 2; used.Contains(nn); i++) nn = $"{name} ({i})";
            var v = (ViewPlan)d.GetElement(b.Duplicate(ViewDuplicateOption.WithDetailing)); v.Name = nn; if (tpl != null) v.ViewTemplateId = tpl.Id; else { if (v.ViewTemplateId != ElementId.InvalidElementId) v.ViewTemplateId = ElementId.InvalidElementId; v.Scale = (int)a.N("sc"); } var t = v.CropBox.Transform.Inverse; var pts = g.SelectMany(r => r.GetBoundarySegments(new SpatialElementBoundaryOptions()).SelectMany(l => l).SelectMany(s => s.GetCurve().Tessellate())).Select(t.OfPoint).ToList(); if (pts.Count == 0) throw new KitException("房间没有边界"); double p = K.Ft(a.N("pad")); var cb = v.CropBox; cb.Min = new XYZ(pts.Min(x => x.X) - p, pts.Min(x => x.Y) - p, cb.Min.Z); cb.Max = new XYZ(pts.Max(x => x.X) + p, pts.Max(x => x.Y) + p, cb.Max.Z); v.CropBox = cb; v.CropBoxActive = true; v.CropBoxVisible = false;
            if (a.B("tx")) { var o = cb.Transform.OfPoint(new XYZ(cb.Min.X + p * 0.2, cb.Min.Y + p * 0.6, 0)); TextNote.Create(d, v.Id, o, $"{g.Key.N} 户型  {UnitMath.Label(g.Select(Nm))}  房间净面积 {g.Sum(r => r.Area) * U.M2:0.##} m²", d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)); } made.Add(v.Id);
        })); if (made.Count > 0) c.Ui.ActiveView = (View)d.GetElement(made[0]); c.Done($"生成了 {q2.Ok} 张户型平面，名称以「户型」开头。", q2.Fail);
    }
}
