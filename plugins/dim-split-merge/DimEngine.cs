using Autodesk.Revit.DB;

namespace KaifaTools.DimSplitMerge;

/// <summary>读出来的一条尺寸：参照、每段位置和文字。位置统一投到 Base 起点、Dir 方向上。</summary>
internal sealed class DimInfo
{
    public Dimension Dim = null!;
    public XYZ Base = XYZ.Zero, Dir = XYZ.BasisX;
    public List<Seg> Segs = new List<Seg>();
    public List<Reference> Refs = new List<Reference>();
    public List<double> Marks = new List<double>();
}

internal sealed class DimException : Exception { public DimException(string m) : base(m) { } }

internal static class DimEngine
{
    /// <summary>检查这条尺寸能不能处理；能处理返回 null，否则返回原因。</summary>
    public static string? WhyNot(Dimension d)
    {
        if (d is SpotDimension || d.DimensionShape != DimensionShape.Linear || d.Curve is not Line) return "不是直线尺寸";
        try { if (d.FamilyLabel is not null) return "带族参数标签"; } catch (Exception) { }
        try { if (d.AreSegmentsEqual) return "有等分约束"; } catch (Exception) { }
        try { if (d.IsLocked) return "有锁定约束"; } catch (Exception) { }
        foreach (DimensionSegment s in d.Segments) try { if (s.IsLocked) return "有锁定约束"; } catch (Exception) { }
        if (d.GroupId != ElementId.InvalidElementId) return "在组里";
        return null;
    }

    public static DimInfo Read(Dimension d, XYZ? origin = null, XYZ? dir = null)
    {
        var line = (Line)d.Curve;
        var info = new DimInfo { Dim = d, Base = origin ?? line.Origin, Dir = dir ?? line.Direction };
        if (d.Segments.Size > 0) foreach (DimensionSegment s in d.Segments) info.Segs.Add(MakeSeg(info, s.Origin, s.Value, new[] { s.Prefix, s.Suffix, s.Above, s.Below, s.ValueOverride }));
        else info.Segs.Add(MakeSeg(info, d.Origin, d.Value, new[] { d.Prefix, d.Suffix, d.Above, d.Below, d.ValueOverride }));
        info.Segs.Sort((a, b) => a.A.CompareTo(b.A));
        info.Marks = DimMath.Marks(info.Segs);
        foreach (Reference r in d.References) info.Refs.Add(Usable(d.Document, r));
        return info;
    }

    private static Seg MakeSeg(DimInfo i, XYZ mid, double? value, string?[] texts)
    {
        if (value is null) throw new DimException("读不到尺寸数值");
        double m = (mid - i.Base).DotProduct(i.Dir), h = Math.Abs(value.Value) / 2;
        return new Seg { A = m - h, B = m + h, Texts = texts.Select(t => t ?? "").ToArray() };
    }

    /// <summary>尺寸里取出来的轴网、标高、参照平面的参照不能直接拿去新建尺寸，要从图元重新取。</summary>
    private static Reference Usable(Document doc, Reference r)
    {
        if (r.LinkedElementId != ElementId.InvalidElementId) return r;
        switch (doc.GetElement(r.ElementId))
        {
            case Grid g: return new Reference(g);
            case Level l: return new Reference(l);
            case ReferencePlane p: return p.GetReference();
            default: return r;
        }
    }

    // ───────────── 建尺寸 ─────────────

    private static Dimension Create(DimInfo like, IEnumerable<Reference> refs, double a, double b, XYZ shift)
    {
        var arr = new ReferenceArray();
        foreach (var r in refs) arr.Append(r);
        if (b - a < 0.01) b = a + 1;
        var line = Line.CreateBound(like.Base + like.Dir * a + shift, like.Base + like.Dir * b + shift);
        var doc = like.Dim.Document;
        var d = doc.Create.NewDimension(like.Dim.View, line, arr, like.Dim.DimensionType) ?? throw new DimException("Revit 没有生成新尺寸");
        return d;
    }

    /// <summary>每个参照在尺寸线上的位置（和 info.Refs 一一对应）。两个参照时顺序无所谓，按原样返回。</summary>
    private static double[] Positions(DimInfo info)
    {
        if (info.Refs.Count != info.Marks.Count) throw new DimException("界线数量和参照数量对不上");
        if (info.Refs.Count == 2) return new[] { info.Marks[0], info.Marks[1] };
        var doc = info.Dim.Document;
        using var st = new SubTransaction(doc);
        st.Start();
        try
        {
            var tmp = new List<Dimension>();
            for (int i = 1; i < info.Refs.Count; i++) tmp.Add(Create(info, new[] { info.Refs[0], info.Refs[i] }, info.Marks[0], info.Marks[info.Marks.Count - 1], XYZ.Zero));
            doc.Regenerate();
            var mids = tmp.Select(d => (d.Origin - info.Base).DotProduct(info.Dir)).ToList();
            return DimMath.Solve(mids, info.Marks) ?? throw new DimException("分不清每条界线对应哪个参照");
        }
        finally { st.RollBack(); }
    }

    /// <summary>新建一条尺寸，核对界线位置，再把重合段的文字带过去。</summary>
    private static Dimension CreateChecked(DimInfo like, IEnumerable<Reference> refs, IList<double> want, IEnumerable<Seg> texts, XYZ shift)
    {
        var d = Create(like, refs, want[0], want[want.Count - 1], shift);
        like.Dim.Document.Regenerate();
        var got = Read(d, like.Base, like.Dir);
        if (!DimMath.SameMarks(got.Marks, want)) throw new DimException("新尺寸的数值和原来对不上");
        var src = texts.ToList();
        if (d.Segments.Size > 0)
            foreach (DimensionSegment s in d.Segments)
            {
                var g = MakeSeg(got, s.Origin, s.Value, new string?[5]);
                if (DimMath.Match(src, g.A, g.B) is { } m) SetTexts(m.Texts, t => s.Prefix = t, t => s.Suffix = t, t => s.Above = t, t => s.Below = t, t => s.ValueOverride = t);
            }
        else if (DimMath.Match(src, got.Marks[0], got.Marks[1]) is { } m) SetTexts(m.Texts, t => d.Prefix = t, t => d.Suffix = t, t => d.Above = t, t => d.Below = t, t => d.ValueOverride = t);
        return d;
    }

    private static void SetTexts(string[] t, params Action<string>[] set)
    {
        for (int i = 0; i < set.Length; i++) if (t[i].Length > 0) set[i](t[i]);
    }

    // ───────────── 四个动作（都要在事务里调用，失败抛异常，由外面回滚子事务） ─────────────

    /// <summary>全部拆成单段。返回新尺寸条数。</summary>
    public static List<ElementId> SplitAll(Dimension d)
    {
        var info = Read(d);
        if (info.Marks.Count < 3) throw new DimException("只有一段，不用拆");
        var order = Ordered(info);
        var made = new List<ElementId>();
        for (int i = 0; i + 1 < order.Count; i++) made.Add(CreateChecked(info, new[] { order[i], order[i + 1] }, new[] { info.Marks[i], info.Marks[i + 1] }, info.Segs, XYZ.Zero).Id);
        d.Document.Delete(d.Id);
        return made;
    }

    /// <summary>在离 at 最近的中间界线处断成两条。</summary>
    public static List<ElementId> SplitAt(Dimension d, XYZ at)
    {
        var info = Read(d);
        int k = DimMath.NearestInner(info.Marks, (at - info.Base).DotProduct(info.Dir));
        if (k < 0) throw new DimException("只有一段，不用拆");
        var order = Ordered(info);
        var a = CreateChecked(info, order.Take(k + 1), info.Marks.Take(k + 1).ToList(), info.Segs, XYZ.Zero);
        var b = CreateChecked(info, order.Skip(k), info.Marks.Skip(k).ToList(), info.Segs, XYZ.Zero);
        d.Document.Delete(d.Id);
        return new List<ElementId> { a.Id, b.Id };
    }

    /// <summary>几条平行尺寸合并成一条，放在第一条的位置。</summary>
    public static List<ElementId> Merge(IList<Dimension> dims)
    {
        var first = Read(dims[0]);
        var infos = new List<DimInfo> { first };
        foreach (var d in dims.Skip(1))
        {
            var dir = ((Line)d.Curve).Direction;
            if (Math.Abs(dir.DotProduct(first.Dir)) < 1 - 1e-6) throw new DimException("选中的尺寸不平行");
            infos.Add(Read(d, first.Base, first.Dir));
        }
        var segs = infos.SelectMany(i => i.Segs).ToList();
        var want = DimMath.Marks(segs);
        var doc = first.Dim.Document;
        // 同一个参照只留一个；不同参照落在同一位置（比如墙面和饰面）也只能留一个，否则会多出 0 长度的段
        var refs = new List<Reference>();
        var seen = new HashSet<string>();
        var taken = new List<double>();
        foreach (var info in infos)
        {
            // 两个参照的尺寸分不清哪头是哪个，用已经定位的参照试标一次来定
            var pos = info.Refs.Count == 2 ? null : Positions(info);
            for (int i = 0; i < info.Refs.Count; i++)
            {
                if (!seen.Add(info.Refs[i].ConvertToStableRepresentation(doc))) continue;
                if (pos is not null)
                {
                    if (taken.Any(t => Math.Abs(t - pos[i]) < DimMath.Tol * 5)) continue;
                    taken.Add(pos[i]);
                }
                refs.Add(info.Refs[i]);
            }
        }
        if (refs.Count > want.Count) refs = DropCoincident(first, refs, want);
        // 总界线数一致才建；文字：各段原样带过去
        if (refs.Count != want.Count) throw new DimException("有重合的界线分不开，请先手动删掉一条再合并");
        var made = CreateChecked(first, refs, want, segs, XYZ.Zero);
        foreach (var d in dims) doc.Delete(d.Id);
        return new List<ElementId> { made.Id };
    }

    /// <summary>参照比界线位置多时，两两试标，距离为 0 的只留一个。</summary>
    private static List<Reference> DropCoincident(DimInfo like, List<Reference> refs, IList<double> want)
    {
        var doc = like.Dim.Document;
        var keep = new List<Reference>();
        foreach (var r in refs)
        {
            bool dup = false;
            foreach (var k in keep)
            {
                using var st = new SubTransaction(doc);
                st.Start();
                try
                {
                    var t = Create(like, new[] { k, r }, want[0], want[want.Count - 1], XYZ.Zero);
                    doc.Regenerate();
                    dup = t.Value is null || Math.Abs(t.Value.Value) < DimMath.Tol * 5;
                }
                catch (Exception) { dup = true; }      // 重合的两个参照 Revit 不让标尺寸
                finally { st.RollBack(); }
                if (dup) break;
            }
            if (!dup) keep.Add(r);
        }
        return keep;
    }

    /// <summary>加一条总尺寸，放在原尺寸外侧一行的位置；原尺寸不动。side = 点击的那一侧。</summary>
    public static List<ElementId> AddTotal(Dimension d, XYZ side)
    {
        var info = Read(d);
        if (info.Marks.Count < 3) throw new DimException("只有一段，它本身就是总尺寸");
        var order = Ordered(info);
        var normal = info.Dim.View.ViewDirection.CrossProduct(info.Dir).Normalize();
        double s = (side - info.Base).DotProduct(normal) >= 0 ? 1 : -1;
        double paper = d.DimensionType.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? 3.0 / 304.8;
        double gap = Math.Max(paper * 2.5, 7.0 / 304.8) * info.Dim.View.Scale;      // 图面上约 7~8 mm 一行
        var ends = new[] { info.Marks[0], info.Marks[info.Marks.Count - 1] };
        return new List<ElementId> { CreateChecked(info, new[] { order[0], order[order.Count - 1] }, ends, Array.Empty<Seg>(), normal * (s * gap)).Id };
    }

    /// <summary>参照按界线位置从小到大排好。</summary>
    private static List<Reference> Ordered(DimInfo info)
    {
        var pos = Positions(info);
        return Enumerable.Range(0, pos.Length).OrderBy(i => pos[i]).Select(i => info.Refs[i]).ToList();
    }
}
