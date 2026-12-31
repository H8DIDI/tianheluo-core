using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace KaifaTools.Kit;

using GPen = System.Drawing.Pen; // Kit 里另有同名的 Pen

/// <summary>
/// 统一样式。全项目只用三种颜色：蓝、灰白（墨到白）、橙（只用于警告和删除）。
/// 窗口摆好控件后调一次 Look.Apply(form)（在 DpiFit.Apply 前面）；Ask、Menu、Sheet、Resident 已经内置。
/// Python 那边同样的一份在 python-src/_shared/look.py，改这里要一起改。
/// </summary>
internal static class Look
{
    public static readonly Color Blue = Color.FromArgb(0, 110, 220), BlueDark = Color.FromArgb(0, 92, 184), BlueTint = Color.FromArgb(230, 241, 252),
        Orange = Color.FromArgb(217, 101, 10), OrangeTint = Color.FromArgb(252, 239, 227),
        Ink = Color.FromArgb(29, 35, 43), Mute = Color.FromArgb(106, 116, 130), Line = Color.FromArgb(211, 217, 226), Soft = Color.FromArgb(244, 246, 249);

    private enum Kind { Plain, Main, Danger, Link }
    private sealed class State { public Kind Kind; public bool Hover, Down; }
    private static readonly ConditionalWeakTable<Button, State> Styled = new ConditionalWeakTable<Button, State>();

    /// <summary>主按钮：蓝底白字，一个窗口只留一个。</summary>
    public static Button Main(Button b) => Set(b, Kind.Main);
    /// <summary>删除、清空一类：橙色字和边。</summary>
    public static Button Danger(Button b) => Set(b, Kind.Danger);
    public static Button Plain(Button b) => Set(b, Kind.Plain);
    /// <summary>只有蓝字，没有边框，用在「设置」「怎么用」。</summary>
    public static Button Link(Button b) => Set(b, Kind.Link);

    /// <summary>给整个窗口上样式。已经用 Main、Danger、Link 指定过的按钮不变；没指定的，AcceptButton 当主按钮。</summary>
    public static void Apply(Form f)
    {
        f.BackColor = Color.White; f.ForeColor = Ink;
        Walk(f);
        if (f.AcceptButton is Button ok && Styled.TryGetValue(ok, out var s) && s.Kind == Kind.Plain) s.Kind = Kind.Main;
    }

    private static void Walk(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            switch (c)
            {
                case Button b: if (b.Image == null && !Styled.TryGetValue(b, out _)) Set(b, Guess(b)); break;
                case LinkLabel l: l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = Blue; break;
                case Label l: l.ForeColor = Three(l.ForeColor); break;
                case CheckBox or RadioButton: c.ForeColor = Three(c.ForeColor); break;
                case GroupBox g: g.ForeColor = Ink; g.Paint += Group; break;
                case DataGridView g: Grid(g); break;
                case ListView v: v.GridLines = false; v.BorderStyle = BorderStyle.FixedSingle; break;
                case ListBox l: l.BorderStyle = BorderStyle.FixedSingle; break;
            }
            if (c.HasChildren && c is not DataGridView) Walk(c);
        }
    }

    /// <summary>原来自己上过色的按钮：蓝的当主按钮，红橙的当删除。</summary>
    private static Kind Guess(Button b)
    {
        if (b.UseVisualStyleBackColor || b.BackColor.GetSaturation() < 0.3f || b.BackColor.GetBrightness() > 0.85f) return Kind.Plain;
        float h = b.BackColor.GetHue(); return h < 60 || h > 320 ? Kind.Danger : Kind.Main;
    }

    /// <summary>把别的颜色归到三种里：红黄归橙，绿蓝紫归蓝，灰归次要字。</summary>
    public static Color Three(Color c)
    {
        if (c.GetSaturation() < 0.25f || c.GetBrightness() is < 0.08f or > 0.97f) return c.GetBrightness() > 0.35f ? Mute : Ink;
        float h = c.GetHue(); return h < 70 || h > 320 ? Orange : Blue;
    }

    private static void Grid(DataGridView g)
    {
        g.BackgroundColor = Color.White; g.GridColor = Line; g.BorderStyle = BorderStyle.FixedSingle; g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        g.EnableHeadersVisualStyles = false; g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        g.ColumnHeadersDefaultCellStyle.BackColor = g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Soft; g.ColumnHeadersDefaultCellStyle.ForeColor = g.ColumnHeadersDefaultCellStyle.SelectionForeColor = Mute;
        g.DefaultCellStyle.SelectionBackColor = BlueTint; g.DefaultCellStyle.SelectionForeColor = Ink; g.DefaultCellStyle.ForeColor = Ink;
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        float d = Math.Max(1, Math.Min(radius * 2, Math.Min(r.Width, r.Height))); var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }

    private static void Group(object? sender, PaintEventArgs e)
    {
        var c = (GroupBox)sender!; var g = e.Graphics; g.Clear(c.Parent?.BackColor ?? Color.White); g.SmoothingMode = SmoothingMode.AntiAlias;
        int th = c.Font.Height; using var bold = new Font(c.Font, FontStyle.Bold); int tw = TextRenderer.MeasureText(c.Text, bold).Width;
        using (var path = Round(new RectangleF(0.5f, th / 2f, c.Width - 1.5f, c.Height - th / 2f - 1), th / 2f)) using (var pen = new GPen(Line)) g.DrawPath(pen, path);
        if (c.Text.Length == 0) return;
        using (var back = new SolidBrush(c.Parent?.BackColor ?? Color.White)) g.FillRectangle(back, th / 2, 0, tw, th + 1);
        TextRenderer.DrawText(g, c.Text, bold, new Point(th / 2, 0), Ink);
    }

    private static Button Set(Button b, Kind kind)
    {
        if (Styled.TryGetValue(b, out var old)) { old.Kind = kind; b.Invalidate(); return b; }
        var s = new State { Kind = kind }; Styled.Add(b, s);
        b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.UseVisualStyleBackColor = false; b.BackColor = Color.White; b.Cursor = Cursors.Hand;
        b.FlatAppearance.MouseOverBackColor = b.FlatAppearance.MouseDownBackColor = Color.White;
        b.MouseEnter += (_, _) => { s.Hover = true; b.Invalidate(); }; b.MouseLeave += (_, _) => { s.Hover = s.Down = false; b.Invalidate(); };
        b.MouseDown += (_, _) => { s.Down = true; b.Invalidate(); }; b.MouseUp += (_, _) => { s.Down = false; b.Invalidate(); };
        b.Paint += (_, e) => Draw(b, s, e.Graphics);
        return b;
    }

    private static void Draw(Button b, State s, Graphics g)
    {
        bool main = s.Kind == Kind.Main, on = b.Enabled; Color hue = s.Kind == Kind.Danger ? Orange : Blue;
        g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(b.Parent?.BackColor ?? Color.White);
        using var path = Round(new RectangleF(0.5f, 0.5f, b.Width - 1.5f, b.Height - 1.5f), Math.Min(b.Height / 4f, b.Font.Height / 2f));
        if (s.Kind != Kind.Link || s.Hover)
        {
            using var fill = new SolidBrush(!on ? Soft : main ? (s.Hover ? BlueDark : Blue) : s.Down || s.Hover ? (hue == Orange ? OrangeTint : BlueTint) : Color.White); g.FillPath(fill, path);
        }
        if (s.Kind is Kind.Plain or Kind.Danger) { using var pen = new GPen(on && (s.Hover || s.Kind == Kind.Danger) ? hue : Line); g.DrawPath(pen, path); }
        if (b.Focused && on && !main && s.Kind != Kind.Link) { using var pen = new GPen(hue); g.DrawPath(pen, path); }
        Color text = !on ? Color.FromArgb(160, 168, 180) : main ? Color.White : s.Kind == Kind.Plain ? Ink : hue;
        bool left = b.TextAlign is ContentAlignment.MiddleLeft or ContentAlignment.TopLeft or ContentAlignment.BottomLeft; int pad = left ? Math.Max(b.Padding.Left, s.Kind == Kind.Link ? 0 : 6) : 0;
        TextRenderer.DrawText(g, b.Text, b.Font, new Rectangle(pad, 0, b.Width - pad, b.Height), text, (left ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | (b.Text.Contains("\n") ? 0 : TextFormatFlags.SingleLine));
    }
}
