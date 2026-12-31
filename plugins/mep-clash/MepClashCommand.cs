using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.Kit;
using KaifaTools.MepClash;
using View = Autodesk.Revit.DB.View;

namespace KaifaTools.Commands;

/// <summary>管线碰撞检查：小窗一直开着，边查边列，双击跳到图上。只看不改模型。</summary>
public class MepClashCommand : KitCommand
{
    protected override string Title => "管线碰撞检查";
    internal override void Run(Ctx c) { if (!Resident.Reuse(ClashPanel.Id)) new ClashPanel(c.Ui.Selection.GetElementIds().Count > 0).Open(c.App); }
}

internal sealed class ClashPanel : Resident
{
    public const string Id = "mep-clash";
    private readonly ClashView _v = new ClashView(); private readonly Memo _memo = new Memo(Id), _done = new Memo(Id + "-done");
    private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = 15 };
    private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();
    private ClashScan? _scan; private bool _on, _again; private int _before, _shown = -1; private HashSet<string> _old = new HashSet<string>();

    /// <param name="picked">打开前图上已经选了东西，默认就查选中的。</param>
    public ClashPanel(bool picked) : base(Id, "管线碰撞检查", ClashView.W, ClashView.H + 40)
    {
        FormBorderStyle = FormBorderStyle.Sizable; MinimizeBox = MaximizeBox = true; MinimumSize = new System.Drawing.Size(820, 420); Controls.Add(_v); _v.BringToFront();
        _v.Scope.SelectedIndex = picked ? 0 : _memo["scope"] == "2" ? 2 : 1; _v.Mep.Checked = _memo["mep"] != "0"; _v.Frame.Checked = _memo["frame"] != "0"; _v.Wall.Checked = _memo["wall"] == "1"; _v.Link.Checked = _memo["link"] != "0";
        void On(Button b, Action a) => b.Click += (_, _) => Safe(a);
        On(_v.Go, () => { if (_on) Stop("停下了。"); else Post(app => Start(app, null)); }); On(_v.Again, () => Post(Recheck));
        On(_v.Prev, () => Move(-1)); On(_v.Next, () => Move(1)); On(_v.Pick, () => Post(PickAll)); On(_v.Save, Export);
        On(_v.Set, () => { if (ClashOpt.Edit()) Status("设置好了，下次检查生效。"); }); On(_v.Help, () => HowTo.Show("管线碰撞检查", ClashClips.All, this));
        _v.Table.Open += r => Safe(() => { _shown = _v.Table.Shown.IndexOf(r); Post(app => Show(app, r)); }); _v.Table.Changed += () => Safe(Remember);
        _tick.Tick += (_, _) => { if (_on && Waiting == 0) Post(Step); };
        FormClosed += (_, _) => { _on = false; _tick.Dispose(); Keep(); };
        Status("选好查哪些、和谁碰，点「开始检查」。只看不改模型。");
    }

    private void Keep()
    {
        if (_v.Scope.SelectedIndex > 0) _memo["scope"] = _v.Scope.SelectedIndex.ToString(); foreach (var (k, c) in new[] { ("mep", _v.Mep), ("frame", _v.Frame), ("wall", _v.Wall), ("link", _v.Link) }) _memo[k] = c.Checked ? "1" : "0"; _memo.Save();
    }

    // ───── 检查 ─────
    private void Start(UIApplication app, List<ElementId>? only)
    {
        if (_on) return; if (app.ActiveUIDocument is not { } u || u.Document.IsFamilyDocument) { Status("请先打开一个项目文件。"); return; }
        if (!_v.Mep.Checked && !_v.Frame.Checked && !_v.Wall.Checked) { Status("上面「和谁碰」至少勾一个。"); return; }
        Keep(); var d = u.Document; var o = ClashOpt.Load(); o.Mep = _v.Mep.Checked; o.Frame = _v.Frame.Checked; o.Wall = _v.Wall.Checked; o.Link = _v.Link.Checked;
        View view = u.ActiveGraphicalView ?? u.ActiveView; bool sheet = view is ViewSheet or ViewSchedule;
        if (only is null && _v.Scope.SelectedIndex == 1 && sheet) { Status("现在开着的是图纸或明细表，先切到平面或三维再查，或者改成「整个模型」。"); return; }
        var ids = only ?? (_v.Scope.SelectedIndex switch { 0 => u.Selection.GetElementIds().ToList(), 1 => ClashScan.All(d, view, o), _ => ClashScan.All(d, null, o) });
        var scan = new ClashScan(d, ids, o, only != null || _v.Scope.SelectedIndex == 0);
        if (scan.Total == 0) { Status(_v.Scope.SelectedIndex == 0 && only is null ? "图上没有选中管线。先选要查的，或者改成「当前视图里的」。" : "这个范围里没有管线。"); return; }
        _again = only != null; _before = _again ? _v.Table.Items.Count : 0; _old = new HashSet<string>((_done[Name(d)] ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        _scan = scan; _shown = -1; _v.Table.Items.Clear(); _v.Table.Empty = "正在查，查到一处列一处…"; _v.Table.Refill(); _clock.Restart(); _on = true; _v.Running(true); _v.Ready(false); _tick.Start(); Step(app);
    }

    private void Step(UIApplication app)
    {
        if (!_on || _scan is null) return;
        if (!_scan.Doc.IsValidObject) { Stop("项目关掉了，检查停了。"); return; }
        var add = _scan.Step(120);
        if (add.Count > 0) { foreach (var r in add) r.Done = _old.Contains(r.Key); _v.Table.Items.AddRange(add); _v.Table.Refill(); }
        if (_scan.Over) Stop(""); else Status($"正在查 {_scan.At}/{_scan.Total}，查到 {_scan.Rows.Count} 处…");
    }

    private void Stop(string why)
    {
        _on = false; _tick.Stop(); _clock.Stop(); int n = _v.Table.Items.Count, done = _v.Table.Checked.Count(); _v.Table.Empty = why.Length > 0 ? "还没查到碰撞就停了。" : "没有碰撞。"; _v.Table.Refill(); _v.Running(false); _v.Ready(n > 0);
        if (_scan is null) return;
        Status($"{why}查了 {_scan.At} 根，" + (n == 0 ? "没有碰撞" : $"{n} 处碰撞") + (_again ? $"（复查前 {_before} 处）" : "") + (done > 0 ? $"，其中 {done} 处以前勾过「处理过」" : "") + (_scan.Full ? "。列满了，后面的没再查，上限在「设置…」里改" : "") + (_scan.Bad > 0 ? $"。有 {_scan.Bad} 根 Revit 算不出相交，要自己看一眼" : "") + $"。用时 {_clock.Elapsed.TotalSeconds:0.0} 秒。" + (n > 0 ? "双击一行去图上看，处理过的打上勾。" : ""));
    }

    /// <summary>只重查清单里的管线。改管时新接上的弯头、短管也算进来。</summary>
    private void Recheck(UIApplication app)
    {
        if (_scan is null || !Same(app)) return; var d = _scan.Doc;
        var es = _v.Table.Items.SelectMany(r => r.LinkId == 0 ? new[] { r.A, r.B } : new[] { r.A }).Distinct().Select(i => d.GetElement(EidCompat.MakeEid(i))).Where(e => e != null).ToList();
        for (int hop = 0; hop < 2; hop++) es = es.Concat(es.SelectMany(Mep.Next).ToList()).GroupBy(e => e.Id).Select(g => g.First()).ToList();
        if (es.Count == 0) { _v.Table.Items.Clear(); _v.Table.Empty = "清单里的构件都删掉了。"; _v.Table.Refill(); _v.Ready(false); return; }
        Start(app, es.Select(e => e.Id).ToList());
    }

    private bool Same(UIApplication app)
    {
        if (_scan is { } s && s.Doc.IsValidObject && app.ActiveUIDocument is { } u && u.Document.Equals(s.Doc)) return true;
        Status("清单是另一个项目的，切回那个项目，或者重新检查。"); return false;
    }

    // ───── 清单 ─────
    private static string Name(Document d) => d.PathName.Length > 0 ? d.PathName : d.Title;
    /// <summary>勾过的记在文件里：清单里现在的按现在的勾，别的照旧。</summary>
    private void Remember()
    {
        if (_scan is null || !_scan.Doc.IsValidObject) return; foreach (var r in _v.Table.Items) if (r.Done) _old.Add(r.Key); else _old.Remove(r.Key);
        _done[Name(_scan.Doc)] = string.Join(" ", _old); _done.Save(); Status($"清单 {_v.Table.Items.Count} 处，处理过 {_v.Table.Checked.Count()} 处。");
    }

    private void Move(int by)
    {
        var l = _v.Table.Shown; if (l.Count == 0) return; if (l.Any(r => !r.Done)) do _shown = ((_shown < 0 && by < 0 ? 0 : _shown) + by + l.Count) % l.Count; while (l[_shown].Done); else _shown = (Math.Max(_shown, 0) + by + l.Count) % l.Count;
        var row = l[_shown]; Post(app => Show(app, row));
    }

    /// <summary>选中相撞的两个，把当前视图放大到碰撞处。链接里的构件选不中，只放大。</summary>
    private void Show(UIApplication app, ClashRow r)
    {
        if (!Same(app)) return; var u = app.ActiveUIDocument; var d = u.Document;
        var ids = (r.LinkId == 0 ? new[] { r.A, r.B } : new[] { r.A }).Select(EidCompat.MakeEid).Where(i => d.GetElement(i) != null).ToList();
        if (ids.Count == 0) { Status("这两个构件已经删掉了，点「改完复查」。"); return; }
        u.Selection.SetElementIds(ids); var v = u.ActiveGraphicalView; var ui = u.GetOpenUIViews().FirstOrDefault(x => v != null && x.ViewId == v.Id); double pad = K.Ft(ClashOpt.Load().Pad);
        if (v is null or ViewSheet || ui is null) { Status("已选中。切到平面或三维再双击，能放大到碰撞处。"); return; }
        ui.ZoomAndCenterRectangle(new XYZ(r.Box[0] - pad, r.Box[1] - pad, r.Box[2] - pad), new XYZ(r.Box[3] + pad, r.Box[4] + pad, r.Box[5] + pad)); u.RefreshActiveView();
        int at = _v.Table.Shown.IndexOf(r); Status($"第 {at + 1}/{_v.Table.Shown.Count} 处：{r.AText} 碰到 {r.BText}，重叠约 {r.Deep:0} mm" + (r.Link.Length > 0 ? $"，在链接「{r.Link}」里。" : "。"));
    }

    private void PickAll(UIApplication app)
    {
        if (!Same(app)) return; var d = app.ActiveUIDocument.Document; var l = _v.Table.Shown.Where(r => !r.Done).ToList();
        var ids = l.SelectMany(r => r.LinkId == 0 ? new[] { r.A, r.B } : new[] { r.A }).Distinct().Select(EidCompat.MakeEid).Where(i => d.GetElement(i) != null).ToList();
        app.ActiveUIDocument.Selection.SetElementIds(ids); Status($"选中了 {ids.Count} 个相撞的构件（勾过「处理过」的不选）。");
    }

    private void Export()
    {
        using var f = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = "管线碰撞清单.xlsx" }; if (f.ShowDialog(this) != DialogResult.OK) return;
        Xlsx.Write(f.FileName, ("碰撞清单", new[] { "序号", "管线", "碰到", "楼层", "重叠 mm", "链接文件", "处理过" }, _v.Table.Shown.Select((r, i) => new object[] { i + 1, r.AText, r.BText, r.Level, Math.Round(r.Deep), r.Link, r.Done ? "是" : "" }))); Status("已导出 " + f.FileName);
    }
}
