using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace KaifaTools.BatchUpgrade;

/// <summary>
/// 模态窗口。升级用计时器一次做一个文件：两个文件之间窗口能刷新、能点停止，又始终在命令里，可以直接用 Revit API。
/// </summary>
internal sealed class UpgradeForm : Form
{
    private readonly Upgrader _up;
    private List<FileRow> _rows = new List<FileRow>();
    private string _root = "";
    private readonly TextBox _src = new TextBox { Dock = DockStyle.Fill }, _dst = new TextBox { Dock = DockStyle.Fill };
    private readonly CheckBox _sub = Chk("包括子文件夹"), _rvt = Chk("项目 rvt"), _rfa = Chk("族 rfa"), _rte = Chk("样板 rte");
    private readonly Button _scan = Btn("列出文件"), _go = Btn("开始升级"), _all = Btn("全选 / 全不选"), _close = Btn("关闭");
    private readonly DataGridView _grid = new DataGridView();
    private readonly ProgressBar _bar = new ProgressBar { Dock = DockStyle.Fill };
    private readonly Label _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 60 };
    private readonly TableLayoutPanel _top;
    private readonly List<int> _queue = new List<int>();
    private int _done, _ok;
    private bool _running, _stop;
    private DateTime _t0;

    private static CheckBox Chk(string t) => new CheckBox { Text = t, Checked = true, AutoSize = true, Margin = new Padding(3, 6, 12, 3) };
    private static Button Btn(string t) => new Button { Text = t, AutoSize = true, Height = 30, Padding = new Padding(8, 0, 8, 0), FlatStyle = FlatStyle.System };
    private static Label Lab(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 8, 3, 3) };

    public UpgradeForm(Upgrader up)
    {
        _up = up;
        Text = "文件和族批量升级（升到 Revit " + up.Current + "）";
        Font = new Font("Microsoft YaHei UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false; MinimizeBox = false;
        ClientSize = new Size(980, 640); MinimumSize = new Size(760, 440);

        _top = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = Padding.Empty };
        _top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var b1 = Btn("选择…"); var b2 = Btn("选择…");
        b1.Click += (_, _) => { if (Pick(_src.Text) is { } p) { _src.Text = p; _dst.Text = UpgradePlan.DefaultTarget(p, _up.Current); Scan(); } };
        b2.Click += (_, _) => { if (Pick(_dst.Text) is { } p) { _dst.Text = p; if (_src.Text.Length > 0) Scan(); } };
        _top.Controls.Add(Lab("要升级的文件夹")); _top.Controls.Add(_src); _top.Controls.Add(b1);
        _top.Controls.Add(Lab("另存到")); _top.Controls.Add(_dst); _top.Controls.Add(b2);

        var opts = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        opts.Controls.AddRange(new Control[] { _sub, _rvt, _rfa, _rte, _scan, Lab("原文件不动，结果另存到新文件夹；已有同名文件会跳过。") });
        _scan.Click += (_, _) => Scan();

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersVisible = false; _grid.BackgroundColor = SystemColors.Window;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "做", Width = 36 });
        foreach (var (t, w) in new[] { ("文件", 360), ("类型", 120), ("现在版本", 75), ("大小", 80) })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = t, Width = w, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "处理 / 结果", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.AddRange(new Control[] { _status, _all, _go, _close });
        _all.Click += (_, _) => ToggleAll();
        _go.Click += (_, _) => { if (_running) { _stop = true; _go.Enabled = false; _status.Text = "做完当前这个文件就停…"; } else Start(); };
        _close.Click += (_, _) => Close();

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(10) };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 14)); root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        root.Controls.Add(_top); root.Controls.Add(opts); root.Controls.Add(_grid); root.Controls.Add(_bar); root.Controls.Add(bottom);
        Controls.Add(root);

        _go.Enabled = _all.Enabled = false;
        _status.Text = "先选文件夹。列出文件只读取版本信息，不打开文件。";
        _timer.Tick += (_, _) => Step();
        FormClosing += (_, e) => { if (_running) { e.Cancel = true; _stop = true; _status.Text = "做完当前这个文件就停，停下后再关窗口。"; } };
        FormClosed += (_, _) => _timer.Dispose();
        DpiFit.Apply(this);
    }

    private string? Pick(string start)
    {
        using var d = new FolderBrowserDialog { ShowNewFolderButton = true };
        if (Directory.Exists(start)) d.SelectedPath = start;
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    }

    private void Scan()
    {
        string src = _src.Text.Trim(), dst = _dst.Text.Trim();
        if (!Directory.Exists(src)) { MessageBox.Show(this, "找不到要升级的文件夹。", Text); return; }
        src = Path.GetFullPath(src);
        if (dst.Length == 0) _dst.Text = dst = UpgradePlan.DefaultTarget(src, _up.Current);
        try { dst = Path.GetFullPath(dst); } catch (Exception) { MessageBox.Show(this, "「另存到」的路径写得不对。", Text); return; }
        if (UpgradePlan.Within(src, dst)) { MessageBox.Show(this, "「另存到」不能是原文件夹或它的上级，请换一个。", Text); return; }
        Cursor = Cursors.WaitCursor;
        try
        {
            _root = dst;
            _rows = _up.Scan(src, dst, _sub.Checked, _rvt.Checked, _rfa.Checked, _rte.Checked, out int bad);
            _grid.Rows.Clear();
            foreach (var r in _rows)
            {
                int i = _grid.Rows.Add(r.Checked, r.Rel, r.Kind, r.Year == 0 ? "?" : r.Year.ToString(), (r.Size / 1048576.0).ToString("0.0") + " MB", UpgradePlan.Text(r.State, _up.Current));
                if (r.State != FileState.Upgrade) { _grid.Rows[i].Cells[0].ReadOnly = true; _grid.Rows[i].DefaultCellStyle.ForeColor = Color.Gray; }
            }
            int n = _rows.Count(r => r.State == FileState.Upgrade);
            _go.Enabled = _all.Enabled = n > 0;
            _bar.Value = 0;
            _status.Text = $"共 {_rows.Count} 个文件，{n} 个要升级" + (bad > 0 ? $"，{bad} 个文件夹没权限读取" : "") + "。";
        }
        catch (Exception ex) { MessageBox.Show(this, "列文件出错：" + ex.Message, Text); }
        finally { Cursor = Cursors.Default; }
    }

    private void ToggleAll()
    {
        bool on = false;
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].State == FileState.Upgrade && _grid.Rows[i].Cells[0].Value is not true) on = true;
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].State == FileState.Upgrade) _grid.Rows[i].Cells[0].Value = on;
    }

    private void Start()
    {
        _grid.EndEdit();
        _queue.Clear();
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].State == FileState.Upgrade && _grid.Rows[i].Cells[0].Value is true && !_rows[i].Result.StartsWith("已升级", StringComparison.Ordinal)) _queue.Add(i);
        if (_queue.Count == 0) { MessageBox.Show(this, "清单里没有勾选要升级的文件。", Text); return; }
        double mb = _queue.Sum(i => _rows[i].Size) / 1048576.0;
        if (MessageBox.Show(this, $"将升级 {_queue.Count} 个文件（原文件共 {mb:0} MB），另存到：\n{_root}\n\n升级期间这个 Revit 不能做别的事。大文件一个可能要几分钟。\n期间 Revit 的警告和弹窗会自动关掉，内容记在清单里。\n\n开始吗？", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        _done = _ok = 0; _stop = false; _running = true; _t0 = DateTime.Now;
        _bar.Maximum = _queue.Count; _bar.Value = 0;
        _top.Enabled = _scan.Enabled = _all.Enabled = _close.Enabled = false;
        _grid.ReadOnly = true;
        _go.Text = "停止";
        _up.Begin();
        Announce();
        _timer.Start();
    }

    private void Announce()
    {
        if (_done >= _queue.Count) return;
        int i = _queue[_done];
        string left = _done == 0 ? "" : $"，约还要 {Math.Ceiling((DateTime.Now - _t0).TotalMinutes / _done * (_queue.Count - _done)):0} 分钟";
        _status.Text = $"第 {_done + 1} / {_queue.Count} 个：{_rows[i].Rel}{left}";
        _grid.Rows[i].Cells[5].Value = "正在升级…";
        try { _grid.FirstDisplayedScrollingRowIndex = Math.Max(0, i - 5); } catch (Exception) { }
    }

    private void Step()
    {
        _timer.Stop();
        if (_stop || _done >= _queue.Count) { Finish(); return; }
        int i = _queue[_done];
        if (_up.Run(_rows[i])) _ok++;
        _grid.Rows[i].Cells[5].Value = _rows[i].Result;
        _done++; _bar.Value = _done;
        if (_done % 20 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        Announce();
        _timer.Start();
    }

    private void Finish()
    {
        _up.Dispose();
        _running = false;
        for (int k = _done; k < _queue.Count; k++) _grid.Rows[_queue[k]].Cells[5].Value = UpgradePlan.Text(FileState.Upgrade, _up.Current);
        _top.Enabled = _scan.Enabled = _all.Enabled = _close.Enabled = _go.Enabled = true;
        _grid.ReadOnly = false;
        for (int c = 1; c < _grid.Columns.Count; c++) _grid.Columns[c].ReadOnly = true;
        _go.Text = "开始升级";
        string report = WriteReport();
        _status.Text = $"升级成功 {_ok} 个，没成功 {_done - _ok} 个" + (_done < _queue.Count ? $"，停止时还剩 {_queue.Count - _done} 个（再点「开始升级」接着做）" : "") + "。" + report;
    }

    private string WriteReport()
    {
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        string f = Path.Combine(_root, "升级清单_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
        var sb = new StringBuilder("文件,类型,原版本,结果,另存到\r\n");
        foreach (var r in _rows)
            sb.Append(string.Join(",", Q(r.Path), Q(r.Kind), r.Year, Q(r.Result.Length > 0 ? r.Result : r.State == FileState.Upgrade ? "没处理" : UpgradePlan.Text(r.State, _up.Current)), Q(r.Result.StartsWith("已升级", StringComparison.Ordinal) ? r.Target : ""))).Append("\r\n");
        try { Directory.CreateDirectory(_root); File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true)); return "清单：" + f; }
        catch (Exception ex) { return "清单没写成：" + ex.Message; }
    }
}
