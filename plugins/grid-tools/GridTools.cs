using Autodesk.Revit.DB;
using KaifaTools.GridTools;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>轴网标高工具：建矩形、放射轴网，墙线生轴，重排轴号，附加轴，批量楼层，改标高构件不动，轴网竖向范围。</summary>
public class GridToolsCommand : KitCommand
{
    protected override string Title => "轴网标高工具";
    private Ctx _c = null!; private Document _d = null!;

    internal override void Run(Ctx c)
    {
        _c = c; _d = c.Doc;
        switch (Menu.Show(Title, "选要做的动作。", "建矩形轴网（填跨度）", "建放射加环形轴网", "用选中的墙、线生成轴网", "重排选中轴网的编号", "选中轴网改成附加轴号（1/2、1/B）", "批量建楼层标高（可带平面视图）", "改标高高度，构件留在原位", "轴网竖向范围统一到指定标高"))
        {
            case 0: Rect(); break;
            case 1: Radial(); break;
            case 2: FromLines(); break;
            case 3: Renumber(); break;
            case 4: Minor(); break;
            case 5: Floors(); break;
            case 6: MoveLevel(); break;
            case 7: Vertical(); break;
        }
    }

    private HashSet<string> Names() => new HashSet<string>(_c.All<Grid>().Select(g => g.Name), StringComparer.OrdinalIgnoreCase);
    private void NoClash(IEnumerable<string> want, IEnumerable<string>? except = null)
    {
        var used = Names(); if (except != null) used.ExceptWith(except);
        var bad = want.Where(used.Contains).ToList();
        if (bad.Count > 0) throw new KitException("这些轴号已经有了，请换起始编号：" + string.Join("、", bad.Take(10)));
    }

    private void Rect()
    {
        var a = new Ask(Title, "跨度写法：3*8000, 6000 表示三跨 8000 再一跨 6000。填完后在平面里点左下角交点。", "grid-tools-rect")
            .Text("x", "左右方向跨度（数字轴）", "5*8000", true).Text("y", "上下方向跨度（字母轴）", "3*8000", true).Text("nx", "数字轴起始编号", "1", true).Text("ny", "字母轴起始编号", "A", true)
            .Num("ext", "两头伸出 mm", 3000, 0).Num("ang", "整体旋转角度（逆时针，度）", 0);
        if (_c.View is not ViewPlan) throw new KitException("请先打开一个楼层平面。");
        if (!a.Show()) return;
        var sx = Acc(GridMath.Spans(a.S("x"))); var sy = Acc(GridMath.Spans(a.S("y"))); var nx = GridMath.Names(a.S("nx"), sx.Count); var ny = GridMath.Names(a.S("ny"), sy.Count);
        NoClash(nx.Concat(ny)); if (nx.Intersect(ny).Any()) throw new KitException("两个方向的编号重复了。");
        XYZ o = _c.PickPoint("点一下左下角的轴线交点").At(0); double e = a.N("ext"); var tr = Transform.CreateRotationAtPoint(XYZ.BasisZ, a.N("ang") * Math.PI / 180, o);
        XYZ P(double x, double y) => tr.OfPoint(o + new XYZ(K.Ft(x), K.Ft(y), 0));
        _c.Tx(Title, () =>
        {
            for (int i = 0; i < sx.Count; i++) Grid.Create(_d, Line.CreateBound(P(sx[i], -e), P(sx[i], sy.Last() + e))).Name = nx[i];
            for (int i = 0; i < sy.Count; i++) Grid.Create(_d, Line.CreateBound(P(-e, sy[i]), P(sx.Last() + e, sy[i]))).Name = ny[i];
        });
        _c.Done($"建了 {sx.Count + sy.Count} 根轴线。");
    }
    private static List<double> Acc(List<double> s) { var r = new List<double> { 0 }; foreach (double v in s) { if (v <= 0) throw new KitException("跨度要大于 0。"); r.Add(r.Last() + v); } return r; }

    private void Radial()
    {
        var a = new Ask(Title, "放射轴从圆心往外，环形轴是同心圆弧。填完后在平面里点圆心。", "grid-tools-radial").Text("ang", "放射轴夹角（度）", "6*15", true).Num("a0", "第一根放射轴的角度（正右为 0，逆时针）", 0)
            .Text("r", "环形轴半径（第一个是内圈半径，后面是间距）", "20000, 2*8000", true).Text("nx", "放射轴起始编号", "1", true).Text("ny", "环形轴起始编号", "A", true).Num("ext", "伸出 mm", 3000, 1);
        if (_c.View is not ViewPlan) throw new KitException("请先打开一个楼层平面。");
        if (!a.Show()) return;
        var an = Acc(GridMath.Spans(a.S("ang"))); var rs = Acc(GridMath.Spans(a.S("r"))).Skip(1).ToList(); if (an.Last() > 350) throw new KitException("放射轴总角度不要超过 350 度，整圈环形轴 Revit 建不了。");
        var nx = GridMath.Names(a.S("nx"), an.Count); var ny = GridMath.Names(a.S("ny"), rs.Count); NoClash(nx.Concat(ny)); if (nx.Intersect(ny).Any()) throw new KitException("两组编号重复了。");
        double e = K.Ft(a.N("ext")), a0 = a.N("a0") * Math.PI / 180; XYZ o = _c.PickPoint("点一下圆心").At(0); XYZ D(double t) => new XYZ(Math.Cos(t), Math.Sin(t), 0);
        _c.Tx(Title, () =>
        {
            double r0 = Math.Max(K.Ft(rs[0]) - e, K.Ft(100)), r1 = K.Ft(rs.Last()) + e;
            for (int i = 0; i < an.Count; i++) { double t = a0 + an[i] * Math.PI / 180; Grid.Create(_d, Line.CreateBound(o + D(t) * r0, o + D(t) * r1)).Name = nx[i]; }
            for (int i = 0; i < rs.Count; i++) { double r = K.Ft(rs[i]), x = e / r; double t0 = a0 - x, t1 = a0 + an.Last() * Math.PI / 180 + x; if (t1 - t0 > 6.2) { t0 = a0; t1 = a0 + an.Last() * Math.PI / 180; } Grid.Create(_d, Arc.Create(o + D(t0) * r, o + D(t1) * r, o + D((t0 + t1) / 2) * r)).Name = ny[i]; }
        });
        _c.Done($"建了 {an.Count + rs.Count} 根轴线。");
    }

    private void FromLines()
    {
        var es = _c.SelectedOrPick(e => (e is Wall or CurveElement) && K.CurveOf(e) is Line or Arc && K.CurveOf(e)!.IsBound, "墙、模型线或详图线");
        var a = new Ask(Title, $"在 {es.Count} 个构件的中心线上建轴线。已经有轴线的位置跳过，同一条直线上的只建一根。", "grid-tools-from").Num("ext", "两头伸出 mm（直线）", 1500, 0).Text("nx", "竖向轴起始编号（从左到右）", "1", true).Text("ny", "横向轴起始编号（从下到上）", "A", true);
        if (!a.Show()) return;
        double e = K.Ft(a.N("ext")); var exist = _c.All<Grid>().Select(g => g.Curve).OfType<Line>().Select(l => (P: P(l.GetEndPoint(0)), U: P(l.Direction))).ToList(); var lines = new List<(P2 A, P2 B)>(); var arcs = new List<Arc>();
        static P2 P(XYZ p) => new P2(p.X, p.Y);
        foreach (var c in es.Select(x => K.CurveOf(x)!))
        {
            if (c is Arc ar) { XYZ m = ar.Evaluate(0.5, true); arcs.Add(Arc.Create(ar.GetEndPoint(0).At(0), ar.GetEndPoint(1).At(0), m.At(0))); continue; }
            P2 p = P(c.GetEndPoint(0)), q = P(c.GetEndPoint(1)); if ((q - p).Len < K.Ft(50)) continue; P2 u = (q - p).Unit();
            bool Same(P2 o, P2 d) => Math.Abs(d.Cross(u)) < 1e-3 && Math.Abs(u.Cross(o - p)) < K.Ft(5);
            if (exist.Any(x => Same(x.P, x.U))) continue;
            int i = lines.FindIndex(x => Same(x.A, (x.B - x.A).Unit()));
            if (i < 0) { lines.Add((p, q)); continue; }
            var l = lines[i]; P2 v = (l.B - l.A).Unit(); var ts = new[] { 0, (l.B - l.A).Len, (p - l.A).Dot(v), (q - l.A).Dot(v) }; lines[i] = (l.A + v * ts.Min(), l.A + v * ts.Max());
        }
        bool Vert((P2 A, P2 B) l) => Math.Abs((l.B - l.A).Y) >= Math.Abs((l.B - l.A).X);
        var vs = lines.Where(Vert).OrderBy(l => l.A.X + l.B.X).ToList(); var hs = lines.Where(l => !Vert(l)).OrderBy(l => l.A.Y + l.B.Y).ToList();
        if (vs.Count + hs.Count + arcs.Count == 0) { _c.Say("这些位置已经都有轴线了。"); return; }
        var nx = GridMath.Names(a.S("nx"), vs.Count); var ny = GridMath.Names(a.S("ny"), hs.Count + arcs.Count); NoClash(nx.Concat(ny)); if (nx.Intersect(ny).Any()) throw new KitException("两个方向的编号重复了。");
        _c.Tx(Title, () =>
        {
            void Make((P2 A, P2 B) l, string n, bool up)
            {
                P2 u = (l.B - l.A).Unit(), p = l.A - u * e, q = l.B + u * e; if (up ? q.Y < p.Y : q.X < p.X) (p, q) = (q, p);
                Grid.Create(_d, Line.CreateBound(new XYZ(p.X, p.Y, 0), new XYZ(q.X, q.Y, 0))).Name = n;
            }
            for (int i = 0; i < vs.Count; i++) Make(vs[i], nx[i], true);
            for (int i = 0; i < hs.Count; i++) Make(hs[i], ny[i], false);
            for (int i = 0; i < arcs.Count; i++) Grid.Create(_d, arcs[i]).Name = ny[hs.Count + i];
        });
        _c.Done($"建了 {vs.Count + hs.Count + arcs.Count} 根轴线。");
    }

    private void Renumber()
    {
        var gs = _c.SelectedOrPick(e => e is Grid, "同一方向的轴网").Cast<Grid>().ToList();
        var a = new Ask(Title, $"给选中的 {gs.Count} 根轴线重新编号。字母自动跳过 I、O、Z。附加轴号（带斜杠的）不动。", "grid-tools-num").Text("first", "起始编号", "1", true).Choice("dir", "顺序", new[] { "自动：竖轴从左到右，横轴从下到上", "反过来" }).Bool("skip", "跳过带斜杠的附加轴", true);
        if (!a.Show()) return;
        if (a.B("skip")) gs = gs.Where(g => !g.Name.Contains("/")).ToList(); if (gs.Count == 0) throw new KitException("没有要编号的轴线。");
        double Pos(Grid g)
        {
            if (g.Curve is Arc ar) return ar.Radius;
            XYZ m = (g.Curve.GetEndPoint(0) + g.Curve.GetEndPoint(1)) / 2, u = ((Line)gs.First(x => x.Curve is Line).Curve).Direction, n = Math.Abs(u.Y) >= Math.Abs(u.X) ? (u.Y > 0 ? new XYZ(u.Y, -u.X, 0) : new XYZ(-u.Y, u.X, 0)) : (u.X > 0 ? new XYZ(-u.Y, u.X, 0) : new XYZ(u.Y, -u.X, 0));
            return m.DotProduct(n);
        }
        var ord = gs.OrderBy(Pos).ToList(); if (a.I("dir") == 1) ord.Reverse();
        var names = GridMath.Names(a.S("first"), ord.Count); NoClash(names, ord.Select(g => g.Name));
        var keep = Sheet.Pick(Title, "请核对，不想改的取消勾选。", new[] { "原编号", "新编号" }, ord.Select((g, i) => new object[] { g.Name, names[i] }).ToList(), "改编号"); if (keep is null || keep.Count == 0) return;
        NoClash(keep.Select(i => names[i]), keep.Select(i => ord[i].Name));
        _c.Tx(Title, () => { foreach (int i in keep) ord[i].Name = "THL-" + ord[i].Id.V(); foreach (int i in keep) ord[i].Name = names[i]; });
        _c.Done($"改了 {keep.Count} 根轴线的编号。");
    }

    private void Minor()
    {
        var gs = _c.SelectedOrPick(e => e is Grid g && g.Curve is Line, "要改成附加轴的直线轴网").Cast<Grid>().ToList(); var sel = new HashSet<ElementId>(gs.Select(g => g.Id));
        var main = _c.All<Grid>().Where(g => !sel.Contains(g.Id) && g.Curve is Line && !g.Name.Contains("/")).ToList(); var plan = new List<(Grid G, string N)>(); var skip = new List<string>();
        var got = new List<(Grid G, Grid M, double D)>();
        foreach (var g in gs)
        {
            XYZ u = ((Line)g.Curve).Direction, p = g.Curve.GetEndPoint(0), n = Math.Abs(u.Y) >= Math.Abs(u.X) ? (u.Y > 0 ? new XYZ(u.Y, -u.X, 0) : new XYZ(-u.Y, u.X, 0)) : (u.X > 0 ? new XYZ(-u.Y, u.X, 0) : new XYZ(u.Y, -u.X, 0));      // 指向编号增大的方向
            var prev = main.Where(m => Math.Abs(((Line)m.Curve).Direction.DotProduct(n)) < 0.01).Select(m => (m, d: (p - m.Curve.GetEndPoint(0)).DotProduct(n))).Where(x => x.d > K.Ft(1)).OrderBy(x => x.d).FirstOrDefault();
            if (prev.m is null) skip.Add($"{g.Name}：前面没有平行的主轴"); else got.Add((g, prev.m, prev.d));
        }
        var used = Names(); used.ExceptWith(gs.Select(g => g.Name));
        foreach (var q in got.GroupBy(x => x.M.Id)) { int k = 1; foreach (var x in q.OrderBy(x => x.D)) { while (used.Contains($"{k}/{x.M.Name}")) k++; plan.Add((x.G, $"{k++}/{x.M.Name}")); } }
        if (plan.Count == 0) { _c.Done("没有可改的。", skip); return; }
        var keep = Sheet.Pick(Title, "附加轴号按「第几根/前一根主轴」编。", new[] { "原编号", "新编号" }, plan.Select(x => new object[] { x.G.Name, x.N }).ToList(), "改编号"); if (keep is null || keep.Count == 0) return;
        _c.Tx(Title, () => { foreach (int i in keep) plan[i].G.Name = "THL-" + plan[i].G.Id.V(); foreach (int i in keep) plan[i].G.Name = plan[i].N; });
        _c.Done($"改了 {keep.Count} 根。", skip);
    }

    private void Floors()
    {
        var lv = _c.Levels(); var a = new Ask(Title, "从起始标高往上（或往下）按层高依次建标高。名称里 {n} 是层号，会自动递增。", "grid-tools-floor").Choice("from", "从哪个标高开始", lv.Select(l => $"{l.Name}（{l.ProjectElevation * K.Mm:0}）").ToList(), lv.Count - 1)
            .Text("h", "层高（可写 20*3000, 4500；负数往下建）", "5*3000", true).Text("name", "名称", "{n}F", true).Num("n", "第一个层号", 2).Num("step", "层号每次加", 1).Bool("plan", "同时建楼层平面", true).Bool("ceil", "同时建天花板平面", false);
        if (!a.Show()) return;
        var hs = GridMath.Spans(a.S("h")); if (hs.Any(h => h == 0)) throw new KitException("层高不能是 0。"); if (!a.S("name").Contains("{n}") && hs.Count > 1) throw new KitException("名称里要写 {n}。");
        double z = lv[a.I("from")].ProjectElevation; var rows = new List<(string N, double Z)>(); int k = (int)a.N("n");
        foreach (double h in hs) { z += K.Ft(h); rows.Add((a.S("name").Replace("{n}", k.ToString()), z)); k += (int)a.N("step"); if (k == 0) k += Math.Sign(a.N("step")); }
        var names = new HashSet<string>(lv.Select(l => l.Name)); var dup = rows.Where(r => names.Contains(r.N)).Select(r => r.N).ToList(); if (dup.Count > 0) throw new KitException("标高名称已经有了：" + string.Join("、", dup.Take(8)));
        double baseE = lv[0].Elevation - lv[0].ProjectElevation;       // 标高显示值与内部值的差（基准设为测量点时不为 0）
        var keep = Sheet.Pick(Title, "请核对。", new[] { "名称", "标高 m" }, rows.Select(r => new object[] { r.N, Math.Round((r.Z + baseE) * 0.3048, 4) }).ToList(), "建标高"); if (keep is null || keep.Count == 0) return;
        var types = _c.All<ViewFamilyType>().ToList(); var fp = types.FirstOrDefault(t => t.ViewFamily == ViewFamily.FloorPlan); var cp = types.FirstOrDefault(t => t.ViewFamily == ViewFamily.CeilingPlan); int vn = 0;
        _c.Tx(Title, () =>
        {
            var vnames = new HashSet<string>(_c.All<View>().Where(v => !v.IsTemplate).Select(v => v.ViewType + v.Name));
            foreach (int i in keep)
            {
                var l = Level.Create(_d, rows[i].Z + baseE); l.Name = rows[i].N;
                if (Math.Abs(l.ProjectElevation - rows[i].Z) > 1e-4) l.Elevation += rows[i].Z - l.ProjectElevation;
                foreach (var t in new[] { a.B("plan") ? fp : null, a.B("ceil") ? cp : null }) if (t != null) { var v = ViewPlan.Create(_d, t.Id, l.Id); if (v.Name != l.Name && !vnames.Contains(v.ViewType + l.Name)) v.Name = l.Name; vn++; }
            }
        });
        _c.Done($"建了 {keep.Count} 个标高、{vn} 个平面视图。");
    }

    // ───────── 改标高，构件不动 ─────────
    private static readonly (BuiltInParameter Lv, BuiltInParameter[] Off)[] Pairs =
    {
        (BuiltInParameter.WALL_BASE_CONSTRAINT, new[] { BuiltInParameter.WALL_BASE_OFFSET }), (BuiltInParameter.WALL_HEIGHT_TYPE, new[] { BuiltInParameter.WALL_TOP_OFFSET }),
        (BuiltInParameter.FAMILY_BASE_LEVEL_PARAM, new[] { BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM }), (BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, new[] { BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM }),
        (BuiltInParameter.ROOF_BASE_LEVEL_PARAM, new[] { BuiltInParameter.ROOF_LEVEL_OFFSET_PARAM }), (BuiltInParameter.STAIRS_BASE_LEVEL_PARAM, new[] { BuiltInParameter.STAIRS_BASE_OFFSET }), (BuiltInParameter.STAIRS_TOP_LEVEL_PARAM, new[] { BuiltInParameter.STAIRS_TOP_OFFSET }),
        (BuiltInParameter.RBS_START_LEVEL_PARAM, new[] { BuiltInParameter.RBS_OFFSET_PARAM }), (BuiltInParameter.LEVEL_PARAM, new[] { BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM }),
        (BuiltInParameter.FAMILY_LEVEL_PARAM, new[] { BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM, BuiltInParameter.INSTANCE_ELEVATION_PARAM }),
    };

    private void MoveLevel()
    {
        var lv = _c.Levels(); int def = Math.Max(0, lv.FindIndex(l => _c.Selected(e => e is Level).Any(s => s.Id == l.Id)));
        var a = new Ask(Title, "标高移到新高度后，挂在它上面的构件用偏移值补回来，位置不变。改完会逐个核对，没能留在原位的列出来。", "grid-tools-move").Choice("lv", "哪个标高", lv.Select(l => $"{l.Name}（{l.ProjectElevation * K.Mm:0}）").ToList(), def).Choice("how", "怎么填", new[] { "移动多少（正数往上）", "新的标高值" }).Num("v", "数值 mm", 50);
        if (!a.Show()) return;
        var l0 = lv[a.I("lv")]; double dz = a.I("how") == 0 ? K.Ft(a.N("v")) : K.Ft(a.N("v")) - l0.Elevation; if (Math.Abs(dz) < K.Ft(0.05)) { _c.Say("标高没有变化。"); return; }
        var all = new FilteredElementCollector(_d).WhereElementIsNotElementType().Where(e => e.Category is { CategoryType: CategoryType.Model } && e.ViewSpecific == false && e.get_BoundingBox(null) != null && e is not RevitLinkInstance).ToList();
        var before = all.ToDictionary(e => e.Id, e => { var b = e.get_BoundingBox(null); return (b.Min.Z, b.Max.Z); }); int fix = 0; var bad = new List<(ElementId Id, string N, double D)>();
        _c.Tx(Title, () =>
        {
            l0.Elevation += dz;
            foreach (var e in all)
                foreach (var (lp, off) in Pairs)
                    if (e.get_Parameter(lp) is { StorageType: StorageType.ElementId } p && p.AsElementId() == l0.Id)
                        foreach (var o in off) if (e.get_Parameter(o) is { IsReadOnly: false, StorageType: StorageType.Double } q) { q.Set(q.AsDouble() - dz); fix++; break; }
            _d.Regenerate();
            foreach (var e in all)       // 没有对应偏移参数的（梁、楼板边等）整体挪回去
            {
                if (!e.IsValidObject || e.get_BoundingBox(null) is not { } b) continue; var (z0, z1) = before[e.Id]; double d0 = b.Min.Z - z0, d1 = b.Max.Z - z1;
                if (Math.Abs(d0 - dz) < 1e-4 && Math.Abs(d1 - dz) < 1e-4)
                { using var st = new SubTransaction(_d); st.Start(); try { ElementTransformUtils.MoveElement(_d, e.Id, new XYZ(0, 0, -dz)); st.Commit(); fix++; } catch (Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); } _d.Regenerate(); }
            }
            foreach (var e in all) if (e.IsValidObject && e.get_BoundingBox(null) is { } b) { double d = Math.Max(Math.Abs(b.Min.Z - before[e.Id].Item1), Math.Abs(b.Max.Z - before[e.Id].Item2)); if (d > K.Ft(1)) bad.Add((e.Id, K.Label(e), d * K.Mm)); }
        });
        if (bad.Count == 0) { _c.Done($"「{l0.Name}」移动了 {dz * K.Mm:0.#} mm，补了 {fix} 处偏移，构件都在原位。"); return; }
        Sheet.View(Title, $"「{l0.Name}」移动了 {dz * K.Mm:0.#} mm。下面 {bad.Count} 个构件的高度范围变了（双击定位），请逐个看是否可以接受，不行就 Ctrl+Z。", new[] { "构件", "变化 mm" }, bad.Select(b => new object[] { b.N, Math.Round(b.D, 1) }).ToList(), i => _c.Ui.ShowElements(bad[i].Id));
    }

    private void Vertical()
    {
        var gs = _c.Selected(e => e is Grid).Cast<Grid>().ToList(); if (gs.Count == 0) gs = _c.All<Grid>().ToList(); if (gs.Count == 0) throw new KitException("项目里没有轴网。"); var lv = _c.Levels(); var nm = lv.Select(l => l.Name).ToList();
        var a = new Ask(Title, $"让 {gs.Count} 根轴线在立面、剖面里从下面的标高伸到上面的标高，各层平面都能看到。", "grid-tools-vert").Choice("b", "底部标高", nm).Num("bo", "再往下伸 mm", 2000, 0).Choice("t", "顶部标高", nm, nm.Count - 1).Num("to", "再往上伸 mm", 3000, 0);
        if (!a.Show()) return;
        double z0 = lv[a.I("b")].ProjectElevation - K.Ft(a.N("bo")), z1 = lv[a.I("t")].ProjectElevation + K.Ft(a.N("to")); if (z1 <= z0) throw new KitException("顶部要高于底部。");
        (int Ok, List<string> Fail) r = (0, new List<string>()); _c.Tx(Title, () => r = _c.Each(gs, g => "轴线 " + g.Name, g => g.SetVerticalExtents(z0, z1)));
        _c.Done($"调整了 {r.Ok} 根轴线。", r.Fail);
    }
}
