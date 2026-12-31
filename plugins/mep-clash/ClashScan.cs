using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.MepClash;

/// <summary>
/// 一小段一小段地查，查的时候 Revit 还能动。每个构件先用外框筛，再用 Revit 自带的实体相交判断；接在一起的不算碰撞。只读。
/// </summary>
internal sealed class ClashScan
{
    private static readonly BuiltInCategory[] Lines = { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit, BuiltInCategory.OST_FlexPipeCurves, BuiltInCategory.OST_FlexDuctCurves },
        Fits = { BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_ConduitFitting },
        Gear = { BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_ElectricalEquipment },
        Beams = { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralFoundation },
        Walls = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs };

    private readonly Document _d; private readonly ClashOpt _o; private readonly List<ElementId> _src; private readonly ElementMulticategoryFilter? _cats;
    private readonly List<(RevitLinkInstance L, Document D, Transform T)> _links = new List<(RevitLinkInstance, Document, Transform)>(); private readonly List<Level> _levels;
    private readonly HashSet<string> _seen = new HashSet<string>(); private int _i; private readonly HashSet<ElementId> _bad = new HashSet<ElementId>();
    /// <summary>Revit 算不了相交的构件数。</summary>
    public int Bad => _bad.Count;
    public readonly List<ClashRow> Rows = new List<ClashRow>();
    public int Total => _src.Count; public int At => _i; public bool Full => Rows.Count >= _o.Most; public bool Over => _i >= _src.Count || Full;
    public Document Doc => _d; public IReadOnlyList<ElementId> Sources => _src;

    public ClashScan(Document d, IEnumerable<ElementId> src, ClashOpt o, bool picked)
    {
        _d = d; _o = o; _src = src.Where(i => d.GetElement(i) is { } e && (Takes(e, o) || picked && o.Bank && Straight(e))).Distinct().ToList();
        var cats = new List<BuiltInCategory>(); if (o.Mep) { cats.AddRange(Lines); cats.AddRange(Gear); if (o.Fitting) cats.AddRange(Fits); } if (o.Frame || o.Mep && o.Bank) cats.AddRange(Beams); if (o.Wall) cats.AddRange(Walls);
        _cats = cats.Count > 0 ? new ElementMulticategoryFilter(cats) : null; _levels = new FilteredElementCollector(d).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.ProjectElevation).ToList();
        if (o.Link) foreach (var l in new FilteredElementCollector(d).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()) if (l.GetLinkDocument() is { } ld) _links.Add((l, ld, l.GetTotalTransform()));
    }

    /// <summary>能拿来查的：管线、管件，勾了排管时还有排管。</summary>
    public static bool Takes(Element e, ClashOpt o) => e.Is(Lines) || o.Fitting && e.Is(Fits) || Bank(e, o);
    private static bool Straight(Element e) => e is FamilyInstance { Location: LocationCurve } && e.Is(BuiltInCategory.OST_StructuralFraming);
    /// <summary>排管是用结构框架族做的，和梁只能按名称分。</summary>
    private static bool Bank(Element e, ClashOpt o)
    {
        if (!o.Bank || !Straight(e)) return false; string n = K.TypeName(e);
        return o.Words.Split(new[] { ' ', '，', ',', '、' }, StringSplitOptions.RemoveEmptyEntries).Any(w => n.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    /// <summary>整个模型或一个视图里能查的。</summary>
    public static List<ElementId> All(Document d, View? v, ClashOpt o)
    {
        var cats = Lines.Concat(o.Fitting ? Fits : Array.Empty<BuiltInCategory>()).Concat(o.Bank ? new[] { BuiltInCategory.OST_StructuralFraming } : Array.Empty<BuiltInCategory>()).ToList();
        return (v is null ? new FilteredElementCollector(d) : new FilteredElementCollector(d, v.Id)).WhereElementIsNotElementType().WherePasses(new ElementMulticategoryFilter(cats)).Where(e => Takes(e, o)).Select(e => e.Id).ToList();
    }

    /// <summary>查大约 ms 毫秒，返回新查到的几处。</summary>
    public List<ClashRow> Step(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); int from = Rows.Count;
        while (!Over && sw.ElapsedMilliseconds < ms) { var e = _d.GetElement(_src[_i++]); if (e != null && _cats != null) One(e); }
        return Rows.Skip(from).ToList();
    }

    private void One(Element a)
    {
        if (Size(a, null) is not { } ab) return; double tol = K.Ft(_o.Tol);
        try
        {
            var next = new HashSet<ElementId>(Mep.Next(a).Select(x => x.Id)) { a.Id };
            foreach (var b in new FilteredElementCollector(_d).WhereElementIsNotElementType().WherePasses(_cats).WherePasses(new BoundingBoxIntersectsFilter(Around(ab))).WherePasses(new ElementIntersectsElementFilter(a)))
                if (!next.Contains(b.Id)) Add(a, b, ab, null, null, tol);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { _bad.Add(a.Id); }        // 个别构件 Revit 自己算不了相交
        List<Solid>? solids = null;
        foreach (var (l, ld, t) in _links)
        {
            var back = t.Inverse; var near = new FilteredElementCollector(ld).WhereElementIsNotElementType().WherePasses(_cats).WherePasses(new BoundingBoxIntersectsFilter(Around(Turn(ab, back)))).ToElementIds();
            if (near.Count == 0) continue;
            foreach (var s in solids ??= K.Solids(a, null, ViewDetailLevel.Medium))
                try { foreach (var b in new FilteredElementCollector(ld, near).WherePasses(new ElementIntersectsSolidFilter(SolidUtils.CreateTransformed(s, back)))) Add(a, b, ab, l, t, tol); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { _bad.Add(a.Id); }
        }
    }

    private void Add(Element a, Element b, double[] ab, RevitLinkInstance? link, Transform? t, double tol)
    {
        if (Full) return; var kind = Kind(b); if (kind == "frame" && !_o.Frame || Size(b, t) is not { } bb) return;
        if (!_o.SameSystem && kind == "mep" && link is null && SysName(a) is { Length: > 0 } sa && sa == SysName(b)) return;
        var box = new double[6]; double deep = double.MaxValue; for (int i = 0; i < 3; i++) { box[i] = Math.Max(ab[i], bb[i]); box[i + 3] = Math.Min(ab[i + 3], bb[i + 3]); deep = Math.Min(deep, box[i + 3] - box[i]); }
        if (deep < tol) return;
        var r = new ClashRow { A = a.Id.V(), B = b.Id.V(), LinkId = link?.Id.V() ?? 0, AText = Name(a), BText = Name(b), Kind = kind, Link = link?.GetLinkDocument()?.Title ?? "", Deep = deep * K.Mm, Box = box };
        r.Level = (_levels.LastOrDefault(l => l.ProjectElevation <= box[2] + 0.01) ?? _levels.FirstOrDefault())?.Name ?? "";
        if (_seen.Add(r.Key)) Rows.Add(r);
    }

    private string Kind(Element b) => b.Is(Walls) ? "wall" : b.Is(Beams) && !Bank(b, _o) ? "frame" : "mep";
    private static string SysName(Element e) => e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
    /// <summary>类别 系统 类型 尺寸（编号）。</summary>
    private static string Name(Element e)
    {
        string size = e.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString() ?? "", sys = SysName(e); return string.Join(" ", new[] { e.Category?.Name, sys, e.Name, size }.Where(x => !string.IsNullOrEmpty(x))) + $"（{e.Id.V()}）";
    }

    private static double[]? Size(Element e, Transform? t) { var b = e.get_BoundingBox(null); if (b is null) return null; var r = new[] { b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z }; return t is null ? r : Turn(r, t); }
    private static Outline Around(double[] b) => new Outline(new XYZ(b[0], b[1], b[2]), new XYZ(b[3], b[4], b[5]));
    /// <summary>外框换个坐标系后重新取正。</summary>
    private static double[] Turn(double[] b, Transform t)
    {
        var p = Enumerable.Range(0, 8).Select(i => t.OfPoint(new XYZ(b[(i & 1) * 3], b[1 + (i >> 1 & 1) * 3], b[2 + (i >> 2 & 1) * 3]))).ToList();
        return new[] { p.Min(q => q.X), p.Min(q => q.Y), p.Min(q => q.Z), p.Max(q => q.X), p.Max(q => q.Y), p.Max(q => q.Z) };
    }
}
