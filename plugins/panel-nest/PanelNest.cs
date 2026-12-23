using System.IO;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.PanelNest;

namespace KaifaTools.Commands;

/// <summary>板材排料：从选中构件或表格取矩形，排到整板上，画排料图、出利用率。</summary>
public class PanelNestCommand : KitCommand
{
    protected override string Title => "板材排料";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "玻璃、石材、铝板、石膏板、胶合板、CLT 都能排。按一刀切排，机器能直接切。", "从选中的构件取尺寸（取最大的平面）", "从表格读：名称, 宽, 高, 数量"); if (m < 0) return; var ps = new List<NestMath.Part>(); var own = new List<ElementId>(); int bad = 0;
        if (m == 0)
        {
            foreach (var e in c.SelectedOrPick(e => e.Category != null && e.Category.CategoryType == CategoryType.Model && e is not (Group or RevitLinkInstance), "嵌板、板块、墙、楼板"))
            {
                var pf = K.Solids(e).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>().OrderByDescending(x => x.Area).FirstOrDefault(); if (pf is null) { bad++; continue; } var (w, h) = Rect(pf); if (w < 1 || h < 1) { bad++; continue; } string mk = e.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() ?? ""; ps.Add(new NestMath.Part { Name = mk.Length > 0 ? mk : e.Id.V().ToString(), W = Math.Round(w, 1), H = Math.Round(h, 1) }); own.Add(e.Id);
            }
        }
        else foreach (var r in Csv.Read(c.OpenFile("表格|*.csv;*.txt", "名称, 宽, 高, 数量"))) { if (r.Length < 3 || !Csv.Num(r[1].Trim(), out double w) || !Csv.Num(r[2].Trim(), out double h) || w <= 0 || h <= 0) continue; int n = r.Length > 3 && Csv.Num(r[3].Trim(), out double q) ? Math.Max(1, (int)q) : 1; for (int i = 0; i < n; i++) ps.Add(new NestMath.Part { Name = r[0].Trim(), W = w, H = h }); }
        if (ps.Count == 0) throw new KitException("没有读到板件尺寸。"); if (ps.Count > 5000) throw new KitException($"有 {ps.Count} 块，太多了，请按材料分批排。"); var a = new Ask(Title, $"{ps.Count} 块，合计 {ps.Sum(p => p.W * p.H) / 1e6:0.0} m²。{(bad > 0 ? bad + " 个构件没有平面，跳过了。" : "")}不同材料、厚度请分开排。", "panel-nest").Num("w", "整板宽 mm", 2440, 100, 20000).Num("h", "整板高 mm", 1220, 100, 20000).Num("k", "锯缝 mm", 3, 0, 50).Num("t", "整板修边 mm", 0, 0, 200).Num("add", "每块四边各加 mm（磨边、余量）", 0, -20, 100).Bool("turn", "可以旋转 90°（有纹理的不要勾）", true).Num("price", "每张整板价格（0 = 不算）", 0, 0).Bool("draw", "画排料图（绘图视图）", true).Num("sc", "图比例 1:", 50, 5, 500);
        List<NestMath.Part> Pt() => ps.Select(p => new NestMath.Part { Name = p.Name, W = p.W + 2 * a.N("add"), H = p.H + 2 * a.N("add"), Turn = a.B("turn") }).ToList(); if (ps.Count <= 400) a.Preview(_ => { var q = Pt(); var (b, l) = NestMath.Run(q, a.N("w"), a.N("h"), a.N("k"), a.N("t")); var s = new Scene { View = "top" }; for (int i = 0; i < Math.Min(6, b.Count); i++) { double ox = i % 2 * (a.N("w") + 200), oy = -(i / 2) * (a.N("h") + 200); s.Box(Scene.Wood, ox, oy, 0, ox + b[i].W, oy + b[i].H, 10); foreach (var p in b[i].Puts) s.Box(p.Turned ? Scene.Rebar2 : Scene.Glass, ox + p.X, oy + p.Y, 10, ox + p.X + p.W, oy + p.Y + p.H, 30); } s.Note = $"用 {b.Count} 张，只画前 {Math.Min(6, b.Count)} 张。" + (l.Count > 0 ? $"{l.Count} 块比整板大。" : ""); return s; }); if (!a.Show()) return;
        var pt = Pt(); var (bs, left) = NestMath.Run(pt, a.N("w"), a.N("h"), a.N("k"), a.N("t")); if (bs.Count == 0) throw new KitException("所有板件都比整板大。"); double use = bs.Sum(b => b.Puts.Sum(p => p.W * p.H)) / (bs.Count * a.N("w") * a.N("h")); if (a.B("draw")) c.Tx(Title, () => Draw(c, bs, pt, a.N("sc")));
        var heads = new[] { "整板", "块数", "利用率 %", "板件" }; var rows = bs.Select((b, i) => new object[] { i + 1, b.Puts.Count, Math.Round(b.Used * 100, 1), string.Join("，", b.Puts.Select(p => $"{pt[p.I].Name}({p.W:0}×{p.H:0})")) }).ToList(); Sheet.View(Title, $"用 {bs.Count} 张整板，利用率 {use * 100:0.0}%。" + (a.N("price") > 0 ? $"板材费 {bs.Count * a.N("price"):0.##}。" : "") + (left.Count > 0 ? $"\n{left.Count} 块比整板大，没排：" + string.Join("、", left.Take(8).Select(i => pt[i].Name)) : ""), heads, rows, m == 0 ? i => c.Select(bs[i].Puts.Select(p => own[p.I])) : null);
        if (c.SaveFile("Excel|*.xlsx|切割文件 DXF|*.dxf", "排料.xlsx") is { } f) { if (f.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)) File.WriteAllText(f, Dxf(bs, pt), Encoding.ASCII); else Xlsx.Write(f, ("排料", heads, rows), ("切割坐标", new[] { "整板", "板件", "左 mm", "下 mm", "宽 mm", "高 mm", "旋转" }, bs.SelectMany((b, i) => b.Puts.Select(p => new object[] { i + 1, pt[p.I].Name, Math.Round(p.X, 1), Math.Round(p.Y, 1), p.W, p.H, p.Turned ? "是" : "" })))); }
    }

    /// <summary>平面的最小外接矩形（宽、高 mm），按每条直边的方向试。</summary>
    private static (double W, double H) Rect(PlanarFace f)
    {
        var pts = f.EdgeLoops.Cast<EdgeArray>().SelectMany(l => l.Cast<Edge>()).SelectMany(e => e.Tessellate()).ToList(); XYZ n = f.FaceNormal; double best = double.MaxValue; (double, double) r = (0, 0); XYZ up = Math.Abs(n.Z) < 0.99 ? (XYZ.BasisZ - n * n.Z).Normalize() : XYZ.BasisY; var dirs = f.EdgeLoops.Cast<EdgeArray>().SelectMany(l => l.Cast<Edge>()).Select(e => e.AsCurve()).OfType<Line>().Select(l => l.Direction).Concat(new[] { up }).Take(60);
        foreach (var u in dirs) { XYZ v = n.CrossProduct(u); double w = pts.Max(p => p.DotProduct(u)) - pts.Min(p => p.DotProduct(u)), h = pts.Max(p => p.DotProduct(v)) - pts.Min(p => p.DotProduct(v)); if (w * h < best * 0.9999) { best = w * h; r = Math.Abs(u.DotProduct(up)) > 0.7 ? (h, w) : (w, h); } } return (r.Item1 * K.Mm, r.Item2 * K.Mm);
    }
    private static void Draw(Ctx c, List<NestMath.Board> bs, List<NestMath.Part> pt, double scale)
    {
        var v = K.Drafting(c.Doc, "排料图 " + DateTime.Now.ToString("MMdd-HHmm"), (int)scale); var pen = new Pen(v); int col = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(bs.Count))); double gx = 300, gy = 12 * scale; var g = bs.Select((b, i) => (b, i)).ToList(); foreach (var (b, i) in g.Take(200)) { double ox = i % col * (b.W + gx), oy = -(i / col) * (b.H + gy); pen.Rect(ox, oy, ox + b.W, oy + b.H, true); pen.Text(ox, oy + b.H + 6 * scale, $"第 {i + 1} 张  {b.W:0}×{b.H:0}  利用率 {b.Used * 100:0.0}%"); foreach (var p in b.Puts) { pen.Rect(ox + p.X, oy + p.Y, ox + p.X + p.W, oy + p.Y + p.H); if (p.W > 12 * scale && p.H > 8 * scale) pen.Text(ox + p.X + p.W / 2, oy + p.Y + p.H / 2 + 3 * scale, $"{pt[p.I].Name}\n{p.W:0}×{p.H:0}", true); } }
    }
    private static string Dxf(List<NestMath.Board> bs, List<NestMath.Part> pt)
    {
        var s = new StringBuilder("0\nSECTION\n2\nENTITIES\n"); string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); void L(string lay, double a, double b, double x, double y) => s.Append($"0\nLINE\n8\n{lay}\n10\n{F(a)}\n20\n{F(b)}\n11\n{F(x)}\n21\n{F(y)}\n"); void R(string lay, double x, double y, double w, double h) { L(lay, x, y, x + w, y); L(lay, x + w, y, x + w, y + h); L(lay, x + w, y + h, x, y + h); L(lay, x, y + h, x, y); } double oy = 0; foreach (var b in bs) { R("SHEET", 0, oy, b.W, b.H); foreach (var p in b.Puts) { R("CUT", p.X, oy + p.Y, p.W, p.H); s.Append($"0\nTEXT\n8\nNAME\n10\n{F(p.X + 10)}\n20\n{F(oy + p.Y + 10)}\n40\n30\n1\n{string.Concat(pt[p.I].Name.Select(ch => ch < 128 ? ch.ToString() : $"\\U+{(int)ch:X4}"))}\n"); } oy += b.H + 200; } return s.Append("0\nENDSEC\n0\nEOF\n").ToString();
    }
}
