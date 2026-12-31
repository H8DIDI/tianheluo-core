using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>上次填的值，存在 文档\KaifaTools\&lt;编号&gt;.txt，每行「键=值」。</summary>
internal sealed class Memo
{
    private readonly string _path; private readonly Dictionary<string, string> _d = new Dictionary<string, string>();
    public Memo(string id)
    {
        _path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", id + ".txt");
        try
        {
            if (File.Exists(_path)) foreach (var l in File.ReadAllLines(_path, Encoding.UTF8)) { int i = l.IndexOf('='); if (i > 0) _d[l.Substring(0, i)] = l.Substring(i + 1).Replace("\\n", "\r\n"); }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
    /// <summary>读一个方案文件（同样的「键=值」格式）。</summary>
    public static Dictionary<string, string> ReadFile(string path) { var d = new Dictionary<string, string>(); foreach (var l in File.ReadAllLines(path, Encoding.UTF8)) { int i = l.IndexOf('='); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1).Replace("\\n", "\r\n"); } return d; }
    public static void WriteFile(string path, Dictionary<string, string> d) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllLines(path, d.Select(p => p.Key + "=" + p.Value.Replace("\r\n", "\\n").Replace("\n", "\\n")), Encoding.UTF8); }
    public string? this[string k] { get => _d.TryGetValue(k, out var v) ? v : null; set => _d[k] = value ?? ""; }
    public void Save()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(_path)!); File.WriteAllLines(_path, _d.Select(p => p.Key + "=" + p.Value.Replace("\r\n", "\\n").Replace("\n", "\\n")), Encoding.UTF8); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>一排大按钮选一个动作；取消返回 -1。</summary>
internal static class Menu
{
    public static int Show(string title, string intro, params string[] items)
    {
        int pick = -1;
        using var f = new Form { Text = title, Font = Ui.Font, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, KeyPreview = true };
        int h = intro.Length == 0 ? 8 : 8 + Ui.TextHeight(intro, 436);
        if (intro.Length > 0) f.Controls.Add(new Label { Text = intro, Left = 12, Top = 8, Width = 436, Height = h - 4 });
        int y = h + 4;
        for (int i = 0; i < items.Length; i++)
        {
            int k = i;
            var b = new Button { Text = items[i], Left = 12, Top = y, Width = 436, Height = 36, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
            b.Click += (_, _) => { pick = k; f.DialogResult = DialogResult.OK; };
            f.Controls.Add(b); y += 41;
        }
        f.ClientSize = new Size(460, y + 6);
        f.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) f.DialogResult = DialogResult.Cancel; };
        Look.Apply(f); DpiFit.Apply(f);
        f.ShowDialog(Owner.Me);
        return pick;
    }
}

internal static class Ui
{
    public static readonly Font Font = new Font("Microsoft YaHei UI", 9F);
    public static int TextHeight(string s, int width) => (int)(TextRenderer.MeasureText(s, Font, new Size((int)(width * Scale), 9999), TextFormatFlags.WordBreak).Height / Scale) + 6;
    private static readonly float Scale = GetScale();
    private static float GetScale() { using var g = Graphics.FromHwnd(IntPtr.Zero); return Math.Max(1f, g.DpiX / 96f); }
}

/// <summary>
/// 参数窗口：一行一个参数，值会记住。用法：
/// var a = new Ask("标题", "说明", "记忆编号").Num("gap", "间距 mm", 50, 0).Choice("t", "类型", names); if (!a.Show()) return; a.N("gap")
/// </summary>
internal sealed class Ask
{
    private sealed class Row { public string Key = "", Label = "", Kind = ""; public string Def = ""; public double Min = double.MinValue, Max = double.MaxValue; public IList<string> Items = Array.Empty<string>(); public bool Required; public int Lines; public Control? C; public string Hint = ""; public string More = ""; public object? Group; public Func<List<string>?>? Load; }
    private readonly List<Row> _rows = new List<Row>();
    private readonly Dictionary<string, object> _v = new Dictionary<string, object>();
    private readonly string _title, _intro, _id; private readonly Memo _memo; private Func<Ask, Scene>? _scene;
    public string OkText = "下一步"; private IReadOnlyList<Clip>? _help;
    /// <summary>左下角加「怎么用」按钮，点开放动画。</summary>
    public Ask Help(params Clip[] clips) { _help = clips; return this; }
    public Ask(string title, string intro, string memo) { _title = title; _intro = intro; _id = memo; _memo = new Memo(memo); }
    /// <summary>右边加三维预览：参数一改就重画。f 里照常用 a.N / a.I / a.B 取当前值；这组值做不出来时抛 KitException 说明原因。</summary>
    public Ask Preview(Func<Ask, Scene> f) { _scene = f; return this; }

    public Ask Num(string k, string label, double def, double min = double.MinValue, double max = double.MaxValue, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "num", Def = def.ToString("0.####"), Min = min, Max = max, Hint = hint }); return this; }
    public Ask Text(string k, string label, string def = "", bool required = false, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "text", Def = def, Required = required, Hint = hint }); return this; }
    public Ask Memo(string k, string label, string def, int lines = 6, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "memo", Def = def, Lines = lines, Hint = hint }); return this; }
    public Ask Bool(string k, string label, bool def, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "bool", Def = def ? "1" : "0", Hint = hint }); return this; }
    public Ask Choice(string k, string label, IList<string> items, int def = 0, string hint = "")
    {
        if (items.Count == 0) throw new KitException($"项目里没有可用的「{label}」，请先载入或新建。");
        _rows.Add(new Row { Key = k, Label = label, Kind = "choice", Items = items, Def = items[Math.Min(Math.Max(def, 0), items.Count - 1)], Hint = hint }); return this;
    }
    /// <summary>选一项，旁边带按钮可以当场添加（载入族）。group 相同的几行共用一份清单，一处添加处处能选；load 返回新加的名字，null 是没加。清单可以是空的。</summary>
    public Ask ChoiceMore(string k, string label, IList<string> items, int def, string button, object group, Func<List<string>?> load, string hint = "")
    {
        _rows.Add(new Row { Key = k, Label = label, Kind = "choice", Items = items.ToList(), Def = items.Count > 0 ? items[Math.Min(Math.Max(def, 0), items.Count - 1)] : "", Hint = hint, More = button, Group = group, Load = load }); return this;
    }
    private void AddMore(Form f, Panel p, Row r, int left, int top)
    {
        var b = new Button { Text = r.More, Left = left, Top = top - 1, Width = 76, Height = 26, Anchor = AnchorStyles.Top | AnchorStyles.Right }; p.Controls.Add(b);
        b.Click += (_, _) =>
        {
            List<string>? add; try { add = r.Load!(); } catch (OperationCanceledException) { return; } catch (Exception ex) { MessageBox.Show(f, ex.Message, _title); return; }
            if (add is null || add.Count == 0) return;
            foreach (var q in _rows.Where(q => ReferenceEquals(q.Group, r.Group))) foreach (var n in add) if (!q.Items.Contains(n)) { q.Items.Add(n); ((ComboBox)q.C!).Items.Add(n); }
            foreach (var q in _rows.Where(q => q == r || ReferenceEquals(q.Group, r.Group) && ((ComboBox)q.C!).SelectedIndex < 0)) ((ComboBox)q.C!).SelectedIndex = q.Items.IndexOf(add[0]);      // 原来空着的行一起选上
        };
    }
    /// <summary>可以从列表里选，也可以手填。</summary>
    public Ask Combo(string k, string label, IList<string> items, string def = "", bool required = true, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "combo", Items = items, Def = def, Required = required, Hint = hint }); return this; }
    public Ask Checks(string k, string label, IList<string> items, bool on = false, int lines = 8) { _rows.Add(new Row { Key = k, Label = label, Kind = "checks", Items = items, Def = on ? "*" : "", Lines = lines }); return this; }

    /// <summary>表格填写：cols 是表头，值按行存成「a, b, c」的文字，用 Lines(k) 取。可以直接从 Excel 复制几行贴进来。</summary>
    public Ask Table(string k, string label, string[] cols, string def, int lines = 8, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "table", Items = cols, Def = def, Lines = lines, Hint = hint }); return this; }

    private static DataGridView Grid(IList<string> cols, string val)
    {
        var g = new DataGridView { RowHeadersVisible = false, AllowUserToResizeRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White, EditMode = DataGridViewEditMode.EditOnEnter };
        for (int i = 0; i < cols.Count; i++) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = cols[i], FillWeight = i == 0 ? 50 : 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        g.Columns.Add(new DataGridViewButtonColumn { Text = "✕", UseColumnTextForButtonValue = true, FillWeight = 9 });
        g.CellClick += (_, e) => { if (e.ColumnIndex == cols.Count && e.RowIndex >= 0 && !g.Rows[e.RowIndex].IsNewRow) { g.EndEdit(); g.Rows.RemoveAt(e.RowIndex); } };
        g.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.V && Clipboard.ContainsText()) { Fill(g, (TableText(g) + "\n" + Clipboard.GetText().Replace('\t', ',')).Trim()); e.Handled = true; } };
        Fill(g, val); return g;
    }
    private static void Fill(DataGridView g, string val)
    {
        g.Rows.Clear(); int n = g.Columns.Count - 1;
        foreach (var line in val.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var p = line.Split(new[] { ',', '，', '\t' }).Select(x => x.Trim()).ToArray();
            g.Rows.Add(Enumerable.Range(0, n).Select(i => (object)(i < p.Length ? p[i] : "")).ToArray());
        }
    }
    private static string TableText(DataGridView g)
    {
        g.EndEdit(); int n = g.Columns.Count - 1; var r = new List<string>();
        foreach (DataGridViewRow row in g.Rows)
        {
            var cells = Enumerable.Range(0, n).Select(i => (row.Cells[i].Value?.ToString() ?? "").Replace(',', ' ').Replace('，', ' ').Trim()).ToList();
            if (cells.All(c => c.Length == 0)) continue;
            while (cells.Count > 0 && cells[cells.Count - 1].Length == 0) cells.RemoveAt(cells.Count - 1);
            r.Add(string.Join(", ", cells));
        }
        return string.Join("\n", r);
    }

    public double N(string k) => (double)_v[k];
    public string S(string k) => (string)_v[k];
    public bool B(string k) => (bool)_v[k];
    public int I(string k) => (int)_v[k];
    public List<int> L(string k) => (List<int>)_v[k];
    public string[] Lines(string k) => S(k).Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();

    public bool Show()
    {
        const int L = 620, X = 230, CW = 360, PV = 480; int W = _scene == null ? L : L + PV;
        using var f = new Form { Text = _title, Font = Ui.Font, StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, ShowInTaskbar = false };
        int top = _intro.Length == 0 ? 6 : 10 + Ui.TextHeight(_intro, W - 24);
        if (_intro.Length > 0) f.Controls.Add(new Label { Text = _intro, Left = 12, Top = 8, Width = W - 24, Height = top - 8, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
        var panel = new Panel { Left = 0, Top = top, Width = L, AutoScroll = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | (_scene == null ? AnchorStyles.Right : AnchorStyles.Left) };
        int y = 4;
        foreach (var r in _rows)
        {
            string val = _memo[r.Key] ?? r.Def; int h = 24;
            int lh = Math.Max(22, Ui.TextHeight(r.Label, X - 24));
            if (r.Kind != "bool") panel.Controls.Add(new Label { Text = r.Label, Left = 12, Top = y + 4, Width = X - 20, Height = lh });
            switch (r.Kind)
            {
                case "choice":
                    { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var i in r.Items) c.Items.Add(i); int ix = r.Items.IndexOf(val); c.SelectedIndex = ix >= 0 ? ix : r.Items.Count == 0 ? -1 : Math.Max(0, r.Items.IndexOf(r.Def)); r.C = c; break; }
                case "combo":
                    { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown }; foreach (var i in r.Items) c.Items.Add(i); c.Text = val; r.C = c; break; }
                case "bool": r.C = new CheckBox { Text = r.Label, Checked = val == "1" }; lh = 0; break;
                case "memo": h = r.Lines * 18 + 8; r.C = new TextBox { Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = false, AcceptsReturn = true, Text = val }; break;
                case "checks":
                    {
                        h = r.Lines * 19 + 6;
                        var c = new CheckedListBox { CheckOnClick = true, IntegralHeight = false };
                        var on = new HashSet<string>(val.Split('|'));
                        foreach (var i in r.Items) c.Items.Add(i, val == "*" || on.Contains(i));
                        // 按住 Shift 再点：中间一段跟着一起勾上或去掉
                        int from = -1; bool busy = false;
                        c.ItemCheck += (_, e) =>
                        {
                            if (busy || !c.Focused) return; bool shift = (Control.ModifierKeys & Keys.Shift) != 0; busy = true;
                            if (shift && from >= 0) for (int i = Math.Min(from, e.Index); i <= Math.Max(from, e.Index); i++) if (i != e.Index) c.SetItemCheckState(i, e.NewValue);
                            from = e.Index; busy = false;
                        };
                        r.C = c; break;
                    }
                case "table": h = r.Lines * 24 + 26; r.C = Grid(r.Items, val); break;
                default: r.C = new TextBox { Text = val }; break;
            }
            r.C.Left = r.Kind == "bool" ? 12 : X; r.C.Top = y; r.C.Width = r.Kind == "bool" ? L - 40 : CW; r.C.Height = h;
            r.C.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            if (r.Load != null) { r.C.Width = CW - 82; AddMore(f, panel, r, X + CW - 76, y); }
            panel.Controls.Add(r.C); y += Math.Max(h, lh) + 4;
            if (r.Hint.Length > 0) { int hh = Ui.TextHeight(r.Hint, CW); panel.Controls.Add(new Label { Text = r.Hint, ForeColor = Look.Mute, Left = r.Kind == "bool" ? 30 : X, Top = y - 2, Width = CW, Height = hh }); y += hh; }
            y += 4;
        }
        int ph = Math.Min(y + 6, 560); if (_scene != null) ph = Math.Max(ph, 460);
        panel.Height = ph;
        f.ClientSize = new Size(W, top + ph + 50);
        f.Controls.Add(panel);
        var ok = new Button { Text = OkText, Left = W - 220, Top = top + ph + 10, Width = 100, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        var ca = new Button { Text = "取消", Left = W - 112, Top = top + ph + 10, Width = 100, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => { var err = Read(); if (err != null) MessageBox.Show(f, err, _title); else { _memo.Save(); f.DialogResult = DialogResult.OK; } };
        f.Controls.Add(ok); f.Controls.Add(ca); f.CancelButton = ca;
        if (!_rows.Any(r => r.Kind is "memo" or "table")) f.AcceptButton = ok;
        if (_rows.Count >= 3) Plans(f, top + ph + 10);
        Look.Main(ok); if (_help != null) { var how = HowTo.Button(_title, _help); how.Left = _rows.Count >= 3 ? 218 : 12; how.Top = top + ph + 10; how.Anchor = AnchorStyles.Bottom | AnchorStyles.Left; f.Controls.Add(how); }
        System.Windows.Forms.Timer? tm = _scene == null ? null : AddView(f, L, top, PV, ph);
        Look.Apply(f); DpiFit.Apply(f);
        try { return f.ShowDialog(Owner.Me) == DialogResult.OK; } finally { tm?.Dispose(); }
    }

    private System.Windows.Forms.Timer AddView(Form f, int x, int top, int w, int h)
    {
        AnchorStyles tl = AnchorStyles.Top | AnchorStyles.Left; var v = new SceneBox { Left = x + 6, Top = top + 30, Width = w - 16, Height = h - 78, Anchor = tl | AnchorStyles.Right | AnchorStyles.Bottom };
        int bx = x + 6; foreach (var (t, k) in new[] { ("轴测", "iso"), ("正面", "front"), ("侧面", "side"), ("俯视", "top") }) { var b = new Button { Text = t, Left = bx, Top = top, Width = 54, Height = 26, Anchor = tl }; b.Click += (_, _) => v.Look(k); f.Controls.Add(b); bx += 57; }
        f.Controls.Add(new Label { Text = "左键转 · 右键移 · 滚轮缩放", ForeColor = Look.Mute, Left = bx + 4, Top = top + 5, Width = w - (bx - x) - 12, Height = 20, Anchor = tl | AnchorStyles.Right });
        var note = new Label { Left = x + 6, Top = top + h - 44, Width = w - 16, Height = 44, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom }; f.Controls.Add(v); f.Controls.Add(note);
        var tm = new System.Windows.Forms.Timer { Interval = 250 };
        void Draw() { try { var e = Read(); if (e != null) { v.Fail(e); return; } var s = _scene!(this); v.Show(s); note.Text = s.Note; } catch (Exception ex) { v.Fail(ex is KitException ? ex.Message : "这组参数预览不了：" + ex.Message); } }
        tm.Tick += (_, _) => { tm.Stop(); Draw(); }; void Go(object? s, EventArgs e) { tm.Stop(); tm.Start(); }
        foreach (var r in _rows) switch (r.C) { case CheckBox c: c.CheckedChanged += Go; break; case ComboBox c: c.TextChanged += Go; c.SelectedIndexChanged += Go; break; case CheckedListBox c: c.SelectedIndexChanged += Go; break; case DataGridView g: g.CellEndEdit += (s, e) => Go(s, e); g.RowsRemoved += (s, e) => Go(s, e); break; default: r.C!.TextChanged += Go; break; }
        f.Shown += (_, _) => Draw(); return tm;
    }

    // ---- 参数方案 ----
    private string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "参数方案", _id);
    private static string Now(Row r) => r.C switch { DataGridView g => TableText(g), CheckBox c => c.Checked ? "1" : "0", CheckedListBox c => string.Join("|", c.CheckedIndices.Cast<int>().Select(i => r.Items[i])), _ => r.C!.Text.Trim() };
    private static void Put(Row r, string v)
    {
        switch (r.C)
        {
            case DataGridView g: Fill(g, v); break;
            case CheckBox c: c.Checked = v == "1"; break;
            case CheckedListBox c: { var on = new HashSet<string>(v.Split('|')); for (int i = 0; i < r.Items.Count; i++) c.SetItemChecked(i, v == "*" || on.Contains(r.Items[i])); break; }
            case ComboBox c when r.Kind == "choice": { int i = r.Items.IndexOf(v); if (i >= 0) c.SelectedIndex = i; break; }      // 这个项目里没有的族、标高保持现状
            default: r.C!.Text = v; break;
        }
    }
    private void Plans(Form f, int y)
    {
        var b = new Button { Text = "参数方案 ▾", Left = 12, Top = y, Width = 104, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Left }; var d = new Button { Text = "恢复默认", Left = 122, Top = y, Width = 90, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        d.Click += (_, _) => { foreach (var r in _rows) Put(r, r.Def); };
        b.Click += (_, _) =>
        {
            var m = new ContextMenuStrip { Font = Ui.Font }; var fs = Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*.txt").OrderBy(x => x).ToList() : new List<string>();
            void Do(Action a) { try { a(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { MessageBox.Show(f, ex.Message, _title); } }
            void Use(string p) { var v = Kit.Memo.ReadFile(p); foreach (var r in _rows) if (v.TryGetValue(r.Key, out var t)) Put(r, t); }
            Dictionary<string, string> All() => _rows.ToDictionary(r => r.Key, Now);
            foreach (var p in fs) m.Items.Add(Path.GetFileNameWithoutExtension(p).Replace("&", "&&"), null, (_, _) => Do(() => Use(p)));
            if (fs.Count > 0) m.Items.Add(new ToolStripSeparator());
            m.Items.Add("把现在的参数存为方案…", null, (_, _) => { var n = Name(f, ""); if (n != null) Do(() => { var p = Path.Combine(Dir, n + ".txt"); if (File.Exists(p) && MessageBox.Show(f, $"已有方案「{n}」，覆盖吗？", _title, MessageBoxButtons.YesNo) != DialogResult.Yes) return; WriteAll(p, All()); }); });
            if (fs.Count > 0) { var del = new ToolStripMenuItem("删除方案"); foreach (var p in fs) del.DropDownItems.Add(Path.GetFileNameWithoutExtension(p).Replace("&", "&&"), null, (_, _) => { if (MessageBox.Show(f, $"删除方案「{Path.GetFileNameWithoutExtension(p)}」？", _title, MessageBoxButtons.YesNo) == DialogResult.Yes) Do(() => File.Delete(p)); }); m.Items.Add(del); }
            m.Items.Add("导入（同事发来的方案文件）…", null, (_, _) => { using var o = new OpenFileDialog { Filter = "参数方案|*.txt" }; if (o.ShowDialog(f) == DialogResult.OK) Do(() => { Use(o.FileName); WriteAll(Path.Combine(Dir, Path.GetFileName(o.FileName)), All()); }); });
            m.Items.Add("导出现在的参数…", null, (_, _) => { using var o = new SaveFileDialog { Filter = "参数方案|*.txt", FileName = _title + ".txt" }; if (o.ShowDialog(f) == DialogResult.OK) Do(() => WriteAll(o.FileName, All())); });
            m.Closed += (_, _) => f.BeginInvoke(new Action(m.Dispose)); m.Show(b, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        };
        f.Controls.Add(b); f.Controls.Add(d);
    }
    private static void WriteAll(string p, Dictionary<string, string> d) => Kit.Memo.WriteFile(p, d);
    private static string? Name(Form owner, string def)
    {
        using var f = new Form { Text = "方案名字", Font = Ui.Font, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(340, 90) };
        var t = new TextBox { Text = def, Left = 12, Top = 12, Width = 316 }; var ok = new Button { Text = "保存", Left = 150, Top = 50, Width = 84, Height = 28, DialogResult = DialogResult.OK }; var ca = new Button { Text = "取消", Left = 244, Top = 50, Width = 84, Height = 28, DialogResult = DialogResult.Cancel };
        f.Controls.Add(t); f.Controls.Add(ok); f.Controls.Add(ca); f.AcceptButton = ok; f.CancelButton = ca; Look.Apply(f); DpiFit.Apply(f); if (f.ShowDialog(owner) != DialogResult.OK) return null;
        string n = t.Text.Trim(); foreach (char ch in Path.GetInvalidFileNameChars()) n = n.Replace(ch, '_'); return n.Length == 0 ? null : n;
    }

    private string? Read()
    {
        foreach (var r in _rows)
        {
            string t = r.C!.Text.Trim();
            switch (r.Kind)
            {
                case "num":
                    if (!double.TryParse(t, out double d)) return $"「{r.Label}」要填数字。";
                    if (d < r.Min) return $"「{r.Label}」不能小于 {r.Min:0.####}。";
                    if (d > r.Max) return $"「{r.Label}」不能大于 {r.Max:0.####}。";
                    _v[r.Key] = d; _memo[r.Key] = t; break;
                case "table": var tx = TableText((DataGridView)r.C); _v[r.Key] = tx; _memo[r.Key] = tx; break;
                case "bool": _v[r.Key] = ((CheckBox)r.C).Checked; _memo[r.Key] = ((CheckBox)r.C).Checked ? "1" : "0"; break;
                case "choice": if (((ComboBox)r.C).SelectedIndex < 0) return $"「{r.Label}」还没有可选的" + (r.Load != null ? $"，请点旁边的「{r.More}」。" : "。"); _v[r.Key] = ((ComboBox)r.C).SelectedIndex; _memo[r.Key] = r.Items[((ComboBox)r.C).SelectedIndex]; break;
                case "checks":
                    var l = ((CheckedListBox)r.C).CheckedIndices.Cast<int>().ToList();
                    if (l.Count == 0) return $"「{r.Label}」至少勾选一项。";
                    _v[r.Key] = l; _memo[r.Key] = string.Join("|", l.Select(i => r.Items[i])); break;
                default:
                    if (r.Required && t.Length == 0) return $"「{r.Label}」不能为空。";
                    _v[r.Key] = t; _memo[r.Key] = t; break;
            }
        }
        return null;
    }
}

/// <summary>清单窗口：预览要做什么（可勾选），或看结果（可导出）。</summary>
internal static class Sheet
{
    /// <summary>预览确认。返回勾选的行号；取消返回 null。</summary>
    public static List<int>? Pick(string title, string intro, string[] heads, IList<object[]> rows, string okText, Func<int, bool>? on = null) => Run(title, intro, heads, rows, okText, on ?? (_ => true), null);

    /// <summary>只看结果；locate 给了就能双击定位。</summary>
    public static void View(string title, string intro, string[] heads, IList<object[]> rows, Action<int>? locate = null) => Run(title, intro, heads, rows, null, null, locate);

    private static List<int>? Run(string title, string intro, string[] heads, IList<object[]> rows, string? okText, Func<int, bool>? on, Action<int>? locate)
    {
        const int W = 940, H = 600;
        using var f = new Form { Text = title, Font = Ui.Font, StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, ShowInTaskbar = false, ClientSize = new Size(W, H), MinimumSize = new Size(600, 400) };
        int top = 14 + Ui.TextHeight(intro, W - 24);
        f.Controls.Add(new Label { Text = intro, Left = 12, Top = 8, Width = W - 24, Height = top - 10, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
        var lv = new ListView { Left = 12, Top = top, Width = W - 24, Height = H - top - 52, View = System.Windows.Forms.View.Details, FullRowSelect = true, GridLines = true, CheckBoxes = okText != null, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        for (int i = 0; i < heads.Length; i++)
        {
            int n = Math.Max(Len(heads[i]), rows.Take(200).Select(r => i < r.Length ? Len(Show(r[i])) : 0).DefaultIfEmpty(0).Max());
            lv.Columns.Add(heads[i], Math.Min(360, 24 + n * 8 + (i == 0 && okText != null ? 18 : 0)));
        }
        lv.BeginUpdate();
        for (int i = 0; i < rows.Count; i++)
        {
            var it = new ListViewItem(rows[i].Select(Show).ToArray()) { Tag = i };
            if (okText != null) it.Checked = on!(i);
            lv.Items.Add(it);
        }
        lv.EndUpdate();
        int col = -1; bool desc = false;
        lv.ColumnClick += (_, e) => { desc = col == e.Column && !desc; col = e.Column; lv.ListViewItemSorter = new Sorter(rows, col, desc); };
        if (locate != null) lv.ItemActivate += (_, _) => { if (lv.SelectedItems.Count > 0) { try { locate((int)lv.SelectedItems[0].Tag!); } catch (Exception ex) { MessageBox.Show(f, ex.Message, title); } } };
        f.Controls.Add(lv);
        AnchorStyles bl = AnchorStyles.Bottom | AnchorStyles.Left, br = AnchorStyles.Bottom | AnchorStyles.Right;
        var ex2 = new Button { Text = "导出 Excel…", Left = 12, Top = H - 42, Width = 110, Height = 30, Anchor = bl };
        ex2.Click += (_, _) =>
        {
            using var d = new SaveFileDialog { Filter = "Excel 工作簿|*.xlsx", FileName = title + ".xlsx" };
            if (d.ShowDialog(f) != DialogResult.OK) return;
            try { Xlsx.Write(d.FileName, (title.Length > 28 ? title.Substring(0, 28) : title, heads, rows)); MessageBox.Show(f, "已导出：" + d.FileName, title); }
            catch (IOException ex) { MessageBox.Show(f, "没写成，文件可能正被打开：" + ex.Message, title); }
        };
        f.Controls.Add(ex2);
        if (okText != null)
        {
            var all = new Button { Text = "全选", Left = 130, Top = H - 42, Width = 70, Height = 30, Anchor = bl };
            var none = new Button { Text = "全不选", Left = 206, Top = H - 42, Width = 70, Height = 30, Anchor = bl };
            all.Click += (_, _) => { foreach (ListViewItem i in lv.Items) i.Checked = true; };
            none.Click += (_, _) => { foreach (ListViewItem i in lv.Items) i.Checked = false; };
            f.Controls.Add(all); f.Controls.Add(none);
            var ok = new Button { Text = okText, Left = W - 226, Top = H - 42, Width = 106, Height = 30, Anchor = br };
            ok.Click += (_, _) => { if (lv.CheckedItems.Count == 0) MessageBox.Show(f, "没有勾选任何一行。", title); else f.DialogResult = DialogResult.OK; };
            f.Controls.Add(ok); Look.Main(ok);
        }
        else if (locate != null) f.Controls.Add(new Label { Text = "双击一行可以在模型里选中它。", Left = 132, Top = H - 36, Width = 260, Height = 22, ForeColor = Look.Mute, Anchor = bl });
        var ca = new Button { Text = okText != null ? "取消" : "关闭", Left = W - 112, Top = H - 42, Width = 100, Height = 30, Anchor = br, DialogResult = DialogResult.Cancel };
        f.Controls.Add(ca); f.CancelButton = ca;
        Look.Apply(f); DpiFit.Apply(f);
        return f.ShowDialog(Owner.Me) == DialogResult.OK ? lv.CheckedItems.Cast<ListViewItem>().Select(i => (int)i.Tag!).OrderBy(i => i).ToList() : null;
    }

    private static int Len(string s) => s.Sum(ch => ch > 255 ? 2 : 1);
    internal static string Show(object? o) => o switch { null => "", double d => d.ToString("0.###"), _ => o.ToString() ?? "" };

    private sealed class Sorter : System.Collections.IComparer
    {
        private readonly IList<object[]> _r; private readonly int _c, _k;
        public Sorter(IList<object[]> r, int c, bool desc) { _r = r; _c = c; _k = desc ? -1 : 1; }
        public int Compare(object? a, object? b)
        {
            object? x = _r[(int)((ListViewItem)a!).Tag!][_c], y = _r[(int)((ListViewItem)b!).Tag!][_c];
            if (x is IConvertible p && y is IConvertible q && x is not string && y is not string) return _k * Convert.ToDouble(p).CompareTo(Convert.ToDouble(q));
            return _k * string.Compare(Show(x), Show(y), StringComparison.CurrentCulture);
        }
    }
}
