using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>
/// 清单控件：左边分类带数量，右边能搜索、排序、逐项勾选的表格。用虚拟列表，几万行也不卡；不碰 Revit。
/// 用法：var t = new KitTable&lt;Row&gt;(("名称", 300), ("类别", 120)) { Cell = (r, c) => ..., Match = (r, q) => ..., GetOn = r => r.On, SetOn = (r, v) => r.On = v };
/// t.Groups(("wall", "墙", "说明"), …); t.GroupOf = r => r.Key;  往 t.Items 里加行，加完调 t.Refill()。
/// 不要勾选就不设 GetOn；不要分类就不调 Groups。
/// 按 Shift 选中一片后，点其中任一个勾，整片一起勾。设了 EditCol 和 Edit，那一列点一下就能直接改，也能从 Excel 粘贴一整列。
/// </summary>
internal sealed class KitTable<T> : UserControl where T : class
{
    public readonly List<T> Items = new List<T>();
    public Func<T, int, string> Cell = (_, _) => "";
    /// <summary>按数字或日期排序的列在这里给出比较值；返回 null 就按文字排。</summary>
    public Func<T, int, IComparable?> SortKey = (_, _) => null;
    public Func<T, string, bool> Match = (_, _) => true;
    public Func<T, bool>? GetOn; public Action<T, bool>? SetOn;
    public Func<T, string> GroupOf = _ => "";
    /// <summary>要提醒的行，字用橙色。</summary>
    public Func<T, bool> Warn = _ => false;
    /// <summary>表格空着时写什么。</summary>
    public string Empty = "没有内容";
    /// <summary>勾选变了。</summary>
    public event Action? Changed;
    /// <summary>双击一行。</summary>
    public event Action<T>? Open;
    /// <summary>能直接改的那一列（从 0 数）；-1 是都不能改。要先于显示设好。</summary>
    public int EditCol { get => _edit; set { _edit = value; _grid.ReadOnly = value < 0; _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2; foreach (DataGridViewColumn c in _grid.Columns) if (value >= 0) c.ReadOnly = c.Index != value + 1; if (value >= 0) _grid.Columns[value + 1].DefaultCellStyle.BackColor = Look.Soft; } }
    /// <summary>改完一格或粘贴了几格：（行，新文字）。里面只改数据，不要调 Refill。</summary>
    public Action<IList<(T Row, string Text)>>? Edit;

    private readonly ListBox _groups = new ListBox { Dock = DockStyle.Left, Width = 210, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30, IntegralHeight = false, BackColor = Look.Soft };
    private readonly TextBox _find = new TextBox { Left = 12, Top = 11, Width = 240 };
    private readonly Button _all = new Button { Text = "全选", Top = 8, Width = 64, Height = 28 }, _none = new Button { Text = "全不选", Top = 8, Width = 72, Height = 28 };
    private readonly Label _tip = new Label { Left = 12, Top = 42, Height = 20, Width = 560, ForeColor = Look.Mute, AutoEllipsis = true, Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right };
    private readonly Panel _bar = new Panel { Dock = DockStyle.Top, Height = 66, BackColor = Color.White };
    private readonly Label _hint = new Label { Text = "搜索名称、类别、编号", ForeColor = Look.Mute, BackColor = Color.White, Cursor = Cursors.IBeam, AutoSize = false, Left = 16, Top = 14, Width = 180, Height = 17 };
    private readonly Grid _grid = new Grid();
    private readonly Label _blank = new Label { TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Fill, ForeColor = Look.Mute, BackColor = Color.White, Visible = false };
    private readonly System.Windows.Forms.Timer _wait = new System.Windows.Forms.Timer { Interval = 180 };
    private readonly List<(string Key, string Name, string Tip)> _g = new List<(string, string, string)>();
    private readonly Dictionary<string, (int N, int On)> _count = new Dictionary<string, (int, int)>();
    private List<T> _view = new List<T>();
    private int _sort = -1, _edit = -1; private bool _desc, _checks, _took;

    /// <summary>表格本身。双缓冲，滚动不闪。</summary>
    private sealed class Grid : DataGridView
    {
        /// <summary>点了已选中那一片里的一个勾：整片一起勾，不让表格把选中改成单行。</summary>
        public Func<DataGridViewCellMouseEventArgs, bool>? Take; public Grid() { DoubleBuffered = true; }
        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e) { if (Take?.Invoke(e) != true) base.OnCellMouseDown(e); }
    }

    public KitTable(params (string Head, int Width)[] cols)
    {
        BackColor = Color.White;
        _grid.Dock = DockStyle.Fill; _grid.VirtualMode = true; _grid.ReadOnly = true; _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = _grid.AllowUserToResizeRows = false;
        _grid.RowHeadersVisible = false; _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; _grid.BorderStyle = BorderStyle.None; _grid.BackgroundColor = Color.White; _grid.GridColor = Look.Soft;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; _grid.EnableHeadersVisualStyles = false; _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing; _grid.ColumnHeadersHeight = 30; _grid.RowTemplate.Height = 28;
        _grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Look.Soft, ForeColor = Look.Mute, SelectionBackColor = Look.Soft, SelectionForeColor = Look.Mute, Alignment = DataGridViewContentAlignment.MiddleLeft };
        _grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.White, ForeColor = Look.Ink, SelectionBackColor = Look.BlueTint, SelectionForeColor = Look.Ink, Alignment = DataGridViewContentAlignment.MiddleLeft };
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "", Width = 36, Resizable = DataGridViewTriState.False, SortMode = DataGridViewColumnSortMode.NotSortable });
        foreach (var (h, w) in cols) _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, Width = w, SortMode = DataGridViewColumnSortMode.Programmatic });
        _grid.Columns[_grid.Columns.Count - 1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;

        _bar.Controls.AddRange(new Control[] { _hint, _find, _all, _none, _tip });
        _all.Left = 262; _none.Left = 330;
        Controls.Add(_grid); Controls.Add(_blank); Controls.Add(_bar); Controls.Add(_groups);
        _groups.Visible = false;

        _grid.CellValueNeeded += (_, e) => { if (e.RowIndex < _view.Count) e.Value = e.ColumnIndex == 0 ? _checks && GetOn!(_view[e.RowIndex]) : (object)Cell(_view[e.RowIndex], e.ColumnIndex - 1); };
        _grid.CellFormatting += (_, e) => { if (e.RowIndex >= 0 && e.RowIndex < _view.Count && Warn(_view[e.RowIndex])) e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = Look.Orange; };
        _grid.CellToolTipTextNeeded += (_, e) => { if (e.RowIndex >= 0 && e.RowIndex < _view.Count && e.ColumnIndex > 0) e.ToolTipText = Cell(_view[e.RowIndex], e.ColumnIndex - 1); };
        _grid.CellMouseClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.Button != MouseButtons.Left) return; if (_edit >= 0 && e.ColumnIndex == _edit + 1 && ModifierKeys == Keys.None && !_grid.IsCurrentCellInEditMode) { _grid.CurrentCell = _grid[e.ColumnIndex, e.RowIndex]; _grid.BeginEdit(true); return; }
            if (e.ColumnIndex != 0 || !_checks || _took) return;
            var one = _view[e.RowIndex]; Set((ModifierKeys & Keys.Shift) != 0 ? Selected.Concat(new[] { one }).Distinct().ToList() : new List<T> { one }, !GetOn!(one));
        };
        _grid.Take = e => { _took = _checks && e.ColumnIndex == 0 && e.RowIndex >= 0 && e.Button == MouseButtons.Left && ModifierKeys == Keys.None && _grid.SelectedRows.Count > 1 && _grid.Rows[e.RowIndex].Selected; if (_took) Set(Selected.ToList(), !GetOn!(_view[e.RowIndex])); return _took; };
        _grid.CellValuePushed += (_, e) => { if (_edit >= 0 && e.ColumnIndex == _edit + 1 && e.RowIndex < _view.Count) { var row = _view[e.RowIndex]; string v = (e.Value?.ToString() ?? "").Trim(); if (v != Cell(row, _edit)) Put(new[] { (row, v) }); } };
        _grid.EditingControlShowing += (_, e) => { e.Control!.KeyDown -= Paste; e.Control.KeyDown += Paste; };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0 && e.ColumnIndex != _edit + 1) Open?.Invoke(_view[e.RowIndex]); };
        _grid.KeyDown += (_, e) =>
        {
            Paste(null, e); if (e.Handled || e.KeyCode != Keys.Space || !_checks) return;
            var s = Selected.ToList(); if (s.Count > 0) Set(s, !s.All(GetOn!)); e.Handled = true;      // 选中一片，按空格一起勾
        };
        _grid.ColumnHeaderMouseClick += (_, e) => { if (e.ColumnIndex == 0) return; _desc = _sort == e.ColumnIndex - 1 && !_desc; _sort = e.ColumnIndex - 1; Refill(); };
        _groups.DrawItem += DrawGroup;
        _groups.SelectedIndexChanged += (_, _) => { Tip(); Filter(); };
        _wait.Tick += (_, _) => { _wait.Stop(); Filter(); };
        _find.TextChanged += (_, _) => { _hint.Visible = _find.TextLength == 0; _wait.Stop(); _wait.Start(); };
        _hint.Click += (_, _) => _find.Focus();
        _all.Click += (_, _) => Set(_view, true); _none.Click += (_, _) => Set(_view, false);
    }

    /// <summary>选中这一行并滚到看得见的地方。</summary>
    public void Show(T row)
    {
        int i = _view.IndexOf(row); if (i < 0) return; _grid.ClearSelection(); _grid.Rows[i].Selected = true;
        int top = _grid.FirstDisplayedScrollingRowIndex, n = Math.Max(1, _grid.DisplayedRowCount(false)); if (top < 0 || i < top || i >= top + n) _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, i - n / 2);
    }

    public int GroupWidth { set => _groups.Width = value; }
    public string Hint { set => _hint.Text = value; }
    /// <summary>当前显示出来的行（按分类和搜索筛过）。</summary>
    public IList<T> Shown => _view;
    public IEnumerable<T> Checked => GetOn == null ? Enumerable.Empty<T>() : Items.Where(GetOn);
    public IEnumerable<T> Selected => _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i < _view.Count).OrderBy(i => i).Select(i => _view[i]);

    public void Groups(params (string Key, string Name, string Tip)[] groups)
    {
        _g.Clear(); _g.AddRange(groups);
        _groups.Visible = groups.Length > 0; _groups.Items.Clear(); _groups.Items.Add("全部");
        foreach (var x in _g) _groups.Items.Add(x.Name);
        _groups.SelectedIndex = 0;
    }
    /// <summary>分类由数据决定时用：名字就是分类。没变就不动，变了也尽量留在原来那一类；只有一类就不显示。</summary>
    public void SetGroups(IList<string> names)
    {
        var l = names.Count > 1 ? names : new List<string>(); if (_g.Select(x => x.Key).SequenceEqual(l)) return;
        string at = _groups.SelectedIndex > 0 ? _g[_groups.SelectedIndex - 1].Key : ""; Groups(l.Select(n => (n, n, "")).ToArray()); if (at.Length > 0) Pick(at);
    }
    public void Pick(string key) { int i = _g.FindIndex(x => x.Key == key); _groups.SelectedIndex = i + 1; }

    /// <summary>行加减或内容变了以后调用：重新数、重新排、重画。</summary>
    public void Refill()
    {
        _checks = GetOn != null; _grid.Columns[0].Visible = _all.Visible = _none.Visible = _checks;
        if (_sort >= 0)
        {
            var key = Items.ToDictionary(x => x, x => SortKey(x, _sort)); var text = Items.ToDictionary(x => x, x => Cell(x, _sort));
            Items.Sort((a, b) => { int c = key[a] is { } p && key[b] is { } q ? p.CompareTo(q) : string.Compare(text[a], text[b], StringComparison.CurrentCulture); return _desc ? -c : c; });
            foreach (DataGridViewColumn c in _grid.Columns) if (c.Index > 0) c.HeaderCell.SortGlyphDirection = c.Index - 1 != _sort ? SortOrder.None : _desc ? SortOrder.Descending : SortOrder.Ascending;
        }
        Tip(); Count(); Filter();
    }

    private void Tip() => _tip.Text = _groups.SelectedIndex > 0 ? _g[_groups.SelectedIndex - 1].Tip : _checks ? "按住 Shift 选中几行，点一个勾，几行一起勾" + (Open != null ? "；双击一行去图上看。" : "。") : "";

    private void Count()
    {
        _count.Clear();
        foreach (var x in Items)
        {
            int on = _checks && GetOn!(x) ? 1 : 0; string k = GroupOf(x);
            foreach (string g in k.Length == 0 ? new[] { "" } : new[] { "", k }) { _count.TryGetValue(g, out var c); _count[g] = (c.N + 1, c.On + on); }
        }
        _groups.Invalidate();
    }

    private void Filter()
    {
        string q = _find.Text.Trim(), g = _groups.SelectedIndex > 0 ? _g[_groups.SelectedIndex - 1].Key : "";
        _view = Items.Where(x => (g.Length == 0 || GroupOf(x) == g) && (q.Length == 0 || Match(x, q))).ToList();
        _grid.ClearSelection(); _grid.RowCount = _view.Count; _grid.Invalidate();
        _blank.Text = q.Length > 0 ? "没有搜到「" + q + "」" : Empty; _blank.Visible = _view.Count == 0; _grid.Visible = _view.Count > 0;
    }

    private void Set(IEnumerable<T> rows, bool on)
    {
        if (!_checks) return;
        foreach (var r in rows) SetOn!(r, on);
        Count(); _grid.Invalidate(); Changed?.Invoke();
    }

    private void Put(IList<(T, string)> l) { if (l.Count == 0) return; Edit?.Invoke(l); Count(); _grid.Invalidate(); Changed?.Invoke(); }

    /// <summary>粘贴：从当前行往下，一行文字填一格。正在改一格、剪贴板里又只有一行时，交给输入框自己粘。</summary>
    private void Paste(object? from, KeyEventArgs e)
    {
        if (_edit < 0 || e.KeyCode != Keys.V || !e.Control || _grid.CurrentCell == null) return; string t; try { t = Clipboard.GetText(); } catch (System.Runtime.InteropServices.ExternalException) { return; }
        var l = t.TrimEnd('\r', '\n').Split('\n').Select(x => x.Trim('\r').Split('\t')[0].Trim()).ToList(); if (from != null && l.Count < 2) return;
        int at = _grid.CurrentCell.RowIndex; if (from != null) _grid.CancelEdit(); if (from != null) _grid.EndEdit(); PasteAt(at, l); e.Handled = e.SuppressKeyPress = true;
    }
    /// <summary>从第 at 行往下填；空的那几格不动。</summary>
    internal void PasteAt(int at, IList<string> l) => Put(l.Select((x, i) => (I: at + i, X: x)).Where(x => x.I < _view.Count && x.X.Length > 0).Select(x => (_view[x.I], x.X)).ToList());

    private void DrawGroup(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(sel ? Look.BlueTint : Look.Soft)) e.Graphics.FillRectangle(b, e.Bounds);
        _count.TryGetValue(e.Index == 0 ? "" : _g[e.Index - 1].Key, out var c);
        string n = c.N == 0 ? "" : _checks ? c.N > 9999 ? (c.On == c.N ? "全选 " : "") + c.N : $"{c.On}/{c.N}" : c.N.ToString();
        int pad = e.Bounds.Height * 2 / 5, w = TextRenderer.MeasureText(n, Font).Width;
        var color = sel ? Look.Blue : c.N == 0 ? Look.Mute : Look.Ink;
        TextRenderer.DrawText(e.Graphics, _groups.Items[e.Index].ToString(), Font, new Rectangle(e.Bounds.X + pad, e.Bounds.Y, e.Bounds.Width - pad * 2 - w, e.Bounds.Height), color, TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(e.Graphics, n, Font, new Rectangle(e.Bounds.Right - pad / 2 - w, e.Bounds.Y, w, e.Bounds.Height), sel ? Look.Blue : Look.Mute, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
    }

    /// <summary>Look.Apply 会给列表和表格加细框，这里是贴边排的，不要框。</summary>
    protected override void OnLoad(EventArgs e) { base.OnLoad(e); _grid.BorderStyle = _groups.BorderStyle = BorderStyle.None; _grid.GridColor = Look.Soft; }
    /// <summary>高分屏：DpiFit 不管列表框的行高。窗口按 DpiFit 放大后会走到这里。</summary>
    protected override void ScaleControl(SizeF f, BoundsSpecified s) { base.ScaleControl(f, s); if (f.Height > 1.01f) _groups.ItemHeight = Math.Min(255, (int)(_groups.ItemHeight * f.Height)); }
    protected override void Dispose(bool d) { if (d) _wait.Dispose(); base.Dispose(d); }
}
