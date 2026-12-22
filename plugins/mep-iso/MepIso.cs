using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.Kit;
using KaifaTools.MepIso;

namespace KaifaTools.Commands;

/// <summary>把选中的管网画成轴测系统图（绘图视图），或导出 PCF 给管段加工软件。</summary>
public class MepIsoCommand : KitCommand
{
    protected override string Title => "管道轴测系统图";
    private static P3 V(XYZ p) => new P3(p.X * K.Mm, p.Y * K.Mm, p.Z * K.Mm);
    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "选中一根管就能画整条网。", "画轴测系统图（水管、风管、桥架、线管）", "导出 PCF 文件（只含水管）"); if (m < 0) return; var s = c.SelectedOrPick(e => Mep.Cons(e).Count > 0 && (m == 0 || e.Category.Id.V() != (long)(int)BuiltInCategory.OST_DuctCurves), "管线");
        var a = new Ask(Title, m == 0 ? "按 1:1 的真实长度投影，图上线段长度和管长成比例。" : "PCF 坐标取项目内部坐标，单位 mm。零件编码取构件类型的「类型标记」，没有的自动编号。", "mep-iso" + m).Choice("net", "范围", new[] { "从选中的沿连接关系找整条网", "只画选中的" }); if (m == 0) a.Choice("k", "轴测方式", new[] { "45° 斜轴测（国内给排水系统图常用）", "正等测（30°）" }).Num("rot", "先把模型水平转 度（避免管线重叠）", 0).Num("scale", "视图比例 1:", 100, 1).Bool("size", "标管径", true).Num("min", "短于多少 mm 的管不标", 600, 0).Bool("z", "在转折处标高（中心标高 m）", true).Bool("lv", "画楼层线", true).Bool("eq", "写设备、末端名称", true); if (!a.Show()) return;
        var es = a.I("net") == 0 ? Mep.Net(s) : s; if (m == 1) { Pcf(c, es); return; } if (es.Count > 4000) throw new KitException($"有 {es.Count} 个构件，太多了。请只选一部分再画。"); int kind = a.I("k") == 0 ? 1 : 0; double sc = a.N("scale"), rot = a.N("rot") * Math.PI / 180; XYZ mid = es.Select(e => e.get_BoundingBox(null)).Where(b => b != null).Aggregate(XYZ.Zero, (p, b) => p + (b.Min + b.Max) / 2) / es.Count; var tr = Transform.CreateRotation(XYZ.BasisZ, rot); P2 X(XYZ p) => IsoMath.Project(V(tr.OfPoint(p - new XYZ(mid.X, mid.Y, 0))), kind);
        ViewDrafting? v = null; int n = 0;
        c.Tx(Title, () =>
        {
            v = K.Drafting(d, "系统图 " + (Mep.SystemName(s[0]) is { Length: > 0 } sn ? sn : Mep.SystemType(s[0])), (int)sc); var pen = new Pen(v); var zs = new HashSet<(long, long)>(); void Ln(P2 i0, P2 i1, bool w) => pen.Line(i0.X, i0.Y, i1.X, i1.Y, w);
            void Lev(XYZ p) { if (!a.B("z")) return; var q = X(p); if (!zs.Add(((long)Math.Round(q.X / (8 * sc)), (long)Math.Round(q.Y / (4 * sc))))) return; pen.Line(q.X, q.Y, q.X + 3 * sc, q.Y + 3 * sc); pen.Line(q.X + 3 * sc, q.Y + 3 * sc, q.X + 12 * sc, q.Y + 3 * sc); pen.Text(q.X + 3 * sc, q.Y + 6.5 * sc, (p.Z * 0.3048).ToString("+0.000;-0.000;±0.000")); }
            foreach (var e in es)
            {
                if (e is MEPCurve mc && mc.Location is LocationCurve lc) { var t = lc.Curve.Tessellate(); for (int i = 1; i < t.Count; i++) Ln(X(t[i - 1]), X(t[i]), true); n++; if (a.B("size") && lc.Curve is Line l && l.Length * K.Mm >= a.N("min")) { P2 p = X(l.GetEndPoint(0)), q = X(l.GetEndPoint(1)), u = (q - p).Unit(); if ((q - p).Len > 6 * sc) { if (u.X < -1e-6 || Math.Abs(u.X) < 1e-6 && u.Y < 0) u = u * -1; P2 at = (p + q) * 0.5 + u.Left * (3.5 * sc); pen.Text(at.X, at.Y, Mep.SizeText(e), true, Math.Atan2(u.Y, u.X)); } } continue; }
                var ks = Mep.Ends(e); if (ks.Count == 0) continue; XYZ o = e.Location is LocationPoint lp && Mep.Fitting(e) ? lp.Point : ks.Aggregate(XYZ.Zero, (p, k) => p + k.Origin) / ks.Count; var x = X(o); n++;
                if (Mep.Fitting(e)) { foreach (var k in ks) Ln(X(k.Origin), x, true); if (ks.Count == 2 && ks[0].CoordinateSystem.BasisZ.DotProduct(ks[1].CoordinateSystem.BasisZ) > -0.99) Lev(o); continue; }
                if (Mep.Accessory(e) && ks.Count >= 2) { P2 p = X(ks[0].Origin), q = X(ks[1].Origin), u = (q - p).Unit(); if (u.Len < 0.5) continue; double r = 1.8 * sc; P2 p1 = x - u * r, q1 = x + u * r, w = u.Left * (r * 0.7); Ln(p, p1, true); Ln(q1, q, true); Ln(p1 + w, p1 - w, false); Ln(q1 + w, q1 - w, false); Ln(p1 + w, q1 - w, false); Ln(p1 - w, q1 + w, false); continue; }
                foreach (var k in ks.Where(k => k.IsConnected)) Ln(X(k.Origin), x, false); pen.Rect(x.X - 2 * sc, x.Y - 1.5 * sc, x.X + 2 * sc, x.Y + 1.5 * sc); if (a.B("eq")) pen.Text(x.X + 3 * sc, x.Y + 1.5 * sc, e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mk ? mk : e.Name);
            }
            if (a.B("lv")) { var ps = es.SelectMany(Mep.Cons).Select(k => k.Origin).ToList(); double z0 = ps.Min(p => p.Z), z1 = ps.Max(p => p.Z), left = ps.Min(p => X(p).X) - 25 * sc; foreach (var l in c.Levels().Where(l => l.ProjectElevation > z0 - 5 && l.ProjectElevation < z1 + 5)) { double y = l.ProjectElevation * K.Mm; pen.Line(left, y, left + 18 * sc, y); pen.Text(left, y + 4 * sc, $"{l.Name} {l.ProjectElevation * 0.3048:0.000}"); } }
        });
        c.Ui.ActiveView = v!; c.Done($"画好了，{n} 个构件，在绘图视图「{v!.Name}」。" + (a.B("lv") ? "\n左侧楼层线表示立管上各层的高度；轴测图里前后方向会带来上下错动，水平管的高度以标注为准。" : ""));
    }

    private void Pcf(Ctx c, List<Element> es)
    {
        var parts = new List<PcfPart>(); int skip = 0; double Dn(Connector k) => k.Shape == ConnectorProfileType.Round ? Math.Round(k.Radius * 2 * K.Mm, 1) : 0; string Code(Element e) => (c.Doc.GetElement(e.GetTypeId())?.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_MARK)?.AsString() ?? "").Trim().Replace(' ', '-');
        foreach (var e in es)
        {
            var ks = Mep.Ends(e).Where(k => k.Domain == Domain.DomainPiping).ToList(); if (ks.Count == 0) { skip++; continue; } (P3, double) E(Connector k) => (V(k.Origin), Dn(k)); string size = Mep.SizeText(e), nm = $"{K.TypeName(e)} {size}".Trim(); var p = new PcfPart { Name = nm }; if (Code(e) is { Length: > 0 } cd) p.Code = $"{cd}-{Dn(ks[0]):0.#}";
            if (e is Pipe) { p.Ends = ks.Select(E).ToList(); parts.Add(p); continue; } if (e is not FamilyInstance f) { skip++; continue; }
            if (Mep.Fitting(e))
            {
                var pair = ks.SelectMany(x => ks.Where(y => x.Id < y.Id).Select(y => (x, y, t: x.CoordinateSystem.BasisZ.AngleTo(y.CoordinateSystem.BasisZ) * 180 / Math.PI))).ToList(); if (ks.Count == 2 && pair[0].t < 175) { p.Kind = "ELBOW"; p.Angle = 180 - pair[0].t; p.Ends = ks.Select(E).ToList(); p.Center = V(Meet(ks[0], ks[1])); }
                else if (ks.Count == 2) { p.Kind = Math.Abs(Dn(ks[0]) - Dn(ks[1])) > 0.5 ? ((ks[1].Origin - ks[0].Origin).CrossProduct(ks[0].CoordinateSystem.BasisZ).GetLength() > 0.003 ? "REDUCER-ECCENTRIC" : "REDUCER-CONCENTRIC") : "COUPLING"; p.Ends = ks.Select(E).ToList(); }
                else if (ks.Count == 3) { var run = pair.OrderByDescending(x => x.t).First(); var b = ks.First(k => k.Id != run.x.Id && k.Id != run.y.Id); p.Kind = "TEE"; p.Ends = new List<(P3, double)> { E(run.x), E(run.y) }; p.Center = V(Meet(run.x, b)); p.Branch = E(b); } else if (ks.Count == 1) { p.Kind = "CAP"; p.Ends = ks.Select(E).ToList(); } else { p.Kind = "MISC-COMPONENT"; p.Ends = ks.Take(2).Select(E).ToList(); }
            }
            else if (Mep.Accessory(e) && ks.Count >= 2) { p.Kind = "VALVE"; p.Ends = ks.Take(2).Select(E).ToList(); p.Center = V((ks[0].Origin + ks[1].Origin) / 2); } else { skip++; continue; } parts.Add(p);
        }
        if (parts.Count == 0) throw new KitException("没有能导出的水管。"); string name = Mep.SystemName(es.First(e => e is Pipe) ?? es[0]); if (name == "") name = "LINE-1"; string? path = c.SaveFile("PCF 文件|*.pcf", name + ".pcf"); if (path is null) return; File.WriteAllText(path, IsoMath.Pcf(name, parts), new System.Text.UTF8Encoding(false)); c.Say($"导出了 {parts.Count} 个部件（{string.Join("、", parts.GroupBy(p => p.Kind).Select(g => $"{g.Key} {g.Count()}"))}）。" + (skip > 0 ? $"\n设备、软管等 {skip} 个没有写进去。" : "") + "\n公称直径取自接口半径，族没按公称直径建的要核对。\n" + path);
    }
    /// <summary>两个接口轴线的交点（管件中心）。</summary>
    private static XYZ Meet(Connector a, Connector b) { XYZ p = a.Origin, u = a.CoordinateSystem.BasisZ, q = b.Origin, v = b.CoordinateSystem.BasisZ, n = u.CrossProduct(v); double l = n.DotProduct(n); return l < 1e-9 ? (p + q) / 2 : p + u * ((q - p).CrossProduct(v).DotProduct(n) / l); }
}
