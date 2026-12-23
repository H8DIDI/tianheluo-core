// 天河落 · AutoCAD 工具框架：左边选功能，中间填参数，右边看预览。不引用 AutoCAD，可以脱离它看排版。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad
{
    public sealed class Fld { public string Key, Label, Kind, Def = "", Hint = "", Filter = ""; public double Min = double.MinValue, Max = double.MaxValue; public string[] Items = new string[0]; public int Lines = 4; public Func<Vals, bool> When; }

    public sealed class Act
    {
        public string Id, Name, Intro; public readonly List<Fld> F = new List<Fld>(); public Func<Vals, string> Run; public Func<Vals, Sketch> Look; public string Ok = "开始";
        Act A(Fld f) { F.Add(f); return this; }
        public Act Num(string k, string label, double def, double min = double.MinValue, double max = double.MaxValue, string hint = "") => A(new Fld { Key = k, Label = label, Kind = "num", Def = def.ToString("0.######", CultureInfo.InvariantCulture), Min = min, Max = max, Hint = hint });
        public Act Text(string k, string label, string def = "", string hint = "") => A(new Fld { Key = k, Label = label, Kind = "text", Def = def, Hint = hint });
        public Act Memo(string k, string label, string def, int lines = 5, string hint = "") => A(new Fld { Key = k, Label = label, Kind = "memo", Def = def.Replace("\r", ""), Lines = lines, Hint = hint });
        public Act Bool(string k, string label, bool def) => A(new Fld { Key = k, Label = label, Kind = "bool", Def = def ? "1" : "0" });
        public Act Choice(string k, string label, string[] items, int def = 0) => A(new Fld { Key = k, Label = label, Kind = "choice", Items = items, Def = def.ToString() });
        public Act Open(string k, string label, string filter) => A(new Fld { Key = k, Label = label, Kind = "open", Filter = filter });
        /// <summary>选一批文件：一行一个路径，可以直接贴，也可以点按钮加。</summary>
        public Act Files(string k, string label, string filter, int lines = 7) => A(new Fld { Key = k, Label = label, Kind = "files", Filter = filter, Lines = lines });
        /// <summary>选文件夹。</summary>
        public Act Folder(string k, string label, string hint = "") => A(new Fld { Key = k, Label = label, Kind = "dir", Hint = hint });
        /// <summary>最近一次加的参数只在条件成立时显示。</summary>
        public Act If(Func<Vals, bool> w) { F[F.Count - 1].When = w; return this; }
        /// <summary>带预览。算不出来时预览区显示原因。</summary>
        public Act Out(double h = 3.5) => Choice("out", "结果放哪", new[] { "画成表", "存 Excel", "画表并存 Excel" }).Num("oh", "表格字高", h, 0.01).If(v => v.I("out") != 1);
        public Act Preview(Func<Vals, Sketch> f) { Look = f; return this; }
        /// <summary>检查一遍，返回第一个问题。</summary>
        public string Check(Vals v) { foreach (var f in F) { if (f.When != null && !f.When(v)) continue; if (f.Kind == "num") { if (!double.TryParse(v.S(f.Key).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return $"「{f.Label}」要填数字。"; if (d < f.Min || d > f.Max) return $"「{f.Label}」要在 {f.Min:0.######} 到 {(f.Max > 1e300 ? "更大" : f.Max.ToString("0.######"))} 之间。"; } if (f.Kind == "open" && !File.Exists(v.S(f.Key))) return $"请选「{f.Label}」。"; if (f.Kind == "files" && v.Lines(f.Key).Length == 0) return $"「{f.Label}」还没有加。"; if (f.Kind == "dir" && f.Hint.Length == 0 && !Directory.Exists(v.S(f.Key))) return $"请选「{f.Label}」。"; } return null; }
        public Vals Defaults(Func<string, string> get) { var v = new Vals(); foreach (var f in F) { var s = get(Id + "." + f.Key); v.D[f.Key] = string.IsNullOrEmpty(s) && f.Kind != "text" && f.Kind != "memo" && f.Kind != "files" || s == null ? f.Def : s; } return v; }
    }

    /// <summary>功能选择窗口。Picked 是点了哪一个，V 是填好的参数。</summary>
    public sealed class ToolForm
    {
        readonly string _title, _note; readonly IList<Act> _acts; readonly Func<string, string> _get; public Act Picked; public Vals V; public string First = "", Id = ""; public readonly Dictionary<string, Vals> All = new Dictionary<string, Vals>();
        public ToolForm(string title, string note, IList<Act> acts, Func<string, string> get) { _title = title; _note = note; _acts = acts; _get = get; }

        public Form Create()
        {
            bool look = _acts.Any(a => a.Look != null); int L = 168, M = 380, R = look ? 420 : 0, H = 560, W = L + M + R + 40; var f = new Form { Text = _title, StartPosition = FormStartPosition.CenterScreen, FormBorderStyle = FormBorderStyle.Sizable, MaximizeBox = look, MinimizeBox = false, ShowInTaskbar = false, Font = new Font("Microsoft YaHei UI", 9f), AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96f, 96f), ClientSize = new Size(W, H), KeyPreview = true }; const AnchorStyles T = AnchorStyles.Top, Lf = AnchorStyles.Left, Rt = AnchorStyles.Right, Bt = AnchorStyles.Bottom;
            var list = new ListBox { Left = 12, Top = 12, Width = L - 4, Height = H - 64, IntegralHeight = false, ItemHeight = 26, DrawMode = DrawMode.OwnerDrawFixed, Anchor = T | Lf | Bt }; foreach (var a in _acts) list.Items.Add(a.Name); list.DrawItem += (_, e) => { if (e.Index < 0) return; e.DrawBackground(); TextRenderer.DrawText(e.Graphics, _acts[e.Index].Name, e.Font, new Rectangle(e.Bounds.X + 6, e.Bounds.Y, e.Bounds.Width - 6, e.Bounds.Height), e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); }; f.Controls.Add(list);
            var mid = new Panel { Left = L + 20, Top = 12, Width = M, Height = H - 64, AutoScroll = true, Anchor = T | Lf | Bt | (look ? 0 : Rt) }; f.Controls.Add(mid); var view = new View { Left = L + M + 28, Top = 12, Width = R, Height = H - 64, Anchor = T | Lf | Bt | Rt, Visible = look }; f.Controls.Add(view); var go = new Button { Text = "开始", Width = 110, Height = 30, Left = W - 226, Top = H - 42, Anchor = Bt | Rt }; go.Font = new Font(f.Font, FontStyle.Bold); var cl = new Button { Text = "关闭", Width = 90, Height = 30, Left = W - 104, Top = H - 42, Anchor = Bt | Rt, DialogResult = DialogResult.Cancel }; f.Controls.Add(go); f.Controls.Add(cl); f.CancelButton = cl; var sc = new Button { Text = "参数方案", Width = 90, Height = 30, Left = W - 324, Top = H - 42, Anchor = Bt | Rt, Visible = Id.Length > 0 }; f.Controls.Add(sc); f.Controls.Add(new Label { Text = _note, Left = 12, Top = H - 45, Width = W - 344, Height = 38, ForeColor = SystemColors.GrayText, Anchor = Bt | Lf | Rt }); f.MinimumSize = new Size(Math.Min(W, 640), 420);
            var tm = new Timer { Interval = 250 }; f.Disposed += (_, __) => tm.Dispose(); Act cur = null; Vals v = null; Action<bool> place = null; tm.Tick += (_, __) => { tm.Stop(); if (cur?.Look == null) { view.Set(null, "这一项没有预览"); return; } var e = cur.Check(v); try { view.Set(e == null ? cur.Look(v) : null, e); } catch (Exception x) when (x is ToolMsg || x.GetType().Name == "KitException") { view.Set(null, x.Message); } catch (Exception x) { view.Set(null, "这组参数算不出来：" + x.Message); } };
            void Dirty() { place?.Invoke(false); tm.Stop(); tm.Start(); }
            void Load(Act a)
            {
                cur = a; if (!All.TryGetValue(a.Id, out v)) All[a.Id] = v = a.Defaults(_get); mid.SuspendLayout(); mid.AutoScrollPosition = Point.Empty; foreach (var c in mid.Controls.Cast<Control>().ToList()) { mid.Controls.Remove(c); c.Dispose(); } float k = f.CurrentAutoScaleDimensions.Width / 96f; if (k < 0.5f) k = 1; int S(double x) => (int)Math.Round(x * k); int w = mid.ClientSize.Width - S(22), lw = S(140); var rows = new List<(Fld F, List<Control> C, int H)>(); var vv = v;
                var head = new Label { Text = a.Intro, Left = 0, Top = 0, Width = w, ForeColor = SystemColors.GrayText }; head.Height = TextRenderer.MeasureText(a.Intro, f.Font, new Size(w, 9999), TextFormatFlags.WordBreak).Height + S(6); mid.Controls.Add(head);
                foreach (var q in a.F)
                {
                    var fl = q; var cs = new List<Control>(); int h = S(30); void Put(Control c) { mid.Controls.Add(c); cs.Add(c); } if (q.Kind == "bool") { var c = new CheckBox { Text = q.Label, Left = 0, Width = w, Height = S(24), Checked = v.S(q.Key) == "1" }; c.CheckedChanged += (_, __) => { vv.D[fl.Key] = c.Checked ? "1" : "0"; Dirty(); }; Put(c); rows.Add((q, cs, S(28))); continue; }
                    bool wide = q.Kind == "memo" || q.Kind == "open" || q.Kind == "files" || q.Kind == "dir"; var lb = new Label { Text = q.Label, Left = 0, Width = wide ? w : lw, Height = S(20), Tag = wide ? 0 : 4 }; if (!wide) { int lh = TextRenderer.MeasureText(q.Label, f.Font, new Size(lw, 999), TextFormatFlags.WordBreak).Height; if (lh > S(20)) { lb.Height = lh + 2; h = Math.Max(h, lh + S(8)); } } Put(lb);
                    if (q.Kind == "choice") { var c = new ComboBox { Left = lw + S(6), Width = w - lw - S(6), DropDownStyle = ComboBoxStyle.DropDownList }; c.Items.AddRange(q.Items); c.SelectedIndex = Math.Max(0, Math.Min(q.Items.Length - 1, v.I(q.Key))); c.SelectedIndexChanged += (_, __) => { vv.D[fl.Key] = c.SelectedIndex.ToString(); Dirty(); }; Put(c); }
                    else if (q.Kind == "memo") { var c = new TextBox { Left = 0, Width = w, Multiline = true, AcceptsReturn = true, AcceptsTab = true, WordWrap = false, ScrollBars = ScrollBars.Both, Height = S(18 * q.Lines + 20), Text = v.S(q.Key).Replace("\n", "\r\n"), Tag = 22 }; c.TextChanged += (_, __) => { vv.D[fl.Key] = c.Text.Replace("\r\n", "\n"); Dirty(); }; Put(c); h = c.Height + S(28); }
                    else if (q.Kind == "files")
                    {
                        var c = new TextBox { Left = 0, Width = w, Multiline = true, AcceptsReturn = true, WordWrap = false, ScrollBars = ScrollBars.Both, Height = S(18 * q.Lines + 20), Text = v.S(q.Key).Replace("\n", "\r\n"), Tag = 50, AllowDrop = true }; c.TextChanged += (_, __) => { vv.D[fl.Key] = c.Text.Replace("\r\n", "\n"); Dirty(); };
                        var ext = q.Filter.Substring(q.Filter.IndexOf('|') + 1).Split(';').Select(x => x.TrimStart('*').ToLowerInvariant()).ToList(); bool Is(string x) => ext.Contains(".*") || ext.Contains(Path.GetExtension(x).ToLowerInvariant());
                        void AddF(IEnumerable<string> fs) { var have = c.Lines.Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); c.Text = string.Join("\r\n", have.Concat(fs.Where(Is).Where(x => !have.Contains(x, StringComparer.OrdinalIgnoreCase)))); }
                        IEnumerable<string> In(string d) { try { return Directory.GetFiles(d, "*", SearchOption.AllDirectories).Where(x => x.IndexOf("\\THL-", StringComparison.Ordinal) < 0).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { MessageBox.Show(f, "读不了这个文件夹：" + x.Message, _title); return new string[0]; } }
                        c.DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; }; c.DragDrop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] d) AddF(d.SelectMany(x => Directory.Exists(x) ? In(x) : new[] { x })); };
                        Button B(string t, int x, int bw, Action go1) { var b = new Button { Text = t, Left = S(x), Width = S(bw), Height = S(25), Tag = 21 }; b.Click += (_, __) => go1(); Put(b); return b; }
                        B("加文件…", 0, 84, () => { using (var o = new OpenFileDialog { Filter = fl.Filter, Multiselect = true }) if (o.ShowDialog(f) == DialogResult.OK) AddF(o.FileNames); }); B("加文件夹…", 90, 90, () => { using (var o = new FolderBrowserDialog()) if (o.ShowDialog(f) == DialogResult.OK) AddF(In(o.SelectedPath)); }); B("清空", 186, 60, () => c.Text = ""); Put(c); h = c.Height + S(56);
                    }
                    else if (q.Kind == "dir") { var c = new TextBox { Left = 0, Width = w - S(76), Text = v.S(q.Key), Tag = 22 }; c.TextChanged += (_, __) => { vv.D[fl.Key] = c.Text.Trim().Trim('"'); Dirty(); }; var b = new Button { Text = "选择…", Left = w - S(70), Width = S(70), Height = S(25), Tag = 21 }; b.Click += (_, __) => { using (var o = new FolderBrowserDialog()) if (o.ShowDialog(f) == DialogResult.OK) c.Text = o.SelectedPath; }; Put(c); Put(b); h = S(56); }
                    else if (q.Kind == "open") { var c = new TextBox { Left = 0, Width = w - S(76), Text = v.S(q.Key), Tag = 22 }; c.TextChanged += (_, __) => { vv.D[fl.Key] = c.Text.Trim().Trim('"'); Dirty(); }; var b = new Button { Text = "选择…", Left = w - S(70), Width = S(70), Height = S(25), Tag = 21 }; b.Click += (_, __) => { using (var o = new OpenFileDialog { Filter = fl.Filter }) if (o.ShowDialog(f) == DialogResult.OK) c.Text = o.FileName; }; Put(c); Put(b); h = S(56); }
                    else { var c = new TextBox { Left = lw + S(6), Width = q.Kind == "num" ? S(90) : w - lw - S(6), Text = v.S(q.Key), TextAlign = q.Kind == "num" ? HorizontalAlignment.Right : HorizontalAlignment.Left }; c.TextChanged += (_, __) => { vv.D[fl.Key] = c.Text; Dirty(); }; Put(c); }
                    if (q.Hint.Length > 0) { int hw = q.Kind == "num" ? w - lw - S(104) : w - (wide ? 0 : lw + S(6)); var t = new Label { Text = q.Hint, ForeColor = SystemColors.GrayText, Left = q.Kind == "num" ? lw + S(104) : wide ? 0 : lw + S(6), Width = hw, Tag = q.Kind == "num" ? 4 : -1 }; t.Height = TextRenderer.MeasureText(q.Hint, f.Font, new Size(hw, 999), TextFormatFlags.WordBreak).Height + 2; Put(t); if (q.Kind == "num") h = Math.Max(h, t.Height + S(8)); else { t.Tag = -h; h += t.Height + S(4); } }
                    rows.Add((q, cs, h));
                }
                string shown = null; place = force => { var key = string.Concat(rows.Select(r => r.F.When == null || r.F.When(vv) ? '1' : '0')); if (!force && key == shown) return; shown = key; var o = mid.AutoScrollPosition; int y = head.Bottom + S(6) - o.Y; mid.SuspendLayout(); for (int i = 0; i < rows.Count; i++) { bool on = key[i] == '1'; foreach (var c in rows[i].C) { c.Visible = on; int dy = c.Tag is int z ? z < 0 ? -z - S(4) : S(z) : 0; c.Top = y + dy + o.Y; } if (on) y += rows[i].H; } mid.ResumeLayout(); }; place(true); mid.ResumeLayout(); go.Text = a.Ok; Dirty();
            }
            list.SelectedIndexChanged += (_, __) => { if (list.SelectedIndex >= 0) Load(_acts[list.SelectedIndex]); }; f.Load += (_, __) => list.SelectedIndex = Math.Max(0, _acts.ToList().FindIndex(a => a.Id == First)); mid.SizeChanged += (_, __) => { if (!look && cur != null && f.Visible) Load(cur); };
            sc.Click += (_, __) => { if (cur != null) Schemes.Menu(f, sc, Id, cur, v, () => Load(cur)); };
            go.Click += (_, __) => { var e = cur.Check(v); if (e != null) { MessageBox.Show(f, e, _title); return; } Picked = cur; V = v; f.DialogResult = DialogResult.OK; f.Close(); }; return f;
        }

        /// <summary>预览区：滚轮缩放，按住拖动，双击还原。</summary>
        sealed class View : Control
        {
            Sketch _s; string _m = ""; float _k = 1; PointF _o; Point _d; public View() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Color.White; }
            public void Set(Sketch s, string m) { _s = s; _m = m ?? ""; Invalidate(); }
            protected override void OnMouseWheel(MouseEventArgs e) { var z = e.Delta > 0 ? 1.25f : 0.8f; _o = new PointF(e.X - (e.X - _o.X) * z, e.Y - (e.Y - _o.Y) * z); _k *= z; Invalidate(); } protected override void OnMouseDown(MouseEventArgs e) { Focus(); _d = e.Location; } protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.None) return; _o = new PointF(_o.X + e.X - _d.X, _o.Y + e.Y - _d.Y); _d = e.Location; Invalidate(); } protected override void OnMouseDoubleClick(MouseEventArgs e) { _k = 1; _o = PointF.Empty; Invalidate(); }
            static Color C(short c) { switch (c) { case 1: return Color.FromArgb(214, 40, 40); case 2: return Color.FromArgb(178, 134, 0); case 3: return Color.FromArgb(22, 140, 60); case 4: return Color.FromArgb(0, 140, 160); case 5: return Color.FromArgb(40, 80, 210); case 6: return Color.FromArgb(180, 40, 170); case 8: case 9: return Color.Gray; case 30: return Color.FromArgb(230, 110, 20); default: return Color.FromArgb(40, 40, 40); } }
            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics; g.DrawRectangle(SystemPens.ControlDark, 0, 0, Width - 1, Height - 1); var b = _s?.Box(); if (b == null) { TextRenderer.DrawText(g, _m.Length > 0 ? _m : "没有可看的内容", Font, new Rectangle(12, 12, Width - 24, Height - 24), Color.Gray, TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
                g.SmoothingMode = SmoothingMode.AntiAlias; double w = Math.Max(1e-9, b[2] - b[0]), h = Math.Max(1e-9, b[3] - b[1]), k = Math.Min((Width - 28) / w, (Height - 28) / h); double cx = (b[0] + b[2]) / 2, cy = (b[1] + b[3]) / 2; PointF P(Pt p) => new PointF((float)((p.X - cx) * k + Width / 2.0) * _k + _o.X, (float)(Height / 2.0 - (p.Y - cy) * k) * _k + _o.Y);
                foreach (var i in _s.Items) try { var tx = i.Text.Replace("%%c", "Ø").Replace("%%d", "°").Replace("%%p", "±"); using (var pen = new Pen(C(i.Color), (float)Math.Max(1, Math.Min(40, i.Width * k * _k)))) { if (i.LineType.Length > 0) pen.DashStyle = DashStyle.Dash; if (i.Kind == Item.K.Point) { var q = P(i.P[0]); g.DrawLine(pen, q.X - 3, q.Y, q.X + 3, q.Y); g.DrawLine(pen, q.X, q.Y - 3, q.X, q.Y + 3); continue; } if (i.Kind == Item.K.Text) { var px = (float)(i.H * k * _k); if (px < 3 || px > 400) continue; using (var ft = new Font("Microsoft YaHei UI", px * 1.15f, GraphicsUnit.Pixel)) using (var br = new SolidBrush(C(i.Color))) { var st = g.Save(); var q = P(i.P[0]); g.TranslateTransform(q.X, q.Y); g.RotateTransform((float)-i.Angle); var z = g.MeasureString(tx, ft, PointF.Empty, StringFormat.GenericTypographic); g.DrawString(tx, ft, br, i.Align % 3 == 0 ? 0 : i.Align % 3 == 1 ? -z.Width / 2 : -z.Width, i.Align >= 3 ? -z.Height / 2 : -z.Height * 0.82f, StringFormat.GenericTypographic); g.Restore(st); } continue; } var l = Sketch.Flat(i).Select(P).ToArray(); if (l.Length < 2 || l.Any(q => Math.Abs(q.X) > 1e6 || Math.Abs(q.Y) > 1e6)) continue; if (i.Kind == Item.K.Fill) using (var br = new SolidBrush(Color.FromArgb(120, C(i.Color)))) g.FillPolygon(br, l); else g.DrawLines(pen, l); } } catch (ArgumentException) { }
            }
        }
    }
}
