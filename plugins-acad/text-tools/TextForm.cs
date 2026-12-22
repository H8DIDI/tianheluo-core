// 天河落 · 文字批量处理：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Texts
{
    sealed class TextForm
    {
        public enum Do { Close, Replace, Edit, Merge, Split, Align, Style, Dims }
        public Do Action; public int Tab;
        // 查找替换
        public List<Rule> Rules = new List<Rule>(); public FindMode Mode; public bool MatchCase, Whole, InPlace; public int Scope, KindBits = 63; public List<string> Files = new List<string>();
        // 改内容
        public EditOptions Edit = new EditOptions();
        // 排版
        public int AlignMode; public double Spacing = 1.8; public bool Flow, KeepOld;
        public List<string> Styles = new List<string>(); public double Height; public string Style = ""; public double WidthFactor; public bool ClearFormat; public int Mask;

        const string T = "天河落 · 文字批量处理";
        static readonly string[] Scopes = { "整张图（所有布局）", "只在选中的对象里", "一批图纸文件" };
        static readonly string[] Modes = { "普通文字", "通配符（* 一段，? 一个字，# 一个数字）", "正则表达式" };
        static readonly (string, int)[] KindNames = { ("单行和多行文字", 1), ("图块属性", 2), ("尺寸文字", 4), ("表格", 8), ("引线", 16), ("图块里面的文字", 32) };
        const string Keep = "（不变）";

        public Form Create()
        {
            var f = Ui.NewForm(T, 740, 560);
            var tc = new TabControl { Left = 10, Top = 10, Width = 720, Height = 504 }; f.Controls.Add(tc);
            TabPage Page(string t) { var p = new TabPage(t) { UseVisualStyleBackColor = true }; tc.TabPages.Add(p); return p; }
            ComboBox Combo(Control p, int x, int y, int w, IEnumerable<string> items, int sel)
            {
                var c = new ComboBox { Left = x, Top = y - 4, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var i in items) c.Items.Add(i);
                if (c.Items.Count > 0) c.SelectedIndex = Math.Max(0, Math.Min(sel, c.Items.Count - 1));
                p.Controls.Add(c); return c;
            }
            TextBox Box(Control p, string v, int x, int y, int w) { var b = new TextBox { Left = x, Top = y - 3, Width = w, Text = v }; p.Controls.Add(b); return b; }
            bool Bad(string s) { MessageBox.Show(f, s, T); return false; }
            void Go(Control p, string t, int x, int y, int w, Func<bool> read, Do a, bool bold = false)
            {
                var b = Ui.Btn(p, t, x, y, w); if (bold) b.Font = new Font(b.Font, FontStyle.Bold);
                b.Click += (_, __) => { if (!read()) return; Action = a; Tab = tc.SelectedIndex; f.DialogResult = DialogResult.OK; f.Close(); };
            }

            // ① 查找替换
            var p1 = Page("查找替换");
            var g = new DataGridView { Left = 14, Top = 14, Width = 560, Height = 170, RowHeadersWidth = 28, BackgroundColor = SystemColors.Window, AllowUserToResizeRows = false, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing };
            g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "查找", Width = 250, SortMode = DataGridViewColumnSortMode.NotSortable }); g.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "换成（空着 = 删掉）", Width = 250, SortMode = DataGridViewColumnSortMode.NotSortable });
            p1.Controls.Add(g); foreach (var r in Rules) g.Rows.Add(r.Find, r.To);
            var bx = Ui.Btn(p1, "读对照表…", 586, 14, 110); var bs = Ui.Btn(p1, "存对照表…", 586, 48, 110); var bc = Ui.Btn(p1, "清空", 586, 82, 110);
            Ui.Label(p1, "对照表是 Excel 或 CSV，第一列查找，第二列换成。", 586, 118, 112, SystemColors.GrayText).Height = 60;
            List<Rule> Grid() => g.Rows.Cast<DataGridViewRow>().Where(r => !r.IsNewRow).Select(r => new Rule { Find = Convert.ToString(r.Cells[0].Value), To = Convert.ToString(r.Cells[1].Value) }).Where(r => r.Find.Length > 0).ToList();
            bx.Click += (_, __) =>
            {
                using (var d = new OpenFileDialog { Filter = "Excel 或 CSV|*.xlsx;*.xlsm;*.csv" })
                {
                    if (d.ShowDialog(f) != DialogResult.OK) return;
                    try { var l = TextRules.FromSheet(XlsxLite.Read(d.FileName).Sheets[0]); if (l.Count == 0) { Bad("第一个工作表的第一列是空的。"); return; } g.Rows.Clear(); foreach (var r in l) g.Rows.Add(r.Find, r.To); }
                    catch (Exception ex) { Bad("读不了这个文件：" + ex.Message); }
                }
            };
            bs.Click += (_, __) =>
            {
                g.EndEdit();
                using (var d = new SaveFileDialog { Filter = "Excel 表格|*.xlsx", FileName = "文字对照表.xlsx" })
                    if (d.ShowDialog(f) == DialogResult.OK) try { XlsxLite.Write(d.FileName, new XlsxLite.OutSheet { Name = "对照表", Rows = new[] { new List<object> { "查找", "换成" } }.Concat(Grid().Select(r => new List<object> { r.Find, r.To })).ToList() }); } catch (Exception ex) { Bad("存不了：" + ex.Message); }
            };
            bc.Click += (_, __) => g.Rows.Clear();
            Ui.Label(p1, "写法", 14, 200); var cm = Combo(p1, 54, 200, 290, Modes, (int)Mode); var kc = Ui.Check(p1, "区分大小写", 364, 197, MatchCase); var kw = Ui.Check(p1, "整段文字都一样才换", 470, 197, Whole);
            Ui.Label(p1, "找哪些", 14, 232); var ks = new List<CheckBox>(); int kx = 60;
            foreach (var (n, b) in KindNames) { var c = Ui.Check(p1, n, kx, 230, (KindBits & b) != 0); c.Tag = b; ks.Add(c); kx += TextRenderer.MeasureText(n, f.Font).Width + 26; }
            Ui.Label(p1, "在哪找", 14, 266); var cs = Combo(p1, 60, 266, 200, Scopes, Scope);
            var fb = new FileBox(p1, 14, 296, 684, 100, Files); var ip = Ui.Check(p1, "直接改原图（先把原图备份到同一位置的 THL-原图备份 文件夹）。不勾：改好的图另存到新文件夹。", 14, 402, InPlace);
            var files = p1.Controls.Cast<Control>().Where(c => c.Top >= 296 && c != ip).ToList();
            void Sc() { foreach (var c in files) c.Enabled = cs.SelectedIndex == 2; ip.Enabled = cs.SelectedIndex == 2; } cs.SelectedIndexChanged += (_, __) => Sc(); Sc();
            Go(p1, "查找，先看结果…", 14, 432, 150, () =>
            {
                g.EndEdit(); Rules = Grid(); Mode = (FindMode)cm.SelectedIndex; MatchCase = kc.Checked; Whole = kw.Checked; Scope = cs.SelectedIndex; Files = fb.Files; InPlace = ip.Checked;
                KindBits = ks.Where(c => c.Checked).Sum(c => (int)c.Tag);
                if (Rules.Count == 0) return Bad("先在表里填要查找的文字。");
                if ((KindBits & 31) == 0) return Bad("「找哪些」至少勾一样文字。");
                if (Scope == 2 && Files.Count == 0) return Bad("先加要处理的图纸文件。");
                try { new Replacer(Rules, Mode, MatchCase, Whole); } catch (FormatException ex) { return Bad(ex.Message); }
                return true;
            }, Do.Replace, true);
            Ui.Label(p1, "先列出每一处「原来 → 换成」，勾选确认才改。多条规则从上往下依次执行。", 176, 438, 0, SystemColors.GrayText);

            // ② 改内容
            var p2 = Page("批量改内容");
            Ui.Label(p2, "前面加", 16, 28); var ePre = Box(p2, Edit.Prefix, 70, 28, 150); Ui.Label(p2, "后面加", 250, 28); var eSuf = Box(p2, Edit.Suffix, 304, 28, 150);
            Ui.Label(p2, "数字　乘", 16, 68); var eMul = Box(p2, Edit.Mul.ToString(Args.IC), 78, 68, 80); Ui.Label(p2, "再加", 176, 68); var eAdd = Box(p2, Edit.Add.ToString(Args.IC), 214, 68, 80);
            Ui.Label(p2, "小数位", 316, 68); var eDec = Combo(p2, 366, 68, 130, new[] { "跟原来一样", "0", "1", "2", "3", "4" }, Edit.Decimals + 1);
            Ui.Label(p2, "只算单独的数字，DN100、C30 这种和字母连在一起的不动。标高统一加一个数时很方便。", 16, 96, 660, SystemColors.GrayText).Height = 20;
            Ui.Label(p2, "字母", 16, 136); var eCase = Combo(p2, 70, 136, 150, new[] { "不变", "全部大写", "全部小写" }, Edit.Case);
            var eHalf = Ui.Check(p2, "全角字母、数字、括号转半角", 250, 134, Edit.HalfWidth); var eTrim = Ui.Check(p2, "去掉头尾和多余空格", 470, 134, Edit.Trim);
            Go(p2, "选文字，先看结果…", 16, 180, 160, () =>
            {
                if (!double.TryParse(eMul.Text.Trim(), System.Globalization.NumberStyles.Float, Args.IC, out var m) || !double.TryParse(eAdd.Text.Trim(), System.Globalization.NumberStyles.Float, Args.IC, out var a) || Math.Abs(m) > 1e9 || Math.Abs(a) > 1e12) return Bad("乘和加要填数字。");
                Edit = new EditOptions { Prefix = ePre.Text, Suffix = eSuf.Text, Mul = m, Add = a, Decimals = eDec.SelectedIndex - 1, Case = eCase.SelectedIndex, HalfWidth = eHalf.Checked, Trim = eTrim.Checked };
                return Edit.Any || Bad("还没有填要改什么。");
            }, Do.Edit, true);
            Ui.Label(p2, "文字、属性、引线、表格、手写的尺寸文字都可以选。", 188, 186, 0, SystemColors.GrayText);

            // ③ 排版
            var p3 = Page("对齐和合并");
            var g1 = new GroupBox { Text = "对齐", Left = 14, Top = 12, Width = 680, Height = 92 }; p3.Controls.Add(g1);
            Ui.Label(g1, "方式", 14, 28); var aM = Combo(g1, 54, 28, 150, new[] { "左边对齐", "中间对齐", "右边对齐", "只排行距" }, AlignMode); var aSk = Ui.Check(g1, "统一行距，是字高的", 230, 26, Spacing > 0); var aS = Ui.Num(g1, Spacing > 0 ? Spacing : 1.8, 370, 28, 50); Ui.Label(g1, "倍", 426, 28);
            Go(g1, "选文字，对齐", 14, 56, 120, () =>
            {
                AlignMode = aM.SelectedIndex; Spacing = aSk.Checked || AlignMode == 3 ? Ui.Val(aS, 0) : 0;
                return !(aSk.Checked || AlignMode == 3) || Spacing >= 0.5 && Spacing <= 20 || Bad("行距填 0.5 到 20 倍。");
            }, Do.Align);
            Ui.Label(g1, "以最上面一行为准，同一行的文字一起移动。", 146, 62, 0, SystemColors.GrayText);
            var g2 = new GroupBox { Text = "合并和拆开", Left = 14, Top = 114, Width = 680, Height = 92 }; p3.Controls.Add(g2);
            var mF = Ui.Check(g2, "把断开的行接成一段（遇到「1.」「2.」这种编号另起一行）", 14, 26, Flow); var mK = Ui.Check(g2, "保留原来的文字", 430, 26, KeepOld);
            Go(g2, "合并成一个多行文字", 14, 54, 150, () => { Flow = mF.Checked; KeepOld = mK.Checked; return true; }, Do.Merge);
            Go(g2, "把多行文字拆成单行", 174, 54, 150, () => { KeepOld = mK.Checked; return true; }, Do.Split);
            var g3 = new GroupBox { Text = "统一样子", Left = 14, Top = 216, Width = 680, Height = 160 }; p3.Controls.Add(g3);
            Ui.Label(g3, "字高", 14, 30); var sH = Box(g3, Height > 0 ? Args.F(Height) : "", 54, 30, 70); Ui.Label(g3, "空着 = 不变", 130, 30, 0, SystemColors.GrayText);
            Ui.Label(g3, "文字样式", 230, 30); var sS = Combo(g3, 294, 30, 170, new[] { Keep }.Concat(Styles), Math.Max(0, Styles.IndexOf(Style) + 1)); Ui.Label(g3, "宽度比例", 486, 30); var sW = Box(g3, WidthFactor > 0 ? Args.F(WidthFactor) : "", 550, 30, 60);
            var sC = Ui.Check(g3, "清掉多行文字里单独设的字体、颜色、字高", 14, 64, ClearFormat); Ui.Label(g3, "底色遮挡", 360, 66); var sM = Combo(g3, 424, 66, 170, new[] { Keep, "加上（多行文字）", "去掉（多行文字）" }, Mask);
            Go(g3, "选文字，统一", 14, 104, 120, () =>
            {
                double N(TextBox b) => b.Text.Trim().Length == 0 ? 0 : Ui.Val(b, -1);
                Height = N(sH); WidthFactor = N(sW); Style = sS.SelectedIndex > 0 ? sS.Text : ""; ClearFormat = sC.Checked; Mask = sM.SelectedIndex;
                if (Height < 0 || WidthFactor < 0 || WidthFactor > 10) return Bad("字高和宽度比例要填大于 0 的数字，或者空着。");
                return Height > 0 || WidthFactor > 0 || Style.Length > 0 || ClearFormat || Mask > 0 || Bad("还没有选要统一什么。");
            }, Do.Style);
            Ui.Label(g3, "可以框选一大片，不是文字的自动跳过。做完可以按 Ctrl+Z 撤销。", 146, 110, 0, SystemColors.GrayText);

            // ④ 尺寸
            var p4 = Page("手改过的尺寸");
            Ui.Label(p4, "把尺寸文字被手工改掉的找出来，列出手写的数和实际量出来的数，双击在图上看位置。\n可以勾选恢复成实际尺寸，也可以导出 Excel 给人核对。写了「<>」的尺寸会跟着实际变，不算手改。", 16, 24, 670).Height = 44;
            Go(p4, "找整张图…", 16, 84, 120, () => true, Do.Dims, true);
            var cl = Ui.Btn(f, "关闭", 640, 522, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            Ui.Label(f, "带字段的文字会自动更新，不会去改它。", 14, 528, 0, SystemColors.GrayText);
            tc.SelectedIndex = Math.Max(0, Math.Min(Tab, tc.TabPages.Count - 1));
            return f;
        }
    }
}
