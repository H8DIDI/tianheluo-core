using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using KaifaTools.Kit;

namespace KaifaTools.Cleanup;

/// <summary>模型清理的窗口：先出来，再一边扫描一边往里填；勾好了点一个按钮清完，结果写在底部。</summary>
internal sealed class CleanForm : Form
{
    private const string T = "模型清理";
    private readonly ICleanModel _m; private CleanRules _r;
    private readonly KitTable<Item> _t = new KitTable<Item>(("名称", 300), ("类别", 110), ("编号", 80), ("怎么处理", 300)) { Dock = DockStyle.Fill };
    private readonly Label _head = new Label { Left = 14, Top = 12, Width = 560, Height = 22, AutoEllipsis = true, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
    private readonly Label _say = new Label { Left = 14, Top = 8, Width = 480, Height = 40, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
    private readonly Button _go = new Button { Text = "先勾选要清理的", Width = 220, Height = 38, Enabled = false }, _csv = new Button { Text = "导出 Excel…", Width = 100, Height = 32 }, _again = new Button { Text = "重新扫描", Width = 88, Height = 32 };
    private readonly Button _set = new Button { Text = "设置…", Width = 76, Height = 28 }, _how = new Button { Text = "怎么用", Width = 76, Height = 28 };
    private readonly Panel _top = new Panel { Dock = DockStyle.Top, Height = 44 }, _foot = new Panel { Dock = DockStyle.Bottom, Height = 56 };
    private readonly System.Windows.Forms.Timer _pump = new System.Windows.Forms.Timer { Interval = 1 };
    private IEnumerator<string>? _scan; private string _after = ""; private bool _busy; private readonly Stopwatch _clock = new Stopwatch();
    private readonly List<Item> _keep = new List<Item>();
    public bool Changed;

    public CleanForm(ICleanModel m, CleanRules r)
    {
        _m = m; _r = r;
        Text = T; Font = Kit.Ui.Font; ClientSize = new Size(1040, 640); MinimumSize = new Size(860, 480); StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; ShowInTaskbar = false; BackColor = Color.White; KeyPreview = true;
        _t.Cell = (i, c) => c == 0 ? i.Name : c == 1 ? i.Cat : c == 2 ? i.Id.ToString() : i.Note.Length > 0 ? i.Note : i.Kind.Action;
        _t.SortKey = (i, c) => c == 2 ? i.Id : null;
        _t.Match = (i, q) => i.Match(q); _t.GetOn = i => i.On; _t.SetOn = (i, v) => i.On = v; _t.GroupOf = i => i.Kind.Key; _t.Warn = i => i.Failed;
        _t.Groups(Kind.All.Select(k => (k.Key, k.Name, k.Tip)).ToArray());
        _t.Changed += Refresh2; _t.Open += i => Try(() => _m.Locate(new[] { i }));

        _set.Top = _how.Top = 8; _set.Anchor = _how.Anchor = AnchorStyles.Top | AnchorStyles.Right; _set.Left = 1040 - 14 - 76; _how.Left = _set.Left - 84;
        _top.Width = _foot.Width = 1040; _head.Width = _how.Left - 28; _top.Controls.AddRange(new Control[] { _head, _set, _how });
        _go.Top = 9; _csv.Top = _again.Top = 12; _go.Left = 1040 - 14 - 220; _csv.Left = _go.Left - 110; _again.Left = _csv.Left - 96; _say.Width = _again.Left - 28;
        _go.Anchor = _csv.Anchor = _again.Anchor = AnchorStyles.Top | AnchorStyles.Right; _foot.Controls.AddRange(new Control[] { _say, _again, _csv, _go });
        Controls.Add(_t); Controls.Add(_top); Controls.Add(_foot);

        _set.Click += (_, _) => Settings(); _how.Click += (_, _) => CleanHelp.Show(this); _again.Click += (_, _) => Start(); _csv.Click += (_, _) => Export(); _go.Click += (_, _) => Go();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && !_busy) Close(); };
        _pump.Tick += (_, _) => Step();
        Shown += (_, _) => Start();
        FormClosing += (_, e) => { if (_busy) e.Cancel = true; else { _pump.Stop(); _scan?.Dispose(); } };
        Look.Danger(_go); Look.Link(_set); Look.Link(_how); Look.Apply(this); DpiFit.Apply(this);
    }

    // ───────── 扫描 ─────────
    private void Start()
    {
        _pump.Stop(); _scan?.Dispose(); _t.Items.Clear(); _t.Empty = "正在扫描…"; _t.Refill(); _go.Enabled = _again.Enabled = _csv.Enabled = false; _go.Text = "正在扫描…";
        _head.Text = _m.DocName + "　　正在扫描"; _clock.Restart();
        _scan = _m.Scan(_r, _t.Items).GetEnumerator(); _pump.Start();
    }

    private void Step()
    {
        if (_scan == null) return;
        _pump.Stop(); int before = _t.Items.Count; bool more;
        try { more = _scan.MoveNext(); }
        catch (Exception ex) { KitLog.Write(T, ex); _scan = null; _after = "扫描没完成，模型没有改动：" + ex.Message; Finish(); return; }
        if (_t.Items.Count != before) _t.Refill();
        if (more) { if (_after.Length == 0) _say.Text = _scan.Current; else _head.Text = _m.DocName + "　　" + _scan.Current; _pump.Start(); return; }
        _scan.Dispose(); _scan = null; Finish();
    }

    private void Finish()
    {
        if (_keep.Count > 0)                     // 上次没做成的：原因写回对应的行
        {
            var why = _keep.GroupBy(i => (i.Kind.Key, i.Id)).ToDictionary(g => g.Key, g => g.First().Note);
            foreach (var i in _t.Items) if (why.TryGetValue((i.Kind.Key, i.Id), out var n)) { i.Note = "没做成：" + n; i.Failed = true; i.On = false; }
            _keep.Clear();
        }
        _t.Empty = "这一类很干净，没有要清理的"; _t.Refill();
        _head.Text = $"{_m.DocName}　　警告 {_m.WarningCount} 条　　找到 {_t.Items.Count} 项（用时 {_clock.Elapsed.TotalSeconds:0.0} 秒）";
        if (_after.Length == 0) _say.Text = _t.Items.Count == 0 ? "模型很干净，没有要清理的。" : "稳妥的已经勾好，其余的看过再勾。清理后可以 Ctrl+Z 一次撤销。";
        _after = ""; _again.Enabled = _csv.Enabled = true; Refresh2();
    }

    private void Refresh2() { var on = _t.Checked.ToList(); _go.Text = CleanMath.ButtonText(on); if (on.Any(i => i.Kind.Deletes)) Look.Danger(_go); else Look.Main(_go); _go.Enabled = on.Count > 0 && _scan == null; }

    // ───────── 清理 ─────────
    private void Go()
    {
        var on = _t.Checked.ToList(); if (on.Count == 0) return;
        bool all = on.Any(i => i.Kind.Key == "purge") && _t.Items.Where(i => i.Kind.Key == "purge").All(i => i.On);
        _busy = true; _go.Enabled = _again.Enabled = _csv.Enabled = _set.Enabled = false; Cursor = Cursors.WaitCursor;
        try
        {
            var r = _m.Run(_r, on, all, s => { _say.Text = s; _say.Update(); });
            Changed |= r.Deleted + r.Fixed + r.Extra > 0;
            _keep.AddRange(r.Failed);
            var parts = new List<string>();
            if (r.Deleted > 0) parts.Add($"删除 {r.Deleted} 项"); if (r.Fixed > 0) parts.Add($"修正 {r.Fixed} 项"); if (r.Extra > 0) parts.Add($"又清掉冒出来的未使用项 {r.Extra} 个");
            _after = (parts.Count == 0 ? "没有改动" : "完成：" + string.Join("，", parts)) + $"。警告 {r.WarningsBefore} → {r.WarningsAfter} 条。" + (r.Failed.Count > 0 ? $"有 {r.Failed.Count} 项没做成，原因见橙色的行。" : "");
        }
        catch (Exception ex) { KitLog.Write(T, ex); _after = "没有完成，改动已全部撤回：" + ex.Message; }
        finally { _busy = false; Cursor = Cursors.Default; _set.Enabled = true; }
        _say.Text = _after; string keep = _after; Start(); _after = keep;
    }

    // ───────── 其他 ─────────
    private void Settings() { if (CleanSettings.Edit(_r) is { } r) { _r = r; Start(); } }

    private void Export()
    {
        using var d = new SaveFileDialog { Filter = "Excel 工作簿|*.xlsx", FileName = "模型清理清单.xlsx" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Try(() =>
        {
            Xlsx.Write(d.FileName, ("清单", new[] { "分类", "名称", "类别", "编号", "怎么处理", "勾选" }, _t.Shown.Select(i => new object[] { i.Kind.Name, i.Name, i.Cat, i.Id, i.Note.Length > 0 ? i.Note : i.Kind.Action, i.On ? "是" : "" })));
            _say.Text = $"已导出 {_t.Shown.Count} 行：" + d.FileName;
        });
    }

    private void Try(Action a)
    {
        try { a(); }
        catch (KitException ex) { _say.Text = ex.Message; }
        catch (IOException ex) { _say.Text = "没写成，文件可能正被打开：" + ex.Message; }
        catch (Exception ex) { KitLog.Write(T, ex); _say.Text = "没做成：" + ex.Message; }
    }

    protected override void Dispose(bool d) { if (d) _pump.Dispose(); base.Dispose(d); }
}

/// <summary>设置：记住上次，能存方案、恢复默认。</summary>
internal static class CleanSettings
{
    private const string Id = "model-cleanup";
    private static readonly CleanRules D = new CleanRules();

    public static CleanRules Load()
    {
        var m = new Memo(Id);
        double Num(string k, double def) => double.TryParse(m[k], out double v) ? v : def;
        return new CleanRules { KeepNewest = m["keep"] == "最新建的", TolMm = Num("tol", D.TolMm), MaxDeg = Num("deg", D.MaxDeg), MarkSep = m["sep"] ?? D.MarkSep, KeepNames = CleanRules.Words(m["names"] ?? ""), KeepCats = m["cats"] is { } c ? CleanRules.Words(c) : D.KeepCats, AllowHosts = m["hosts"] == "1", Again = m["again"] != "0" };
    }

    public static CleanRules? Edit(CleanRules r)
    {
        var a = new Ask("模型清理 · 设置", "改完会按新规则重新扫描。", Id) { OkText = "保存并重新扫描" }
            .Choice("keep", "重复构件留哪一个", new[] { "最早建的", "最新建的" }, r.KeepNewest ? 1 : 0, "带门窗的那个总是留下。")
            .Num("tol", "位置差多少以内算重叠 mm", r.TolMm, 0, 50)
            .Num("deg", "歪多少度以内才转正", r.MaxDeg, 0.001, 10, "超过这个角度的认为本来就是斜的，不动。")
            .Text("sep", "重复标记和编号之间加什么", r.MarkSep, false, "「-」会改成 M1-2、M1-3。")
            .Text("names", "名字里有这些字的不删", string.Join("、", r.KeepNames), false, "例：公司标准、图框。用顿号隔开。")
            .Text("cats", "这些类别的类型不清", string.Join("、", r.KeepCats), false, "例：电线、详图项目。用顿号隔开。")
            .Bool("hosts", "允许删除带门窗、设备的构件", r.AllowHosts, "默认不删，因为依附在上面的会跟着没。")
            .Bool("again", "未使用项全勾时，接着清掉新冒出来的", r.Again, "删掉一个族以后，它用的材质、嵌套族可能也没人用了。");
        return a.Help(CleanHelp.Clips).Show() ? Load() : null;
    }
}
