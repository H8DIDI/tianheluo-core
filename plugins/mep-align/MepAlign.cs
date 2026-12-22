using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>管线摆正和对齐：平行、垂直、共线、立管对齐、整串升降、统一高度、贴着斜板走、管件旋转。</summary>
public class MepAlignCommand : KitCommand
{
    protected override string Title => "管线对齐与升降"; private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        switch (Menu.Show(Title, "选要做的动作。带「基准」的先点基准，再选要改的。", "横管和基准平行（近端不动，转远端）", "横管和基准垂直（近端不动，转远端）", "横管平移到和基准在同一条线上", "立管和基准立管对齐", "相连的一整串管线一起升降", "多个构件的高度偏移和第一个一致", "横管顺着下面的斜板走（离板等距）", "弯头、阀门绕管线转角度"))
        { case 0: Turn(false); break; case 1: Turn(true); break; case 2: Collinear(); break; case 3: Risers(); break; case 4: Lift(); break; case 5: SameOffset(); break; case 6: Follow(); break; case 7: Spin(); break; }
    }
    private static bool Flat(Element e) => Mep.Straight(e) && Math.Abs(Mep.Ln(e).Direction.Z) < 0.3; private static bool Up(Element e) => Mep.Straight(e) && Math.Abs(Mep.Ln(e).Direction.Z) > 0.999;
    private static void Set(Element e, XYZ a, XYZ b) => ((LocationCurve)e.Location).Curve = Line.CreateBound(a, b);
    private void Each(List<Element> es, Action<Element> f, string done) { (int Ok, List<string> Fail) r = (0, new List<string>()); _c.Tx(Title, () => r = _c.Each(es, K.Label, f)); _c.Done(string.Format(done, r.Ok), r.Fail); }

    private void Turn(bool perp)
    {
        var b = _c.PickOne(Flat, "点基准横管"); var es = _c.PickMany(e => Flat(e) && e.Id != b.Id, "框选要调整的横管，然后点「完成」"); XYZ u = Mep.Ln(b).Direction.Flat().Normalize(); if (perp) u = u.Left(); var a = new Ask(Title, $"{es.Count} 根横管。两端都接着东西的管线，相连的管件会被带着动，超过下面的角度不处理。", "mep-align-turn").Num("max", "最多转多少度", 15, 0.1, 90); if (!a.Show()) return;
        Each(es, e =>
        {
            var l = Mep.Ln(e); XYZ p = l.GetEndPoint(0), q = l.GetEndPoint(1); var bl = Mep.Ln(b); if (perp == false && Dist(bl, q) < Dist(bl, p) || perp && Dist(bl, q) < Dist(bl, p)) (p, q) = (q, p); XYZ v = (q - p).Flat(), w = v.DotProduct(u) >= 0 ? u : u.Negate(); double ang = v.AngleTo(w) * 180 / Math.PI;
            if (ang < 1e-4) return; if (ang > a.N("max")) throw new KitException($"相差 {ang:0.#}°，超过上限"); XYZ q2 = (p.Flat() + w * v.GetLength()).At(q.Z); if (l.GetEndPoint(0).IsAlmostEqualTo(p)) Set(e, p, q2); else Set(e, q2, p);
        }, "调整了 {0} 根。");
    }
    private static double Dist(Line l, XYZ p) { XYZ o = l.GetEndPoint(0).Flat(), u = l.Direction.Flat().Normalize(); double t = Math.Max(0, Math.Min(l.Length, (p.Flat() - o).DotProduct(u))); return (o + u * t).DistanceTo(p.Flat()); }

    private void Collinear()
    {
        var b = _c.PickOne(Flat, "点基准横管"); var es = _c.PickMany(e => Flat(e) && e.Id != b.Id, "框选要平移的横管，然后点「完成」"); int m = Menu.Show(Title, "怎么对齐？", "只在平面上对齐（高度不变）", "平面和高度都对齐"); if (m < 0) return; var l = Mep.Ln(b); XYZ o = l.GetEndPoint(0), u = l.Direction, n = u.Flat().Normalize().Left();
        Each(es, e => { var k = Mep.Ln(e); if (Math.Abs(k.Direction.Flat().Normalize().DotProduct(n)) > 0.01) throw new KitException("和基准不平行，请先用「平行」"); XYZ p = k.Evaluate(0.5, true), mv = n * -(p - o).DotProduct(n); if (m == 1) { XYZ q = p + mv; double t = (q - o).Flat().DotProduct(u.Flat()) / Math.Pow(u.Flat().GetLength(), 2); mv += XYZ.BasisZ * ((o + u * t).Z - q.Z); } if (mv.GetLength() > 1e-6) ElementTransformUtils.MoveElement(_d, e.Id, mv); }, "对齐了 {0} 根。");
    }

    private void Risers()
    {
        var b = _c.PickOne(Up, "点基准立管"); var es = _c.PickMany(e => Up(e) && e.Id != b.Id, "框选要对齐的立管，然后点「完成」"); XYZ o = Mep.Ln(b).GetEndPoint(0); var a = new Ask(Title, $"{es.Count} 根立管。边对边是按外径（或外形）算，适合靠墙成排的立管。", "mep-align-riser").Choice("dir", "对齐方向", new[] { "左右位置一致（同一条竖线上）", "上下位置一致（同一条横线上）", "完全重合（各层上下贯通）" }).Choice("edge", "按什么对齐", new[] { "中心", "靠左 / 靠下的边", "靠右 / 靠上的边" }); if (!a.Show()) return; int dir = a.I("dir"), ed = a.I("edge"); double R(Element e, bool x) { var bb = e.get_BoundingBox(null); return (x ? bb.Max.X - bb.Min.X : bb.Max.Y - bb.Min.Y) / 2 * (ed == 0 ? 0 : ed == 1 ? -1 : 1); }
        Each(es, e => { XYZ p = Mep.Ln(e).GetEndPoint(0); XYZ mv = new XYZ(dir == 1 ? 0 : o.X + R(b, true) - p.X - R(e, true), dir == 0 ? 0 : o.Y + R(b, false) - p.Y - R(e, false), 0); if (dir == 2) mv = new XYZ(o.X - p.X, o.Y - p.Y, 0); if (mv.GetLength() > 1e-6) ElementTransformUtils.MoveElement(_d, e.Id, mv); }, "对齐了 {0} 根立管。");
    }

    private void Lift()
    {
        var s = _c.SelectedOrPick(e => Mep.IsCurve(e) || Mep.Fitting(e), "一串管线里的任意一根"); var a = new Ask(Title, "从选中的管线出发，沿连接关系找到整串，一起移动。连到立管时，立管自动伸缩，不会整根移动。", "mep-align-lift").Num("dz", "升降 mm（负数往下）", 100).Bool("eq", "碰到设备、风口、卫浴停下（不移动它们）", true).Bool("only", "只动选中的，不找相连的", false); if (!a.Show()) return; XYZ mv = XYZ.BasisZ * K.Ft(a.N("dz")); if (mv.GetLength() < 1e-6) return;
        bool Eq(Element e) => !Mep.IsCurve(e) && !Mep.Fitting(e) && !Mep.Accessory(e) && e is not (Autodesk.Revit.DB.Plumbing.FlexPipe or Autodesk.Revit.DB.Mechanical.FlexDuct); var net = a.B("only") ? s : Mep.Net(s, e => Up(e) || a.B("eq") && Eq(e)); var ids = net.Where(e => !(Up(e) && !s.Any(x => x.Id == e.Id)) && !(a.B("eq") && Eq(e)) && e is not (Autodesk.Revit.DB.Plumbing.FlexPipe or Autodesk.Revit.DB.Mechanical.FlexDuct)).Select(e => e.Id).ToList(); if (ids.Count == 0) throw new KitException("没有可移动的构件。");
        // 连接点数不能变少，变少说明把别处拉断了
        int Conn() => net.Where(e => e.IsValidObject).SelectMany(Mep.Cons).Count(k => k.IsConnected); int n0 = Conn(), n1 = 0; _c.Tx(Title, () => { ElementTransformUtils.MoveElements(_d, ids, mv); _d.Regenerate(); n1 = Conn(); }); _c.Select(ids); _c.Done($"移动了 {ids.Count} 个构件 {a.N("dz"):0.#} mm。" + (n1 < n0 ? $"\n注意：有 {n0 - n1} 处接口断开了，请用「管线连续性检查」看一下，或撤销。" : ""));
    }

    private void SameOffset()
    {
        var b = _c.PickOne(e => Off(e) != null, "点第一个构件（高度以它为准）"); var es = _c.PickMany(e => e.Id != b.Id && Off(e) != null, "框选要改的构件，然后点「完成」"); double z = Z(b); Each(es, e => { double dz = z - Z(e); if (Math.Abs(dz) < 1e-6) return; if (Mep.IsCurve(e)) ElementTransformUtils.MoveElement(_d, e.Id, XYZ.BasisZ * dz); else { var p = Off(e)!; p.Set(p.AsDouble() + dz); } }, "{0} 个构件的高度已一致。");
    }
    private static double Z(Element e) => e.Location is LocationPoint p ? p.Point.Z : ((LocationCurve)e.Location).Curve.Evaluate(0.5, true).Z;
    private static Parameter? Off(Element e) { if (Mep.IsCurve(e)) return e.get_Parameter(BuiltInParameter.RBS_OFFSET_PARAM); if (e is not FamilyInstance || e.Location is not LocationPoint) return null; foreach (var b in new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, BuiltInParameter.INSTANCE_ELEVATION_PARAM }) if (e.get_Parameter(b) is { IsReadOnly: false, StorageType: StorageType.Double } p) return p; return null; }

    private void Follow()
    {
        var es = _c.SelectedOrPick(Flat, "横管"); var a = new Ask(Title, $"{es.Count} 根横管。按两端下方（或上方）的板面高度，让管线和板面保持同样距离。板可以在链接模型里。", "mep-align-follow").Choice("side", "跟哪里的板", new[] { "下面的板", "上面的板" }).Num("gap", "管外壁离板面 mm", 200); if (!a.Show()) return; bool dn = a.I("side") == 0; var cats = new[] { BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Ramps };
        var bb = es.Select(e => e.get_BoundingBox(null)).ToList(); XYZ lo = new XYZ(bb.Min(b => b.Min.X), bb.Min(b => b.Min.Y), 0), hi = new XYZ(bb.Max(b => b.Max.X), bb.Max(b => b.Max.Y), 0); var fs = new List<PlanarFace>();
        void Load(Document doc, Transform t) { foreach (var x in cats.SelectMany(q => new FilteredElementCollector(doc).OfCategory(q).WhereElementIsNotElementType())) { if (x.get_BoundingBox(null) is not { } b) continue; var c2 = new[] { b.Min, b.Max, new XYZ(b.Min.X, b.Max.Y, b.Min.Z), new XYZ(b.Max.X, b.Min.Y, b.Min.Z) }.Select(t.OfPoint).ToList(); if (c2.Max(p => p.X) < lo.X || c2.Min(p => p.X) > hi.X || c2.Max(p => p.Y) < lo.Y || c2.Min(p => p.Y) > hi.Y) continue; fs.AddRange(K.Solids(x, t).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => dn ? f.FaceNormal.Z > 0.3 : f.FaceNormal.Z < -0.3)); } } Load(_d, Transform.Identity); foreach (var l in _c.Links()) Load(l.Doc, l.T); if (fs.Count == 0) throw new KitException("附近没有找到楼板、屋面或坡道。");
        double? Hit(XYZ p) { var l = Line.CreateBound(p, p + XYZ.BasisZ * (dn ? -100 : 100)); double? best = null; foreach (var f in fs) if (f.Intersect(l, out var r) == SetComparisonResult.Overlap && r != null && r.Size > 0) { double z = r.get_Item(0).XYZPoint.Z; if (best is null || (dn ? z > best : z < best)) best = z; } return best; }
        Each(es, e => { var l = Mep.Ln(e); double r = Mep.Size((MEPCurve)e).H / 2 + K.Ft(a.N("gap")); XYZ N(XYZ p) => p.At((Hit(p) ?? throw new KitException("端点处没有板")) + (dn ? r : -r)); Set(e, N(l.GetEndPoint(0)), N(l.GetEndPoint(1))); }, "调整了 {0} 根。");
    }

    private void Spin()
    {
        var es = _c.SelectedOrPick(e => (Mep.Fitting(e) || Mep.Accessory(e)) && Mep.Ends(e).Count > 0, "弯头、三通、阀门"); var a = new Ask(Title, $"{es.Count} 个。绕接着管线的那个接口方向转。弯头只能有一头接着管线，另一头要先断开。", "mep-align-spin").Num("deg", "旋转角度（度，逆时针）", 90).Bool("cut", "另一头接着东西时先断开", false); if (!a.Show()) return;
        Each(es, e => { var cs = Mep.Ends(e); var on = cs.Where(k => k.IsConnected).ToList(); var ax = on.FirstOrDefault() ?? cs[0]; XYZ o = ax.Origin, z = ax.CoordinateSystem.BasisZ; foreach (var k in on.Skip(1)) { if (Math.Abs(k.CoordinateSystem.BasisZ.DotProduct(z)) > 0.9999 && (k.Origin - o).CrossProduct(z).GetLength() < 0.003) continue; if (!a.B("cut")) throw new KitException("不在轴线上的另一头还接着管"); if (Mep.Partner(k) is { } p) k.DisconnectFrom(p); } ElementTransformUtils.RotateElement(_d, e.Id, Line.CreateBound(o, o + z), a.N("deg") * Math.PI / 180); }, "转了 {0} 个。");
    }
}
