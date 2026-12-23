using Autodesk.Revit.DB;
using KaifaTools.ArchMaker;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>按拱形、跨度、块数生成拱券的每一块拱石，出尺寸表。</summary>
public class ArchMakerCommand : KitCommand
{
    protected override string Title => "拱券分块";

    internal override void Run(Ctx c)
    {
        int m = Menu.Show(Title, "先选拱的形状。", ArchMath.Kinds); if (m < 0) return; var a = new Ask(Title, ArchMath.Kinds[m] + "。跨度是净跨（内弧两端的距离）。", "arch-" + m).Num("s", "净跨 mm", 2000, 200, 50000); if (m is 1 or 2 or 3) a.Num("r", "矢高 mm", m == 2 ? 1700 : 600, 50, 40000); a.Num("t", "拱厚 mm", 300, 50, 5000).Num("n", "拱石块数（自动取单数）", 15, 3, 301).Num("g", "灰缝 mm（内弧处）", 10, 0, 50).Num("k", "拱心石加高 mm", m == 0 ? 80 : 0, 0, 1000).Num("w", "拱宽 mm（进深）", 400, 50, 100000, "做券洞时把它改成洞长").Num("ws", "沿进深分几段", 1, 1, 200).Bool("br", "错缝（隔一段错半块）", false).Choice("o", "放法", new[] { "点两个拱脚点（自动取净跨）", "点中心，沿 X 方向" });
        ArchMath.Set S(double? sp = null) => new ArchMath.Set { Kind = m, Span = sp ?? a.N("s"), Rise = m is 1 or 2 or 3 ? a.N("r") : 0, T = a.N("t"), N = (int)a.N("n"), Gap = a.N("g"), Key = a.N("k") };
        List<(ArchMath.Stone S, double Y0, double Y1)> Cut(ArchMath.Set s)
        {
            int k = (int)a.N("ws"); double w = a.N("w"), g = s.Gap; var l = new List<(ArchMath.Stone, double, double)>(); var st = ArchMath.Make(s); foreach (int j in Enumerable.Range(0, k)) { double y0 = -w / 2 + w * j / k + (j > 0 ? g / 2 : 0), y1 = -w / 2 + w * (j + 1) / k - (j < k - 1 ? g / 2 : 0); l.AddRange(st.Select(x => (x, y0, y1))); }
            if (!a.B("br") || k < 2) return l; l.Clear(); double seg = w / k; for (int i = 0; i < st.Count; i++) { double y = -w / 2, first = i % 2 == 0 ? seg : seg / 2; while (y < w / 2 - 1) { double e = Math.Min(w / 2, y + first); first = seg; l.Add((st[i], y + (y > -w / 2 + 1 ? g / 2 : 0), e - (e < w / 2 - 1 ? g / 2 : 0))); y = e; } } return l;
        }
        a.Preview(_ => { var l = Cut(S()); var s = new Scene(); foreach (var (x, y0, y1) in l.Take(1500)) s.Prism(x.Key ? Scene.Accent : 0xC9BCA4, new[] { x.Pts }, new V3(0, y1, 0), new V3(1, 0, 0), new V3(0, 0, 1), new V3(0, y0 - y1, 0)); s.Note = $"{l.Count} 块，净体积 {l.Sum(x => Math.Abs(Geo.Area(x.S.Pts)) * (x.Y1 - x.Y0)) / 1e9:0.###} m³。"; return s; });
        if (!a.Show()) return; XYZ o, u; double? span = null; if (a.I("o") == 0) { var p = c.PickPoint("点一个拱脚（内侧）"); var q = c.PickPoint("点另一个拱脚"); u = (q - p).Flat(); if (u.GetLength() < K.Ft(100)) throw new KitException("两点太近。"); span = u.GetLength() * K.Mm; u = u.Normalize(); o = (p + q) / 2; } else { o = c.PickPoint("点拱的中心（起拱线高度）"); u = XYZ.BasisX; }
        var all = Cut(S(span)); XYZ v = u.Left(); XYZ P(P2 p, double y) => o + u * K.Ft(p.X) + v * K.Ft(y) + XYZ.BasisZ * K.Ft(p.Y); string id = "THL拱券-" + DateTime.Now.ToString("HHmmss"); var bad = new List<string>();
        c.Tx(Title, () => { var mat = BarRvt.Mat(c.Doc, "拱石", 0xC9BCA4); int i = 0; foreach (var g in all) { i++; try { var s = GeometryCreationUtilities.CreateExtrusionGeometry(new[] { K.Loop(g.S.Pts.Select(p => P(p, g.Y0)).ToList()) }, v, K.Ft(g.Y1 - g.Y0), new SolidOptions(mat, ElementId.InvalidElementId)); K.Shape(c.Doc, new GeometryObject[] { s }, g.S.Key ? "拱心石" : "拱石", $"{id} 第 {i} 块"); } catch (Autodesk.Revit.Exceptions.ApplicationException ex) { bad.Add($"第 {i} 块：{ex.Message}"); } } });
        var rows = all.GroupBy(x => (Math.Round(Math.Abs(Geo.Area(x.S.Pts)) / 1000), Math.Round(x.Y1 - x.Y0), x.S.Key)).Select(g => { var q = g.First(); return new object[] { q.S.Key ? "拱心石" : "拱石", g.Count(), Math.Round(S(span).T + (q.S.Key ? S(span).Key : 0)), Math.Round((q.S.Pts.Max(p => p.X) - q.S.Pts.Min(p => p.X))), Math.Round(q.Y1 - q.Y0), Math.Round(Math.Abs(Geo.Area(q.S.Pts)) * (q.Y1 - q.Y0) / 1e9 * g.Count(), 4) }; }).ToList(); Sheet.View(Title, $"生成了 {all.Count - bad.Count} 块，备注是「{id}」。没有做受力计算，承重的拱要另外验算。" + (bad.Count > 0 ? $"\n{bad.Count} 块没做成。" : ""), new[] { "名称", "块数", "厚 mm", "水平宽 mm", "进深 mm", "体积 m³" }, rows);
    }
}
