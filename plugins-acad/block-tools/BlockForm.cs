// 天河落 · 图块批量处理：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Blocks
{
    sealed class BlockRow { public string Name = ""; public int Count; public string Keys = ""; public bool On = true; }

    sealed class BlockForm
    {
        public enum Do { Close, Pick, All, Export, Import, CountDraw, CountExcel, Replace, Rename, Base }
        public Do Action;
        public List<BlockRow> Blocks = new List<BlockRow>(); public List<string> AllNames = new List<string>(), Tags = new List<string>();
        public bool Selected;
        public bool Nested, ByLayer, ByState; public string ByKey = ""; public double TextHeight = 3.5;
        public string To = ""; public bool KeepScale = true;
        public string Find = "", With = "", Prefix = "", Suffix = ""; public bool KeepLook = true;
        public List<string> Picked => Blocks.Where(b => b.On).Select(b => b.Name).ToList();

        const string T = "天河落 · 图块批量处理", None = "（不分）";

        public Form Create()
        {
            var f = Ui.NewForm(T, 800, 560);
            var total = Blocks.Sum(b => b.Count);
            Ui.Label(f, Selected ? $"只看选中的对象：{Blocks.Count} 种图块，{total} 个。" : $"整张图：{Blocks.Count} 种图块，{total} 个。", 14, 16);
            var lv = new ListView { Left = 14, Top = 44, Width = 372, Height = 466, View = View.Details, FullRowSelect = true, GridLines = true, CheckBoxes = true, HideSelection = false, ShowItemToolTips = true };
            foreach (var (t, w) in new[] { ("图块名", 180), ("数量", 50), ("属性", 118) }) lv.Columns.Add(t, w);
            foreach (var b in Blocks) lv.Items.Add(new ListViewItem(new[] { b.Name, b.Count.ToString(), b.Keys }) { Checked = b.On, Tag = b, ToolTipText = b.Keys });
            f.Controls.Add(lv);
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            void End(Do a) { Action = a; f.DialogResult = DialogResult.OK; f.Close(); }
            void Read() { foreach (ListViewItem i in lv.Items) ((BlockRow)i.Tag).On = i.Checked; }
            Button Go(Control p, string t, int x, int y, int w, Do a, Func<bool> ok = null, bool need = true)
            {
                var b = Ui.Btn(p, t, x, y, w);
                b.Click += (_, __) => { Read(); if (need && !Blocks.Any(q => q.On)) { Bad("先在左边勾选图块。"); return; } if (ok == null || ok()) End(a); };
                return b;
            }
            TextBox Box(Control p, string v, int x, int y, int w) { var b = new TextBox { Left = x, Top = y - 3, Width = w, Text = v }; p.Controls.Add(b); return b; }
            ComboBox Combo(Control p, int x, int y, int w, IEnumerable<string> items, string sel) { var c = new ComboBox { Left = x, Top = y - 4, Width = w, DropDownStyle = ComboBoxStyle.DropDownList }; foreach (var i in items) c.Items.Add(i); if (c.Items.Count > 0) c.SelectedIndex = Math.Max(0, c.Items.IndexOf(sel)); p.Controls.Add(c); return c; }
            Go(f, Selected ? "改回整张图" : "只看选中的…", 276, 10, 110, Selected ? Do.All : Do.Pick, null, false);
            var a1 = Ui.Btn(f, "全选", 14, 518, 60); a1.Click += (_, __) => { foreach (ListViewItem i in lv.Items) i.Checked = true; }; var a2 = Ui.Btn(f, "全不选", 80, 518, 66); a2.Click += (_, __) => { foreach (ListViewItem i in lv.Items) i.Checked = false; };
            Ui.Label(f, "右边的操作只管勾选的图块", 156, 524, 0, SystemColors.GrayText);

            GroupBox G(string t, int y, int h) { var g = new GroupBox { Text = t, Left = 400, Top = y, Width = 386, Height = h }; f.Controls.Add(g); return g; }
            var g1 = G("属性和 Excel 互导", 6, 86);
            Go(g1, "导出 Excel…", 12, 24, 110, Do.Export); Go(g1, "用 Excel 更新图上…", 130, 24, 150, Do.Import, null, false);
            Ui.Label(g1, "导出后在 Excel 里改属性列，再更新回来，先看差别。", 12, 60, 0, SystemColors.GrayText);

            var g2 = G("统计数量", 98, 148);
            var n1 = Ui.Check(g2, "把图块里套着的也算上", 12, 24, Nested); var n2 = Ui.Check(g2, "按图层分开", 190, 24, ByLayer); var n3 = Ui.Check(g2, "按动态图块的样式分开", 12, 52, ByState);
            Ui.Label(g2, "按属性分开", 12, 84); var n4 = Combo(g2, 84, 84, 130, new[] { None }.Concat(Tags), ByKey); Ui.Label(g2, "表格字高", 232, 84); var n5 = Ui.Num(g2, TextHeight, 294, 84, 70);
            bool Cnt() { Nested = n1.Checked; ByLayer = n2.Checked; ByState = n3.Checked; ByKey = n4.SelectedIndex > 0 ? n4.Text : ""; TextHeight = Ui.Val(n5, 0); return TextHeight > 0 || Bad("字高要大于 0。"); }
            Go(g2, "画成表格放图上…", 12, 110, 130, Do.CountDraw, Cnt); Go(g2, "导出 Excel…", 150, 110, 100, Do.CountExcel, Cnt);

            var g3 = G("换成另一种图块", 252, 88);
            Ui.Label(g3, "换成", 12, 28); var r1 = Combo(g3, 48, 28, 210, AllNames, To); var r2 = Ui.Check(g3, "保留比例", 272, 26, KeepScale);
            Go(g3, "替换…", 12, 52, 90, Do.Replace, () => { To = r1.Text; KeepScale = r2.Checked; return To.Length > 0 && Picked.Any(p => p != To) || Bad("勾选的图块和要换成的是同一种。"); });
            Ui.Label(g3, "位置、角度、图层不变，同名的属性照搬。", 112, 58, 0, SystemColors.GrayText);

            var g4 = G("改名和改基点", 346, 164);
            Ui.Label(g4, "名字里的", 12, 28); var m1 = Box(g4, Find, 72, 28, 110); Ui.Label(g4, "换成", 192, 28); var m2 = Box(g4, With, 228, 28, 110);
            Ui.Label(g4, "前面加", 12, 58); var m3 = Box(g4, Prefix, 72, 58, 110); Ui.Label(g4, "后面加", 188, 58); var m4 = Box(g4, Suffix, 228, 58, 110);
            Go(g4, "改名…", 12, 82, 90, Do.Rename, () => { Find = m1.Text; With = m2.Text; Prefix = m3.Text; Suffix = m4.Text; return (Find + Prefix + Suffix).Length > 0 || Bad("先填怎么改名。"); });
            var m5 = Ui.Check(g4, "图上看起来不动，只挪基点", 112, 128, KeepLook);
            Go(g4, "改基点…", 12, 124, 90, Do.Base, () => { KeepLook = m5.Checked; return true; }, false);
            var cl = Ui.Btn(f, "关闭", 696, 518, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            return f;
        }
    }
}
