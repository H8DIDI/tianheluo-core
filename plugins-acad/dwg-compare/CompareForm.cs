// 天河落 · 图纸比对：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Compare
{
    sealed class CompareForm
    {
        public enum Do { Close, One, Folder, Clear }
        public Do Action; public string Current = "", Old = "", OldDir = "", NewDir = ""; public double Tol = 0.01; public bool Styles, Shift = true; public string Skip = "";
        const string T = "天河落 · 图纸比对";

        public Form Create()
        {
            var f = Ui.NewForm(T, 640, 420);
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            TextBox Box(Control p, string v, int x, int y, int w) { var b = new TextBox { Left = x, Top = y - 3, Width = w, Text = v }; p.Controls.Add(b); return b; }
            var g0 = new GroupBox { Text = "怎么比", Left = 12, Top = 8, Width = 616, Height = 96 }; f.Controls.Add(g0);
            Ui.Label(g0, "差多少以内算没变（图形单位）", 14, 28); var tol = Ui.Num(g0, Tol, 194, 28, 60); var st = Ui.Check(g0, "颜色、线型变了也算", 280, 26, Styles); var sh = Ui.Check(g0, "整张图挪了位置时自动对上", 430, 26, Shift);
            Ui.Label(g0, "不比的图层", 14, 60); var sk = Box(g0, Skip, 82, 60, 370); Ui.Label(g0, "多个用分号隔开", 460, 60, 0, SystemColors.GrayText);
            bool Common() { Tol = Ui.Val(tol, 0); Styles = st.Checked; Shift = sh.Checked; Skip = sk.Text; return Tol > 0 || Bad("误差要大于 0。"); }
            void Go(Control p, string t, int x, int y, int w, Do a, Func<bool> ok) { var b = Ui.Btn(p, t, x, y, w); b.Font = new Font(b.Font, a == Do.Clear ? FontStyle.Regular : FontStyle.Bold); b.Click += (_, __) => { if (!Common() || !ok()) return; Action = a; f.DialogResult = DialogResult.OK; f.Close(); }; }
            var g1 = new GroupBox { Text = "当前图和旧版比", Left = 12, Top = 112, Width = 616, Height = 122 }; f.Controls.Add(g1);
            Ui.Label(g1, "新版：当前图 " + Current, 14, 26); Ui.Label(g1, "旧版", 14, 56); var o1 = Box(g1, Old, 50, 56, 450); var b1 = Ui.Btn(g1, "选文件…", 510, 51, 90);
            b1.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "CAD 图纸|*.dwg", FileName = o1.Text }) if (d.ShowDialog(f) == DialogResult.OK) o1.Text = d.FileName; };
            Go(g1, "开始比…", 14, 84, 110, Do.One, () => { Old = o1.Text.Trim(); return File.Exists(Old) || Bad("先选旧版图纸。"); }); Go(g1, "清掉图上画的比对标记", 134, 84, 170, Do.Clear, () => true); Ui.Label(g1, "列出差别，可以画到图上、导出 Excel。", 316, 90, 0, SystemColors.GrayText);
            var g2 = new GroupBox { Text = "两个文件夹成对比", Left = 12, Top = 242, Width = 616, Height = 126 }; f.Controls.Add(g2);
            TextBox Dir(string t, string v, int y)
            {
                Ui.Label(g2, t, 14, y); var x = Box(g2, v, 74, y, 426); var b = Ui.Btn(g2, "选文件夹…", 510, y - 5, 90);
                b.Click += (_, __) => { using (var d = new FolderBrowserDialog { SelectedPath = x.Text }) if (d.ShowDialog(f) == DialogResult.OK) x.Text = d.SelectedPath; }; return x;
            }
            var d1 = Dir("旧版", OldDir, 28); var d2 = Dir("新版", NewDir, 60);
            Go(g2, "全部比一遍…", 14, 88, 110, Do.Folder, () => { OldDir = d1.Text.Trim(); NewDir = d2.Text.Trim(); return Directory.Exists(OldDir) && Directory.Exists(NewDir) || Bad("先选旧版和新版两个文件夹。"); }); Ui.Label(g2, "按文件名配对，名字末尾的版本号和日期不同也能配上。只出清单，不改图。", 134, 94, 0, SystemColors.GrayText);
            var cl = Ui.Btn(f, "关闭", 538, 380, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            return f;
        }
    }
}
