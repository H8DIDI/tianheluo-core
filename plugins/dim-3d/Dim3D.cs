using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>在三维视图里给管线、梁标长度，或者点两个面标距离。标不上真尺寸时用文字代替。</summary>
public class Dim3DCommand : KitCommand
{
    protected override string Title => "三维视图标尺寸";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not View3D { IsPerspective: false } v || v.IsTemplate) throw new KitException("请先切换到一个正交的三维视图。"); int m = Menu.Show(Title, "三维里标尺寸要先有工作平面，插件会自动设好。视图没有锁定时会先锁定，这样转动视图不会乱。", "给选中的管线、梁标长度", "点两个平行的面，标距离", "在构件旁边写尺寸文字（长×宽×高、管径、标高）", "解除视图锁定"); if (m < 0) return;
        if (m == 3) { c.Tx(Title, () => { if (v.IsLocked) v.Unlock(); }); c.Done("已解除锁定。"); return; } if (!v.IsLocked) { c.Tx("锁定视图", () => { if (v.Name.StartsWith("{")) { string n = "三维标注"; var used = new HashSet<string>(c.All<View>().Select(x => x.Name)); string q = n; for (int i = 2; used.Contains(q); i++) q = $"{n} ({i})"; v.Name = q; } v.SaveOrientationAndLock(); }); }
        XYZ look = v.ViewDirection; if (m == 1)
        {
            var r1 = c.PickFace("点第一个平面"); var r2 = c.PickFace("点第二个平行的平面"); PlanarFace F(Reference r) => d.GetElement(r).GetGeometryObjectFromReference(r) as PlanarFace ?? throw new KitException("要点平的面。"); var f1 = F(r1); var f2 = F(r2); XYZ N(Reference r, PlanarFace f) => d.GetElement(r) is FamilyInstance fi && fi.GetTransform() is { } t && !f.FaceNormal.IsAlmostEqualTo(XYZ.Zero) && Math.Abs((r.GlobalPoint - f.Origin).DotProduct(f.FaceNormal)) > 0.01 ? t.OfVector(f.FaceNormal) : f.FaceNormal; XYZ n = N(r1, f1); if (Math.Abs(Math.Abs(n.DotProduct(N(r2, f2))) - 1) > 1e-6) throw new KitException("两个面不平行。"); double g = Math.Abs((r2.GlobalPoint - r1.GlobalPoint).DotProduct(n)); if (g < 0.01) throw new KitException("两个面在同一个平面上。"); XYZ side = Side(n, look); var p = r1.GlobalPoint; Dimension? dm = null; c.Tx(Title, () => { Plane pl = Plane.CreateByNormalAndOrigin(n.CrossProduct(side).Normalize(), p); v.SketchPlane = SketchPlane.Create(d, pl); var ra = new ReferenceArray(); ra.Append(r1); ra.Append(r2); dm = d.Create.NewDimension(v, Line.CreateBound(p, p + n * g), ra); if (dm is null) throw new KitException("Revit 没有标上。"); }); c.Done($"标好了，距离 {g * K.Mm:0} mm。"); return;
        }
        if (m == 0)
        {
            var es = c.SelectedOrPick(e => K.CurveOf(e) is Line && e.Category?.CategoryType == CategoryType.Model, "直的管线或梁"); var a = new Ask(Title, $"{es.Count} 个构件。", "dim-3d-0").Num("o", "尺寸线离构件 mm", 400, 0, 20000).Num("min", "短于多少的不标 mm", 300, 0, 100000).Bool("tx", "标不上的改用文字写长度", true); if (!a.Show()) return; int txt = 0; (int Ok, List<string> Fail) r = (0, new List<string>()); var tt = d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType);
            c.Tx(Title, () => r = c.Each(es.Where(e => K.CurveOf(e)!.Length >= K.Ft(a.N("min"))), K.Label, e =>
            {
                var ln = (Line)K.CurveOf(e)!; XYZ u = ln.Direction, s = Side(u, look), mid = ln.Evaluate(0.5, true) + s * K.Ft(a.N("o")); var refs = new ReferenceArray(); foreach (var g in Lines(e, new Options { ComputeReferences = true, IncludeNonVisibleObjects = true, View = v })) if (Math.Abs(Math.Abs(g.Direction.DotProduct(u)) - 1) < 1e-6 && Math.Abs(g.Length - ln.Length) < 0.01 && g.GetEndPointReference(0) is { } p0 && g.GetEndPointReference(1) is { } p1) { refs.Append(p0); refs.Append(p1); break; }
                using (var st = new SubTransaction(d)) { st.Start(); try { if (refs.Size == 2) { v.SketchPlane = SketchPlane.Create(d, Plane.CreateByNormalAndOrigin(u.CrossProduct(s).Normalize(), mid)); if (d.Create.NewDimension(v, Line.CreateBound(mid - u, mid + u), refs) != null) { st.Commit(); return; } } } catch (Autodesk.Revit.Exceptions.ApplicationException) { } st.RollBack(); } if (!a.B("tx")) throw new KitException("Revit 不给这个构件标三维尺寸"); TextNote.Create(d, v.Id, mid, $"L={ln.Length * K.Mm:0}", new TextNoteOptions(tt) { HorizontalAlignment = HorizontalTextAlignment.Center }); txt++;
            })); c.Done($"标了 {r.Ok} 个" + (txt > 0 ? $"，其中 {txt} 个用文字代替（文字不会跟着构件变）" : "") + "。", r.Fail); return;
        }
        {
            var es = c.SelectedOrPick(e => e.Category is { CategoryType: CategoryType.Model } && e.get_BoundingBox(null) != null, "构件"); var a = new Ask(Title, $"{es.Count} 个构件，每个写一条文字。文字是写死的，构件改了要重写。", "dim-3d-2").Checks("w", "写什么", new[] { "外包尺寸 长×宽×高", "管径或截面尺寸", "长度", "底标高", "顶标高", "中心标高（管线）" }, true, 6).Text("pre", "标高前缀", "EL "); if (!a.Show()) return; var w = a.L("w"); var tt = d.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType); (int Ok, List<string> Fail) r = (0, new List<string>()); string El(double z) { string s = (z * K.Mm / 1000).ToString("0.000"); return z >= 0 ? "+" + s : s; }
            c.Tx(Title, () => r = c.Each(es, K.Label, e => { var b = e.get_BoundingBox(null); var l = new List<string>(); var k = K.CurveOf(e); if (w.Contains(0) && k is null) l.Add($"{(b.Max.X - b.Min.X) * K.Mm:0}×{(b.Max.Y - b.Min.Y) * K.Mm:0}×{(b.Max.Z - b.Min.Z) * K.Mm:0}"); if (w.Contains(1) && Mep.SizeText(e) is { Length: > 0 } sz) l.Add(sz); if (w.Contains(2) && k != null) l.Add($"L={k.Length * K.Mm:0}"); if (w.Contains(3)) l.Add("底 " + a.S("pre") + El(b.Min.Z)); if (w.Contains(4)) l.Add("顶 " + a.S("pre") + El(b.Max.Z)); if (w.Contains(5) && k != null) l.Add("中 " + a.S("pre") + El(k.Evaluate(0.5, true).Z)); if (l.Count == 0) throw new KitException("没有能写的内容"); TextNote.Create(d, v.Id, (b.Min + b.Max) / 2 + XYZ.BasisZ * ((b.Max.Z - b.Min.Z) / 2 + 0.3), string.Join("\r", l), new TextNoteOptions(tt) { HorizontalAlignment = HorizontalTextAlignment.Center }); })); c.Done($"写了 {r.Ok} 条。标高相对项目零点。", r.Fail);
        }
    }

    /// <summary>垂直于 u、在屏幕上看着最开的方向。</summary>
    private static XYZ Side(XYZ u, XYZ look) { XYZ s = u.CrossProduct(look); if (s.GetLength() < 0.2) return Math.Abs(u.Z) > 0.9 ? XYZ.BasisX : XYZ.BasisZ; if (Math.Abs(u.Z) > 0.99) return s.Normalize(); XYZ up = XYZ.BasisZ - u * u.Z, ho = u.CrossProduct(XYZ.BasisZ).Normalize(); s = s.Normalize(); if (up.GetLength() > 0.01) up = up.Normalize(); return Math.Abs(up.DotProduct(s)) >= Math.Abs(ho.DotProduct(s)) ? up : ho * Math.Sign(ho.DotProduct(s) == 0 ? 1 : ho.DotProduct(s)); }
    private static IEnumerable<Line> Lines(Element e, Options o) { IEnumerable<Line> W(GeometryElement? g) { if (g is null) yield break; foreach (var x in g) if (x is Line l) yield return l; else if (x is GeometryInstance i) foreach (var y in W(i.GetInstanceGeometry())) yield return y; } return W(e.get_Geometry(o)); }
}
