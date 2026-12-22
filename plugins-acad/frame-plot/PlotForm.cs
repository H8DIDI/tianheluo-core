// 天河落 · 图框批量打印：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Frames
{
    sealed class PlotForm
    {
        public enum Do { Close, Sample, Auto, Print, Split, Files }

        public List<Frame> Frames = new List<Frame>();
        public List<string> Layouts = new List<string>();
        public List<string> Devices = new List<string>(), Styles = new List<string>();
        public string FileName = "", DefaultDir = "";
        public Action<Frame> Zoom;
        public StampSet Stamp = new StampSet();
        public bool Multi;                                          // 列表里是另外选的一批文件，不是当前图
        public Func<List<Frame>, string, List<Frame>> Sorter;
        public Func<Form, string, DialogResult> ShowDialog;       // 由插件提供（AutoCAD 的模态显示）

        public Do Action = Do.Close;
        public string Device = "", Ctb = "", Paper = "", Order = FrameRules.Orders[0], Rule = "{图号} {图名}", Dir = "", Version = "2013";
        public bool OneFile = true, Origin;
        public List<Frame> Selected => Frames.Where(f => f.Use).ToList();

        Form _f; DataGridView _g; ComboBox _dev, _ctb, _paper, _order, _ver; TextBox _rule, _dir; RadioButton _one, _each; CheckBox _origin; Label _sum;
        bool _filling;

        void Build()
        {
            var f = _f = Ui.NewForm("天河落 · 图框批量打印", 940, 640);
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true; f.MinimumSize = new Size(900, 560);
            _sum = Ui.Label(f, "", 14, 12, 912); _sum.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right; _sum.Height = 22;
            Ui.Label(f, (Multi ? "这是另外选的一批文件；" : "双击一行在图上看位置；") + "图号、图名、图幅可以直接改（只用来起文件名和选纸，不改图）。", 14, 36, 912, SystemColors.GrayText).Height = 20;

            _g = new DataGridView
            {
                Left = 14, Top = 62, Width = 912, Height = 330, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                RowHeadersVisible = false, AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = SystemColors.Window, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            _g.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "打", FillWeight = 26 });
            void T(string h, int w, bool ro) => _g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = h, FillWeight = w, ReadOnly = ro, SortMode = DataGridViewColumnSortMode.NotSortable });
            T("序号", 34, true); T("位置", Multi ? 130 : 60, true); T("图号", 110, false); T("图名", 200, false);
            var cp = new DataGridViewComboBoxColumn { HeaderText = "图幅", FillWeight = 80, FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox };
            cp.Items.Add("");
            foreach (var p in FrameRules.Papers) cp.Items.Add(p.Name);
            _g.Columns.Add(cp);
            T("比例", 70, true); T("怎么认出来的", 150, true);
            _g.CellValueChanged += (_, e) =>
            {
                if (_filling || e.RowIndex < 0) return;
                var x = Frames[e.RowIndex]; var v = _g.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
                if (e.ColumnIndex == 0) { x.Use = v is bool b && b; Sum(); }
                else if (e.ColumnIndex == 3) x.Number = Convert.ToString(v) ?? "";
                else if (e.ColumnIndex == 4) x.Title = Convert.ToString(v) ?? "";
                else if (e.ColumnIndex == 5) { FrameRules.SetPaper(x, Convert.ToString(v)); _g.Rows[e.RowIndex].Cells[6].Value = x.ScaleText; }
            };
            _g.CurrentCellDirtyStateChanged += (_, __) => { if (_g.IsCurrentCellDirty && !(_g.CurrentCell is DataGridViewTextBoxCell)) _g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _g.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && (e.ColumnIndex < 3 || e.ColumnIndex > 5) && !Multi) Zoom?.Invoke(Frames[e.RowIndex]); };
            _g.DataError += (_, e) => e.ThrowException = false;
            f.Controls.Add(_g);

            // 表格下面的按钮和选项整体贴底
            var p1 = new Panel { Left = 0, Top = 396, Width = 940, Height = 244, Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            f.Controls.Add(p1);
            Btn(p1, "全选", 14, 4, 66, () => All(true)); Btn(p1, "全不选", 86, 4, 72, () => All(false));
            Btn(p1, "在图上看", 164, 4, 84, () => { if (_g.CurrentRow != null) Zoom?.Invoke(Frames[_g.CurrentRow.Index]); }).Enabled = !Multi;
            Btn(p1, "点一个图框做样例…", 254, 4, 146, () => End(Do.Sample)).Enabled = !Multi;
            Btn(p1, "打多个文件…", 522, 4, 106, () => End(Do.Files));
            Btn(p1, Multi ? "回到当前图" : "重新自动识别", 406, 4, 110, () => End(Do.Auto));
            Ui.Label(p1, "顺序", 640, 10);
            _order = Combo(p1, 680, 6, 246, FrameRules.Orders, Order);
            _order.SelectedIndexChanged += (_, __) => { Order = (string)_order.SelectedItem; Frames = Sorter != null ? Sorter(Frames, Order) : FrameRules.Sort(Frames, Order, Layouts); Fill(); };
            _order.Anchor = AnchorStyles.Top | AnchorStyles.Right;

            var gb = new GroupBox { Text = "打印", Left = 14, Top = 38, Width = 560, Height = 156 }; p1.Controls.Add(gb);
            Ui.Label(gb, "打印机", 12, 28); _dev = Combo(gb, 70, 24, 476, Devices, Device.Length > 0 ? Device : Devices.FirstOrDefault());
            Ui.Label(gb, "打印样式", 12, 60); _ctb = Combo(gb, 84, 56, 200, new[] { "（图里原来的）" }.Concat(Styles), Ctb.Length > 0 ? Ctb : "monochrome.ctb");
            Ui.Label(gb, "纸张", 300, 60); _paper = Combo(gb, 340, 56, 206, new[] { "按图框的图幅", "全部缩到 A3", "全部缩到 A4", "全部缩到 A2", "全部缩到 A1" }, Paper.Length > 0 ? "全部缩到 " + Paper : "按图框的图幅");
            _one = new RadioButton { Text = Multi ? "每个文件一个 PDF" : "合成一个 PDF", Left = 14, Top = 90, AutoSize = true, Checked = OneFile }; _each = new RadioButton { Text = "每张一个 PDF", Left = 160, Top = 90, AutoSize = true, Checked = !OneFile };
            gb.Controls.Add(_one); gb.Controls.Add(_each);
            var st = Btn(gb, "水印和签名…", 426, 86, 120, null); void St() => st.Text = Stamp.Any ? "✓ 水印和签名…" : "水印和签名…"; St();
            st.Click += (_, __) => { using (var w = StampForm.Create(Stamp)) if (w.ShowDialog(_f) == DialogResult.OK) St(); };
            var hint = Ui.Label(gb, "", 12, 124, 536, SystemColors.GrayText); hint.Height = 20;
            void DevChanged()
            {
                bool pdf = (_dev.Text ?? "").IndexOf("pdf", StringComparison.OrdinalIgnoreCase) >= 0;
                _one.Enabled = _each.Enabled = pdf;
                hint.Text = pdf ? "生成 PDF 文件，已有同名文件不覆盖，自动加编号。" : "这是实体打印机，点「开始打印」会直接出纸。";
            }
            _dev.SelectedIndexChanged += (_, __) => DevChanged(); DevChanged();

            var gs = new GroupBox { Text = "拆成单个 DWG（只拆模型空间里的图框）", Left = 586, Top = 38, Width = 340, Height = 156 }; p1.Controls.Add(gs);
            _origin = Ui.Check(gs, "图框左下角移到原点（不勾保持坐标）", 12, 28, Origin);
            Ui.Label(gs, "保存版本", 12, 62); _ver = Combo(gs, 84, 58, 120, new[] { "2018", "2013", "2010", "2007", "2004" }, Version);
            Ui.Label(gs, "跨出图框的对象会整个带过去，数量写在结果里。外部参照改成绝对路径。", 12, 92, 316, SystemColors.GrayText).Height = 52;

            Ui.Label(p1, "文件名", 14, 212); _rule = new TextBox { Left = 66, Top = 208, Width = 190, Text = Rule }; p1.Controls.Add(_rule);
            new ToolTip().SetToolTip(_rule, "可以用：{序号} {图号} {图名} {图幅} {布局} {文件名}");
            Ui.Label(p1, "存到", 266, 212); _dir = new TextBox { Left = 304, Top = 208, Width = 226, Text = Dir.Length > 0 ? Dir : DefaultDir }; p1.Controls.Add(_dir);
            Btn(p1, "选…", 534, 207, 42, () => { using (var d = new FolderBrowserDialog { SelectedPath = _dir.Text }) if (d.ShowDialog(_f) == DialogResult.OK) _dir.Text = d.SelectedPath; });
            Btn(p1, "拆成 DWG", 622, 206, 96, () => End(Do.Split)); Btn(p1, "关闭", 838, 206, 88, () => End(Do.Close));
            var ok = Btn(p1, "开始打印", 726, 206, 104, () => End(Do.Print)); ok.Font = new Font(ok.Font, FontStyle.Bold);
            Fill();
        }

        static Button Btn(Control p, string t, int x, int y, int w, Action a) { var b = Ui.Btn(p, t, x, y, w); if (a != null) b.Click += (_, __) => a(); return b; }

        static ComboBox Combo(Control p, int x, int y, int w, IEnumerable<string> items, string sel)
        {
            var c = new ComboBox { Left = x, Top = y, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (var s in items) c.Items.Add(s);
            var i = c.Items.Cast<string>().ToList().FindIndex(s => string.Equals(s, sel, StringComparison.OrdinalIgnoreCase));
            if (c.Items.Count > 0) c.SelectedIndex = Math.Max(0, i);
            p.Controls.Add(c); return c;
        }

        void All(bool on) { foreach (var x in Frames) x.Use = on; Fill(); }

        void Sum()
        {
            _sum.Text = Frames.Count == 0 ? "没有认出图框。点「点一个图框做样例」，在图上点一个图框，同样的都会找出来。"
                : $"找到 {Frames.Count} 个图框，选中 {Frames.Count(x => x.Use)} 个：" + string.Join("，", Frames.Where(x => x.Use).GroupBy(x => x.Paper.Length == 0 ? "非标准图幅" : x.Paper).Select(g => $"{g.Key} {g.Count()} 张"));
        }

        void Fill()
        {
            _filling = true;
            _g.Rows.Clear();
            for (int i = 0; i < Frames.Count; i++)
            {
                var x = Frames[i];
                _g.Rows.Add(x.Use, i + 1, x.File.Length > 0 ? Path.GetFileName(x.File) + " · " + x.SpaceText : x.SpaceText, x.Number, x.Title, x.Paper, x.ScaleText, x.Basis);
            }
            _filling = false;
            Sum();
        }

        void End(Do a)
        {
            _g.EndEdit();
            Device = _dev.Text; Ctb = _ctb.SelectedIndex <= 0 ? "" : _ctb.Text; Paper = _paper.SelectedIndex <= 0 ? "" : _paper.Text.Substring(_paper.Text.Length - 2);
            OneFile = _one.Checked; Origin = _origin.Checked; Version = _ver.Text; Rule = _rule.Text.Trim(); Dir = _dir.Text.Trim();
            if (a == Do.Print || a == Do.Split)
            {
                string err = null;
                var sel = Selected;
                if (sel.Count == 0) err = "先勾选要处理的图框。";
                else if (a == Do.Print && Device.Length == 0) err = "没有可用的打印机。";
                else if (a == Do.Split && sel.All(x => x.Space.Length > 0)) err = "选中的都在布局里。拆图只处理模型空间里的图框。";
                else if (!Path.IsPathRooted(Dir)) err = "先选一个保存文件夹。";
                if (err != null) { MessageBox.Show(_f, err, "天河落 · 图框批量打印"); return; }
                if (a == Do.Print && _one.Enabled == false && MessageBox.Show(_f, $"要把 {sel.Count} 张图直接送到打印机「{Device}」出纸吗？", "天河落 · 图框批量打印", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            }
            Action = a;
            _f.DialogResult = a == Do.Close ? DialogResult.Cancel : DialogResult.OK;
            _f.Close();
        }

        public Form Create() { Build(); return _f; }

        public Do Run()
        {
            Action = Do.Close;
            using (var f = Create()) ShowDialog(f, "frame-plot");
            return Action;
        }
    }
}
