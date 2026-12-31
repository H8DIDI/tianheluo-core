using System.Drawing;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using UIDocument = Autodesk.Revit.UI.UIDocument;

namespace KaifaTools.MepOpening;

/// <summary>上半部设置，下半部清单。对话框是模态的，按钮事件里可以直接用 Revit API。</summary>
internal sealed class OpeningForm : Form
{
    private readonly UIDocument? _ui; private UIDocument _uidoc => _ui!;
    private List<HoleRow> _rows = new List<HoleRow>();
    private Options _found = new Options();
    public bool Changed { get; private set; }

    private readonly ComboBox _scope = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly CheckBox _pipe = Chk("水管"), _duct = Chk("风管"), _tray = Chk("桥架"), _conduit = Chk("线管"), _linkMep = Chk("链接里的管线也算", false);
    private readonly CheckBox _wall = Chk("墙"), _floor = Chk("楼板"), _beam = Chk("梁"), _linkHost = Chk("链接里的墙板梁也算");
    private readonly CheckBox _cut = Chk("开洞（只对本模型的墙板梁）"), _sleeve = Chk("放套管");
    private readonly NumericUpDown _clearRound = Num(10, 0, 200), _clearRect = Num(50, 0, 500), _step = Num(10, 1, 100), _merge = Num(0, 0, 2000), _slab = Num(50, 0, 500);
    private readonly DataGridView _grid = new DataGridView();
    private readonly Label _status = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly Kit.DemoBox _demo = new Kit.DemoBox(OpenClips.All); private readonly Button _find = Btn("查找");
    private readonly Button _go = Btn("生成"), _csv = Btn("导出清单");

    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "data", "mep-opening.json");

    private static CheckBox Chk(string t, bool on = true) => new CheckBox { Text = t, Checked = on, AutoSize = true, Margin = new Padding(3, 5, 10, 3) };
    private static NumericUpDown Num(int v, int min, int max) => new NumericUpDown { Minimum = min, Maximum = max, Value = v, Width = 62 };
    private static Button Btn(string t) => new Button { Text = t, AutoSize = true, Height = 30, Padding = new Padding(8, 0, 8, 0) };
    private static Label Lab(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };

    /// <param name="uidoc">出样图时是 null。</param>
    public OpeningForm(UIDocument? uidoc)
    {
        _ui = uidoc;
        Text = "管线开洞与套管";
        Font = new Font("Microsoft YaHei UI", 9F);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = false; MinimizeBox = false;
        ClientSize = new Size(1080, 680); MinimumSize = new Size(860, 480);

        _scope.Items.AddRange(new object[] { "选中的管线", "当前视图的管线", "整个模型的管线" });
        _scope.SelectedIndex = uidoc?.Selection.GetElementIds().Count > 0 ? 0 : 1;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10) };
        for (int i = 0; i < 1; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        var set = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty };
        set.Controls.Add(Row(Lab("管线"), _scope, _pipe, _duct, _tray, _conduit, _linkMep));
        set.Controls.Add(Row(Lab("穿过"), _wall, _floor, _beam, _linkHost));
        set.Controls.Add(Row(Lab("圆管与套管间隙"), _clearRound, Lab("风管桥架四周间隙"), _clearRect, Lab("洞口取整到"), _step));
        set.Controls.Add(Row(Lab("净距小于此值合并（0 不合并）"), _merge, Lab("楼板套管高出板面"), _slab, Lab("（都是毫米）")));
        var find = _find; find.Margin = new Padding(3, 6, 3, 3);
        set.Controls.Add(Row(_cut, _sleeve, find, Kit.Look.Link(Kit.HowTo.Button("管线开洞与套管", OpenClips.All))));
        _demo.Size = new Size(300, 210); _demo.Follow(find, OpenClips.All[0].Title); _demo.Follow(_go, OpenClips.All[1].Title); _demo.Follow(_merge, OpenClips.All[2].Title); _demo.Follow(_sleeve, OpenClips.All[3].Title);
        var head = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
        head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); head.Controls.Add(set, 0, 0); head.Controls.Add(_demo, 1, 0);
        root.Controls.Add(head);
        find.Click += (_, _) => Find();

        _grid.Dock = DockStyle.Fill;
        _grid.AllowUserToAddRows = _grid.AllowUserToDeleteRows = false;
        _grid.RowHeadersVisible = false; _grid.BackgroundColor = SystemColors.Window;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;
        _grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "做", Width = 36 });
        foreach (var (t, w) in new[] { ("管线", 210), ("穿过的构件", 190), ("楼层", 80), ("洞口", 85), ("套管", 130), ("中心标高(m)", 90) })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = t, Width = w, ReadOnly = true });
        _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "说明 / 结果", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
        _grid.CellDoubleClick += (_, e) => Locate(e.RowIndex);
        root.Controls.Add(_grid);

        var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, Margin = Padding.Empty };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 4; i++) bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var all = Btn("全选 / 全不选");
        all.Click += (_, _) => { bool on = _grid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[0].Value is not true); foreach (DataGridViewRow r in _grid.Rows) r.Cells[0].Value = on; };
        _csv.Click += (_, _) => ExportCsv();
        _go.Click += (_, _) => Go();
        var close = Btn("关闭");
        close.Click += (_, _) => Close();
        bottom.Controls.AddRange(new Control[] { _status, all, _csv, _go, close });
        root.Controls.Add(bottom);
        Controls.Add(root);
        CancelButton = close;

        _go.Enabled = _csv.Enabled = false;
        _status.Text = "先点「查找」。查找不改模型，双击清单里的行可以定位。";
        LoadSettings();
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        _grid.CellValueChanged += (_, _) => Count();
        Kit.Look.Main(_find); Kit.Look.Apply(this); DpiFit.Apply(this);
    }

    /// <summary>「生成」按钮上写着勾了几个；有清单时它是主按钮。</summary>
    private void Count()
    {
        int n = _grid.Rows.Cast<DataGridViewRow>().Count(r => r.Cells[0].Value is true); _go.Text = n > 0 ? $"生成 {n} 个" : "生成"; if (_rows.Count == 0) return;
        Kit.Look.Main(_go); Kit.Look.Plain(_find);
    }

    private static FlowLayoutPanel Row(params Control[] c)
    {
        var p = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = Padding.Empty };
        p.Controls.AddRange(c);
        return p;
    }

    private Options Read() => new Options
    {
        Scope = (Scope)_scope.SelectedIndex, Pipe = _pipe.Checked, Duct = _duct.Checked, Tray = _tray.Checked, Conduit = _conduit.Checked, LinkMeps = _linkMep.Checked,
        Wall = _wall.Checked, Floor = _floor.Checked, Beam = _beam.Checked, LinkHosts = _linkHost.Checked, Cut = _cut.Checked, Sleeve = _sleeve.Checked,
        ClearRound = (double)_clearRound.Value, ClearRect = (double)_clearRect.Value, Step = (double)_step.Value, MergeGap = (double)_merge.Value, SlabExtend = (double)_slab.Value,
    };

    private void Find()
    {
        Cursor = Cursors.WaitCursor;
        try
        {
            _found = Read();
            _rows = OpeningEngine.Find(_uidoc, _found, out string s);
            SaveSettings();
            Fill();
            _status.Text = s;
        }
        catch (Exception ex) { _status.Text = "查找出错：" + ex.Message; }
        finally { Cursor = Cursors.Default; }
    }

    private void Fill()
    {
        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            string sleeve = _found.Sleeve ? r.Sleeve : "";
            _grid.Rows.Add(r.Checked, r.Mep, r.Host.Label, r.Host.Level, r.Size, sleeve, (r.CenterZ / 1000).ToString("0.000"), r.Result.Length > 0 ? r.Result : r.Note);
        }
        _go.Enabled = _csv.Enabled = _rows.Count > 0; Count();
    }

    private void Go()
    {
        _grid.EndEdit();
        var now = Read();
        if (!now.Cut && !now.Sleeve) { _status.Text = "「开洞」和「放套管」至少勾一个。"; return; }
        if (JsonSerializer.Serialize(ToDict(now)) != JsonSerializer.Serialize(ToDict(_found)))
        {
            Find(); _status.Text = "设置改过了，已经按新设置重新查找，核对后再点「生成」。" + _status.Text;
            return;
        }
        var pick = _rows.Where((_, i) => _grid.Rows[i].Cells[0].Value is true).ToList();
        if (pick.Count == 0) { _status.Text = "清单里没有勾选。"; return; }
        Cursor = Cursors.WaitCursor;
        try
        {
            string msg = OpeningEngine.Apply(_uidoc.Document, pick, now);
            Changed = true;
            foreach (var r in pick) r.Checked = false;
            Fill();
            _go.Enabled = false;            // 模型已经变了，要再做先重新查找
            _status.Text = msg + "　不满意就关掉窗口按 Ctrl+Z。";
        }
        catch (Exception ex) { _status.Text = "写入出错，模型没有改动：" + ex.Message; }
        finally { Cursor = Cursors.Default; }
    }

    private void Locate(int i)
    {
        if (i < 0 || i >= _rows.Count) return;
        var ids = _rows[i].Items.Where(c => !c.Mep.Linked).Select(c => c.Mep.Id).ToList();
        if (_rows[i].Host.Link is null) ids.Add(_rows[i].Host.El.Id);
        if (ids.Count == 0) { _status.Text = "管线和构件都在链接里，没法直接定位。"; return; }
        try { _uidoc.Selection.SetElementIds(ids); _uidoc.ShowElements(ids); } catch (Exception ex) { _status.Text = "定位不了：" + ex.Message; }
    }

    private void ExportCsv()
    {
        using var d = new SaveFileDialog { Filter = "CSV 表格|*.csv", FileName = "开洞套管清单_" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        static string Q(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
        var sb = new StringBuilder("序号,管线,穿过的构件,楼层,洞口(mm),套管,中心X(m),中心Y(m),中心标高(m),说明,结果\r\n");
        int n = 1;
        foreach (var r in _rows)
        {
            double x = r.Items.Average(c => (c.Enter.X + c.Exit.X) / 2000), y = r.Items.Average(c => (c.Enter.Y + c.Exit.Y) / 2000);
            sb.Append(string.Join(",", (n++).ToString(), Q(r.Mep), Q(r.Host.Label), Q(r.Host.Level), Q(r.Size), Q(_found.Sleeve ? r.Sleeve : ""),
                x.ToString("0.000", CultureInfo.InvariantCulture), y.ToString("0.000", CultureInfo.InvariantCulture), (r.CenterZ / 1000).ToString("0.000", CultureInfo.InvariantCulture), Q(r.Note), Q(r.Result))).Append("\r\n");
        }
        try { File.WriteAllText(d.FileName, sb.ToString(), new UTF8Encoding(true)); _status.Text = "已导出：" + d.FileName; }
        catch (Exception ex) { _status.Text = "写不了文件：" + ex.Message; }
    }

    // ───────────── 记住设置 ─────────────

    private static Dictionary<string, double> ToDict(Options o) => new Dictionary<string, double>
    {
        ["scope"] = (int)o.Scope, ["pipe"] = o.Pipe ? 1 : 0, ["duct"] = o.Duct ? 1 : 0, ["tray"] = o.Tray ? 1 : 0, ["conduit"] = o.Conduit ? 1 : 0, ["linkMep"] = o.LinkMeps ? 1 : 0,
        ["wall"] = o.Wall ? 1 : 0, ["floor"] = o.Floor ? 1 : 0, ["beam"] = o.Beam ? 1 : 0, ["linkHost"] = o.LinkHosts ? 1 : 0, ["cut"] = o.Cut ? 1 : 0, ["sleeve"] = o.Sleeve ? 1 : 0,
        ["clearRound"] = o.ClearRound, ["clearRect"] = o.ClearRect, ["step"] = o.Step, ["merge"] = o.MergeGap, ["slab"] = o.SlabExtend,
    };

    private void SaveSettings()
    {
        try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!); File.WriteAllText(SettingsPath, JsonSerializer.Serialize(ToDict(Read()))); } catch (Exception) { }
    }

    private void LoadSettings()
    {
        Dictionary<string, double>? d = null;
        try { if (File.Exists(SettingsPath)) d = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(SettingsPath)); } catch (Exception) { }
        if (d is null) return;
        void C(CheckBox c, string k) { if (d.TryGetValue(k, out double v)) c.Checked = v != 0; }
        void N(NumericUpDown c, string k) { if (d.TryGetValue(k, out double v)) c.Value = Math.Min(c.Maximum, Math.Max(c.Minimum, (decimal)v)); }
        C(_pipe, "pipe"); C(_duct, "duct"); C(_tray, "tray"); C(_conduit, "conduit"); C(_linkMep, "linkMep"); C(_wall, "wall"); C(_floor, "floor"); C(_beam, "beam"); C(_linkHost, "linkHost"); C(_cut, "cut"); C(_sleeve, "sleeve");
        N(_clearRound, "clearRound"); N(_clearRect, "clearRect"); N(_step, "step"); N(_merge, "merge"); N(_slab, "slab");
    }
}
