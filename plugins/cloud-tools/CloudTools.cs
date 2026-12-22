using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.PointClouds;
using KaifaTools.CloudTools;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>点云：按高度切片看、提取地面做地形、量构件表面和点云的偏差。</summary>
public class CloudToolsCommand : KitCommand
{
    protected override string Title => "点云工具";

    internal override void Run(Ctx c)
    {
        var all = c.All<PointCloudInstance>().ToList(); if (all.Count == 0) throw new KitException("项目里没有点云。先用「插入 → 点云」把 rcp、rcs 文件链接进来。");
        int m = Menu.Show(Title, $"项目里有 {all.Count} 个点云。", "按高度切片显示", "恢复显示全部点", "提取地面，生成地形或导出点", "量构件表面和点云的偏差"); if (m < 0) return;
        if (m == 1) { c.Tx(Title, () => { foreach (var p in all) p.FilterAction = SelectionFilterAction.None; }); c.Ui.RefreshActiveView(); return; }
        if (m == 0) Slice(c, all); else if (m == 2) Terrain(c, all); else Deviation(c, all);
    }

    private static Plane Half(XYZ n, XYZ o) => Plane.CreateByNormalAndOrigin(n, o);
    private static PointCloudFilter Box(double x0, double y0, double z0, double x1, double y1, double z1) => PointCloudFilterFactory.CreateMultiPlaneFilter(new List<Plane>
    {
        Half(XYZ.BasisX, new XYZ(x0, 0, 0)), Half(XYZ.BasisX.Negate(), new XYZ(x1, 0, 0)), Half(XYZ.BasisY, new XYZ(0, y0, 0)),
        Half(XYZ.BasisY.Negate(), new XYZ(0, y1, 0)), Half(XYZ.BasisZ, new XYZ(0, 0, z0)), Half(XYZ.BasisZ.Negate(), new XYZ(0, 0, z1))
    });

    /// <summary>取点并换到项目坐标。</summary>
    private static List<XYZ> Read(PointCloudInstance pc, PointCloudFilter f, double gap, int max)
    {
        var t = pc.GetTotalTransform(); var r = new List<XYZ>();
        using var pts = pc.GetPoints(f, gap, max);
        foreach (CloudPoint p in pts) r.Add(t.OfPoint(new XYZ(p.X, p.Y, p.Z)));
        return r;
    }

    private void Slice(Ctx c, List<PointCloudInstance> all)
    {
        var lv = c.Levels(); if (lv.Count == 0) throw new KitException("项目里没有标高。"); var names = lv.Select(l => l.Name).ToList(); int cur = c.View.GenLevel is Level g ? names.IndexOf(g.Name) : 0;
        var a = new Ask(Title, "只显示这个高度范围里的点，描墙、描柱时看得清楚。只影响显示，不改点云文件。", "cloud-tools0").Choice("lv", "标高", names, cur).Num("h", "从标高往上 mm", 1000).Num("t", "切片厚度 mm", 100, 5);
        if (!a.Show()) return;
        double z = lv[a.I("lv")].ProjectElevation + K.Ft(a.N("h")), th = K.Ft(a.N("t"));
        for (; ; )
        {
            var f = PointCloudFilterFactory.CreateMultiPlaneFilter(new List<Plane> { Half(XYZ.BasisZ, new XYZ(0, 0, z)), Half(XYZ.BasisZ.Negate(), new XYZ(0, 0, z + th)) });
            c.Tx(Title, () => { foreach (var p in all) { p.SetSelectionFilter(f); p.FilterAction = SelectionFilterAction.Isolate; } });
            c.Ui.RefreshActiveView();
            int k = Menu.Show(Title, $"现在显示项目标高 {z * K.Mm / 1000:0.000} 到 {(z + th) * K.Mm / 1000:0.000} m。看不到点时，检查视图范围有没有包住这个高度。", "往上移一层厚度", "往下移一层厚度", "就用这个，关掉窗口", "恢复显示全部点");
            if (k == 0) z += th; else if (k == 1) z -= th;
            else { if (k == 3) { c.Tx(Title, () => { foreach (var p in all) p.FilterAction = SelectionFilterAction.None; }); c.Ui.RefreshActiveView(); } return; }
        }
    }

    private void Terrain(Ctx c, List<PointCloudInstance> all)
    {
        var bs = all.Select(p => p.get_BoundingBox(null)).Where(b => b != null).ToList(); if (bs.Count == 0) throw new KitException("读不到点云的范围。");
        double x0 = bs.Min(b => b.Min.X), y0 = bs.Min(b => b.Min.Y), z0 = bs.Min(b => b.Min.Z) - 1, x1 = bs.Max(b => b.Max.X), y1 = bs.Max(b => b.Max.Y), z1 = bs.Max(b => b.Max.Z) + 1;
        double auto = Math.Max(500, Math.Ceiling(Math.Sqrt((x1 - x0) * (y1 - y0) / 8000) * K.Mm / 500) * 500);
        var a = new Ask(Title, $"点云范围约 {(x1 - x0) * K.Mm / 1000:0} × {(y1 - y0) * K.Mm / 1000:0} m。每格取最低的点，再去掉房子、树、车这些突起。", "cloud-tools2")
            .Choice("area", "范围", new[] { "整个点云", "在平面图里点两个角" }).Num("cell", "网格 mm", auto, 100).Num("wide", "要去掉的东西最宽 m", 20, 0, 200, "填场地里最大那栋房子的宽度。越大越慢。").Num("sl", "地面本身最陡 %", 40, 1, 300).Num("tol", "起伏容差 mm", 200, 0)
            .Choice("out", "结果", new[] { "生成地形", "导出点文件（X,Y,Z，单位 m）" });
        if (!a.Show()) return;
        if (a.I("area") == 1) { XYZ p = c.PickPoint("点范围的一个角"), q = c.PickPoint("点对角"); x0 = Math.Max(x0, Math.Min(p.X, q.X)); x1 = Math.Min(x1, Math.Max(p.X, q.X)); y0 = Math.Max(y0, Math.Min(p.Y, q.Y)); y1 = Math.Min(y1, Math.Max(p.Y, q.Y)); if (x1 <= x0 || y1 <= y0) throw new KitException("这个范围里没有点云。"); }
        double cell = K.Ft(a.N("cell")); double cells = (x1 - x0) * (y1 - y0) / (cell * cell); if (cells > 60000) throw new KitException($"网格有 {cells:0} 格，太多了，请把网格调大或缩小范围。");
        const int N = 20; double tile = cell * N; var low = new Dictionary<(int, int), double>(); long read = 0;
        for (int i = 0; x0 + i * tile < x1; i++)
            for (int j = 0; y0 + j * tile < y1; j++)
            {
                var f = Box(x0 + i * tile, y0 + j * tile, z0, Math.Min(x1, x0 + (i + 1) * tile), Math.Min(y1, y0 + (j + 1) * tile), z1);
                foreach (var pc in all)
                    foreach (var g in Read(pc, f, cell / 8, 200000).GroupBy(p => ((int)Math.Floor((p.X - x0) / cell), (int)Math.Floor((p.Y - y0) / cell))))
                    {
                        var zs = g.Select(p => p.Z).OrderBy(z => z).ToList(); read += zs.Count; double z = zs[Math.Min(zs.Count - 1, zs.Count / 50)];      // 取靠下 2% 的点，躲开地下的飞点
                        if (!low.TryGetValue(g.Key, out double old) || z < old) low[g.Key] = z;
                    }
            }
        if (low.Count < 3) throw new KitException("范围里几乎没有点。");
        int reach = Math.Min(60, (int)Math.Ceiling(a.N("wide") * 1000 / K.Mm / cell)); var gnd = CloudMath.GroundCells(low, cell, a.N("sl") / 100, K.Ft(a.N("tol")), reach); if (gnd.Count < 3) throw new KitException("去掉突起后剩不下地面点。请把「地面本身最陡」或「起伏容差」调大。");
        var pts = gnd.Select(q => new XYZ(x0 + (q.X + 0.5) * cell, y0 + (q.Y + 0.5) * cell, q.Z)).ToList(); string note = $"读了 {read:N0} 个点，{low.Count} 格里有 {pts.Count} 格认作地面，其余是突起，那里用周围的地面补上。";
        if (a.I("out") == 1)
        {
            if (c.SaveFile("CSV 文件|*.csv", c.Doc.Title + "-地面点.csv") is not { } path) return;
            File.WriteAllText(path, "X,Y,Z\r\n" + string.Concat(pts.Select(p => FormattableString.Invariant($"{p.X * K.Mm / 1000:0.000},{p.Y * K.Mm / 1000:0.000},{p.Z * K.Mm / 1000:0.000}\r\n"))), new UTF8Encoding(true));
            c.Done(note + "\n已导出（坐标按项目内部原点）：" + path); return;
        }
        Element? e = null; c.Tx(Title, () => { e = Ground.Create(c.Doc, pts, c.Level()); e.Mark("由点云提取"); }); c.Select(new[] { e!.Id });
        c.Done(note + "\n地形已生成并选中。请剖开看一眼，墙根、茂密的灌木下面容易偏高。");
    }

    private void Deviation(Ctx c, List<PointCloudInstance> all)
    {
        var es = c.SelectedOrPick(e => e.Is(BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_Roofs, BuiltInCategory.OST_Ceilings, BuiltInCategory.OST_StructuralFoundation), "要核对的墙、柱、梁、板");
        var a = new Ask(Title, $"{es.Count} 个构件。只看平的表面。正数表示现场比模型凸出，负数表示凹进。", "cloud-tools3").Num("near", "表面前后多远的点算这个面 mm", 100, 5, 1000, "太大会把旁边的家具、管线也算进来。").Num("tol", "允许偏差 mm", 15, 0.1).Num("gap", "取点间距 mm", 50, 5).Num("min", "忽略小于多少 m² 的面", 0.5, 0).Num("cov", "至少多少个点才算", 50, 3);
        if (!a.Show()) return;
        double near = K.Ft(a.N("near")), gap = K.Ft(a.N("gap")), tol = a.N("tol"); var rows = new List<object[]>(); var ids = new List<ElementId>(); int none = 0;
        foreach (var e in es)
        {
            bool got = false;
            foreach (var f in K.Solids(e).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().Where(f => f.Area * 0.09290304 >= a.N("min")).OrderByDescending(f => f.Area).Take(6))
            {
                XYZ n = f.FaceNormal, u = f.XVector.Normalize(), v = f.YVector.Normalize(), o = f.Origin; var ps = f.EdgeLoops.Cast<EdgeArray>().SelectMany(l => l.Cast<Edge>()).SelectMany(x => x.Tessellate()).ToList();
                double u0 = ps.Min(p => (p - o).DotProduct(u)), u1 = ps.Max(p => (p - o).DotProduct(u)), v0 = ps.Min(p => (p - o).DotProduct(v)), v1 = ps.Max(p => (p - o).DotProduct(v));
                var filter = PointCloudFilterFactory.CreateMultiPlaneFilter(new List<Plane> { Half(n, o - n * near), Half(n.Negate(), o + n * near), Half(u, o + u * u0), Half(u.Negate(), o + u * u1), Half(v, o + v * v0), Half(v.Negate(), o + v * v1) });
                var d = new List<double>();
                foreach (var pc in all) foreach (var p in Read(pc, filter, gap, 50000)) if (f.Project(p - n * (p - o).DotProduct(n)) != null) d.Add((p - o).DotProduct(n) * K.Mm);
                if (d.Count < a.N("cov")) continue;
                got = true; var s = CloudMath.Stat(d, tol); string dir = Math.Abs(n.Z) > 0.9 ? n.Z > 0 ? "顶面" : "底面" : $"朝{Compass(n)}";
                rows.Add(new object[] { K.Label(e), dir, Math.Round(f.Area * 0.09290304, 2), d.Count, Math.Round(s.Mean, 1), Math.Round(s.Sd, 1), Math.Round(s.Min, 1), Math.Round(s.Max, 1), Math.Round(s.In * 100, 1), Math.Abs(s.Mean) <= tol ? "" : "偏位" }); ids.Add(e.Id);
            }
            if (!got) none++;
        }
        if (rows.Count == 0) throw new KitException("这些构件表面附近没有足够的点。可能点云没扫到，或者模型和点云没对齐。");
        Sheet.View(Title, $"平均偏差超过 {tol:0.#} mm 的标「偏位」，共 {rows.Count(r => (string)r[9] != "")} 个面。最小、最大已去掉头尾 1% 的飞点。" + (none > 0 ? $"另有 {none} 个构件没扫到。" : ""),
            new[] { "构件", "哪个面", "面积 m²", "点数", "平均偏差 mm", "起伏（标准差）mm", "最凹 mm", "最凸 mm", "在允许范围内 %", "结论" }, rows, i => { c.Select(new[] { ids[i] }); c.Ui.ShowElements(ids[i]); });
    }

    private static string Compass(XYZ n) { int k = (int)Math.Round(Math.Atan2(n.Y, n.X) / (Math.PI / 4)); return new[] { "东", "东北", "北", "西北", "西", "西南", "南", "东南" }[(k + 8) % 8]; }
}
