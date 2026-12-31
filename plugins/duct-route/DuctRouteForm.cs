using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.DuctRoute;

public enum ScopeKind { Selection, ScopeBox, WholeModel }
public enum ReqKind { Compute, Apply, Restore, Select, Cancel, DeleteDimsAndRetry, ImportResult, PickOne, CutWells, RestoreCuts, Round, Align, Check, GeneralCheck, JogPick, JogRestore, JogPlane, JogBundle, JogAuto, JogCorridor, JogPath }
public sealed record RouteRequest(ReqKind Kind, ScopeKind Scope = ScopeKind.Selection, long ScopeBoxId = 0, long SelectId = 0, RouteRules? Rules = null, string? Path = null);

public sealed class DuctRouteForm : Form
{
    public Action<RouteRequest>? Requested;
    readonly RadioButton _rSel = new() { Text = "选中的排管", Checked = true, AutoSize = true };
    readonly RadioButton _rBox = new() { Text = "范围框", AutoSize = true };
    readonly RadioButton _rAll = new() { Text = "整个模型（慢）", AutoSize = true };
    readonly ComboBox _boxes = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly TextBox _road = new() { Width = 80, Text = "道路" };
    readonly NumericUpDown _coverRoad = Num(1.2m, 0, 5, 0.1m), _coverOff = Num(0.7m, 0, 5, 0.1m), _cross = Num(0.2m, 0, 2, 0.05m), _slope = Num(8, 1, 30, 1), _floor = Num(0, -10, 10, 0.5m);
    readonly TextBox _ground = new() { Width = 70 };
    readonly CheckBox _pipes = new() { Text = "把水管当障碍", AutoSize = true };
    readonly Button _go = new() { Text = "计算", Width = 90, Height = 30 }, _apply = new() { Text = "写入 Revit", Width = 110, Height = 30, Enabled = false },
        _restore = new() { Text = "还原上一次", Width = 100, Height = 30 }, _dims = new() { Text = "删标注并重写", Width = 170, Height = 30, Visible = false }, _import = new() { Text = "导入 Rhino 结果…", Width = 150, Height = 30 },
        _pick = new() { Text = "只算一根", Width = 176, Height = 32 }, _cut = new() { Text = "在井处断开", Width = 176, Height = 32 }, _restoreCut = new() { Text = "还原断开", Width = 176, Height = 32 },
        _round = new() { Text = "标高取整", Width = 176, Height = 32 }, _align = new() { Text = "接头对齐", Width = 176, Height = 32 }, _check = new() { Text = "查排管碰撞", Width = 176, Height = 32 }, _gcheck = new() { Text = "查管线碰撞", Width = 176, Height = 32 }, _jog = new() { Text = "点一根，上下绕", Width = 176, Height = 32 }, _jogRestore = new() { Text = "还原绕行", Width = 176, Height = 32 }, _jogPlane = new() { Text = "点一根，左右绕", Width = 176, Height = 32 }, _jogBundle = new() { Text = "选中的一束一起左右绕", Width = 176, Height = 32 }, _jogAuto = new() { Text = "选中的多根自动绕", Width = 176, Height = 32 }, _jogCorridor = new() { Text = "走廊里互相错开", Width = 176, Height = 32 }, _jogPath = new() { Text = "沿障碍外沿绕", Width = 176, Height = 32 }, _stop = new() { Text = "停止", Width = 60, Height = 30, Enabled = false };
    readonly DataGridView _grid = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoGenerateColumns = false };
    readonly Label _status = new() { Dock = DockStyle.Fill, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
    readonly CheckBox _plane = new() { Text = "多根自动绕时走左右（会改平面位置）", AutoSize = true };
    /// <summary>「选中的多根自动绕」走左右还是上下。</summary>
    public bool AutoPlane => _plane.Checked;
    readonly TextBox _log = new() { BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    readonly CheckBox _onlyChanged = new() { Text = "只看有变化/有问题的", Checked = true, AutoSize = true };
    List<Bank> _all = new();

    static NumericUpDown Num(decimal v, decimal lo, decimal hi, decimal step) => new() { Minimum = lo, Maximum = hi, DecimalPlaces = step < 1 ? 2 : 0, Increment = step, Value = v, Width = 62 };

    public DuctRouteForm(RouteRules rules, int selectedCount)
    {
        Text = "排管竖向避让优化"; Width = 980; Height = 760; MinimumSize = new Size(820, 560); StartPosition = FormStartPosition.CenterScreen; TopMost = false;
        _rSel.Text = $"选中的排管（现选 {selectedCount} 根）";
        _coverRoad.Value = (decimal)rules.CoverRoadM; _coverOff.Value = (decimal)rules.CoverOffM; _cross.Value = (decimal)rules.ClearCrossM; _slope.Value = (decimal)rules.MaxSlopePct;
        _floor.Value = (decimal)rules.MinBottomM; _road.Text = rules.RoadKeyword; _pipes.Checked = rules.AvoidPipes; _ground.Text = rules.GroundM?.ToString("0.###") ?? "";
        if (selectedCount == 0) _rBox.Checked = true; _boxes.SelectedIndexChanged += (_, _) => { if (_boxes.Focused) _rBox.Checked = true; };

        FlowLayoutPanel Flow(params Control[] c) { var p = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(4, 2, 4, 2) }; p.Controls.AddRange(c); return p; }
        static Label Lab(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(4, 7, 0, 0) };
        // 一行两组：名字占一列，数占一列，对得齐
        var nums = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(4, 2, 4, 2) };
        void Pair(string t, Control c) { nums.Controls.Add(Lab(t)); nums.Controls.Add(c); }
        Pair("路面楼板类型里有", _road); Pair("路面覆土 m", _coverRoad); Pair("路外覆土 m", _coverOff); Pair("交叉净距 m", _cross); Pair("最大坡度 %", _slope); Pair("底标高下限 m", _floor); Pair("路外地面标高 m（空着就取最近的路面）", _ground);
        nums.Controls.Add(_pipes);
        // 分四页，一页一件事；每页的控件从下往上加
        var tabs = new TabControl { Dock = DockStyle.Fill };
        void Page(string t, params Control[] c) { var p = new TabPage(t) { BackColor = Color.White, Padding = new Padding(4) }; foreach (var x in c.Reverse()) p.Controls.Add(x); tabs.TabPages.Add(p); }
        Page("整体避让", Flow(Lab("查哪些"), _rSel, _rBox, _boxes, _rAll), nums, Flow(_go, _apply, _restore, _stop, _dims));
        Page("排管小工具", Flow(_pick, _round, _align), Flow(_cut, _restoreCut), Flow(_check, _import));
        Page("管线绕行", Flow(_jog, _jogPlane, _jogBundle), Flow(_jogAuto, _jogCorridor, _jogPath), Flow(_gcheck, _jogRestore), Flow(_plane));
        _import.Width = 176; _import.Height = 32;
        var demo = new Kit.DemoBox(RouteClips.All) { Dock = DockStyle.Right, Width = 300 };
        foreach (var (c, t) in new (Control, string)[] { (_go, "整体避让"), (_apply, "整体避让"), (_round, "标高取整"), (_align, "接头对齐"), (_cut, "在井处断开"), (_restoreCut, "在井处断开"), (_jog, "点一根，上下绕"), (_jogPlane, "点一根，左右绕"), (_jogBundle, "选中的一束一起左右绕"), (_jogAuto, "选中的一束一起左右绕"), (_jogCorridor, "走廊里互相错开"), (_jogPath, "沿障碍外沿绕") }) demo.Follow(c, t);
        tabs.SelectedIndexChanged += (_, _) => { demo.Play(new[] { "整体避让", "标高取整", "点一根，上下绕" }[tabs.SelectedIndex]); demo.Free(); };
        var head = new Panel { Dock = DockStyle.Top, Height = 262, Padding = new Padding(8, 8, 8, 4) }; head.Controls.Add(tabs); head.Controls.Add(demo);
        Kit.Look.Main(_go);

        _grid.Columns.AddRange(
            new DataGridViewTextBoxColumn { HeaderText = "编号", DataPropertyName = "Id", Width = 80 },
            new DataGridViewTextBoxColumn { HeaderText = "类别", Width = 55 },
            new DataGridViewTextBoxColumn { HeaderText = "族", Width = 200 },
            new DataGridViewTextBoxColumn { HeaderText = "长 m", Width = 55 },
            new DataGridViewTextBoxColumn { HeaderText = "原 起/止 底标高", Width = 120 },
            new DataGridViewTextBoxColumn { HeaderText = "新 起/止 底标高", Width = 120 },
            new DataGridViewTextBoxColumn { HeaderText = "起/止 变化 m", Width = 100 },
            new DataGridViewTextBoxColumn { HeaderText = "状态", Width = 110 });
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && _grid.Rows[e.RowIndex].Tag is long id) Requested?.Invoke(new RouteRequest(ReqKind.Select, SelectId: id)); };
        

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 400 };
        split.Panel1.Controls.Add(_grid); split.Panel2.Controls.Add(_log);
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 34 }; bottom.Controls.Add(_status); var help = Kit.Look.Link(Kit.HowTo.Button("排管避让", RouteClips.All)); help.Dock = DockStyle.Right; bottom.Controls.Add(help); _onlyChanged.Dock = DockStyle.Right; bottom.Controls.Add(_onlyChanged);
        Controls.Add(split); Controls.Add(bottom); Controls.Add(head);

        _go.Click += (_, _) => { Busy(true); Requested?.Invoke(new RouteRequest(ReqKind.Compute, CurrentScope(), BoxId(), Rules: ReadRules(rules))); };
        _apply.Click += (_, _) => { Busy(true); Requested?.Invoke(new RouteRequest(ReqKind.Apply)); };
        _restore.Click += (_, _) => { Busy(true); Requested?.Invoke(new RouteRequest(ReqKind.Restore)); };
        _stop.Click += (_, _) => Requested?.Invoke(new RouteRequest(ReqKind.Cancel));
        _import.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = "选择 Rhino 导出的标高结果", Filter = "JSON|*.json", InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools") };
            if (dlg.ShowDialog(this) == DialogResult.OK) { Busy(true); Requested?.Invoke(new RouteRequest(ReqKind.ImportResult, CurrentScope(), BoxId(), Rules: ReadRules(rules), Path: dlg.FileName)); }
        };
        _dims.Click += (_, _) => { if (MessageBox.Show(this, $"有 {_dims.Tag} 个尺寸标注引用了这些排管，改标高会让它们失效。\n删除这些标注（信息先备份到文件），然后重写这些排管？", "删标注并重写", MessageBoxButtons.OKCancel) == DialogResult.OK) { Busy(true); Requested?.Invoke(new RouteRequest(ReqKind.DeleteDimsAndRetry)); } };
        void Tool(Button b, ReqKind k, string? ask = null)
        {
            b.Click += (_, _) =>
            {
                if (ask is not null && MessageBox.Show(this, ask, b.Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                Busy(true); Requested?.Invoke(new RouteRequest(k, CurrentScope(), BoxId(), Rules: ReadRules(rules)));
            };
        }
        Tool(_pick, ReqKind.PickOne); Tool(_cut, ReqKind.CutWells); Tool(_round, ReqKind.Round); Tool(_align, ReqKind.Align); Tool(_check, ReqKind.Check); Tool(_gcheck, ReqKind.GeneralCheck); Tool(_jog, ReqKind.JogPick); Tool(_jogAuto, ReqKind.JogAuto); Tool(_jogCorridor, ReqKind.JogCorridor); Tool(_jogPath, ReqKind.JogPath); Tool(_jogBundle, ReqKind.JogBundle); Tool(_jogPlane, ReqKind.JogPlane); Tool(_jogRestore, ReqKind.JogRestore);
        Tool(_restoreCut, ReqKind.RestoreCuts, "按最近一次备份，把断开的排管接回去（删除多出来的段）？");
        _onlyChanged.CheckedChanged += (_, _) => Fill(_all);
        Kit.Look.Apply(this); DpiFit.Apply(this);
    }

    ScopeKind CurrentScope() => _rBox.Checked ? ScopeKind.ScopeBox : _rAll.Checked ? ScopeKind.WholeModel : ScopeKind.Selection;
    long BoxId() => _boxes.SelectedItem is BoxItem bi ? bi.Id : 0;
    sealed record BoxItem(long Id, string Name) { public override string ToString() => Name; }
    public void SetBoxes(IEnumerable<(long id, string name)> boxes) { _boxes.Items.Clear(); foreach (var (id, n) in boxes) _boxes.Items.Add(new BoxItem(id, n)); if (_boxes.Items.Count > 0) _boxes.SelectedIndex = 0; }

    RouteRules ReadRules(RouteRules baseRules)
    {
        var r = RouteRules.Load(out _);
        r.CoverRoadM = (double)_coverRoad.Value; r.CoverOffM = (double)_coverOff.Value; r.ClearCrossM = (double)_cross.Value; r.MaxSlopePct = (double)_slope.Value;
        r.MinBottomM = (double)_floor.Value; r.RoadKeyword = _road.Text.Trim(); r.AvoidPipes = _pipes.Checked;
        r.GroundM = double.TryParse(_ground.Text, out var g) ? g : null;
        return r;
    }

    public void Busy(bool b) { _go.Enabled = !b; _restore.Enabled = !b; _stop.Enabled = b; if (b) _apply.Enabled = false; UseWaitCursor = false; }
    public void SetBlocked(int banks, int dims) { _dims.Visible = banks > 0; _dims.Tag = dims; _dims.Text = $"删标注并重写（{banks} 根）"; }
    public void ShowMessage(string msg) { _status.Text = msg; Log(msg); }
    public void Log(string msg) { _log.AppendText($"{DateTime.Now:HH:mm:ss}  {msg}\r\n"); }

    public void ShowResult(List<Bank> banks, string summary)
    {
        _all = banks; Fill(banks); _status.Text = summary; Log(summary); Busy(false);
        _apply.Enabled = banks.Any(b => b.Changed); if (_apply.Enabled) { Kit.Look.Main(_apply); Kit.Look.Plain(_go); } else { Kit.Look.Main(_go); Kit.Look.Plain(_apply); }
    }

    void Tint(int row, Color c) { var s = _grid.Rows[row].Cells[7].Style; s.ForeColor = s.SelectionForeColor = c; }

    void Fill(List<Bank> banks)
    {
        _grid.Rows.Clear();
        foreach (var b in banks.OrderByDescending(x => x.Status.Contains("碰撞") || x.Status.Contains("覆土")).ThenByDescending(x => x.Changed).ThenBy(x => x.Id))
        {
            if (_onlyChanged.Checked && !b.Changed && b.Status is "无需改") continue;
            int i = _grid.Rows.Add(b.Id, b.Kind, b.Family.Length > 22 ? b.Family[..22] : b.Family, b.L.ToString("0.0"), $"{b.O0:0.00} / {b.O1:0.00}", $"{b.Z0:0.00} / {b.Z1:0.00}",
                $"{b.Z0 - b.O0:+0.00;-0.00;0} / {b.Z1 - b.O1:+0.00;-0.00;0}", b.Status);
            _grid.Rows[i].Tag = b.Id;
            if (b.Detail.Length > 0) foreach (DataGridViewCell c in _grid.Rows[i].Cells) c.ToolTipText = b.Detail;
            if (b.Status.Contains("碰撞") || b.Status.Contains("覆土")) Tint(i, Kit.Look.Orange);
            else if (b.Changed) Tint(i, Kit.Look.Blue);
        }
    }
}
