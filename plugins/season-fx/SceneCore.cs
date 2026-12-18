using System.Diagnostics;

namespace KaifaTools.SeasonFx;

/// <summary>
/// Camera of the 3D view, copied out of DirectContext3D's DrawContext.GetCamera() while Revit renders.
/// Plain numbers only, so it can be used from any thread and tested without Revit.
/// Projection follows Revit's definition: extents are measured on the plane at TargetDistance.
/// </summary>
public sealed class CameraSnap
{
    public double Ex, Ey, Ez, Fx, Fy, Fz, Ux, Uy, Uz, Rx, Ry, Rz;
    public bool Persp;
    public double T = 1, HExt = 1, VExt = 1, HOff, VOff, Near = 0.1, Far = 1e6;
    public long ViewId;

    public static CameraSnap Make(double[] eye, double[] fwd, double[] up, bool persp, double target, double hExt, double vExt, double hOff, double vOff, double near, double far, long viewId)
    {
        var c = new CameraSnap { Ex = eye[0], Ey = eye[1], Ez = eye[2], Persp = persp, T = target, HExt = hExt, VExt = vExt, HOff = hOff, VOff = vOff, Near = near, Far = far, ViewId = viewId };
        Norm(fwd, out c.Fx, out c.Fy, out c.Fz);
        Norm(up, out c.Ux, out c.Uy, out c.Uz);
        // right = forward x up
        double rx = c.Fy * c.Uz - c.Fz * c.Uy, ry = c.Fz * c.Ux - c.Fx * c.Uz, rz = c.Fx * c.Uy - c.Fy * c.Ux;
        Norm(new[] { rx, ry, rz }, out c.Rx, out c.Ry, out c.Rz);
        // make up exactly perpendicular
        double ux = c.Ry * c.Fz - c.Rz * c.Fy, uy = c.Rz * c.Fx - c.Rx * c.Fz, uz = c.Rx * c.Fy - c.Ry * c.Fx;
        Norm(new[] { ux, uy, uz }, out c.Ux, out c.Uy, out c.Uz);
        return c;
    }

    private static void Norm(double[] v, out double x, out double y, out double z)
    {
        double l = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
        if (l < 1e-12) l = 1;
        x = v[0] / l; y = v[1] / l; z = v[2] / l;
    }

    public bool Same(CameraSnap? o)
    {
        if (o is null) return false;
        double s = Math.Max(1e-3, Math.Abs(T) * 1e-5);
        return o.ViewId == ViewId && o.Persp == Persp
            && Math.Abs(o.Ex - Ex) < s && Math.Abs(o.Ey - Ey) < s && Math.Abs(o.Ez - Ez) < s
            && Math.Abs(o.Fx - Fx) < 1e-6 && Math.Abs(o.Fy - Fy) < 1e-6 && Math.Abs(o.Fz - Fz) < 1e-6
            && Math.Abs(o.HExt - HExt) < s && Math.Abs(o.VExt - VExt) < s
            && Math.Abs(o.HOff - HOff) < s && Math.Abs(o.VOff - VOff) < s;
    }

    /// <summary>World point → normalized view coordinates (u right, v down, both 0..1 inside the view) and depth along the view direction.</summary>
    public bool Project(double x, double y, double z, out double u, out double v, out double depth)
    {
        double dx = x - Ex, dy = y - Ey, dz = z - Ez;
        depth = dx * Fx + dy * Fy + dz * Fz;
        u = v = 0;
        if (depth <= 1e-6) return false;
        ToView(dx * Rx + dy * Ry + dz * Rz, dx * Ux + dy * Uy + dz * Uz, depth, out u, out v);
        return true;
    }

    public void ToView(double px, double py, double depth, out double u, out double v)
    {
        double sx = px, sy = py;
        if (Persp) { double k = T / depth; sx *= k; sy *= k; }
        u = (sx - HOff) / HExt + 0.5;
        v = 0.5 - (sy - VOff) / VExt;
    }

    /// <summary>Pixels per model unit at the given depth, for a view that is widthPx wide.</summary>
    public double PxPerUnit(double depth, double widthPx) => Persp ? widthPx * T / (HExt * depth) : widthPx / HExt;

    /// <summary>Approx. world height of the point seen at (u,v) when it is `depth` away along the view direction.</summary>
    public double HeightAt(double u, double v, double depth)
    {
        double a = (u - 0.5) * HExt + HOff, b = (0.5 - v) * VExt + VOff;
        if (Persp) { double k = depth / T; a *= k; b *= k; }
        return Ez + depth * Fz + a * Rz + b * Uz;
    }
}

/// <summary>Upward-facing ("top") and blocking triangles of the 3D view, read once from the model. Coordinates are relative to (OX,OY,OZ).</summary>
public sealed class SceneCache
{
    public long ViewId;
    public double OX, OY, OZ;
    public float[] Top = new float[0];      // 9 floats per triangle
    public int TopCount;
    public float[] Block = new float[0];
    public int BlockCount;
    public bool Truncated;
    public string Summary = "";
    public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
}

/// <summary>Low-resolution depth map of the scene as seen from one camera.</summary>
public sealed class SceneMask
{
    public int W, H;
    public float[] Depth = new float[0];
    public byte[] Kind = new byte[0];        // 0 sky, 1 upward-facing surface, 2 blocking surface
    public int[] TopCells = new int[0];
    public CameraSnap Cam = null!;
    public SceneCache Scene = null!;
    public double DownScale;                  // how much of a world-vertical fall shows up as screen-vertical motion
    public double Pitch;                      // |forward.z|
}

public static class MaskBuilder
{
    /// <summary>Software-rasterises the scene into a (mw × mh) depth/kind buffer. Returns null when the view looks (almost) straight down or up.</summary>
    public static SceneMask? Build(SceneCache scene, CameraSnap cam, int mw, int mh)
    {
        double pitch = Math.Abs(cam.Fz);
        if (pitch > 0.94) return null;
        var depth = new float[mw * mh];
        var kind = new byte[mw * mh];
        for (int i = 0; i < depth.Length; i++) depth[i] = float.PositiveInfinity;
        double near = Math.Max(0.2, cam.Near);

        Raster(scene.Top, scene.TopCount, 1);
        Raster(scene.Block, scene.BlockCount, 2);

        var cells = new List<int>();
        for (int i = 0; i < kind.Length; i++) if (kind[i] == 1) cells.Add(i);
        if (cells.Count > 24000) { var sub = new List<int>(24000); double step = cells.Count / 24000.0; for (double k = 0; k < cells.Count; k += step) sub.Add(cells[(int)k]); cells = sub; }

        return new SceneMask
        {
            W = mw, H = mh, Depth = depth, Kind = kind, TopCells = cells.ToArray(), Cam = cam, Scene = scene,
            DownScale = Math.Sqrt(Math.Max(0.05, 1 - cam.Fz * cam.Fz)), Pitch = pitch,
        };

        void Raster(float[] tri, int count, byte k)
        {
            var px = new double[8]; var py = new double[8]; var iz = new double[8];
            var cx = new double[4]; var cy = new double[4]; var cz = new double[4];
            for (int t = 0; t < count; t++)
            {
                int o = t * 9;
                for (int j = 0; j < 3; j++)
                {
                    double dx = scene.OX + tri[o + j * 3] - cam.Ex, dy = scene.OY + tri[o + j * 3 + 1] - cam.Ey, dz = scene.OZ + tri[o + j * 3 + 2] - cam.Ez;
                    cz[j] = dx * cam.Fx + dy * cam.Fy + dz * cam.Fz;
                    cx[j] = dx * cam.Rx + dy * cam.Ry + dz * cam.Rz;
                    cy[j] = dx * cam.Ux + dy * cam.Uy + dz * cam.Uz;
                }
                // clip against the near plane (Sutherland-Hodgman, triangle → up to 4 vertices)
                int n = 0;
                var qx = new double[4]; var qy = new double[4]; var qz = new double[4];
                for (int j = 0; j < 3; j++)
                {
                    int m = (j + 1) % 3;
                    bool ain = cz[j] >= near, bin = cz[m] >= near;
                    if (ain) { qx[n] = cx[j]; qy[n] = cy[j]; qz[n] = cz[j]; n++; }
                    if (ain != bin)
                    {
                        double f = (near - cz[j]) / (cz[m] - cz[j]);
                        qx[n] = cx[j] + (cx[m] - cx[j]) * f; qy[n] = cy[j] + (cy[m] - cy[j]) * f; qz[n] = near; n++;
                    }
                }
                if (n < 3) continue;
                for (int j = 0; j < n; j++)
                {
                    cam.ToView(qx[j], qy[j], qz[j], out double u, out double v);
                    px[j] = u * mw; py[j] = v * mh; iz[j] = 1.0 / qz[j];
                }
                for (int j = 1; j + 1 < n; j++) Tri(px[0], py[0], iz[0], px[j], py[j], iz[j], px[j + 1], py[j + 1], iz[j + 1], k);
            }
        }

        void Tri(double x0, double y0, double z0, double x1, double y1, double z1, double x2, double y2, double z2, byte k)
        {
            double minX = Math.Min(x0, Math.Min(x1, x2)), maxX = Math.Max(x0, Math.Max(x1, x2));
            double minY = Math.Min(y0, Math.Min(y1, y2)), maxY = Math.Max(y0, Math.Max(y1, y2));
            int ix0 = Math.Max(0, (int)Math.Floor(minX)), ix1 = Math.Min(mw - 1, (int)Math.Ceiling(maxX));
            int iy0 = Math.Max(0, (int)Math.Floor(minY)), iy1 = Math.Min(mh - 1, (int)Math.Ceiling(maxY));
            if (ix0 > ix1 || iy0 > iy1) return;
            double area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
            if (Math.Abs(area) < 1e-9) return;
            double inv = 1.0 / area;
            for (int y = iy0; y <= iy1; y++)
            {
                double sy = y + 0.5;
                for (int x = ix0; x <= ix1; x++)
                {
                    double sx = x + 0.5;
                    double w0 = ((x1 - sx) * (y2 - sy) - (x2 - sx) * (y1 - sy)) * inv;
                    double w1 = ((x2 - sx) * (y0 - sy) - (x0 - sx) * (y2 - sy)) * inv;
                    double w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    double izv = w0 * z0 + w1 * z1 + w2 * z2;
                    if (izv <= 0) continue;
                    float d = (float)(1.0 / izv);
                    int idx = y * mw + x;
                    if (d < depth[idx]) { depth[idx] = d; kind[idx] = k; }
                }
            }
        }
    }
}

/// <summary>Shared state between the DirectContext3D server (writes the camera), the overlay engine (reads it) and the panel.</summary>
public sealed class WeatherHub
{
    private long _changed = Stopwatch.GetTimestamp();
    public volatile CameraSnap? Camera;
    public volatile SceneCache? Scene;
    public volatile string Status = "";
    public bool CoverOn = true;      // draw snow / wet layer on top faces (DirectContext3D)
    public bool LandOn = true;       // rain and snow land on elements (screen mask)
    public bool Debug;
    public Season Season = Season.Winter;
    public long RenderCount;

    // satellite map layer (display only)
    public volatile MapMesh? Map;
    public bool MapOn = true;
    public double MapE, MapN, MapRot, MapZ;     // metres east / north of the model origin, degrees, metres of elevation

    public long CameraChangedTicks => Interlocked.Read(ref _changed);

    public void PushCamera(CameraSnap c)
    {
        var o = Camera;
        if (o is null || !o.Same(c)) Interlocked.Exchange(ref _changed, Stopwatch.GetTimestamp());
        Camera = c;
        Interlocked.Increment(ref RenderCount);
    }

    public static double SecondsSince(long ticks) => (Stopwatch.GetTimestamp() - ticks) / (double)Stopwatch.Frequency;
}
