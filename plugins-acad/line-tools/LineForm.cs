// 天河落 · 线条批量处理：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Drawing;
using System.Windows.Forms;

namespace Thl.Acad.Lines
{
    sealed class LineForm
    {
        public enum Do { Close, Join, Clean, ToPoly, Cross, Middle, Double, Flat }
        public Do Action; public double Gap = 1, Tol = 0.1, Break = 200, Width = 200; public int Who; public bool Arc, SameLayer = true, KeepMid = true, Cap, All;
        const string T = "天河落 · 线条批量处理";

        public Form Create()
        {
            var f = Ui.NewForm(T, 600, 478); var gray = SystemColors.GrayText;
            GroupBox G(string t, int y, int h) { var g = new GroupBox { Text = t, Left = 12, Top = y, Width = 576, Height = h }; f.Controls.Add(g); return g; }
            void Go(Control p, string t, int x, int y, Do a, Func<string> ok) { var b = Ui.Btn(p, t, x, y, 110); b.Font = new Font(b.Font, FontStyle.Bold); b.Click += (_, __) => { var e = ok(); if (e != null) { MessageBox.Show(f, e, T); return; } Action = a; f.DialogResult = DialogResult.OK; f.Close(); }; }
            RadioButton R(Control p, string t, int x, int y, bool on) { var r = new RadioButton { Text = t, Left = x, Top = y, AutoSize = true, Checked = on }; p.Controls.Add(r); return r; }

            var g1 = G("连接和整理", 8, 148);
            Ui.Label(g1, "端点相距", 14, 28); var gap = Ui.Num(g1, Gap, 74, 28, 60); Ui.Label(g1, "以内就连上", 142, 28); var same = Ui.Check(g1, "只连同一图层的", 230, 26, SameLayer);
            Go(g1, "连成多段线…", 452, 21, Do.Join, () => { Gap = Ui.Val(gap, -1); SameLayer = same.Checked; return Gap < 0 ? "端点距离不能是负数。" : null; });
            Ui.Label(g1, "偏离不到", 14, 64); var tol = Ui.Num(g1, Tol, 74, 64, 60); Ui.Label(g1, "的顶点算多余", 142, 64); string To() { Tol = Ui.Val(tol, 0); return Tol <= 0 ? "偏离距离要大于 0。" : null; }
            Go(g1, "删多余顶点…", 334, 57, Do.Clean, To); Go(g1, "转成多段线…", 452, 57, Do.ToPoly, To);
            Ui.Label(g1, "转成多段线：样条曲线、椭圆、三维多段线、直线、圆弧都可以，和原来最多差上面这个距离。", 14, 92, 0, gray); Ui.Label(g1, "三条以上的线碰在一个点时不会乱连，停在那里。", 14, 114, 0, gray);

            var g2 = G("交叉的地方", 164, 118);
            var a0 = R(g2, "断开", 14, 24, !Arc); var pan = new Panel { Left = 74, Top = 20, Width = 100, Height = 28 }; g2.Controls.Add(pan); a0.Parent = pan; a0.Left = 0; a0.Top = 4; var a1 = R(pan, "跳弧", 66, 4, Arc); a1.BringToFront(); pan.Left = 12; pan.Width = 130;
            Ui.Label(g2, "宽度", 150, 28); var br = Ui.Num(g2, Break, 184, 28, 60); Ui.Label(g2, "图形单位", 252, 28);
            Ui.Label(g2, "动哪条", 14, 60); var w = new[] { R(g2, "更竖的那条", 64, 56, Who == 0), R(g2, "更横的那条", 164, 56, Who == 1), R(g2, "我分两次选：先选要动的，再选不动的", 264, 56, Who == 2) };
            Go(g2, "处理交叉…", 452, 21, Do.Cross, () => { Break = Ui.Val(br, 0); Arc = a1.Checked; Who = Array.FindIndex(w, x => x.Checked); return Break <= 0 ? "宽度要大于 0。" : null; }); Ui.Label(g2, "只动线，不动图块。离线头太近的交点不动，结果里会写几处。", 14, 88, 0, gray);

            var g3 = G("中线和双线", 290, 92);
            Ui.Label(g3, "点两条线，在正中间画一条。", 14, 28); Go(g3, "画中线…", 452, 21, Do.Middle, () => null);
            Ui.Label(g3, "总宽", 14, 62); var wd = Ui.Num(g3, Width, 48, 62, 60); var km = Ui.Check(g3, "留着中心线", 126, 60, KeepMid); var cp = Ui.Check(g3, "两头封口", 226, 60, Cap);
            Go(g3, "画双线…", 452, 55, Do.Double, () => { Width = Ui.Val(wd, 0); KeepMid = km.Checked; Cap = cp.Checked; return Width <= 0 ? "总宽要大于 0。" : null; });

            var g4 = G("压平", 390, 48); Ui.Label(g4, "高度不是 0 的对象放回 0，量距离、连线、填充就正常了。", 14, 20); var all = Ui.Check(g4, "整张图", 372, 18, All); Go(g4, "压平…", 452, 13, Do.Flat, () => { All = all.Checked; return null; });
            var cl = Ui.Btn(f, "关闭", 498, 444, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl; Ui.Label(f, "每次处理都可以按 Ctrl+Z 撤销。", 14, 450, 0, gray);
            return f;
        }
    }
}
