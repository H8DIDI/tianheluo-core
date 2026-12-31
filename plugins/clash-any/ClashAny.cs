using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.ClashAny;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>碰撞检查：小窗一直开着，边查边列，双击去图上看，窗口不关。管线碰撞检查（mep-clash）从 0.3.0 起并在这里。</summary>
public class ClashAnyCommand : KitCommand
{
    protected override string Title => "碰撞检查";
    internal override void Run(Ctx c)
    {
        // 开着的是这个项目的就拿到前面；换了项目就关掉重开
        if (AppDomain.CurrentDomain.GetData("thl.dock." + ClashPanel.Id) is ClashPanel { IsDisposed: false } p && !p.For(c.Doc)) p.Close(); if (!Resident.Reuse(ClashPanel.Id)) new ClashPanel(c).Open(c.App);
    }
}

internal sealed class ClashPanel : Resident
{
    public const string Id = "clash-any"; private const string Here = "本模型", ViewName = "天河落 碰撞定位", Name0 = "碰撞检查"; private const double Liter = 0.0353146667;
    private static readonly BuiltInCategory[] Lines = { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit, BuiltInCategory.OST_FlexPipeCurves, BuiltInCategory.OST_FlexDuctCurves },
        Fits = { BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_ConduitFitting },
        Gear = { BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_ElectricalEquipment }, Beams = { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns, BuiltInCategory.OST_StructuralFoundation }, Walls = { BuiltInCategory.OST_Walls, BuiltInCategory.OST_Floors, BuiltInCategory.OST_Roofs };
    private readonly Ctx c; private readonly Document _d; private readonly KitBoard _b; private bool _dirty, _fresh; private HashSet<string>? _only;
    private List<(string Name, Document Doc, Transform? T)> _srcs; private readonly Dictionary<(int, ElementId), List<Obj>> _cache = new Dictionary<(int, ElementId), List<Obj>>();
    // 上次查到的结果：关掉窗口再打开，清单直接回来，不用重查
    private static string _lastKey = "", _lastNote = ""; private static List<Hit> _last = new List<Hit>();

    public bool For(Document d) => _d.IsValidObject && _d.Equals(d);

    public ClashPanel(Ctx ctx) : base(Id, Name0, 1180, 620)
    {
        c = ctx; _d = c.Doc; _srcs = Sources();
        // 类别清单只列有实体几何、模型里真有的
        var cats = _srcs.SelectMany(s => ModelCats(s.Doc)).Distinct().OrderBy(x => x, StringComparer.CurrentCulture).ToList(); if (cats.Count == 0) throw new KitException("模型里还没有构件。");
        string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools"); var skips = new Skips(Path.Combine(docs, "clash-any-没问题.txt"), OldFile(c.App.Application.VersionNumber));
        var b = _b = ClashBoard.Make(Name0, _srcs.Select(s => s.Name).ToList(), cats, skips, (x, hits) => Find(x, cats, hits));
        b.Via = a => Post(_ => a()); b.Ready = act => !_d.IsValidObject ? "这个项目已经关掉了，关掉本窗口重新打开。" : act && c.App.ActiveUIDocument?.Document.Equals(_d) != true ? "清单是另一个项目的，先切回那个项目。" : null;
        if (c.Ui.Selection.GetElementIds().Count > 0) b.Preset("scope", ClashBoard.Scopes[2]); else if (b.Saved("scope") == ClashBoard.Scopes[2]) b.Preset("scope", ClashBoard.Scopes[0]);
        b.Open = r => Look((Hit)r.Tag!);
        b.Button("选中相撞的", rows => { var ids = b.Shown.Select(r => (Hit)r.Tag!).Where(h => !skips.Keys.Contains(h.Key)).SelectMany(Mine).Distinct().ToList(); c.Ui.Selection.SetElementIds(ids); b.Keep = true; return ids.Count > 0 ? $"选中了 {ids.Count} 个相撞的构件，标过「没问题」的不选。" : "清单里没有能选中的，链接里的构件选不中。"; });
        b.Button("重新全查", _ => { _fresh = true; _only = null; return ""; });
        b.Button("改完复查", _ => { if (_last.Count == 0) { b.Keep = true; return "清单是空的，点「重新全查」。"; } _only = Around(); _fresh = true; return ""; });
        b.Button("下一处", _ => { b.Keep = true; b.Move(1); return null; }); b.Button("上一处", _ => { b.Keep = true; b.Move(-1); return null; });
        b.MoreFilter = "BCF 问题文件（给 Navisworks 等）|*.bcfzip"; b.MoreSave = f => Bcf(f);
        b.Main("标成没问题", rows => ClashBoard.Mark(skips, rows), rows => rows.All(r => skips.Keys.Contains(((Hit)r.Tag!).Key)) ? $"{rows.Count} 处改回待处理" : $"{rows.Count} 处标成没问题");
        Bar.Visible = false; b.Make(this); FormBorderStyle = System.Windows.Forms.FormBorderStyle.Sizable; MinimizeBox = MaximizeBox = true;
        FormClosed += (_, _) => b.Dispose();
    }

    /// <summary>本模型和载入了的链接。</summary>
    private List<(string Name, Document Doc, Transform? T)> Sources()
    {
        var r = new List<(string Name, Document Doc, Transform? T)> { (Here, _d, null) }; foreach (var l in c.Links()) { string n = l.Link.Name; int k = 2; while (r.Any(s => s.Name == n)) n = l.Link.Name + " #" + k++; r.Add((n, l.Doc, l.T)); }
        return r;
    }

    /// <summary>放在屏幕右下，少挡模型。</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e); var a = System.Windows.Forms.Screen.FromHandle(Kit.Owner.Me.Handle).WorkingArea; Width = Math.Min(Width, a.Width); Height = Math.Min(Height, a.Height); Location = new System.Drawing.Point(a.Right - Width - 8, a.Bottom - Height - 8);
    }

    protected override void Hook(UIApplication app) => app.Application.DocumentChanged += Changed;
    protected override void Unhook(UIApplication app) => app.Application.DocumentChanged -= Changed;
    /// <summary>模型改过，读进来的构件就作废，下次查时重读。</summary>
    private void Changed(object? s, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e) { if (!e.GetTransactionNames().All(n => n == ViewName)) _dirty = true; }

    /// <summary>一个参与检查的构件，坐标都换到本模型。</summary>
    private sealed class Obj
    {
        public Element E = null!; public ElementId Id = null!; public Transform? T; public string Src = ""; public double[] Box = new double[6]; private List<(Solid S, double[] B)>? _s;
        public List<(Solid S, double[] B)> Solids() => _s ??= K.Solids(E, T).Select(s => (s, BoxOf(s))).ToList();
        private static double[] BoxOf(Solid s) { var b = s.GetBoundingBox(); return Corners(b.Min, b.Max, b.Transform); }
        private string? _n, _u; public string Name => _n ??= string.Join(" ", new[] { E.Category.Name, SysName(E), K.TypeName(E), E.get_Parameter(BuiltInParameter.RBS_CALCULATED_SIZE)?.AsString() ?? "" }.Where(x => x.Length > 0)) + $"（{E.Id.V()}）"; public string Uid => _u ??= Src + E.UniqueId;
    }

    private static double[] Corners(XYZ a, XYZ b, Transform? t)
    {
        var ps = from x in new[] { a.X, b.X } from y in new[] { a.Y, b.Y } from z in new[] { a.Z, b.Z } select t is null ? new XYZ(x, y, z) : t.OfPoint(new XYZ(x, y, z)); var l = ps.ToList();
        return new[] { l.Min(p => p.X), l.Min(p => p.Y), l.Min(p => p.Z), l.Max(p => p.X), l.Max(p => p.Y), l.Max(p => p.Z) };
    }

    /// <summary>0.1 版的忽略记录：在宿主的数据目录里，2026 直接放在 Tianheluo 下，其它年份各有一个文件夹。</summary>
    private static string OldFile(string year)
    {
        string root = Environment.GetEnvironmentVariable("THL_HOME") ?? ""; if (root.Length == 0) { root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo"); if (year != "2026") root = Path.Combine(root, "Revit" + year); }
        return Path.Combine(root, "data", "universal_clash-any.json");
    }

    private static string SysName(Element e) => e.get_Parameter(BuiltInParameter.RBS_SYSTEM_NAME_PARAM)?.AsString() ?? "";
    private static bool Straight(Element e) => e is FamilyInstance { Location: LocationCurve } && e.Is(BuiltInCategory.OST_StructuralFraming);

    private IEnumerable<string> Find(KitBoard b, IList<string> cats, List<Hit> hits)
    {
        bool mep = b.I("mode") == 0; int scope = b.I("scope"), most = (int)b.N("most"); string[] words = b.S("words").Split(new[] { ' ', '，', ',', '、' }, StringSplitOptions.RemoveEmptyEntries); bool bank = mep && b.B("bank");
        var sel = scope == 2 ? c.Ui.Selection.GetElementIds().ToList() : new List<ElementId>(); var view = _d.ActiveView; if (scope == 1 && view is ViewSheet or ViewSchedule) throw new KitException("现在开着的是图纸或明细表，先切到平面或三维，再点「重新全查」。");
        string key = string.Join("\n", _d.PathName + _d.Title, b.I("mode"), scope, scope == 1 ? view.Id.V() : 0, mep ? string.Join(",", new[] { "m", "f", "w", "link", "fit", "bank", "same" }.Select(k => b.B(k))) + b.S("words") : string.Join(",", b.I("sa"), string.Join(",", b.L("ca").Select(i => cats[i])), b.I("sb"), string.Join(",", b.L("cb").Select(i => cats[i]))), b.N("gap"), b.N("tol"), b.N("vol"), b.B("rel"), most);
        if (key == _lastKey && !_fresh) { hits.AddRange(_last); b.Note = _lastNote; yield break; }
        var only = key == _lastKey ? _only : null; int before = _last.Count; bool again = _fresh; _fresh = false; _only = null; if (scope == 2 && sel.Count == 0 && only == null) throw new KitException("图上还没选构件。选好后点「重新全查」，或者把「查哪些」改成「整个模型」。");
        if (again || _dirty)
        {
            _cache.Clear(); _dirty = false; var now = Sources(); if (!now.Select(x => x.Name).SequenceEqual(_srcs.Select(x => x.Name))) throw new KitException("链接模型有增减，关掉本窗口重新打开。"); _srcs = now;
        }
        yield return "正在读构件…";

        // 两组各是哪些：模型序号 + 类别
        ElementId Eid(BuiltInCategory k) => new ElementId(k); var ga = new List<(int S, ElementId Cat)>(); var gb = new List<(int S, ElementId Cat)>(); ElementId? Cat(int m, string n) => _srcs[m].Doc.Settings.Categories.Cast<Category>().FirstOrDefault(k => k.Name == n)?.Id;
        if (mep)
        {
            ga.AddRange(Lines.Concat(b.B("fit") ? Fits : Array.Empty<BuiltInCategory>()).Concat(bank ? new[] { BuiltInCategory.OST_StructuralFraming } : Array.Empty<BuiltInCategory>()).Select(k => (0, Eid(k))));
            var to = new List<BuiltInCategory>(); if (b.B("m")) { to.AddRange(Lines); to.AddRange(Gear); if (b.B("fit")) to.AddRange(Fits); } if (b.B("f")) to.AddRange(Beams); else if (b.B("m") && bank) to.Add(BuiltInCategory.OST_StructuralFraming); if (b.B("w")) to.AddRange(Walls);
            for (int m = 0; m < (b.B("link") ? _srcs.Count : 1); m++) foreach (var k in to) gb.Add((m, Eid(k)));
        }
        else
        {
            foreach (int i in b.L("ca")) if (Cat(b.I("sa"), cats[i]) is { } id) ga.Add((b.I("sa"), id));
            foreach (int m in b.I("sb") == 0 ? Enumerable.Range(0, _srcs.Count) : new[] { b.I("sb") - 1 }) foreach (int i in b.L("cb")) if (Cat(m, cats[i]) is { } id) gb.Add((m, id));
        }
        bool IsBank(Obj o) => bank && Straight(o.E) && words.Any(w => K.TypeName(o.E).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); var framing = Eid(BuiltInCategory.OST_StructuralFraming);

        var A = new List<Obj>(); var B = new List<Obj>(); var keep = scope == 1 ? new HashSet<ElementId>(new FilteredElementCollector(_d, view.Id).WhereElementIsNotElementType().ToElementIds()) : null;
        foreach (var (m, id) in ga.Concat(gb).Distinct()) if (!_cache.ContainsKey((m, id)))
            {
                var l = new List<Obj>(); int n = 0; foreach (var e in new FilteredElementCollector(_srcs[m].Doc).OfCategoryId(id).WhereElementIsNotElementType().ToElementIds()) { if (_srcs[m].Doc.GetElement(e) is { } x && One(x, m) is { } o) l.Add(o); if (++n % 200 == 0) { yield return $"正在读构件：{l.Count} 个"; if (b.Halt) yield break; if (!_srcs[m].Doc.IsValidObject) throw new KitException("链接模型卸载了，点「重新全查」。"); } }
                _cache[(m, id)] = l; yield return "正在读构件…";
            }
        if (scope == 2 && only == null) A.AddRange(sel.Select(i => _d.GetElement(i)).Where(e => e != null && (mep ? e.Is(Lines) || b.B("fit") && e.Is(Fits) || bank && Straight(e) : e.Category is { HasMaterialQuantities: true })).Select(e => One(e, 0)).OfType<Obj>());
        else foreach (var g in ga) A.AddRange(_cache[g].Where(o => (keep == null || g.S != 0 || keep.Contains(o.Id)) && (!mep || g.Cat != framing || IsBank(o))));
        foreach (var g in gb) B.AddRange(_cache[g].Where(o => !mep || g.Cat != framing || b.B("f") || IsBank(o)));
        if (A.Count == 0) throw new KitException(scope == 0 ? "模型里没有要查的构件。" : "这个范围里没有要查的构件，换一下左边的「查哪些」。");

        double gap = K.Ft(b.N("gap")), tol = K.Ft(b.N("tol")), vol = Math.Max(b.N("vol") * Liter, 1e-7); bool rel = b.B("rel"), same = !mep || b.B("same"), full = false; var seen = new HashSet<string>(); var lv = c.Levels(); int done = 0, lost = 0;
        foreach (var (i, j) in ClashMath.Pairs(A.Select(x => x.Box).ToList(), B.Select(x => x.Box).ToList(), gap, 15))
        {
            var p = A[i]; var q = B[j]; if (b.Halt) break; if (hits.Count >= most) { full = true; break; }
            // 查的时候用户可能正在改模型：删掉的跳过
            if (!p.E.IsValidObject || !q.E.IsValidObject) { lost++; continue; }
            if (p.Uid == q.Uid) continue; string k = ClashMath.Key(p.Uid, q.Uid); if (!seen.Add(k) || only != null && !only.Contains(p.Uid) && !only.Contains(q.Uid)) continue; done++;
            double deep = ClashMath.Deep(p.Box, q.Box); if (deep >= 0 && deep < tol && gap <= 0) continue;
            if (rel && Linked(p, q) || !same && p.Src == q.Src && SysName(p.E) is { Length: > 0 } sys && sys == SysName(q.E)) continue;
            string what = ""; bool g = false; double? v = Volume(p, q);
            if (v is null) what = "碰上了（体积算不出）"; else if (v > vol && deep >= tol) what = $"相交 {v / Liter:0.##} 升"; else if (gap > 0 && v < 1e-7 && Close(p, q, gap)) { what = $"净距不到 {b.N("gap"):0} mm"; g = true; }
            if (what.Length > 0)
            {
                var bx = ClashMath.Overlap(p.Box, q.Box); int n = lv.FindLastIndex(l => l.ProjectElevation <= bx[2] + 0.1);
                hits.Add(new Hit { Key = k, Level = n >= 0 ? lv[n].Name : "最低标高以下", LevelNo = n, A = p.Name, B = q.Name, CatA = p.E.Category.Name, CatB = IsBank(q) ? "排管" : q.E.Category.Name, SrcA = p.Src, SrcB = q.Src, IdA = p.E.Id.V(), IdB = q.E.Id.V(), IfcA = Ifc(p.E), IfcB = Ifc(q.E), What = what, Box = bx, Gap = g, Deep = Math.Max(0, deep) * K.Mm });
            }
            yield return $"正在查，已经比了 {done} 对，查到 {hits.Count} 处…";
        }
        _lastKey = key; _last = hits.ToList(); _lastNote = b.Halt ? "上次停在一半，没查完。点「重新全查」从头查。" : "这是上次查到的结果，模型改过的话点「改完复查」或「重新全查」。";
        if (only != null) b.Head = $"　　（复查前 {before} 处）"; b.Note = b.Halt ? "停下了，后面的没查。" : full ? "列满了，后面的没再查，上限在左边「最多列多少处」里改。" : lost > 0 || _dirty ? "查的时候模型改过，最好再点一次「重新全查」。" : "";
    }

    /// <summary>复查范围：清单里的构件，加上改管时新接上的弯头、短管。</summary>
    private HashSet<string> Around()
    {
        var r = new HashSet<string>(_last.SelectMany(h => h.Key.Split('|'))); var es = _last.SelectMany(Mine).Distinct().Select(i => _d.GetElement(i)).Where(e => e != null).ToList();
        for (int hop = 0; hop < 2; hop++) es = es.Concat(es.SelectMany(Mep.Next).ToList()).GroupBy(e => e.Id).Select(g => g.First()).ToList(); foreach (var e in es) r.Add(Here + e.UniqueId); return r;
    }

    private static IEnumerable<ElementId> Mine(Hit h) => new[] { (h.SrcA, h.IdA), (h.SrcB, h.IdB) }.Where(x => x.Item1 == Here).Select(x => EidCompat.MakeEid(x.Item2));

    private Obj? One(Element e, int m) => e.Category != null && e.get_BoundingBox(null) is { } x ? new Obj { E = e, Id = e.Id, T = _srcs[m].T, Src = _srcs[m].Name, Box = Corners(x.Min, x.Max, _srcs[m].T) } : null;

    private string Bcf(string f)
    {
        var hs = _b.Shown.Select(r => (Hit)r.Tag!).ToList(); if (hs.Count == 0) throw new KitException("清单是空的，没有可导出的。");
        ClashMath.Bcf(f, hs.Select(h => new ClashMath.Topic { Title = $"{h.CatA} × {h.CatB}", Label = h.Level, Desc = $"{h.A}，{h.SrcA}\n{h.B}，{h.SrcB}\n楼层：{h.Level}\n{h.What}", Parts = new[] { (h.IfcA, h.IdA.ToString()), (h.IfcB, h.IdB.ToString()) }.Where(x => x.Item1.Length > 0).ToList(), Box = h.Box.Select(x => x * 0.3048).ToArray() }), c.Title, DateTime.UtcNow);
        return $"导出了 {hs.Count} 处：" + f;
    }

    private static IEnumerable<string> ModelCats(Document d) =>
        d.Settings.Categories.Cast<Category>().Where(k => k.CategoryType == CategoryType.Model && k.HasMaterialQuantities && new FilteredElementCollector(d).OfCategoryId(k.Id).WhereElementIsNotElementType().FirstElementId() != ElementId.InvalidElementId).Select(k => k.Name);

    /// <summary>相交体积；一点都算不出来返回 null。</summary>
    private static double? Volume(Obj a, Obj b)
    {
        double v = 0; bool bad = false;
        foreach (var (s, sb) in a.Solids()) foreach (var (t, tb) in b.Solids())
            {
                if (!ClashMath.Near(sb, tb, 0)) continue;
                try { v += BooleanOperationsUtils.ExecuteBooleanOperation(s, t, BooleanOperationsType.Intersect)?.Volume ?? 0; } catch (Autodesk.Revit.Exceptions.ApplicationException) { if (ClashMath.Near(sb, tb, -0.01)) bad = true; }
            }
        return bad && v <= 0 ? null : v;
    }

    /// <summary>把 a 朝六个方向各挪 gap，看会不会碰到 b（近似净距）。</summary>
    private static bool Close(Obj a, Obj b, double gap)
    {
        foreach (var d in new[] { XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ }) foreach (int g in new[] { 1, -1 })
            {
                var mv = Transform.CreateTranslation(d * (gap * g));
                foreach (var (s, sb) in a.Solids()) foreach (var (t, tb) in b.Solids())
                    {
                        if (!ClashMath.Near(sb, tb, gap)) continue;
                        try { if (BooleanOperationsUtils.ExecuteBooleanOperation(SolidUtils.CreateTransformed(s, mv), t, BooleanOperationsType.Intersect)?.Volume > 1e-6) return true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
                    }
            }
        return false;
    }

    /// <summary>本来就该挨着的：已连接几何、互为主体、同一个组合、管件接着管线。</summary>
    private bool Linked(Obj a, Obj b)
    {
        if (a.Src != b.Src) return false; Element x = a.E, y = b.E; var d = x.Document;
        bool Own(Element p, Element q) => p is FamilyInstance f && (f.Host?.Id == q.Id || f.SuperComponent?.Id == q.Id); if (Own(x, y) || Own(y, x)) return true;
        try { if (JoinGeometryUtils.AreElementsJoined(d, x, y)) return true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
        return Mep.Cons(x).Where(k => k.ConnectorType is ConnectorType.End or ConnectorType.Curve).Any(k => k.AllRefs.Cast<Connector>().Any(r => r.Owner?.Id == y.Id));
    }

    private static string Ifc(Element e)
    {
        if (e.get_Parameter(BuiltInParameter.IFC_GUID)?.AsString() is { Length: > 0 } s) return s;
        try { return ClashMath.IfcGuid(ExportUtils.GetExportId(e.Document, e.Id)); } catch (Autodesk.Revit.Exceptions.ApplicationException) { return ""; }
    }

    /// <summary>去看一处。窗口不关，清单还在。</summary>
    private void Look(Hit h)
    {
        var ids = Mine(h).Where(i => _d.GetElement(i) != null).ToList(); if (ids.Count == 0 && (h.SrcA == Here || h.SrcB == Here)) { _b.Tell("这两个构件已经删掉了，点「改完复查」。", true); return; }
        double m = K.Ft(_b.N("pad")); XYZ lo = new XYZ(h.Box[0] - m, h.Box[1] - m, h.Box[2] - m), hi = new XYZ(h.Box[3] + m, h.Box[4] + m, h.Box[5] + m); View v;
        if (_b.I("see") == 0)
        {
            var v3 = c.All<View3D>().FirstOrDefault(x => !x.IsTemplate && x.Name == ViewName);
            c.Tx(ViewName, () => { if (v3 == null) { v3 = View3D.CreateIsometric(_d, c.All<ViewFamilyType>().First(t => t.ViewFamily == ViewFamily.ThreeDimensional).Id); v3.Name = ViewName; } v3.SetSectionBox(new BoundingBoxXYZ { Min = lo, Max = hi }); });
            c.Ui.ActiveView = v3; v = v3!;
        }
        else { v = c.Ui.ActiveGraphicalView ?? _d.ActiveView; if (v is ViewSheet) { _b.Tell("现在是图纸，先切到平面或三维再双击。", true); return; } }
        c.Ui.Selection.SetElementIds(ids); var ui = c.Ui.GetOpenUIViews().FirstOrDefault(u => u.ViewId == v.Id);
        if (_b.I("see") == 0) ui?.ZoomToFit(); else ui?.ZoomAndCenterRectangle(lo, hi); c.Ui.RefreshActiveView();
        var l = _b.Shown; int at = l.ToList().FindIndex(r => ReferenceEquals(r.Tag, h)); _b.Tell($"第 {at + 1}/{l.Count} 处：{h.A} 碰到 {h.B}，{h.What}。");
    }
}
