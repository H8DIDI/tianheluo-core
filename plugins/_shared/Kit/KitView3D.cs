using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KaifaTools.Kit;

/// <summary>三维预览框：左键转、右键移、滚轮缩放、双击复位。自己画，不依赖显卡和 WPF。</summary>
internal sealed class SceneBox : Control
{
    private Scene? _s; private V3 _t, _c; private double _dist = 1000, _yaw = -55, _pitch = 22, _size = 1000; private Point _last; private bool _keep; private Bitmap? _bmp; private string _err = "";
    public SceneBox() { DoubleBuffered = true; SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true); }

    /// <summary>换场景；转过视角后保持角度不变。</summary>
    public void Show(Scene s) { _s = s; _err = ""; if (!_keep) { Angle(s.View); Fit(); } else { V3 t = _t; double z = _size; var (a, b) = s.Bounds(); _size = Math.Max(1, (b - a).Len); _t = t + (a + b) * 0.5 - _c; _c = (a + b) * 0.5; _dist *= _size / z; } Redo(); }
    /// <summary>这组参数画不出来：留着上一次的图，盖一行说明。</summary>
    public void Fail(string why) { _err = why; Invalidate(); }
    public void Look(string v) { if (v == "iso" && _s != null && _s.View.StartsWith("iso")) v = _s.View; _keep = v != _s?.View; Angle(v); Fit(); Redo(); }
    private void Angle(string v) { (_yaw, _pitch) = Deg(v); }
    /// <summary>iso 轴测；iso-up 从低处往高处看（沿 +X 爬升的楼梯、梯板用）；iso-high 俯角大一些（坑槽用）。</summary>
    internal static (double Yaw, double Pitch) Deg(string v) => v switch { "front" => (-90.0, 3.0), "side" => (0.0, 3.0), "top" => (-90.0, 89.0), "iso-up" => (-125.0, 28.0), "iso-high" => (-55.0, 42.0), _ => (-55.0, 22.0) };
    private void Fit() { if (_s == null) return; var (a, b) = _s.Bounds(); _t = (a + b) * 0.5; _size = Math.Max(1, (b - a).Len); _c = _t; _dist = Render.Dist(_s, _t, Math.Max(4, ClientSize.Width), Math.Max(4, ClientSize.Height), _yaw, _pitch); }
    private void Redo() { _bmp?.Dispose(); _bmp = null; Invalidate(); }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        int w = ClientSize.Width, h = ClientSize.Height; if (w < 4 || h < 4) return;
        if (_s == null) { e.Graphics.Clear(Color.WhiteSmoke); }
        else
        {
            if (_bmp == null || _bmp.Width != w || _bmp.Height != h)
            {
                _bmp?.Dispose(); _bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb); var px = Render.Draw(_s, w, h, _t, _dist, _yaw, _pitch);
                var d = _bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb); try { for (int y = 0; y < h; y++) Marshal.Copy(px, y * w, IntPtr.Add(d.Scan0, y * d.Stride), w); } finally { _bmp.UnlockBits(d); }
            }
            e.Graphics.DrawImageUnscaled(_bmp, 0, 0);
        }
        if (_err.Length > 0) TextRenderer.DrawText(e.Graphics, _err, Font, new Rectangle(8, 8, w - 16, h - 16), Color.FromArgb(190, 60, 40), TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (!_keep) Fit(); Redo(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); _last = e.Location; }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); if (e.Button == MouseButtons.None) return; int dx = e.X - _last.X, dy = e.Y - _last.Y; _last = e.Location; if (dx == 0 && dy == 0) return;
        if (e.Button == MouseButtons.Left) { _yaw -= dx * 0.5; _pitch = Math.Max(-89, Math.Min(89, _pitch + dy * 0.5)); _keep = true; }
        else { double k = 2 * _dist * Render.Tan / Math.Max(1, Math.Min(Width, Height)), y = _yaw * Math.PI / 180, p = _pitch * Math.PI / 180; var rt = new V3(-Math.Sin(y), Math.Cos(y), 0); var up = new V3(-Math.Sin(p) * Math.Cos(y), -Math.Sin(p) * Math.Sin(y), Math.Cos(p)); _t = _t - rt * (dx * k) + up * (dy * k); }
        Redo();
    }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); _dist = Math.Max(_size * 0.05, Math.Min(_size * 20, _dist * Math.Pow(0.85, e.Delta / 120.0))); Redo(); }
    protected override void OnDoubleClick(EventArgs e) { base.OnDoubleClick(e); _keep = false; if (_s != null) Look(_s.View); }
    protected override void Dispose(bool disposing) { if (disposing) _bmp?.Dispose(); base.Dispose(disposing); }
}
