using System.Diagnostics;
using System.IO;
using System.Text;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;

namespace KaifaTools.Kit;

/// <summary>给用户看的提示（不是程序错误）：直接弹出文字，不带堆栈。</summary>
internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }

/// <summary>小插件的公共外壳：取文档、统一弹窗、事务和逐个处理。子类只写 Run。</summary>
[Transaction(TransactionMode.Manual)]
public abstract class KitCommand : IExternalCommand
{
    protected abstract string Title { get; }
    internal abstract void Run(Ctx c);

    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        var ui = data.Application.ActiveUIDocument;
        if (ui is null || ui.Document.IsFamilyDocument) { TaskDialog.Show(Title, "请在项目文件里运行。"); return Result.Cancelled; }
        var c = new Ctx(data.Application, Title);
        try { Run(c); }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
        catch (OperationCanceledException) { }
        catch (KitException ex) { TaskDialog.Show(Title, ex.Message); }
        catch (Exception ex)
        {
            KitLog.Write(Title, ex);
            TaskDialog.Show(Title, "运行出错，没有完成的修改已撤回。\n\n" + ex.Message + "\n\n详细信息在 " + KitLog.File + "，可以发回来排查。");
        }
        return c.Changed ? Result.Succeeded : Result.Cancelled;
    }
}

internal static class KitLog
{
    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "logs");
    public static readonly string File = Path.Combine(Dir, typeof(KitLog).Assembly.GetName().Name + ".log");
    public static void Write(string title, Exception ex)
    {
        try { Directory.CreateDirectory(Dir); System.IO.File.AppendAllText(File, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {title}\r\n{ex}\r\n\r\n", Encoding.UTF8); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>吞掉警告；遇到错误就回滚，并记下 Revit 给的原因。</summary>
internal sealed class QuietFailures : IFailuresPreprocessor
{
    public int Warnings;
    public readonly List<string> Errors = new List<string>();
    public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
    {
        foreach (var m in a.GetFailureMessages())
        {
            if (m.GetSeverity() == FailureSeverity.Warning) { Warnings++; a.DeleteWarning(m); }
            else Errors.Add(m.GetDescriptionText());
        }
        return Errors.Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
    }
}

/// <summary>一次运行的上下文。长度参数：Ft 是 Revit 内部的英尺，Mm 是毫米。</summary>
internal sealed class Ctx
{
    public readonly UIApplication App;
    public readonly UIDocument Ui;
    public readonly Document Doc;
    public readonly string Title;
    public bool Changed;
    public int Warnings;
    public Ctx(UIApplication app, string title) { App = app; Ui = app.ActiveUIDocument; Doc = Ui.Document; Title = title; }
    public View View => Doc.ActiveView;

    // ───────── 选择 ─────────
    public List<Element> Selected(Func<Element, bool>? ok = null) =>
        Ui.Selection.GetElementIds().Select(i => Doc.GetElement(i)).Where(e => e != null && (ok is null || ok(e))).ToList();

    /// <summary>先用已选中的；没有合适的就让用户框选。</summary>
    public List<Element> SelectedOrPick(Func<Element, bool> ok, string what)
    {
        var s = Selected(ok);
        return s.Count > 0 ? s : PickMany(ok, "框选" + what + "，然后点选项栏的「完成」");
    }

    public List<Element> PickMany(Func<Element, bool> ok, string prompt)
    {
        var s = Ui.Selection.PickObjects(ObjectType.Element, new Filter(ok), prompt).Select(r => Doc.GetElement(r)).ToList();
        if (s.Count == 0) throw new KitException("没有选到能处理的构件。");
        return s;
    }

    public Element PickOne(Func<Element, bool> ok, string prompt) => Doc.GetElement(Ui.Selection.PickObject(ObjectType.Element, new Filter(ok), prompt));
    public Reference PickFace(string prompt) => Ui.Selection.PickObject(ObjectType.Face, prompt);

    /// <summary>点取一点。当前视图没有工作平面时，先在视图平面上临时设一个。</summary>
    public XYZ PickPoint(string prompt)
    {
        if (View.SketchPlane is null && View is not View3D)
            Tx("设置工作平面", () => View.SketchPlane = SketchPlane.Create(Doc, Plane.CreateByNormalAndOrigin(View.ViewDirection, View.Origin)));
        return Ui.Selection.PickPoint(prompt);
    }

    private sealed class Filter : ISelectionFilter
    {
        private readonly Func<Element, bool> _ok;
        public Filter(Func<Element, bool> ok) { _ok = ok; }
        public bool AllowElement(Element e) => _ok(e);
        public bool AllowReference(Reference r, XYZ p) => true;
    }

    // ───────── 收集 ─────────
    public IEnumerable<T> All<T>() where T : Element => new FilteredElementCollector(Doc).OfClass(typeof(T)).Cast<T>();
    public IEnumerable<Element> Cat(BuiltInCategory b, bool inView = false) =>
        (inView ? new FilteredElementCollector(Doc, View.Id) : new FilteredElementCollector(Doc)).OfCategory(b).WhereElementIsNotElementType();
    public List<Level> Levels() => All<Level>().OrderBy(l => l.ProjectElevation).ToList();
    public Level Level(string prompt = "")
    {
        if (View.GenLevel is Level l) return l;
        return Levels().FirstOrDefault() ?? throw new KitException("项目里没有标高。");
    }
    public Level LevelBelow(double z) { var ls = Levels(); return ls.LastOrDefault(l => l.ProjectElevation <= z + 0.01) ?? ls.First(); }
    public List<FamilySymbol> Symbols(params BuiltInCategory[] cats) =>
        cats.SelectMany(b => new FilteredElementCollector(Doc).OfClass(typeof(FamilySymbol)).OfCategory(b).Cast<FamilySymbol>())
            .OrderBy(s => K.TypeName(s), StringComparer.CurrentCulture).ToList();
    public List<T> Types<T>() where T : ElementType => All<T>().OrderBy(t => t.Name, StringComparer.CurrentCulture).ToList();
    /// <summary>已载入的 Revit 链接：文档和坐标变换。</summary>
    public List<(Document Doc, Transform T, RevitLinkInstance Link)> Links() =>
        All<RevitLinkInstance>().Select(l => (l.GetLinkDocument(), l.GetTotalTransform(), l)).Where(x => x.Item1 != null).ToList();

    // ───────── 写模型 ─────────
    public void Tx(string name, Action act)
    {
        using var t = new Transaction(Doc, name);
        t.Start();
        var o = t.GetFailureHandlingOptions();
        var q = new QuietFailures();
        t.SetFailureHandlingOptions(o.SetFailuresPreprocessor(q).SetClearAfterRollback(true));
        try { act(); }
        catch { if (t.HasStarted() && !t.HasEnded()) t.RollBack(); throw; }
        if (t.Commit() != TransactionStatus.Committed)
            throw new KitException("Revit 没有接受这次修改，已全部撤回。\n" + string.Join("\n", q.Errors.Distinct().Take(5)));
        Warnings += q.Warnings;
        Changed = true;
    }

    /// <summary>逐个处理：每个放进子事务，失败的撤回并记原因，不影响其他。要在 Tx 里面调用。</summary>
    public (int Ok, List<string> Fail) Each<T>(IEnumerable<T> items, Func<T, string> name, Action<T> act)
    {
        int ok = 0; var fail = new List<string>();
        foreach (var it in items)
        {
            using var st = new SubTransaction(Doc);
            st.Start();
            try { act(it); st.Commit(); ok++; }
            catch (Exception ex) when (ex is not Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                if (st.HasStarted() && !st.HasEnded()) st.RollBack();
                fail.Add(name(it) + "：" + ex.Message.Split('\n')[0]);
            }
        }
        return (ok, fail);
    }

    /// <summary>在 Loop 里写到主窗口底部，别的时候弹窗。</summary>
    public void Say(string msg) { if (_talk is null) TaskDialog.Show(Title, msg); else _talk += (_talk.Length > 0 ? "\n" : "") + msg; }
    private string? _talk;

    /// <summary>主窗口：点一个动作就做，做完回到窗口，结果写在底部，接着做下一个。Clip 的标题就是按钮上的字。</summary>
    public void Loop(string intro, params (Clip Clip, Action Do)[] items)
    {
        var clips = items.Select(i => i.Clip).ToList(); string say = ""; int last = -1; System.Drawing.Point? at = null; bool any = Changed;
        while (true)
        {
            using (var f = new HubForm(Title, intro, clips, say, last, Ui.Selection.GetElementIds().Count, () => Select(Array.Empty<ElementId>())))
            {
                if (at is { } p) { f.StartPosition = System.Windows.Forms.FormStartPosition.Manual; f.Location = p; }
                f.ShowDialog(Owner.Me); at = f.Location; if (f.Pick < 0) { Changed = any; return; }
                last = f.Pick;
            }
            _talk = ""; Warnings = 0; Changed = false;
            try { items[last].Do(); }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { }
            catch (OperationCanceledException) { }
            catch (KitException ex) { Say(ex.Message); }
            catch (Exception ex) { KitLog.Write(Title, ex); Say("运行出错，没有完成的修改已撤回：" + ex.Message + "\n详细信息在 " + KitLog.File + "，可以发回来排查。"); }
            finally { say = _talk.Length > 0 ? _talk : Changed ? "做好了。" : "取消了，模型没动。"; _talk = null; any |= Changed; Changed = any; }
        }
    }
    public void Done(string msg, IList<string>? fail = null)
    {
        if (fail is { Count: > 0 }) msg += $"\n\n没做成的 {fail.Count} 个：\n" + string.Join("\n", fail.Take(12)) + (fail.Count > 12 ? "\n…" : "");
        if (Warnings > 0) msg += $"\n\nRevit 给了 {Warnings} 条警告，可在「管理 → 警告」里看。";
        if (Changed) msg += _talk is null ? "\n\n不满意可以 Ctrl+Z 撤销。" : "\n\n不满意就关掉窗口按 Ctrl+Z 撤销。";
        Say(msg);
    }
    public void Select(IEnumerable<ElementId> ids) => Ui.Selection.SetElementIds(ids.ToList());

    /// <summary>选一个文件；取消就结束运行。</summary>
    public string OpenFile(string filter, string title)
    {
        using var d = new System.Windows.Forms.OpenFileDialog { Filter = filter, Title = title };
        return d.ShowDialog(Owner.Me) == System.Windows.Forms.DialogResult.OK ? d.FileName : throw new OperationCanceledException();
    }
    public string? SaveFile(string filter, string name)
    {
        foreach (char ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
        using var d = new System.Windows.Forms.SaveFileDialog { Filter = filter, FileName = name, Title = Title };
        return d.ShowDialog(Owner.Me) == System.Windows.Forms.DialogResult.OK ? d.FileName : null;
    }
}

internal sealed class Owner : System.Windows.Forms.IWin32Window
{
    public static readonly Owner Me = new Owner();
    public IntPtr Handle => Process.GetCurrentProcess().MainWindowHandle;
}

/// <summary>零散小工具。</summary>
internal static class K
{
    public const double Mm = 304.8;
    public static double Ft(double mm) => mm / Mm;
    public static XYZ At(this XYZ p, double z) => new XYZ(p.X, p.Y, z);
    public static XYZ Flat(this XYZ p) => new XYZ(p.X, p.Y, 0);
    public static XYZ Left(this XYZ d) => new XYZ(-d.Y, d.X, 0);
    public static bool Is(this Element? e, params BuiltInCategory[] cats) => e?.Category != null && cats.Any(b => e.Category.Id.V() == (long)(int)b);
    public static string TypeName(ElementType t) => t.FamilyName + "：" + t.Name;
    public static string TypeName(Element e) => e.Document.GetElement(e.GetTypeId()) is ElementType t ? TypeName(t) : e.Name;
    public static string Label(Element e) => $"{e.Category?.Name ?? e.GetType().Name} {e.Name}（{e.Id.V()}）";

    public static bool Set(this Element e, BuiltInParameter b, double v) { var p = e.get_Parameter(b); return p is { IsReadOnly: false } && p.Set(v); }
    public static bool Set(this Element e, BuiltInParameter b, int v) { var p = e.get_Parameter(b); return p is { IsReadOnly: false } && p.Set(v); }
    public static bool Set(this Element e, BuiltInParameter b, string v) { var p = e.get_Parameter(b); return p is { IsReadOnly: false } && p.Set(v); }
    public static bool Set(this Element e, BuiltInParameter b, ElementId v) { var p = e.get_Parameter(b); return p is { IsReadOnly: false } && p.Set(v); }
    public static double Num(this Element e, BuiltInParameter b, double def = 0) => e.get_Parameter(b) is { StorageType: StorageType.Double } p ? p.AsDouble() : def;
    public static string Comment(this Element e) => e.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.AsString() ?? "";
    public static void Mark(this Element e, string text) => e.Set(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, text);

    /// <summary>实例或类型上第一个能读到正数长度的参数（毫米）；都没有返回 null。</summary>
    public static double? LenMm(Element e, params string[] names)
    {
        foreach (var o in new[] { e, e.Document.GetElement(e.GetTypeId()) })
            if (o != null)
                foreach (var n in names)
                    if (o.LookupParameter(n) is { StorageType: StorageType.Double } p && p.AsDouble() > 1e-6) return p.AsDouble() * Mm;
        return null;
    }

    /// <summary>参数的显示文字。</summary>
    public static string Text(Parameter? p) => p is null ? "" : (p.StorageType == StorageType.String ? p.AsString() : p.AsValueString()) ?? "";

    /// <summary>实例上能写文字的参数名（多个构件取并集）。</summary>
    public static List<string> TextParams(IEnumerable<Element> es) =>
        es.Take(200).SelectMany(e => e.Parameters.Cast<Parameter>()).Where(p => p.StorageType == StorageType.String && !p.IsReadOnly)
          .Select(p => p.Definition.Name).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList();

    public static void Use(FamilySymbol s) { if (!s.IsActive) { s.Activate(); s.Document.Regenerate(); } }

    public static List<Solid> Solids(Element e, Transform? t = null, ViewDetailLevel d = ViewDetailLevel.Fine)
    {
        var r = new List<Solid>();
        void Walk(GeometryElement? g)
        {
            if (g is null) return;
            foreach (var o in g)
            {
                if (o is Solid s && s.Faces.Size > 0 && s.Volume > 1e-6) r.Add(t is null || t.IsIdentity ? s : SolidUtils.CreateTransformed(s, t));
                else if (o is GeometryInstance gi) Walk(gi.GetInstanceGeometry());
            }
        }
        Walk(e.get_Geometry(new Options { DetailLevel = d }));
        return r;
    }

    /// <summary>新建楼板：2022 起用 Floor.Create，更早用 NewFloor（已删除的旧接口走反射，同一个 DLL 两边都能跑）。</summary>
    public static Floor MakeFloor(Document doc, IList<CurveLoop> loops, FloorType type, Level level, bool structural = false)
    {
#if NETFRAMEWORK
        var m = typeof(Floor).GetMethod("Create", new[] { typeof(Document), typeof(IList<CurveLoop>), typeof(ElementId), typeof(ElementId) });
        if (m != null) return (Floor)Invoke(m, null, doc, loops, type.Id, level.Id);
        var arr = new CurveArray();
        foreach (var c in loops[0]) arr.Append(c);
        var old = doc.Create.GetType().GetMethod("NewFloor", new[] { typeof(CurveArray), typeof(FloorType), typeof(Level), typeof(bool) })!;
        var f = (Floor)Invoke(old, doc.Create, arr, type, level, structural);
        if (loops.Count > 1)
        {
            doc.Regenerate();
            foreach (var l in loops.Skip(1)) { var h = new CurveArray(); foreach (var c in l) h.Append(c); doc.Create.NewOpening(f, h, true); }
        }
        return f;
#else
        var f = Floor.Create(doc, loops, type.Id, level.Id);
        if (structural) f.Set(BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL, 1);
        return f;
#endif
    }

    /// <summary>反射调用，把里面真正的异常抛出来。</summary>
    public static object Invoke(System.Reflection.MethodInfo m, object? target, params object?[] args)
    {
        try { return m.Invoke(target, args)!; }
        catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException != null) { throw new InvalidOperationException(ex.InnerException.Message, ex.InnerException); }
    }

    /// <summary>放一个 DirectShape，注释里写标记，重跑时好找。</summary>
    public static DirectShape Shape(Document doc, IList<GeometryObject> geo, string name, string mark, BuiltInCategory cat = BuiltInCategory.OST_GenericModel)
    {
        var s = DirectShape.CreateElement(doc, new ElementId(cat));
        s.ApplicationId = "THL";
        s.ApplicationDataId = mark;
        s.SetShape(geo);
        try { s.Name = name; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        s.Mark(mark);
        return s;
    }

    public static int DeleteMarked(Document doc, string prefix)
    {
        var ids = new FilteredElementCollector(doc).OfClass(typeof(DirectShape)).Cast<DirectShape>()
            .Where(s => s.ApplicationId == "THL" && (s.ApplicationDataId ?? "").StartsWith(prefix, StringComparison.Ordinal)).Select(s => s.Id).ToList();
        if (ids.Count > 0) doc.Delete(ids);
        return ids.Count;
    }

    /// <summary>把选中的线首尾相接排成几条折线（点到点误差 1 mm）。</summary>
    public static List<List<Curve>> Chains(IEnumerable<Curve> curves)
    {
        var rest = curves.ToList(); var res = new List<List<Curve>>(); double tol = Ft(1);
        while (rest.Count > 0)
        {
            var ch = new List<Curve> { rest[0] }; rest.RemoveAt(0);
            for (bool more = true; more;)
            {
                more = false;
                for (int i = 0; i < rest.Count; i++)
                {
                    XYZ a = ch[0].GetEndPoint(0), b = ch[ch.Count - 1].GetEndPoint(1), p = rest[i].GetEndPoint(0), q = rest[i].GetEndPoint(1);
                    if (b.DistanceTo(p) < tol) ch.Add(rest[i]);
                    else if (b.DistanceTo(q) < tol) ch.Add(rest[i].CreateReversed());
                    else if (a.DistanceTo(q) < tol) ch.Insert(0, rest[i]);
                    else if (a.DistanceTo(p) < tol) ch.Insert(0, rest[i].CreateReversed());
                    else continue;
                    rest.RemoveAt(i); more = true; break;
                }
            }
            res.Add(ch);
        }
        return res;
    }

    /// <summary>折线的点（弧线打散），相邻重复点去掉。</summary>
    public static List<XYZ> Points(IEnumerable<Curve> chain)
    {
        var r = new List<XYZ>();
        foreach (var c in chain) foreach (var p in c.Tessellate()) if (r.Count == 0 || r[r.Count - 1].DistanceTo(p) > Ft(0.8)) r.Add(p);
        return r;
    }

    public static CurveLoop Loop(IList<XYZ> pts)
    {
        var l = new CurveLoop();
        for (int i = 0; i < pts.Count; i++) l.Append(Line.CreateBound(pts[i], pts[(i + 1) % pts.Count]));
        return l;
    }

    public static Solid Prism(IList<XYZ> pts, XYZ dir, double len) => GeometryCreationUtilities.CreateExtrusionGeometry(new[] { Loop(pts) }, dir, len);

    /// <summary>自己带线的构件（模型线、详图线、轴网、参照平面除外）。</summary>
    public static Curve? CurveOf(Element? e) => e switch
    {
        CurveElement ce => ce.GeometryCurve,
        Grid g => g.Curve,
        _ => (e?.Location as LocationCurve)?.Curve
    };

    // 视图里画图
    public static ViewDrafting Drafting(Document doc, string name, int scale)
    {
        var vt = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.Drafting)
            ?? throw new KitException("项目里没有「绘图视图」类型。");
        var v = ViewDrafting.Create(doc, vt.Id);
        foreach (char ch in "\\:{}[]|;<>?`~") name = name.Replace(ch, '-');
        var used = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Select(x => x.Name));
        string n = name; for (int i = 2; used.Contains(n); i++) n = $"{name} ({i})";
        v.Name = n; v.Scale = scale;
        return v;
    }
}

/// <summary>在绘图视图里按毫米坐标画线、写字。</summary>
internal sealed class Pen
{
    private readonly Document _doc; private readonly View _v; private readonly ElementId _text; private readonly double _short;
    public Pen(View v) { _doc = v.Document; _v = v; _text = _doc.GetDefaultElementTypeId(ElementTypeGroup.TextNoteType); _short = _doc.Application.ShortCurveTolerance * 1.01; }
    private static XYZ P(double x, double y) => new XYZ(x / K.Mm, y / K.Mm, 0);
    private GraphicsStyle? _wide;
    public void Line(double x0, double y0, double x1, double y1, bool wide = false)
    {
        XYZ a = P(x0, y0), b = P(x1, y1);
        if (a.DistanceTo(b) < _short) return;
        var c = _doc.Create.NewDetailCurve(_v, Autodesk.Revit.DB.Line.CreateBound(a, b));
        if (wide) { _wide ??= Category.GetCategory(_doc, BuiltInCategory.OST_CurvesWideLines)?.GetGraphicsStyle(GraphicsStyleType.Projection); if (_wide != null) c.LineStyle = _wide; }
    }
    public void Rect(double x0, double y0, double x1, double y1, bool wide = false)
    { Line(x0, y0, x1, y0, wide); Line(x1, y0, x1, y1, wide); Line(x1, y1, x0, y1, wide); Line(x0, y1, x0, y0, wide); }
    public void Circle(double x, double y, double r) => _doc.Create.NewDetailCurve(_v, Arc.Create(P(x, y), r / K.Mm, 0, Math.PI * 2, XYZ.BasisX, XYZ.BasisY));
    public void Text(double x, double y, string s, bool center = false, double angle = 0)
    {
        if (string.IsNullOrWhiteSpace(s)) return;
        var o = new TextNoteOptions(_text) { Rotation = angle, HorizontalAlignment = center ? HorizontalTextAlignment.Center : HorizontalTextAlignment.Left };
        TextNote.Create(_doc, _v.Id, P(x, y), s, o);
    }
}
