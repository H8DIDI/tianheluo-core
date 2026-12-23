using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.SunStudy;

namespace KaifaTools.Commands;

/// <summary>窗户日照时数、场地日照网格、逐时阴影轮廓。</summary>
public class SunStudyCommand : KitCommand
{
    protected override string Title => "日照时数与阴影";
    private const string Note = "只算模型和链接里有的遮挡物，周边建筑没建就不会挡。报规用的日照分析报告要用当地认可的软件。";
    private static readonly BuiltInCategory[] Block = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Mass, BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_CurtainWallPanels, BuiltInCategory.OST_CurtainWallMullions, BuiltInCategory.OST_Stairs, BuiltInCategory.OST_StairsRailing, BuiltInCategory.OST_Ramps, BuiltInCategory.OST_Parts };

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, Note, "窗户：每扇窗的日照时数", "场地：网格点日照时数，着色", "阴影：画出各时刻的影子轮廓"); if (m < 0) return; double lat0 = d.SiteLocation.Latitude * 180 / Math.PI;
        var a = new Ask(Title, $"项目位置里的纬度是 {lat0:0.00}°。时间都是真太阳时。\n" + Note, "sun-" + m).Num("lat", "纬度 °（北纬为正）", Math.Round(lat0, 2), -66, 66).Num("mo", "月", 1, 1, 12, "GB 50180：大寒日 1 月 20 日，冬至日 12 月 22 日").Num("da", "日", 20, 1, 31).Num("t0", "开始时刻", 8, 0, 23, "大寒日 8–16 时，冬至日 9–15 时").Num("t1", "结束时刻", 16, 1, 24).Num("st", m == 2 ? "每隔几分钟画一次" : "时间步长 分钟", m == 2 ? 60 : 5, 1, 240);
        if (m == 0) a.Num("min", "标准时数 h", 2, 0.5, 8, "大城市大寒日 2 h，冬至日 1 h").Num("part", "每段至少几分钟才计入", 5, 0, 60).Bool("cont", "按最长连续时段判断（默认按累计）", false).Num("sill", "没有窗台参数时，计算点离标高 mm", 900, 0, 3000); if (m == 1) a.Num("g", "网格间距 m", 5, 0.5, 100).Num("min", "标准时数 h", 2, 0.5, 8).Num("h", "计算点离地 mm", 0, 0, 5000).Num("lim", "低于几度的太阳不计", 0, 0, 20); if (!a.Show()) return;
        int day; try { day = SunMath.Day((int)a.N("mo"), (int)a.N("da")); } catch (ArgumentOutOfRangeException) { throw new KitException("这个月没有这一天。"); } double step = a.N("st") / 60; int nt = (int)Math.Round((a.N("t1") - a.N("t0")) / step); if (nt < 1) throw new KitException("结束时刻要晚于开始时刻。");
        // 正北方向：用测量坐标反推项目坐标里的东、北
        XYZ S(XYZ p) { var q = d.ActiveProjectLocation.GetProjectPosition(p); return new XYZ(q.EastWest, q.NorthSouth, 0); } XYZ o = S(XYZ.Zero), ux = S(XYZ.BasisX * 100) - o, uy = S(XYZ.BasisY * 100) - o; ux = ux.Normalize(); uy = uy.Normalize();
        XYZ Sun(double t) { var (e, n, u) = SunMath.Dir(a.N("lat"), day, t); return new XYZ(e * ux.X + n * ux.Y, e * uy.X + n * uy.Y, u).Normalize(); }
        var dirs = Enumerable.Range(0, nt).Select(i => Sun(a.N("t0") + (i + 0.5) * step)).ToList(); if (m == 2) { Shadows(c, a, Enumerable.Range(0, nt + 1).Select(i => (a.N("t0") + i * step, Sun(a.N("t0") + i * step))).Where(x => x.Item2.Z > 0.03).ToList()); return; }
        if (m == 0)
        {
            var ws = c.Selected(e => e.Is(BuiltInCategory.OST_Windows)).OfType<FamilyInstance>().ToList(); if (ws.Count == 0) ws = c.Cat(BuiltInCategory.OST_Windows).OfType<FamilyInstance>().Where(f => f.Host is Wall { WallType.Function: WallFunction.Exterior }).ToList(); ws = ws.Where(w => w.Host is Wall && w.Location is LocationPoint).ToList(); if (ws.Count == 0) throw new KitException("没有找到外墙上的窗。请选中要算的窗，或把外墙类型的「功能」设为外部。"); if (ws.Count * nt > 200000) throw new KitException("窗太多，请先选一部分，或把时间步长改大。");
            var res = new List<(FamilyInstance W, double T, double L, string P)>();
            WithRay(c, hit => { foreach (var w in ws) { var wall = (Wall)w.Host; XYZ n = wall.Orientation, p = ((LocationPoint)w.Location).Point; var lv = d.GetElement(w.LevelId) as Level; double sill = w.Num(BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM, K.Ft(a.N("sill"))); p = p.At((lv?.ProjectElevation ?? p.Z) + sill + 0.05) + n * (wall.Width / 2 + 0.15); var on = dirs.Select(s => s.Z > 0 && s.DotProduct(n) > 0.01 && !hit(p, s)).ToList(); var (T, Lg, P) = SunMath.Count(on, a.N("t0"), step, a.N("part") / 60); res.Add((w, T, Lg, string.Join("，", P.Select(x => SunMath.Hm(x.A) + "–" + SunMath.Hm(x.B))))); } });
            bool Ok((FamilyInstance W, double T, double L, string P) x) => (a.B("cont") ? x.L : x.T) >= a.N("min") - 1e-6; Sheet.View(Title, $"{res.Count} 扇窗，{res.Count(x => !Ok(x))} 扇不足 {a.N("min")} 小时。计算点在窗台中点、外墙面外侧。\n" + Note, new[] { "构件 ID", "楼层", "类型", "累计 h", "最长连续 h", "日照时段", "判断" }, res.Select(x => new object[] { x.W.Id.V(), d.GetElement(x.W.LevelId)?.Name ?? "", K.TypeName(x.W), Math.Round(x.T, 2), Math.Round(x.L, 2), x.P, Ok(x) ? "满足" : "不足" }).ToList(), i => { c.Select(new[] { res[i].W.Id }); c.Ui.ShowElements(res[i].W.Id); }); var bad = res.Where(x => !Ok(x)).Select(x => x.W.Id).ToList(); if (bad.Count > 0) c.Select(bad); return;
        }
        if (c.View is not ViewPlan vp) throw new KitException("请先切换到场地或首层平面再运行，结果画在平面上。"); XYZ p0 = c.PickPoint("点取场地范围的一个角"), p1 = c.PickPoint("点取对角"); double g = a.N("g") / U.M, x0 = Math.Min(p0.X, p1.X), y0 = Math.Min(p0.Y, p1.Y); int nx = (int)Math.Ceiling(Math.Abs(p1.X - p0.X) / g), ny = (int)Math.Ceiling(Math.Abs(p1.Y - p0.Y) / g); if (nx * ny < 1) throw new KitException("范围太小。"); if ((long)nx * ny * nt > 400000 || nx * ny > 4000) throw new KitException($"有 {nx * ny} 个网格点，太多了。请加大网格间距或时间步长。");
        double z = (vp.GenLevel?.ProjectElevation ?? p0.Z) + K.Ft(a.N("h")) + 0.05; var h = new double[nx, ny]; double low = Math.Sin(a.N("lim") * Math.PI / 180);
        WithRay(c, hit => { for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) { var p = new XYZ(x0 + (i + 0.5) * g, y0 + (j + 0.5) * g, z); if (hit(p, XYZ.BasisZ) && hit(p + XYZ.BasisZ * 0.3, XYZ.BasisZ)) { h[i, j] = -1; continue; } h[i, j] = SunMath.Count(dirs.Select(s => s.Z > low && !hit(p, s)).ToList(), a.N("t0"), step, 0).Total; } }); var open = h.Cast<double>().Where(v => v >= 0).ToList(); if (open.Count == 0) throw new KitException("范围里全是有遮盖的点。");
        c.Tx(Title, () =>
        {
            K.DeleteMarked(d, "sun-grid"); var solid = c.All<FillPatternElement>().First(f => f.GetFillPattern().IsSolidFill).Id; var pal = new[] { (59, 76, 192), (120, 160, 240), (190, 210, 230), (250, 215, 130), (245, 140, 70), (200, 40, 40) }; string[] nm = { "<1h", "1-2h", "2-3h", "3-4h", "4-5h", ">=5h" }; var mats = new ElementId[6];
            for (int i = 0; i < 6; i++) { string n = "THL 日照 " + nm[i].Replace("<", "不足").Replace(">=", "不少于"); var mat = c.All<Material>().FirstOrDefault(q => q.Name == n) ?? (Material)d.GetElement(Material.Create(d, n)); mat.Color = new Color((byte)pal[i].Item1, (byte)pal[i].Item2, (byte)pal[i].Item3); mat.SurfaceForegroundPatternId = solid; mat.SurfaceForegroundPatternColor = mat.Color; mats[i] = mat.Id; }
            for (int k = 0; k < 6; k++) { var geo = new List<GeometryObject>(); for (int i = 0; i < nx; i++) for (int j = 0; j < ny; j++) if (h[i, j] >= 0 && Math.Min(5, (int)h[i, j]) == k) { double X = x0 + i * g, Y = y0 + j * g; geo.Add(GeometryCreationUtilities.CreateExtrusionGeometry(new[] { K.Loop(new[] { new XYZ(X, Y, z), new XYZ(X + g, Y, z), new XYZ(X + g, Y + g, z), new XYZ(X, Y + g, z) }) }, XYZ.BasisZ, 0.03, new SolidOptions(mats[k], ElementId.InvalidElementId))); } if (geo.Count > 0) K.Shape(d, geo, "日照 " + nm[k], "sun-grid"); }
        });
        c.Done($"算了 {open.Count} 个露天点，满足 {a.N("min")} 小时的占 {open.Count(v => v >= a.N("min") - 1e-6) * 100.0 / open.Count:0.0}%。\n颜色由蓝到红：不足 1、1–2、2–3、3–4、4–5、5 小时以上。色块是常规模型，再次运行会先删掉旧的。请用着色模式看。\n" + Note);
    }

    /// <summary>在临时三维视图里做射线判断，结束后视图撤掉。</summary>
    private static void WithRay(Ctx c, Action<Func<XYZ, XYZ, bool>> act)
    {
        var d = c.Doc; using var t = new Transaction(d, "日照计算"); t.Start();
        try
        {
            var vt = c.All<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional); var v = View3D.CreateIsometric(d, vt.Id); if (v.ViewTemplateId != ElementId.InvalidElementId) v.ViewTemplateId = ElementId.InvalidElementId; v.DetailLevel = ViewDetailLevel.Medium; d.Regenerate();
            var f = new LogicalOrFilter(new ElementMulticategoryFilter(Block), new ElementClassFilter(typeof(RevitLinkInstance))); var ri = new ReferenceIntersector(f, FindReferenceTarget.Face, v) { FindReferencesInRevitLinks = true }; act((p, s) => ri.FindNearest(p, s) != null);
        }
        finally { t.RollBack(); }
    }

    private void Shadows(Ctx c, Ask a, List<(double T, XYZ S)> sun)
    {
        var d = c.Doc; if (c.View is not ViewPlan vp) throw new KitException("请先切换到场地或首层平面再运行。"); if (sun.Count == 0) throw new KitException("这些时刻太阳都没出来。"); var es = c.SelectedOrPick(e => e.Is(Block) && e is not ElementType, "要算影子的建筑（墙、屋面、体量等）"); double z = vp.GenLevel?.ProjectElevation ?? 0; int n = 0;
        // 每个构件单独求影子再各画一圈，避免把整栋楼当成一个凸体
        var pts = es.Select(e => K.Solids(e, null, ViewDetailLevel.Coarse).SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(x => x.Tessellate()).Select(p => (p.X, p.Y, p.Z)).ToList()).Where(l => l.Count > 2).ToList(); if (pts.Count == 0) throw new KitException("选中的构件没有实体。");
        c.Tx(Title, () =>
        {
            foreach (var (t, s) in sun)
            {
                var ids = new List<ElementId>(); Solid? all = null; foreach (var l in pts) { var h = Geo.Clean(SunMath.Shadow(l, (s.X, s.Y, s.Z), z), K.Ft(5)); if (h.Count < 3 || Math.Abs(Geo.Area(h)) < 0.05) continue; try { var q = K.Prism(h.Select(p => new XYZ(p.X, p.Y, z)).ToList(), XYZ.BasisZ, 1); all = all is null ? q : BooleanOperationsUtils.ExecuteBooleanOperation(all, q, BooleanOperationsType.Union); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }
                if (all is null) continue; foreach (Face f in all.Faces) if (f is PlanarFace { FaceNormal.Z: < -0.9 } pf) foreach (var lp in pf.GetEdgesAsCurveLoops()) foreach (var cv in lp) if (cv.Length > d.Application.ShortCurveTolerance * 1.01) { ids.Add(d.Create.NewDetailCurve(vp, cv).Id); n++; }
                if (ids.Count > 0) { XYZ far = pts.SelectMany(l => SunMath.Shadow(l, (s.X, s.Y, s.Z), z)).Select(p => new XYZ(p.X, p.Y, z)).OrderByDescending(p => p.DotProduct(s.Negate().Flat())).First(); ids.Add(TextNote.Create(d, vp.Id, far, SunMath.Hm(t), d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType)).Id); var g = d.Create.NewGroup(ids); }
            }
        });
        c.Done($"画了 {sun.Count} 个时刻的影子轮廓，共 {n} 条线，每个时刻一个详图组，不要的整组删掉即可。每个构件按凸形体投影。");
    }
}
