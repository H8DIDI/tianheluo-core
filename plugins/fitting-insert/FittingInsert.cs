using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.DB.Structure;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>在水管、风管上成批插入阀门、软接、防火阀等附件：点位、按间距、离端头定距、穿墙处。</summary>
public class FittingInsertCommand : KitCommand
{
    protected override string Title => "阀门附件批量插入"; private Ctx _c = null!; private Document _d = null!;
    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc; int m = Menu.Show(Title, "插在哪里？附件会按管径改尺寸，管线自动断开并接上。", "在管线上点位置，连续插", "选中的管线，每根离起端或末端固定距离插一个", "选中的管线，按间距插（伸缩节、检修口）", "选中的管线，穿墙处插（防火阀、止水）"); if (m < 0) return; bool P(Element e) => e is Pipe or Duct && Mep.Straight(e);
        var es = m == 0 ? new List<Element>() : _c.SelectedOrPick(P, "水管或风管"); bool duct = m == 0 ? Menu.Show(Title, "插到哪种管上？", "水管", "风管") is var k && k >= 0 ? k == 1 : throw new OperationCanceledException() : es[0] is Duct; es = es.Where(e => e is Duct == duct).ToList(); var ss = _c.Symbols(duct ? BuiltInCategory.OST_DuctAccessory : BuiltInCategory.OST_PipeAccessory); if (ss.Count == 0) throw new KitException($"项目里没有载入{(duct ? "风管" : "管道")}附件族。");
        var a = new Ask(Title, m == 0 ? "填完后在管线上连续点，Esc 结束。" : $"{es.Count} 根管。", "fitting-insert" + m + (duct ? "d" : "p")).Choice("s", "附件类型", ss.Select(K.TypeName).ToList()); if (m == 1) a.Choice("end", "从哪头量", new[] { "接着三通或主管的一头（支管根部）", "接着设备、末端的一头", "起点", "终点" }).Num("d", "离端头 mm", 300, 0); if (m == 2) a.Num("d", "间距 mm", 6000, 100).Num("d0", "第一个离起点 mm", 3000, 0); if (m == 3) a.Num("d", "离墙面 mm", 200, 0).Choice("side", "在墙的哪侧", new[] { "管线起点那一侧", "管线终点那一侧", "两侧都插" }).Bool("link", "也查链接模型里的墙", true).Text("key", "只查类型名含这些字的墙（空着是全部，如 防火）", ""); a.Num("rot", "绕管轴转 度（阀柄朝向）", 0).Num("min", "管段至少要长 mm 才插", 300, 0); if (!a.Show()) return; var s = ss[a.I("s")]; double rot = a.N("rot") * Math.PI / 180;
        if (m == 0) { int n = 0; var bad = new List<string>(); for (; ; ) { Reference r; try { r = _c.Ui.Selection.PickObject(Autodesk.Revit.UI.Selection.ObjectType.PointOnElement, "在管线上点插入位置，Esc 结束"); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) { break; } var e = _d.GetElement(r); if (!P(e) || e is Duct != duct) { bad.Add("点的不是" + (duct ? "风管" : "水管")); continue; } try { _c.Tx(Title, () => { K.Use(s); Insert((MEPCurve)e, Mep.Ln(e).Project(r.GlobalPoint).XYZPoint, s, rot); }); n++; } catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { bad.Add(ex.Message.Split('\n')[0]); } } if (n + bad.Count > 0) _c.Done($"插了 {n} 个。", bad); return; }
        var jobs = new List<(MEPCurve C, List<XYZ> P)>(); var walls = m == 3 ? Walls(a.B("link"), a.S("key")) : new(); int none = 0;
        foreach (var e in es.Cast<MEPCurve>())
        {
            var l = Mep.Ln(e); double L = l.Length; if (L < K.Ft(a.N("min"))) { none++; continue; } var ts = new List<double>(); double d = K.Ft(a.N("d"));
            if (m == 1) { int i = a.I("end") switch { 2 => 0, 3 => 1, var q => Side(e, q == 0) }; ts.Add(i == 0 ? d : L - d); } else if (m == 2) for (double t = K.Ft(a.N("d0")); t < L; t += d) ts.Add(t);
            else foreach (var (w0, w1) in Cross(l, walls)) { double g = d + 0; if (a.I("side") != 1) ts.Add(w0 - g); if (a.I("side") != 0) ts.Add(w1 + g); }
            ts = ts.Where(t => t > K.Ft(20) && t < L - K.Ft(20)).OrderByDescending(t => t).ToList(); if (ts.Count == 0) { none++; continue; } jobs.Add((e, ts.Select(t => l.GetEndPoint(0) + l.Direction * t).ToList()));      // 从末端往前插，前面那段一直是原来的管
        }
        if (jobs.Count == 0) throw new KitException(m == 3 ? "这些管线没有穿过符合条件的墙，或离墙的位置已超出管段。" : "没有合适的位置，管段太短。"); int made = 0; (int Ok, List<string> Fail) res = (0, new List<string>()); _c.Tx(Title, () => { K.Use(s); res = _c.Each(jobs, j => K.Label(j.C), j => { foreach (var p in j.P) { Insert(j.C, p, s, rot); made++; } }); }); _c.Done($"在 {res.Ok} 根管上插了附件。" + (none > 0 ? $"\n有 {none} 根没有合适位置，跳过了。" : ""), res.Fail);
    }

    /// <summary>找管的哪一端是支管根部（接三通、接头）或末端（接设备、风口）。</summary>
    private static int Side(MEPCurve c, bool root)
    {
        var l = Mep.Ln(c); int Score(int i) { var k = Mep.Near(c, l.GetEndPoint(i)); var o = Mep.Partner(k)?.Owner; if (o is null) return root ? 0 : 1; if (o is MEPCurve) return root ? 3 : 0; int n = Mep.Ends(o).Count; if (Mep.Fitting(o)) return root ? (n >= 3 ? 3 : 1) : n >= 3 ? 0 : 1; return root ? 0 : 3; } return Score(0) >= Score(1) ? 0 : 1;
    }

    private void Insert(MEPCurve c, XYZ p, FamilySymbol s, double rot)
    {
        var l = Mep.Ln(c); XYZ u = l.Direction, a0 = l.GetEndPoint(0), b0 = l.GetEndPoint(1); var (w, h, round) = Mep.Size(c); var src = Mep.Near(c, a0); var f = _d.Create.NewFamilyInstance(p, s, c.ReferenceLevel, StructuralType.NonStructural); _d.Regenerate();
        List<Connector> Ks() => Mep.Ends(f).Where(k => k.Domain == src.Domain).ToList(); foreach (var k in Ks()) try { if (k.Shape == ConnectorProfileType.Round && src.Shape == ConnectorProfileType.Round) { if (Math.Abs(k.Radius - src.Radius) > 1e-6) k.Radius = src.Radius; } else if (k.Shape == ConnectorProfileType.Rectangular && src.Shape == ConnectorProfileType.Rectangular) { if (Math.Abs(k.Width - src.Width) > 1e-6) k.Width = src.Width; if (Math.Abs(k.Height - src.Height) > 1e-6) k.Height = src.Height; } } catch (Autodesk.Revit.Exceptions.ApplicationException) { }      // 族没把接口尺寸做成实例参数时改不动，后面靠变径接
        _d.Regenerate(); var ks = Ks(); (Connector A, Connector B)? pair = null; foreach (var x in ks) foreach (var y in ks) if (x.Id < y.Id && x.CoordinateSystem.BasisZ.DotProduct(y.CoordinateSystem.BasisZ) < -0.999) pair ??= (x, y); if (pair is null) throw new KitException("附件族没有一对方向相反的接口"); int ia = pair.Value.A.Id, ib = pair.Value.B.Id; Connector G(int i) => Ks().First(k => k.Id == i);
        XYZ d = G(ib).CoordinateSystem.BasisZ; double ang = d.AngleTo(u); if (ang > 1e-6) { XYZ ax = d.CrossProduct(u); ax = ax.GetLength() < 1e-6 ? (Math.Abs(d.Z) > 0.9 ? XYZ.BasisX : XYZ.BasisZ) : ax.Normalize(); ElementTransformUtils.RotateElement(_d, f.Id, Line.CreateBound(p, p + ax), ang); }
        if (Math.Abs(rot) > 1e-6) ElementTransformUtils.RotateElement(_d, f.Id, Line.CreateBound(p, p + u), rot); _d.Regenerate(); XYZ mid = (G(ia).Origin + G(ib).Origin) / 2; if (mid.DistanceTo(p) > 1e-6) ElementTransformUtils.MoveElement(_d, f.Id, p - mid); _d.Regenerate(); XYZ pa = G(ia).Origin, pb = G(ib).Origin; double ta = (pa - a0).DotProduct(u), tb = (pb - a0).DotProduct(u); if (ta < K.Ft(5) || tb > l.Length - K.Ft(5)) throw new KitException("离管端太近，放不下");
        var (c1, c2) = Mep.Break(c, p); var m1 = (MEPCurve)c1.Owner; var m2 = (MEPCurve)c2.Owner; if ((Mep.Ln(m1).Evaluate(0.5, true) - p).DotProduct(u) > 0) (m1, m2) = (m2, m1); if (c1.IsConnected && Mep.Partner(c1) is { } old && old.Owner.Id == c2.Owner.Id) c1.DisconnectFrom(c2); XYZ qa = a0 + u * ta, qb = a0 + u * tb; Mep.MoveEnd(m1, p, qa); Mep.MoveEnd(m2, p, qb); Mep.Join(Mep.Near(m1, qa), G(ia)); Mep.Join(Mep.Near(m2, qb), G(ib));
    }

    private List<Solid> Walls(bool link, string key)
    {
        var r = new List<Solid>(); void Add(Document d, Transform t) { foreach (var w in new FilteredElementCollector(d).OfClass(typeof(Wall)).Cast<Wall>().Where(w => w.WallType.Kind != WallKind.Curtain && (key == "" || w.Name.Contains(key)))) r.AddRange(K.Solids(w, t, ViewDetailLevel.Coarse)); } Add(_d, Transform.Identity); if (link) foreach (var l in _c.Links()) Add(l.Doc, l.T); return r;
    }
    private static List<(double, double)> Cross(Line l, List<Solid> ws)
    {
        var r = new List<(double A, double B)>(); XYZ o = l.GetEndPoint(0); foreach (var s in ws) { SolidCurveIntersection x; try { x = s.IntersectWithCurve(l, new SolidCurveIntersectionOptions()); } catch (Autodesk.Revit.Exceptions.ApplicationException) { continue; } for (int i = 0; i < x.SegmentCount; i++) { var c = x.GetCurveSegment(i); double p = (c.GetEndPoint(0) - o).DotProduct(l.Direction), q = (c.GetEndPoint(1) - o).DotProduct(l.Direction); r.Add((Math.Min(p, q), Math.Max(p, q))); } }
        var m = new List<(double, double)>(); foreach (var x in r.OrderBy(x => x.A)) { if (m.Count > 0 && x.A < m[m.Count - 1].Item2 + K.Ft(50)) m[m.Count - 1] = (m[m.Count - 1].Item1, Math.Max(m[m.Count - 1].Item2, x.B)); else m.Add(x); } return m;      // 结构墙加面层墙算一道
    }
}
