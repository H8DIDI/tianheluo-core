using System.Drawing;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>
/// 清单控件：左边分类带数量，右边能搜索、排序、逐项勾选的表格。用虚拟列表，几万行也不卡；不碰 Revit。
/// 用法：var t = new KitTable&lt;Row&gt;(("名称", 300), ("类别", 120)) { Cell = (r, c) => ..., Match = (r, q) => ..., GetOn = r => r.On, SetOn = (r, v) => r.On = v };
/// t.Groups(("wall", "墙", "说明"), …); t.GroupOf = r => r.Key;  往 t.Items 里加行，加完调 t.Refill()。
/// 不要勾选就不设 GetOn；不要分类就不调 Groups。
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
    private int _sort = -1; private bool _desc, _checks;

    /// <summary>表格本身。双缓冲，滚动不闪。</summary>
    private sealed class Grid : DataGridView { public Grid() { DoubleBuffered = true; } }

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
            if (e.RowIndex < 0 || e.ColumnIndex != 0 || !_checks || e.Button != MouseButtons.Left) return;
            Set(new[] { _view[e.RowIndex] }, !GetOn!(_view[e.RowIndex]));
        };
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && e.ColumnIndex > 0) Open?.Invoke(_view[e.RowIndex]); };
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || !_checks) return;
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

    private void Tip() => _tip.Text = _groups.SelectedIndex > 0 ? _g[_groups.SelectedIndex - 1].Tip : _checks ? "选中几行按空格一起勾选" + (Open != null ? "，双击一行去图上看。" : "。") : "";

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
