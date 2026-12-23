using Autodesk.Revit.DB;
using KaifaTools.AnnoClash;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>找出视图和图纸里互相压住的文字、标记、尺寸数字。</summary>
public class AnnoClashCommand : KitCommand
{
    protected override string Title => "标注压叠检查";
    private sealed class It { public Element E = null!; public string Kind = "", Text = ""; public BoxMath.Box B; }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var a = new Ask(Title, "只看文字部分，引线和尺寸线不算。图纸会连同上面的视图一起查。", "anno-clash").Choice("r", "范围", new[] { "当前视图", "选中的视图、图纸", "全部图纸和图纸上的视图" }).Checks("k", "查哪些", new[] { "文字注释", "标记", "尺寸数字" }, true, 3).Num("t", "压住多深才算 mm（图纸上）", 0.5, 0, 20).Bool("mark", "在图上用红色圆圈标出来", false); if (!a.Show()) return; var ks = a.L("k"); var vs = new List<View>(); void Add(View v) { if (v is ViewSheet s) { vs.Add(v); foreach (var i in s.GetAllPlacedViews()) if (d.GetElement(i) is View x && x is not ViewSchedule) vs.Add(x); } else if (!v.IsTemplate && v is not ViewSchedule) vs.Add(v); } if (a.I("r") == 0) Add(c.View); else if (a.I("r") == 1) { foreach (var v in c.Selected(e => e is View).Cast<View>()) Add(v); if (vs.Count == 0) throw new KitException("先在项目浏览器里选中视图或图纸。"); } else foreach (var s in c.All<ViewSheet>().Where(s => !s.IsPlaceholder)) Add(s); vs = vs.GroupBy(v => v.Id.V()).Select(g => g.First()).ToList();
        var res = new List<(View V, It A, It B, double D)>(); Shot.Temp(c, () =>
        {
            // 标记的外框包括引线，先在临时事务里关掉引线再量，量完整组撤回
            c.Tx("量标记", () => { foreach (var v in vs) if (ks.Contains(1)) foreach (var t in new FilteredElementCollector(d, v.Id).OfClass(typeof(IndependentTag)).Cast<IndependentTag>()) if (t.HasLeader) try { var h = t.TagHeadPosition; t.HasLeader = false; t.TagHeadPosition = h; } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }); foreach (var v in vs) { var l = Items(v, ks); foreach (var (i, j, dp) in BoxMath.Pairs(l.Select(x => x.B).ToList(), a.N("t"))) res.Add((v, l[i], l[j], dp)); }
        }); if (res.Count == 0) { c.Say($"查了 {vs.Count} 个视图，没有压叠。"); return; }
        if (a.B("mark")) c.Tx(Title, () => { var red = new OverrideGraphicSettings(); red.SetProjectionLineColor(new Color(220, 30, 30)); red.SetProjectionLineWeight(5); foreach (var g in res.GroupBy(x => x.V.Id.V())) { var v = g.First().V; double k = v.Scale > 0 && v is not ViewSheet ? v.Scale : 1; foreach (var x in g) { P2 m = (x.A.B.C + x.B.B.C) * (0.5 * k / K.Mm); XYZ o = v.Origin + v.RightDirection * (m.X - v.Origin.DotProduct(v.RightDirection)) + v.UpDirection * (m.Y - v.Origin.DotProduct(v.UpDirection)); var q = d.Create.NewDetailCurve(v, Arc.Create(o, K.Ft(6 * k), 0, Math.PI * 2, v.RightDirection, v.UpDirection)); v.SetElementOverrides(q.Id, red); } } });
        Sheet.View(Title, $"{vs.Count} 个视图里有 {res.Count} 处压叠，按压得深的排前面。双击定位。", new[] { "视图", "第一个", "内容", "第二个", "内容", "压住 mm" }, res.Select(x => new object[] { x.V is ViewSheet s ? s.SheetNumber + " " + s.Name : x.V.Name, x.A.Kind, x.A.Text, x.B.Kind, x.B.Text, Math.Round(x.D, 1) }).ToList(), i => { c.Ui.RequestViewChange(res[i].V); c.Select(new[] { res[i].A.E.Id, res[i].B.E.Id }); });
    }

    /// <summary>视图里的文字框，坐标换算成图纸上的毫米。</summary>
    private static List<It> Items(View v, List<int> ks)
    {
        var d = v.Document; double k = v is ViewSheet || v.Scale <= 0 ? 1 : v.Scale, q = K.Mm / k; XYZ rx = v.RightDirection, uy = v.UpDirection; P2 P(XYZ p) => new P2(p.DotProduct(rx) * q, p.DotProduct(uy) * q); P2 D(XYZ p) { var u = new P2(p.DotProduct(rx), p.DotProduct(uy)); return u.Len > 1e-6 ? u.Unit() : new P2(1, 0); } var l = new List<It>(); string One(string s) => (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (ks.Contains(0)) foreach (var t in new FilteredElementCollector(d, v.Id).OfClass(typeof(TextNote)).Cast<TextNote>()) { double w = t.Width * K.Mm, h = t.Height * K.Mm; if (w <= 0 || h <= 0) continue; P2 u = D(t.BaseDirection), o = P(t.Coord); double dx = t.HorizontalAlignment switch { HorizontalTextAlignment.Left => w / 2, HorizontalTextAlignment.Right => -w / 2, _ => 0 }, dy = t.VerticalAlignment switch { VerticalTextAlignment.Top => -h / 2, VerticalTextAlignment.Bottom => h / 2, _ => 0 }; l.Add(new It { E = t, Kind = "文字", Text = One(t.Text), B = new BoxMath.Box(o + u * dx + u.Left * dy, u, w * 0.96, h * 0.8) }); }
        if (ks.Contains(1)) foreach (var t in new FilteredElementCollector(d, v.Id).WhereElementIsNotElementType().Where(e => e is IndependentTag or SpatialElementTag)) { if (t.get_BoundingBox(v) is not { } b) continue; P2 a = P(b.Min), z = P(b.Max); double w = Math.Abs(z.X - a.X), h = Math.Abs(z.Y - a.Y); if (w < 0.1 || h < 0.1) continue; l.Add(new It { E = t, Kind = "标记", Text = t is IndependentTag it ? Safe(it) : t.Name, B = new BoxMath.Box((a + z) * 0.5, new P2(1, 0), w * 0.94, h * 0.9) }); }
        if (ks.Contains(2)) foreach (var m in new FilteredElementCollector(d, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>()) { if (m.Curve is not Line ln) continue; double h = (d.GetElement(m.GetTypeId())?.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? K.Ft(2.5)) * K.Mm; P2 u = D(ln.Direction); void One2(string? s, XYZ? p) { if (string.IsNullOrEmpty(s) || p is null) return; double w = s!.Sum(ch => ch > 255 ? 1.0 : 0.58) * h; l.Add(new It { E = m, Kind = "尺寸", Text = s!, B = new BoxMath.Box(P(p), u, w, h) }); } try { if (m.NumberOfSegments <= 1) One2(m.ValueOverride is { Length: > 0 } o ? o : m.ValueString, Mid(m.TextPosition, u, h, rx, uy, q)); else foreach (DimensionSegment g in m.Segments) One2(g.ValueOverride is { Length: > 0 } o ? o : g.ValueString, Mid(g.TextPosition, u, h, rx, uy, q)); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } }
        return l;
    }
    /// <summary>尺寸的文字位置在字的底边中点，往上挪半个字高。</summary>
    private static XYZ Mid(XYZ p, P2 u, double h, XYZ rx, XYZ uy, double q) { P2 n = u.Left; if (n.Y < -1e-6 || Math.Abs(n.Y) < 1e-6 && n.X > 0) n = n * -1; return p + (rx * n.X + uy * n.Y) * (h / 2 / q); }
    private static string Safe(IndependentTag t) { try { return t.TagText.Replace('\n', ' ').Replace('\r', ' '); } catch (Autodesk.Revit.Exceptions.ApplicationException) { return ""; } }
}
