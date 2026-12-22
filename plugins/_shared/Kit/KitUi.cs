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
        DpiFit.Apply(f);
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
    private sealed class Row { public string Key = "", Label = "", Kind = ""; public string Def = ""; public double Min = double.MinValue, Max = double.MaxValue; public IList<string> Items = Array.Empty<string>(); public bool Required; public int Lines; public Control? C; public string Hint = ""; }
    private readonly List<Row> _rows = new List<Row>();
    private readonly Dictionary<string, object> _v = new Dictionary<string, object>();
    private readonly string _title, _intro; private readonly Memo _memo;
    public string OkText = "下一步";
    public Ask(string title, string intro, string memo) { _title = title; _intro = intro; _memo = new Memo(memo); }

    public Ask Num(string k, string label, double def, double min = double.MinValue, double max = double.MaxValue, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "num", Def = def.ToString("0.####"), Min = min, Max = max, Hint = hint }); return this; }
    public Ask Text(string k, string label, string def = "", bool required = false, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "text", Def = def, Required = required, Hint = hint }); return this; }
    public Ask Memo(string k, string label, string def, int lines = 6, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "memo", Def = def, Lines = lines, Hint = hint }); return this; }
    public Ask Bool(string k, string label, bool def, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "bool", Def = def ? "1" : "0", Hint = hint }); return this; }
    public Ask Choice(string k, string label, IList<string> items, int def = 0, string hint = "")
    {
        if (items.Count == 0) throw new KitException($"项目里没有可用的「{label}」，请先载入或新建。");
        _rows.Add(new Row { Key = k, Label = label, Kind = "choice", Items = items, Def = items[Math.Min(Math.Max(def, 0), items.Count - 1)], Hint = hint }); return this;
    }
    /// <summary>可以从列表里选，也可以手填。</summary>
    public Ask Combo(string k, string label, IList<string> items, string def = "", bool required = true, string hint = "") { _rows.Add(new Row { Key = k, Label = label, Kind = "combo", Items = items, Def = def, Required = required, Hint = hint }); return this; }
    public Ask Checks(string k, string label, IList<string> items, bool on = false, int lines = 8) { _rows.Add(new Row { Key = k, Label = label, Kind = "checks", Items = items, Def = on ? "*" : "", Lines = lines }); return this; }

    public double N(string k) => (double)_v[k];
    public string S(string k) => (string)_v[k];
    public bool B(string k) => (bool)_v[k];
    public int I(string k) => (int)_v[k];
    public List<int> L(string k) => (List<int>)_v[k];
    public string[] Lines(string k) => S(k).Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();

    public bool Show()
    {
        const int W = 620, X = 230, CW = 360;
        using var f = new Form { Text = _title, Font = Ui.Font, StartPosition = FormStartPosition.CenterScreen, MinimizeBox = false, ShowInTaskbar = false };
        int top = _intro.Length == 0 ? 6 : 10 + Ui.TextHeight(_intro, W - 24);
        if (_intro.Length > 0) f.Controls.Add(new Label { Text = _intro, Left = 12, Top = 8, Width = W - 24, Height = top - 8, Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right });
        var panel = new Panel { Left = 0, Top = top, Width = W, AutoScroll = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        int y = 4;
        foreach (var r in _rows)
        {
            string val = _memo[r.Key] ?? r.Def; int h = 24;
            int lh = Math.Max(22, Ui.TextHeight(r.Label, X - 24));
            if (r.Kind != "bool") panel.Controls.Add(new Label { Text = r.Label, Left = 12, Top = y + 4, Width = X - 20, Height = lh });
            switch (r.Kind)
            {
                case "choice":
                    { var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var i in r.Items) c.Items.Add(i); int ix = r.Items.IndexOf(val); c.SelectedIndex = ix >= 0 ? ix : Math.Max(0, r.Items.IndexOf(r.Def)); r.C = c; break; }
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
                        r.C = c; break;
                    }
                default: r.C = new TextBox { Text = val }; break;
            }
            r.C.Left = r.Kind == "bool" ? 12 : X; r.C.Top = y; r.C.Width = r.Kind == "bool" ? W - 40 : CW; r.C.Height = h;
            r.C.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(r.C); y += Math.Max(h, lh) + 4;
            if (r.Hint.Length > 0) { int hh = Ui.TextHeight(r.Hint, CW); panel.Controls.Add(new Label { Text = r.Hint, ForeColor = Color.Gray, Left = r.Kind == "bool" ? 30 : X, Top = y - 2, Width = CW, Height = hh }); y += hh; }
            y += 4;
        }
        int ph = Math.Min(y + 6, 560);
        panel.Height = ph;
        f.ClientSize = new Size(W, top + ph + 50);
        f.Controls.Add(panel);
        var ok = new Button { Text = OkText, Left = W - 220, Top = top + ph + 10, Width = 100, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        var ca = new Button { Text = "取消", Left = W - 112, Top = top + ph + 10, Width = 100, Height = 30, Anchor = AnchorStyles.Bottom | AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => { var err = Read(); if (err != null) MessageBox.Show(f, err, _title); else { _memo.Save(); f.DialogResult = DialogResult.OK; } };
        f.Controls.Add(ok); f.Controls.Add(ca); f.CancelButton = ca;
        if (!_rows.Any(r => r.Kind == "memo")) f.AcceptButton = ok;
        DpiFit.Apply(f);
        return f.ShowDialog(Owner.Me) == DialogResult.OK;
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
                case "bool": _v[r.Key] = ((CheckBox)r.C).Checked; _memo[r.Key] = ((CheckBox)r.C).Checked ? "1" : "0"; break;
                case "choice": _v[r.Key] = ((ComboBox)r.C).SelectedIndex; _memo[r.Key] = r.Items[((ComboBox)r.C).SelectedIndex]; break;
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
            f.Controls.Add(ok);
        }
        else if (locate != null) f.Controls.Add(new Label { Text = "双击一行可以在模型里选中它。", Left = 132, Top = H - 36, Width = 260, Height = 22, ForeColor = Color.Gray, Anchor = bl });
        var ca = new Button { Text = okText != null ? "取消" : "关闭", Left = W - 112, Top = H - 42, Width = 100, Height = 30, Anchor = br, DialogResult = DialogResult.Cancel };
        f.Controls.Add(ca); f.CancelButton = ca;
        DpiFit.Apply(f);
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
