// 天河落 · 长度面积统计：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Thl.Acad.Qty
{
    sealed class QtyForm
    {
        public enum Do { Close, SumSelect, SumAll, LabelSelect, LabelPick, Numbers }
        public Do Action; public int Tab;
        public SumOptions Sum = new SumOptions(); public string MarkRx = QtyRules.DefaultMark; public double MarkDist = 0;
        public double TextHeight = 3.5; public bool LabelArea = true, LabelLen, Live = true, Total = true; public string AreaPrefix = "S=", LenPrefix = "L=";
        public int Take;

        const string T = "天河落 · 长度面积统计";

        public Form Create()
        {
            var f = Ui.NewForm(T, 640, 450);
            ComboBox Combo(Control p, int x, int y, int w, IEnumerable<string> items, int sel) { var c = new ComboBox { Left = x, Top = y - 4, Width = w, DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var i in items) c.Items.Add(i); c.SelectedIndex = Math.Max(0, Math.Min(sel, c.Items.Count - 1)); p.Controls.Add(c); return c; }
            TextBox Box(Control p, string v, int x, int y, int w) { var b = new TextBox { Left = x, Top = y - 3, Width = w, Text = v }; p.Controls.Add(b); return b; }
            Ui.Label(f, "单位", 14, 18); var u = Combo(f, 50, 18, 210, new[] { "图上是毫米，结果用米", "图上是米，结果用米", "图上是毫米，结果用毫米" }, Sum.Unit == "mm" ? 2 : Sum.Factor == 1 ? 1 : 0);
            Ui.Label(f, "小数位", 280, 18); var dg = Combo(f, 328, 18, 50, new[] { "0", "1", "2", "3", "4" }, Sum.Decimals); Ui.Label(f, "字高", 400, 18); var th = Ui.Num(f, TextHeight, 436, 18);
            var tc = new TabControl { Left = 10, Top = 48, Width = 620, Height = 354 }; f.Controls.Add(tc);
            TabPage Page(string t) { var p = new TabPage(t) { UseVisualStyleBackColor = true }; tc.TabPages.Add(p); return p; }
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            void Go(Control p, string t, int x, int y, int w, Do a, Func<bool> ok)
            {
                var b = Ui.Btn(p, t, x, y, w);
                b.Click += (_, __) =>
                {
                    Sum.Factor = u.SelectedIndex == 0 ? 0.001 : 1; Sum.Unit = u.SelectedIndex == 2 ? "mm" : "m"; Sum.Decimals = dg.SelectedIndex; TextHeight = Ui.Val(th, 0);
                    if (TextHeight <= 0) { Bad("字高要大于 0。"); return; }
                    if (!ok()) return; Action = a; Tab = tc.SelectedIndex; f.DialogResult = DialogResult.OK; f.Close();
                };
            }

            var p1 = Page("汇总长度和面积");
            Ui.Label(p1, "怎么分开数", 16, 24); var g1 = Ui.Check(p1, "图层", 96, 22, Sum.ByLayer); var g2 = Ui.Check(p1, "类型（直线、填充……）", 160, 22, Sum.ByKind); var g3 = Ui.Check(p1, "颜色", 330, 22, Sum.ByColor); var g4 = Ui.Check(p1, "线型", 400, 22, Sum.ByLinetype);
            var g5 = Ui.Check(p1, "按线旁边写的规格分开（DN100、200×100 这种，管线图用）", 96, 52, Sum.ByMark);
            var lm = Ui.Label(p1, "规格的写法（正则）", 114, 86); var mk = Box(p1, MarkRx, 236, 86, 340); var ld = Ui.Label(p1, "离线多远以内算（图形单位，0 = 字高的 5 倍）", 114, 116); var md = Ui.Num(p1, MarkDist, 410, 116, 80);
            void M() { foreach (var c in new Control[] { lm, mk, ld, md }) c.Enabled = g5.Checked; } g5.CheckedChanged += (_, __) => M(); M();
            Ui.Label(p1, "算什么", 16, 154); var c1 = Ui.Check(p1, "长度", 96, 152, Sum.Lengths); var c2 = Ui.Check(p1, "面积（闭合线、填充、面域）", 160, 152, Sum.Areas);
            bool Ok()
            {
                Sum.ByLayer = g1.Checked; Sum.ByKind = g2.Checked; Sum.ByColor = g3.Checked; Sum.ByLinetype = g4.Checked; Sum.ByMark = g5.Checked; Sum.Lengths = c1.Checked; Sum.Areas = c2.Checked; MarkRx = mk.Text.Trim(); MarkDist = Math.Max(0, Ui.Val(md, 0));
                if (!Sum.Lengths && !Sum.Areas) return Bad("长度和面积至少勾一个。");
                if (Sum.ByMark) try { if (MarkRx.Length == 0) MarkRx = QtyRules.DefaultMark; new Regex(MarkRx); } catch (ArgumentException) { return Bad("规格的写法不是正确的正则表达式。"); }
                return true;
            }
            Go(p1, "选对象统计…", 16, 196, 130, Do.SumSelect, Ok); Go(p1, "统计整个模型空间…", 156, 196, 150, Do.SumAll, Ok);
            Ui.Label(p1, "先看汇总，再决定画成表格放图上，还是导出 Excel（带每个对象的明细）。\n图块和外部参照里面的线不算，重叠的线会重复算。", 16, 240, 580, SystemColors.GrayText).Height = 44;

            var p2 = Page("标注面积和长度");
            var a1 = Ui.Check(p2, "写面积", 16, 22, LabelArea); Ui.Label(p2, "前面写", 100, 24); var a2 = Box(p2, AreaPrefix, 148, 24, 70); var a3 = Ui.Check(p2, "写长度（闭合的是周长）", 250, 22, LabelLen); Ui.Label(p2, "前面写", 430, 24); var a4 = Box(p2, LenPrefix, 478, 24, 70);
            var a5 = Ui.Check(p2, "跟着图形自动更新（用字段，图形改了以后重生成就会变）", 16, 56, Live); var a6 = Ui.Check(p2, "标完再写一个合计", 16, 86, Total);
            bool L2() { LabelArea = a1.Checked; LabelLen = a3.Checked; Live = a5.Checked; Total = a6.Checked; AreaPrefix = a2.Text; LenPrefix = a4.Text; return LabelArea || LabelLen || Bad("面积和长度至少勾一个。"); }
            Go(p2, "选对象，逐个标…", 16, 126, 140, Do.LabelSelect, L2); Ui.Label(p2, "闭合线、填充、面域写在中间，开口的线写在中点。", 170, 132, 0, SystemColors.GrayText);
            Go(p2, "点区域里面…", 16, 166, 140, Do.LabelPick, () => { L2(); return true; }); Ui.Label(p2, "没有画闭合线也行，点一下自动找边界，只标面积。", 170, 172, 0, SystemColors.GrayText);
            Ui.Label(p2, "标注放在「THL-面积标注」图层。", 16, 216, 0, SystemColors.GrayText);

            var p3 = Page("图中数字求和");
            Ui.Label(p3, "每段文字取", 16, 26); var n1 = Combo(p3, 92, 26, 130, QtyRules.Takes, Take);
            Go(p3, "选文字…", 16, 66, 110, Do.Numbers, () => { Take = n1.SelectedIndex; return true; });
            Ui.Label(p3, "列出每段文字取到的数，可以取消勾选，再把合计写到图上。\n单行文字、多行文字和图块属性都可以选。", 16, 110, 560, SystemColors.GrayText).Height = 40;
            var cl = Ui.Btn(f, "关闭", 540, 412, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            tc.SelectedIndex = Math.Max(0, Math.Min(Tab, 2));
            return f;
        }
    }
}
