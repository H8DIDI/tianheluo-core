using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;

namespace KaifaTools.AutoSave;

/// <summary>常驻小窗。没选方式、没点开始之前什么都不存。</summary>
internal sealed class SavePanel : Form
{
    private readonly SaveBridge _bridge;
    private readonly DataGridView _grid = new DataGridView();
    private readonly RadioButton _remind = new RadioButton { Text = "只提醒，我自己存", AutoSize = true }, _auto = new RadioButton { Text = "自动保存（先备份上一版）", AutoSize = true };
    private readonly NumericUpDown _min = new NumericUpDown { Minimum = 5, Maximum = 240, Value = 15, Width = 56 }, _keep = new NumericUpDown { Minimum = 1, Maximum = 50, Value = 5, Width = 50 };
    private readonly Button _start = Btn("开始"), _now = Btn("现在就存勾选的"), _dir = Btn("备份文件夹");
    private readonly Label _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly System.Windows.Forms.Timer _tick = new System.Windows.Forms.Timer { Interval = 1000 };
    private readonly Dictionary<string, bool> _checked = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _last = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private List<DocRow> _docs = new List<DocRow>();
    private bool _running, _filling, _alert;
    private DateTime _due = DateTime.MaxValue;
    private int _n;

    private static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "data");
    private static string SettingsPath => Path.Combine(DataDir, "auto-save.json");

    private static Button Btn(string t) => new Button { Text = t, AutoSize = true, Height = 28, Padding = new Padding(6, 0, 6, 0), FlatStyle = FlatStyle.System };
    private static Label Lab(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };

    protected override bool ShowWithoutActivation => true;

    public SavePanel(SaveBridge bridge)
    {
        _bridge = bridge;
        _bridge.BackupRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "天河落自动备份");
        Text = "自动保存 · 没开启";
        Font = new Font("Microsoft YaHei UI", 9F);
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false;
        ClientSize = new Size(560, 330); MinimumSize = new Size(460, 280);

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersVisible = false; _grid.BackgroundColor = SystemColors.Window;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "管", Width = 36 });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打开的文件", Width = 220, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "改动", Width = 56, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状态", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, e) => { if (!_filling && e.ColumnIndex == 0 && e.RowIndex >= 0 && e.RowIndex < _docs.Count) _checked[_docs[e.RowIndex].Path] = _grid.Rows[e.RowIndex].Cells[0].Value is true; };

        var r1 = Row(_remind, _auto);
        var r2 = Row(Lab("每"), _min, Lab("分钟一次，备份留最近"), _keep, Lab("份"), _dir);
        var r3 = Row(_start, _now);
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(8) };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.Controls.Add(_grid); root.Controls.Add(r1); root.Controls.Add(r2); root.Controls.Add(r3); root.Controls.Add(_status);
        Controls.Add(root);

        LoadSettings();
        _start.Click += (_, _) => Safe(Toggle);
        _now.Click += (_, _) => Safe(SaveNow);
        _dir.Click += (_, _) => Safe(OpenDir);
        _min.ValueChanged += (_, _) => { if (_running) { Schedule(); SaveSettings(); } };
        _keep.ValueChanged += (_, _) => _bridge.Keep = (int)_keep.Value;
        _remind.CheckedChanged += (_, _) => { if (_running) { Alert(false); SaveSettings(); } };
        _bridge.Keep = (int)_keep.Value;
        _tick.Tick += (_, _) => Safe(Tick);
        _tick.Start();
        FormClosed += (_, _) => { _tick.Stop(); _tick.Dispose(); };
        Status("勾选要管的文件，选一种方式，再点「开始」。没点之前什么都不会存。");
        DpiFit.Apply(this);
    }

    private static FlowLayoutPanel Row(params Control[] c)
    {
        var p = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        p.Controls.AddRange(c);
        return p;
    }

    /// <summary>非模态窗口的事件里抛异常会带崩 Revit，一律接住写到状态栏。</summary>
    private void Safe(Action a) { try { a(); } catch (Exception ex) { Problem(ex.Message); } }

    private void Status(string s) => _status.Text = s;
    public void Problem(string s) => Status("出错了：" + s);

    // ───────────── 开始 / 计时 ─────────────

    private void Toggle()
    {
        if (_running) { _running = false; _start.Text = "开始"; Text = "自动保存 · 没开启"; Alert(false); Status("已停止。"); return; }
        if (!_remind.Checked && !_auto.Checked) { Status("先选一种方式：「只提醒」或「自动保存」。"); return; }
        if (Targets().Count == 0) { Status("没有勾选能保存的文件。"); return; }
        _running = true; _start.Text = "停止"; Text = "自动保存 · 已开启";
        Schedule(); SaveSettings();
    }

    private void Schedule() { _due = DateTime.Now.AddMinutes((double)_min.Value); }

    private List<string> Targets() => _docs.Where(d => d.WhyNot.Length == 0 && _checked.TryGetValue(d.Path, out bool on) && on).Select(d => d.Path).ToList();

    private void Tick()
    {
        if (++_n % 5 == 0) _bridge.RefreshList();
        if (!_running) return;
        var now = DateTime.Now;
        if (!SavePlan.ShouldFire(now, _due, IdleSeconds()))
        {
            if (!_alert) Status(now < _due ? $"{(_auto.Checked ? "自动保存" : "提醒")}还有 {Math.Ceiling((_due - now).TotalMinutes):0} 分钟。关掉这个窗口就停止。" : "到点了，等你停手几秒就存…");
            return;
        }
        Schedule();
        if (_auto.Checked) { _bridge.Save(Targets()); return; }
        var t = Targets();
        if (_docs.Any(d => d.Modified && t.Contains(d.Path))) Alert(true);
    }

    private void Alert(bool on)
    {
        _alert = on;
        _status.BackColor = on ? Color.FromArgb(255, 224, 130) : SystemColors.Control;
        if (on) { Status($"该存盘了：{DateTime.Now:HH:mm}，有文件改了还没存。按 Ctrl+S，或点「现在就存勾选的」。"); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; }
    }

    private void SaveNow()
    {
        var t = Targets();
        if (t.Count == 0) { Status("没有勾选能保存的文件。"); return; }
        Status("正在备份并保存…");
        _bridge.Save(t);
    }

    private void OpenDir()
    {
        Directory.CreateDirectory(_bridge.BackupRoot);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_bridge.BackupRoot) { UseShellExecute = true });
    }

    // ───────────── 桥回来的结果（都在主线程） ─────────────

    public void Saved(List<(string Path, bool Ok, string Text)> done)
    {
        foreach (var d in done) _last[d.Path] = d.Text;
        int bad = done.Count(d => !d.Ok);
        Alert(false);
        if (bad > 0) { _status.BackColor = Color.FromArgb(255, 205, 210); _alert = true; Status($"{bad} 个文件没存成，原因看「状态」一列。"); }
        else Status(DateTime.Now.ToString("HH:mm") + " 已存好。");
    }

    public void ShowDocs(List<DocRow> docs)
    {
        // 提醒之后用户自己存了，就把提醒收掉
        if (_alert && _remind.Checked && !docs.Any(d => d.Modified && _checked.TryGetValue(d.Path, out bool on) && on)) Alert(false);
        bool same = docs.Count == _docs.Count && _grid.Rows.Count == docs.Count && docs.Zip(_docs, (a, b) => a.Path == b.Path && a.Title == b.Title).All(x => x);
        _docs = docs;
        _filling = true;
        try
        {
            if (!same)
            {
                _grid.Rows.Clear();
                foreach (var d in docs)
                {
                    // 开启之后新打开的文件列出来但不自动勾，由用户决定
                    if (d.Path.Length > 0 && !_checked.ContainsKey(d.Path)) _checked[d.Path] = !_running && d.WhyNot.Length == 0;
                    int i = _grid.Rows.Add(d.WhyNot.Length == 0 && _checked[d.Path], d.Title, "", "");
                    _grid.Rows[i].Cells[1].ToolTipText = d.Path;
                }
            }
            for (int i = 0; i < docs.Count; i++)
            {
                var d = docs[i];
                bool no = d.WhyNot.Length > 0;
                _grid.Rows[i].Cells[0].ReadOnly = no;
                _grid.Rows[i].DefaultCellStyle.ForeColor = no ? Color.Gray : SystemColors.ControlText;
                _grid.Rows[i].Cells[2].Value = d.Modified ? "没存" : "";
                _grid.Rows[i].Cells[3].Value = no ? d.WhyNot : _last.TryGetValue(d.Path, out var t) ? t : "";
            }
        }
        finally { _filling = false; }
        // 另存为换了路径、或开启后又打开了别的文件时，标题上提醒一下，免得以为都管着
        int miss = docs.Count(d => d.WhyNot.Length == 0 && !(_checked.TryGetValue(d.Path, out bool on) && on));
        if (_running) Text = "自动保存 · 已开启" + (miss > 0 ? $"（有 {miss} 个文件没勾选）" : "");
    }

    // ───────────── 停手检测、设置 ─────────────

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size; public uint Time; }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput info);

    private static double IdleSeconds()
    {
        var i = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 1000.0 : 999;
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Dictionary<string, int> { ["mode"] = _auto.Checked ? 2 : _remind.Checked ? 1 : 0, ["minutes"] = (int)_min.Value, ["keep"] = (int)_keep.Value }));
        }
        catch (Exception) { }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var d = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(SettingsPath));
            if (d is null) return;
            if (d.TryGetValue("mode", out int m)) { _auto.Checked = m == 2; _remind.Checked = m == 1; }
            if (d.TryGetValue("minutes", out int n)) _min.Value = Math.Min(_min.Maximum, Math.Max(_min.Minimum, n));
            if (d.TryGetValue("keep", out int k)) _keep.Value = Math.Min(_keep.Maximum, Math.Max(_keep.Minimum, k));
        }
        catch (Exception) { }
    }
}
