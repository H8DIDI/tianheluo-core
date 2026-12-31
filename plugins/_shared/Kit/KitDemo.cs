using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KaifaTools.Kit;

using GPen = System.Drawing.Pen; // Kit 里另有同名的 Pen

/// <summary>一段操作演示：标题、一句话、怎么画。t 从 0 走到 1，画布 280×124。</summary>
internal sealed class Clip
{
    public readonly string Title, Say; public readonly Action<Stage, float> Draw; public readonly float Seconds;
    public Clip(string title, string say, Action<Stage, float> draw, float seconds = 3.4f) { Title = title; Say = say; Draw = draw; Seconds = seconds; }
}

/// <summary>画演示用的画布。Python 那边（look.py 的 LkStage）方法名和参数一样。</summary>
internal sealed class Stage
{
    public const int W = 280, H = 124;
    public static readonly Color Ink = Look.Ink, Blue = Look.Blue, Gray = Look.Line, Mute = Look.Mute, Orange = Look.Orange, White = Color.White;
    private readonly Graphics _g;
    public Stage(Graphics g) { _g = g; }

    /// <summary>a 到 b 之间从 0 平滑变到 1。</summary>
    public static float Ease(float t, float a, float b) { float v = Math.Max(0, Math.Min(1, (t - a) / (b - a))); return v * v * (3 - 2 * v); }
    /// <summary>x、y 依次排：两个数一个点。</summary>
    public void Pipe(Color c, float w, params float[] xy)
    {
        using var p = new GPen(c, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var pts = new PointF[xy.Length / 2]; for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[i * 2], xy[i * 2 + 1]); _g.DrawLines(p, pts);
    }
    public void Dash(Color c, float w, float x1, float y1, float x2, float y2) { using var p = new GPen(c, w) { DashStyle = DashStyle.Dash }; _g.DrawLine(p, x1, y1, x2, y2); }
    public void Box(Color c, float x, float y, float w, float h) { using var b = new SolidBrush(c); _g.FillRectangle(b, x, y, w, h); }
    public void Frame(Color c, float x, float y, float w, float h, float line = 1.5f) { using var p = new GPen(c, line); using var r = Look.Round(new RectangleF(x, y, w, h), 3); _g.DrawPath(p, r); }
    /// <summary>圆管断面。</summary>
    public void Dot(Color c, float x, float y, float r) { using var b = new SolidBrush(c); _g.FillEllipse(b, x - r, y - r, r * 2, r * 2); }
    /// <summary>框选用的虚线框，从 (x1,y1) 拉到 (x2,y2)，k 是拉了多少。</summary>
    public void Drag(float x1, float y1, float x2, float y2, float k)
    {
        if (k <= 0) return; float x = x1 + (x2 - x1) * k, y = y1 + (y2 - y1) * k; var r = new RectangleF(Math.Min(x1, x), Math.Min(y1, y), Math.Abs(x - x1), Math.Abs(y - y1));
        using var f = new SolidBrush(Color.FromArgb(30, Blue)); using var p = new GPen(Blue) { DashStyle = DashStyle.Dash }; _g.FillRectangle(f, r); _g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
    }
    /// <summary>align：-1 左对齐、0 居中、1 右对齐；y 是字的中线。</summary>
    public void Text(string s, float x, float y, Color? c = null, float size = 11, int align = 0, bool bold = false)
    {
        using var f = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); using var b = new SolidBrush(c ?? Mute);
        using var m = new StringFormat(StringFormatFlags.NoWrap) { Alignment = align < 0 ? StringAlignment.Near : align > 0 ? StringAlignment.Far : StringAlignment.Center, LineAlignment = StringAlignment.Center }; _g.DrawString(s, f, b, x, y, m);
    }
    /// <summary>清单里的一行，n 从 0 数；check 为 null 不画勾选框。</summary>
    public void Row(int n, string s, bool? check = null, bool hot = false, float x = 20, float w = 240, float top = 10)
    {
        float y = top + n * 20; Box(hot ? Look.BlueTint : White, x, y, w, 19); Box(Gray, x, y + 19, w, 1); float tx = x + 8;
        if (check is { } on) { if (on) { Box(Blue, x + 6, y + 4, 11, 11); Pipe(White, 1.6f, x + 8.5f, y + 9.5f, x + 11, y + 12, x + 14.5f, y + 7); } else Frame(Mute, x + 6, y + 4, 11, 11, 1); tx = x + 24; }
        Text(s, tx, y + 10, Ink, 11, -1);
    }
    /// <summary>一个按钮；main 是蓝色主按钮，down 是正按着。</summary>
    public void Button(string s, float x, float y, float w, bool down = false, bool main = true)
    {
        using var r = Look.Round(new RectangleF(x, y, w, 22), 5); using var b = new SolidBrush(main ? down ? Look.BlueDark : Blue : down ? Look.BlueTint : White); _g.FillPath(b, r);
        if (!main) { using var p = new GPen(down ? Blue : Gray); _g.DrawPath(p, r); } Text(s, x + w / 2, y + 11, main ? White : Ink);
    }
    /// <summary>鼠标点击的圈：at 是点下去的时刻。</summary>
    public void Click(float t, float at, float x, float y) { float p = (t - at) / 0.13f; if (p <= 0 || p >= 1) return; using var pen = new GPen(Color.FromArgb((int)(255 * (1 - p)), Blue), 2.5f); float r = 4 + p * 14; _g.DrawEllipse(pen, x - r, y - r, r * 2, r * 2); }
    /// <summary>鼠标：每三个数是 时刻、x、y，中间平滑移动，到了就停。</summary>
    public void Mouse(float t, params float[] keys)
    {
        float x = keys[1], y = keys[2];
        for (int i = 3; i + 2 < keys.Length; i += 3) { float k = Ease(t, keys[i - 3], keys[i]); x += (keys[i + 1] - x) * k; y += (keys[i + 2] - y) * k; }
        var a = new[] { new PointF(x, y), new PointF(x, y + 15), new PointF(x + 4, y + 11.5f), new PointF(x + 7, y + 17.5f), new PointF(x + 9.7f, y + 16.2f), new PointF(x + 6.6f, y + 10.5f), new PointF(x + 11.5f, y + 10.5f) };
        using var b = new SolidBrush(Ink); using var p = new GPen(White, 1.3f); _g.FillPolygon(b, a); _g.DrawPolygon(p, a);
    }
    /// <summary>做成了：右上角的蓝勾，从 at 开始出现。</summary>
    public void Done(float t, float at = 0.86f) { float k = Ease(t, at, at + 0.06f); if (k <= 0) return; Dot(Blue, 264, 15, 10 * k); if (k > 0.8f) Pipe(White, 2.2f, 259.5f, 15, 263, 18.5f, 269, 11.5f); }
}

/// <summary>会动的操作演示。自己轮播；Play(标题) 只放那一段，鼠标停在哪个按钮上就放哪段。一分钟没人看就停，不占电脑。</summary>
internal sealed class DemoBox : Control
{
    private readonly List<Clip> _clips; private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 50 };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew(); private int _i; private bool _held; private long _seen;
    /// <summary>出样图用：停在这一刻。</summary>
    public float? Still;
    public int Index { get => _i; set { _i = Math.Max(0, Math.Min(_clips.Count - 1, value)); _clock.Restart(); Wake(); Invalidate(); } }
    public Clip Current => _clips[_i];

    public DemoBox(IEnumerable<Clip> clips)
    {
        _clips = clips.ToList(); Width = 280; Height = 186; Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false);
        _timer.Tick += (_, _) =>
        {
            if (_clock.Elapsed.TotalSeconds >= Current.Seconds) { if (Environment.TickCount - _seen > 60000) { _timer.Stop(); return; } if (!_held) _i = (_i + 1) % _clips.Count; _clock.Restart(); }
            Invalidate();
        };
    }
    /// <summary>只放这一段；给 null 恢复轮播。</summary>
    public void Play(string? title)
    {
        int k = title == null ? -1 : _clips.FindIndex(c => c.Title == title); _held = k >= 0; Wake(); if (k >= 0 && k != _i) Index = k;
    }
    /// <summary>从现在这段接着轮播。</summary>
    public void Free() => _held = false;
    /// <summary>鼠标停在 c 上时放 title 这一段。</summary>
    public void Follow(Control c, string title) { c.MouseEnter += (_, _) => Play(title); c.MouseLeave += (_, _) => _held = false; }
    private void Wake() { _seen = Environment.TickCount; if (Visible && !IsDisposed) _timer.Start(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) Wake(); else _timer.Stop(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Wake(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); _held = false; Index = (_i + (e.X < Width / 4 ? _clips.Count - 1 : 1)) % _clips.Count; }
    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit; g.Clear(Parent?.BackColor ?? Color.White);
        using (var back = Look.Round(new RectangleF(0, 0, Width - 1, Height - 1), 8)) using (var fill = new SolidBrush(Look.Soft)) g.FillPath(fill, back);
        if (_clips.Count == 0) return;
        int line = Font.Height, foot = line * 3 + line / 2 + 10; float k = Math.Min(Width / (float)Stage.W, (Height - foot) / (float)Stage.H); if (k <= 0) return;
        float t = Still ?? Math.Min(1f, (float)(_clock.Elapsed.TotalSeconds / Math.Max(0.5, Current.Seconds - 0.7)));
        var st = g.Save(); g.TranslateTransform((Width - Stage.W * k) / 2, Math.Max(0, (Height - foot - Stage.H * k) / 2)); g.ScaleTransform(k, k);
        try { Current.Draw(new Stage(g), t); } catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException) { }
        g.Restore(st);
        using var bold = new Font(Font, FontStyle.Bold); int y = Height - foot;
        TextRenderer.DrawText(g, Current.Title, bold, new Rectangle(0, y, Width, line + 2), Look.Ink, Look.Soft, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, Current.Say, Font, new Rectangle(8, y + line + 3, Width - 16, line * 2 + 2), Look.Mute, Look.Soft, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak);
        if (_clips.Count < 2 || _clips.Count > 14) return;
        float u = line / 3f, x = Width / 2f - ((_clips.Count - 1) * u * 2 + u * 3) / 2;
        for (int i = 0; i < _clips.Count; i++) { float w = i == _i ? u * 3 : u; using var dot = Look.Round(new RectangleF(x, Height - u - 5, w, u), u / 2); using var fill = new SolidBrush(i == _i ? Look.Blue : Look.Line); g.FillPath(fill, dot); x += w + u; }
    }
}

/// <summary>「怎么用」窗口：左边挑功能，右边放动画。不挡住别的窗口。</summary>
internal static class HowTo
{
    public static void Show(string title, IReadOnlyList<Clip> clips, IWin32Window? owner = null)
    {
        var f = Make(title, clips); f.FormClosed += (_, _) => f.Dispose();
        if (owner is Control { IsDisposed: false } o) { f.Owner = o.FindForm(); f.StartPosition = FormStartPosition.CenterParent; f.Show(); } else f.Show(owner ?? Kit.Owner.Me);
    }
    /// <summary>「怎么用」按钮，点了开窗口。</summary>
    public static Button Button(string title, IReadOnlyList<Clip> clips) { var b = new Button { Text = "怎么用", Width = 64, Height = 30 }; b.Click += (_, _) => Show(title, clips, b); return Look.Link(b); }

    internal static Form Make(string title, IReadOnlyList<Clip> clips)
    {
        bool one = clips.Count < 2; int left = one ? 0 : 150, h = Math.Max(300, Math.Min(520, clips.Count * 30 + 24));
        var f = new Form { Text = title + " · 怎么用", Font = Ui.Font, FormBorderStyle = FormBorderStyle.FixedToolWindow, StartPosition = FormStartPosition.CenterScreen, ShowInTaskbar = false, KeyPreview = true, ClientSize = new Size(left + 444, h) };
        var box = new DemoBox(clips) { Left = left + 12, Top = 12, Width = 420, Height = h - 24 }; f.Controls.Add(box);
        if (!one)
        {
            var list = new ListBox { Left = 12, Top = 12, Width = left - 8, Height = h - 24, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 28, BorderStyle = BorderStyle.None }; foreach (var c in clips) list.Items.Add(c.Title);
            list.HandleCreated += (_, _) => list.ItemHeight = Math.Min(255, (int)(list.Font.Height * 1.75f));
            list.DrawItem += (_, e) => { if (e.Index < 0) return; bool on = (e.State & DrawItemState.Selected) != 0; using (var b = new SolidBrush(on ? Look.BlueTint : Color.White)) e.Graphics.FillRectangle(b, e.Bounds); TextRenderer.DrawText(e.Graphics, clips[e.Index].Title, e.Font, new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 8, e.Bounds.Height), on ? Look.Blue : Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis); };
            list.SelectedIndexChanged += (_, _) => { if (list.SelectedIndex >= 0) box.Play(clips[list.SelectedIndex].Title); }; f.Controls.Add(list); list.SelectedIndex = 0;
        }
        f.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
        Look.Apply(f); DpiFit.Apply(f); return f;
    }
}
