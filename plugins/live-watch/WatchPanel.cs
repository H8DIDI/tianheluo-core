using System.Drawing;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using KaifaTools.Kit;
using TextBox = System.Windows.Forms.TextBox;

namespace KaifaTools.LiveWatch;

/// <summary>常驻小窗：新建的构件按规则归工作集、切视图时换当前工作集、画完马上查碰撞。三样都默认不开。</summary>
internal sealed class WatchPanel : Resident
{
    public const string Id = "live-watch";
    private readonly CheckBox _ws = Cb("新建的构件按规则放进工作集"), _vw = Cb("切换视图时，按规则换当前工作集"), _cl = Cb("画完马上查碰撞（只查刚改的构件）"); private readonly TextBox _r1 = Tb("管道+消防=消防\r\n喷头=消防\r\n管道=给排水\r\n风管=暖通\r\n风道末端=暖通\r\n桥架=电气\r\n线管=电气\r\n墙=建筑\r\n结构=结构"), _r2 = Tb("给排水=给排水\r\n暖通=暖通\r\n电气=电气\r\n结构=结构"); private readonly ListView _list = new ListView { Dock = DockStyle.Fill, View = System.Windows.Forms.View.Details, FullRowSelect = true };
    private readonly Memo _memo = new Memo("live-watch"); private readonly HashSet<long> _add = new HashSet<long>(), _mod = new HashSet<long>(); private Document? _doc; private bool _busy, _queued;
    private static CheckBox Cb(string s) => new CheckBox { Text = s, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(2) }; private static TextBox Tb(string s) => new TextBox { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, Text = s };
    private static readonly BuiltInCategory[] Hard = { BuiltInCategory.OST_PipeCurves, BuiltInCategory.OST_DuctCurves, BuiltInCategory.OST_CableTray, BuiltInCategory.OST_Conduit, BuiltInCategory.OST_PipeFitting, BuiltInCategory.OST_DuctFitting, BuiltInCategory.OST_CableTrayFitting, BuiltInCategory.OST_PipeAccessory, BuiltInCategory.OST_DuctAccessory, BuiltInCategory.OST_MechanicalEquipment, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns };

    public WatchPanel() : base(Id, "实时助手", 520, 520)
    {
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1, Padding = new Padding(8) }; foreach (var (c, h) in new (System.Windows.Forms.Control, float)[] { (_ws, 0), (_r1, 35), (_vw, 0), (_r2, 20), (_cl, 0), (_list, 45) }) { t.RowStyles.Add(h > 0 ? new RowStyle(SizeType.Percent, h) : new RowStyle(SizeType.AutoSize)); t.Controls.Add(c); } Controls.Add(t); t.BringToFront(); _list.Columns.Add("刚画的", 200); _list.Columns.Add("碰到", 200); _list.Columns.Add("时间", 70);
        if (_memo["r1"] is { } a) _r1.Text = a.Replace("\n", "\r\n").Replace("\r\r", "\r"); if (_memo["r2"] is { } b) _r2.Text = b.Replace("\n", "\r\n").Replace("\r\r", "\r"); foreach (var c in new[] { _ws, _vw, _cl }) c.CheckedChanged += (_, _) => Safe(() => { Rules(); Status("开着：" + string.Join("、", new[] { _ws, _vw, _cl }.Where(x => x.Checked).Select(x => x.Text.Split('（')[0]).DefaultIfEmpty("都没开"))); }); _list.DoubleClick += (_, _) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is ElementId[] ids) Post(app => { var u = app.ActiveUIDocument; ids = ids.Where(i => u.Document.GetElement(i) != null).ToArray(); if (ids.Length > 0) { u.Selection.SetElementIds(ids); u.ShowElements(ids); } }); }; FormClosing += (_, _) => { _memo["r1"] = _r1.Text.Replace("\r\n", "\n"); _memo["r2"] = _r2.Text.Replace("\r\n", "\n"); _memo.Save(); };
        Status("规则写法：关键字=工作集名，几个词都要有就用 + 连。从上往下，先对上的算数。关掉这个窗口就全停了。");
    }
    private (List<(string[] Keys, string To)> A, List<(string[] Keys, string To)> B) Rules() => (WatchRules.Parse(_r1.Text), WatchRules.Parse(_r2.Text));
    protected override void Hook(UIApplication app) { app.Application.DocumentChanged += Changed; app.ViewActivated += OnView; }
    protected override void Unhook(UIApplication app) { app.Application.DocumentChanged -= Changed; app.ViewActivated -= OnView; }

    /// <summary>这里只记下编号，真正的处理等 Revit 空闲再做，不拖慢画图。撤销、重做带来的变化不管。</summary>
    private void Changed(object? s, DocumentChangedEventArgs e) => Safe(() =>
    {
        if (_busy || IsDisposed || !(_ws.Checked || _cl.Checked) || e.Operation != UndoOperation.TransactionCommitted) return; var d = e.GetDocument(); if (d.IsFamilyDocument || d.IsLinked) return; if (_doc is null || !_doc.IsValidObject || !_doc.Equals(d)) { _add.Clear(); _mod.Clear(); _doc = d; } foreach (var i in e.GetAddedElementIds()) { _add.Add(i.V()); _mod.Add(i.V()); } foreach (var i in e.GetModifiedElementIds()) _mod.Add(i.V()); if (_mod.Count > 0 && !_queued) { _queued = true; Post(Work); }
    });
    private void Work(UIApplication app)
    {
        _queued = false; var add = _add.ToList(); var mod = _mod.ToList(); _add.Clear(); _mod.Clear(); if (_doc is not { IsValidObject: true } d || d.IsReadOnly || d.IsModifiable) return; _busy = true; try { if (_ws.Checked && d.IsWorkshared) Sets(d, add); if (_cl.Checked) Clash(d, mod); } finally { _busy = false; }
    }
    private static List<Workset> Ws(Document d) => new FilteredWorksetCollector(d).OfKind(WorksetKind.UserWorkset).ToList();
    private void Sets(Document d, List<long> ids)
    {
        var r = Rules().A; var ws = Ws(d); var todo = new List<(Parameter P, int To, string N)>(); var miss = new HashSet<string>(); foreach (long i in ids) { var e = d.GetElement(EidCompat.MakeEid(i)); if (e?.Category is null || e.Category.CategoryType != CategoryType.Model || e is ElementType || e.GroupId != ElementId.InvalidElementId || e.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM) is not { IsReadOnly: false } p) continue; if (WatchRules.Match(r, $"{e.Category.Name} {K.TypeName(e)} {Mep.SystemName(e)} {Mep.SystemType(e)}") is not { } to) continue; var w = ws.FirstOrDefault(x => string.Equals(x.Name, to, StringComparison.OrdinalIgnoreCase)); if (w is null) miss.Add(to); else if (p.AsInteger() != w.Id.IntegerValue) todo.Add((p, w.Id.IntegerValue, w.Name)); }
        if (todo.Count > 0) { using var t = new Transaction(d, "归到工作集"); t.Start(); t.SetFailureHandlingOptions(t.GetFailureHandlingOptions().SetFailuresPreprocessor(new QuietFailures())); foreach (var x in todo) x.P.Set(x.To); if (t.Commit() == TransactionStatus.Committed) Status($"{DateTime.Now:HH:mm:ss} 把 {todo.Count} 个构件放进了 {string.Join("、", todo.Select(x => x.N).Distinct())}"); } if (miss.Count > 0) Status("模型里没有这些工作集：" + string.Join("、", miss));
    }
    private void Clash(Document d, List<long> ids)
    {
        var cat = new ElementMulticategoryFilter(Hard); var es = ids.Select(i => d.GetElement(EidCompat.MakeEid(i))).Where(e => e?.Category != null && e is not ElementType && cat.PassesFilter(e)).ToList(); if (es.Count == 0) return; if (es.Count > 60) { Status($"一次改了 {es.Count} 个构件，太多了没查，请用「任意类别碰撞检查」。"); return; } var gone = _list.Items.Cast<ListViewItem>().Where(x => x.Tag is ElementId[] t && (t.Any(i => d.GetElement(i) is null) || t.Any(i => ids.Contains(i.V())))).ToList(); foreach (var x in gone) x.Remove(); int n = 0; var seen = new HashSet<(long, long)>();
        foreach (var e in es) { if (e!.get_BoundingBox(null) is not { } b) continue; var skip = new HashSet<long>(Mep.Next(e).Select(x => x.Id.V())) { e.Id.V() }; IEnumerable<Element> hit; try { hit = new FilteredElementCollector(d).WhereElementIsNotElementType().WherePasses(cat).WherePasses(new BoundingBoxIntersectsFilter(new Outline(b.Min, b.Max))).WherePasses(new ElementIntersectsElementFilter(e)).ToList(); } catch (Autodesk.Revit.Exceptions.ArgumentException) { continue; } foreach (var h in hit) { if (skip.Contains(h.Id.V()) || !Mep.IsCurve(e) && !Mep.IsCurve(h) || !seen.Add((Math.Min(e.Id.V(), h.Id.V()), Math.Max(e.Id.V(), h.Id.V())))) continue; _list.Items.Insert(0, new ListViewItem(new[] { K.Label(e), K.Label(h), DateTime.Now.ToString("HH:mm:ss") }) { Tag = new[] { e.Id, h.Id }, ForeColor = System.Drawing.Color.Firebrick }); n++; } }
        while (_list.Items.Count > 200) _list.Items.RemoveAt(200); if (n > 0) Status($"刚改的构件碰到了 {n} 处，双击列表定位。没算链接模型。");
    }
    private void OnView(object? s, ViewActivatedEventArgs e) => Safe(() => { if (IsDisposed || !_vw.Checked || e.Document is not { IsWorkshared: true } d) return; var v = e.CurrentActiveView; string text = v.Name + " " + (d.GetElement(v.ViewTemplateId)?.Name ?? ""); if (WatchRules.Match(Rules().B, text) is not { } to) return; Post(app => { var a = app.ActiveUIDocument?.Document; if (a is not { IsWorkshared: true }) return; var w = Ws(a).FirstOrDefault(x => string.Equals(x.Name, to, StringComparison.OrdinalIgnoreCase)); if (w is null) { Status("模型里没有工作集：" + to); return; } var t = a.GetWorksetTable(); if (t.GetActiveWorksetId() != w.Id) { t.SetActiveWorksetId(w.Id); Status("当前工作集换成了「" + w.Name + "」"); } }); });
}
