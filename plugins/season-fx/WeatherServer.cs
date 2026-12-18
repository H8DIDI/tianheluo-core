using View = Autodesk.Revit.DB.View;
using Color = Autodesk.Revit.DB.Color;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.DirectContext3D;
using Autodesk.Revit.DB.ExternalService;

namespace KaifaTools.SeasonFx;

/// <summary>
/// DirectContext3D server. Draws, in 3D views only and without adding anything to the document:
///   · a satellite picture on the ground (one colour per vertex, static buffers, moved with a world transform),
///   · a thin snow / wet layer on upward-facing surfaces,
/// and copies the camera of every render into the hub so the overlay can place falling particles in the scene.
/// </summary>
internal sealed class WeatherServer : IDirectContext3DServer
{
    private const double Ft = 1 / 0.3048;
    private readonly Guid _id = Guid.NewGuid();
    private readonly WeatherHub _hub;

    private sealed class Chunk { public VertexBuffer Vb = null!; public IndexBuffer Ib = null!; public int Verts, Idx, Tris; }
    private readonly List<Chunk> _chunks = new List<Chunk>();      // snow / wet layer
    private SceneCache? _built;
    private double _builtOffset;
    private VertexFormat? _format;
    private EffectInstance? _effect;
    private Season _effectSeason = (Season)(-1);

    private readonly List<Chunk> _mapChunks = new List<Chunk>();   // satellite picture
    private MapMesh? _mapBuilt;
    private VertexFormat? _mapFormat;
    private EffectInstance? _mapEffect;

    public bool Enabled { get; set; }

    public WeatherServer(WeatherHub hub) { _hub = hub; }

    // ── IExternalServer ──
    public Guid GetServerId() => _id;
    public ExternalServiceId GetServiceId() => ExternalServices.BuiltInExternalServices.DirectContext3DService;
    public string GetName() => "THL 项目场景";
    public string GetVendorId() => "THL";
    public string GetDescription() => "Satellite picture, snow / wet layer (view-only, nothing is stored in the model).";

    // ── IDirectContext3DServer ──
    public string GetApplicationId() => "";
    public string GetSourceId() => "";
    public bool UsesHandles() => false;
    public bool CanExecute(View view) => Enabled && view is View3D;
    public bool UseInTransparentPass(View view) => _hub.Season != Season.Winter && _hub.Season != Season.None && _hub.CoverOn;

    public Outline GetBoundingBox(View view)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        void Add(double x, double y, double z)
        {
            if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
        }
        var sc = _hub.Scene;
        if (sc is not null && sc.TopCount > 0) { Add(sc.MinX, sc.MinY, sc.MinZ - 1); Add(sc.MaxX, sc.MaxY, sc.MaxZ + 1); }
        var m = _hub.Map;
        if (m is not null)
        {
            var tf = MapTransform();
            double h = m.SideMeters / 2 * Ft;
            foreach (var (cx, cy) in new[] { (-h, -h), (h, -h), (h, h), (-h, h) })
            {
                var p = tf.OfPoint(new XYZ(cx, cy, 0));
                Add(p.X, p.Y, p.Z - 1); Add(p.X, p.Y, p.Z + 1);
            }
        }
        if (minX > maxX) return new Outline(new XYZ(-1, -1, -1), new XYZ(1, 1, 1));
        return new Outline(new XYZ(minX, minY, minZ), new XYZ(maxX, maxY, maxZ));
    }

    private Transform MapTransform()
    {
        var rot = Transform.CreateRotation(XYZ.BasisZ, _hub.MapRot * Math.PI / 180.0);
        var move = Transform.CreateTranslation(new XYZ(_hub.MapE * Ft, _hub.MapN * Ft, _hub.MapZ * Ft));
        return move.Multiply(rot);
    }

    public void RenderScene(View view, DisplayStyle displayStyle)
    {
        try { RecordCamera(view); } catch (Exception) { }
        try { DrawMap(); } catch (Exception) { _mapChunks.Clear(); _mapBuilt = null; }
        DrawCover(view);
    }

    // ───────────── snow / wet layer ─────────────

    private void DrawCover(View view)
    {
        var scene = _hub.Scene;
        if (!Enabled || !_hub.CoverOn || _hub.Season == Season.None || scene is null || scene.TopCount == 0 || view.Id.V() != scene.ViewId) return;
        var season = _hub.Season;
        bool transparent = season != Season.Winter;
        if (DrawContext.IsTransparentPass() != transparent) return;

        double offset = season == Season.Winter ? 0.07 : 0.025;       // feet: snow reads as a thin layer, water just above the surface
        if (!ReferenceEquals(_built, scene) || Math.Abs(_builtOffset - offset) > 1e-9) BuildBuffers(scene, offset);
        if (_effect is null || _effectSeason != season) MakeEffect(season);

        foreach (var c in _chunks)
            DrawContext.FlushBuffer(c.Vb, c.Verts, c.Ib, c.Idx, _format!, _effect!, PrimitiveType.TriangleList, 0, c.Tris);
    }

    private void RecordCamera(View view)
    {
        var cam = DrawContext.GetCamera();
        var e = cam.EyePosition; var f = cam.ViewDirection; var u = cam.UpDirection;
        _hub.PushCamera(CameraSnap.Make(
            new[] { e.X, e.Y, e.Z }, new[] { f.X, f.Y, f.Z }, new[] { u.X, u.Y, u.Z },
            cam.ProjectionMethod == ProjectionMethod.Perspective,
            cam.TargetDistance, cam.HorizontalExtent, cam.VerticalExtent, cam.HorizontalOffset, cam.VerticalOffset,
            cam.NearDistance, cam.FarDistance, view.Id.V()));
    }

    private void MakeEffect(Season season)
    {
        _format = new VertexFormat(VertexFormatBits.PositionNormal);
        _effect = new EffectInstance(VertexFormatBits.PositionNormal);
        switch (season)
        {
            case Season.Winter:
                _effect.SetColor(new Color(246, 250, 255)); _effect.SetEmissiveColor(new Color(70, 78, 90)); _effect.SetTransparency(0);
                break;
            case Season.Summer:
                _effect.SetColor(new Color(70, 120, 190)); _effect.SetEmissiveColor(new Color(10, 20, 40)); _effect.SetTransparency(0.55);
                break;
            case Season.Spring:
            case Season.Drizzle:
                _effect.SetColor(new Color(110, 165, 205)); _effect.SetEmissiveColor(new Color(10, 24, 36)); _effect.SetTransparency(0.7);
                break;
            default:
                _effect.SetColor(new Color(205, 120, 40)); _effect.SetEmissiveColor(new Color(36, 20, 6)); _effect.SetTransparency(0.6);
                break;
        }
        _effectSeason = season;
    }

    private void BuildBuffers(SceneCache scene, double offset)
    {
        _chunks.Clear();
        const int perChunk = 18000;     // triangles per buffer (stays well under 65 535 vertices)
        int vsz = VertexPositionNormal.GetSizeInFloats();
        int isz = IndexTriangle.GetSizeInShortInts();
        var up = XYZ.BasisZ;
        for (int start = 0; start < scene.TopCount; start += perChunk)
        {
            int tris = Math.Min(perChunk, scene.TopCount - start);
            var c = new Chunk { Tris = tris, Verts = tris * 3, Idx = tris * isz };
            c.Vb = new VertexBuffer(c.Verts * vsz);
            c.Ib = new IndexBuffer(c.Idx);
            c.Vb.Map(c.Verts * vsz);
            var vs = c.Vb.GetVertexStreamPositionNormal();
            for (int t = 0; t < tris; t++)
            {
                int o = (start + t) * 9;
                for (int j = 0; j < 3; j++)
                    vs.AddVertex(new VertexPositionNormal(new XYZ(scene.OX + scene.Top[o + j * 3], scene.OY + scene.Top[o + j * 3 + 1], scene.OZ + scene.Top[o + j * 3 + 2] + offset), up));
            }
            c.Vb.Unmap();
            c.Ib.Map(c.Idx);
            var ix = c.Ib.GetIndexStreamTriangle();
            for (int t = 0; t < tris; t++) ix.AddTriangle(new IndexTriangle(t * 3, t * 3 + 1, t * 3 + 2));
            c.Ib.Unmap();
            _chunks.Add(c);
        }
        _built = scene; _builtOffset = offset;
    }

    // ───────────── satellite picture ─────────────

    private void DrawMap()
    {
        var m = _hub.Map;
        if (!Enabled || !_hub.MapOn || m is null || DrawContext.IsTransparentPass()) return;
        if (!ReferenceEquals(_mapBuilt, m)) BuildMap(m);
        DrawContext.SetWorldTransform(MapTransform());
        try
        {
            foreach (var c in _mapChunks)
                DrawContext.FlushBuffer(c.Vb, c.Verts, c.Ib, c.Idx, _mapFormat!, _mapEffect!, PrimitiveType.TriangleList, 0, c.Tris);
        }
        finally { DrawContext.SetWorldTransform(Transform.Identity); }
    }

    /// <summary>The picture is cut into blocks of at most 250 × 250 vertices (index buffers may be 16-bit); positions are in feet around the centre.</summary>
    private void BuildMap(MapMesh m)
    {
        _mapChunks.Clear();
        _mapFormat = new VertexFormat(VertexFormatBits.PositionColored);
        _mapEffect = new EffectInstance(VertexFormatBits.PositionColored);
        int vsz = VertexPositionColored.GetSizeInFloats();
        int isz = IndexTriangle.GetSizeInShortInts();
        int n = m.N; const int cells = 249;
        double sideFt = m.SideMeters * Ft;
        for (int j0 = 0; j0 < n - 1; j0 += cells)
            for (int i0 = 0; i0 < n - 1; i0 += cells)
            {
                int i1 = Math.Min(i0 + cells, n - 1), j1 = Math.Min(j0 + cells, n - 1);
                int w = i1 - i0 + 1, h = j1 - j0 + 1;
                var c = new Chunk { Verts = w * h, Tris = (w - 1) * (h - 1) * 2 };
                c.Idx = c.Tris * isz;
                c.Vb = new VertexBuffer(c.Verts * vsz);
                c.Ib = new IndexBuffer(c.Idx);
                c.Vb.Map(c.Verts * vsz);
                var vs = c.Vb.GetVertexStreamPositionColored();
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        int k = (j * n + i) * 3;
                        double x = (i / (double)(n - 1) - 0.5) * sideFt, y = (0.5 - j / (double)(n - 1)) * sideFt;
                        vs.AddVertex(new VertexPositionColored(new XYZ(x, y, 0), new ColorWithTransparency(m.Rgb[k], m.Rgb[k + 1], m.Rgb[k + 2], 0)));
                    }
                c.Vb.Unmap();
                c.Ib.Map(c.Idx);
                var ix = c.Ib.GetIndexStreamTriangle();
                for (int j = 0; j < h - 1; j++)
                    for (int i = 0; i < w - 1; i++)
                    {
                        int a = j * w + i, b = a + 1, cc = a + w, d = cc + 1;
                        ix.AddTriangle(new IndexTriangle(a, cc, b));
                        ix.AddTriangle(new IndexTriangle(b, cc, d));
                    }
                c.Ib.Unmap();
                _mapChunks.Add(c);
            }
        _mapBuilt = m;
    }

    public void Invalidate() { _chunks.Clear(); _built = null; _effect = null; }
}
