using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace KaifaTools.SeasonFx;

/// <summary>
/// A small slippy map (Esri World Imagery): drag to pan, wheel to zoom, click to choose a point.
/// The red square shows the area that will be imported around the chosen point.
/// </summary>
public sealed class MapView : Control
{
    private const int MinZ = 5, MaxZ = 18;
    private int _z = 12;
    private double _cx, _cy;                                    // centre in world pixels at zoom _z (256-px tiles)
    private readonly Dictionary<long, Bitmap> _cache = new Dictionary<long, Bitmap>();
    private readonly Queue<long> _order = new Queue<long>();
    private readonly HashSet<long> _pending = new HashSet<long>();
    private readonly Dictionary<long, int> _failedAt = new Dictionary<long, int>();
    private readonly System.Threading.SemaphoreSlim _sem = new System.Threading.SemaphoreSlim(6);
    private bool _drag, _moved; private Point _down; private double _dcx, _dcy;
    private string _error = "";
    private bool _disposed;

    public double? SelLat, SelLon;
    /// <summary>Side of the red import square, metres.</summary>
    public double SideMeters = 1000;
    public event Action<double, double>? Picked;

    public MapView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(222, 226, 232);
        Cursor = Cursors.Cross;
        SetView(30.66, 104.06, 11);
    }

    public double CenterLat => LatAt(_cy, _z);
    public double CenterLon => LonAt(_cx, _z);
    public int Zoom => _z;

    public void SetView(double lat, double lon, int zoom)
    {
        _z = Math.Max(MinZ, Math.Min(MaxZ, zoom));
        _cx = WX(lon, _z); _cy = WY(lat, _z);
        Invalidate();
    }

    public void Select(double lat, double lon) { SelLat = lat; SelLon = lon; Invalidate(); }

    // ── projection (Web Mercator, 256-px tiles) ──
    private static double WX(double lon, int z) => (lon + 180) / 360 * Math.Pow(2, z) * 256;
    private static double WY(double lat, int z)
    {
        double r = lat * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * Math.Pow(2, z) * 256;
    }
    private static double LonAt(double x, int z) => x / (Math.Pow(2, z) * 256) * 360 - 180;
    private static double LatAt(double y, int z)
    {
        double n = Math.PI - 2 * Math.PI * y / (Math.Pow(2, z) * 256);
        return 180 / Math.PI * Math.Atan(0.5 * (Math.Exp(n) - Math.Exp(-n)));
    }
    private static long Key(int z, int x, int y) => ((long)z << 56) | ((long)x << 28) | (long)y;

    // ── tiles ──
    private Bitmap? TileOrLoad(int z, int x, int y)
    {
        long k = Key(z, x, y);
        if (_cache.TryGetValue(k, out var b)) return b;
        if (_pending.Contains(k)) return null;
        if (_failedAt.TryGetValue(k, out int t) && Environment.TickCount - t < 6000) return null;
        _pending.Add(k);
        System.Threading.Tasks.Task.Run(async () =>
        {
            await _sem.WaitAsync().ConfigureAwait(false);
            Bitmap? bmp = null; string err = "";
            try { bmp = await MapTiles.GetTile(z, x, y).ConfigureAwait(false); if (bmp is not null && MapTiles.IsPlaceholder(bmp)) { bmp.Dispose(); bmp = null; err = ""; } }
            catch (Exception ex) { err = ex.Message; }
            finally { _sem.Release(); }
            if (_disposed || IsDisposed) { bmp?.Dispose(); return; }
            try
            {
                BeginInvoke(new Action(() =>
                {
                    _pending.Remove(k);
                    if (bmp is null) { _failedAt[k] = Environment.TickCount; if (err.Length > 0) _error = err; }
                    else
                    {
                        _error = "";
                        _cache[k] = bmp; _order.Enqueue(k);
                        while (_order.Count > 400) { var old = _order.Dequeue(); if (_cache.TryGetValue(old, out var ob)) { _cache.Remove(old); ob.Dispose(); } }
                    }
                    Invalidate();
                }));
            }
            catch (Exception) { bmp?.Dispose(); }
        });
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        int w = Width, h = Height;
        double x0 = _cx - w / 2.0, y0 = _cy - h / 2.0;
        int n = 1 << _z;
        int tx0 = (int)Math.Floor(x0 / 256), ty0 = (int)Math.Floor(y0 / 256), tx1 = (int)Math.Floor((x0 + w) / 256), ty1 = (int)Math.Floor((y0 + h) / 256);
        g.InterpolationMode = InterpolationMode.Bilinear;
        for (int ty = Math.Max(0, ty0); ty <= Math.Min(n - 1, ty1); ty++)
            for (int tx = Math.Max(0, tx0); tx <= Math.Min(n - 1, tx1); tx++)
            {
                float dx = (float)(tx * 256 - x0), dy = (float)(ty * 256 - y0);
                var tile = TileOrLoad(_z, tx, ty);
                if (tile is not null) { g.DrawImage(tile, (int)Math.Round(dx), (int)Math.Round(dy), 257, 257); continue; }
                // while the tile loads, show the coarser tile of the level above, enlarged
                if (_z > MinZ && _cache.TryGetValue(Key(_z - 1, tx / 2, ty / 2), out var parent))
                {
                    var src = new RectangleF((tx % 2) * 128, (ty % 2) * 128, 128, 128);
                    g.DrawImage(parent, new RectangleF(dx, dy, 256, 256), src, GraphicsUnit.Pixel);
                }
            }

        // the area that will be imported
        if (SelLat.HasValue && SelLon.HasValue)
        {
            double px = WX(SelLon.Value, _z) - x0, py = WY(SelLat.Value, _z) - y0;
            double res = 156543.03392804097 * Math.Cos(SelLat.Value * Math.PI / 180) / Math.Pow(2, _z);
            float box = (float)(SideMeters / res);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF((float)px - box / 2, (float)py - box / 2, box, box);
            using (var fill = new SolidBrush(Color.FromArgb(26, 255, 60, 40))) g.FillRectangle(fill, r);
            using (var pen = new Pen(Color.FromArgb(240, 255, 70, 50), 2f)) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            using (var halo = new Pen(Color.FromArgb(200, 0, 0, 0), 3.5f)) { g.DrawLine(halo, (float)px - 8, (float)py, (float)px + 8, (float)py); g.DrawLine(halo, (float)px, (float)py - 8, (float)px, (float)py + 8); }
            using (var cross = new Pen(Color.White, 1.6f)) { g.DrawLine(cross, (float)px - 8, (float)py, (float)px + 8, (float)py); g.DrawLine(cross, (float)px, (float)py - 8, (float)px, (float)py + 8); }
        }

        using var f = new Font("Microsoft YaHei UI", 8f);
        string note = _error.Length > 0 ? "影像加载失败：" + _error : (SelLat.HasValue ? $"红框 = 将导入的范围（{SideMeters:0} 米见方）" : "拖动平移，滚轮缩放，点一下选中心点");
        var sz = g.MeasureString(note, f);
        using (var bg = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(bg, 4, h - sz.Height - 6, sz.Width + 6, sz.Height + 2);
        g.DrawString(note, f, Brushes.White, 7, h - sz.Height - 5);
        string cr = "Esri World Imagery";
        var s2 = g.MeasureString(cr, f);
        using (var bg = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(bg, w - s2.Width - 8, h - s2.Height - 6, s2.Width + 6, s2.Height + 2);
        g.DrawString(cr, f, Brushes.White, w - s2.Width - 5, h - s2.Height - 5);
    }

    // ── mouse ──
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left) return;
        _drag = true; _moved = false; _down = e.Location; _dcx = _cx; _dcy = _cy;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_drag) return;
        int dx = e.X - _down.X, dy = e.Y - _down.Y;
        if (!_moved && Math.Abs(dx) + Math.Abs(dy) > 4) { _moved = true; Cursor = Cursors.SizeAll; }
        if (_moved) { _cx = _dcx - dx; _cy = _dcy - dy; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_drag) return;
        _drag = false; Cursor = Cursors.Cross;
        if (_moved) return;
        double x = _cx - Width / 2.0 + e.X, y = _cy - Height / 2.0 + e.Y;
        double lat = LatAt(y, _z), lon = LonAt(x, _z);
        SelLat = lat; SelLon = lon; Invalidate();
        Picked?.Invoke(lat, lon);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int nz = Math.Max(MinZ, Math.Min(MaxZ, _z + (e.Delta > 0 ? 1 : -1)));
        if (nz == _z) return;
        // keep the point under the cursor where it is
        double x = _cx - Width / 2.0 + e.X, y = _cy - Height / 2.0 + e.Y;
        double lat = LatAt(y, _z), lon = LonAt(x, _z);
        _z = nz;
        _cx = WX(lon, _z) - e.X + Width / 2.0; _cy = WY(lat, _z) - e.Y + Height / 2.0;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        if (disposing) { foreach (var b in _cache.Values) b.Dispose(); _cache.Clear(); }
        base.Dispose(disposing);
    }
}
