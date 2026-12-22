// 天河落 AutoCAD 插件共用界面：「先列出来，勾选确认再动手」的清单窗口、选文件列表。不引用 AutoCAD 类型。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

#pragma warning disable 0649     // 每个插件只用到其中一部分
namespace Thl.Acad
{
    sealed class PickRow { public string[] Cells; public object Tag; public bool On = true; public Color? Color; }

    /// <summary>清单窗口：勾选、双击定位、底部说明。Buttons 里点了哪个看 Clicked（从 0 起，-1 = 关掉）。</summary>
    sealed class PickList
    {
        public string Title = "", Head = "";
        public (string name, int width)[] Columns = new (string, int)[0];
        public List<PickRow> Rows = new List<PickRow>();
        public List<string> Notes = new List<string>();
        public bool Checks = true;
        /// <summary>按钮文字；need=true 的要求至少勾一行。</summary>
        public List<(string text, bool need)> Buttons = new List<(string, bool)>();
        public Action<PickRow> Zoom;
        public int Clicked = -1, Width = 860, Height = 540;
        public IEnumerable<PickRow> Picked => Rows.Where(r => r.On);

        public Form Create()
        {
            var f = Ui.NewForm(Title, Width, Height);
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true; f.MinimumSize = new Size(600, 400);
            const AnchorStyles TL = AnchorStyles.Top | AnchorStyles.Left, R = AnchorStyles.Right, B = AnchorStyles.Bottom;
            var h = Ui.Label(f, Head, 14, 10, Width - 28); h.Height = 38; h.Anchor = TL | R;
            int bottom = Notes.Count > 0 ? 124 : 54;
            // 虚拟列表：几万行也不卡
            var lv = new ListView { Left = 14, Top = 52, Width = Width - 28, Height = Height - 52 - bottom, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, VirtualMode = true, Anchor = TL | R | B };
            foreach (var (t, w) in Checks ? new[] { ("选", 34) }.Concat(Columns) : Columns) lv.Columns.Add(t, w);
            string One(string s) { s = (s ?? "").Replace("\r", "").Replace("\n", " ⏎ "); return s.Length > 250 ? s.Substring(0, 250) + "…" : s; }
            lv.RetrieveVirtualItem += (_, e) =>
            {
                var r = Rows[e.ItemIndex]; var c = r.Cells.Select(One).ToArray();
                e.Item = new ListViewItem(Checks ? new[] { r.On ? "√" : "" }.Concat(c).ToArray() : c);
                if (!r.On && Checks) e.Item.ForeColor = SystemColors.GrayText; else if (r.Color.HasValue) e.Item.ForeColor = r.Color.Value;
            };
            lv.VirtualListSize = Rows.Count;
            var cnt = Ui.Label(f, "", 224, Height - 34, 0, SystemColors.GrayText); cnt.Anchor = B | AnchorStyles.Left;
            void Count() { if (Checks) cnt.Text = $"勾选 {Rows.Count(r => r.On)} / {Rows.Count}"; else cnt.Text = $"共 {Rows.Count} 行"; }
            void Flip(IEnumerable<int> ix) { var l = ix.ToList(); if (l.Count == 0) return; var on = !Rows[l[0]].On; foreach (var i in l) Rows[i].On = on; lv.Invalidate(); Count(); }
            if (Checks)
            {
                lv.MouseClick += (_, e) => { var hit = lv.HitTest(e.Location); if (e.Button == MouseButtons.Left && hit.Item != null && e.X < lv.Columns[0].Width) Flip(new[] { hit.Item.Index }); };
                lv.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space) { Flip(lv.SelectedIndices.Cast<int>()); e.Handled = true; } };
                var a = Ui.Btn(f, "全选", 14, Height - 40, 60); a.Click += (_, __) => { foreach (var r in Rows) r.On = true; lv.Invalidate(); Count(); };
                var n = Ui.Btn(f, "全不选", 80, Height - 40, 66); n.Click += (_, __) => { foreach (var r in Rows) r.On = false; lv.Invalidate(); Count(); };
                var v = Ui.Btn(f, "反选", 152, Height - 40, 60); v.Click += (_, __) => { foreach (var r in Rows) r.On = !r.On; lv.Invalidate(); Count(); };
                foreach (var b in new[] { a, n, v }) b.Anchor = B | AnchorStyles.Left;
            }
            if (Zoom != null) lv.DoubleClick += (_, __) => { if (lv.SelectedIndices.Count > 0) try { Zoom(Rows[lv.SelectedIndices[0]]); } catch { } };
            f.Controls.Add(lv); Count();
            if (Notes.Count > 0)
                f.Controls.Add(new TextBox { Left = 14, Top = Height - 116, Width = Width - 28, Height = 66, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = f.BackColor, ForeColor = Color.FromArgb(146, 64, 14), Text = string.Join("\r\n", Notes), Anchor = B | AnchorStyles.Left | R, TabStop = false });
            var x = Width - 14;
            var ca = Ui.Btn(f, Buttons.Count > 0 ? "取消" : "关闭", x -= 80, Height - 40, 80); ca.DialogResult = DialogResult.Cancel; ca.Anchor = B | R; f.CancelButton = ca;
            for (int i = Buttons.Count - 1; i >= 0; i--)
            {
                int k = i; var (t, need) = Buttons[i]; var w = Math.Max(90, TextRenderer.MeasureText(t, f.Font).Width + 24);
                var b = Ui.Btn(f, t, x -= w + 8, Height - 40, w); b.Anchor = B | R; b.Enabled = !need || Rows.Count > 0;
                b.Click += (_, __) =>
                {
                    if (need && Checks && !Rows.Any(r => r.On)) { MessageBox.Show(f, "先勾选要处理的行。", Title); return; }
                    Clicked = k; f.DialogResult = DialogResult.OK; f.Close();
                };
            }
            return f;
        }
    }

    static class SaveXlsx
    {
        /// <summary>问存到哪里并写 Excel，存完在文件夹里选中它。返回一句话；取消返回 null。</summary>
        public static string Ask(string name, string dir, params XlsxLite.OutSheet[] sheets)
        {
            using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = name + ".xlsx", InitialDirectory = dir ?? "" })
            {
                if (d.ShowDialog() != DialogResult.OK) return null;
                XlsxLite.Write(d.FileName, sheets);
                try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + d.FileName + "\""); } catch { }
                return "已存到 " + d.FileName;
            }
        }

        public static XlsxLite.OutSheet Sheet(string name, IEnumerable<string> head, IEnumerable<IEnumerable<object>> rows) =>
            new XlsxLite.OutSheet { Name = name, Rows = new[] { head.Cast<object>().ToList() }.Concat(rows.Select(r => r.ToList())).ToList() };
    }

    /// <summary>窗口里的一块「选一批图纸」：加文件、加文件夹、移除。</summary>
    sealed class FileBox
    {
        readonly ListBox _lb;
        public List<string> Files => _lb.Items.Cast<string>().ToList();
        public event Action Changed;

        public FileBox(Control p, int x, int y, int w, int h, IEnumerable<string> init = null, string filter = "CAD 图纸|*.dwg")
        {
            _lb = new ListBox { Left = x, Top = y, Width = w - 104, Height = h, SelectionMode = SelectionMode.MultiExtended, HorizontalScrollbar = true, IntegralHeight = false, AllowDrop = true };
            p.Controls.Add(_lb);
            var a = Ui.Btn(p, "加文件…", x + w - 96, y, 96); var d = Ui.Btn(p, "加文件夹…", x + w - 96, y + 32, 96); var r = Ui.Btn(p, "移除选中", x + w - 96, y + 64, 96);
            a.Click += (_, __) => { using (var o = new OpenFileDialog { Filter = filter, Multiselect = true }) if (o.ShowDialog(p) == DialogResult.OK) Add(o.FileNames); };
            d.Click += (_, __) =>
            {
                using (var o = new FolderBrowserDialog { Description = "选文件夹，里面的图纸（包括子文件夹）都会加进来" })
                    if (o.ShowDialog(p) == DialogResult.OK) AddFolder(o.SelectedPath);
            };
            r.Click += (_, __) => { foreach (var i in _lb.SelectedItems.Cast<object>().ToList()) _lb.Items.Remove(i); Changed?.Invoke(); };
            _lb.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            _lb.DragDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] s) foreach (var q in s) if (Directory.Exists(q)) AddFolder(q); else if (q.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)) Add(new[] { q }); };
            if (init != null) Add(init.Where(File.Exists));
        }

        void AddFolder(string dir)
        {
            // 跳过我们自己的备份和输出文件夹，免得把结果又当成原图处理一遍
            try { Add(Walk(dir)); } catch (Exception ex) { MessageBox.Show("读不了这个文件夹：" + ex.Message, "天河落"); }
        }
        static IEnumerable<string> Walk(string dir)
        {
            foreach (var f in Directory.GetFiles(dir, "*.dwg").OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase)) yield return f;
            foreach (var s in Directory.GetDirectories(dir).Where(s => !Path.GetFileName(s).StartsWith("THL-", StringComparison.Ordinal)).OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase))
            {
                List<string> l; try { l = Walk(s).ToList(); } catch (UnauthorizedAccessException) { continue; }
                foreach (var f in l) yield return f;
            }
        }
        void Add(IEnumerable<string> fs) { foreach (var f in fs) if (!_lb.Items.Cast<string>().Contains(f, StringComparer.OrdinalIgnoreCase)) _lb.Items.Add(f); Changed?.Invoke(); }
    }
}
