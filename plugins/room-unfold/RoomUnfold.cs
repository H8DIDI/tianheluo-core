using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>把房间四周墙面按顺序展开成一张立面图，画出门窗洞口和尺寸，算每面墙的净面积。</summary>
public class RoomUnfoldCommand : KitCommand
{
    protected override string Title => "房间墙面展开图";
    internal override void Run(Ctx c)
    {
        var d = c.Doc; var rs = c.Selected(e => e is Room { Area: > 0 }).Cast<Room>().ToList(); List<Room>? all = null; if (rs.Count == 0) { var id = c.Level().Id; all = c.Cat(BuiltInCategory.OST_Rooms).Cast<Room>().Where(r => r.Area > 0 && r.LevelId == id).OrderBy(r => r.Number).ToList(); if (all.Count == 0) throw new KitException("本层没有房间，请先选中房间。"); }
        var a = new Ask(Title, (all is null ? $"已选 {rs.Count} 个房间。" : "勾选要展开的房间。") + "每个房间一张绘图视图。墙面从左到右按站在房间里顺时针看到的次序排。", "room-unfold").Num("scale", "视图比例 1:", 50, 1).Num("h", "墙面高 mm（0 表示用房间高度）", 0, 0).Num("gap", "转角处断开 mm（0 表示连着画）", 0, 0).Bool("dim", "标尺寸", true); if (all != null) a.Checks("r", "本层房间", all.Select(r => $"{r.Number} {r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()}").ToList(), false, 10); if (!a.Show()) return; if (all != null) { rs = a.L("r").Select(i => all[i]).ToList(); if (rs.Count == 0) return; } var rows = new List<object[]>(); ElementId? last = null; (int Ok, List<string> Fail) res = (0, new List<string>()); double sc = a.N("scale");
        c.Tx(Title, () => res = c.Each(rs, r => r.Number, r =>
        {
            string nm = $"{r.Number} {r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()}"; double H = a.N("h") > 0 ? a.N("h") : r.UnboundedHeight * K.Mm, z0 = r.Level.ProjectElevation + r.BaseOffset, x = 0; var v = K.Drafting(d, "墙面展开 " + nm, (int)sc); var pen = new Pen(v); int no = 0; double tot = 0;
            var loops = r.GetBoundarySegments(new SpatialElementBoundaryOptions()).OrderByDescending(l => Math.Abs(Signed(Merge(d, l)))).ToList(); for (int li = 0; li < loops.Count; li++)
            {
                var segs = Merge(d, loops[li]); if (Signed(segs) > 0 == (li == 0)) { segs.Reverse(); segs = segs.Select(s => (s.B, s.A, s.W)).ToList(); }      // 站在房间里从左往右看：外圈顺时针，房间中间的柱子逆时针
                foreach (var (A, B, W) in segs)
                {
                    double len = A.DistanceTo(B) * K.Mm; if (len < 20) continue; string id = ((char)('A' + no % 26)).ToString() + (no >= 26 ? (no / 26).ToString() : ""); no++; pen.Rect(x, 0, x + len, H, true); double open = 0; XYZ u = (B - A).Normalize();
                    foreach (var wall in W) foreach (var iid in wall.FindInserts(true, false, true, true))
                    {
                        var e = d.GetElement(iid); if (e?.get_BoundingBox(null) is not { } b) continue; double p0, p1, y0 = b.Min.Z, y1 = b.Max.Z;
                        if (e is FamilyInstance fi && fi.Location is LocationPoint lp && K.LenMm(fi, "粗略宽度", "宽度", "Rough Width", "Width") is { } ow && K.LenMm(fi, "粗略高度", "高度", "Rough Height", "Height") is { } oh) { double m = (lp.Point - A).DotProduct(u) * K.Mm; p0 = m - ow / 2; p1 = m + ow / 2; y0 = ((Level)d.GetElement(fi.LevelId)).ProjectElevation + fi.Num(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM); y1 = y0 + K.Ft(oh); } else { var t = new[] { b.Min, b.Max, new XYZ(b.Min.X, b.Max.Y, 0), new XYZ(b.Max.X, b.Min.Y, 0) }.Select(q => (q - A).DotProduct(u) * K.Mm).ToList(); p0 = t.Min(); p1 = t.Max(); }
                        double b0 = Math.Max(0, (y0 - z0) * K.Mm), b1 = Math.Min(H, (y1 - z0) * K.Mm); p0 = Math.Max(0, p0); p1 = Math.Min(len, p1); if (p1 - p0 < 20 || b1 - b0 < 20) continue; open += (p1 - p0) * (b1 - b0) / 1e6; pen.Rect(x + p0, b0, x + p1, b1); pen.Line(x + p0, b0, x + p1, b1); pen.Text(x + (p0 + p1) / 2, (b0 + b1) / 2 + 2 * sc, $"{Math.Round(p1 - p0)}×{Math.Round(b1 - b0)}", true);
                    }
                    if (a.B("dim")) { pen.Line(x, -6 * sc, x + len, -6 * sc); foreach (double t in new[] { x, x + len }) { pen.Line(t, -8 * sc, t, -4 * sc); pen.Line(t - sc, -7 * sc, t + sc, -5 * sc); } pen.Text(x + len / 2, -2 * sc, Math.Round(len).ToString(), true); }
                    double net = len * H / 1e6 - open; tot += net; pen.Text(x + len / 2, H + 7 * sc, $"{id}面 {net:0.00} m²", true); rows.Add(new object[] { nm, id, Math.Round(len), Math.Round(H), Math.Round(open, 2), Math.Round(net, 2), W.Count > 0 ? string.Join("、", W.Select(w => w.Name).Distinct()) : "（非墙边界）" }); x += len + a.N("gap");
                }
                x += 1000;
            }
            if (a.B("dim")) { pen.Line(-6 * sc, 0, -6 * sc, H); foreach (double t in new[] { 0, H }) { pen.Line(-8 * sc, t, -4 * sc, t); pen.Line(-7 * sc, t - sc, -5 * sc, t + sc); } pen.Text(-10 * sc, H / 2, Math.Round(H).ToString(), true, Math.PI / 2); } pen.Text(0, H + 16 * sc, $"{nm} 墙面展开图 1:{sc:0}  净面积合计 {tot:0.00} m²"); last = v.Id;
        }));
        if (res.Ok == 0) { c.Done("没有生成。", res.Fail); return; } if (last != null) c.Ui.ActiveView = (View)d.GetElement(last); Sheet.View(Title, $"生成了 {res.Ok} 张展开图，在「绘图视图」里。" + (res.Fail.Count > 0 ? $"失败 {res.Fail.Count} 个：{res.Fail[0]}。" : "") + "墙顶斜切、吊顶高低变化没有考虑。", new[] { "房间", "墙面", "长 mm", "高 mm", "洞口 m²", "净面积 m²", "墙类型" }, rows);
    }

    private static double Signed(List<(XYZ A, XYZ B, List<Wall> W)> s) => Geo.Area(s.Select(x => new P2(x.A.X, x.A.Y)).ToList());

    /// <summary>边界段变成直线段，弧线按弦展开，同方向相连的合并成一面。</summary>
    private static List<(XYZ A, XYZ B, List<Wall> W)> Merge(Document d, IList<BoundarySegment> loop)
    {
        var r = new List<(XYZ A, XYZ B, List<Wall> W)>();
        foreach (var s in loop) { var w = d.GetElement(s.ElementId) as Wall; var p = s.GetCurve().Tessellate(); for (int i = 1; i < p.Count; i++) { if (p[i].DistanceTo(p[i - 1]) < 0.003) continue; if (r.Count > 0 && (r[r.Count - 1].B - r[r.Count - 1].A).Normalize().DotProduct((p[i] - p[i - 1]).Normalize()) > 0.9999) { var l = r[r.Count - 1]; if (w != null && !l.W.Any(x => x.Id == w.Id)) l.W.Add(w); r[r.Count - 1] = (l.A, p[i], l.W); } else r.Add((p[i - 1], p[i], w is null ? new List<Wall>() : new List<Wall> { w })); } }
        if (r.Count > 2 && (r[0].B - r[0].A).Normalize().DotProduct((r[r.Count - 1].B - r[r.Count - 1].A).Normalize()) > 0.9999) { var l = r[r.Count - 1]; r[0] = (l.A, r[0].B, l.W.Concat(r[0].W).GroupBy(x => x.Id).Select(g => g.First()).ToList()); r.RemoveAt(r.Count - 1); }
        return r;
    }
}
