using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using KaifaTools.Kit;

namespace KaifaTools.Cleanup;

/// <summary>扫描和执行。</summary>
internal sealed class CleanModel : ICleanModel
{
    private static readonly Guid PurgeRule = new Guid("e8c63650-70b7-435a-9010-ec97660c1bda");      // Revit 自带检查「未使用的族和类型」
    private static readonly HashSet<long> Never = new HashSet<long>(new[]
    {
        BuiltInCategory.OST_Rooms, BuiltInCategory.OST_MEPSpaces, BuiltInCategory.OST_Areas, BuiltInCategory.OST_Levels, BuiltInCategory.OST_Grids, BuiltInCategory.OST_CLines, BuiltInCategory.OST_Viewports,
    }.Select(b => (long)(int)b));

    private readonly UIDocument _ui; private readonly Document _doc;
    public CleanModel(UIDocument ui) { _ui = ui; _doc = ui.Document; }
    public string DocName => _doc.Title;
    public int WarningCount => _doc.GetWarnings().Count;

    // ───────── 扫描（只读） ─────────
    public IEnumerable<string> Scan(CleanRules r, List<Item> into)
    {
        yield return "正在读警告…";
        var groups = new Dictionary<string, List<FailureMessage>>();
        foreach (var w in _doc.GetWarnings())
        {
            string k = w.GetFailureDefinitionId() == BuiltInFailures.OverlapFailures.DuplicateInstances ? "dup" : CleanMath.Classify(w.GetDescriptionText()).Key;
            if (!groups.TryGetValue(k, out var l)) groups[k] = l = new List<FailureMessage>();
            l.Add(w);
        }
        foreach (var k in Kind.All)
            if (groups.TryGetValue(k.Key, out var ws))
            {
                yield return $"正在看「{k.Name}」，{ws.Count} 条警告…";
                into.AddRange(FromWarnings(k, ws, r));
            }

        yield return "正在找没放置的房间和导入的 CAD…";
        foreach (var e in new FilteredElementCollector(_doc).OfClass(typeof(SpatialElement)).Cast<SpatialElement>())
            if (e.Location == null && Free(e)) into.Add(Row("room_none", e));
        foreach (var e in new FilteredElementCollector(_doc).OfClass(typeof(ImportInstance)).Cast<ImportInstance>())
            if (!e.IsLinked && Free(e))
                into.Add(Row("cad", e, e.OwnerViewId == ElementId.InvalidElementId ? "在三维里" : "在视图「" + _doc.GetElement(e.OwnerViewId)?.Name + "」"));

        yield return "正在看视图样板和过滤器…";
        var usedT = new HashSet<long>(); var usedF = new HashSet<long>(); var temps = new List<View>();
        foreach (var v in new FilteredElementCollector(_doc).OfClass(typeof(View)).Cast<View>())
        {
            if (v.IsTemplate) temps.Add(v); else usedT.Add(v.ViewTemplateId.V());
            if (v.AreGraphicsOverridesAllowed()) foreach (var f in v.GetFilters()) usedF.Add(f.V());
        }
        foreach (var t in new FilteredElementCollector(_doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()) usedT.Add(t.DefaultTemplateId.V());      // 新建视图默认用的样板也算在用
        foreach (var t in temps) if (!usedT.Contains(t.Id.V()) && !r.Keeps(t.Name)) into.Add(Row("template", t, t.ViewType.ToString() == "ThreeD" ? "三维" : ""));
        foreach (var f in new FilteredElementCollector(_doc).OfClass(typeof(FilterElement))) if (!usedF.Contains(f.Id.V()) && !r.Keeps(f.Name)) into.Add(Row("filter", f));

        yield return "正在找未使用的族和类型，大模型要等一会儿…";
        into.AddRange(Unused(r));
    }

    private List<Item> Unused(CleanRules r)
    {
        var res = new List<Item>(); var seen = new HashSet<long>();
        var adv = PerformanceAdviser.GetPerformanceAdviser();
        var rule = adv.GetAllRuleIds().Where(i => i.Guid == PurgeRule).ToList();
        if (rule.Count == 0) return res;
        foreach (var m in adv.ExecuteRules(_doc, rule))
            foreach (var id in m.GetFailingElements())
            {
                if (!seen.Add(id.V()) || _doc.GetElement(id) is not Element e || e.Pinned) continue;
                var it = Row("purge", e);
                if (!r.Keeps(it.Name) && !r.KeepsCat(it.Cat)) res.Add(it);
            }
        return res.OrderBy(i => i.Cat, StringComparer.CurrentCulture).ThenBy(i => i.Name, StringComparer.CurrentCulture).ToList();
    }

    private static string NameOf(Element e) => e is ElementType { FamilyName: { Length: > 0 } fn } t ? fn + "：" + t.Name : e.Document.GetElement(e.GetTypeId()) is ElementType { FamilyName: { Length: > 0 } f2 } t2 ? f2 + "：" + t2.Name : e.Name;
    private static string CatOf(Element e) => e.Category?.Name ?? (e is Family f ? f.FamilyCategory?.Name ?? "族" : e is View ? "视图样板" : e is FilterElement ? "过滤器" : "其他");
    private static Item Row(string kind, Element e, string note = "") => new Item(Kind.Of(kind), e.Id.V(), e is SpatialElement or View ? e.Name : NameOf(e), CatOf(e), note);
    private static bool Free(Element? e) => e is { Pinned: false } && e.GroupId == ElementId.InvalidElementId;
    private List<Element> Els(FailureMessage w, bool more = false) =>
        (more ? w.GetFailingElements().Concat(w.GetAdditionalElements()) : w.GetFailingElements()).Distinct().Select(i => _doc.GetElement(i)).Where(e => e != null).OrderBy(e => e.Id.V()).ToList();

    /// <summary>删掉它会跟着没的门窗、设备等有几个。</summary>
    private int Hosted(Element e)
    {
        var sub = e is FamilyInstance fi ? new HashSet<long>(fi.GetSubComponentIds().Select(i => i.V())) : new HashSet<long>();      // 自己嵌套的零件不算
        return e.GetDependentElements(new ElementClassFilter(typeof(FamilyInstance))).Count(i => i != e.Id && !sub.Contains(i.V()) && (_doc.GetElement(i) as FamilyInstance)?.SuperComponent == null);
    }

    private List<Item> FromWarnings(Kind k, List<FailureMessage> ws, CleanRules r)
    {
        var res = new List<Item>(); var seen = new HashSet<long>(); var pairs = new HashSet<(long, long)>();
        void Del(Element e, string note)
        {
            if (r.Keeps(NameOf(e))) return;
            int h = e.Category != null ? Hosted(e) : 0;
            if (h > 0 && !r.AllowHosts || !seen.Add(e.Id.V())) return;
            res.Add(new Item(k, e.Id.V(), e is SpatialElement ? e.Name : NameOf(e), CatOf(e), note + (h > 0 ? $"，会连带删掉依附的 {h} 个" : "")));
        }
        var used = k.Key == "mark" ? UsedMarks(ws) : new HashSet<string>();
        foreach (var w in ws)
            switch (k.Key)
            {
                case "dup":
                    {
                        var es = Els(w);
                        if (es.Count < 2 || es.Any(e => !Free(e) || Locked(e)) || es.Skip(1).Any(e => !Same(es[0], e, r.TolMm / K.Mm))) break;
                        var hosts = es.Where(e => Hosted(e) > 0).ToList();
                        if (hosts.Count > 1) break;                                   // 好几个都带门窗，分不清留哪个
                        var keep = hosts.Count == 1 ? hosts[0] : r.KeepNewest ? es[es.Count - 1] : es[0];
                        foreach (var e in es) if (e.Id != keep.Id) Del(e, $"和 {keep.Id.V()} 重叠");
                        break;
                    }
                case "lines":
                    {
                        var ls = Els(w).Where(e => Free(e) && !seen.Contains(e.Id.V())).Select(e => (E: e, L: K.CurveOf(e) as Line)).Where(x => x.L != null && x.L.IsBound).Select(x => (x.E, C: Ends(x.L!))).ToList();
                        // 从新到旧找被别人盖住的；两条一样长时先找到的是较新的
                        for (int i = ls.Count - 1; i >= 0; i--)
                            if (ls.Where((_, j) => j != i).Any(o => o.E.OwnerViewId == ls[i].E.OwnerViewId && CleanMath.Covers(o.C, ls[i].C, 1 / K.Mm))) { Del(ls[i].E, "被别的线盖住"); break; }
                        break;
                    }
                case "room_multi": foreach (var e in Els(w, true).Where(e => e is SpatialElement).Skip(1).Where(Free)) Del(e, "同一区域已有房间"); break;
                case "room_open": foreach (var e in Els(w).Where(e => e is SpatialElement && Free(e))) Del(e, "没有围合"); break;
                case "unjoin":
                    {
                        var es = Els(w).Where(Free).ToList();
                        for (int i = 0; i < es.Count; i++) for (int j = i + 1; j < es.Count; j++)
                                if (pairs.Add((es[i].Id.V(), es[j].Id.V())) && JoinGeometryUtils.AreElementsJoined(_doc, es[i], es[j]))
                                    res.Add(new Item(k, es[i].Id.V(), NameOf(es[i]), CatOf(es[i]), $"和 {NameOf(es[j])}（{es[j].Id.V()}）取消连接") { Other = es[j].Id.V() });
                        break;
                    }
                case "offaxis":
                    foreach (var e in Els(w).Where(Free))
                    {
                        double d = Skew(e, r.MaxDeg, out _);
                        if (d != 0 && seen.Add(e.Id.V())) res.Add(new Item(k, e.Id.V(), NameOf(e), CatOf(e), $"偏了 {Math.Abs(d) * 180 / Math.PI:0.####}°，转正"));
                    }
                    break;
                case "mark":
                    foreach (var e in Els(w).Skip(1).Where(Free))
                        if (MarkOf(e) is Parameter p && !string.IsNullOrEmpty(p.AsString()) && seen.Add(e.Id.V()))
                        {
                            string v = CleanMath.NextMark(p.AsString(), r.MarkSep, used);
                            res.Add(new Item(k, e.Id.V(), NameOf(e), CatOf(e), $"{p.AsString()} 改成 {v}") { Value = v });
                        }
                    break;
                case "tag_out": foreach (var e in Els(w).OfType<SpatialElementTag>().Where(Free)) if (seen.Add(e.Id.V())) res.Add(Row(k.Key, e, "移回房间中间")); break;
                default:
                    {
                        var es = Els(w).Where(e => Free(e) && !Locked(e) && e is not View).ToList();
                        if (es.Count >= 2) Del(es[es.Count - 1], w.GetDescriptionText());
                        break;
                    }
            }
        return res;
    }

    private static bool Locked(Element e) => e.Category == null || Never.Contains(e.Category.Id.V()) || e is View;

    private static bool Same(Element a, Element b, double tol)
    {
        if (a.GetTypeId() != b.GetTypeId() || a.LevelId != b.LevelId || a.OwnerViewId != b.OwnerViewId || a.CreatedPhaseId != b.CreatedPhaseId || a.DemolishedPhaseId != b.DemolishedPhaseId || a.DesignOption?.Id != b.DesignOption?.Id) return false;
        BoundingBoxXYZ? p = a.get_BoundingBox(null), q = b.get_BoundingBox(null);
        bool Near(XYZ u, XYZ v) => Math.Abs(u.X - v.X) <= tol && Math.Abs(u.Y - v.Y) <= tol && Math.Abs(u.Z - v.Z) <= tol;
        return p != null && q != null && Near(p.Min, q.Min) && Near(p.Max, q.Max);
    }

    private static double[] Ends(Line l) { XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); return new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z }; }

    private static double Skew(Element e, double maxDeg, out XYZ at)
    {
        at = XYZ.Zero;
        var l = e is ReferencePlane rp ? Line.CreateBound(rp.BubbleEnd, rp.FreeEnd) : K.CurveOf(e) as Line;
        if (l is not { IsBound: true }) return 0;
        XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1); at = a;
        return Math.Abs(a.Z - b.Z) > 1e-6 * Math.Max(1, l.Length) ? 0 : CleanMath.Snap(b.X - a.X, b.Y - a.Y, maxDeg);      // 有高差的斜线不动
    }

    private static Parameter? MarkOf(Element e) => new[] { BuiltInParameter.ALL_MODEL_MARK, BuiltInParameter.DOOR_NUMBER }.Select(b => e.get_Parameter(b)).FirstOrDefault(p => p is { IsReadOnly: false });

    /// <summary>已经用掉的标记。只看警告涉及的那几个类别，不用翻整个模型。</summary>
    private HashSet<string> UsedMarks(List<FailureMessage> ws)
    {
        var cats = ws.SelectMany(w => Els(w)).Where(e => e.Category != null).Select(e => e.Category.Id).Distinct().ToList();
        var used = new HashSet<string>();
        if (cats.Count > 0) foreach (var e in new FilteredElementCollector(_doc).WherePasses(new ElementMulticategoryFilter(cats)).WhereElementIsNotElementType()) if (MarkOf(e)?.AsString() is { Length: > 0 } v) used.Add(v);
        return used;
    }

    // ───────── 执行 ─────────
    public CleanResult Run(CleanRules r, IList<Item> items, bool purgeAll, Action<string> progress)
    {
        var res = new CleanResult { WarningsBefore = WarningCount };
        using var g = new TransactionGroup(_doc, "模型清理");
        g.Start();
        try
        {
            foreach (var k in Kind.All)
            {
                var todo = items.Where(i => i.Kind == k).ToList();
                if (todo.Count == 0) continue;
                progress($"正在处理「{k.Name}」，{todo.Count} 项…");
                int ok = Batch(todo, r, res.Failed);
                if (k.Deletes) res.Deleted += ok; else res.Fixed += ok;
                if (k.Key != "purge" || !purgeAll || !r.Again) continue;
                var bad = new HashSet<long>(res.Failed.Select(i => i.Id));
                for (int round = 0; round < 3; round++)
                {
                    progress("正在看还有没有冒出来的未使用项…");
                    var next = Unused(r).Where(i => !bad.Contains(i.Id)).ToList();
                    if (next.Count == 0) break;
                    var failed = new List<Item>(); int n = Batch(next, r, failed);
                    res.Extra += n; foreach (var f in failed) bad.Add(f.Id);
                    if (n == 0) break;
                }
            }
        }
        catch { g.RollBack(); throw; }
        if (res.Deleted + res.Fixed + res.Extra > 0) g.Assimilate(); else g.RollBack();
        res.WarningsAfter = WarningCount;
        return res;
    }

    /// <summary>一批放一个事务，单项出错只撤单项；提交时 Revit 不接受，就对半拆开找出是哪一项。</summary>
    private int Batch(IList<Item> items, CleanRules r, List<Item> failed)
    {
        int ok = 0;
        void Bad(Item i, string why) { i.Note = why; i.Failed = true; i.On = false; failed.Add(i); }
        CleanMath.Bisect(items, batch =>
        {
            var bad = new List<(Item, string)>(); int n = 0;
            using var t = new Transaction(_doc, "模型清理");
            var fp = new Refuse();
            t.Start();
            t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(fp).SetClearAfterRollback(true).SetForcedModalHandling(false));
            try
            {
                foreach (var i in batch)
                {
                    using var s = new SubTransaction(_doc);
                    s.Start();
                    try { One(i, r); s.Commit(); n++; }
                    catch (Exception ex) when (ex is KitException or Autodesk.Revit.Exceptions.ApplicationException) { if (s.HasStarted() && !s.HasEnded()) s.RollBack(); bad.Add((i, ex is KitException ? ex.Message : "Revit 不接受：" + ex.Message.Split('\n')[0].Trim())); }
                }
                if (t.Commit() != TransactionStatus.Committed) return "Revit 不接受：" + (fp.Why.Length > 0 ? fp.Why : "没有给出原因");
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex) { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); return "Revit 不接受：" + ex.Message.Split('\n')[0].Trim(); }
            ok += n; foreach (var (i, why) in bad) Bad(i, why);
            return null;
        }, Bad);
        return ok;
    }

    private void One(Item i, CleanRules r)
    {
        var id = EidCompat.MakeEid(i.Id); var e = _doc.GetElement(id);
        if (i.Kind.Deletes)
        {
            if (e == null) return;                                       // 已经随别的一起删掉了
            if (!DocumentValidation.CanDeleteElement(_doc, id)) throw new KitException("Revit 不允许删除（系统自带，或必须保留一个）");
            _doc.Delete(id); return;
        }
        if (e == null) throw new KitException("构件已经不在了");
        switch (i.Kind.Key)
        {
            case "unjoin":
                var o = _doc.GetElement(EidCompat.MakeEid(i.Other)) ?? throw new KitException("另一个构件已经不在了");
                if (JoinGeometryUtils.AreElementsJoined(_doc, e, o)) JoinGeometryUtils.UnjoinGeometry(_doc, e, o);
                break;
            case "offaxis":
                double d = Skew(e, r.MaxDeg, out XYZ at);
                if (d != 0) ElementTransformUtils.RotateElement(_doc, id, Line.CreateBound(at, at + XYZ.BasisZ), -d);
                break;
            case "mark": if (MarkOf(e)?.Set(i.Value) != true) throw new KitException("标记是只读的，改不了"); break;
            case "tag_out":
                SpatialElement? room = e switch { RoomTag rt => rt.Room, Autodesk.Revit.DB.Mechanical.SpaceTag st => st.Space, AreaTag at2 => at2.Area, _ => null };
                if (room?.Location is not LocationPoint rp || e.Location is not LocationPoint tp) throw new KitException("找不到它标的房间（可能在链接模型里）");
                ElementTransformUtils.MoveElement(_doc, id, (rp.Point - tp.Point).Flat());
                break;
        }
    }

    /// <summary>有错误就撤回这一批，不让 Revit 自己删东西去「解决」；警告照常留在模型里。</summary>
    private sealed class Refuse : IFailuresPreprocessor
    {
        public string Why = "";
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (var m in a.GetFailureMessages()) if (m.GetSeverity() != FailureSeverity.Warning) { Why = m.GetDescriptionText(); return FailureProcessingResult.ProceedWithRollBack; }
            return FailureProcessingResult.Continue;
        }
    }

    public void Locate(IEnumerable<Item> items)
    {
        var ids = items.SelectMany(i => new[] { i.Id, i.Other }).Where(i => i > 0).Select(EidCompat.MakeEid).Where(i => _doc.GetElement(i) is { } e and not ElementType and not Family and not FilterElement and not View { IsTemplate: true }).ToList();
        if (ids.Count == 0) throw new KitException("这一项没有放在图上，没法定位。");
        _ui.Selection.SetElementIds(ids); _ui.ShowElements(ids);
    }
}
