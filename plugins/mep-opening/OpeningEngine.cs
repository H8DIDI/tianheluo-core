using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using Autodesk.Revit.UI;

namespace KaifaTools.MepOpening;

internal enum HostKind { Wall, Floor, Beam }
internal enum Scope { Selection, View, Model }

internal sealed class Options
{
    public Scope Scope = Scope.View;
    public bool Pipe = true, Duct = true, Tray = true, Conduit = true;
    public bool Wall = true, Floor = true, Beam = true;
    public bool LinkHosts = true, LinkMeps;
    public bool Cut = true, Sleeve = true;
    public double ClearRound = 10, ClearRect = 50, Step = 10, MergeGap, SlabExtend = 50;
}

/// <summary>一段直管（世界坐标，毫米）。</summary>
internal sealed class MepRun
{
    public string Key = "", Label = "";
    public ElementId Id = ElementId.InvalidElementId;
    public bool Linked, Round;
    public V3 A, B, XDir, YDir;
    public double W, H;          // 含保温
}

internal sealed class HostItem
{
    public Element El = null!;
    public Transform? Link;      // null = 本模型
    public HostKind Kind;
    public string Label = "", Level = "";
    public V3 Min, Max;
    public bool Grouped;
    private List<Solid>? _solids;
    public List<Solid> Solids => _solids ??= OpeningEngine.SolidsOf(El);
    public void Forget() => _solids = null;
}

internal sealed class Crossing
{
    public MepRun Mep = null!;
    public V3 Enter, Exit, U, V, N;
    public UvBox Box;            // 洞口范围
    public bool Through;
    public bool RoundHole;       // 楼板上的圆洞
    public double SleeveOd, SleeveT;
    public string SleeveName = "";
    public string BeamFace = "";
}

/// <summary>清单里的一行 = 一个洞（可能合并了几根管）。</summary>
internal sealed class HoleRow
{
    public HostItem Host = null!;
    public List<Crossing> Items = new List<Crossing>();
    public UvBox Box;
    public bool Merged => Items.Count > 1;
    public string Key = "", Sign = "", Note = "", Result = "";
    public ElementId Existing = ElementId.InvalidElementId;
    public bool Checked = true;
    public string Mep => Merged ? Items.Count + " 根：" + string.Join("、", Items.Select(i => i.Mep.Label).Distinct().Take(4)) : Items[0].Mep.Label;
    public string Size => !Merged && Items[0].RoundHole ? "φ" + Items[0].Box.Width.ToString("0") : Box.Width.ToString("0") + "×" + Box.Height.ToString("0");
    public string Sleeve => Merged || Items[0].SleeveOd <= 0 ? "矩形 " + Box.Width.ToString("0") + "×" + Box.Height.ToString("0") : Items[0].SleeveName;
    public double CenterZ => (Items.Min(i => Math.Min(i.Enter.Z, i.Exit.Z)) + Items.Max(i => Math.Max(i.Enter.Z, i.Exit.Z))) / 2;
}

internal static class OpeningEngine
{
    public const string AppId = "THL.mep-opening";
    private const double Ft = 304.8;
    private const double MinCos = 0.34;      // 管线和墙面 / 板面夹角小于约 20° 的不处理（多半是埋在里面走）

    private static V3 Mm(XYZ p) => new V3(p.X * Ft, p.Y * Ft, p.Z * Ft);
    private static V3 Dir(XYZ p) => new V3(p.X, p.Y, p.Z);
    private static XYZ Pt(V3 p) => new XYZ(p.X / Ft, p.Y / Ft, p.Z / Ft);
    private static XYZ Vec(V3 p) => new XYZ(p.X, p.Y, p.Z);

    // ───────────── 查找 ─────────────

    public static List<HoleRow> Find(UIDocument uidoc, Options o, out string summary)
    {
        var doc = uidoc.Document;
        var picked = uidoc.Selection.GetElementIds();
        var links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Where(l => l.GetLinkDocument() is not null).ToList();

        var meps = new List<MepRun>();
        FilteredElementCollector src = o.Scope == Scope.View ? new FilteredElementCollector(doc, doc.ActiveView.Id) : new FilteredElementCollector(doc);
        IEnumerable<Element> own = o.Scope == Scope.Selection ? picked.Select(doc.GetElement) : src.OfClass(typeof(MEPCurve));
        foreach (var e in own) AddMep(meps, e, null, o);
        foreach (var l in links)
        {
            bool use = o.Scope == Scope.Selection ? picked.Contains(l.Id) : o.LinkMeps;
            if (!use) continue;
            foreach (var e in new FilteredElementCollector(l.GetLinkDocument()).OfClass(typeof(MEPCurve))) AddMep(meps, e, l, o);
        }

        var hosts = new List<HostItem>();
        AddHosts(hosts, doc, null, o);
        if (o.LinkHosts) foreach (var l in links) AddHosts(hosts, l.GetLinkDocument(), l, o);

        var rows = new List<HoleRow>();
        int flat = 0;
        foreach (var h in hosts)
        {
            var found = new List<Crossing>();
            foreach (var m in meps)
            {
                double r = Math.Max(m.W, m.H);
                if (!Overlap(m, h, r)) continue;
                try { Cross(m, h, o, found, ref flat); } catch (Exception) { }
            }
            if (found.Count > 0) rows.AddRange(ToRows(h, found, o));
        }
        MatchExisting(doc, rows, o);
        summary = $"管线 {meps.Count} 根，墙板梁 {hosts.Count} 个，找到 {rows.Count} 处要开洞的位置" + (flat > 0 ? $"；另有 {flat} 处管线几乎贴着面走（多半是埋管），没列出" : "") + "。";
        return rows;
    }

    private static bool Overlap(MepRun m, HostItem h, double r) =>
        Math.Min(m.A.X, m.B.X) - r <= h.Max.X && Math.Max(m.A.X, m.B.X) + r >= h.Min.X &&
        Math.Min(m.A.Y, m.B.Y) - r <= h.Max.Y && Math.Max(m.A.Y, m.B.Y) + r >= h.Min.Y &&
        Math.Min(m.A.Z, m.B.Z) - r <= h.Max.Z && Math.Max(m.A.Z, m.B.Z) + r >= h.Min.Z;

    private static double P(Element e, BuiltInParameter bip) => (e.get_Parameter(bip)?.AsDouble() ?? 0) * Ft;

    private static void AddMep(List<MepRun> list, Element? e, RevitLinkInstance? link, Options o)
    {
        if (e is not MEPCurve || (e.Location as LocationCurve)?.Curve is not Line line) return;
        var m = new MepRun { Id = e.Id, Linked = link is not null, Key = (link?.UniqueId ?? "") + e.UniqueId };
        double ins = 2 * P(e, BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS);
        string size;
        if (e is Pipe && o.Pipe)
        {
            m.Round = true; m.W = P(e, BuiltInParameter.RBS_PIPE_OUTER_DIAMETER);
            size = "水管 DN" + P(e, BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).ToString("0");
        }
        else if (e is Duct && o.Duct)
        {
            double d = P(e, BuiltInParameter.RBS_CURVE_DIAMETER_PARAM);
            if (d > 0) { m.Round = true; m.W = d; size = "风管 φ" + d.ToString("0"); }
            else { m.W = P(e, BuiltInParameter.RBS_CURVE_WIDTH_PARAM); m.H = P(e, BuiltInParameter.RBS_CURVE_HEIGHT_PARAM); size = $"风管 {m.W:0}×{m.H:0}"; }
        }
        else if (e is CableTray && o.Tray)
        {
            m.W = P(e, BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM); m.H = P(e, BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM);
            size = $"桥架 {m.W:0}×{m.H:0}";
        }
        else if (e is Conduit && o.Conduit)
        {
            m.Round = true; m.W = P(e, BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM);
            size = "线管 φ" + m.W.ToString("0");
        }
        else return;
        if (m.W <= 0) return;
        m.W += ins; m.H = m.Round ? m.W : m.H + ins;
        m.Label = size + (ins > 0 ? "（含保温）" : "") + (m.Linked ? "（链接）" : "");

        var tf = link?.GetTotalTransform() ?? Transform.Identity;
        m.A = Mm(tf.OfPoint(line.GetEndPoint(0))); m.B = Mm(tf.OfPoint(line.GetEndPoint(1)));
        V3 t = (m.B - m.A).Unit();
        V3 x = default;
        if (!m.Round)
            foreach (Connector c in ((MEPCurve)e).ConnectorManager.Connectors)
                if (c.ConnectorType == ConnectorType.End) { x = Dir(tf.OfVector(c.CoordinateSystem.BasisX)); break; }   // 连接件的 X 方向 = 宽度方向
        x = x - t * x.Dot(t);
        if (x.Length < 0.1) x = Math.Abs(t.Z) > 0.99 ? new V3(1, 0, 0) : t.Cross(new V3(0, 0, 1));
        m.XDir = x.Unit(); m.YDir = t.Cross(m.XDir).Unit();
        list.Add(m);
    }

    private static void AddHosts(List<HostItem> list, Document d, RevitLinkInstance? link, Options o)
    {
        var tf = link?.GetTotalTransform();
        void Add(Element e, HostKind k, string label)
        {
            var bb = e.get_BoundingBox(null);
            if (bb is null) return;
            var pts = new List<V3>();
            foreach (double x in new[] { bb.Min.X, bb.Max.X }) foreach (double y in new[] { bb.Min.Y, bb.Max.Y }) foreach (double z in new[] { bb.Min.Z, bb.Max.Z })
                pts.Add(Mm(tf is null ? new XYZ(x, y, z) : tf.OfPoint(new XYZ(x, y, z))));
            var lv = e.LevelId is { } id && id != ElementId.InvalidElementId ? d.GetElement(id) : null;
            if (lv is null && e.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId() is { } rid) lv = d.GetElement(rid);
            list.Add(new HostItem
            {
                El = e, Link = tf, Kind = k, Label = label + (link is null ? "" : "（链接）"), Level = lv?.Name ?? "",
                Grouped = link is null && e.GroupId != ElementId.InvalidElementId,
                Min = new V3(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Min(p => p.Z)), Max = new V3(pts.Max(p => p.X), pts.Max(p => p.Y), pts.Max(p => p.Z)),
            });
        }
        if (o.Wall)
            foreach (var w in new FilteredElementCollector(d).OfClass(typeof(Wall)).Cast<Wall>())
                if (!w.IsStackedWall && w.WallType?.Kind != WallKind.Curtain) Add(w, HostKind.Wall, "墙 " + w.Name);
        if (o.Floor)
            foreach (var f in new FilteredElementCollector(d).OfClass(typeof(Floor))) Add(f, HostKind.Floor, "楼板 " + f.Name);
        if (o.Beam)
            foreach (var b in new FilteredElementCollector(d).OfCategory(BuiltInCategory.OST_StructuralFraming).OfClass(typeof(FamilyInstance)))
                if ((b.Location as LocationCurve)?.Curve is Line) Add(b, HostKind.Beam, "梁 " + b.Name);
    }

    public static List<Solid> SolidsOf(Element e)
    {
        var res = new List<Solid>();
        void Walk(GeometryElement? g)
        {
            if (g is null) return;
            foreach (var x in g)
            {
                if (x is Solid s && s.Volume > 1e-6) res.Add(s);
                else if (x is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
            }
        }
        Walk(e.get_Geometry(new Autodesk.Revit.DB.Options { DetailLevel = ViewDetailLevel.Fine }));
        return res;
    }

    /// <summary>线段在构件实体里的那几段（世界坐标，毫米）。</summary>
    private static List<(V3 A, V3 B)> Inside(HostItem h, V3 a, V3 b)
    {
        var res = new List<(V3, V3)>();
        XYZ pa = Pt(a), pb = Pt(b);
        if (h.Link is not null) { var inv = h.Link.Inverse; pa = inv.OfPoint(pa); pb = inv.OfPoint(pb); }
        if (pa.DistanceTo(pb) < 0.01) return res;
        var line = Line.CreateBound(pa, pb);
        using var opt = new SolidCurveIntersectionOptions { ResultType = SolidCurveIntersectionMode.CurveSegmentsInside };
        foreach (var s in h.Solids)
        {
            SolidCurveIntersection hit;
            try { hit = s.IntersectWithCurve(line, opt); } catch (Exception) { continue; }
            for (int i = 0; i < hit.SegmentCount; i++)
            {
                var c = hit.GetCurveSegment(i);
                XYZ p = c.GetEndPoint(0), q = c.GetEndPoint(1);
                if (h.Link is not null) { p = h.Link.OfPoint(p); q = h.Link.OfPoint(q); }
                if (p.DistanceTo(q) * Ft > 1) res.Add((Mm(p), Mm(q)));
            }
        }
        return res;
    }

    private static void Cross(MepRun m, HostItem h, Options o, List<Crossing> found, ref int flat)
    {
        V3 t = (m.B - m.A).Unit(), z = new V3(0, 0, 1);
        foreach (var (p, q) in Inside(h, m.A, m.B))
        {
            var c = new Crossing { Mep = m, Enter = p, Exit = q };
            c.Through = (p - m.A).Length > 1 && (q - m.B).Length > 1 && (p - m.B).Length > 1 && (q - m.A).Length > 1;
            if (h.Kind == HostKind.Floor)
            {
                c.U = Math.Abs(t.Z) > 0.9 ? new V3(m.XDir.X, m.XDir.Y, 0).Unit() : new V3(t.X, t.Y, 0).Unit();
                c.V = z.Cross(c.U);
            }
            else
            {
                var d = HostDir(h, p);
                if (h.Kind == HostKind.Wall) { c.U = new V3(d.X, d.Y, 0).Unit(); c.V = z; }
                else
                {
                    V3 side = d.Cross(z).Unit(), up = side.Cross(d).Unit();
                    bool vertical = Math.Abs(t.Dot(up)) > Math.Abs(t.Dot(side));
                    c.U = d; c.V = vertical ? side : up; c.BeamFace = vertical ? "Z" : "Y";
                }
            }
            c.N = c.U.Cross(c.V).Unit();

            // 洞口大小：圆管放套管时按套管外径，不放时按管外径加间隙；矩形按四周间隙
            double w = m.W, ht = m.H, clear = o.ClearRect;
            if (m.Round)
            {
                clear = 0;
                if (o.Sleeve)
                {
                    var s = OpeningMath.PickSleeve(m.W, o.ClearRound);
                    c.SleeveOd = s.Od; c.SleeveT = s.T;
                    c.SleeveName = (s.Dn > 0 ? "DN" + s.Dn + " " : "") + $"φ{s.Od:0.#}×{s.T:0.#}";
                    w = ht = s.Od;
                }
                else w = ht = m.W + 2 * o.ClearRound;
            }
            if (!OpeningMath.Footprint(p, q, OpeningMath.Section(m.Round, w, ht, m.XDir, m.YDir), c.U, c.V, MinCos, out var box)) { flat++; continue; }
            c.RoundHole = m.Round && h.Kind == HostKind.Floor && Math.Abs(t.Z) > 0.995;
            c.Box = OpeningMath.Grow(box, clear, o.Step);
            if (c.RoundHole)      // 外切多边形会比圆略大，圆洞直接按直径取整
            {
                double dia = OpeningMath.RoundUp(w, o.Step), cu = (box.U0 + box.U1) / 2, cv = (box.V0 + box.V1) / 2;
                c.Box = new UvBox { U0 = cu - dia / 2, U1 = cu + dia / 2, V0 = cv - dia / 2, V1 = cv + dia / 2 };
            }
            found.Add(c);
        }
    }

    private static V3 HostDir(HostItem h, V3 at)
    {
        var curve = (h.El.Location as LocationCurve)?.Curve ?? throw new InvalidOperationException("没有定位线");
        XYZ p = Pt(at);
        if (h.Link is not null) p = h.Link.Inverse.OfPoint(p);
        XYZ d = curve is Line l ? l.Direction : curve.ComputeDerivatives(curve.Project(p).Parameter, false).BasisX;
        if (h.Link is not null) d = h.Link.OfVector(d);
        return Dir(d).Unit();
    }

    private static IEnumerable<HoleRow> ToRows(HostItem h, List<Crossing> found, Options o)
    {
        // 只有同一个面、方向一致的洞才能合并；梁上不合并
        var left = new List<Crossing>(found);
        while (left.Count > 0)
        {
            var first = left[0];
            var same = h.Kind == HostKind.Beam || o.MergeGap <= 0 ? new List<Crossing> { first }
                : left.Where(c => h.Kind == HostKind.Floor || Math.Abs(c.U.Dot(first.U)) > 0.9999).ToList();
            left.RemoveAll(same.Contains);
            var boxes = same.Select(c => ReferenceEquals(c, first) ? c.Box : Reproject(c, first)).ToList();
            foreach (var g in OpeningMath.Group(boxes, o.MergeGap))
            {
                var row = new HoleRow { Host = h };
                foreach (int i in g) row.Items.Add(same[i]);
                if (g.Count == 1) row.Box = same[g[0]].Box;
                else
                {
                    // 合并洞统一用第一根的坐标轴
                    row.Box = boxes[g[0]];
                    foreach (int i in g) row.Box = row.Box.Union(boxes[i]);
                    foreach (var c in row.Items) { c.U = first.U; c.V = first.V; c.N = first.N; c.RoundHole = false; }
                }
                Describe(row, h);
                yield return row;
            }
        }
    }

    private static UvBox Reproject(Crossing c, Crossing axis)
    {
        var b = new UvBox { U0 = double.MaxValue, V0 = double.MaxValue, U1 = double.MinValue, V1 = double.MinValue };
        foreach (double u in new[] { c.Box.U0, c.Box.U1 })
            foreach (double v in new[] { c.Box.V0, c.Box.V1 })
            {
                V3 p = c.U * u + c.V * v + c.N * c.Enter.Dot(c.N);
                double pu = p.Dot(axis.U), pv = p.Dot(axis.V);
                b.U0 = Math.Min(b.U0, pu); b.U1 = Math.Max(b.U1, pu); b.V0 = Math.Min(b.V0, pv); b.V1 = Math.Max(b.V1, pv);
            }
        return b;
    }

    private static void Describe(HoleRow row, HostItem h)
    {
        var notes = new List<string>();
        if (row.Items.Any(i => !i.Through)) { notes.Add("管线端头停在构件里，没有穿透，请先核对"); row.Checked = false; }
        if (h.Grouped) notes.Add("在模型组里，只能放套管");
        if (h.Kind == HostKind.Beam)
        {
            double height = h.Max.Z - h.Min.Z;
            notes.Add(row.Items[0].BeamFace == "Z" ? "竖向穿梁，请结构确认" : row.Box.Height > height / 3 ? "洞高超过梁高 1/3，请结构确认" : "梁上开洞请结构确认");
        }
        row.Note = string.Join("；", notes);
        string raw = (h.Link is null ? "" : "L") + h.El.UniqueId + "|" + string.Join("|", row.Items.Select(i => i.Mep.Key).OrderBy(x => x, StringComparer.Ordinal));
        row.Key = Hash(raw);
        var c = row.Items[0];
        row.Sign = Hash(FormattableString.Invariant($"{row.Box.U0:0},{row.Box.U1:0},{row.Box.V0:0},{row.Box.V1:0},{c.Enter.Dot(c.N):0},{c.Exit.Dot(c.N):0},{row.Sleeve}"));
    }

    private static string Hash(string s)
    {
        using var sha = SHA256.Create();
        return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(12).Select(b => b.ToString("x2")));
    }

    private static void MatchExisting(Document doc, List<HoleRow> rows, Options o)
    {
        // 同一根管穿过同一面弧墙两次时键相同，补序号区分
        foreach (var g in rows.GroupBy(r => r.Key).Where(g => g.Count() > 1).ToList())
        {
            int i = 0;
            foreach (var r in g.ToList()) r.Key += "-" + i++;
        }
        var old = new Dictionary<string, (ElementId Id, string Sign)>();
        foreach (var ds in new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>())
        {
            if (ds.ApplicationId != AppId) continue;
            var p = ds.ApplicationDataId.Split(':');
            if (p.Length == 2) old[p[0]] = (ds.Id, p[1]);
        }
        foreach (var r in rows)
        {
            if (!old.TryGetValue(r.Key, out var x)) continue;
            r.Existing = x.Id;
            bool sameSleeve = x.Sign == r.Sign;
            bool stillToCut = o.Cut && r.Host.Link is null && !r.Host.Grouped;
            string n = sameSleeve ? "套管已放过" : "管线动过，会更新套管";
            r.Note = r.Note.Length > 0 ? n + "；" + r.Note : n;
            if (sameSleeve && !stillToCut) r.Checked = false;
        }
    }

    // ───────────── 写入 ─────────────

    public static string Apply(Document doc, List<HoleRow> rows, Options o)
    {
        int cut = 0, sleeves = 0, failed = 0;
        var toVerify = new List<(HoleRow Row, ElementId Opening)>();
        using var tx = new Transaction(doc, "管线开洞与套管");
        tx.Start();
        foreach (var r in rows)
        {
            r.Result = "";
            if (o.Cut && r.Host.Link is null && !r.Host.Grouped)
            {
                using var st = new SubTransaction(doc);
                st.Start();
                try { var op = CutHole(doc, r); st.Commit(); toVerify.Add((r, op)); }
                catch (Exception ex) { st.RollBack(); r.Result = "没开成洞：" + ex.Message; failed++; }
            }
            if (o.Sleeve)
            {
                using var st = new SubTransaction(doc);
                st.Start();
                try
                {
                    if (r.Existing != ElementId.InvalidElementId && doc.GetElement(r.Existing) is not null) doc.Delete(r.Existing);
                    r.Existing = PlaceSleeve(doc, r, o);
                    st.Commit(); sleeves++;
                    r.Result = Join(r.Result, "已放套管");
                }
                catch (Exception ex) { st.RollBack(); r.Result = Join(r.Result, "没放成套管：" + ex.Message); failed++; }
            }
        }
        // 核对：重新取构件实体，管线中心处应该已经空了；没空说明洞没开在对的地方，撤掉这个洞
        doc.Regenerate();
        foreach (var h in toVerify.Select(v => v.Row.Host).Distinct()) h.Forget();
        var wrong = new List<ElementId>();
        foreach (var (r, op) in toVerify)
        {
            bool ok = r.Items.All(c => Inside(r.Host, c.Enter - (c.Exit - c.Enter).Unit() * 5, c.Exit + (c.Exit - c.Enter).Unit() * 5)
                .Sum(s => (s.B - s.A).Length) < 0.05 * (c.Exit - c.Enter).Length + 1);
            if (ok) { cut++; r.Result = Join("已开洞", r.Result); }
            else { wrong.Add(op); failed++; r.Result = Join("洞开出来核对不对，已撤掉，请手动开", r.Result); }
        }
        foreach (var id in wrong) if (doc.GetElement(id) is not null) doc.Delete(id);
        if (tx.Commit() != TransactionStatus.Committed)
        {
            foreach (var r in rows) r.Result = "Revit 没有提交，模型没有改动";
            return "Revit 没有提交这次修改，模型没有改动。";
        }
        return $"开洞 {cut} 个，放套管 {sleeves} 个" + (failed > 0 ? $"，{failed} 项没做成（看清单最后一列）" : "") + "。Ctrl+Z 可一次撤销。";
    }

    private static string Join(string a, string b) => a.Length == 0 ? b : b.Length == 0 ? a : a + "；" + b;

    private static V3 At(HoleRow r, double u, double v, double n) => r.Items[0].U * u + r.Items[0].V * v + r.Items[0].N * n;

    private static ElementId CutHole(Document doc, HoleRow r)
    {
        var c = r.Items[0];
        double mid = (c.Enter.Dot(c.N) + c.Exit.Dot(c.N)) / 2;
        Opening op;
        if (r.Host.Kind == HostKind.Wall)
            op = doc.Create.NewOpening((Wall)r.Host.El, Pt(At(r, r.Box.U0, r.Box.V0, mid)), Pt(At(r, r.Box.U1, r.Box.V1, mid)));
        else
        {
            var prof = new CurveArray();
            double n = r.Host.Kind == HostKind.Floor ? Math.Max(c.Enter.Dot(c.N), c.Exit.Dot(c.N)) : mid;
            if (!r.Merged && c.RoundHole)
            {
                XYZ o = Pt(At(r, (r.Box.U0 + r.Box.U1) / 2, (r.Box.V0 + r.Box.V1) / 2, n));
                double rad = r.Box.Width / 2 / Ft;
                prof.Append(Arc.Create(o, rad, 0, Math.PI, Vec(c.U), Vec(c.V)));
                prof.Append(Arc.Create(o, rad, Math.PI, 2 * Math.PI, Vec(c.U), Vec(c.V)));
            }
            else foreach (var l in Rect(r, r.Box, n)) prof.Append(l);
            op = r.Host.Kind == HostKind.Floor
                ? doc.Create.NewOpening(r.Host.El, prof, false)
                : doc.Create.NewOpening(r.Host.El, prof, c.BeamFace == "Z" ? Autodesk.Revit.Creation.eRefFace.CenterZ : Autodesk.Revit.Creation.eRefFace.CenterY);
        }
        if (op is null) throw new InvalidOperationException("Revit 没有生成洞口");
        return op.Id;
    }

    private static List<Curve> Rect(HoleRow r, UvBox b, double n)
    {
        XYZ[] p = { Pt(At(r, b.U0, b.V0, n)), Pt(At(r, b.U1, b.V0, n)), Pt(At(r, b.U1, b.V1, n)), Pt(At(r, b.U0, b.V1, n)) };
        return Enumerable.Range(0, 4).Select(i => (Curve)Line.CreateBound(p[i], p[(i + 1) % 4])).ToList();
    }

    private static ElementId PlaceSleeve(Document doc, HoleRow r, Options o)
    {
        var c = r.Items[0];
        double ext = r.Host.Kind == HostKind.Floor ? o.SlabExtend : 0;
        Solid solid;
        if (!r.Merged && c.SleeveOd > 0)
        {
            V3 a = c.Enter, b = c.Exit;
            if (a.Z > b.Z) (a, b) = (b, a);
            V3 t = (b - a).Unit();
            b += t * ext;                                    // 楼板套管上口高出板面，下口平板底
            V3 x = (Math.Abs(t.Z) > 0.9 ? new V3(1, 0, 0) : new V3(0, 0, 1)).Cross(t).Unit(), y = t.Cross(x);
            CurveLoop Circle(double rad)
            {
                var l = new CurveLoop();
                l.Append(Arc.Create(Pt(a), rad / Ft, 0, Math.PI, Vec(x), Vec(y)));
                l.Append(Arc.Create(Pt(a), rad / Ft, Math.PI, 2 * Math.PI, Vec(x), Vec(y)));
                return l;
            }
            solid = GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { Circle(c.SleeveOd / 2), Circle(c.SleeveOd / 2 - c.SleeveT) }, Vec(t), (b - a).Length / Ft);
        }
        else
        {
            const double wall = 3;                           // 矩形套管按 3 mm 钢板
            var ns = r.Items.SelectMany(i => new[] { i.Enter.Dot(c.N), i.Exit.Dot(c.N) }).ToList();
            double n0 = ns.Min(), n1 = ns.Max();
            if (ext > 0) { if (c.N.Z > 0) n1 += ext; else n0 -= ext; }
            var inner = new UvBox { U0 = r.Box.U0 + wall, U1 = r.Box.U1 - wall, V0 = r.Box.V0 + wall, V1 = r.Box.V1 - wall };
            solid = GeometryCreationUtilities.CreateExtrusionGeometry(
                new List<CurveLoop> { CurveLoop.Create(Rect(r, r.Box, n0)), CurveLoop.Create(Rect(r, inner, n0)) }, Vec(c.N), (n1 - n0) / Ft);
        }
        var ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel));
        ds.ApplicationId = AppId;
        ds.ApplicationDataId = r.Key + ":" + r.Sign;
        ds.SetShape(new List<GeometryObject> { solid });
        ds.Name = "套管 " + r.Sleeve;
        ds.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set($"套管 {r.Sleeve}；洞口 {r.Size}；{r.Mep}；{r.Host.Label}");
        return ds.Id;
    }
}
