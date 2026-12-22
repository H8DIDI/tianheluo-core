using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.TopoFit;

namespace KaifaTools.Commands;

/// <summary>构件、楼板、线贴到地形上；按场地轮廓平整出新地形并算挖填方。</summary>
public class TopoFitCommand : KitCommand
{
    protected override string Title => "地形贴合";
    private const double M3 = 0.028316846592;

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "链接进来的地形也能识别。项目里没有地形时，可以点一块楼板或屋面当地面用。",
            "构件落到地面上（树、灯、井、车位等）", "楼板、道路面跟着地形起伏", "线投影到地形上", "按场地轮廓平整地形，算挖填方");
        if (m < 0) return;
        switch (m)
        {
            case 0: Drop(c); break;
            case 1: Drape(c); break;
            case 2: Lines(c); break;
            default: Grade(c); break;
        }
    }

    private static Tin Surface(Ctx c)
    {
        var t = Ground.All(c);
        if (t.Count == 0) t = Ground.Top(c.PickOne(e => e is Floor or RoofBase, "没有找到地形，点一块楼板或屋面当地面"));
        if (t.Count == 0) throw new KitException("没有读到地面的三角面。");
        return new Tin(t);
    }

    private void Drop(Ctx c)
    {
        bool Ok(Element e) => e is FamilyInstance { Location: LocationPoint } && !e.Is(BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Doors, BuiltInCategory.OST_Windows);
        var es = c.SelectedOrPick(Ok, "要落到地面上的构件"); var tin = Surface(c);
        var a = new Ask(Title, $"{es.Count} 个构件。按插入点找正下方（或正上方）的地面。", "topo-fit0").Num("off", "比地面高 mm（埋下去填负数）", 0);
        if (!a.Show()) return;
        double off = K.Ft(a.N("off")); var plan = new List<(Element E, double Dz)>(); int miss = 0;
        foreach (var e in es) { var p = ((LocationPoint)e.Location).Point; if (tin.Z(new P2(p.X, p.Y)) is { } z) plan.Add((e, z + off - p.Z)); else miss++; }
        if (plan.Count == 0) throw new KitException("这些构件都不在地形范围里。");
        var pick = Sheet.Pick(Title, "勾选的会上下移动，平面位置不变。", new[] { "构件", "上下移动 mm" }, plan.Select(p => new object[] { K.Label(p.E), Math.Round(p.Dz * K.Mm) }).ToList(), "移动");
        if (pick is null) return;
        (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () =>
        {
            r = c.Each(pick.Select(i => plan[i]), p => K.Label(p.E), p =>
            {
                if (Math.Abs(p.Dz) < 1e-6) return;
                double z0 = ((LocationPoint)p.E.Location).Point.Z;
                ElementTransformUtils.MoveElement(c.Doc, p.E.Id, new XYZ(0, 0, p.Dz)); c.Doc.Regenerate();
                if (Math.Abs(((LocationPoint)p.E.Location).Point.Z - z0 - p.Dz) > K.Ft(1)) throw new KitException("附着在别的构件上，动不了");
            });
        });
        c.Done($"移动了 {r.Ok} 个。" + (miss > 0 ? $"\n{miss} 个不在地形范围里，没有动。" : ""), r.Fail);
    }

    private void Drape(Ctx c)
    {
        var es = c.SelectedOrPick(e => e is Floor, "要贴地形的楼板或道路面"); var tin = Surface(c);
        var a = new Ask(Title, $"{es.Count} 块。会加很多「修改子图元」的点，点越密越贴合，但也越慢。", "topo-fit1").Num("off", "板面比地面高 mm", 0).Num("cell", "取点间距 mm", 3000, 200);
        if (!a.Show()) return;
        double off = K.Ft(a.N("off")), cell = K.Ft(a.N("cell")); int pts = 0, outside = 0;
        (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(es, K.Label, e =>
        {
            var s = new Slab(e); s.Reset(); c.Doc.Regenerate();
            var top = K.Solids(e).SelectMany(x => x.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.FaceNormal.Z > 0.999).OrderByDescending(f => f.Area).FirstOrDefault() ?? throw new KitException("这块板带坡度，请先把坡度去掉");
            double z = top.Origin.Z; var loops = top.GetEdgesAsCurveLoops().Select(l => Geo.Clean(K.Points(l).Select(p => new P2(p.X, p.Y)).ToList(), K.Ft(1))).ToList();
            var want = new List<P2>();
            foreach (var l in loops) want.AddRange(GradeMath.Dense(l, cell));
            double x0 = loops[0].Min(p => p.X), x1 = loops[0].Max(p => p.X), y0 = loops[0].Min(p => p.Y), y1 = loops[0].Max(p => p.Y);
            foreach (var l in loops) { x0 = Math.Min(x0, l.Min(p => p.X)); x1 = Math.Max(x1, l.Max(p => p.X)); y0 = Math.Min(y0, l.Min(p => p.Y)); y1 = Math.Max(y1, l.Max(p => p.Y)); }
            if ((x1 - x0) * (y1 - y0) / (cell * cell) > 6000) throw new KitException("点太多，请把取点间距调大");
            for (double x = x0 + cell / 2; x < x1; x += cell)
                for (double y = y0 + cell / 2; y < y1; y += cell)
                { var p = new P2(x, y); if (Geo.Inside(p, loops) && loops.All(l => Geo.Dist(p, l) > cell / 4)) want.Add(p); }
            if (want.Count > 3000) throw new KitException($"要加 {want.Count} 个点，太多了，请把取点间距调大");
            if (!want.Any(p => tin.Z(p).HasValue)) throw new KitException("不在地形范围里");
            foreach (var p in want) if (tin.Z(p).HasValue) s.Add(new XYZ(p.X, p.Y, z));
            c.Doc.Regenerate();
            foreach (var v in s.Vertices()) { var q = v.Position; if (tin.Z(new P2(q.X, q.Y)) is { } g) { s.Set(v, g + off - z); pts++; } else outside++; }
        }));
        c.Done($"贴好了 {r.Ok} 块，共 {pts} 个点。" + (outside > 0 ? $"\n有 {outside} 个角点在地形范围外，还留在原来的高度，请看一眼。" : "") + "\n要恢复成平的：选中板，点「重设形状」。", r.Fail);
    }

    private void Lines(Ctx c)
    {
        var es = c.SelectedOrPick(e => e is CurveElement, "要投影的模型线或详图线"); var tin = Surface(c);
        var a = new Ask(Title, $"{es.Count} 条线。原来的线不动，另外生成贴着地形的模型线。", "topo-fit2").Num("off", "比地面高 mm", 20).Num("cell", "取点间距 mm", 1000, 50);
        if (!a.Show()) return;
        double off = K.Ft(a.N("off")), cell = K.Ft(a.N("cell")), tol = c.Doc.Application.ShortCurveTolerance * 1.05; var ids = new List<ElementId>(); double len = 0; int cutOff = 0;
        (int Ok, List<string> Fail) r = (0, new List<string>());
        c.Tx(Title, () => r = c.Each(es, K.Label, e =>
        {
            var pts = K.CurveOf(e)!.Tessellate();
            for (int i = 1; i < pts.Count; i++)
            {
                P2 p = new P2(pts[i - 1].X, pts[i - 1].Y), q = new P2(pts[i].X, pts[i].Y); double l = (q - p).Len; if (l < tol) continue;
                var u = (q - p).Unit(); int n = Math.Max(1, (int)Math.Ceiling(l / cell));
                var plane = SketchPlane.Create(c.Doc, Plane.CreateByNormalAndOrigin(new XYZ(-u.Y, u.X, 0), new XYZ(p.X, p.Y, 0)));      // 一段直线在同一个竖直面里
                XYZ? last = null;
                for (int k = 0; k <= n; k++)
                {
                    var w = p + u * (l * k / n);
                    if (tin.Z(w) is not { } g) { last = null; cutOff++; continue; }
                    var x = new XYZ(w.X, w.Y, g + off);
                    if (last != null && last.DistanceTo(x) > tol) { ids.Add(c.Doc.Create.NewModelCurve(Line.CreateBound(last, x), plane).Id); len += last.DistanceTo(x); last = x; }
                    else last ??= x;
                }
            }
        }));
        if (ids.Count == 0) throw new KitException("这些线都不在地形范围里。");
        c.Select(ids);
        c.Done($"生成了 {ids.Count} 段模型线，沿地面总长 {len * K.Mm / 1000:0.0} m（已选中）。" + (cutOff > 0 ? "\n超出地形范围的部分没有生成。" : ""), r.Fail);
    }

    private void Grade(Ctx c)
    {
        var topo = c.Selected(Ground.IsTopo).FirstOrDefault() ?? c.PickOne(Ground.IsTopo, "点要平整的地形（要在本项目里，不能在链接里）");
        var es = c.PickMany(e => e is Floor || e is CurveElement, "选场地轮廓：楼板，或者首尾相接的闭合线，然后点「完成」"); var tin = new Tin(Ground.Top(topo));
        var a = new Ask(Title, "会生成一块新地形，原来的地形保留，方便比较。楼板按板底标高平整。", "topo-fit3").Num("z", "闭合线的设计标高 m（楼板不用填）", 0).Num("sub", "楼板底再往下 mm（垫层、路基）", 0, 0).Num("cut", "挖方放坡 1:", 1, 0.05, 20).Num("fill", "填方放坡 1:", 1.5, 0.05, 20, "坡度按地勘报告定，这里只负责按数值建模。").Num("step", "边线取点间距 mm", 2000, 200).Bool("hide", "在当前视图里隐藏原地形", true);
        if (!a.Show()) return;
        var pads = new List<Pad>(); var bad = new List<string>();
        foreach (var f in es.OfType<Floor>())
        {
            var bot = K.Solids(f).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(x => x.FaceNormal.Z < -0.99).OrderByDescending(x => x.Area).FirstOrDefault();
            if (bot is null) { bad.Add(K.Label(f) + "：板底不是平的"); continue; }
            var outer = bot.GetEdgesAsCurveLoops().Select(l => Geo.Clean(K.Points(l).Select(p => new P2(p.X, p.Y)).ToList(), K.Ft(1))).OrderByDescending(l => Math.Abs(Geo.Area(l))).First();
            pads.Add(new Pad { Loop = outer, Z = bot.Origin.Z - K.Ft(a.N("sub")) });
        }
        foreach (var ch in K.Chains(es.OfType<CurveElement>().Select(e => e.GeometryCurve)))
        {
            var p = K.Points(ch); if (p.Count < 4 || p[0].DistanceTo(p[p.Count - 1]) > K.Ft(5)) { bad.Add("有一圈线没有闭合"); continue; }
            pads.Add(new Pad { Loop = Geo.Clean(p.Take(p.Count - 1).Select(q => new P2(q.X, q.Y)).ToList(), K.Ft(1)), Z = a.N("z") * 1000 / K.Mm });
        }
        if (pads.Count == 0) throw new KitException("没有能用的场地轮廓。\n" + string.Join("\n", bad.Take(5)));
        if (!pads.Any(p => p.Loop.Any(q => tin.Z(q).HasValue))) throw new KitException("场地轮廓都不在这块地形上。");

        var old = tin.Tris.SelectMany(t => new[] { (t.A, t.Za), (t.B, t.Zb), (t.C, t.Zc) }).GroupBy(t => ((long)Math.Round(t.Item1.X * 100), (long)Math.Round(t.Item1.Y * 100))).Select(g => (P: g.First().Item1, Z: g.Max(t => t.Item2))).ToList();
        var pts = GradeMath.Points(old, tin.Z, pads, a.N("cut"), a.N("fill"), K.Ft(a.N("step")));
        var now = new Tin(Tin.Delaunay(pts.Select(p => p.P).ToList()).Select(t => new Tri(pts[t.A].P, pts[t.A].Z, pts[t.B].P, pts[t.B].Z, pts[t.C].P, pts[t.C].Z)));
        P2 lo = new P2(old.Min(p => p.P.X), old.Min(p => p.P.Y)), hi = new P2(old.Max(p => p.P.X), old.Max(p => p.P.Y)); double cell = Math.Max(K.Ft(200), Math.Sqrt((hi.X - lo.X) * (hi.Y - lo.Y) / 400000));
        var (dig, fill) = GradeMath.Volume(tin.Z, now.Z, lo, hi, cell);
        Element? made = null;
        c.Tx(Title, () =>
        {
            made = Ground.Create(c.Doc, pts.Select(p => new XYZ(p.P.X, p.P.Y, p.Z)).ToList(), c.Doc.GetElement(topo.LevelId) as Level ?? c.Levels().FirstOrDefault() ?? throw new KitException("项目里没有标高。"));
            made.Mark("平整后的地形");
            if (a.B("hide") && topo.CanBeHidden(c.View)) c.View.HideElements(new[] { topo.Id });
        });
        c.Select(new[] { made!.Id });
        c.Done($"生成了平整后的地形（已选中），{pads.Count} 块场地。\n挖方约 {dig * M3:0} m³，填方约 {fill * M3:0} m³，差 {(dig - fill) * M3:0} m³。\n数值按网格估算，没有计松散系数。原地形边界有凹角时，新地形的边会拉直。", bad);
    }
}
