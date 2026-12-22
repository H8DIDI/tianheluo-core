// 天河落 · Excel 表格互通：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Tables
{
    public class Link { public string File = "", Sheet = "", Range = "", Time = ""; public string Text => Path.GetFileName(File) + " · " + Sheet + (Range.Length > 0 ? " · " + Range : ""); }

    sealed class MainForm
    {
        public enum Do { Close, Insert, FromExcel, ToExcel, Export, Attach, Detach }
        public List<LinkedTable> Tables = new List<LinkedTable>();
        public Action<LinkedTable> Zoom;
        public Func<LinkedTable, string> Status;
        public Do Action;
        public List<LinkedTable> Picked = new List<LinkedTable>();

        public Form Create()
        {
            var f = Ui.NewForm("天河落 · Excel 表格互通", 800, 430);
            Ui.Label(f, "图里已经接上 Excel 的表格（双击在图上看位置）：", 14, 12);
            var lv = new ListView { Left = 14, Top = 36, Width = 772, Height = 220, View = View.Details, FullRowSelect = true, GridLines = true, HideSelection = false, CheckBoxes = true };
            foreach (var (t, w) in new[] { ("位置", 80), ("来自", 330), ("行×列", 70), ("上次同步", 120), ("Excel 文件", 150) }) lv.Columns.Add(t, w);
            foreach (var x in Tables) lv.Items.Add(new ListViewItem(new[] { x.Space.Length == 0 ? "模型" : x.Space, x.Link.Text, x.Rows + "×" + x.Cols, x.Link.Time, Status?.Invoke(x) ?? "" }) { Tag = x, Checked = true });
            lv.DoubleClick += (_, __) => { if (lv.SelectedItems.Count > 0) Zoom?.Invoke((LinkedTable)lv.SelectedItems[0].Tag); };
            f.Controls.Add(lv);
            if (Tables.Count == 0) { var e = Ui.Label(f, "还没有。点「从 Excel 插入表格」，或者给图上现有的表格接上 Excel。", 200, 140, 0, SystemColors.GrayText); e.BackColor = lv.BackColor; e.BringToFront(); }
            void End(Do a, bool need)
            {
                Picked = lv.CheckedItems.Cast<ListViewItem>().Select(i => (LinkedTable)i.Tag).ToList();
                if (need && Picked.Count == 0) { MessageBox.Show(f, "先勾选表格。", "天河落 · Excel 表格互通"); return; }
                Action = a; f.DialogResult = DialogResult.OK; f.Close();
            }
            Button B(string t, int x, int y, int w, Do a, bool need) { var b = Ui.Btn(f, t, x, y, w); b.Click += (_, __) => End(a, need); b.Enabled = !need || Tables.Count > 0; return b; }
            var up = B("用 Excel 更新图上的表…", 14, 266, 190, Do.FromExcel, true); up.Font = new Font(up.Font, FontStyle.Bold);
            B("把图上的改动写回 Excel…", 212, 266, 190, Do.ToExcel, true); B("不再关联", 410, 266, 90, Do.Detach, true);
            Ui.Label(f, "更新前都会先列出每个格子的「原来 → 改成」，确认才改。", 14, 302, 772, SystemColors.GrayText).Height = 20;
            var line = new Label { Left = 14, Top = 328, Width = 772, Height = 2, BorderStyle = BorderStyle.Fixed3D }; f.Controls.Add(line);
            B("从 Excel 插入表格…", 14, 342, 160, Do.Insert, false); B("给图上现有的表格接上 Excel…", 182, 342, 220, Do.Attach, false); B("把图上的表导出成 Excel…", 410, 342, 190, Do.Export, false);
            Ui.Label(f, "导出支持 CAD 表格，也支持用线和文字画出来的表（框选整张表）。", 14, 380, 600, SystemColors.GrayText).Height = 20;
            var cl = Ui.Btn(f, "关闭", 696, 390, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            return f;
        }
    }

    /// <summary>选 Excel 文件、工作表、范围。</summary>
    sealed class SourceForm
    {
        public Link Link = new Link(); public double TextHeight = 3.5; public bool Inserting = true;
        public XBook Book;

        public Form Create()
        {
            var f = Ui.NewForm(Inserting ? "从 Excel 插入表格" : "接上 Excel", 640, 470);
            Ui.Label(f, "文件", 14, 18); var tf = new TextBox { Left = 74, Top = 14, Width = 460, ReadOnly = true, Text = Link.File }; f.Controls.Add(tf);
            Ui.Label(f, "工作表", 14, 52); var cs = new ComboBox { Left = 74, Top = 48, Width = 220, DropDownStyle = ComboBoxStyle.DropDownList }; f.Controls.Add(cs);
            Ui.Label(f, "范围", 310, 52); var tr = new TextBox { Left = 350, Top = 48, Width = 120, Text = Link.Range }; f.Controls.Add(tr);
            Ui.Label(f, "空着 = 有内容的全部", 478, 52, 0, SystemColors.GrayText);
            var g = new DataGridView { Left = 14, Top = 82, Width = 612, Height = 296, ReadOnly = true, AllowUserToAddRows = false, RowHeadersWidth = 56, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing, BackgroundColor = SystemColors.Window, AllowUserToResizeRows = false };
            f.Controls.Add(g);
            var info = Ui.Label(f, "", 14, 384, 612, SystemColors.GrayText); info.Height = 20;
            TextBox th = null;
            if (Inserting) { Ui.Label(f, "字高（图形单位）", 14, 428); th = Ui.Num(f, TextHeight, 126, 428); }
            var ok = Ui.Btn(f, Inserting ? "插入，点位置" : "接上", 420, 424, 110); var ca = Ui.Btn(f, "取消", 536, 424, 90); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca; f.AcceptButton = ok;
            Grid cur = null; int[] rg = null;
            void Show()
            {
                g.Rows.Clear(); g.Columns.Clear(); cur = null; ok.Enabled = false;
                var sh = Book?.Sheet(Convert.ToString(cs.SelectedItem));
                if (sh == null) return;
                try { rg = XlsxLite.ParseRange(tr.Text); } catch (FormatException ex) { info.Text = ex.Message; return; }
                if (sh.Rows == 0) { info.Text = "这个工作表是空的。"; return; }
                cur = TableRules.FromSheet(sh, rg, out _);
                int r0 = rg?[0] ?? 0, c0 = rg?[1] ?? 0, nc = Math.Min(cur.Cols, 40), nr = Math.Min(cur.Rows, 60);
                for (int c = 0; c < nc; c++) g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = XlsxLite.ColName(c0 + c), Width = 80, SortMode = DataGridViewColumnSortMode.NotSortable });
                for (int r = 0; r < nr; r++) { var row = new object[nc]; for (int c = 0; c < nc; c++) row[c] = cur.T[r, c].Replace("\n", " "); g.Rows.Add(row); g.Rows[r].HeaderCell.Value = (r0 + r + 1).ToString(); }
                info.Text = $"共 {cur.Rows} 行 {cur.Cols} 列" + (cur.Merges.Count > 0 ? $"，{cur.Merges.Count} 处合并" : "") + (nr < cur.Rows || nc < cur.Cols ? "，这里只显示前面一部分。" : "。") + ((long)cur.Rows * cur.Cols > 20000 ? " 表很大，建议只选需要的范围。" : "");
                ok.Enabled = true;
            }
            void Load(string file, string sheet)
            {
                try { Book = XlsxLite.Read(file); }
                catch (Exception ex) { MessageBox.Show(f, "读不了这个文件：" + ex.Message, "天河落 · Excel 表格互通"); return; }
                tf.Text = file; cs.Items.Clear();
                foreach (var s in Book.Sheets) cs.Items.Add(s.Name);
                if (cs.Items.Count > 0) cs.SelectedIndex = Math.Max(0, cs.Items.IndexOf(sheet ?? ""));
                Show();
            }
            var bf = Ui.Btn(f, "选文件…", 542, 12, 84);
            bf.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "Excel 或 CSV|*.xlsx;*.xlsm;*.csv", FileName = tf.Text }) if (d.ShowDialog(f) == DialogResult.OK) Load(d.FileName, null); };
            cs.SelectedIndexChanged += (_, __) => Show(); tr.TextChanged += (_, __) => Show();
            ok.Click += (_, __) =>
            {
                if (cur == null) return;
                if ((long)cur.Rows * cur.Cols > 100000) { MessageBox.Show(f, "超过 10 万个格子，AutoCAD 会卡死。请写一个小一点的范围。", "天河落 · Excel 表格互通"); return; }
                Link = new Link { File = tf.Text, Sheet = Convert.ToString(cs.SelectedItem), Range = tr.Text.Trim().ToUpperInvariant().Replace('：', ':') };
                if (th != null) { TextHeight = Ui.Val(th, 0); if (TextHeight <= 0) { MessageBox.Show(f, "字高要大于 0。", "天河落 · Excel 表格互通"); return; } }
                f.DialogResult = DialogResult.OK; f.Close();
            };
            ok.Enabled = false;
            if (Link.File.Length > 0 && File.Exists(Link.File)) Load(Link.File, Link.Sheet);
            return f;
        }
    }

    /// <summary>列出每个格子的「原来 → 改成」，确认才执行。</summary>
    sealed class DiffForm
    {
        public string Title = "", Head = "", OkText = "确认更新";
        public List<(string where, string cell, string old, string now)> Rows = new List<(string, string, string, string)>();
        public List<string> Notes = new List<string>();

        public Form Create()
        {
            var f = Ui.NewForm(Title, 760, 500);
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MinimumSize = new Size(560, 400);
            var h = Ui.Label(f, Head, 14, 10, 732); h.Height = 40; h.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            var lv = new ListView { Left = 14, Top = 54, Width = 732, Height = 310, View = View.Details, FullRowSelect = true, GridLines = true, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
            foreach (var (t, w) in new[] { ("表格", 200), ("格子", 60), ("原来", 220), ("改成", 220) }) lv.Columns.Add(t, w);
            string S(string s) => s.Length == 0 ? "（空）" : s.Replace("\n", " ⏎ ");
            lv.Items.AddRange(Rows.Take(5000).Select(r => new ListViewItem(new[] { r.where, r.cell, S(r.old), S(r.now) })).ToArray());
            f.Controls.Add(lv);
            var n = new TextBox { Left = 14, Top = 372, Width = 732, Height = 80, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = f.BackColor, ForeColor = Color.FromArgb(146, 64, 14), Text = string.Join("\r\n", Notes.Concat(Rows.Count > 5000 ? new[] { $"还有 {Rows.Count - 5000} 处没显示。" } : new string[0])), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, TabStop = false };
            f.Controls.Add(n);
            var ok = Ui.Btn(f, OkText, 540, 460, 110); ok.DialogResult = DialogResult.OK; var ca = Ui.Btn(f, "取消", 656, 460, 90); ca.DialogResult = DialogResult.Cancel; f.CancelButton = ca;
            foreach (var b in new[] { ok, ca }) b.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            return f;
        }
    }
}
