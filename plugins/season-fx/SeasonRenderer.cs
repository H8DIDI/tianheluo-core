using System.Drawing;
using System.Drawing.Drawing2D;

namespace KaifaTools.SeasonFx;

public enum Season { Spring, Summer, Autumn, Winter, Drizzle, None }

/// <summary>
/// Particle simulation and drawing for the four seasons. Pure System.Drawing: it only paints into a Graphics
/// handed to it, so it can be tested without Revit and never touches the model or the view.
/// Two modes: plain (particles fall through the screen) and mask mode (a depth map of the 3D view is known,
/// so every particle gets a depth, hides behind nearer geometry and lands on upward-facing surfaces with a splash / settling flake).
/// </summary>
public sealed class SeasonRenderer : IDisposable
{
    private enum Kind : byte { Snow, Rain, Petal, Leaf }

    private struct P
    {
        public float X, Y, Vx, Vy, S, Ph, Rot, Spin, Amp, Fr, Z, Land, LX, LY;
        public float D;          // depth feel 0 (far, small, faint) .. 1 (near, big, soft)
        public float Sl, DY;     // mask mode rain: lean and destination row
        public Kind Kind;
        public byte Shade;
        public bool Hidden;
    }

    private P[] _p = new P[0];
    private int _w, _h;
    private float _k = 1f, _t, _density = 1f;
    private Season _season;
    private SceneMask? _mask;
    private float _cellW = 1, _cellH = 1;
    private readonly Random _rng = new Random();

    private Brush[] _petal = new Brush[0], _leaf = new Brush[0];
    private Bitmap[] _flake = new Bitmap[0];
    private Pen[] _rainTail = new Pen[0], _rainHead = new Pen[0];
    private Pen? _rainGlint;
    private const int Levels = 6;
    private Pen? _leafVein, _ripple;
    private SolidBrush? _scratch;
    private GraphicsPath? _petalPath, _leafPath;

    public int Count => _p.Length;
    public bool MaskActive => _mask is not null;
    public bool DebugCells { get; set; }
    /// <summary>Rain lean from live wind (NaN = built-in default for the season).</summary>
    public float WindSlant { get; set; } = float.NaN;
    /// <summary>How strongly the wind comes in gusts (0 calm … 1 stormy).</summary>
    public float Gustiness { get; set; } = 0.35f;
    /// <summary>A faint grey / white veil over the view, like real rain or snowfall has (haze).</summary>
    public bool Mood { get; set; } = true;
    private float Gust => (0.6f * (float)Math.Sin(_t * 0.37) + 0.4f * (float)Math.Sin(_t * 0.93 + 1.3)) * Gustiness;

    /// <summary>density: 1 = default; the particle count also follows the view's pixel area.</summary>
    public void Configure(Season season, float density, int w, int h, float dpiScale)
    {
        _w = Math.Max(1, w); _h = Math.Max(1, h); _k = dpiScale < 0.5f ? 1f : dpiScale; _density = density;
        _season = season;
        if (_mask is not null) { _cellW = _w / (float)_mask.W; _cellH = _h / (float)_mask.H; }
        Rebuild();
    }

    /// <summary>Switch between plain and mask mode; the particles are rebuilt.</summary>
    public void SetMask(SceneMask? mask)
    {
        _mask = mask;
        if (_mask is not null) { _cellW = _w / (float)_mask.W; _cellH = _h / (float)_mask.H; }
        if (_w > 1) Rebuild();
    }

    private void Rebuild()
    {
        _t = 0;
        BuildTools();
        double mp = _w * (double)_h / 1e6;
        float density = _density;
        int Cap(double n) => (int)Math.Max(8, Math.Min(900, n * density));
        var list = new List<P>();
        void Add(int n, Kind kind) { for (int i = 0; i < n; i++) { var p = new P { Kind = kind }; Spawn(ref p, true); list.Add(p); } }
        switch (_season)
        {
            case Season.Winter: Add(Cap(mp * 210), Kind.Snow); break;
            case Season.Summer: Add(Cap(mp * 240), Kind.Rain); break;
            case Season.Spring: Add(Cap(mp * 45), Kind.Rain); Add(Cap(mp * 32), Kind.Petal); break;
            case Season.Drizzle: Add(Cap(mp * 70), Kind.Rain); break;
            case Season.None: break;
            case Season.Autumn: Add(Cap(mp * 30), Kind.Leaf); break;
        }
        _p = list.ToArray();
    }

    private float R() => (float)_rng.NextDouble();
    private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    private void Spawn(ref P p, bool anywhere)
    {
        p.Rot = R() * 6.2831f; p.Ph = R() * 6.2831f; p.Spin = 0; p.Amp = 0; p.Fr = 1; p.Shade = 0; p.Land = -1; p.Hidden = false; p.Z = 0;
        if (_mask is not null && _mask.TopCells.Length > 0) { SpawnMasked(ref p, anywhere); return; }

        float k = _k;
        switch (p.Kind)
        {
            case Kind.Snow:
            {
                float d = (float)Math.Pow(R(), 1.7);              // most flakes are far, a few are close
                p.D = d;
                p.S = (1.1f + d * 5.2f) * k;
                p.Vy = (26f + d * 110f + R() * 14f) * k;          // near flakes pass quicker (parallax)
                p.Vx = (R() - 0.5f) * 8f * k;
                p.Amp = (5f + R() * 14f + d * 10f) * k; p.Fr = 0.6f + R() * 1.4f;
                break;
            }
            case Kind.Rain:
            {
                bool drizzle = _season == Season.Spring || _season == Season.Drizzle;
                float d = (float)Math.Pow(R(), drizzle ? 1.2 : 0.8);
                p.D = d;
                p.S = (drizzle ? 8f + 12f * d : 12f + 30f * d) * k;
                p.Vy = (drizzle ? 480f + 380f * d : 700f + 900f * d) * k;
                float slant = float.IsNaN(WindSlant) ? (drizzle ? 0.08f : 0.18f) : WindSlant;
                p.Vx = -p.Vy * slant * (0.9f + 0.2f * R());
                p.Shade = 0;
                break;
            }
            case Kind.Petal:
                p.S = (5f + R() * 4f) * k; p.Vy = (28f + R() * 30f) * k; p.Vx = (10f + R() * 25f) * k;
                p.Spin = (R() - 0.5f) * 3.2f; p.Amp = (18f + R() * 30f) * k; p.Fr = 0.6f + R() * 0.9f;
                p.Shade = (byte)_rng.Next(_petal.Length);
                break;
            case Kind.Leaf:
                p.S = (9f + R() * 6f) * k; p.Vy = (55f + R() * 45f) * k; p.Vx = (R() - 0.3f) * 45f * k;
                p.Spin = (R() - 0.5f) * 3f; p.Amp = (30f + R() * 40f) * k; p.Fr = 0.5f + R() * 0.7f;
                p.Shade = (byte)_rng.Next(_leaf.Length);
                break;
        }
        float travel = p.Vx * (_h / Math.Max(1f, p.Vy));
        p.X = R() * (_w + Math.Abs(travel)) + (travel > 0 ? -travel : 0);
        p.Y = anywhere ? R() * _h : -(p.S * 2f + 10f) - R() * 40f;
    }

    /// <summary>Mask mode: pick a visible upward-facing spot as the particle's destination; its depth and screen speed follow from that.</summary>
    private void SpawnMasked(ref P p, bool anywhere)
    {
        var m = _mask!; float k = _k;
        int cell = m.TopCells[_rng.Next(m.TopCells.Length)];
        int cx = cell % m.W, cy = cell / m.W;
        float z = m.Depth[cell] * (1f + R() * 0.02f);
        p.Z = z; p.D = 0.5f; p.Sl = 0;
        float s = (float)m.Cam.PxPerUnit(z, _w);             // pixels per foot at that depth
        float down = (float)m.DownScale;
        float worldV, minV, size;
        switch (p.Kind)
        {
            case Kind.Snow:
                worldV = 3f + R() * 2.5f; minV = 22f * k;
                p.S = Clamp(0.30f * s * (0.7f + R() * 0.8f), 2.6f * k, 7f * k);
                p.D = Clamp((p.S / k - 2.6f) / 4.4f, 0f, 1f);
                p.Vx = 0; p.Amp = (3f + R() * 7f) * k; p.Fr = 0.7f + R() * 1.3f;
                break;
            case Kind.Rain:
            {
                bool drizzle = _season == Season.Spring || _season == Season.Drizzle;
                worldV = drizzle ? 50f : 80f + R() * 20f; minV = (drizzle ? 240f : 380f) * k;   // rain is sped up on purpose: true speed looks like it hangs in the air
                p.D = R();
                p.Sl = float.IsNaN(WindSlant) ? (drizzle ? 0.08f : 0.18f) : WindSlant;
                p.Vx = 0; p.S = 0;      // streak length set below from speed
                break;
            }
            case Kind.Petal:
                worldV = 2.5f + R() * 1.5f; minV = 20f * k;
                p.S = Clamp(0.22f * s, 3f * k, 8f * k); p.Vx = 0;
                p.Spin = (R() - 0.5f) * 3.2f; p.Amp = (4f + R() * 8f) * k; p.Fr = 0.6f + R() * 0.9f;
                p.Shade = (byte)_rng.Next(_petal.Length);
                break;
            default:
                worldV = 3.5f + R() * 2f; minV = 26f * k;
                p.S = Clamp(0.5f * s, 5f * k, 15f * k); p.Vx = 0;
                p.Spin = (R() - 0.5f) * 3f; p.Amp = (6f + R() * 12f) * k; p.Fr = 0.5f + R() * 0.7f;
                p.Shade = (byte)_rng.Next(_leaf.Length);
                break;
        }
        p.Vy = Clamp(worldV * s * down, minV, 1700f * k);
        if (p.Kind == Kind.Rain) p.S = Clamp(p.Vy * 0.05f, 9f * k, 46f * k);
        size = p.S;
        p.DY = (cy + 0.5f) * _cellH;
        p.X = (cx + R()) * _cellW;
        float destY = (cy + 0.5f) * _cellH;
        p.Y = anywhere ? -size * 2f + R() * (destY + size * 2f) : -(size * 2f + 8f) - R() * 30f;
    }

    private void Sample(float x, float y, out float d, out byte kind)
    {
        var m = _mask!;
        int cx = (int)(x / _cellW), cy = (int)(y / _cellH);
        if (x < 0 || y < 0 || cx >= m.W || cy >= m.H) { d = float.PositiveInfinity; kind = 0; return; }
        int i = cy * m.W + cx; d = m.Depth[i]; kind = m.Kind[i];
    }

    private static float Life(Kind k) => k == Kind.Rain ? 0.5f : k == Kind.Snow ? 1.7f : k == Kind.Petal ? 2.6f : 3.6f;

    public void Step(float dt)
    {
        if (dt > 0.1f) dt = 0.1f;
        _t += dt;
        if (_mask is null) { StepPlain(dt); return; }

        float margin = 30f * _k;
        for (int i = 0; i < _p.Length; i++)
        {
            ref P p = ref _p[i];
            if (p.Land >= 0)
            {
                p.Land += dt;
                if (p.Land > Life(p.Kind)) Spawn(ref p, false);
                continue;
            }
            float oldY = p.Y;
            p.Y += p.Vy * dt; p.Rot += p.Spin * dt;
            float dy = p.Y - oldY;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(dy) / Math.Max(1f, _cellH)));
            Sample(XAt(ref p, oldY), oldY, out float prevD, out byte prevK);
            bool landed = false;
            float d = prevD; byte kd = prevK;
            for (int s = 1; s <= steps; s++)
            {
                float y = oldY + dy * s / steps;
                float xs = XAt(ref p, y);
                Sample(xs, y, out d, out kd);
                if (kd == 1 && prevK == 1 && d <= p.Z * 1.03f && prevD > p.Z * 0.99f && prevD < d * 1.5f)
                {
                    p.Land = 0; p.LX = xs; p.LY = y; landed = true; break;
                }
                prevD = d; prevK = kd;
            }
            if (landed) continue;
            p.Hidden = (kd == 2 && d < p.Z * 0.97f) || (kd == 1 && d < p.Z * 0.92f);
            if (p.Y > _h + p.S * 3f + margin) Spawn(ref p, false);
        }
    }

    private float XAt(ref P p, float y)
        => p.X + (float)Math.Sin(_t * p.Fr + p.Ph) * p.Amp + (p.Kind == Kind.Rain ? (p.DY - y) * p.Sl : 0f);

    private void StepPlain(float dt)
    {
        float margin = 60f * _k, g = Gust;
        for (int i = 0; i < _p.Length; i++)
        {
            ref P p = ref _p[i];
            float lateral = p.Kind == Kind.Rain ? g * 0.10f * p.Vy : p.Kind == Kind.Snow ? g * 70f * _k * (0.35f + p.D) : g * 40f * _k;
            p.X += (p.Vx + lateral) * dt; p.Y += p.Vy * dt; p.Rot += p.Spin * dt;
            if (p.Y > _h + p.S * 3f + margin || p.X < -margin - p.Amp || p.X > _w + margin + p.Amp)
                Spawn(ref p, false);
        }
    }

    public void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (Mood) DrawHaze(g);
        if (_mask is not null && DebugCells) DrawDebug(g);
        float flat = _mask is null ? 0.5f : Math.Max(0.28f, (float)_mask.Pitch);
        float gust = Gust;
        // far-to-near order is not needed for these soft marks; draw in list order
        for (int i = 0; i < _p.Length; i++)
        {
            ref P p = ref _p[i];
            if (p.Hidden) continue;
            if (p.Land >= 0) { DrawLanded(g, ref p, flat); continue; }
            switch (p.Kind)
            {
                case Kind.Snow:
                {
                    float x = XAt(ref p, p.Y);
                    float r = p.S * (1.15f + 0.35f * p.D);
                    int lv = Math.Min(Levels - 1, (int)(p.D * Levels));
                    g.DrawImage(_flake[lv], x - r, p.Y - r, r * 2, r * 2);
                    break;
                }
                case Kind.Rain:
                {
                    float vx = _mask is null ? p.Vx + gust * 0.10f * p.Vy : -p.Vy * p.Sl;
                    float vl = (float)Math.Sqrt(vx * vx + p.Vy * p.Vy);
                    float dx = vx / vl * p.S, dy = p.Vy / vl * p.S;
                    float x = _mask is null ? p.X : XAt(ref p, p.Y);
                    int b = Math.Min(3, (int)(p.D * 4));
                    // the tail fades: a faint full-length line with a stronger head on top
                    g.DrawLine(_rainTail[b], x, p.Y, x - dx, p.Y - dy);
                    g.DrawLine(_rainHead[b], x, p.Y, x - dx * 0.45f, p.Y - dy * 0.45f);
                    if (b >= 2) g.DrawLine(_rainGlint!, x + _k, p.Y, x + _k - dx * 0.35f, p.Y - dy * 0.35f);
                    break;
                }
                default:
                    DrawFlake(g, ref p, p.X + (float)Math.Sin(_t * p.Fr + p.Ph) * p.Amp, p.Y, 1f, 0.35f + 0.65f * Math.Abs((float)Math.Cos(_t * (p.Kind == Kind.Leaf ? 1.6f : 2.2f) + p.Ph)), 255);
                    break;
            }
        }
    }

    /// <summary>Real rainfall / snowfall is never on a crystal-clear view: a thin veil, a little darker for rain and brighter for snow.</summary>
    private void DrawHaze(Graphics g)
    {
        int a; Color c;
        float d = Clamp(_density, 0.5f, 1.8f);
        switch (_season)
        {
            case Season.Summer: a = (int)(34 * d); c = Color.FromArgb(a, 96, 110, 128); break;
            case Season.Spring: case Season.Drizzle: a = (int)(20 * d); c = Color.FromArgb(a, 120, 134, 150); break;
            case Season.Winter: a = (int)(26 * d); c = Color.FromArgb(a, 226, 234, 246); break;
            default: return;
        }
        _scratch!.Color = c;
        g.FillRectangle(_scratch, 0, 0, _w, _h);
    }

    private void DrawFlake(Graphics g, ref P p, float x, float y, float sx, float flip, int alpha)
    {
        bool leaf = p.Kind == Kind.Leaf;
        g.TranslateTransform(x, y);
        g.RotateTransform(p.Rot * 57.2958f);
        g.ScaleTransform(p.S * sx, p.S * flip);
        Brush b = leaf ? _leaf[p.Shade] : _petal[p.Shade];
        if (alpha < 255 && b is SolidBrush sb)
        {
            _scratch!.Color = Color.FromArgb(Math.Max(0, Math.Min(255, sb.Color.A * alpha / 255)), sb.Color);
            b = _scratch;
        }
        g.FillPath(b, leaf ? _leafPath! : _petalPath!);
        if (leaf && alpha > 200) g.DrawLine(_leafVein!, 0f, -0.9f, 0f, 0.9f);
        g.ResetTransform();
    }

    /// <summary>A particle that has reached a surface: rain splashes as an expanding ripple, snow settles and fades, petals and leaves lie flat for a moment.</summary>
    private void DrawLanded(Graphics g, ref P p, float flat)
    {
        float life = Life(p.Kind), f = Math.Min(1f, p.Land / life);
        float k = _k;
        switch (p.Kind)
        {
            case Kind.Rain:
            {
                float r = (3f + 15f * f) * k * Clamp(p.S / (22f * k), 0.6f, 1.5f);
                int a = (int)(190 * (1 - f));
                _ripple!.Color = Color.FromArgb(Math.Max(0, a), 120, 165, 215);
                g.DrawEllipse(_ripple, p.LX - r, p.LY - r * flat, r * 2, r * 2 * flat);
                if (f > 0.15f) { float r2 = r * 0.55f; _ripple.Color = Color.FromArgb(Math.Max(0, a / 2), 150, 185, 225); g.DrawEllipse(_ripple, p.LX - r2, p.LY - r2 * flat, r2 * 2, r2 * 2 * flat); }
                if (f < 0.35f)    // tiny droplets thrown up at the moment of impact
                {
                    float h = (1 - Math.Abs(f / 0.35f * 2 - 1)) * 6f * k;
                    _scratch!.Color = Color.FromArgb((int)(170 * (1 - f)), 150, 190, 230);
                    g.FillEllipse(_scratch, p.LX - 5f * k - 1, p.LY - h - 1, 2.2f, 2.2f);
                    g.FillEllipse(_scratch, p.LX + 5f * k - 1, p.LY - h * 0.8f - 1, 2.2f, 2.2f);
                }
                break;
            }
            case Kind.Snow:
            {
                float r = Math.Max(1.4f * k, p.S * 0.9f);
                int a = (int)(235 * (1 - f * f));
                _scratch!.Color = Color.FromArgb(Math.Max(0, a), 246, 250, 255);
                g.FillEllipse(_scratch, p.LX - r, p.LY - r * flat, r * 2, r * 2 * flat);
                break;
            }
            default:
                DrawFlake(g, ref p, p.LX, p.LY, 1f, flat * 0.8f, (int)(255 * (1 - f * f)));
                break;
        }
    }

    private void DrawDebug(Graphics g)
    {
        var m = _mask!;
        _scratch!.Color = Color.FromArgb(70, 40, 190, 90);
        for (int i = 0; i < m.TopCells.Length; i += 5)
        {
            int c = m.TopCells[i];
            g.FillRectangle(_scratch, (c % m.W) * _cellW, (c / m.W) * _cellH, _cellW, _cellH);
        }
    }

    private void BuildTools()
    {
        DisposeTools();
        float k = _k;
        _flake = new Bitmap[Levels];
        for (int i = 0; i < Levels; i++) _flake[i] = SoftDisc(48, i / (float)(Levels - 1));
        _rainTail = new Pen[4]; _rainHead = new Pen[4];
        int[] ta = { 38, 62, 92, 120 }, ha = { 95, 135, 180, 220 };
        float[] w = { 0.8f, 1.1f, 1.5f, 2.0f };
        for (int i = 0; i < 4; i++)
        {
            _rainTail[i] = new Pen(Color.FromArgb(ta[i], 150, 166, 188), w[i] * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            _rainHead[i] = new Pen(Color.FromArgb(ha[i], 104, 124, 156), w[i] * k) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        }
        _rainGlint = new Pen(Color.FromArgb(120, 255, 255, 255), 0.8f * k);
        _ripple = new Pen(Color.FromArgb(180, 120, 165, 215), Math.Max(1f, 1.2f * k));
        _scratch = new SolidBrush(Color.White);
        _petal = new Brush[]
        {
            new SolidBrush(Color.FromArgb(225, 255, 176, 200)),
            new SolidBrush(Color.FromArgb(225, 255, 204, 218)),
            new SolidBrush(Color.FromArgb(225, 248, 150, 184)),
        };
        _leaf = new Brush[]
        {
            new SolidBrush(Color.FromArgb(235, 214, 96, 28)),
            new SolidBrush(Color.FromArgb(235, 232, 150, 24)),
            new SolidBrush(Color.FromArgb(235, 176, 52, 32)),
            new SolidBrush(Color.FromArgb(235, 204, 168, 36)),
        };
        _leafVein = new Pen(Color.FromArgb(120, 92, 40, 16), 0.12f);
        _petalPath = Shape(0.72f);
        _leafPath = Shape(0.5f);
    }

    /// <summary>A soft flake sprite. t = 0 far (small, crisp, bright) … 1 near (large, blurred, see-through) — depth of field.</summary>
    private static Bitmap SoftDisc(int size, float t)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float core = 0.95f - 0.6f * t;          // how much of the radius stays solid
        int alpha = (int)(250 - 120 * t);
        using var path = new GraphicsPath();
        path.AddEllipse(1, 1, size - 2, size - 2);
        using var br = new PathGradientBrush(path) { CenterPoint = new PointF(size / 2f, size / 2f) };
        var cb = new ColorBlend(4);
        // positions run from the rim (0) to the centre (1): faint blue-grey halo so white flakes also show on white
        cb.Positions = new[] { 0f, Math.Max(0.05f, 1f - core), Math.Min(0.95f, 1f - core * 0.55f), 1f };
        cb.Colors = new[]
        {
            Color.FromArgb(0, 176, 194, 222),
            Color.FromArgb((int)(alpha * 0.55f), 188, 204, 230),
            Color.FromArgb((int)(alpha * 0.90f), 226, 235, 249),
            Color.FromArgb(alpha, 242, 247, 255),
        };
        br.InterpolationColors = cb;
        g.FillPath(br, path);
        return bmp;
    }

    private static GraphicsPath Shape(float w)
    {
        var path = new GraphicsPath();
        path.AddBezier(0f, -1f, w * 1.5f, -0.6f, w * 1.2f, 0.6f, 0f, 1f);
        path.AddBezier(0f, 1f, -w * 1.2f, 0.6f, -w * 1.5f, -0.6f, 0f, -1f);
        path.CloseFigure();
        return path;
    }

    private void DisposeTools()
    {
        foreach (var b in _flake) b.Dispose();
        foreach (var b in _petal) b.Dispose();
        foreach (var b in _leaf) b.Dispose();
        foreach (var p in _rainTail) p.Dispose();
        foreach (var p in _rainHead) p.Dispose();
        _rainGlint?.Dispose(); _leafVein?.Dispose(); _petalPath?.Dispose(); _leafPath?.Dispose(); _ripple?.Dispose(); _scratch?.Dispose();
        _flake = new Bitmap[0]; _petal = new Brush[0]; _leaf = new Brush[0]; _rainTail = new Pen[0]; _rainHead = new Pen[0];
        _rainGlint = null; _leafVein = null; _petalPath = null; _leafPath = null; _ripple = null; _scratch = null;
    }

    public void Dispose() => DisposeTools();
}
