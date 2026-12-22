using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PatternMaker;

namespace KaifaTools.Commands;

/// <summary>按砖尺寸生成模型填充图案，或把画好的线变成填充图案，不用写 PAT 文件。</summary>
public class PatternMakerCommand : KitCommand
{
    protected override string Title => "填充图案生成";
    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "做哪种填充图案？", "通缝铺", "工字铺、错缝铺", "人字铺", "正六边形", "把画好的线变成图案（一个重复单元）"); if (m < 0) return; List<Row> rows; string name; bool model = true; var mats = c.All<Material>().OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); var mn = new List<string> { "（不改材质）" }; mn.AddRange(mats.Select(x => x.Name)); int mi;
        if (m < 4)
        {
            var a = new Ask(Title, "尺寸包含砖缝，例如 600 的砖加 2 mm 缝填 602。生成的是模型填充图案，在各比例下都按真实大小显示，也能对齐和标注。", "pattern-maker" + m);
            if (m < 2) a.Num("w", "砖长 mm", 600, 5).Num("h", "砖宽 mm", m == 0 ? 600 : 300, 5); if (m == 1) a.Choice("k", "错缝", new[] { "错开 1/2（工字）", "错开 1/3", "错开 1/4" }); if (m == 2) a.Num("b", "砖宽 mm", 100, 5).Num("r", "长是宽的几倍（整数）", 4, 2, 12); if (m == 3) a.Num("s", "六边形边长 mm", 150, 5);
            a.Num("ang", "整体旋转 度（斜铺填 45）", m == 2 ? 45 : 0).Text("name", "名称（空着自动起）").Choice("mat", "同时设为这个材质的表面图案", mn); if (!a.Show()) return; mi = a.I("mat");
            switch (m) { case 0: rows = PatternMath.Brick(a.N("w"), a.N("h"), 1); name = $"通缝 {a.N("w"):0.#}x{a.N("h"):0.#}"; break; case 1: rows = PatternMath.Brick(a.N("w"), a.N("h"), a.I("k") + 2); name = $"错缝1-{a.I("k") + 2} {a.N("w"):0.#}x{a.N("h"):0.#}"; break; case 2: int r = (int)Math.Round(a.N("r")); rows = PatternMath.Herringbone(a.N("b"), r); name = $"人字 {a.N("b") * r:0.#}x{a.N("b"):0.#}"; break; default: rows = PatternMath.Hex(a.N("s")); name = $"六边形 {a.N("s"):0.#}"; break; }
            if (Math.Abs(a.N("ang")) > 1e-6) { PatternMath.Turn(rows, a.N("ang") * Math.PI / 180); name += $" {a.N("ang"):0.#}度"; } if (a.S("name") != "") name = a.S("name");
        }
        else
        {
            var cs = c.SelectedOrPick(e => e is CurveElement && K.CurveOf(e) is { IsBound: true }, "重复单元里的线").Select(e => K.CurveOf(e)!).ToList(); XYZ rx = c.View.RightDirection, up = c.View.UpDirection; var seg = cs.SelectMany(x => { var t = x.Tessellate(); return t.Skip(1).Select((q, i) => (A: new P2(t[i].DotProduct(rx) * K.Mm, t[i].DotProduct(up) * K.Mm), B: new P2(q.DotProduct(rx) * K.Mm, q.DotProduct(up) * K.Mm))); }).ToList(); var all = seg.SelectMany(s => new[] { s.A, s.B }).ToList(); double x0 = all.Min(p => p.X), y0 = all.Min(p => p.Y);
            var a = new Ask(Title, $"{cs.Count} 条线。重复单元从这些线的左下角算起，往右、往上按下面的尺寸重复。单元边框不用画，除非要显示出来。", "pattern-maker-lines").Num("w", "单元宽 mm", Math.Round(all.Max(p => p.X) - x0, 1), 1).Num("h", "单元高 mm", Math.Round(all.Max(p => p.Y) - y0, 1), 1).Num("tol", "斜线允许误差 mm", 1, 0.01).Choice("kind", "类型", new[] { "模型填充（真实尺寸）", "绘图填充（图纸尺寸，按当前视图比例换算）" }).Text("name", "名称", "自定义图案", true).Choice("mat", "同时设为这个材质的表面图案", mn); if (!a.Show()) return; mi = a.I("mat"); name = a.S("name"); model = a.I("kind") == 0; rows = new List<Row>(); int bad = 0; double k = model ? 1 : 1.0 / c.View.Scale; var o = new P2(x0, y0);
            foreach (var s in seg) { var r = PatternMath.Segment((s.A - o) * k, (s.B - o) * k, a.N("w") * k, a.N("h") * k, a.N("tol") * k); if (r is null) bad++; else if (!rows.Any(q => Math.Abs(q.Angle - r.Angle) < 1e-6 && Math.Abs(q.Offset - r.Offset) < 1e-6 && q.Seg.Length == r.Seg.Length && PatternMath.On(q, new P2(r.X, r.Y), 1e-3) && PatternMath.On(r, new P2(q.X, q.Y), 1e-3) && (q.Seg.Length == 0 || Math.Abs(q.Seg[0] - r.Seg[0]) < 1e-3 && Math.Abs(new P2(q.X - r.X, q.Y - r.Y).Len) < 1e-3))) rows.Add(r); }
            if (rows.Count == 0) throw new KitException("这些线都变不成能重复的图案。斜线的走向要能在几个单元内首尾对上，可以调大误差或改单元尺寸。"); if (rows.Count > 400) throw new KitException($"线太多（{rows.Count} 段），Revit 显示会很慢。请简化到 400 段以内，圆弧会被打散成很多小段。"); if (bad > 0) c.Say($"有 {bad} 段斜线对不上重复单元，已略去。");
        }
        foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '-'); var used = new HashSet<string>(c.All<FillPatternElement>().Select(f => f.Name)); string n0 = name; for (int i = 2; used.Contains(name); i++) name = $"{n0} ({i})";
        c.Tx(Title, () =>
        {
            var fp = new FillPattern(name, model ? FillPatternTarget.Model : FillPatternTarget.Drafting, model ? FillPatternHostOrientation.ToHost : FillPatternHostOrientation.ToView);
            fp.SetFillGrids(rows.Select(r => { var g = new FillGrid { Angle = r.Angle, Origin = new UV(K.Ft(r.X), K.Ft(r.Y)), Offset = K.Ft(r.Offset), Shift = K.Ft(r.Shift) }; if (r.Seg.Length > 0) g.SetSegments(r.Seg.Select(K.Ft).ToList()); return g; }).ToList()); var e = FillPatternElement.Create(c.Doc, fp);
            if (mi > 0) { var p = typeof(Material).GetProperty("SurfaceForegroundPatternId") ?? typeof(Material).GetProperty("SurfacePatternId")!; p.SetValue(mats[mi - 1], e.Id); }      // 2018 只有旧属性
        });
        c.Done($"建了{(model ? "模型" : "绘图")}填充图案「{name}」。" + (mi > 0 ? $"材质「{mats[mi - 1].Name}」的表面图案已换成它。" : "在材质的「表面填充图案」里就能选到。"));
    }
}
