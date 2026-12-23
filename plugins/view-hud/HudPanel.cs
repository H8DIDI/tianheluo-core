using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using KaifaTools.Kit;
using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace KaifaTools.ViewHud;

/// <summary>浮在视图上的轴号和标高、光标坐标、多个视图一起缩放。</summary>
internal sealed class HudPanel : Resident
{
    public const string Id = "view-hud";
    private readonly CheckBox _grid = new CheckBox { Text = "视图边上显示轴号、标高（轴头拉出屏幕也看得到）", AutoSize = true, Checked = true }, _pos = new CheckBox { Text = "显示光标坐标和离最近轴线的距离", AutoSize = true, Checked = true }, _sync = new CheckBox { Text = "打开的平面、三维视图跟着当前视图移动", AutoSize = true }; private readonly Label _xy = new Label { AutoSize = false, Width = 380, Height = 84, Font = new Font("Consolas", 10F) }; private readonly System.Windows.Forms.Timer _t = new System.Windows.Forms.Timer { Interval = 250 }; private Overlay? _ov; private string _last = "", _sig = "";
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

    public HudPanel() : base(Id, "视图悬浮助手", 420, 220) { var f = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, Padding = new Padding(8), WrapContents = false }; f.Controls.AddRange(new System.Windows.Forms.Control[] { _grid, _pos, _sync, _xy }); Controls.Add(f); f.BringToFront(); _t.Tick += (_, _) => Safe(() => { if (Waiting == 0) Post(Beat); }); _t.Start(); FormClosed += (_, _) => { _t.Stop(); _t.Dispose(); _ov?.Close(); }; Status("平面、立面、剖面里有用。关掉这个窗口就全停了。"); }

    private void Beat(UIApplication app)
    {
        if (IsDisposed) return; var u = app.ActiveUIDocument; GetWindowThreadProcessId(GetForegroundWindow(), out uint pid); bool front = pid == System.Diagnostics.Process.GetCurrentProcess().Id; if (u is null || !front) { _ov?.Hide(); return; } var v = u.ActiveView; var uv = u.GetOpenUIViews().FirstOrDefault(x => x.ViewId == v.Id); if (uv is null) { _ov?.Hide(); return; } var r = uv.GetWindowRectangle(); var z = uv.GetZoomCorners(); int w = r.Right - r.Left, h = r.Bottom - r.Top; if (_sync.Checked) Sync(u, v, z); if (w < 50 || h < 50 || v is View3D or ViewSheet or ViewSchedule || v.ViewType is ViewType.Legend or ViewType.DraftingView) { _ov?.Hide(); _xy.Text = ""; return; }
        XYZ rx = v.RightDirection, uy = v.UpDirection; P2 F(XYZ p) => new P2(p.DotProduct(rx), p.DotProduct(uy)); P2 a = F(z[0]), b = F(z[1]), lo = new P2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y)), hi = new P2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)); double sx = w / Math.Max(1e-9, hi.X - lo.X), sy = h / Math.Max(1e-9, hi.Y - lo.Y); var lines = Datums(v, F); var c = Cursor.Position; P2 cur = new P2(lo.X + (c.X - r.Left) / sx, hi.Y - (c.Y - r.Top) / sy);
        if (_pos.Checked && c.X >= r.Left && c.X < r.Right && c.Y >= r.Top && c.Y < r.Bottom) { var near = lines.Where(l => l.A.X != l.B.X || l.A.Y != l.B.Y).Select(l => (l.N, D: HudMath.Side(cur, l.A, l.B), V: Math.Abs(l.A.X - l.B.X) < Math.Abs(l.A.Y - l.B.Y))).GroupBy(x => x.V).Select(g => g.OrderBy(x => Math.Abs(x.D)).First()).Select(x => $"{x.N} {Math.Abs(x.D) * K.Mm:0}"); if (v is ViewPlan) { XYZ p = rx * cur.X + uy * cur.Y; var q = u.Document.ActiveProjectLocation.GetProjectPosition(new XYZ(p.X, p.Y, 0)); _xy.Text = $"项目  X {p.X * K.Mm:0}  Y {p.Y * K.Mm:0}\r\n测量  E {q.EastWest * K.Mm / 1000:0.000}  N {q.NorthSouth * K.Mm / 1000:0.000}\r\n离轴线  {string.Join("   ", near)}"; } else _xy.Text = $"标高 {cur.Y * K.Mm / 1000:0.000} m（相对项目零点）\r\n离轴线、标高  {string.Join("   ", near)}"; }
        if (!_grid.Checked) { _ov?.Hide(); return; } string sig = $"{r.Left},{r.Top},{w},{h},{lo.X:0.###},{lo.Y:0.###},{hi.X:0.###},{lines.Count}"; if (_ov is null || _ov.IsDisposed) { _ov = new Overlay(); sig += "*"; } if (sig == _sig && _ov.Visible) return; _sig = sig; var tags = new List<(string, Point)>(); foreach (var l in lines) if (HudMath.Clip(l.A, l.B, lo, hi) is { } k) foreach (var p in new[] { k.A, k.B }) tags.Add((l.N, new Point((int)((p.X - lo.X) * sx), (int)((hi.Y - p.Y) * sy)))); _ov.Place(new Rectangle(r.Left, r.Top, w, h), tags);
    }
    /// <summary>视图里看得到的直轴线和标高，用视图里的那段再往两头延长，保证穿过屏幕边。</summary>
    private static List<(string N, P2 A, P2 B)> Datums(Autodesk.Revit.DB.View v, Func<XYZ, P2> f) { var r = new List<(string, P2, P2)>(); foreach (var e in new FilteredElementCollector(v.Document, v.Id).WherePasses(new LogicalOrFilter(new ElementClassFilter(typeof(Autodesk.Revit.DB.Grid)), new ElementClassFilter(typeof(Level)))).Cast<DatumPlane>()) { try { if (e.GetCurvesInView(DatumExtentType.ViewSpecific, v).FirstOrDefault() is not Line l) continue; r.Add((e.Name, f(l.GetEndPoint(0)), f(l.GetEndPoint(1)))); } catch (Autodesk.Revit.Exceptions.ApplicationException) { } } return r; }
    /// <summary>当前视图挪动后，让其他打开的平面和三维视图看同一块地方。</summary>
    private void Sync(UIDocument u, Autodesk.Revit.DB.View v, IList<XYZ> z)
    {
        if (v is not ViewPlan) return; string s = $"{v.Id.V()}:{z[0].X:0.#},{z[0].Y:0.#},{z[1].X:0.#},{z[1].Y:0.#}"; if (s == _last) return; _last = s; var c = (z[0] + z[1]) / 2; double w = z[0].DistanceTo(z[1]) / 2; foreach (var x in u.GetOpenUIViews()) { if (x.ViewId == v.Id || u.Document.GetElement(x.ViewId) is not Autodesk.Revit.DB.View o) continue; if (o is ViewPlan) x.ZoomAndCenterRectangle(z[0], z[1]); else if (o is View3D { IsPerspective: false }) { double lv = v.GenLevel?.ProjectElevation ?? 0; var m = new XYZ(c.X, c.Y, lv + 5); var q = (o.RightDirection + o.UpDirection) * (w * 0.7); x.ZoomAndCenterRectangle(m - q, m + q); } }
    }

    /// <summary>盖在视图上的透明窗口，不挡鼠标。</summary>
    private sealed class Overlay : System.Windows.Forms.Form
    {
        private List<(string T, Point P)> _tags = new List<(string, Point)>(); public Overlay() { FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; BackColor = System.Drawing.Color.Magenta; TransparencyKey = System.Drawing.Color.Magenta; DoubleBuffered = true; Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold); } protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x20 | 0x80 | 0x08000000 | 0x80000; return p; } }
        public void Place(Rectangle r, List<(string, Point)> t) { _tags = t; Bounds = r; if (!Visible) Show(Kit.Owner.Me); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.SingleBitPerPixelGridFit; var used = new List<Rectangle>(); foreach (var (t, p) in _tags) { var s = Size.Ceiling(g.MeasureString(t, Font)); int w = Math.Max(s.Width + 6, 24), h = s.Height + 4, x = Math.Max(2, Math.Min(ClientSize.Width - w - 2, p.X - w / 2)), y = Math.Max(2, Math.Min(ClientSize.Height - h - 2, p.Y - h / 2)); var r = new Rectangle(x, y, w, h); if (used.Any(q => q.IntersectsWith(r))) continue; used.Add(r); g.FillRectangle(Brushes.White, r); g.DrawRectangle(Pens.RoyalBlue, r); g.DrawString(t, Font, Brushes.RoyalBlue, x + (w - s.Width) / 2, y + 2); }
        }
    }
}
