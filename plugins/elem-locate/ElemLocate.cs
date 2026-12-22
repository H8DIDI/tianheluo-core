using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>算出构件所在房间、楼层、轴线区间、坐标、朝向，写进指定的文字参数。</summary>
public class ElemLocateCommand : KitCommand
{
    protected override string Title => "构件位置信息";
    private static readonly string[] Items = { "房间编号", "房间名称", "楼层", "轴线位置（如 2-3/B-C）", "坐标 X（测量坐标，东，m）", "坐标 Y（测量坐标，北，m）", "坐标 Z（底部标高，m）", "朝向（东南西北）" };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var es = c.Selected(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) != null);
        if (es.Count == 0)
        {
            var g = new FilteredElementCollector(d).WhereElementIsNotElementType().Where(e => e.Category is { CategoryType: CategoryType.Model } && !e.ViewSpecific && e is not (Room or RevitLinkInstance or ImportInstance or Level or Grid) && e.GetTypeId() != ElementId.InvalidElementId && e.get_BoundingBox(null) != null).GroupBy(e => e.Category.Name).OrderBy(x => x.Key, StringComparer.CurrentCulture).ToList();
            var q = new Ask(Title, "没有选中构件，请勾选要处理的类别（整个项目）。", "elem-locate-cat").Checks("c", "类别（个数）", g.Select(x => $"{x.Key}（{x.Count()}）").ToList(), false, 14); if (!q.Show()) return; es = q.L("c").SelectMany(i => g[i]).ToList(); if (es.Count == 0) throw new KitException("没有勾选类别。");
        }
        var ps = new List<string> { "（不写）" }; ps.AddRange(K.TextParams(es)); var a = new Ask(Title, $"{es.Count} 个构件。给每项信息选一个文字参数，不需要的留「不写」。房间先在本项目里找，找不到再到链接里找。", "elem-locate");
        for (int i = 0; i < Items.Length; i++) a.Choice("p" + i, Items[i], ps); a.Bool("only", "只填空的参数，已有内容不覆盖", false); if (!a.Show()) return; var use = Enumerable.Range(0, Items.Length).Where(i => a.I("p" + i) > 0).ToList(); if (use.Count == 0) throw new KitException("至少给一项选个参数。"); if (use.Select(i => a.I("p" + i)).Distinct().Count() < use.Count) throw new KitException("两项信息不能写进同一个参数。");
        var links = c.Links(); var phase = d.Phases.Cast<Phase>().LastOrDefault(); var gs = c.All<Grid>().Where(g => g.Curve is Line).ToList(); var tr = d.ActiveProjectLocation.GetTotalTransform().Inverse;
        // 测量坐标的朝向：正北与项目北的夹角一并算进去
        string[] Info(Element e)
        {
            var b = e.get_BoundingBox(null); XYZ m = (b.Min + b.Max) / 2, p = e.Location is LocationPoint lp ? lp.Point : e.Location is LocationCurve lc && lc.Curve.IsBound ? lc.Curve.Evaluate(0.5, true) : m; var r = new string[Items.Length]; XYZ s = tr.OfPoint(p);
            Room? room = null;
            if (use.Any(i => i < 2))
                foreach (var t in new[] { new XYZ(m.X, m.Y, Math.Max(b.Min.Z + 0.3, m.Z)), p + XYZ.BasisZ * 0.3, m - XYZ.BasisZ * 1.0, Front(e, m) })
                { room = phase is null ? d.GetRoomAtPoint(t) : d.GetRoomAtPoint(t, phase); foreach (var l in links) { if (room != null) break; room = l.Doc.GetRoomAtPoint(l.T.Inverse.OfPoint(t)); } if (room != null) break; }
            r[0] = room?.Number ?? ""; r[1] = room?.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? "";
            r[2] = (d.GetElement(e.LevelId) as Level ?? c.LevelBelow(b.Min.Z + 0.1)).Name; r[3] = GridSpan(gs, p); r[4] = (s.X * 0.3048).ToString("0.000"); r[5] = (s.Y * 0.3048).ToString("0.000"); r[6] = (b.Min.Z * 0.3048).ToString("0.000");
            XYZ? n = e is Wall w ? w.Orientation : e is FamilyInstance { Host: Wall h } ? h.Orientation : (e as FamilyInstance)?.FacingOrientation; r[7] = n is null || n.Flat().GetLength() < 0.1 ? "" : Dir(tr.OfVector(n)); return r;
        }
        var info = es.Select(Info).ToList(); var keep = Sheet.Pick(Title, "请核对要写的内容。房间为空表示构件不在任何房间里。", new[] { "构件" }.Concat(use.Select(i => Items[i].Split('（')[0])).ToArray(), es.Select((e, i) => new object[] { K.Label(e) }.Concat(use.Select(k => (object)info[i][k])).ToArray()).ToList(), "写入"); if (keep is null || keep.Count == 0) return; int n0 = 0; (int Ok, List<string> Fail) res = (0, new List<string>());
        c.Tx(Title, () => res = c.Each(keep, i => K.Label(es[i]), i => { foreach (int k in use) { if (es[i].LookupParameter(ps[a.I("p" + k)]) is not { IsReadOnly: false, StorageType: StorageType.String } q) throw new KitException($"没有「{ps[a.I("p" + k)]}」参数"); if (a.B("only") && !string.IsNullOrEmpty(q.AsString())) continue; if (q.AsString() != info[i][k]) { q.Set(info[i][k]); n0++; } } }));
        c.Done($"处理了 {res.Ok} 个构件，改了 {n0} 个参数值。", res.Fail);
    }

    private static XYZ Front(Element e, XYZ m) => e is FamilyInstance f && f.FacingOrientation is { } o && !o.IsZeroLength() ? m + o * 1.0 : m;

    private static string Dir(XYZ v) { double t = Math.Atan2(v.X, v.Y) * 180 / Math.PI; if (t < 0) t += 360; return new[] { "北", "东北", "东", "东南", "南", "西南", "西", "西北" }[(int)Math.Round(t / 45) % 8]; }

    private static string GridSpan(List<Grid> gs, XYZ p)
    {
        // 竖向轴找左右两根，横向轴找上下两根；离轴线 50 mm 内算在轴上
        string Side(bool vert)
        {
            var l = gs.Where(g => { var u = ((Line)g.Curve).Direction; return Math.Abs(u.Y) >= Math.Abs(u.X) == vert; }).Select(g => { var q = (Line)g.Curve; XYZ u = q.Direction, n = vert ? (u.Y > 0 ? new XYZ(u.Y, -u.X, 0) : new XYZ(-u.Y, u.X, 0)) : (u.X > 0 ? new XYZ(-u.Y, u.X, 0) : new XYZ(u.Y, -u.X, 0)); return (g.Name, D: (p - q.GetEndPoint(0)).DotProduct(n)); }).OrderBy(x => Math.Abs(x.D)).ToList();
            if (l.Count == 0) return ""; if (Math.Abs(l[0].D) < K.Ft(50)) return l[0].Name; var a = l.FirstOrDefault(x => x.D > 0); var b = l.FirstOrDefault(x => x.D < 0);
            return a.Name is null ? b.Name + "以外" : b.Name is null ? a.Name + "以外" : a.Name + "-" + b.Name;
        }
        string x = Side(true), y = Side(false); return x == "" ? y : y == "" ? x : x + "/" + y;
    }
}
