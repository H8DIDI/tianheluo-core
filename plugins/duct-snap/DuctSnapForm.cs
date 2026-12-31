using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.DuctSnap;

public enum DuctSnapRequestKind { Jump, Recheck, Apply }

public sealed record DuctSnapRequest(DuctSnapRequestKind Kind, long Id = 0, IReadOnlyList<(long BankId, int End)>? Excluded = null);

/// <summary>
/// Modeless list of the bank ends near wells. Revit work is only requested here, never done here, so the window
/// never blocks Revit and stays open after a jump, a recheck or an apply.
/// </summary>
public sealed class DuctSnapForm : Form
{
    public const string FilterTodo = "需处理（可修改 + 需人工）";
    public const string FilterReady = "只看可修改";
    public const string FilterManual = "只看需人工";
    public const string FilterFit = "只看已贴合";
    public const string FilterAll = "全部";

    private SnapReport _report;
    private readonly BindingList<SnapRow> _shown = new();
    private readonly DataGridView _grid = new();
    private readonly Label _summary = new();
    private readonly Label _notes = new();
    private readonly ComboBox _filter = new();
    private readonly TextBox _search = new();
    private string _summaryBase = "";
    private readonly CheckBox _pin = new();
    private readonly NumericUpDown _into = new();
    private readonly Button _go;

    public Action<DuctSnapRequest>? Requested { get; set; }

    public DuctSnapForm(SnapReport report)
    {
        _report = report;
        Text = "排管贴井内壁";
        Font = new Font("Microsoft YaHei UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1280, 800);
        MinimumSize = new Size(820, 540);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        var top = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8, 6, 8, 2) };
        top.Controls.Add(new Label { AutoSize = true, Text = "显示：", Padding = new Padding(0, 6, 0, 0) });
        _filter.DropDownStyle = ComboBoxStyle.DropDownList;
        _filter.Items.AddRange(new object[] { FilterTodo, FilterReady, FilterManual, FilterFit, FilterAll });
        _filter.SelectedIndex = 0;
        _filter.Width = 240;
        _filter.SelectedIndexChanged += (_, _) => RefreshShown();
        top.Controls.Add(_filter);
        top.Controls.Add(new Label { AutoSize = true, Text = "查找（排管ID / 井ID / 族名）：", Padding = new Padding(0, 6, 0, 0) });
        _search.Width = 220;
        _search.TextChanged += (_, _) => RefreshShown();
        top.Controls.Add(_search);
        _pin.AutoSize = true;
        _pin.Text = "锁定在最前";
        _pin.Margin = new Padding(12, 4, 0, 0);
        _pin.CheckedChanged += (_, _) => TopMost = _pin.Checked;
        top.Controls.Add(_pin);
        var help = Kit.Look.Link(Kit.HowTo.Button("排管贴井内壁", SnapClips.All)); help.Margin = new Padding(12, 0, 0, 0); top.Controls.Add(help);
        root.Controls.Add(top, 0, 0);

        _summary.AutoSize = true;
        _summary.MaximumSize = new Size(1240, 0);
        _summary.Padding = new Padding(10, 4, 10, 4);
        root.Controls.Add(_summary, 0, 1);

        _grid.Dock = DockStyle.Fill;
        _grid.AutoGenerateColumns = false;
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersVisible = false;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.MultiSelect = false;
        _grid.BackgroundColor = Color.White;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.False; // one-line headers: the columns size to them
        _grid.DataSource = _shown;
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) Jump(); };
        _grid.CellBeginEdit += (_, e) => { if (_grid.Rows[e.RowIndex].DataBoundItem is SnapRow { Status: not "可修改" }) e.Cancel = true; };      // 只有能改的才能勾
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) { _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); UpdateSummaryCounts(); } };
        _grid.DataBindingComplete += (_, _) => ColourRows();
        // Columns fit their content (short headers); the note takes the rest of the width and does not wrap,
        // so every row keeps one height. The full note is in the cell's tooltip.
        void Col(string header, string prop, bool fill = false, int min = 40)
        {
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = prop, HeaderText = header, DataPropertyName = prop, ReadOnly = true, MinimumWidth = min,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.DisplayedCells,
            });
        }
        _grid.Columns.Insert(0, new DataGridViewCheckBoxColumn
        {
            Name = nameof(SnapRow.Checked), HeaderText = "执行", DataPropertyName = nameof(SnapRow.Checked),
            AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 52,
        });
        Col("状态", nameof(SnapRow.Status), min: 64);
        Col("动作", nameof(SnapRow.Action), min: 96);
        Col("移动mm", nameof(SnapRow.Move));
        Col("排管ID", nameof(SnapRow.BankId), min: 70);
        Col("端", nameof(SnapRow.End), min: 48);
        Col("本端 X,Y,Z", nameof(SnapRow.EndXyz));
        Col("对端 X,Y,Z", nameof(SnapRow.OtherXyz));
        Col("长mm", nameof(SnapRow.LengthMm));
        Col("井ID", nameof(SnapRow.WellId), min: 70);
        Col("井族", nameof(SnapRow.WellFamily), min: 110);
        Col("转角°", nameof(SnapRow.TurnDeg));
        Col("井内腔(外接框)", nameof(SnapRow.CavityText));
        Col("起点标高 改前→后", nameof(SnapRow.StartZ));
        Col("终点标高 改前→后", nameof(SnapRow.EndZ));
        Col("排管族", nameof(SnapRow.BankFamily), min: 120);
        Col("说明", nameof(SnapRow.Note), fill: true, min: 160);
        _grid.Columns[nameof(SnapRow.Note)]!.MinimumWidth = 260;
        _grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
        _grid.RowTemplate.Height = 22;
        _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
        root.Controls.Add(_grid, 0, 2);

        _notes.AutoSize = true;
        _notes.MaximumSize = new Size(1240, 0);
        _notes.Padding = new Padding(10, 2, 10, 2);
        _notes.ForeColor = Kit.Look.Mute;
        root.Controls.Add(_notes, 0, 3);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 8) };
        // 伸进井内壁的长度：改了点「重新检查」生效（同时写回规则文件，下次打开还在）
        buttons.Controls.Add(new Label { AutoSize = true, Text = "端头伸进井内壁", Padding = new Padding(0, 8, 0, 0) });
        _into.Minimum = 0;
        _into.Maximum = 1000;
        _into.Increment = 10;
        _into.Width = 64;
        _into.Margin = new Padding(3, 5, 3, 3);
        _into.Value = (decimal)Math.Max(0, Math.Min(DuctSnapRules.Load(out _).IntoWallMm, 1000));
        buttons.Controls.Add(_into);
        buttons.Controls.Add(new Label { AutoSize = true, Text = "mm（0=贴平内壁）", Padding = new Padding(0, 8, 12, 0) });
        buttons.Controls.Add(Btn("重新检查", () => { SaveInto(); Requested?.Invoke(new DuctSnapRequest(DuctSnapRequestKind.Recheck)); }));
        _go = Btn("贴合", Apply); Kit.Look.Main(_go); buttons.Controls.Add(_go);
        buttons.Controls.Add(Btn("去图上看", Jump));
        buttons.Controls.Add(Btn("导出表格", ExportCsv));
        buttons.Controls.Add(Btn("设置…", Settings));
        buttons.Controls.Add(Btn("关闭", Close));
        root.Controls.Add(buttons, 0, 4);

        Kit.Look.Apply(this); DpiFit.Apply(this);
        ShowReport(report, null);
    }

    /// <summary>Called by the command after a recheck or an apply: show the new result and keep the window open.</summary>
    public void Update(SnapReport report, string? message = null)
    {
        _report = report;
        ShowReport(report, message);
    }

    private void ShowReport(SnapReport report, string? message)
    {
        _summaryBase = report.Summary + (message is null ? "" : "\n" + message);
        UpdateSummaryCounts();
        var notes = new List<string>();
        if (report.RulesError is not null) notes.Add("⚠ " + report.RulesError);
        notes.AddRange(report.Notes);
        _notes.Text = string.Join("\n", notes);
        RefreshShown();
    }

    /// <summary>Shows a one-line message above the notes (used for errors and for requests that could not run).</summary>
    public void ShowMessage(string text)
    {
        _notes.Text = text + "\n" + _notes.Text;
    }

    private static Button Btn(string text, Action onClick)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 0, 10, 0) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void RefreshShown()
    {
        string f = _filter.SelectedItem as string ?? FilterTodo;
        IEnumerable<SnapRow> q = f switch
        {
            FilterReady => _report.Rows.Where(r => r.Status == "可修改"),
            FilterManual => _report.Rows.Where(r => r.Status == "需人工"),
            FilterFit => _report.Rows.Where(r => r.Status == "已贴合"),
            FilterAll => _report.Rows,
            _ => _report.Rows.Where(r => r.Status != "已贴合"),
        };
        string text = _search.Text.Trim();
        if (text.Length > 0)
            q = q.Where(r => r.BankId.ToString().Contains(text, StringComparison.Ordinal)
                          || r.WellId.ToString().Contains(text, StringComparison.Ordinal)
                          || r.BankFamily.Contains(text, StringComparison.OrdinalIgnoreCase)
                          || r.WellFamily.Contains(text, StringComparison.OrdinalIgnoreCase));
        var list = q.ToList();
        _shown.RaiseListChangedEvents = false;
        _shown.Clear();
        foreach (var r in list) _shown.Add(r);
        _shown.RaiseListChangedEvents = true;
        _shown.ResetBindings();
    }

    private void ColourRows()
    {
        foreach (DataGridViewRow r in _grid.Rows)
        {
            if (r.DataBoundItem is not SnapRow row) continue;
            var c = row.Status switch { "可修改" => Kit.Look.Blue, "需人工" => Kit.Look.Orange, _ => Kit.Look.Mute };
            r.Cells[nameof(SnapRow.Status)].Style.ForeColor = r.Cells[nameof(SnapRow.Status)].Style.SelectionForeColor = c;
            r.Cells[nameof(SnapRow.Note)].ToolTipText = row.Note; // the full note, since the cell does not wrap
        }
    }

    private void Jump()
    {
        if (_grid.CurrentRow?.DataBoundItem is not SnapRow row)
        {
            _notes.Text = "先在表格里点一行（排管）。\n" + _notes.Text;
            return;
        }
        Requested?.Invoke(new DuctSnapRequest(DuctSnapRequestKind.Jump, row.BankId));
    }

    /// <summary>How many ends the 执行 column currently selects; shown under the summary so the user sees what will be written.</summary>
    private void UpdateSummaryCounts()
    {
        int chosen = _report.Rows.Count(r => r.Checked && r.Status == "可修改");
        _summary.Text = _summaryBase + $"\n勾选了 {chosen} 个端点。只改平面位置，标高不变；写入后逐根核对，不对就整次撤销。";
        _go.Text = chosen > 0 ? $"贴合 {chosen} 个" : "贴合"; _go.Enabled = chosen > 0;
    }

    private void Apply()
    {
        if (Math.Abs(DuctSnapRules.Load(out _).IntoWallMm - (double)_into.Value) >= 0.01)
        {
            SaveInto(); ShowMessage($"「端头伸进井内壁」改成了 {_into.Value} mm，正在按新的数重新检查，看过再点「贴合」。");
            Requested?.Invoke(new DuctSnapRequest(DuctSnapRequestKind.Recheck)); return;
        }
        var excluded = _report.Rows.Where(r => r.Status == "可修改" && !r.Checked).Select(r => (r.BankId, r.EndIndex)).ToList();
        if (!_report.Rows.Any(r => r.Status == "可修改" && r.Checked)) { ShowMessage("没有勾选能修改的端点。"); return; }
        ShowMessage("正在贴合…"); Requested?.Invoke(new DuctSnapRequest(DuctSnapRequestKind.Apply, Excluded: excluded));
    }

    private void ExportCsv()
    {
        try
        {
            string path = DuctSnapCsv.Write(_report.Rows);
            _notes.Text = "已导出：" + path + "\n" + _notes.Text;
        }
        catch (Exception ex)
        {
            _notes.Text = "导出失败：" + ex.Message + "\n" + _notes.Text;
        }
    }

    /// <summary>Writes the 伸进内壁 box back to the rules file when it differs (the engine reads the file on every run).</summary>
    private void SaveInto()
    {
        try
        {
            var rules = DuctSnapRules.Load(out var err);
            if (err is not null) return;                       // never overwrite a file the user is editing by hand
            double v = (double)_into.Value;
            if (Math.Abs(rules.IntoWallMm - v) < 0.01) return;
            rules.IntoWallMm = v;
            DuctSnapRules.Save(rules);
        }
        catch { }
    }

    /// <summary>原来要手改规则文件，现在在窗口里填。规则还存在同一个文件里。</summary>
    private void Settings()
    {
        var r = DuctSnapRules.Load(out var err); if (err is not null) { ShowMessage(err); return; }
        if (!SettingsAsk(r, out var a)) return;
        r.MaxExtendMm = a.N("ext"); r.MaxTrimMm = a.N("trim"); r.MaxEdgeTrimMm = a.N("edge"); r.ToleranceMm = a.N("tol"); r.MinLengthMm = a.N("min");
        r.DuctKeywords = Words(a.S("duct")); r.WellPrefixes = Words(a.S("well")); r.Exclude = Words(a.S("no")); DuctSnapRules.Save(r);
        ShowMessage("设置好了，正在重新检查…"); Requested?.Invoke(new DuctSnapRequest(DuctSnapRequestKind.Recheck));
    }
    private static string[] Words(string s) => s.Split(new[] { ',', '，', '、' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();

    private static bool SettingsAsk(DuctSnapRules r, out Kit.Ask a)
    {
        var m = new Kit.Memo("duct-snap-set");      // 以规则文件里的数为准，别的机器拷来的规则也认
        foreach (var (k, v) in new[] { ("ext", r.MaxExtendMm), ("trim", r.MaxTrimMm), ("edge", r.MaxEdgeTrimMm), ("tol", r.ToleranceMm), ("min", r.MinLengthMm) }) m[k] = v.ToString("0.####");
        m["duct"] = string.Join("，", r.DuctKeywords); m["well"] = string.Join("，", r.WellPrefixes); m["no"] = string.Join("，", r.Exclude); m.Save(); var d = new DuctSnapRules();
        a = new Kit.Ask("排管贴井内壁设置", "", "duct-snap-set") { OkText = "保存" }
            .Num("ext", "离内壁多远以内就延伸 mm", d.MaxExtendMm, 0, 20000).Num("trim", "伸进井里多长以内就修剪 mm", d.MaxTrimMm, 0, 20000).Num("edge", "走在井壁里，多出多长以内就剪到井边 mm", d.MaxEdgeTrimMm, 0, 20000)
            .Num("tol", "差多少以内算已经贴好 mm", d.ToleranceMm, 0, 500).Num("min", "改完短于多少就不改 mm", d.MinLengthMm, 0, 20000)
            .Text("duct", "排管族名里有这些字", string.Join("，", d.DuctKeywords), true, "几个字之间用逗号隔开。").Text("well", "井的族名以这些字开头", string.Join("，", d.WellPrefixes), true).Text("no", "族名里有这些字的不动", string.Join("，", d.Exclude));
        return a.Show();
    }
}
