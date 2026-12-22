using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>把房间名、构件参数或任意文字做成立体字，三维、漫游里直接能看到。</summary>
public class Text3dCommand : KitCommand
{
    protected override string Title => "三维文字标记"; private const string Tag = "THL三维字";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "写什么？", "房间名称和编号（躺在地面上或立起来）", "选中构件的参数值（放在构件上方）", "自己输入的文字（点位置）", "删除本插件放的全部文字"); if (m < 0) return;
        if (m == 3) { int n = 0; c.Tx(Title, () => n = K.DeleteMarked(d, Tag)); c.Done($"删了 {n} 个。"); return; }
        var items = new List<(string Key, string Text, XYZ P)>(); List<Room> rooms = new(); List<Element> es = new(); string[] fonts = { "微软雅黑", "宋体", "黑体", "Arial" };
        if (m == 0) { rooms = c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); if (rooms.Count == 0) rooms = c.Cat(BuiltInCategory.OST_Rooms).Cast<Room>().Where(r => r.Area > 0).ToList(); if (rooms.Count == 0) throw new KitException("项目里没有放好的房间。"); }
        if (m == 1) es = c.SelectedOrPick(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) != null, "构件");
        var a = new Ask(Title, m == 0 ? $"{rooms.Count} 个房间（没有选中房间时处理全部）。重复运行会更新，不会叠加。" : m == 1 ? $"{es.Count} 个构件。重复运行会更新，不会叠加。" : "填完后点放置位置。", "text-3d" + m); if (m == 0) a.Choice("w", "内容", new[] { "名称", "编号 + 名称", "名称 + 面积" }); if (m == 1) a.Choice("p", "参数", es.Take(100).SelectMany(e => e.Parameters.Cast<Parameter>().Concat(d.GetElement(e.GetTypeId())?.Parameters.Cast<Parameter>() ?? Enumerable.Empty<Parameter>())).Where(p => p.HasValue).Select(p => p.Definition.Name).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList()); if (m == 2) a.Text("t", "文字", "", true);
        a.Num("h", "字高 mm", 300, 10).Num("d", "厚度 mm", 20, 1).Choice("f", "字体", fonts).Choice("pose", "姿态", new[] { "平躺（从上往下看）", "竖立（面向南）", "竖立（面向东）" }, m == 0 ? 0 : 1).Num("z", m == 0 ? "离地面 mm" : "离构件顶部（或点选位置）mm", m == 0 ? 50 : 200); if (!a.Show()) return; double up = K.Ft(a.N("z"));
        if (m == 0) foreach (var r in rooms) { string n = r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? ""; items.Add((r.Id.V().ToString(), a.I("w") == 0 ? n : a.I("w") == 1 ? $"{r.Number} {n}" : $"{n} {r.Area * 0.09290304:0.0}㎡", ((LocationPoint)r.Location).Point.At(r.Level.ProjectElevation + r.BaseOffset + up))); }
        else if (m == 1) { var pn = es.Take(100).SelectMany(e => e.Parameters.Cast<Parameter>().Concat(d.GetElement(e.GetTypeId())?.Parameters.Cast<Parameter>() ?? Enumerable.Empty<Parameter>())).Where(p => p.HasValue).Select(p => p.Definition.Name).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList()[a.I("p")]; foreach (var e in es) { string t = K.Text(e.LookupParameter(pn) ?? d.GetElement(e.GetTypeId())?.LookupParameter(pn)); if (t == "") continue; var b = e.get_BoundingBox(null); items.Add((e.Id.V().ToString(), t, new XYZ((b.Min.X + b.Max.X) / 2, (b.Min.Y + b.Max.Y) / 2, b.Max.Z + up))); } }
        else items.Add((DateTime.Now.ToString("MMddHHmmss"), a.S("t"), c.PickPoint("点文字的中心位置") + XYZ.BasisZ * up));
        if (items.Count == 0) throw new KitException("没有可写的内容，参数都是空的。"); XYZ rx = a.I("pose") == 2 ? XYZ.BasisY : XYZ.BasisX, ry = a.I("pose") == 0 ? XYZ.BasisY : XYZ.BasisZ; var ids = new List<ElementId>(); (int Ok, List<string> Fail) q = (0, new List<string>());
        c.Tx(Title, () => q = c.Each(items, i => i.Text, i => { K.DeleteMarked(d, $"{Tag} {i.Key}："); var g = Solids(i.Text, fonts[a.I("f")], K.Ft(a.N("h")), K.Ft(a.N("d")), i.P, rx, ry); if (g.Count == 0) throw new KitException("没有能画出来的字"); ids.Add(K.Shape(d, g, "三维文字", $"{Tag} {i.Key}：{i.Text}").Id); })); c.Select(ids); c.Done($"放了 {q.Ok} 个三维文字，已选中。", q.Fail);
    }

    /// <summary>文字轮廓拉伸成实体；以 p 为中心。个别笔画拼不成实体时跳过那一块。</summary>
    private static List<GeometryObject> Solids(string text, string font, double h, double dep, XYZ p, XYZ rx, XYZ ry)
    {
        using var path = new System.Drawing.Drawing2D.GraphicsPath(); using var ff = Family(font); using var sf = System.Drawing.StringFormat.GenericTypographic; path.AddString(text, ff, 0, 100, new System.Drawing.PointF(0, 0), sf); path.Flatten(null, 0.6f); if (path.PointCount == 0) return new List<GeometryObject>(); var pts = path.PathPoints; var ty = path.PathTypes;
        var loops = new List<List<P2>>(); for (int i = 0; i < pts.Length; i++) { if ((ty[i] & 7) == 0) loops.Add(new List<P2>()); loops[loops.Count - 1].Add(new P2(pts[i].X, -pts[i].Y)); } loops = loops.Select(l => Geo.Clean(l, 0.3)).Where(l => l.Count > 2 && Math.Abs(Geo.Area(l)) > 1).ToList(); if (loops.Count == 0) return new List<GeometryObject>(); var all = loops.SelectMany(l => l).ToList(); double cx = (all.Min(q => q.X) + all.Max(q => q.X)) / 2, cy = (all.Min(q => q.Y) + all.Max(q => q.Y)) / 2, s = h / 100; XYZ n = rx.CrossProduct(ry);
        int Depth(List<P2> l) => loops.Count(o => o != l && Math.Abs(Geo.Area(o)) > Math.Abs(Geo.Area(l)) && Geo.Inside(l[0], o)); CurveLoop L(List<P2> l) => K.Loop(l.Select(q => p + rx * ((q.X - cx) * s) + ry * ((q.Y - cy) * s)).ToList()); var res = new List<GeometryObject>();
        foreach (var o in loops.Where(l => Depth(l) % 2 == 0)) { int k = Depth(o); var set = new List<CurveLoop> { L(o) }; set.AddRange(loops.Where(l => l != o && Depth(l) == k + 1 && Geo.Inside(l[0], o)).Select(L)); try { res.Add(GeometryCreationUtilities.CreateExtrusionGeometry(set, n, dep)); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }
        return res;
    }
    private static System.Drawing.FontFamily Family(string n) { try { return new System.Drawing.FontFamily(n); } catch (ArgumentException) { return System.Drawing.FontFamily.GenericSansSerif; } }
}
