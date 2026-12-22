// 天河落 · 编号与坐标：界面。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.Points
{
    sealed class MarkForm
    {
        public enum Do { Close, NumberPick, NumberSelect, CoordPick, CoordSelect, Import, Station }
        public static readonly string[] Writes = { "在旁边写文字", "写进图块属性", "改掉选中文字的内容" };

        public Do Action; public int Tab;
        public double TextHeight = 3.5;
        public NumberOptions Num = new NumberOptions(); public string Order = PointRules.Orders[0], Write = Writes[0], AttTag = "编号"; public bool Circle;
        public CoordOptions Coord = new CoordOptions(); public bool WithNo, ExportXlsx;
        public string ImportFile = ""; public List<ImportRow> Import = new List<ImportRow>(); public CoordOptions ImportCoord = new CoordOptions(); public double SymbolSize = 0; public bool Replace = true, Connect, WriteExtra; public string BlockName = "";
        public List<string> Blocks = new List<string>();
        public string StationStart = "K0+000", StationPrefix = "K"; public double Interval = 20, UnitPerMeter = 1; public bool Vertices = true, StationXlsx;

        const string T = "天河落 · 编号与坐标";
        static readonly string[] Units = { "图形单位是米", "图形单位是毫米，标成米" };

        public Form Create()
        {
            var f = Ui.NewForm(T, 720, 520);
            Ui.Label(f, "字高（图形单位）", 14, 16); var th = Ui.Num(f, TextHeight, 126, 16); Ui.Label(f, "画的东西都在 THL- 开头的图层里，不动原来的内容。", 214, 16, 0, SystemColors.GrayText);
            var tc = new TabControl { Left = 10, Top = 44, Width = 700, Height = 430 }; f.Controls.Add(tc);
            var end = new Action<Do>(a => { Action = a; Tab = tc.SelectedIndex; f.DialogResult = DialogResult.OK; f.Close(); });
            bool Common() { TextHeight = Ui.Val(th, 0); if (TextHeight > 0) return true; MessageBox.Show(f, "字高要大于 0。", T); return false; }
            Button Go(Control p, string t, int x, int y, int w, Func<bool> read, Do a) { var b = Ui.Btn(p, t, x, y, w); b.Click += (_, __) => { if (Common() && read()) end(a); }; return b; }
            ComboBox Combo(Control p, int x, int y, int w, IEnumerable<string> items, string sel)
            {
                var c = new ComboBox { Left = x, Top = y - 4, Width = w, DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var i in items) c.Items.Add(i);
                if (c.Items.Count > 0) c.SelectedIndex = Math.Max(0, c.Items.IndexOf(sel));
                p.Controls.Add(c); return c;
            }
            TextBox Box(Control p, string v, int x, int y, int w) { var b = new TextBox { Left = x, Top = y - 3, Width = w, Text = v }; p.Controls.Add(b); return b; }
            TabPage Page(string t) { var p = new TabPage(t) { UseVisualStyleBackColor = true }; tc.TabPages.Add(p); return p; }

            // ① 编号
            var p1 = Page("自动编号");
            Ui.Label(p1, "前缀", 16, 24); var nPre = Box(p1, Num.Prefix, 56, 24, 80); Ui.Label(p1, "起始号", 156, 24); var nSt = Box(p1, Num.Start.ToString(), 206, 24, 60); Ui.Label(p1, "每次加", 286, 24); var nStep = Box(p1, Num.Step.ToString(), 336, 24, 50);
            Ui.Label(p1, "位数", 406, 24); var nDig = Box(p1, Num.Digits.ToString(), 442, 24, 40); Ui.Label(p1, "后缀", 502, 24); var nSuf = Box(p1, Num.Suffix, 542, 24, 80);
            var sample = Ui.Label(p1, "", 16, 56, 640, Color.FromArgb(3, 105, 161)); sample.Height = 20;
            bool ReadNum()
            {
                if (!int.TryParse(nSt.Text.Trim(), out var a) || !int.TryParse(nStep.Text.Trim(), out var b) || !int.TryParse(nDig.Text.Trim(), out var c) || b == 0 || c < 1 || c > 9) return false;
                Num = new NumberOptions { Prefix = nPre.Text, Suffix = nSuf.Text, Start = a, Step = b, Digits = c }; return true;
            }
            void Samp() => sample.Text = ReadNum() ? "编出来是：" + string.Join("、", Enumerable.Range(0, 4).Select(Num.At)) + "……" : "起始号、每次加、位数要填整数，每次加不能是 0。";
            foreach (var b in new[] { nPre, nSt, nStep, nDig, nSuf }) b.TextChanged += (_, __) => Samp(); Samp();
            bool NumOk() { if (ReadNum()) return true; MessageBox.Show(f, sample.Text, T); return false; }
            var g1 = new GroupBox { Text = "一批对象一次编完（圆、图块、点、文字）", Left = 14, Top = 88, Width = 660, Height = 150 }; p1.Controls.Add(g1);
            Ui.Label(g1, "编号顺序", 14, 34); var nOrd = Combo(g1, 80, 34, 200, PointRules.Orders, Order); Ui.Label(g1, "写到哪里", 310, 34); var nWr = Combo(g1, 376, 34, 170, Writes, Write);
            var lt = Ui.Label(g1, "属性名", 310, 68); var nTag = Box(g1, AttTag, 376, 68, 170);
            void Wr() => lt.Visible = nTag.Visible = nWr.SelectedIndex == 1; nWr.SelectedIndexChanged += (_, __) => Wr(); Wr();
            Go(g1, "选对象…", 14, 104, 110, () => { Order = nOrd.Text; Write = nWr.Text; AttTag = nTag.Text.Trim(); if (Write == Writes[1] && AttTag.Length == 0) { MessageBox.Show(f, "写进图块属性要填属性名。", T); return false; } return NumOk(); }, Do.NumberSelect);
            Ui.Label(g1, "写之前会说明编几个、从几号到几号。", 136, 110, 0, SystemColors.GrayText);
            var g2 = new GroupBox { Text = "逐个点位置", Left = 14, Top = 250, Width = 660, Height = 90 }; p1.Controls.Add(g2);
            var nCir = Ui.Check(g2, "给编号加一个圈", 140, 38, Circle);
            Go(g2, "开始点…", 14, 34, 110, () => { Circle = nCir.Checked; return NumOk(); }, Do.NumberPick);
            Ui.Label(g2, "点一下写一个，回车结束；下次接着往后编。", 290, 40, 0, SystemColors.GrayText);

            // ② 坐标
            var p2 = Page("坐标标注");
            Ui.Label(p2, "单位", 16, 24); var cU = Combo(p2, 80, 24, 220, Units, Math.Abs(Coord.Factor - 0.001) < 1e-9 ? Units[1] : Units[0]); Ui.Label(p2, "小数位", 330, 24); var cD = Box(p2, Coord.Decimals.ToString(), 382, 24, 40);
            var cS = Ui.Check(p2, "测量坐标：X 朝北（X 取图上的竖向坐标）", 16, 58, Coord.Survey);
            Ui.Label(p2, "写成", 330, 60); var cL = Combo(p2, 382, 60, 160, new[] { "X=  Y=", "N=  E=", "E=  N=", "A=  B=" }, Coord.LabelX + "  " + Coord.LabelY);
            Ui.Label(p2, "加上偏移（米）　X", 16, 96); var cX = Ui.Num(p2, 0, 130, 96, 130); cX.Text = Coord.OffX.ToString(Args.IC); Ui.Label(p2, "Y", 280, 96); var cY = Ui.Num(p2, 0, 298, 96, 130); cY.Text = Coord.OffY.ToString(Args.IC);
            Ui.Label(p2, "图上坐标减过大数时，在这里加回去。", 440, 96, 0, SystemColors.GrayText);
            var cN = Ui.Check(p2, "同时编号（用「自动编号」页的规则）", 16, 130, WithNo); var cE = Ui.Check(p2, "同时导出坐标表到 Excel", 330, 130, ExportXlsx);
            bool ReadCo()
            {
                if (!int.TryParse(cD.Text.Trim(), out var d) || d < 0 || d > 8) { MessageBox.Show(f, "小数位填 0 到 8。", T); return false; }
                if (!double.TryParse(cX.Text.Trim(), System.Globalization.NumberStyles.Float, Args.IC, out var ox) || !double.TryParse(cY.Text.Trim(), System.Globalization.NumberStyles.Float, Args.IC, out var oy)) { MessageBox.Show(f, "偏移要填数字。", T); return false; }
                var l = cL.Text.Split(new[] { "  " }, StringSplitOptions.None);
                Coord = new CoordOptions { Survey = cS.Checked, Factor = cU.SelectedIndex == 1 ? 0.001 : 1, OffX = ox, OffY = oy, Decimals = d, LabelX = l[0], LabelY = l[1] };
                WithNo = cN.Checked; ExportXlsx = cE.Checked;
                return !WithNo || NumOk();
            }
            Go(p2, "逐个点位置…", 16, 176, 130, ReadCo, Do.CoordPick); Go(p2, "选一批对象…", 156, 176, 130, ReadCo, Do.CoordSelect);
            Ui.Label(p2, "选圆、图块、点时标的是圆心和插入点；选多段线标每个顶点。一批对象按「自动编号」页的顺序排。", 16, 216, 650, SystemColors.GrayText);

            // ③ 导点
            var p3 = Page("表格导点");
            Ui.Label(p3, "表格", 16, 20); var iF = Box(p3, ImportFile, 56, 20, 380); iF.ReadOnly = true; var iSheet = Combo(p3, 520, 20, 150, new string[0], "");
            XBook book = null; XSheet sh = null; ImportMap map = null; bool busy = false;
            Ui.Label(p3, "点号", 16, 54); var iNo = Combo(p3, 50, 54, 110, new string[0], ""); Ui.Label(p3, "X", 172, 54); var iX = Combo(p3, 188, 54, 110, new string[0], ""); Ui.Label(p3, "Y", 310, 54); var iY = Combo(p3, 326, 54, 110, new string[0], "");
            var iS = Ui.Check(p3, "X 朝北（测量坐标）", 450, 52, false); 
            var lv = new ListView { Left = 16, Top = 82, Width = 654, Height = 160, View = View.Details, FullRowSelect = true, GridLines = true }; p3.Controls.Add(lv);
            foreach (var (t, w) in new[] { ("行", 44), ("点号", 100), ("X", 130), ("Y", 130), ("带过来的参数", 150), ("问题", 80) }) lv.Columns.Add(t, w);
            var iInfo = Ui.Label(p3, "选一个 .xlsx 或 .csv。「井信息提取」导出的表可以直接用。", 16, 248, 654, SystemColors.GrayText); iInfo.Height = 20;
            Ui.Label(p3, "表里坐标", 16, 280); var iU = Combo(p3, 76, 280, 170, new[] { "和图上单位一样", "是米，图上是毫米", "是毫米，图上是米" }, "");
            Ui.Label(p3, "先减去　X", 262, 280); var iOx = Ui.Num(p3, 0, 326, 280, 110); Ui.Label(p3, "Y", 446, 280); var iOy = Ui.Num(p3, 0, 462, 280, 110);
            Ui.Label(p3, "符号", 16, 314); var iB = Combo(p3, 76, 314, 170, new[] { "圆圈" }.Concat(Blocks), BlockName); Ui.Label(p3, "圆圈直径 / 图块比例", 262, 314); var iSz = Ui.Num(p3, SymbolSize, 388, 314, 70); Ui.Label(p3, "0 = 自动", 464, 314, 0, SystemColors.GrayText);
            var iR = Ui.Check(p3, "以前导入过的同号点换成新的", 16, 344, Replace); var iC = Ui.Check(p3, "按顺序连线", 236, 344, Connect); var iE = Ui.Check(p3, "把标高、井深等参数写在点旁边", 340, 344, WriteExtra);
            void List()
            {
                if (busy || sh == null) return;
                map.No = iNo.SelectedIndex - 1; map.X = iX.SelectedIndex - 1; map.Y = iY.SelectedIndex - 1;
                Import = PointRules.Rows(sh, map);
                lv.Items.Clear();
                foreach (var r in Import.OrderBy(r => r.Ok ? 1 : 0).ThenBy(r => r.Line).Take(500))
                    lv.Items.Add(new ListViewItem(new[] { r.Line.ToString(), r.No, r.Error.StartsWith("缺") || r.Error.StartsWith("坐标") ? sh[r.Line - 1, Math.Max(0, map.X)] : r.X.ToString("0.###", Args.IC), r.Error.StartsWith("缺") || r.Error.StartsWith("坐标") ? sh[r.Line - 1, Math.Max(0, map.Y)] : r.Y.ToString("0.###", Args.IC), string.Join("，", r.Extra.Select(x => x.Key + "=" + x.Value)), r.Error }) { ForeColor = r.Ok ? SystemColors.WindowText : Color.FromArgb(185, 28, 28) });
                int bad = Import.Count(r => !r.Ok);
                iInfo.Text = map.X < 0 || map.Y < 0 ? "没认出坐标列，请在上面选 X 和 Y 是哪一列。" : $"共 {Import.Count} 行，可以导入 {Import.Count - bad} 个点" + (bad > 0 ? $"，{bad} 行有问题会跳过（红字）。" : "。");
            }
            void Sheet()
            {
                sh = book?.Sheet(iSheet.Text); if (sh == null) return;
                map = PointRules.Guess(sh); busy = true;
                var cols = new[] { "（没有）" }.Concat(Enumerable.Range(0, Math.Min(sh.Cols, 200)).Select(c => XlsxLite.ColName(c) + (map.HeadRow >= 0 && sh[map.HeadRow, c].Length > 0 ? " " + sh[map.HeadRow, c].Replace("\n", " ") : ""))).ToArray();
                foreach (var (c, i) in new[] { (iNo, map.No), (iX, map.X), (iY, map.Y) }) { c.Items.Clear(); c.Items.AddRange(cols); c.SelectedIndex = Math.Min(i + 1, cols.Length - 1); }
                iS.Checked = PointRules.LooksSurvey(PointRules.Rows(sh, map), map.X >= 0 && map.HeadRow >= 0 ? sh[map.HeadRow, map.X] : "");
                busy = false; List();
            }
            void Load(string file)
            {
                try { book = XlsxLite.Read(file); } catch (Exception ex) { MessageBox.Show(f, "读不了这个文件：" + ex.Message, T); return; }
                ImportFile = iF.Text = file; iSheet.Items.Clear(); foreach (var s in book.Sheets) iSheet.Items.Add(s.Name);
                if (iSheet.Items.Count > 0) iSheet.SelectedIndex = 0;
            }
            var bf = Ui.Btn(p3, "选…", 442, 14, 50); bf.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "Excel、CSV、文本|*.xlsx;*.xlsm;*.csv;*.txt" }) if (d.ShowDialog(f) == DialogResult.OK) Load(d.FileName); };
            iSheet.SelectedIndexChanged += (_, __) => Sheet(); foreach (var c in new[] { iNo, iX, iY }) c.SelectedIndexChanged += (_, __) => List();
            Go(p3, "画到图上", 566, 368, 104, () =>
            {
                if (Import.Count(r => r.Ok) == 0) { MessageBox.Show(f, "没有可以导入的点。先选表格，并选好 X、Y 是哪一列。", T); return false; }
                // 图上值 = (表里值 - 减去的) × 倍数
                ImportCoord = new CoordOptions { Survey = iS.Checked, Factor = iU.SelectedIndex == 1 ? 0.001 : iU.SelectedIndex == 2 ? 1000 : 1, OffX = Ui.Val(iOx, 0), OffY = Ui.Val(iOy, 0) };
                BlockName = iB.SelectedIndex > 0 ? iB.Text : ""; SymbolSize = Ui.Val(iSz, 0); Replace = iR.Checked; Connect = iC.Checked; WriteExtra = iE.Checked;
                return true;
            }, Do.Import);

            // ④ 桩号
            var p4 = Page("桩号标注");
            Ui.Label(p4, "起点桩号", 16, 24); var sS = Box(p4, StationStart, 82, 24, 110); Ui.Label(p4, "每隔（米）", 214, 24); var sI = Ui.Num(p4, Interval, 284, 24, 60); Ui.Label(p4, "单位", 366, 24); var sU = Combo(p4, 402, 24, 200, Units, UnitPerMeter > 500 ? Units[1] : Units[0]);
            var sV = Ui.Check(p4, "转折点也标", 16, 60, Vertices); var sE = Ui.Check(p4, "同时导出桩号坐标表到 Excel", 130, 60, StationXlsx);
            Go(p4, "选线路…", 16, 100, 110, () =>
            {
                if (!PointRules.ParseStation(sS.Text, out _)) { MessageBox.Show(f, "起点桩号写成 K0+000 这样，或者直接写米数。", T); return false; }
                StationStart = sS.Text.Trim(); Interval = Ui.Val(sI, 0); UnitPerMeter = sU.SelectedIndex == 1 ? 1000 : 1; Vertices = sV.Checked; StationXlsx = sE.Checked;
                var m = System.Text.RegularExpressions.Regex.Match(StationStart, "^[A-Za-z]+"); StationPrefix = m.Success ? m.Value : "K";
                if (Interval <= 0) { MessageBox.Show(f, "间距要大于 0。", T); return false; }
                return true;
            }, Do.Station);
            Ui.Label(p4, "点线路时靠近哪一头，就从哪一头开始。支持多段线、直线、圆弧、样条曲线。起点终点都标。", 16, 144, 650, SystemColors.GrayText);

            var cl = Ui.Btn(f, "关闭", 620, 482, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            tc.SelectedIndex = Math.Max(0, Math.Min(3, Tab));
            if (ImportFile.Length > 0 && File.Exists(ImportFile)) Load(ImportFile);
            return f;
        }
    }
}
