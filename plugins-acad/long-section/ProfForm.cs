// 天河落 · 管道纵断面：界面，带预览。不引用 AutoCAD 类型，可以脱离 AutoCAD 看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.LongSec
{
    sealed class ProfForm
    {
        public readonly ProfOptions O = new ProfOptions(); public string FileName = "", SheetName = ""; public ProfData Data; public List<Prim> Prims = new List<Prim>(); public bool Replace; public Func<string, bool> Drawn = _ => false;
        const string T = "天河落 · 管道纵断面";
        ComboBox _sheet; Label _msg; Panel _view; ListBox _notes; CheckBox _rep; XBook _book;

        public Form Create()
        {
            var f = Ui.NewForm(T, 900, 600); var gray = SystemColors.GrayText;
            Action refresh = null, load = null;      // 控件都建好以后才接上
            Ui.Label(f, "Excel", 14, 18); var file = new TextBox { Left = 54, Top = 15, Width = 420, ReadOnly = true }; f.Controls.Add(file); var bf = Ui.Btn(f, "选文件…", 482, 12, 80); _sheet = new ComboBox { Left = 572, Top = 15, Width = 140, DropDownStyle = ComboBoxStyle.DropDownList }; f.Controls.Add(_sheet);
            var re = Ui.Btn(f, "重新读", 722, 12, 70); var tp = Ui.Btn(f, "存模板…", 800, 12, 86);
            TextBox N(string t, double v, int x, int y, int w = 50) { Ui.Label(f, t, x, y); var b = Ui.Num(f, v, x + TextRenderer.MeasureText(t, f.Font).Width + 4, y, w); b.TextChanged += (_, __) => refresh?.Invoke(); return b; }
            var h = N("横向 1:", O.H, 14, 54); var v = N("竖向 1:", O.V, 128, 54); var tx = N("字高", O.Text, 242, 54, 40); var un = N("图纸 1 毫米画成", O.Unit, 330, 54, 50); Ui.Label(f, "个图形单位", 492, 54); var ml = N("每段最长", O.MaxLen, 580, 54, 50); Ui.Label(f, "毫米，0 不分段", 700, 54, 0, gray);
            Ui.Label(f, "图名", 14, 86); var ti = new TextBox { Left = 54, Top = 83, Width = 270, Text = O.Title }; f.Controls.Add(ti); ti.TextChanged += (_, __) => refresh?.Invoke(); var cv = Ui.Check(f, "写埋深", 340, 84, O.Cover); cv.CheckedChanged += (_, __) => refresh?.Invoke(); var mm = Ui.Check(f, "坐标单位是毫米", 430, 84, O.MmCoord); mm.CheckedChanged += (_, __) => load?.Invoke(); _rep = Ui.Check(f, "替换图上原来那份", 560, 84, true); _rep.Visible = false;
            _view = new Panel { Left = 12, Top = 114, Width = 876, Height = 330, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(33, 40, 48) }; f.Controls.Add(_view); _view.Paint += Paint;
            _msg = Ui.Label(f, "", 14, 452); _notes = new ListBox { Left = 12, Top = 474, Width = 876, Height = 78, IntegralHeight = false, HorizontalScrollbar = true }; f.Controls.Add(_notes);
            var ok = Ui.Btn(f, "画到图上…", 688, 562, 100); ok.Font = new Font(ok.Font, FontStyle.Bold); var cl = Ui.Btn(f, "关闭", 798, 562, 90); cl.DialogResult = DialogResult.Cancel; f.CancelButton = cl;
            Ui.Label(f, "只照表里的标高画，不算流量、不定管径和坡度。Excel 改了再画一次就能替换。", 14, 568, 0, gray);
            void Read() { O.H = Ui.Val(h, 0); O.V = Ui.Val(v, 0); O.Text = Ui.Val(tx, 0); O.Unit = Ui.Val(un, 0); O.MaxLen = Math.Max(0, Ui.Val(ml, 0)); O.Title = ti.Text.Trim(); O.Cover = cv.Checked; O.MmCoord = mm.Checked; }
            void Refresh() { Read(); Prims = Data != null && Data.Ok && O.H > 0 && O.V > 0 && O.Text > 0 ? ProfRules.Layout(Data, O) : new List<Prim>(); _view.Invalidate(); ok.Enabled = Prims.Count > 0 && O.Unit > 0; }
            void Load() { Read(); Parse(); Refresh(); }
            refresh = Refresh; load = Load;
            void Open(string p)
            {
                try { _book = XlsxLite.Read(p); } catch (Exception ex) { MessageBox.Show(f, "打不开这个 Excel：" + ex.Message + "\n要用 .xlsx 格式。", T); return; }
                FileName = p; file.Text = p; if (ti.Text.Length == 0) ti.Text = Path.GetFileNameWithoutExtension(p); _sheet.Items.Clear(); foreach (var s in _book.Sheets.Where(s => s.Rows > 1 && s.Name.IndexOf("交叉", StringComparison.Ordinal) < 0)) _sheet.Items.Add(s.Name);
                if (_sheet.Items.Count == 0) { MessageBox.Show(f, "这个 Excel 是空的。", T); return; } _sheet.SelectedIndex = Math.Max(0, _sheet.Items.IndexOf(SheetName)); Load();
            }
            bf.Click += (_, __) => { using (var d = new OpenFileDialog { Filter = "Excel|*.xlsx;*.xlsm" }) if (d.ShowDialog(f) == DialogResult.OK) Open(d.FileName); };
            re.Click += (_, __) => { if (FileName.Length > 0) Open(FileName); }; _sheet.SelectionChangeCommitted += (_, __) => Load();
            tp.Click += (_, __) => { SaveXlsx.Ask("纵断面模板", null, Out("纵断面", ProfRules.Template()), Out("交叉管线", ProfRules.TemplateCross())); };
            ok.Click += (_, __) => { Replace = _rep.Visible && _rep.Checked; f.DialogResult = DialogResult.OK; f.Close(); };
            ok.Enabled = false; if (File.Exists(FileName)) Open(FileName); else _msg.Text = "选一个 Excel，每行一口井。没有的话先存一份模板照着填；「井信息提取」导出的表也能用。"; return f;
        }

        static XlsxLite.OutSheet Out(string n, List<string[]> r) => SaveXlsx.Sheet(n, r[0], r.Skip(1).Select(x => x.Select(c => double.TryParse(c, System.Globalization.NumberStyles.Float, Args.IC, out var v) ? v : (object)c)));
        public static List<string[]> Cells(XSheet s) => s == null ? null : Enumerable.Range(0, s.Rows).Select(r => Enumerable.Range(0, s.Cols).Select(c => { var x = s.At(r, c); return x == null ? "" : x.Num != null && !x.Text.Contains("+") && !x.Text.Contains("‰") && !x.Text.Contains("%") ? x.Num.Value.ToString("R", Args.IC) : x.Text; }).ToArray()).ToList();

        public void Load(XBook b, string sheet) { SheetName = sheet; Data = ProfRules.Parse(Cells(b.Sheet(sheet)), Cells(b.Sheets.FirstOrDefault(s => s.Name.IndexOf("交叉", StringComparison.Ordinal) >= 0)), O); }

        void Parse()
        {
            if (_book == null) return; Load(_book, (string)_sheet.SelectedItem); _notes.Items.Clear(); foreach (var e in Data.Errors) _notes.Items.Add("要改：" + e); foreach (var e in Data.Notes) _notes.Items.Add("请看：" + e);
            _msg.ForeColor = Data.Ok ? SystemColors.ControlText : Color.FromArgb(185, 28, 28); _msg.Text = Data.Ok ? $"{Data.Nodes.Count} 口井，全长 {Data.Nodes[Data.Nodes.Count - 1].Sta - Data.Nodes[0].Sta:0.00} 米" + (Data.Cross.Count > 0 ? $"，{Data.Cross.Count} 根交叉管" : "") + "。" : $"表里有 {Data.Errors.Count} 处要改，改好存盘后点「重新读」。"; _rep.Visible = Drawn(Key);
        }

        public string Key => Path.GetFileName(FileName) + "/" + SheetName;

        void Paint(object s, PaintEventArgs e)
        {
            if (Prims.Count == 0) return; var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; double x0 = Prims.Min(p => p.Pts.Where((_, i) => i % 2 == 0).Min()), x1 = Prims.Max(p => p.Pts.Where((_, i) => i % 2 == 0).Max()), y0 = Prims.Min(p => p.Pts.Where((_, i) => i % 2 == 1).Min()), y1 = Prims.Max(p => p.Pts.Where((_, i) => i % 2 == 1).Max()) + 4;
            var k = Math.Min((_view.ClientSize.Width - 20) / Math.Max(1, x1 - x0), (_view.ClientSize.Height - 16) / Math.Max(1, y1 - y0)); PointF P(double x, double y) => new PointF((float)(10 + (x - x0) * k), (float)(8 + (y1 - y) * k));
            foreach (var p in Prims)
            {
                var c = p.Layer == ProfRules.LGround ? Color.FromArgb(120, 200, 120) : p.Layer == ProfRules.LPipe ? Color.FromArgb(90, 200, 250) : p.Layer == ProfRules.LWell ? Color.FromArgb(250, 220, 100) : p.Layer == ProfRules.LCross ? Color.FromArgb(240, 130, 200) : p.Layer == ProfRules.LTable ? Color.FromArgb(120, 130, 140) : Color.White;
                if (p.Text == null) { var q = Enumerable.Range(0, p.Pts.Count / 2).Select(i => P(p.Pts[i * 2], p.Pts[i * 2 + 1])).ToArray(); using (var n = new Pen(c, p.Layer == ProfRules.LPipe ? 1.6f : 1f)) if (p.Closed) g.DrawPolygon(n, q); else g.DrawLines(n, q); continue; }
                var px = (float)(p.H * k * 1.25); if (px < 3) continue; using (var ft = new Font("Microsoft YaHei UI", px, GraphicsUnit.Pixel)) using (var br = new SolidBrush(c)) using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, Alignment = p.Align == 0 ? StringAlignment.Near : p.Align == 1 ? StringAlignment.Center : StringAlignment.Far })
                { var st = g.Save(); var o = P(p.Pts[0], p.Pts[1]); g.TranslateTransform(o.X, o.Y); g.RotateTransform((float)(-p.Rot * 180 / Math.PI)); g.DrawString(p.Text, ft, br, 0, 0, sf); g.Restore(st); }
            }
        }
    }
}
