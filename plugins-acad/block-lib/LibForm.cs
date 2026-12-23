// 天河落 · 图块库窗口：左边文件夹，右边缩略图。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Thl.Acad.BlockLib
{
    public static class LibRules
    {
        /// <summary>每个空格隔开的词都要在文件名或文件夹名里出现。</summary>
        public static bool Hit(string rel, string q) => (q ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => rel.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0);
        public static string ThumbOf(string dwg) => Path.Combine(Path.GetDirectoryName(dwg), ".thl", Path.GetFileNameWithoutExtension(dwg) + ".png");
        /// <summary>排成网格：每格一样大，返回左下角。行从上往下。</summary>
        public static Pt Cell(int i, int per, double w, double h) => new Pt(i % per * w, -(i / per + 1) * h);
        /// <summary>图形缩成 n×n 的小图。</summary>
        public static Bitmap Render(Sketch s, int n)
        {
            var b = new Bitmap(n, n); using (var g = Graphics.FromImage(b)) using (var pen = new Pen(Color.FromArgb(40, 40, 40), 1.2f)) using (var br = new SolidBrush(Color.FromArgb(40, 40, 40)))
            {
                g.Clear(Color.White); if (s.Items.Count == 0) return b; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; var x = s.Box(); double w = Math.Max(1e-9, x[2] - x[0]), h = Math.Max(1e-9, x[3] - x[1]), k = (n - 10) / Math.Max(w, h), ox = (n - w * k) / 2, oy = (n + h * k) / 2; PointF P(Pt p) => new PointF((float)(ox + (p.X - x[0]) * k), (float)(oy - (p.Y - x[1]) * k));
                foreach (var i in s.Items) { if (i.Kind == Item.K.Text) { float z = (float)(i.H * k); if (z < 3) continue; using (var f = new Font("Microsoft YaHei UI", z, GraphicsUnit.Pixel)) { var p = P(i.P[0]); g.DrawString(i.Text, f, br, p.X, p.Y - z * 1.1f); } continue; } var q = Sketch.Flat(i).Select(P).ToArray(); if (q.Length < 2) continue; if (i.Kind == Item.K.Fill) { if (q.Length > 2) g.FillPolygon(br, q); } else if (i.Closed) g.DrawPolygon(pen, q); else g.DrawLines(pen, q); }
            }
            return b;
        }
    }

    public sealed class LibForm
    {
        public string Root, Picked, Query = ""; public double Scale = 1, Angle; public bool Many = true, Ask; readonly Func<string, Bitmap> _thumb; public LibForm(string root, Func<string, Bitmap> thumb) { Root = root; _thumb = thumb; }

        public Form Create(string title)
        {
            const AnchorStyles T = AnchorStyles.Top, L = AnchorStyles.Left, R = AnchorStyles.Right, B = AnchorStyles.Bottom; const int W = 900, H = 600; var f = Ui.NewForm(title, W, H); f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true; f.MinimumSize = new Size(700, 440);
            Ui.Label(f, "查找", 14, 16); var q = new TextBox { Left = 54, Top = 12, Width = 240, Text = Query }; f.Controls.Add(q); var path = Ui.Label(f, "", 310, 16, W - 420, SystemColors.GrayText); path.Anchor = T | L | R; path.AutoEllipsis = true; path.Height = 20; var ch = Ui.Btn(f, "换文件夹…", W - 104, 10, 90); ch.Anchor = T | R;
            var tree = new TreeView { Left = 14, Top = 44, Width = 200, Height = H - 100, HideSelection = false, Anchor = T | L | B }; f.Controls.Add(tree); var im = new ImageList { ImageSize = new Size(96, 96), ColorDepth = ColorDepth.Depth32Bit }; var lv = new ListView { Left = 224, Top = 44, Width = W - 238, Height = H - 100, View = View.LargeIcon, LargeImageList = im, HideSelection = false, MultiSelect = false, Anchor = T | L | R | B }; f.Controls.Add(lv); f.Disposed += (_, __) => im.Dispose();
            Label Bl(string t, int x) { var a = Ui.Label(f, t, x, H - 38); a.Anchor = B | L; return a; } TextBox Bt(double v, int x) { var a = Ui.Num(f, v, x, H - 42, 60); a.Anchor = B | L; return a; } Bl("比例", 14); var sc = Bt(Scale, 48); Bl("转角 °", 122); var an = Bt(Angle, 168); var ask = Ui.Check(f, "每次在图上指定转角", 244, H - 40, Ask); ask.Anchor = B | L; var many = Ui.Check(f, "连着放多个", 410, H - 40, Many); many.Anchor = B | L;
            var ok = Ui.Btn(f, "放到图上", W - 204, H - 44, 100); ok.Anchor = B | R; var no = Ui.Btn(f, "关闭", W - 98, H - 44, 84); no.Anchor = B | R; no.DialogResult = DialogResult.Cancel; f.CancelButton = no;
            var pics = new List<Bitmap>(); f.Disposed += (_, __) => pics.ForEach(b => b.Dispose()); var all = new List<string>(); var todo = new Queue<ListViewItem>(); var tm = new Timer { Interval = 15 }; f.Disposed += (_, __) => tm.Dispose(); string Rel(string x) => x.Substring(Root.TrimEnd('\\', '/').Length).TrimStart('\\', '/');
            tm.Tick += (_, __) => { if (todo.Count == 0) { tm.Stop(); return; } var it = todo.Dequeue(); if (it.ListView == null) return; var p = (string)it.Tag; if (!im.Images.ContainsKey(p)) { var b = _thumb(p); if (b == null) return; im.Images.Add(p, b); pics.Add(b); } it.ImageKey = p; };
            void Show()
            {
                var dir = tree.SelectedNode?.Tag as string ?? Root; lv.BeginUpdate(); lv.Items.Clear(); todo.Clear(); var hit = all.Where(x => x.StartsWith(dir.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && LibRules.Hit(Rel(x), q.Text)).Take(1000).ToList(); foreach (var x in hit) { var it = new ListViewItem(Path.GetFileNameWithoutExtension(x)) { Tag = x, ToolTipText = Rel(x) }; lv.Items.Add(it); todo.Enqueue(it); }
                lv.EndUpdate(); path.Text = $"{hit.Count} 个 · {dir}"; tm.Start();
            }
            void Load()
            {
                all.Clear(); tree.BeginUpdate(); tree.Nodes.Clear(); void Walk(string d, TreeNodeCollection to, string name) { var n = to.Add(name); n.Tag = d; string[] fs, ds; try { fs = Directory.GetFiles(d, "*.dwg"); ds = Directory.GetDirectories(d); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { return; } all.AddRange(fs.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)); foreach (var s in ds.Where(x => !Path.GetFileName(x).StartsWith(".")).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase)) Walk(s, n.Nodes, Path.GetFileName(s)); }
                if (Directory.Exists(Root)) Walk(Root, tree.Nodes, "全部"); tree.EndUpdate(); if (tree.Nodes.Count > 0) { tree.Nodes[0].Expand(); tree.SelectedNode = tree.Nodes[0]; } Show();
            }
            tree.AfterSelect += (_, __) => Show(); q.TextChanged += (_, __) => Show(); ch.Click += (_, __) => { using (var d = new FolderBrowserDialog { SelectedPath = Root }) if (d.ShowDialog(f) == DialogResult.OK) { Root = d.SelectedPath; Load(); } };
            void Go() { if (lv.SelectedItems.Count == 0) { MessageBox.Show(f, "先点一个图块。", title); return; } Scale = Ui.Val(sc, 1); if (Math.Abs(Scale) < 1e-9) { MessageBox.Show(f, "比例不能是 0。", title); return; } Angle = Ui.Val(an, 0); Many = many.Checked; Ask = ask.Checked; Query = q.Text; Picked = (string)lv.SelectedItems[0].Tag; f.DialogResult = DialogResult.OK; f.Close(); }
            ok.Click += (_, __) => Go(); lv.DoubleClick += (_, __) => Go(); f.Load += (_, __) => Load(); return f;
        }
    }
}
