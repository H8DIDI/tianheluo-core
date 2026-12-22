// 天河落 · 图层标准化：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Layers
{
    sealed class LayerForm
    {
        public enum Do { Close, Check, Export, ByLayerSel, ByLayerAll, Split }
        public Do Action; public string Std = ""; public int Scope; public List<string> Files = new List<string>(); public bool InPlace;
        public bool Color = true, Ltype = true, Weight = true, Blocks = true;
        const string T = "天河落 · 图层标准化";

        public Form Create()
        {
            var f = Ui.NewForm(T, 680, 516);
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            Button Go(Control p, string t, int x, int y, int w, Do a, Func<bool> ok) { var b = Ui.Btn(p, t, x, y, w); b.Click += (_, __) => { if (!ok()) return; Action = a; f.DialogResult = DialogResult.OK; f.Close(); }; return b; }
            var g1 = new GroupBox { Text = "按标准表检查和改正", Left = 12, Top = 8, Width = 656, Height = 282 }; f.Controls.Add(g1);
            Ui.Label(g1, "标准表", 14, 30); var tb = new TextBox { Left = 62, Top = 27, Width = 480, Text = Std, ReadOnly = true }; g1.Controls.Add(tb); var bs = Ui.Btn(g1, "选文件…", 552, 24, 90);
            bs.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "Excel 或 CSV|*.xlsx;*.xlsm;*.csv" }) if (d.ShowDialog(f) == DialogResult.OK) tb.Text = d.FileName; };
            Ui.Label(g1, "还没有标准表？", 14, 62, 0, SystemColors.GrayText); Go(g1, "把当前图的图层导出成标准表…", 110, 56, 210, Do.Export, () => true); Ui.Label(g1, "改好颜色、线宽，再填上「原来的图层名」。", 330, 62, 0, SystemColors.GrayText);
            var r1 = new RadioButton { Text = "只看当前图", Left = 14, Top = 94, AutoSize = true, Checked = Scope == 0 }; var r2 = new RadioButton { Text = "一批图纸文件", Left = 120, Top = 94, AutoSize = true, Checked = Scope == 1 }; g1.Controls.Add(r1); g1.Controls.Add(r2);
            var fb = new FileBox(g1, 14, 120, 628, 94, Files); var ip = Ui.Check(g1, "直接改原图（先备份）。不勾：改好的图另存到新文件夹。", 14, 220, InPlace); var lst = g1.Controls.Cast<Control>().Where(c => c.Top >= 116 && c.Top < 216).ToList();
            void S() { foreach (var c in lst) c.Enabled = r2.Checked; ip.Enabled = r2.Checked; } r1.CheckedChanged += (_, __) => S(); S();
            var ck = Go(g1, "检查，先看结果…", 14, 246, 140, Do.Check, () => { Std = tb.Text; Scope = r2.Checked ? 1 : 0; Files = fb.Files; InPlace = ip.Checked; return !File.Exists(Std) ? Bad("先选标准表文件。") : Scope == 0 || Files.Count > 0 || Bad("先加图纸文件。"); });
            ck.Font = new Font(ck.Font, FontStyle.Bold); Ui.Label(g1, "列出每个图层要怎么改，勾选确认才动手。", 166, 252, 0, SystemColors.GrayText);

            var g2 = new GroupBox { Text = "对象改成随图层", Left = 12, Top = 298, Width = 656, Height = 92 }; f.Controls.Add(g2);
            var c1 = Ui.Check(g2, "颜色", 14, 26, Color); var c2 = Ui.Check(g2, "线型", 76, 26, Ltype); var c3 = Ui.Check(g2, "线宽", 138, 26, Weight); var c4 = Ui.Check(g2, "图块里面的也改", 214, 26, Blocks);
            bool B() { Color = c1.Checked; Ltype = c2.Checked; Weight = c3.Checked; Blocks = c4.Checked; return Color || Ltype || Weight || Bad("颜色、线型、线宽至少勾一个。"); }
            Go(g2, "选对象…", 14, 54, 100, Do.ByLayerSel, B); Go(g2, "整张图…", 122, 54, 100, Do.ByLayerAll, B); Ui.Label(g2, "先告诉你有多少个对象要改。随图块的不动。", 236, 60, 0, SystemColors.GrayText);

            var g3 = new GroupBox { Text = "按图层拆成单个文件", Left = 12, Top = 398, Width = 656, Height = 66 }; f.Controls.Add(g3);
            Go(g3, "选图层…", 14, 24, 100, Do.Split, () => true); Ui.Label(g3, "模型空间里每个图层的对象各存成一个 DWG，坐标不变，原图不动。", 126, 30, 0, SystemColors.GrayText);
            var cl = Ui.Btn(f, "关闭", 578, 476, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            return f;
        }
    }
}
