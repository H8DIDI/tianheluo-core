using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;

namespace KaifaTools.Kit;

/// <summary>管线常用操作：接口、尺寸、照着建一段、接管件、沿网查找。</summary>
internal static class Mep
{
    public static bool IsCurve(Element? e) => e is Pipe or Duct or CableTray or Conduit;
    public static bool Straight(Element? e) => IsCurve(e) && e!.Location is LocationCurve { Curve: Line };
    public static Line Ln(Element e) => (Line)((LocationCurve)e.Location).Curve;
    public static bool Fitting(Element? e) => e.Is(BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_ConduitFitting);
    public static bool Accessory(Element? e) => e.Is(BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctAccessory);

    /// <summary>构件上的实体接口（不含电气逻辑接口）。</summary>
    public static List<Connector> Cons(Element? e)
    {
        var m = e switch { MEPCurve c => c.ConnectorManager, FamilyInstance f => f.MEPModel?.ConnectorManager, _ => null };
        return m is null ? new List<Connector>() : m.Connectors.Cast<Connector>().Where(c => c.ConnectorType is ConnectorType.End or ConnectorType.Curve).ToList();
    }
    public static List<Connector> Ends(Element? e) => Cons(e).Where(c => c.ConnectorType == ConnectorType.End).ToList();
    public static Connector Near(Element e, XYZ p) => Ends(e).OrderBy(c => c.Origin.DistanceTo(p)).FirstOrDefault() ?? throw new KitException("构件没有接口");
    /// <summary>接在这个接口上的另一个构件的接口。</summary>
    public static Connector? Partner(Connector c) => !c.IsConnected ? null : c.AllRefs.Cast<Connector>().FirstOrDefault(r => r.Owner.Id != c.Owner.Id && r.ConnectorType is ConnectorType.End or ConnectorType.Curve && r.Owner is not (MEPSystem or InsulationLiningBase) && r.Owner.Id != c.Owner.Id);
    public static IEnumerable<Element> Next(Element e) => Cons(e).SelectMany(c => c.IsConnected ? c.AllRefs.Cast<Connector>().Where(r => r.Owner.Id != e.Id && r.Owner is not (MEPSystem or InsulationLiningBase) && r.ConnectorType is ConnectorType.End or ConnectorType.Curve && r.Owner.Id != e.Id).Select(r => r.Owner) : Enumerable.Empty<Element>());

    /// <summary>从起点沿连接关系找全部相连构件；stop 返回真的构件算进来但不再往后找。</summary>
    public static List<Element> Net(IEnumerable<Element> from, Func<Element, bool>? stop = null)
    {
        var seen = new HashSet<ElementId>(); var res = new List<Element>(); var q = new Queue<Element>(); var first = new HashSet<ElementId>();
        foreach (var e in from) if (seen.Add(e.Id)) { q.Enqueue(e); first.Add(e.Id); }
        while (q.Count > 0) { var e = q.Dequeue(); res.Add(e); if (stop != null && !first.Contains(e.Id) && stop(e)) continue; foreach (var n in Next(e)) if (seen.Add(n.Id)) q.Enqueue(n); }
        return res;
    }

    /// <summary>外形尺寸（英尺）：圆的两个数都是外径。</summary>
    public static (double W, double H, bool Round) Size(MEPCurve c) => c switch
    {
        Pipe p => (p.Num(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER, p.Diameter), p.Num(BuiltInParameter.RBS_PIPE_OUTER_DIAMETER, p.Diameter), true),
        Conduit d => (d.Num(BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM, d.Diameter), d.Num(BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM, d.Diameter), true),
        CableTray t => (t.Width, t.Height, false),
        _ => Ends(c).FirstOrDefault() is { Shape: ConnectorProfileType.Round } r ? (r.Radius * 2, r.Radius * 2, true) : (c.Width, c.Height, false)
    };
    public static string SizeText(Element e) => e.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString() ?? "";
    public static string SystemName(Element e) => e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
    public static string SystemType(Element e) => (e.get_Parameter(BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM) ?? e.get_Parameter(BuiltInParameter.RBS_DUCT_SYSTEM_TYPE_PARAM))?.AsValueString() ?? "";

    /// <summary>照着 src 的类型、系统、尺寸、标高建一段新的（复制再改位置，参数都带过来）。</summary>
    public static MEPCurve Like(MEPCurve src, XYZ a, XYZ b)
    {
        var d = src.Document; if (a.DistanceTo(b) < K.Ft(3)) throw new KitException("管段太短");
        var n = (MEPCurve)d.GetElement(ElementTransformUtils.CopyElement(d, src.Id, XYZ.Zero).First());
        ((LocationCurve)n.Location).Curve = Line.CreateBound(a, b); d.Regenerate(); return n;
    }

    /// <summary>把两个接口接起来：同一直线用直连或变径，有夹角用弯头。</summary>
    public static FamilyInstance? Join(Connector a, Connector b)
    {
        var d = a.Owner.Document; double dot = a.CoordinateSystem.BasisZ.DotProduct(b.CoordinateSystem.BasisZ);
        if (dot > -0.9999) return d.Create.NewElbowFitting(a, b);
        bool same = a.Shape == b.Shape && (a.Shape == ConnectorProfileType.Round ? Math.Abs(a.Radius - b.Radius) < 1e-5 : Math.Abs(a.Width - b.Width) < 1e-5 && Math.Abs(a.Height - b.Height) < 1e-5);
        if (!same) return d.Create.NewTransitionFitting(a, b);
        a.ConnectTo(b); return null;
    }

    /// <summary>在 p 处把管断开，返回两段靠近断点的接口。水管风管用自带接口，桥架线管靠复制。</summary>
    public static (Connector A, Connector B) Break(MEPCurve c, XYZ p)
    {
        var d = c.Document; var l = Ln(c); p = l.Project(p).XYZPoint; MEPCurve n;
        if (p.DistanceTo(l.GetEndPoint(0)) < K.Ft(5) || p.DistanceTo(l.GetEndPoint(1)) < K.Ft(5)) throw new KitException("断开位置在管端上");
        if (c is Pipe) n = (MEPCurve)d.GetElement(PlumbingUtils.BreakCurve(d, c.Id, p)); else if (c is Duct) n = (MEPCurve)d.GetElement(MechanicalUtils.BreakCurve(d, c.Id, p));
        else
        {
            XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); var far = Partner(Near(c, b)); if (far != null) far.DisconnectFrom(Near(c, b));
            n = Like(c, p, b); ((LocationCurve)c.Location).Curve = Line.CreateBound(a, p); d.Regenerate(); if (far != null) far.ConnectTo(Near(n, b));
        }
        d.Regenerate(); return (Near(c, p), Near(n, p));
    }

    /// <summary>把支管接口接到主管上：先试三通，不行再试接头（风管贴接）。main 会变成两段。</summary>
    public static FamilyInstance Tap(MEPCurve main, Connector branch)
    {
        var d = main.Document; XYZ p = Ln(main).Project(branch.Origin).XYZPoint; string why;
        using (var st = new SubTransaction(d)) { st.Start(); try { var (a, b) = Break(main, p); var f = d.Create.NewTeeFitting(a, b, branch); st.Commit(); return f; } catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or KitException) { why = ex.Message; st.RollBack(); } }
        if (main is not (Duct or Pipe)) throw new KitException("三通没接上：" + why);
        try { return d.Create.NewTakeoffFitting(branch, main); } catch (Autodesk.Revit.Exceptions.ApplicationException) { throw new KitException("三通和接头都没接上，请检查布管系统配置"); }
    }

    /// <summary>把管的一端延长或缩短到 p（p 在管线所在直线上）。</summary>
    public static void MoveEnd(MEPCurve c, XYZ near, XYZ p)
    {
        var l = Ln(c); XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); bool first = a.DistanceTo(near) < b.DistanceTo(near); XYZ x = first ? p : a, y = first ? b : p;
        if ((y - x).DotProduct(l.Direction) < K.Ft(3)) throw new KitException("管太短，退不出这段距离"); ((LocationCurve)c.Location).Curve = Line.CreateBound(x, y); c.Document.Regenerate();
    }

    /// <summary>一条相连的管线依次经过的点（管端、弯头转角），支管忽略。返回点和对应截面宽方向。</summary>
    public static List<XYZ> Route(IList<MEPCurve> curves)
    {
        var left = curves.ToList(); var pts = new List<XYZ>(); if (left.Count == 0) return pts;
        // 找端头：另一端附近没有别的选中管
        XYZ E(MEPCurve c, int i) => Ln(c).GetEndPoint(i); double Gap(MEPCurve c, int i) => left.Where(o => o.Id != c.Id).Select(o => Math.Min(E(o, 0).DistanceTo(E(c, i)), E(o, 1).DistanceTo(E(c, i)))).DefaultIfEmpty(1e9).Min();
        var s = left.SelectMany(c => new[] { (c, i: 0, g: Gap(c, 0)), (c, i: 1, g: Gap(c, 1)) }).OrderByDescending(x => x.g).First(); var cur = s.c; int st = s.i;
        for (; ; )
        {
            XYZ a = E(cur, st), b = E(cur, 1 - st); left.Remove(cur);
            if (pts.Count > 0) { XYZ q = pts[pts.Count - 1], u = pts.Count > 1 ? (q - pts[pts.Count - 2]).Normalize() : (a - q).Normalize(), v = (b - a).Normalize(); if (u.CrossProduct(v).GetLength() > 0.02) { double k = (a - q).CrossProduct(v).DotProduct(u.CrossProduct(v)) / Math.Pow(u.CrossProduct(v).GetLength(), 2); pts[pts.Count - 1] = q + u * k; } else pts.RemoveAt(pts.Count - 1); if (pts.Count == 0) pts.Add(a); } else pts.Add(a);
            pts.Add(b); if (left.Count == 0) break;
            var n = left.SelectMany(c => new[] { (c, i: 0, g: E(c, 0).DistanceTo(b)), (c, i: 1, g: E(c, 1).DistanceTo(b)) }).OrderBy(x => x.g).First(); if (n.g > K.Ft(3000)) throw new KitException("选中的管线中间断开了（隔了 3 m 以上）"); cur = n.c; st = n.i;
        }
        return pts;
    }
}
