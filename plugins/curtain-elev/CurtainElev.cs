using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>幕墙：每面墙一张正立面，嵌板按尺寸分型编号，出嵌板表。</summary>
public class CurtainElevCommand : KitCommand
{
    protected override string Title => "幕墙立面与嵌板编号";
    private sealed class P { public Element E = null!; public double W, H, X, Z, Area; public string Type = "", No = ""; public XYZ At = XYZ.Zero; public bool Rect; }

    internal override void Run(Ctx c)
    {
        var d = c.Doc; var ws = c.SelectedOrPick(e => e is Wall { CurtainGrid: not null }, "幕墙").Cast<Wall>().ToList(); var a = new Ask(Title, $"{ws.Count} 面幕墙。尺寸和类型都一样的嵌板算一种，编一个号。", "curtain-elev").Bool("el", "每面幕墙建一张正立面（剖面视图）", true).Num("sc", "视图比例 1:", 50, 1, 500).Num("pad", "四周多留 mm", 800, 0, 10000).Text("pre", "嵌板编号前缀", "CP-").Num("tol", "尺寸相差多少以内算一样 mm", 1, 0.1, 100).Bool("num", "把编号写进嵌板的「标记」", true).Bool("tx", "在立面上写编号", true).Bool("dim", "标网格尺寸", true).Bool("each", "每面幕墙单独编号（不勾就全部一起分型）", false); if (!a.Show()) return;
        var all = new List<(Wall W, List<P> Ps)>(); foreach (var w in ws) { if (((LocationCurve)w.Location).Curve is not Line) { all.Add((w, Panels(w, null))); continue; } all.Add((w, Panels(w, Dir(w)))); }
        double tol = a.N("tol"); int n = 0; string Key(P p) => $"{p.Type}|{Math.Round(p.W / tol)}|{Math.Round(p.H / tol)}|{(p.Rect ? "" : Math.Round(p.Area, 3).ToString())}"; void Number(IEnumerable<P> ps) { foreach (var g in ps.GroupBy(Key).OrderByDescending(g => g.Count())) { string s = a.S("pre") + (++n).ToString("00"); foreach (var p in g) p.No = s; } } if (a.B("each")) foreach (var x in all) Number(x.Ps); else Number(all.SelectMany(x => x.Ps)); if (n == 0) throw new KitException("这些幕墙里没有嵌板。");
        var bad = new List<string>(); View? last = null; int nv = 0; c.Tx(Title, () =>
        {
            if (a.B("num")) { int f = all.SelectMany(x => x.Ps).Count(p => !p.E.Set(BuiltInParameter.ALL_MODEL_MARK, p.No)); if (f > 0) bad.Add($"{f} 块嵌板的「标记」写不进去"); } if (!a.B("el")) return; var vt = d.GetElement(d.GetDefaultElementTypeId(ElementTypeGroup.ViewTypeSection)) as ViewFamilyType ?? c.All<ViewFamilyType>().FirstOrDefault(v => v.ViewFamily == ViewFamily.Section) ?? throw new KitException("项目里没有剖面视图类型。");
            foreach (var (w, ps) in all)
            {
                if (((LocationCurve)w.Location).Curve is not Line ln) { bad.Add($"{K.Label(w)}：弧形幕墙没有建立面，只编了号"); continue; } XYZ ext = w.Orientation.Flat().Normalize(), right = XYZ.BasisZ.CrossProduct(ext).Normalize(); var bb = w.get_BoundingBox(null); double pad = K.Ft(a.N("pad")), z0 = bb.Min.Z, z1 = bb.Max.Z; XYZ mid = ln.Evaluate(0.5, true).At((z0 + z1) / 2); var t = Transform.Identity; t.BasisX = right; t.BasisY = XYZ.BasisZ; t.BasisZ = ext; t.Origin = mid + ext * K.Ft(1000); double hw = ln.Length / 2 + pad, hh = (z1 - z0) / 2 + pad; var box = new BoundingBoxXYZ { Transform = t, Min = new XYZ(-hw, -hh, -K.Ft(1600)), Max = new XYZ(hw, hh, 0) };
                var v = ViewSection.CreateSection(d, vt.Id, box); v.Scale = (int)a.N("sc"); string nm = "幕墙立面 " + (w.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString() is { Length: > 0 } mk ? mk : w.Id.V().ToString()); var used = new HashSet<string>(c.All<View>().Select(x => x.Name)); string q = nm; for (int i = 2; used.Contains(q); i++) q = $"{nm} ({i})"; try { v.Name = q; } catch (Autodesk.Revit.Exceptions.ArgumentException) { bad.Add($"{K.Label(w)}：立面名称含有不能用的符号，用了默认名"); } nv++; last = v; d.Regenerate();
                if (a.B("tx")) { var tt = d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType); foreach (var p in ps) TextNote.Create(d, v.Id, p.At + ext * K.Ft(300), p.No, new TextNoteOptions(tt) { HorizontalAlignment = HorizontalTextAlignment.Center }); }
                if (a.B("dim")) { double g = K.Ft(6 * a.N("sc")); Dim(d, v, w, true, mid + XYZ.BasisZ * ((z1 - z0) / 2 + g), right, bad); Dim(d, v, w, false, mid - right * (ln.Length / 2 + g), XYZ.BasisZ, bad); }
            }
        }); if (last != null) c.Ui.ActiveView = last;
        var gs = all.SelectMany(x => x.Ps).GroupBy(p => p.No).OrderBy(g => g.Key, StringComparer.Ordinal).ToList(); var hd = new[] { "编号", "嵌板类型", "宽 mm", "高 mm", "块数", "单块 m²", "合计 m²", "备注" }; var rows = gs.Select(g => { var p = g.First(); return new object[] { g.Key, p.Type, Math.Round(p.W, 1), Math.Round(p.H, 1), g.Count(), Math.Round(p.Area, 3), Math.Round(g.Sum(x => x.Area), 2), p.Rect ? "" : "异形，宽高是外包尺寸" }; }).ToList(); Sheet.View(Title, $"{gs.Sum(g => g.Count())} 块嵌板分成 {gs.Count} 种，建了 {nv} 张立面。" + (bad.Count > 0 ? "\n" + string.Join("\n", bad.Distinct().Take(6)) : ""), hd, rows, i => c.Select(gs[i].Select(p => p.E.Id))); if (c.SaveFile("Excel|*.xlsx", "幕墙嵌板表.xlsx") is { } fn) Xlsx.Write(fn, ("嵌板", hd, rows));
    }

    private static XYZ Dir(Wall w) => XYZ.BasisZ.CrossProduct(w.Orientation.Flat().Normalize()).Normalize();
    private static List<P> Panels(Wall w, XYZ? right)
    {
        var l = new List<P>(); foreach (var id in w.CurtainGrid.GetPanelIds()) { if (w.Document.GetElement(id) is not { } e) continue; if (K.TypeName(e) is var tn && (tn.Contains("空") || tn.IndexOf("empty", StringComparison.OrdinalIgnoreCase) >= 0)) continue; var pts = K.Solids(e).SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(x => x.Tessellate()).ToList(); if (pts.Count == 0) continue; XYZ r = right ?? (e is FamilyInstance fi ? fi.HandOrientation : XYZ.BasisX); double x0 = pts.Min(p => p.DotProduct(r)), x1 = pts.Max(p => p.DotProduct(r)), z0 = pts.Min(p => p.Z), z1 = pts.Max(p => p.Z), ar = e.Num(BuiltInParameter.HOST_AREA_COMPUTED) * U.M2, wd = (x1 - x0) * K.Mm, h = (z1 - z0) * K.Mm; var o = pts.Aggregate(XYZ.Zero, (s, p) => s + p) / pts.Count; if (ar <= 0) ar = wd * h / 1e6; l.Add(new P { E = e, Type = tn, W = wd, H = h, X = x0, Z = z0, Area = ar, At = o + r * ((x0 + x1) / 2 - o.DotProduct(r)) + XYZ.BasisZ * ((z0 + z1) / 2 - o.Z), Rect = Math.Abs(ar - wd * h / 1e6) < 0.02 * ar + 0.005 }); }
        return l.OrderByDescending(p => Math.Round(p.Z * 10)).ThenBy(p => p.X).ToList();
    }
    /// <summary>用网格线自己的引用标一串尺寸；不够两条或 Revit 不认时记一句。</summary>
    private static void Dim(Document d, View v, Wall w, bool vert, XYZ at, XYZ dir, List<string> bad)
    {
        var o = new Options { ComputeReferences = true, View = v, IncludeNonVisibleObjects = true }; var ra = new ReferenceArray(); var ids = vert ? w.CurtainGrid.GetVGridLineIds() : w.CurtainGrid.GetUGridLineIds(); foreach (var id in ids) if (d.GetElement(id) is CurtainGridLine g && g.get_Geometry(o)?.OfType<Line>().FirstOrDefault(x => x.Reference != null)?.Reference is { } r) ra.Append(r);
        if (ra.Size < 2) { bad.Add($"{K.Label(w)}：{(vert ? "竖向" : "横向")}网格线不到两条能标注的，没有标尺寸"); return; } try { d.Create.NewDimension(v, Line.CreateBound(at - dir, at + dir), ra); } catch (Autodesk.Revit.Exceptions.ApplicationException) { bad.Add($"{K.Label(w)}：{(vert ? "竖向" : "横向")}尺寸 Revit 没有标上，请手工补"); }
    }
}
