using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>计算台里的一行。V 是各列的值（数字会按数字排序）；Tag 放构件编号之类，不要放 Revit 对象。</summary>
internal sealed class BoardRow
{
    public object?[] V; public object? Tag; public bool On = true, Warn; public string Group = "";
    public BoardRow(object? tag, params object?[] v) { Tag = tag; V = v; }
}

/// <summary>
/// 计算台：一个窗口做完。左边是参数，一改就重新算；右边是结果清单，能搜索、排序、勾选、双击定位；底部是结果和按钮。
/// 参数会记住，能存方案（和 Ask 用同一个文件夹、同一种格式）。不碰 Revit，可以离线测。
/// 用法：var b = new KitBoard("标题", "记忆编号", ("名称", 200), ("面积 m²", 90)).Num("k", "系数", 1.2, 0);
/// b.Calc = Go;   // IEnumerable&lt;string&gt; Go(KitBoard b)：往 b.Rows 加行，设 b.Head；每算一小段 yield 一句进度，窗口就不会卡
/// b.Main("写回", rows =&gt; "写了 3 个。").Help(clips).Show();
/// </summary>
internal sealed class KitBoard : IDisposable
{
    private sealed class Field { public string Key = "", Label = "", Kind = "", Def = "", Hint = ""; public double Min, Max; public IList<string> Items = Array.Empty<string>(); public int Lines; public Func<KitBoard, bool>? When; public Control? C; public readonly List<Control> All = new List<Control>(); }
    private sealed class Act { public string Text = ""; public Func<List<BoardRow>, string?> Do = _ => null; public bool Main, Danger, NeedRows, Leave; public Func<List<BoardRow>, string>? Name; public Button? B; }

    private readonly string _title, _id; private readonly (string, int)[] _cols; private readonly Memo _memo;
    private readonly List<Field> _fs = new List<Field>(); private readonly List<Act> _acts = new List<Act>(); private readonly Dictionary<string, object> _v = new Dictionary<string, object>();
    private Form? _f; private KitTable<BoardRow>? _t; private readonly Label _head = new Label(), _say = new Label(); private Panel? _side;
    private readonly System.Windows.Forms.Timer _pump = new System.Windows.Forms.Timer { Interval = 1 }, _late = new System.Windows.Forms.Timer { Interval = 300 };
    private IEnumerator<string>? _run; private string? _after; private bool _busy, _loading; private Clip[]? _help; private Action? _leave;

    public Func<KitBoard, IEnumerable<string>> Calc = _ => Array.Empty<string>();
    public readonly List<BoardRow> Rows = new List<BoardRow>();
    /// <summary>右上角的合计；算的时候设。</summary>
    public string Head = "";
    /// <summary>不影响结果、但要提醒的话，显示在底部（橙色）。</summary>
    public string Note = "";
    public string Empty = "没有结果";
    /// <summary>按钮里设成 true：这次只显示返回的话，不重新算（勾选保持原样）。</summary>
    public bool Keep;
    /// <summary>要不要「导出 Excel…」按钮。</summary>
    public bool Xls = true;
    /// <summary>要不要勾选列。</summary>
    public bool Checks = true;
    /// <summary>双击一行：去模型里选中。</summary>
    public Action<BoardRow>? Open;
    /// <summary>右下角的三维示意；参数一改就重画。做不出来时抛 KitException。</summary>
    public Func<KitBoard, Scene>? View;
    private SceneBox? _view; private readonly Label _viewSay = new Label();
    public Size Size = new Size(1120, 680);
    /// <summary>常驻窗口用：计算、按钮、双击都交给它执行（在 Revit 允许读写模型的时候）。不设就直接执行。</summary>
    public Action<Action>? Via;
    /// <summary>边算边列，并给一个「停止」按钮；算的时候要看 Halt，为真就收尾。</summary>
    public bool Live; public bool Halt { get; private set; }
    /// <summary>能直接在表里改的列（从 0 数）和改完做什么；里面改 BoardRow 的内容就行，返回后自动重画。</summary>
    public int EditCol = -1; public Action<IList<(BoardRow Row, string Text)>>? Edit;
    /// <summary>常驻窗口：动手前问一声还行不行（参数为真表示要动图上的东西），不行就返回原因。</summary>
    public Func<bool, string?>? Ready;
    /// <summary>「导出」里除 Excel 外的另一种格式：文件类型说明|*.后缀，和怎么写。</summary>
    public string MoreFilter = ""; public Func<string, string>? MoreSave;
    private object? _seen; private int _seenAt = -1;
    private Button? _stop; private bool _sent, _float; private int _drawn;

    public bool Busy => _run != null || _late.Enabled;

    public KitBoard(string title, string memo, params (string Head, int Width)[] cols) { _title = title; _id = memo; _cols = cols; _memo = new Memo(memo); _pump.Tick += (_, _) => { if (Via == null) Step(); else if (!_sent) { _sent = true; Via(() => { _sent = false; if (_run != null) Step(); }); } }; _late.Tick += (_, _) => { _late.Stop(); Start(); }; }

    // ───────── 参数 ─────────
    private KitBoard Add(Field f) { _fs.Add(f); return this; }
    /// <summary>小标题，把参数分段。</summary>
    public KitBoard Part(string text) => Add(new Field { Label = text, Kind = "part" });
    /// <summary>一段说明文字。</summary>
    public KitBoard Tip(string text) => Add(new Field { Label = text, Kind = "tip" });
    public KitBoard Num(string k, string label, double def, double min = double.MinValue, double max = double.MaxValue, string hint = "") => Add(new Field { Key = k, Label = label, Kind = "num", Def = def.ToString("0.####"), Min = min, Max = max, Hint = hint });
    public KitBoard Text(string k, string label, string def = "", string hint = "") => Add(new Field { Key = k, Label = label, Kind = "text", Def = def, Hint = hint });
    public KitBoard Memo(string k, string label, string def, int lines = 4, string hint = "") => Add(new Field { Key = k, Label = label, Kind = "memo", Def = def, Lines = lines, Hint = hint });
    public KitBoard Bool(string k, string label, bool def, string hint = "") => Add(new Field { Key = k, Label = label, Kind = "bool", Def = def ? "1" : "0", Hint = hint });
    public KitBoard Choice(string k, string label, IList<string> items, int def = 0, string hint = "") => Add(new Field { Key = k, Label = label, Kind = "choice", Items = items, Def = items.Count > 0 ? items[Math.Min(Math.Max(def, 0), items.Count - 1)] : "", Hint = hint });
    public KitBoard Combo(string k, string label, IList<string> items, string def = "", string hint = "") => Add(new Field { Key = k, Label = label, Kind = "combo", Items = items, Def = def, Hint = hint });
    /// <summary>多选，默认全勾；可以一个都不勾。</summary>
    public KitBoard Many(string k, string label, IList<string> items, bool on = true, int lines = 5, string hint = "") => Add(new Field { Key = k, Label = label, Kind = "many", Items = items, Def = on ? "*" : "", Lines = Math.Max(2, Math.Min(lines, items.Count)), Hint = hint });
    /// <summary>多选，默认只勾 def 里的（用在选项很多的地方）。</summary>
    public KitBoard Many(string k, string label, IList<string> items, IEnumerable<string> def, int lines = 6, string hint = "") { Many(k, label, items, false, lines, hint); _fs[_fs.Count - 1].Def = string.Join("|", def); return this; }
    /// <summary>刚加的那个参数只在满足条件时显示。</summary>
    public KitBoard When(Func<KitBoard, bool> ok) { _fs[_fs.Count - 1].When = ok; return this; }

    public double N(string k) => (double)_v[k];
    public string S(string k) => (string)_v[k];
    public bool B(string k) => (bool)_v[k];
    public int I(string k) => (int)_v[k];
    /// <summary>单选项现在选的那一项的文字。</summary>
    public string S2(string k) { var f = _fs.First(x => x.Key == k); return f.Items[I(k)]; }
    public List<int> L(string k) => (List<int>)_v[k];
    public string[] Lines(string k) => S(k).Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();

    // ───────── 按钮 ─────────
    /// <summary>主按钮。Do 拿到勾选的行，返回写在底部的结果（会重新算一遍）；返回 null 表示取消了，什么都不变。name 按勾选情况给按钮文字。</summary>
    public KitBoard Main(string text, Func<List<BoardRow>, string?> run, Func<List<BoardRow>, string>? name = null, bool danger = false) { _acts.Add(new Act { Text = text, Do = run, Name = name, Main = true, Danger = danger, NeedRows = true }); return this; }
    public KitBoard Button(string text, Func<List<BoardRow>, string?> run, bool needRows = false) { _acts.Add(new Act { Text = text, Do = run, NeedRows = needRows }); return this; }
    /// <summary>要先收起窗口去图上点选的按钮；选完窗口自己回来。</summary>
    public KitBoard Pick(string text, Action pick) { _acts.Add(new Act { Text = text, Do = _ => { pick(); return null; }, Leave = true }); return this; }
    public KitBoard Help(params Clip[] clips) { _help = clips; return this; }

    /// <summary>显示窗口，关掉才返回。</summary>
    public void Show(IWin32Window owner)
    {
        do { _leave = null; using (Make()) _f!.ShowDialog(owner); Stop(); if (_leave != null) Try(_leave); } while (_leave != null);
    }

    /// <summary>打开窗口前改一个记住的参数，写法同 Set。</summary>
    public void Preset(string k, string v) => _memo[k] = v;
    public string? Saved(string k) => _memo[k];

    /// <summary>在按钮里改一个参数（值按存盘的写法：选项填文字，勾选填 1 或 0）。</summary>
    public void Set(string k, string v) => Fill(f => f.Key == k ? v : null);

    /// <summary>在按钮或双击里调用：关掉窗口。</summary>
    public void Close() { _busy = false; _f?.Close(); }

    /// <summary>只搭窗口不显示，给截图和测试用。</summary>
    public Form Make() => Make(null);

    /// <summary>into 是已经建好的常驻窗口（Resident）：往里面搭，样式和缩放由它自己做。</summary>
    public Form Make(Form? into)
    {
        _float = into != null;
        const int SW = 300; int W = Size.Width, H = Size.Height; bool side = _fs.Count > 0; int sw = side ? SW : 0;
        var f = _f = into ?? new Form { Text = _title, Font = Ui.Font, StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, ShowInTaskbar = false, BackColor = Color.White };
        f.ClientSize = Size; f.MinimumSize = _float ? new Size(Math.Min(W, 860), 320) : new Size(sw + 560, 460); f.KeyPreview = true;
        AnchorStyles tr = AnchorStyles.Top | AnchorStyles.Right, wide = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        var t = _t = new KitTable<BoardRow>(_cols) { Dock = DockStyle.Fill, Hint = "搜索", GroupWidth = 140 };
        t.Cell = (r, c) => c < r.V.Length ? Sheet.Show(r.V[c]) : ""; t.SortKey = (r, c) => c < r.V.Length && r.V[c] is IConvertible x && x is not string && x is not bool ? Convert.ToDouble(x) : null;
        t.Match = (r, q) => r.V.Any(v => Sheet.Show(v).IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0); t.GroupOf = r => r.Group; t.Warn = r => r.Warn;
        if (Checks) { t.GetOn = r => r.On; t.SetOn = (r, v) => r.On = v; }
        t.Changed += Names; if (Open != null) t.Open += r => Run(() => { See(r); Open(r); });
        if (EditCol >= 0) { t.EditCol = EditCol; t.Edit = l => Try(() => { Edit?.Invoke(l); _head.Text = Head; }); }
        var top = new Panel { Dock = DockStyle.Top, Height = 44, Width = W - sw }; int up = _float ? 24 : 0; var foot = new Panel { Dock = DockStyle.Bottom, Height = 56 + up, Width = W };      // 常驻窗口能收窄，结果单独占一行
        _head.SetBounds(14, 12, W - sw - 110, 22); _head.AutoEllipsis = true; _head.Anchor = wide; top.Controls.Add(_head);
        if (_help != null) { var how = HowTo.Button(_title, _help); how.Left = W - sw - 90; how.Top = 7; how.Anchor = tr; top.Controls.Add(how); }
        if (Live) { _stop = new Button { Text = "停止", Width = 64, Height = 28, Left = W - sw - (_help != null ? 162 : 78), Top = 8, Anchor = tr, Visible = false }; _stop.Click += (_, _) => Halt = true; _head.Width -= 72; top.Controls.Add(_stop); }
        int x = W - 14;
        foreach (var a in _acts.OrderByDescending(a => a.Main))
        {
            int w = a.Main ? 200 : Math.Max(84, 34 + a.Text.Sum(c => c > 255 ? 13 : 7)); x -= w;
            var b = a.B = new Button { Text = a.Text, Width = w, Height = a.Main ? 38 : 32, Left = x, Top = (a.Main ? 9 : 12) + up, Anchor = tr }; x -= 8; foot.Controls.Add(b);
            if (a.Danger) Look.Danger(b); else if (a.Main) Look.Main(b);
            b.Click += (_, _) => Do(a);
        }
        var xls = new Button { Text = MoreSave == null ? "导出 Excel…" : "导出…", Width = MoreSave == null ? 100 : 84, Height = 32, Left = x - (MoreSave == null ? 100 : 84), Top = 12 + up, Anchor = tr }; xls.Click += (_, _) => Export(); if (Xls) foot.Controls.Add(xls);
        if (_float) _say.SetBounds(14, 5, W - 28, 24); else _say.SetBounds(14, 8, (Xls ? xls.Left : x) - 26, 40); _say.AutoEllipsis = true; _say.TextAlign = ContentAlignment.MiddleLeft; _say.Anchor = wide; foot.Controls.Add(_say);
        f.Controls.Add(t);
        if (View != null)
        {
            var pv = new Panel { Dock = DockStyle.Bottom, Height = 250, Width = W - sw }; _view = new SceneBox { Left = 14, Top = 8, Width = W - sw - 28, Height = 200, Anchor = wide | AnchorStyles.Bottom };
            _viewSay.SetBounds(14, 212, W - sw - 28, 36); _viewSay.ForeColor = Look.Mute; _viewSay.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom; pv.Controls.Add(_view); pv.Controls.Add(_viewSay); f.Controls.Add(pv);
        }
        f.Controls.Add(top); if (side) { var sp = Side(SW); f.Controls.Add(sp); if (_float) Slim(sp, top); } f.Controls.Add(foot);
        f.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && !_busy && !_float) f.Close(); };
        f.FormClosing += (_, e) => { if (_busy) e.Cancel = true; else { Stop(); _memo.Save(); } };
        f.Shown += (_, _) => Start();
        if (!_float) { Look.Apply(f); DpiFit.Apply(f); Fold(); } return f;
    }

    /// <summary>常驻窗口：左边的参数能收起来，少挡一点模型。</summary>
    private void Slim(Control sp, Panel top)
    {
        var b = new Button { Text = "◀ 收起参数", Left = 10, Top = 8, Width = 96, Height = 28 }; _head.Left += 104; _head.Width -= 104; top.Controls.Add(b);
        b.Click += (_, _) => { bool hide = sp.Visible; int w = sp.Width; if (hide) { sp.Visible = false; if (_f!.WindowState == FormWindowState.Normal) { _f.Left += w; _f.Width -= w; } } else { if (_f!.WindowState == FormWindowState.Normal) { _f.Left = Math.Max(Screen.FromControl(_f).WorkingArea.Left, _f.Left - w); _f.Width += w; } sp.Visible = true; } b.Text = hide ? "▶ 显示参数" : "◀ 收起参数"; };
    }

    /// <summary>重新算一遍，比如图上的选择变了。</summary>
    public void Again() => Start();

    private Control Side(int w)
    {
        const int X = 14; int cw = w - 2 * X - 18;
        var box = new Panel { Dock = DockStyle.Left, Width = w, BackColor = Look.Soft }; var p = _side = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Look.Soft }; var bar = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Look.Soft };
        var plan = new Button { Text = "参数方案 ▾", Left = X, Top = 7, Width = 104, Height = 30 }; var def = new Button { Text = "恢复默认", Left = X + 112, Top = 7, Width = 84, Height = 30 };
        plan.Click += (_, _) => Plans(plan); def.Click += (_, _) => Fill(k => k.Def); bar.Controls.Add(plan); bar.Controls.Add(def); box.Controls.Add(p); box.Controls.Add(bar);
        int y = 10;
        foreach (var f in _fs)
        {
            f.All.Clear(); string val = _memo[f.Key] ?? f.Def; void Put(Control c, int left, int top, int width, int height) { c.SetBounds(left, top, width, height); p.Controls.Add(c); f.All.Add(c); }
            Label Lab(string s, Color c) => new Label { Text = s, ForeColor = c, BackColor = Look.Soft };
            if (f.Kind == "part") { Put(Lab(f.Label, Look.Blue), X, y + 4, cw, 20); y += 28; continue; }
            if (f.Kind == "tip") { int th = Ui.TextHeight(f.Label, cw); Put(Lab(f.Label, Look.Mute), X, y, cw, th); y += th + 6; continue; }
            if (f.Kind == "bool") { int bh = Math.Max(22, Ui.TextHeight(f.Label, cw - 22)); f.C = new CheckBox { Text = f.Label, Checked = val == "1", BackColor = Look.Soft, CheckAlign = ContentAlignment.TopLeft, TextAlign = ContentAlignment.TopLeft }; Put(f.C, X, y, cw, bh); y += bh + 2; }
            else if (f.Kind == "num") { int lh = Math.Max(24, Ui.TextHeight(f.Label, cw - 84)); Put(Lab(f.Label, Look.Ink), X, y + 3, cw - 84, lh); f.C = new TextBox { Text = val, TextAlign = HorizontalAlignment.Right }; Put(f.C, X + cw - 76, y, 76, 24); y += lh + 4; }
            else
            {
                Put(Lab(f.Label, Look.Ink), X, y, cw, 20); y += 21; int h = 24;
                switch (f.Kind)
                {
                    case "choice": { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var i in f.Items) c.Items.Add(i); int ix = f.Items.IndexOf(val); c.SelectedIndex = ix >= 0 ? ix : f.Items.IndexOf(f.Def); f.C = c; break; }
                    case "combo": { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Text = val }; foreach (var i in f.Items) c.Items.Add(i); f.C = c; break; }
                    case "memo": h = f.Lines * 18 + 8; f.C = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Text = val }; break;
                    case "many": { h = f.Lines * 19 + 6; var c = new CheckedListBox { CheckOnClick = true, IntegralHeight = false }; var on = new HashSet<string>(val.Split('|')); foreach (var i in f.Items) c.Items.Add(i, val == "*" || on.Contains(i)); f.C = c; break; }
                    default: f.C = new TextBox { Text = val }; break;
                }
                Put(f.C, X, y, cw, h); y += h + 4;
                if (f.C is ComboBox cb && f.Items.Count > 0) cb.DropDownWidth = Math.Max(cw, Math.Min(480, f.Items.Max(i => TextRenderer.MeasureText(i, Ui.Font).Width) + 24));
            }
            if (f.Hint.Length > 0) { int hh = Ui.TextHeight(f.Hint, cw); Put(Lab(f.Hint, Look.Mute), X, y, cw, hh); y += hh; }
            y += 6;
            switch (f.C) { case CheckBox c: c.CheckedChanged += Later; break; case ComboBox c: c.TextChanged += Later; c.SelectedIndexChanged += Later; break; case CheckedListBox c: c.ItemCheck += Later; break; default: f.C!.TextChanged += Later; break; }
        }
        return box;
    }

    private void Later(object? s, EventArgs e) { if (_loading) return; _late.Stop(); _late.Start(); }

    /// <summary>不该显示的参数收起来，下面的往上补。</summary>
    private void Fold()
    {
        if (_side == null || !_fs.Any(f => f.When != null) || Read() != null) return;
        int sy = _side.AutoScrollPosition.Y, gap = 0; _side.SuspendLayout();
        // 每段原来占多高记在 Tag 里：第一次记，以后按它重排
        foreach (var f in _fs) foreach (var c in f.All) c.Tag ??= c.Top - sy;
        var tops = _fs.Select(f => f.All.Min(c => (int)c.Tag!)).ToList(); int end = _fs.Max(f => f.All.Max(c => (int)c.Tag! + c.Height));
        for (int i = 0; i < _fs.Count; i++)
        {
            bool on = _fs[i].When?.Invoke(this) ?? true; int next = i + 1 < _fs.Count ? tops[i + 1] : end;
            foreach (var c in _fs[i].All) { c.Visible = on; c.Top = (int)c.Tag! - gap + sy; }
            if (!on) gap += next - tops[i];
        }
        _side.ResumeLayout();
    }

    private static string Now(Field f) => f.C switch { CheckBox c => c.Checked ? "1" : "0", CheckedListBox c => c.CheckedIndices.Count == f.Items.Count ? "*" : string.Join("|", c.CheckedIndices.Cast<int>().Select(i => f.Items[i])), _ => f.C!.Text.Trim() };

    /// <summary>读参数；有问题返回一句话。</summary>
    private string? Read()
    {
        foreach (var f in _fs)
        {
            if (f.C == null) continue; string t = Now(f);
            switch (f.Kind)
            {
                case "num":
                    if (!double.TryParse(t, out double d)) return $"「{f.Label}」要填数字。";
                    if (d < f.Min) return $"「{f.Label}」不能小于 {f.Min:0.####}。"; if (d > f.Max) return $"「{f.Label}」不能大于 {f.Max:0.####}。";
                    _v[f.Key] = d; break;
                case "bool": _v[f.Key] = t == "1"; break;
                case "choice": if (((ComboBox)f.C).SelectedIndex < 0) return $"「{f.Label}」没有可选的。"; _v[f.Key] = ((ComboBox)f.C).SelectedIndex; break;
                case "many": _v[f.Key] = ((CheckedListBox)f.C).CheckedIndices.Cast<int>().ToList(); break;
                default: _v[f.Key] = t; break;
            }
            _memo[f.Key] = t;
        }
        return null;
    }

    private void Fill(Func<Field, string?> value)
    {
        _loading = true;
        foreach (var f in _fs)
        {
            if (f.C == null || value(f) is not { } v) continue;
            switch (f.C)
            {
                case CheckBox c: c.Checked = v == "1"; break;
                case CheckedListBox c: { var on = new HashSet<string>(v.Split('|')); for (int i = 0; i < f.Items.Count; i++) c.SetItemChecked(i, v == "*" || on.Contains(f.Items[i])); break; }
                case ComboBox c when f.Kind == "choice": { int i = f.Items.IndexOf(v); if (i >= 0) c.SelectedIndex = i; break; }      // 这个项目里没有的选项保持现状
                default: f.C.Text = v; break;
            }
        }
        _loading = false; Start();
    }

    private void Plans(Control at)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools", "参数方案", _id);
        var fs = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.txt").OrderBy(x => x).ToList() : new List<string>(); var m = new ContextMenuStrip { Font = Ui.Font };
        string Show(string p) => Path.GetFileNameWithoutExtension(p).Replace("&", "&&");
        void Use(string p) { var v = Kit.Memo.ReadFile(p); Fill(f => v.TryGetValue(f.Key, out var s) ? s : null); }
        Dictionary<string, string> Cur() => _fs.Where(f => f.C != null).ToDictionary(f => f.Key, Now);
        foreach (var p in fs) m.Items.Add(Show(p), null, (_, _) => Try(() => Use(p)));
        if (fs.Count > 0) m.Items.Add(new ToolStripSeparator());
        m.Items.Add("把现在的参数存为方案…", null, (_, _) => Try(() => { Directory.CreateDirectory(dir); using var o = new SaveFileDialog { Filter = "参数方案|*.txt", InitialDirectory = dir, FileName = "我的方案.txt", Title = "给方案起个名字" }; if (o.ShowDialog(_f) == DialogResult.OK) { Kit.Memo.WriteFile(o.FileName, Cur()); Say("方案存好了，下次点「参数方案」就能选。发给同事也能用。"); } }));
        m.Items.Add("导入（同事发来的方案文件）…", null, (_, _) => Try(() => { using var o = new OpenFileDialog { Filter = "参数方案|*.txt" }; if (o.ShowDialog(_f) == DialogResult.OK) { Use(o.FileName); Kit.Memo.WriteFile(Path.Combine(dir, Path.GetFileName(o.FileName)), Cur()); } }));
        if (fs.Count > 0) { var del = new ToolStripMenuItem("删除方案"); foreach (var p in fs) del.DropDownItems.Add(Show(p), null, (_, _) => { if (MessageBox.Show(_f, $"删除方案「{Path.GetFileNameWithoutExtension(p)}」？", _title, MessageBoxButtons.YesNo) == DialogResult.Yes) Try(() => File.Delete(p)); }); m.Items.Add(del); }
        m.Closed += (_, _) => _f?.BeginInvoke(new Action(m.Dispose)); m.Show(at, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
    }

    // ───────── 计算 ─────────
    private void Stop() { _pump.Stop(); _late.Stop(); _run?.Dispose(); _run = null; }

    private void Start()
    {
        if (_t == null || _busy) return;
        Stop(); Halt = false; _drawn = 0; if (Read() is { } err) { Fail(err); return; }
        Draw(); Fold(); Rows.Clear(); Head = Note = ""; _t.Empty = "正在计算…"; foreach (var a in _acts) if (a.NeedRows) a.B!.Enabled = false;
        if (_after == null) Say("正在计算…");
        try { _run = Calc(this).GetEnumerator(); } catch (KitException ex) { Fail(ex.Message); return; }
        if (_stop != null) _stop.Visible = true; 
        _pump.Start();
    }

    private void Draw()
    {
        if (_view == null) return;
        try { var s = View!(this); _view.Show(s); _viewSay.Text = s.Note; } catch (Exception ex) { _view.Fail(ex is KitException ? ex.Message : "这组参数画不出示意"); _viewSay.Text = ""; }
    }

    private void Step()
    {
        if (_run == null) { _pump.Stop(); return; }
        _pump.Stop(); if (Ready?.Invoke(false) is { } no) { _run.Dispose(); _run = null; Fail(no); return; }
        var w = Stopwatch.StartNew();
        try { while (_run.MoveNext()) if (w.ElapsedMilliseconds > (Via == null ? 40 : 120)) { if (_after == null) Say(_run.Current); if (Live && Rows.Count > _drawn) { if (_drawn == 0) _t!.Items.Clear(); _t!.Items.AddRange(Rows.Skip(_drawn)); _drawn = Rows.Count; _t.Refill(); _head.Text = $"已经列出 {Rows.Count} 处…"; } _pump.Start(); return; } }
        catch (Exception ex) { if (ex is not KitException) KitLog.Write(_title, ex); _run = null; Fail(ex is KitException ? ex.Message : "没算完：" + ex.Message); return; }
        _run.Dispose(); _run = null; Finish();
    }

    private void Fail(string why) { if (_stop != null) _stop.Visible = false; Rows.Clear(); _t!.Items.Clear(); _t.Empty = why; _t.Refill(); _head.Text = ""; Say(_after != null ? _after + "　" + why : why, true); _after = null; Names(); }

    private void Finish()
    {
        if (_stop != null) _stop.Visible = false;
        var gs = Rows.Select(r => r.Group).Where(g => g.Length > 0).Distinct().ToList();
        _t!.Items.Clear(); _t.Items.AddRange(Rows); _t.Empty = Halt ? "还没找到就停了" : Empty;
        _t.SetGroups(gs); _t.Refill(); _head.Text = Head;
        if (_after != null) Say(_after + (Note.Length > 0 ? "　" + Note : "")); else Say(Note, Note.Length > 0);
        _after = null; Names();
    }

    private void Names()
    {
        if (_t == null) return; var on = Checks ? Rows.Where(r => r.On).ToList() : Rows;
        foreach (var a in _acts) { if (a.Name != null) a.B!.Text = on.Count > 0 ? a.Name(on) : a.Text; a.B!.Enabled = _run == null && !_busy && (!a.NeedRows || on.Count > 0); }
    }

    private void Say(string s, bool warn = false) { _say.Text = s; _say.ForeColor = warn ? Look.Orange : Look.Ink; }

    /// <summary>要碰模型的事：常驻窗口里排队，等 Revit 空下来做。</summary>
    private void Run(Action a) { if (Via == null) Try(a); else Via(() => { if (_f is not { IsDisposed: false }) return; if (Ready?.Invoke(true) is { } no) Say(no, true); else Try(a); }); }
    /// <summary>底部写一句话。</summary>
    public void Tell(string s, bool warn = false) => Say(s, warn);

    private void Do(Act a) { if (Via == null) Now(a); else Via(() => { if (_f is not { IsDisposed: false } || _run != null && a.NeedRows) return; if (Ready?.Invoke(true) is { } no) Say(no, true); else Now(a); }); }

    /// <summary>现在列出来的行（按分类和搜索筛过）。</summary>
    public IList<BoardRow> Shown => _t?.Shown ?? new List<BoardRow>();
    /// <summary>去看上一行或下一行，等于替用户双击它。刚看过的那行不在了，就接着看补上来的那行。</summary>
    public void Move(int by)
    {
        var l = Shown; if (l.Count == 0) return; int at = l.ToList().FindIndex(r => _seen != null && ReferenceEquals(r.Tag, _seen));
        int i = at >= 0 ? at + by : _seenAt < 0 ? 0 : by > 0 ? _seenAt : _seenAt - 1; i = (i + l.Count) % l.Count; _t!.Show(l[i]); See(l[i]); Open?.Invoke(l[i]);
    }
    private void See(BoardRow r) { _seen = r.Tag; _seenAt = Shown.IndexOf(r); }

    private void Now(Act a)
    {
        if (a.Leave) { _leave = () => { try { a.Do(Rows); } catch (OperationCanceledException) { } catch (Exception ex) when (ex.GetType().Name == "OperationCanceledException") { } }; _f!.Close(); return; }
        var on = Checks ? Rows.Where(r => r.On).ToList() : Rows.ToList(); _busy = true; Names(); _f!.Cursor = Cursors.WaitCursor; Say("正在处理…"); _say.Update(); string? r = null; bool bad = false;
        try { r = a.Do(on); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { bad = true; if (ex is not KitException) KitLog.Write(_title, ex); Say(ex is KitException ? ex.Message : "没做成，改动已撤回：" + ex.Message, true); }
        finally { _busy = false; _f.Cursor = Cursors.Default; }
        if (_f.IsDisposed || !_f.Visible) return;
        if (r != null && Keep) { Keep = false; Say(r); Names(); }
        else if (r != null) { _after = r.Length > 0 ? r : null; Say(r); Start(); } else { if (!bad && !Keep) Say(""); Keep = false; Names(); }
    }

    private void Export()
    {
        using var d = new SaveFileDialog { Filter = "Excel 工作簿|*.xlsx" + (MoreSave != null ? "|" + MoreFilter : ""), FileName = _title }; if (d.ShowDialog(_f) != DialogResult.OK) return;
        if (d.FilterIndex == 2) { Try(() => Say(MoreSave!(d.FileName))); return; }
        Try(() =>
        {
            Xlsx.Write(d.FileName, ("结果", _cols.Select(c => c.Item1).ToArray(), _t!.Shown.Select(r => r.V.Select(v => v ?? "").ToArray())),
                ("参数", new[] { "参数", "值" }, _fs.Where(f => f.C != null && (f.When?.Invoke(this) ?? true)).Select(f => new object[] { f.Label, f.Kind == "bool" ? Now(f) == "1" ? "是" : "否" : Now(f) == "*" ? "全部" : Now(f) }).Concat(new[] { new object[] { "合计", Head } })));
            Say($"已导出 {_t.Shown.Count} 行：" + d.FileName);
        });
    }

    private void Try(Action a)
    {
        try { a(); }
        catch (KitException ex) { Say(ex.Message, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("没写成，文件可能正被打开：" + ex.Message, true); }
        catch (Exception ex) { KitLog.Write(_title, ex); Say("没做成：" + ex.Message, true); }
    }

    public void Dispose() { Stop(); _pump.Dispose(); _late.Dispose(); }
}
