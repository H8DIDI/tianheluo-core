using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>管端做立管、设备喷头接主管、风口接软管、错位管斜接、两个接口之间拉管。</summary>
public class MepEndCommand : KitCommand
{
    protected override string Title => "末端接管与立管"; private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c) { _c = c; _d = c.Doc; switch (Menu.Show(Title, "选要做的动作。", "在横管端头做立管（往上、往下或上下贯通）", "设备、喷头、插座接到主管", "风口用软管接到风管", "两根错位的管用斜段接起来", "两个设备之间拉线管（走直角）")) { case 0: Risers(); break; case 1: ToMain(); break; case 2: Flex(); break; case 3: Rolling(); break; case 4: Between(); break; } }
    private static bool Flat(Element e) => Mep.Straight(e) && Math.Abs(Mep.Ln(e).Direction.Z) < 0.3;
    private void Each<T>(IEnumerable<T> es, Func<T, string> nm, Action<T> f, string done) { (int Ok, List<string> Fail) r = (0, new List<string>()); _c.Tx(Title, () => r = _c.Each(es, nm, f)); _c.Done(string.Format(done, r.Ok), r.Fail); }

    private void Risers()
    {
        var es = _c.SelectedOrPick(e => Flat(e) && Mep.Ends(e).Any(k => !k.IsConnected), "有空端头的横管").Cast<MEPCurve>().ToList(); var lv = _c.Levels(); var nm = lv.Select(l => $"{l.Name}（{l.ProjectElevation * K.Mm:0}）").ToList(); nm.Insert(0, "（不做这一头）"); int i0 = lv.FindIndex(l => l.Id == _c.Level().Id); var a = new Ask(Title, $"{es.Count} 根横管。在没接东西的端头做立管，自动加弯头或三通。", "mep-end-riser").Choice("up", "向上到标高", nm, Math.Min(nm.Count - 1, i0 + 2)).Num("uo", "上端偏移 mm", 0).Choice("dn", "向下到标高", nm, 0).Num("do", "下端偏移 mm", 0).Choice("which", "两头都空着时", new[] { "两头都做", "只做高的一头（一样高就做起点）", "只做低的一头（一样高就做终点）" }, 0); if (!a.Show()) return; if (a.I("up") + a.I("dn") == 0) throw new KitException("向上、向下至少选一个标高。"); int n = 0;
        Each(es, K.Label, e =>
        {
            var free = Mep.Ends(e).Where(k => !k.IsConnected).OrderByDescending(k => k.Origin.Z).ToList(); if (free.Count > 1 && a.I("which") > 0) free = new List<Connector> { a.I("which") == 1 ? free[0] : free[free.Count - 1] };
            foreach (XYZ p in free.Select(k => k.Origin).ToList())
            {
                double? U = a.I("up") > 0 ? lv[a.I("up") - 1].ProjectElevation + K.Ft(a.N("uo")) : null, D = a.I("dn") > 0 ? lv[a.I("dn") - 1].ProjectElevation + K.Ft(a.N("do")) : null; if (U <= p.Z + K.Ft(50) || D >= p.Z - K.Ft(50)) throw new KitException("目标标高在管的另一侧，或离得太近"); var up = U is { } u ? Mep.Like(e, p, p.At(u)) : null; var dn = D is { } w ? Mep.Like(e, p.At(w), p) : null; if (up != null && dn != null) _d.Create.NewTeeFitting(Mep.Near(up, p), Mep.Near(dn, p), Mep.Near(e, p)); else _d.Create.NewElbowFitting(Mep.Near(e, p), Mep.Near((up ?? dn)!, p)); n++; _d.Regenerate();
            }
        }, "处理了 {0} 根横管。");
    }

    private void ToMain()
    {
        var es = _c.SelectedOrPick(e => e is FamilyInstance && !Mep.Fitting(e) && !Mep.Accessory(e) && Mep.Ends(e).Any(k => !k.IsConnected && k.Domain != Domain.DomainElectrical), "有空接口的设备、喷头、卫浴"); var main = (MEPCurve)_c.PickOne(e => Mep.Straight(e) && Mep.Ln(e).Direction.Flat().GetLength() > 0.9 && e is not CableTray, "点要接到的主管（横管）"); var dom = Mep.Ends(main)[0].Domain;
        var a = new Ask(Title, $"{es.Count} 个设备接到这根主管。先从接口竖直走到主管高度，再垂直接进主管，做三通。", "mep-end-main").Num("d", "支管直径 mm（0 表示跟设备接口一样）", 0, 0).Bool("over", "支管从主管上面接（翻高后落下）", false).Num("ov", "高出主管中心 mm", 300, 50); if (!a.Show()) return; var mains = new List<ElementId> { main.Id };
        Each(es.OrderBy(e => (((LocationPoint)e.Location).Point - Mep.Ln(main).GetEndPoint(0)).DotProduct(Mep.Ln(main).Direction)).ToList(), K.Label, e =>
        {
            var k = Mep.Ends(e).Where(x => !x.IsConnected && x.Domain == dom && x.Shape != ConnectorProfileType.Invalid).OrderBy(x => Mep.Ln(main).Distance(x.Origin)).FirstOrDefault() ?? throw new KitException("没有同类的空接口"); XYZ p = k.Origin, z = k.CoordinateSystem.BasisZ; var ms = mains.Select(i => (MEPCurve)_d.GetElement(i)).ToList(); var m = ms.OrderBy(x => Mep.Ln(x).Distance(p)).First(); var l = Mep.Ln(m); XYZ foot = l.Project(p).XYZPoint; if (foot.DistanceTo(l.GetEndPoint(0)) < K.Ft(50) || foot.DistanceTo(l.GetEndPoint(1)) < K.Ft(50)) throw new KitException("垂足不在主管范围内"); double zt = foot.Z + (a.B("over") ? K.Ft(a.N("ov")) : 0);
            var pts = new List<XYZ> { p }; void Go(XYZ q) { if (q.DistanceTo(pts[pts.Count - 1]) > K.Ft(5)) pts.Add(q); }
            if (Math.Abs(z.Z) < 0.5) Go(p + z.Flat().Normalize() * K.Ft(200));       // 接口朝水平方向的，先引出 200
            Go(pts[pts.Count - 1].At(zt)); Go(foot.At(zt)); Go(foot); if (pts.Count < 2) throw new KitException("设备接口就在主管上");
            var made = Pipe(pts, m, a.N("d") > 0 ? K.Ft(a.N("d")) : k.Shape == ConnectorProfileType.Round ? k.Radius * 2 : 0, k); var br = Mep.Near(made.Last(), foot); Mep.Tap(m, br); foreach (var o in Mep.Net(made.Cast<Element>(), x => Mep.Fitting(x)).SelectMany(x => Mep.Fitting(x) ? Mep.Next(x) : Enumerable.Empty<Element>()).OfType<MEPCurve>()) if (Mep.Straight(o) && Math.Abs(Mep.Ln(o).Direction.DotProduct(l.Direction)) > 0.9999 && !mains.Contains(o.Id) && Mep.Ln(o).Distance(foot) < 1) mains.Add(o.Id);
        }, "接好了 {0} 个。");
    }

    /// <summary>照主管的类型沿点位建一串管，自动加弯头；第一段接到 start。</summary>
    private List<MEPCurve> Pipe(List<XYZ> pts, MEPCurve like, double dia, Connector start)
    {
        var res = new List<MEPCurve>();
        for (int i = 1; i < pts.Count; i++) { if (i > 1 && (pts[i] - pts[i - 1]).Normalize().DotProduct((pts[i - 1] - pts[i - 2]).Normalize()) < -0.99) throw new KitException("走向会原路折回，请换主管或调整高度"); var m = Mep.Like(like, pts[i - 1], pts[i]); if (dia > 0) m.Set(m is Pipe ? BuiltInParameter.RBS_PIPE_DIAMETER_PARAM : m is Conduit ? BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM : BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, dia); res.Add(m); }
        _d.Regenerate(); var s = Mep.Near(res[0], pts[0]); if (s.CoordinateSystem.BasisZ.DotProduct(start.CoordinateSystem.BasisZ) > -0.99) _d.Create.NewElbowFitting(start, s); else if (Math.Abs((s.Shape == ConnectorProfileType.Round ? s.Radius : 0) - (start.Shape == ConnectorProfileType.Round ? start.Radius : 0)) > 1e-4) _d.Create.NewTransitionFitting(start, s); else s.ConnectTo(start);
        for (int i = 1; i < res.Count; i++) _d.Create.NewElbowFitting(Mep.Near(res[i - 1], pts[i]), Mep.Near(res[i], pts[i])); _d.Regenerate(); return res;
    }

    private void Flex()
    {
        var es = _c.SelectedOrPick(e => e.Is(BuiltInCategory.OST_DuctTerminal) && Mep.Ends(e).Any(k => !k.IsConnected), "没接管的风口"); var main = (Duct)_c.PickOne(e => e is Duct && Flat(e), "点风管主管"); var ts = _c.Types<FlexDuctType>().ToList(); if (ts.Count == 0) throw new KitException("项目里没有软风管类型。"); var a = new Ask(Title, $"{es.Count} 个风口。从主管侧面开一段硬支管，再用软管接到风口。", "mep-end-flex").Choice("t", "软管类型", ts.Select(K.TypeName).ToList()).Num("d", "软管直径 mm（0 表示跟风口接口一样）", 0, 0).Num("stub", "支管从主管边伸出 mm", 300, 50).Num("max", "软管最长 mm（超过就不接）", 3000, 100); if (!a.Show()) return;
        Each(es, K.Label, e =>
        {
            var k = Mep.Ends(e).First(x => !x.IsConnected); var l = Mep.Ln(main); XYZ foot = l.Project(k.Origin).XYZPoint, side = (k.Origin - foot).Flat(); if (Math.Min(foot.DistanceTo(l.GetEndPoint(0)), foot.DistanceTo(l.GetEndPoint(1))) < K.Ft(100)) throw new KitException("垂足不在主管范围内"); if (side.GetLength() < main.Num(BuiltInParameter.RBS_CURVE_WIDTH_PARAM, Mep.Size(main).W) / 2 + K.Ft(100)) throw new KitException("风口就在主管正下方，请用硬管直接接"); side = side.Normalize(); double d = a.N("d") > 0 ? K.Ft(a.N("d")) : k.Shape == ConnectorProfileType.Round ? k.Radius * 2 : throw new KitException("风口是方接口，请填软管直径"), w = Mep.Size(main).W / 2 + K.Ft(a.N("stub"));
            XYZ tip = foot + side * Math.Min(w, (k.Origin - foot).Flat().GetLength() - K.Ft(50)); if (tip.DistanceTo(k.Origin) > K.Ft(a.N("max"))) throw new KitException($"要 {tip.DistanceTo(k.Origin) * K.Mm:0} mm 软管，超过上限"); var rt = _c.Types<DuctType>().FirstOrDefault(RoundType) ?? throw new KitException("项目里没有圆形风管类型"); var stub = Duct.Create(_d, main.MEPSystem?.GetTypeId() is { } si && si != ElementId.InvalidElementId ? si : _c.Types<MechanicalSystemType>().First().Id, rt.Id, main.ReferenceLevel.Id, foot + side * (Mep.Size(main).W / 2 + K.Ft(20)), tip); stub.Set(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, d); _d.Regenerate();
            _d.Create.NewTakeoffFitting(Mep.Near(stub, foot), main); _d.Regenerate(); var f = _d.Create.NewFlexDuct(Mep.Near(stub, tip), k, ts[a.I("t")]) ?? throw new KitException("软管没建成"); f.Set(BuiltInParameter.RBS_CURVE_DIAMETER_PARAM, d);
        }, "接好了 {0} 个风口。");
    }

    private void Rolling()
    {
        var x = (MEPCurve)_c.PickOne(e => Mep.Straight(e), "点第一根管（靠近要接的那头点）"); var y = (MEPCurve)_c.PickOne(e => Mep.Straight(e) && e.GetType() == x.GetType() && e.Id != x.Id, "点第二根管"); var a = new Ask(Title, "两根管要互相平行。中间加一段斜管，两头用同角度的弯头。第一根管保持不动，第二根管会缩短或伸长。", "mep-end-roll").Num("ang", "弯头角度（度）", 45, 5, 90); if (!a.Show()) return; Line l = Mep.Ln(x), m = Mep.Ln(y); if (Math.Abs(l.Direction.DotProduct(m.Direction)) < 0.9999) throw new KitException("两根管不平行，请用「管线自动连接」。");
        var (p, q) = Mep.Ends(x).Where(k => !k.IsConnected).SelectMany(k => Mep.Ends(y).Where(j => !j.IsConnected).Select(j => (p: k.Origin, q: j.Origin))).OrderBy(t => t.p.DistanceTo(t.q)).FirstOrDefault(); if (p is null) throw new KitException("要接的两头已经接着东西了。"); XYZ u = Mep.Near(x, p).CoordinateSystem.BasisZ; if (Mep.Near(y, q).CoordinateSystem.BasisZ.DotProduct(u) > 0) throw new KitException("两根管的端头朝同一个方向，斜接不了。"); XYZ off = (q - p) - u * (q - p).DotProduct(u); double d = off.GetLength(); if (d < K.Ft(1)) throw new KitException("两根管在一条直线上，直接用合并或直接头。"); double run = a.N("ang") >= 89.9 ? 0 : d / Math.Tan(a.N("ang") * Math.PI / 180);
        _c.Tx(Title, () => { XYZ s = p, t = p + u * run + off; Mep.MoveEnd(y, q, t); var mid = Mep.Like(x, s, t); _d.Create.NewElbowFitting(Mep.Near(x, s), Mep.Near(mid, s)); _d.Create.NewElbowFitting(Mep.Near(mid, t), Mep.Near(y, t)); }); _c.Done($"接好了。斜段中心长 {Math.Sqrt(d * d + run * run) * K.Mm:0} mm，错位 {d * K.Mm:0} mm。");
    }

    private void Between()
    {
        bool Ok(Element e) => e is FamilyInstance && Mep.Ends(e).Any(k => !k.IsConnected && k.Domain == Domain.DomainCableTrayConduit && k.Shape == ConnectorProfileType.Round); var x = _c.PickOne(Ok, "点第一个设备（要有线管接口）"); var y = _c.PickOne(e => Ok(e) && e.Id != x.Id, "点第二个设备"); var ts = _c.Types<ConduitType>().ToList(); if (ts.Count == 0) throw new KitException("项目里没有线管类型。"); var (k, j) = Mep.Ends(x).Where(c => !c.IsConnected && c.Domain == Domain.DomainCableTrayConduit && c.Shape == ConnectorProfileType.Round).SelectMany(c => Mep.Ends(y).Where(o => !o.IsConnected && o.Domain == Domain.DomainCableTrayConduit && o.Shape == ConnectorProfileType.Round).Select(o => (c, o))).OrderBy(t => t.c.Origin.DistanceTo(t.o.Origin)).First();
        var a = new Ask(Title, "从接口沿出线方向引出一段，升到走线高度，走直角到对面。", "mep-end-between").Choice("t", "线管类型", ts.Select(K.TypeName).ToList()).Num("z", "走线高度（相对当前楼层）mm", 2800).Num("out", "接口引出 mm", 150, 20).Bool("xfirst", "先走左右、再走前后", true); if (!a.Show()) return; var lv = _c.Level(); double zt = lv.ProjectElevation + K.Ft(a.N("z")), o0 = K.Ft(a.N("out")); XYZ p = k.Origin, q = j.Origin, p1 = p + k.CoordinateSystem.BasisZ * o0, q1 = q + j.CoordinateSystem.BasisZ * o0; XYZ c0 = a.B("xfirst") ? new XYZ(q1.X, p1.Y, zt) : new XYZ(p1.X, q1.Y, zt); var raw = new List<XYZ> { p, p1, p1.At(zt), c0, q1.At(zt), q1, q }; var pts = new List<XYZ>(); foreach (var r in raw) { if (pts.Count > 0 && pts[pts.Count - 1].DistanceTo(r) < K.Ft(5)) continue; if (pts.Count > 1 && (pts[pts.Count - 1] - pts[pts.Count - 2]).Normalize().DotProduct((r - pts[pts.Count - 1]).Normalize()) > 0.99999) pts[pts.Count - 1] = r; else pts.Add(r); }
        for (int i = 2; i < pts.Count; i++) if ((pts[i] - pts[i - 1]).Normalize().DotProduct((pts[i - 1] - pts[i - 2]).Normalize()) < -0.99) throw new KitException("走线会原路折回，请换个走线高度。"); int n = 0;
        _c.Tx(Title, () => { var cs = new List<Conduit>(); for (int i = 1; i < pts.Count; i++) { var m = Conduit.Create(_d, ts[a.I("t")].Id, pts[i - 1], pts[i], lv.Id); m.Set(BuiltInParameter.RBS_CONDUIT_DIAMETER_PARAM, k.Radius * 2); cs.Add(m); } _d.Regenerate(); Mep.Near(cs[0], p).ConnectTo(k); Mep.Near(cs[cs.Count - 1], q).ConnectTo(j); for (int i = 1; i < cs.Count; i++) _d.Create.NewElbowFitting(Mep.Near(cs[i - 1], pts[i]), Mep.Near(cs[i], pts[i])); n = cs.Count; }); _c.Done($"拉好了，{n} 段线管，中心长约 {Enumerable.Range(1, pts.Count - 1).Sum(i => pts[i].DistanceTo(pts[i - 1])) * 0.3048:0.00} m。");
    }
    /// <summary>MEPCurveType.Shape 从 2019 才有；2018 只能看族名。</summary>
    private static bool RoundType(DuctType t) => typeof(MEPCurveType).GetProperty("Shape") is { } p ? (ConnectorProfileType)p.GetValue(t)! == ConnectorProfileType.Round : t.FamilyName.Contains("圆形") || t.FamilyName.IndexOf("Round", StringComparison.OrdinalIgnoreCase) >= 0;
}
