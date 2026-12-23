using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.DB.Plumbing;
using KaifaTools.DuctRoute;
using KaifaTools.Kit;
using KaifaTools.MepOptimize;

namespace KaifaTools.Commands;

/// <summary>管综自动优化：选一片管线，按让位规则自动算翻弯，三维预览、勾选后写回模型。</summary>
public class MepOptimizeCommand : KitCommand
{
    protected override string Title => "管综自动优化"; private const int Max = 1500;
    private static readonly BuiltInCategory[] Struct = { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralFoundation, BuiltInCategory.OST_Floors };
    private static readonly BuiltInCategory[] Parts = { BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_ConduitFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_DuctTerminal, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_ElectricalEquipment, BuiltInCategory.OST_LightingFixtures, BuiltInCategory.OST_Sprinklers };
    private static readonly BuiltInCategory[] Curves = { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit, BuiltInCategory.OST_FlexPipeCurves, BuiltInCategory.OST_FlexDuctCurves };
    private static bool Flat(Element e) => Mep.Straight(e) && Math.Abs(Mep.Ln(e).Direction.Z) < 0.15;
    private static P2 P(XYZ p) => new P2(p.X * K.Mm, p.Y * K.Mm);

    internal override void Run(Ctx c)
    {
        var sel = c.SelectedOrPick(Flat, "要调整的横管（水管、风管、桥架、线管）").Cast<MEPCurve>().ToList(); if (sel.Count > Max) throw new KitException($"一次最多 {Max} 根，现在选了 {sel.Count} 根，请分区做。");
        var (runs, stats) = Read(c, sel); Solver? sv = null; Plan? plan = null; string last = "";
        // 预览和最后写入用同一次计算的结果
        void Calc(Ask a) { string key = OptAsk.Key(a); if (key == last && plan != null) return; var s = new Solver(runs, stats, OptAsk.Get(a)); plan = s.Go(); sv = s; last = key; }
        var ask = OptAsk.Make(Title, $"选了 {sel.Count} 根横管，附近还有 {runs.Count - sel.Count} 根没选中的管线、{stats.Count} 个梁柱板和管件设备当障碍（含链接）。只上下翻弯，不改平面位置。").Preview(a => { Calc(a); return OptPreview.Make(sv!, plan!, a.I("view") == 1); });
        ask.OkText = "看清单"; if (!ask.Show()) return; Calc(ask); Finish(c, sv!, plan!);
    }

    private void Finish(Ctx c, Solver sv, Plan p)
    {
        var rs = sv.Runs; var idx = new List<int>(); var rows = new List<object[]>(); if (p.GapBefore == 0) { c.Say("选中的管线之间、和周围构件之间净距都够，不用调整。"); return; }
        var left = sv.Clashes(p.Hops, true); string Other((int R, int S, bool Stat) x, int me) => x.Stat ? sv.Stats[x.S].Name : rs[x.R == me ? x.S : x.R].Name;
        for (int i = 0; i < rs.Count; i++)
        {
            if (rs[i].Locked) continue; var r = rs[i]; var now = left.Where(x => x.R == i || !x.Stat && x.S == i).Select(x => Other(x, i)).Distinct().ToList(); if (p.Hops[i].Count == 0 && now.Count == 0) continue;
            string act = p.Hops[i].Count == 0 ? "不动" : string.Join("；", p.Hops[i].Select(h => $"{(h.D > 0 ? "抬高" : "压低")} {Math.Abs(h.D):0}，平段 {(h.X1 - h.X0) / 1000:0.0} m")), res = now.Count == 0 ? "已避开" : "还碰着 " + string.Join("、", now.Take(3)) + (now.Count > 3 ? $" 等 {now.Count} 个" : "") + (p.Fail[i].Length > 0 ? "。" + p.Fail[i] : r.Fixed ? "。" + r.Why : "");
            idx.Add(i); rows.Add(new object[] { r.Name, Opt.Kinds[r.Kind], r.Size, act, string.Join("、", p.Hops[i].SelectMany(h => h.Who).Distinct().Take(4)), res });
        }
        if (p.Hops.All(h => h.Count == 0)) { Sheet.View(Title, $"{p.GapBefore} 处净距不够，但按现在的参数一处也翻不开，原因见最后一列。双击可以在模型里选中。", new[] { "管线", "专业", "尺寸", "动作", "避开谁", "结果" }, rows, k => c.Select(new[] { EidCompat.MakeEid(rs[idx[k]].Id) })); return; }
        var pick = Sheet.Pick(Title, $"真碰上的 {p.HardBefore} 处，调整后剩 {p.HardAfter} 处；净距不够的 {p.GapBefore} 处，调整后剩 {p.GapAfter} 处。加 {p.Bends} 个弯头。勾选要做的；去掉几根后，和它们相关的可能又碰上。", new[] { "管线", "专业", "尺寸", "动作", "避开谁", "结果" }, rows, "开始调整", k => p.Hops[idx[k]].Count > 0);
        if (pick is null) return; var todo = pick.Select(k => idx[k]).Where(i => p.Hops[i].Count > 0).ToList(); if (todo.Count == 0) { c.Say("勾选的管线都没有要翻弯的。"); return; }

        var d = c.Doc; var fail = new List<string>(); var made = new List<ElementId>(); var st = rs.Select(_ => new List<Hop>()).ToArray(); int ok = 0, bends = 0; string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss"); c.Select(Array.Empty<ElementId>());
        using (new Writer.DialogGuard(c.App)) using (var tg = new TransactionGroup(d, Title))
        {
            tg.Start();
            foreach (int i in todo)
            {
                var m = (MEPCurve)d.GetElement(EidCompat.MakeEid(rs[i].Id)); var l = Mep.Ln(m); XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); double len = rs[i].L; var u = (b - a).Flat() * (1 / len);
                var pts = Solver.Points(rs[i], p.Hops[i]).Select(q => (a + u * q.X).At(K.Ft(q.Z))).ToList(); pts[0] = a; pts[pts.Count - 1] = b; for (int k = pts.Count - 2; k > 0; k--) if (pts[k].DistanceTo(pts[k - 1]) < K.Ft(1)) pts.RemoveAt(k);
                var (good, msg, ids) = Jogger.ApplyRoute(d, m, pts, stamp, i); if (good) { ok++; bends += pts.Count - 2; made.Add(m.Id); made.AddRange(ids); st[i] = p.Hops[i]; } else fail.Add($"{rs[i].Name}：{msg}");
            }
            if (ok > 0) { tg.Assimilate(); c.Changed = true; } else tg.RollBack();
        }
        c.Select(made.Where(x => d.GetElement(x) != null)); var (h1, g1) = sv.Count(st);
        c.Done($"翻弯 {ok} 根，加了 {bends} 个弯头，已选中。\n按写进模型的结果重新核对：真碰上的 {p.HardBefore} → {h1} 处，净距不够的 {p.GapBefore} → {g1} 处。\n也可以用「管线还原」把这一批接回直管。", fail);
    }

    // ───── 读模型 ─────
    private static (List<Run>, List<Stat>) Read(Ctx c, List<MEPCurve> sel)
    {
        var d = c.Doc; var runs = new List<Run>(); var stats = new List<Stat>(); var ri = new Dictionary<ElementId, int>(); var si = new Dictionary<ElementId, List<int>>(); var levels = c.Levels();
        var bb = sel.Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToList(); double m = K.Ft(1000), mz = K.Ft(3000); XYZ lo = new XYZ(bb.Min(b => b.Min.X) - m, bb.Min(b => b.Min.Y) - m, bb.Min(b => b.Min.Z) - mz), hi = new XYZ(bb.Max(b => b.Max.X) + m, bb.Max(b => b.Max.Y) + m, bb.Max(b => b.Max.Z) + mz);
        void AddRun(MEPCurve e, bool locked)
        {
            var l = Mep.Ln(e); XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1), v = (b - a).Flat(); double len = v.GetLength(); if (len < K.Ft(10)) return; var (w, h, rd) = Mep.Size(e); double z = Math.Min(a.Z, b.Z); string sys = Mep.SystemType(e);
            var r = new Run { Id = e.Id.V(), Cat = e is Pipe ? 0 : e is Duct ? 1 : e is CableTray ? 2 : 3, Sys = sys + " " + Mep.SystemName(e) + " " + (e.get_Parameter(BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM)?.AsString() ?? ""), A = P(a), U = new P2(v.X / len, v.Y / len), L = len * K.Mm, Z0 = a.Z * K.Mm, Z1 = b.Z * K.Mm, W = w * K.Mm, H = h * K.Mm, Round = rd, Ins = e.Num(BuiltInParameter.RBS_REFERENCE_INSULATION_THICKNESS) * K.Mm, Locked = locked, Level = (levels.LastOrDefault(x => x.ProjectElevation <= z + 0.01)?.ProjectElevation ?? z - 100) * K.Mm };
            r.Size = Mep.SizeText(e); if (r.Size.Length == 0) r.Size = rd ? $"DN{r.W:0}" : $"{r.W:0}x{r.H:0}"; r.Name = $"{(sys.Length > 0 ? sys : e.Category?.Name)} {r.Size}（{r.Id}）";
            foreach (var k in Mep.Cons(e)) { double x = (k.Origin - a).DotProduct(v.Normalize()) * K.Mm; if (k.IsConnected && x > 10 && x < r.L - 10) r.Keep.Add(x); }
            ri[e.Id] = runs.Count; runs.Add(r);
        }
        foreach (var e in sel) AddRun(e, false); if (runs.Count == 0) throw new KitException("选中的管线太短，没有能调整的。");
        var pick = new HashSet<ElementId>(sel.Select(e => e.Id));
        void Scan(Document doc, Transform t, bool host)
        {
            // 链接里的范围要换到链接自己的坐标
            var inv = t.Inverse; var cs = new[] { lo.X, hi.X }.SelectMany(x => new[] { lo.Y, hi.Y }.SelectMany(y => new[] { lo.Z, hi.Z }.Select(z => inv.OfPoint(new XYZ(x, y, z))))).ToList(); var o = new Outline(new XYZ(cs.Min(q => q.X), cs.Min(q => q.Y), cs.Min(q => q.Z)), new XYZ(cs.Max(q => q.X), cs.Max(q => q.Y), cs.Max(q => q.Z)));
            foreach (var e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Struct.Concat(Parts).Concat(Curves).ToList())).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(o)))
            {
                if (host && pick.Contains(e.Id)) continue; if (host && Flat(e)) { AddRun((MEPCurve)e, true); continue; }
                int n = stats.Count; Solids(e, t, stats); if (host) si[e.Id] = Enumerable.Range(n, stats.Count - n).ToList();
            }
        }
        Scan(d, Transform.Identity, true); foreach (var (doc, t, _) in c.Links()) Scan(doc, t, false);
        // 顺着管件找到直接相连的管段，这些挨在一起不算碰撞
        foreach (var e in sel)
        {
            if (!ri.TryGetValue(e.Id, out int i)) continue;
            foreach (var x in Mep.Net(new[] { (Element)e }, x => Mep.IsCurve(x) || !Mep.Fitting(x) && !Mep.Accessory(x))) { if (x.Id == e.Id) continue; if (ri.TryGetValue(x.Id, out int k)) { runs[i].Near.Add(k); runs[k].Near.Add(i); } if (si.TryGetValue(x.Id, out var l)) runs[i].NearStat.UnionWith(l); }
        }
        return (runs, stats);
    }

    private static void Solids(Element e, Transform t, List<Stat> to)
    {
        bool slab = e.Is(BuiltInCategory.OST_Floors), str = e.Is(Struct); string name = $"{e.Category?.Name}（{e.Id.V()}）";
        foreach (var s in K.Solids(e, t, ViewDetailLevel.Coarse))
        {
            var pts = s.Edges.Cast<Edge>().SelectMany(x => x.Tessellate()).ToList(); if (pts.Count < 3) continue; double z0 = pts.Min(p => p.Z) * K.Mm, z1 = pts.Max(p => p.Z) * K.Mm;
            if (slab)      // 楼板按底面三角形算，洞口、L 形和坡度才对
            {
                var tri = new List<Stat>();
                foreach (Face f in s.Faces)
                {
                    if (f is PlanarFace pf && pf.FaceNormal.Z > -0.3) continue; var mesh = f.Triangulate(0.3); if (mesh == null || f is not PlanarFace && f.ComputeNormal(new UV(0.5, 0.5)).Z > -0.3) continue;
                    for (int i = 0; i < mesh.NumTriangles; i++) { var q = mesh.get_Triangle(i); var v = new[] { q.get_Vertex(0), q.get_Vertex(1), q.get_Vertex(2) }; tri.Add(new Stat { Id = e.Id.V(), Name = name, Hull = v.Select(P).ToArray(), Z0 = v.Min(p => p.Z) * K.Mm, Z1 = z1, Structure = true, Slab = true }); }
                }
                if (tri.Count is > 0 and <= 400) { to.AddRange(tri); continue; }
            }
            var hull = Geo.Hull(pts.Select(P)); if (hull.Count >= 3) to.Add(new Stat { Id = e.Id.V(), Name = name, Hull = hull.ToArray(), Z0 = z0, Z1 = z1, Structure = str, Slab = slab });
        }
    }
}
