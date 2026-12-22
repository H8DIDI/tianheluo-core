// 天河落 · 图纸批量处理：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Batch
{
    sealed class BatchForm
    {
        public enum Do { Close, Report, Run, Merge }
        public static readonly string[] Versions = { "保持原来的版本", "2018 版", "2013 版", "2010 版", "2007 版", "2004 版", "2000 版", "DXF（2018 版）", "DXF（2010 版）", "DXF（2000 版）" };
        public Do Action; public List<string> Files = new List<string>(); public bool InPlace;
        public int Version; public bool Purge = true, Bind, BindInsert = true; public bool FixPath; public PathOptions Path = new PathOptions();
        const string T = "天河落 · 图纸批量处理";

        public Form Create()
        {
            var f = Ui.NewForm(T, 700, 560);
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            Ui.Label(f, "要处理的图纸（文件和文件夹都可以拖进来）", 14, 12); var fb = new FileBox(f, 14, 34, 672, 130, Files); var cnt = Ui.Label(f, "", 400, 12, 0, SystemColors.GrayText);
            void C() => cnt.Text = $"共 {fb.Files.Count} 张"; fb.Changed += C; C();
            var g = new GroupBox { Text = "做哪些处理", Left = 14, Top = 176, Width = 672, Height = 232 }; f.Controls.Add(g);
            Ui.Label(g, "存成", 14, 30); var v = new ComboBox { Left = 52, Top = 26, Width = 180, DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var s in Versions) v.Items.Add(s); v.SelectedIndex = Math.Max(0, Math.Min(Version, Versions.Length - 1)); g.Controls.Add(v);
            var pu = Ui.Check(g, "清理没用到的图块、图层、线型、样式", 260, 28, Purge);
            var bi = Ui.Check(g, "绑定外部参照", 14, 62, Bind); var b1 = new RadioButton { Text = "图层名合并（插入）", Left = 134, Top = 61, AutoSize = true, Checked = BindInsert }; var b2 = new RadioButton { Text = "图层名前面带文件名（绑定）", Left = 290, Top = 61, AutoSize = true, Checked = !BindInsert }; g.Controls.Add(b1); g.Controls.Add(b2);
            var fp = Ui.Check(g, "修外部参照、图片、PDF 底图的路径", 14, 98, FixPath);
            var l1 = Ui.Label(g, "路径里的", 34, 130); var t1 = new TextBox { Left = 92, Top = 126, Width = 220, Text = Path.From }; var l2 = Ui.Label(g, "换成", 322, 130); var t2 = new TextBox { Left = 356, Top = 126, Width = 220, Text = Path.To };
            var l3 = Ui.Label(g, "找不到的到这里找", 34, 162); var t3 = new TextBox { Left = 142, Top = 158, Width = 340, Text = Path.SearchDir }; var bt = Ui.Btn(g, "选文件夹…", 490, 156, 90);
            foreach (var t in new[] { t1, t2, t3 }) g.Controls.Add(t);
            var rl = Ui.Check(g, "改成相对路径（整个文件夹拷走也不会断）", 34, 192, Path.Relative);
            bt.Click += (_, __) => { using (var d = new FolderBrowserDialog { Description = "参照文件放在哪个文件夹（会找子文件夹）" }) if (d.ShowDialog(f) == DialogResult.OK) t3.Text = d.SelectedPath; };
            void S() { foreach (var c in new Control[] { l1, t1, l2, t2, l3, t3, bt, rl }) c.Enabled = fp.Checked; b1.Enabled = b2.Enabled = bi.Checked; } fp.CheckedChanged += (_, __) => S(); bi.CheckedChanged += (_, __) => S(); S();
            var ip = Ui.Check(f, "直接改原图（先把原图备份好）。不勾：处理好的图另存到新文件夹，原图不动。", 14, 418, InPlace);
            void Dxf() { ip.Enabled = v.SelectedIndex < 7; } v.SelectedIndexChanged += (_, __) => Dxf(); Dxf();
            bool Read()
            {
                Files = fb.Files; InPlace = ip.Checked && ip.Enabled; Version = v.SelectedIndex; Purge = pu.Checked; Bind = bi.Checked; BindInsert = b1.Checked; FixPath = fp.Checked;
                Path = new PathOptions { Relative = rl.Checked, From = t1.Text.Trim(), To = t2.Text.Trim(), SearchDir = t3.Text.Trim() };
                return Files.Count > 0 || Bad("先加要处理的图纸。");
            }
            Button Go(string t, int x, int y, int w, Do a, Func<bool> ok) { var b = Ui.Btn(f, t, x, y, w); b.Click += (_, __) => { if (!Read() || !ok()) return; Action = a; f.DialogResult = DialogResult.OK; f.Close(); }; return b; }
            var go = Go("开始处理…", 14, 450, 130, Do.Run, () =>
            {
                if (FixPath && !Path.Any) return Bad("修路径要填怎么修：换一段路径、到文件夹里找，或者改成相对路径。");
                if (FixPath && Path.SearchDir.Length > 0 && !Directory.Exists(Path.SearchDir)) return Bad("找参照的文件夹不存在。");
                return Version > 0 || Purge || Bind || FixPath || Bad("还没有选要做什么处理。");
            }); go.Font = new Font(go.Font, FontStyle.Bold);
            Ui.Label(f, "先说明要做什么，确认才动手；修路径会先列出每一条。", 156, 456, 0, SystemColors.GrayText);
            Go("只检查，出报告…", 14, 486, 130, Do.Report, () => true); Ui.Label(f, "列出版本、大小、断掉的参照和图片、缺的字体，不改图。", 156, 492, 0, SystemColors.GrayText);
            Go("合并到当前图…", 14, 522, 130, Do.Merge, () => true); Ui.Label(f, "每张图的模型空间做成一个图块，从左到右排开。", 156, 528, 0, SystemColors.GrayText);
            var cl = Ui.Btn(f, "关闭", 596, 522, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            return f;
        }
    }
}
