// 天河落 · 图框批量打印：水印和签名的窗口、选一批文件的窗口。不引用 AutoCAD 类型。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Frames
{
    static class StampForm
    {
        public static Form Create(StampSet s)
        {
            const string T = "水印和签名图片"; var f = Ui.NewForm(T, 640, 396); var gray = SystemColors.GrayText;
            var on = Ui.Check(f, "打印时加上（只印在纸上和 PDF 里，打完从图里删掉）", 14, 12, s.On || !s.Any && s.Items.Count == 0 && s.Water.Length == 0);
            Ui.Label(f, "水印文字", 14, 48); var wt = new TextBox { Left = 78, Top = 45, Width = 300, Text = s.Water }; f.Controls.Add(wt); Ui.Label(f, "比如：仅供审查。空着就不加。", 390, 48, 0, gray);
            Ui.Label(f, "图片放在图签里这几个字的右边。「图签里的字」空着，就从图框右下角往左、往上量。", 14, 82, 0, gray);
            var g = new DataGridView { Left = 14, Top = 106, Width = 612, Height = 180, AllowUserToAddRows = false, RowHeadersVisible = false, AllowUserToResizeRows = false, BackgroundColor = SystemColors.Window, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
            foreach (var (t, w, ro) in new[] { ("图签里的字", 80, false), ("图片", 250, true), ("宽 毫米", 56, false), ("往右 毫米", 64, false), ("往上 毫米", 64, false) }) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = t, FillWeight = w, ReadOnly = ro, SortMode = DataGridViewColumnSortMode.NotSortable });
            f.Controls.Add(g); void Add(StampItem i) { var r = g.Rows[g.Rows.Add(i.Label, i.File, Args.F(i.W), Args.F(i.Dx), Args.F(i.Dy))]; if (!File.Exists(i.File)) r.DefaultCellStyle.ForeColor = Color.FromArgb(185, 28, 28); }
            foreach (var i in s.Items) Add(i);
            string Pick() { using (var d = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff" }) return d.ShowDialog(f) == DialogResult.OK ? d.FileName : null; }
            var a = Ui.Btn(f, "加图片…", 14, 294, 90); a.Click += (_, __) => { var p = Pick(); if (p != null) Add(new StampItem { File = p, Label = new[] { "设计", "校对", "审核", "审定", "制图" }.FirstOrDefault(n => Path.GetFileName(p).Contains(n)) ?? (g.Rows.Count == 0 ? "设计" : "") }); };
            var c = Ui.Btn(f, "换图片…", 110, 294, 90); c.Click += (_, __) => { if (g.CurrentRow == null) return; var p = Pick(); if (p != null) { g.CurrentRow.Cells[1].Value = p; g.CurrentRow.DefaultCellStyle.ForeColor = SystemColors.ControlText; } };
            var x = Ui.Btn(f, "删掉这行", 206, 294, 90); x.Click += (_, __) => { if (g.CurrentRow != null) g.Rows.Remove(g.CurrentRow); };
            Ui.Label(f, "透明底的 PNG 效果最好。这只是图片，不是电子签章，没有法律效力；请只用本人同意使用的签名。", 14, 332, 612, Color.FromArgb(146, 64, 14)).Height = 20;
            var ok = Ui.Btn(f, "确定", 440, 358, 90); f.AcceptButton = ok; var ca = Ui.Btn(f, "取消", 536, 358, 90); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca;
            ok.Click += (_, __) =>
            {
                g.EndEdit(); var l = new List<StampItem>(); foreach (DataGridViewRow r in g.Rows)
                {
                    string V(int i) => Convert.ToString(r.Cells[i].Value) ?? ""; double N(int i) => double.TryParse(V(i), System.Globalization.NumberStyles.Float, Args.IC, out var v) ? v : double.NaN; var it = new StampItem { Label = V(0).Trim(), File = V(1), W = N(2), Dx = N(3), Dy = N(4) };
                    if (!(it.W > 0) || double.IsNaN(it.Dx) || double.IsNaN(it.Dy)) { MessageBox.Show(f, $"第 {r.Index + 1} 行的毫米数不对。", T); return; } if (!File.Exists(it.File)) { MessageBox.Show(f, $"第 {r.Index + 1} 行的图片找不到了：\n{it.File}", T); return; } l.Add(it);
                }
                s.On = on.Checked; s.Water = wt.Text.Trim(); s.Items = l; f.DialogResult = DialogResult.OK; f.Close();
            };
            return f;
        }

        public static Form Files(IEnumerable<string> init, out Func<List<string>> files)
        {
            var f = Ui.NewForm("一次打多个文件", 620, 330); Ui.Label(f, "加文件或文件夹，也可以直接拖进来。先认图框，核对后再打，每个文件出一个 PDF，或每张图一个。", 14, 12, 592).Height = 22;
            var b = new FileBox(f, 14, 40, 592, 236, init); files = () => b.Files; var ok = Ui.Btn(f, "认图框…", 410, 290, 96); ok.Font = new Font(ok.Font, FontStyle.Bold); ok.Click += (_, __) => { if (b.Files.Count == 0) { MessageBox.Show(f, "先加图纸。", "天河落 · 图框批量打印"); return; } f.DialogResult = DialogResult.OK; f.Close(); };
            var ca = Ui.Btn(f, "取消", 512, 290, 94); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca; Ui.Label(f, "打印时会一个个打开再关掉，不保存、不改原图。", 14, 296, 0, SystemColors.GrayText); return f;
        }
    }
}
