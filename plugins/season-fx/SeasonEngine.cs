using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace KaifaTools.SeasonFx;

/// <summary>
/// The transparent, click-through window that carries the animation. It is owned by Revit's main window
/// (so it stays with Revit and never floats over other programs) and never takes focus or mouse input.
/// </summary>
internal sealed class OverlayForm : Form
{
    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(-32000, -32000, 1, 1);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_NCHITTEST) { m.Result = (IntPtr)Native.HTTRANSPARENT; return; }
        if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }
}

/// <summary>
/// Runs the effect: finds the active view's drawing area with plain Win32 calls (no Revit API, so no
/// ExternalEvent and no model access), animates particles into an off-screen bitmap and pushes it to the overlay.
/// It never asks Revit to redraw anything, which is why a heavy model is not slowed down.
/// </summary>
public sealed class SeasonEngine : IDisposable
{
    private readonly IntPtr _main;
    private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer();
    private readonly SeasonRenderer _render = new SeasonRenderer();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private OverlayForm? _form;

    // off-screen surface (DIB section wrapped by a GDI+ Bitmap, reused every frame)
    private IntPtr _dc, _dib, _oldBmp, _bits;
    private Bitmap? _bmp;
    private Graphics? _g;
    private int _sw, _sh;

    private IntPtr _viewWnd;
    private long _lastSearchMs;
    private long _lastTickMs;
    private bool _shown;
    private int _errors;
    private double _costMs;     // moving average of one frame's work, in ms

    // 3D-view awareness: camera + scene come from the DirectContext3D server through the hub
    public WeatherHub Hub { get; } = new WeatherHub();
    private SceneMask? _mask;
    private System.Threading.Tasks.Task<SceneMask?>? _building;
    private string _title = "";
    private long _titleMs = -1000;
    private bool _is3D;
    public bool MaskActive => _render.MaskActive;
    /// <summary>For tests: pretend the active view is a 3D view.</summary>
    public bool Force3D { get; set; }

    public Season Season { get; private set; } = Season.Winter;
    public float Density { get; set; } = 1f;
    public bool HideOnSheets { get; set; } = true;
    public bool Running { get; private set; }
    /// <summary>Average work per frame in ms (simulate + draw + push to screen).</summary>
    public double FrameCostMs => _costMs;
    public int Fps => _timer.Interval <= 0 ? 0 : 1000 / _timer.Interval;
    public int ParticleCount => _render.Count;

    /// <summary>For tests: replaces the Revit view lookup with a fixed screen rectangle.</summary>
    public Func<Native.RECT?>? RectOverride { get; set; }
    public void SetFixedRect(int left, int top, int width, int height)
    {
        var r = new Native.RECT { Left = left, Top = top, Right = left + width, Bottom = top + height };
        RectOverride = () => r;
    }

    internal SeasonEngine(IntPtr revitMainWindow)
    {
        _main = revitMainWindow;
        _timer.Interval = 33;
        _timer.Tick += (_, _) => OnTick();
    }

    /// <summary>For tests and tools outside the plugin assembly.</summary>
    public static SeasonEngine ForWindow(IntPtr mainWindow) => new SeasonEngine(mainWindow);

    public void Start(Season season)
    {
        Season = season;
        _sw = _sh = 0;                      // forces the particles to be rebuilt on the next frame
        if (Running) return;
        _form ??= CreateOverlay();
        _lastTickMs = _clock.ElapsedMilliseconds;
        _errors = 0;
        Running = true;
        _timer.Start();
    }

    /// <summary>Set what is falling, how much, and the rain's lean (NaN = default). Starts the effect if it is not running.</summary>
    public void SetWeather(Season season, float density, float slant, float gustiness)
    {
        Density = density;
        _render.WindSlant = slant;
        _render.Gustiness = gustiness;
        Start(season);
    }

    /// <summary>Apply a changed density: rebuild the particles on the next frame.</summary>
    public void Rebuild() { _sw = _sh = 0; }

    public void Stop()
    {
        Running = false;
        DropMask();
        _timer.Stop();
        if (_form is not null && !_form.IsDisposed) { Native.ShowWindow(_form.Handle, Native.SW_HIDE); }
        _shown = false;
    }

    private OverlayForm CreateOverlay()
    {
        var f = new OverlayForm();
        if (_main != IntPtr.Zero) f.Show(new Owner(_main)); else f.Show();
        Native.ShowWindow(f.Handle, Native.SW_HIDE);
        return f;
    }

    private sealed class Owner : IWin32Window { public Owner(IntPtr h) { Handle = h; } public IntPtr Handle { get; } }

    // ───────────────────────── frame ─────────────────────────

    private static readonly Regex Is3DView = new Regex(@"(三维视图|3D View)\s*[:：]", RegexOptions.IgnoreCase);
    private static readonly Regex NotModelView = new Regex(@"(图纸|明细表|图例|Sheet|Schedule|Legend)\s*[:：]", RegexOptions.IgnoreCase);

    /// <summary>Source line for the satellite picture (Esri asks for it to stay visible); only while a 3D view is being drawn.</summary>
    public string Credit { get; set; } = "";
    public bool Mood { get => _render.Mood; set => _render.Mood = value; }
    private Font? _creditFont;

    private void DrawCredit(int w, int h)
    {
        if (Credit.Length == 0 || Hub.Map is null || !Is3DView.IsMatch(_title)) return;
        _creditFont ??= new Font("Microsoft YaHei UI", 8f);
        var sz = _g!.MeasureString(Credit, _creditFont);
        float x = w - sz.Width - 8, y = h - sz.Height - 6;
        using (var b = new SolidBrush(Color.FromArgb(110, 0, 0, 0))) _g.FillRectangle(b, x - 4, y - 1, sz.Width + 6, sz.Height + 2);
        _g.DrawString(Credit, _creditFont, Brushes.White, x, y);
    }

    private void OnTick()
    {
        if (!Running || _form is null || _form.IsDisposed) return;
        var sw = Stopwatch.StartNew();
        try
        {
            long now = _clock.ElapsedMilliseconds;
            float dt = (now - _lastTickMs) / 1000f; _lastTickMs = now;

            var rect = FindTarget(now);
            if (rect is null) { Hide(); return; }
            var r = rect.Value;
            Prepare(r.W, r.H);
            ManageMask(r.W, r.H);
            _render.Step(dt);
            _g!.Clear(Color.Transparent);
            _render.Draw(_g);
            DrawCredit(r.W, r.H);
            Push(r);
        }
        catch (Exception)
        {
            // Keep Revit safe: after repeated errors switch the effect off instead of retrying forever.
            if (++_errors >= 5) Stop();
        }
        finally
        {
            double ms = sw.Elapsed.TotalMilliseconds;
            _costMs = _costMs <= 0 ? ms : _costMs * 0.92 + ms * 0.08;
            Throttle();
        }
    }

    /// <summary>
    /// Keeps the depth mask in step with the camera: when the 3D view stops moving for a moment, the mask is rebuilt on a worker
    /// thread; while the camera moves, particles simply fall through the screen as in plain mode.
    /// </summary>
    private void ManageMask(int w, int h)
    {
        _render.DebugCells = Hub.Debug;
        var cam = Hub.Camera; var scene = Hub.Scene;
        bool usable = Hub.LandOn && (_is3D || Force3D) && cam is not null && scene is not null && scene.TopCount > 0 && cam.ViewId == scene.ViewId;
        if (!usable) { DropMask(); return; }
        if (_mask is not null && (!_mask.Cam.Same(cam) || !ReferenceEquals(_mask.Scene, scene))) DropMask();
        if (_building is not null && _building.IsCompleted)
        {
            var done = _building; _building = null;
            SceneMask? m = null;
            try { m = done.Result; } catch (Exception) { }
            if (m is not null && m.Cam.Same(Hub.Camera) && ReferenceEquals(m.Scene, Hub.Scene)) { _mask = m; _render.SetMask(m); }
        }
        if (_mask is null && _building is null && WeatherHub.SecondsSince(Hub.CameraChangedTicks) > 0.25)
        {
            int mw = Math.Max(80, Math.Min(360, w / 4)), mh = Math.Max(45, (int)Math.Round(mw * (double)h / w));
            var c = cam!; var sc = scene!;
            _building = System.Threading.Tasks.Task.Run(() => MaskBuilder.Build(sc, c, mw, mh));
        }
    }

    private void DropMask()
    {
        if (_mask is null) return;
        _mask = null; _render.SetMask(null);
    }

    /// <summary>Slower machine or huge view → fewer frames per second, so Revit's own UI always has the time it needs.</summary>
    private void Throttle()
    {
        int want = _costMs > 18 ? 100 : _costMs > 10 ? 50 : 33;
        if (want != _timer.Interval) _timer.Interval = want;
    }

    private void Hide()
    {
        if (_shown && _form is not null && !_form.IsDisposed) Native.ShowWindow(_form.Handle, Native.SW_HIDE);
        _shown = false;
    }

    private Native.RECT? FindTarget(long now)
    {
        if (RectOverride is not null) return RectOverride();
        if (_main == IntPtr.Zero || Native.IsIconic(_main) || !Native.IsWindowVisible(_main)) return null;

        if (now - _titleMs > 250)
        {
            _titleMs = now;
            var sb = new StringBuilder(512);
            Native.GetWindowText(_main, sb, sb.Capacity);
            _title = sb.ToString();
            _is3D = Is3DView.IsMatch(_title);
        }
        if (HideOnSheets && NotModelView.IsMatch(_title)) return null;

        if (_viewWnd == IntPtr.Zero || !Native.IsWindow(_viewWnd) || !Native.IsWindowVisible(_viewWnd) || now - _lastSearchMs > 1500)
        {
            _lastSearchMs = now;
            _viewWnd = FindViewWindow(_main);
        }
        if (_viewWnd == IntPtr.Zero || !Native.GetWindowRect(_viewWnd, out var rc)) return null;
        return rc.W >= 200 && rc.H >= 150 ? rc : (Native.RECT?)null;
    }

    /// <summary>Revit draws each view in a child window whose class starts with "AfxFrameOrView"; take the biggest visible one.</summary>
    private static IntPtr FindViewWindow(IntPtr main)
    {
        IntPtr best = IntPtr.Zero; long bestArea = 0;
        var sb = new StringBuilder(64);
        Native.EnumChildWindows(main, (h, _) =>
        {
            if (!Native.IsWindowVisible(h)) return true;
            sb.Clear();
            Native.GetClassName(h, sb, 64);
            if (!sb.ToString().StartsWith("AfxFrameOrView", StringComparison.Ordinal)) return true;
            if (!Native.GetWindowRect(h, out var rc)) return true;
            long area = (long)rc.W * rc.H;
            if (area > bestArea) { bestArea = area; best = h; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    // ───────────────────────── surface ─────────────────────────

    private void Prepare(int w, int h)
    {
        if (w == _sw && h == _sh && _g is not null) return;
        FreeSurface();
        _sw = w; _sh = h;
        var bi = new Native.BITMAPINFO { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        _dc = Native.CreateCompatibleDC(IntPtr.Zero);
        _dib = Native.CreateDIBSection(_dc, ref bi, 0, out _bits, IntPtr.Zero, 0);
        _oldBmp = Native.SelectObject(_dc, _dib);
        _bmp = new Bitmap(w, h, w * 4, PixelFormat.Format32bppPArgb, _bits);
        _g = Graphics.FromImage(_bmp);
        float k = _form!.DeviceDpi / 96f;
        _render.Configure(Season, Density, w, h, k);
    }

    private void FreeSurface()
    {
        _g?.Dispose(); _g = null;
        _bmp?.Dispose(); _bmp = null;
        if (_dc != IntPtr.Zero)
        {
            if (_oldBmp != IntPtr.Zero) Native.SelectObject(_dc, _oldBmp);
            if (_dib != IntPtr.Zero) Native.DeleteObject(_dib);
            Native.DeleteDC(_dc);
        }
        _dc = _dib = _oldBmp = _bits = IntPtr.Zero;
    }

    private void Push(Native.RECT r)
    {
        var dst = new Native.POINT { X = r.Left, Y = r.Top };
        var size = new Native.SIZE { CX = _sw, CY = _sh };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
        Native.UpdateLayeredWindow(_form!.Handle, IntPtr.Zero, ref dst, ref size, _dc, ref src, 0, ref blend, Native.ULW_ALPHA);
        if (!_shown) { Native.ShowWindow(_form.Handle, Native.SW_SHOWNOACTIVATE); _shown = true; }
    }

    /// <summary>For tests: copy of the last frame.</summary>
    public Bitmap? SnapshotFrame() => _bmp is null ? null : new Bitmap(_bmp);

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
        FreeSurface();
        _render.Dispose();
        if (_form is not null && !_form.IsDisposed) _form.Close();
        _form = null;
    }
}
