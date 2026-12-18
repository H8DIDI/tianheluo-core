using System.Drawing;
using System.Drawing.Imaging;
using System.Net.Http;
using System.Text.Json;

namespace KaifaTools.SeasonFx;

public sealed class Place
{
    public string Name = "", Detail = "";
    public double Lat, Lon;
    public override string ToString() => Detail.Length > 0 ? Name + " · " + Detail : Name;
}

/// <summary>Place-name search. Photon (OpenStreetMap data) first, Nominatim as backup; both are free and reachable from mainland China at the time of writing.</summary>
public static class GeoSearch
{
    private static readonly HttpClient Http = Make();
    private static HttpClient Make()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("THL-SeasonFx/0.4 (+https://tianheluo.com)");
        return c;
    }

    /// <summary>Accepts "30.99,103.64" directly (no network), otherwise searches by name.</summary>
    public static async System.Threading.Tasks.Task<List<Place>> SearchAsync(string text)
    {
        text = (text ?? "").Trim();
        if (TryCoordinates(text, out double la, out double lo))
            return new List<Place> { new Place { Name = "坐标", Detail = text, Lat = la, Lon = lo } };
        if (text.Length == 0) return new List<Place>();

        string err = "";
        try { var r = await Photon(text).ConfigureAwait(false); if (r.Count > 0) return r; }
        catch (Exception ex) { err = ex.Message; }
        try { var r = await Nominatim(text).ConfigureAwait(false); if (r.Count > 0) return r; }
        catch (Exception ex) { err = err.Length > 0 ? err + "；" + ex.Message : ex.Message; }
        if (err.Length > 0) throw new InvalidOperationException("地名搜索服务连不上（" + err + "）。可以直接填经纬度，如 30.99,103.64");
        return new List<Place>();
    }

    public static bool TryCoordinates(string text, out double lat, out double lon)
    {
        lat = lon = 0;
        var parts = text.Replace('，', ',').Replace(';', ',').Replace(' ', ',').Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lat)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out lon)
            && Math.Abs(lat) <= 90 && Math.Abs(lon) <= 180;
    }

    private static async System.Threading.Tasks.Task<List<Place>> Photon(string q)
    {
        string url = "https://photon.komoot.io/api/?limit=6&q=" + Uri.EscapeDataString(q);
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url).ConfigureAwait(false));
        var list = new List<Place>();
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var pr = f.GetProperty("properties");
            var c = f.GetProperty("geometry").GetProperty("coordinates");
            string S(string n) => pr.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            string name = S("name"); if (name.Length == 0) name = S("street");
            var det = new List<string>();
            foreach (var k in new[] { "district", "city", "county", "state", "country" }) { var v = S(k); if (v.Length > 0 && v != name && !det.Contains(v)) det.Add(v); }
            list.Add(new Place { Name = name, Detail = string.Join(", ", det), Lon = c[0].GetDouble(), Lat = c[1].GetDouble() });
        }
        return list;
    }

    private static async System.Threading.Tasks.Task<List<Place>> Nominatim(string q)
    {
        string url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=6&accept-language=zh&q=" + Uri.EscapeDataString(q);
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url).ConfigureAwait(false));
        var list = new List<Place>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            string disp = e.GetProperty("display_name").GetString() ?? "";
            int i = disp.IndexOf(',');
            list.Add(new Place
            {
                Name = i > 0 ? disp.Substring(0, i) : disp, Detail = i > 0 ? disp.Substring(i + 1).Trim() : "",
                Lat = double.Parse(e.GetProperty("lat").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                Lon = double.Parse(e.GetProperty("lon").GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            });
        }
        return list;
    }
}

/// <summary>A square piece of satellite imagery around a point. North is up; every pixel is MetersPerPx of ground.</summary>
public sealed class MapImage : IDisposable
{
    public Bitmap Bmp = null!;
    public double MetersPerPx, Lat0, Lon0;
    public int Zoom, Tiles;
    public string Credit = "";
    public double SideMeters => Bmp.Width * MetersPerPx;
    public void Dispose() => Bmp?.Dispose();
}

/// <summary>Esri World Imagery tiles: download (4–6 at a time), cache on disk, stitch and crop. Only the tiles of the requested square are fetched.</summary>
public static class MapTiles
{
    private const string UrlFmt = "https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{0}/{1}/{2}";
    public const string CreditText = "影像：Esri World Imagery（Esri, Maxar, Earthstar Geographics 等）";
    private static readonly HttpClient Http = Make();
    private static HttpClient Make()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("THL-SeasonFx/0.4 (+https://tianheluo.com)");
        return c;
    }

    public static string CacheDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tianheluo", "map-cache", "esri");

    public static double GroundRes(double lat, int z) => 156543.03392804097 * Math.Cos(lat * Math.PI / 180) / Math.Pow(2, z);
    private static double WorldX(double lon, int z) => (lon + 180) / 360 * Math.Pow(2, z) * 256;
    private static double WorldY(double lat, int z)
    {
        double r = lat * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(r) + 1 / Math.Cos(r)) / Math.PI) / 2 * Math.Pow(2, z) * 256;
    }

    /// <param name="radiusM">half of the side length, metres</param>
    /// <param name="maxPixels">image side limit; the zoom level is the highest one that fits</param>
    public static async System.Threading.Tasks.Task<MapImage> FetchAsync(double lat, double lon, double radiusM, int maxPixels, Action<string>? progress = null)
    {
        int z = 18;
        while (z > 12 && 2 * radiusM / GroundRes(lat, z) > maxPixels) z--;

        for (; z >= 12; z--)
        {
            var img = await TryZoom(lat, lon, radiusM, z, progress).ConfigureAwait(false);
            if (img is not null) return img;
            progress?.Invoke($"该区域 {z} 级影像不可用，改用更低一级…");
        }
        throw new InvalidOperationException("这个位置取不到影像（可能是网络，或这里没有影像数据）。");
    }

    /// <summary>A small overview around the place with the import square (red) and the place (cross) drawn on it, so the user can see where the map will be.</summary>
    public static async System.Threading.Tasks.Task<Bitmap> PreviewAsync(double lat, double lon, double sideM, int outW, int outH)
    {
        double viewSide = sideM * 2.2;                       // the red square fills about 45 % of the picture
        int z = (int)Math.Ceiling(Math.Log(156543.03392804097 * Math.Cos(lat * Math.PI / 180) / (viewSide / 520.0), 2));
        z = Math.Max(8, Math.Min(18, z));
        MapImage? img = null;
        for (; z >= 8 && img is null; z--) img = await TryZoom(lat, lon, viewSide / 2, z, null).ConfigureAwait(false);
        if (img is null) throw new InvalidOperationException("这里没有影像预览。");
        using (img)
        {
            var bmp = new Bitmap(outW, outH);
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.FromArgb(40, 40, 40));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            float k = Math.Min(outW / (float)img.Bmp.Width, outH / (float)img.Bmp.Height);
            float w = img.Bmp.Width * k, h = img.Bmp.Height * k, x0 = (outW - w) / 2, y0 = (outH - h) / 2;
            g.DrawImage(img.Bmp, x0, y0, w, h);
            float box = (float)(sideM / img.MetersPerPx) * k;
            float cx = outW / 2f, cy = outH / 2f;
            using (var fill = new SolidBrush(Color.FromArgb(10, 255, 60, 40))) g.FillRectangle(fill, cx - box / 2, cy - box / 2, box, box);
            using (var pen = new Pen(Color.FromArgb(235, 255, 70, 50), 2f)) g.DrawRectangle(pen, cx - box / 2, cy - box / 2, box, box);
            using (var cross = new Pen(Color.White, 1.5f)) { g.DrawLine(cross, cx - 7, cy, cx + 7, cy); g.DrawLine(cross, cx, cy - 7, cx, cy + 7); }
            using var f = new Font("Microsoft YaHei UI", 8f);
            string txt = $"红框 = 将导入的范围（{sideM:0} 米见方）";
            var sz = g.MeasureString(txt, f);
            using (var bg = new SolidBrush(Color.FromArgb(150, 0, 0, 0))) g.FillRectangle(bg, 4, outH - sz.Height - 6, sz.Width + 6, sz.Height + 2);
            g.DrawString(txt, f, Brushes.White, 7, outH - sz.Height - 5);
            string c2 = "Esri";
            var s2 = g.MeasureString(c2, f);
            g.DrawString(c2, f, Brushes.White, outW - s2.Width - 4, outH - s2.Height - 4);
            return bmp;
        }
    }

    private static async System.Threading.Tasks.Task<MapImage?> TryZoom(double lat, double lon, double radiusM, int z, Action<string>? progress)
    {
        double gr = GroundRes(lat, z);
        double half = radiusM / gr;
        double cx = WorldX(lon, z), cy = WorldY(lat, z);
        double x0 = Math.Round(cx - half), y0 = Math.Round(cy - half);     // whole pixels: no seams between tiles
        int side = (int)Math.Round(half * 2);
        int tx0 = (int)Math.Floor(x0 / 256), ty0 = (int)Math.Floor(y0 / 256), tx1 = (int)Math.Floor((x0 + side) / 256), ty1 = (int)Math.Floor((y0 + side) / 256);
        int total = (tx1 - tx0 + 1) * (ty1 - ty0 + 1);
        if (total > 160) throw new InvalidOperationException("范围太大（需要下载 " + total + " 块影像），请缩小范围或降低清晰度。");

        var bmp = new Bitmap(side, side, PixelFormat.Format24bppRgb);
        var lockObj = new object();
        int done = 0, bad = 0;
        using var sem = new System.Threading.SemaphoreSlim(6);
        var tasks = new List<System.Threading.Tasks.Task>();
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 40, 40));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    int X = tx, Y = ty;
                    tasks.Add(System.Threading.Tasks.Task.Run(async () =>
                    {
                        await sem.WaitAsync().ConfigureAwait(false);
                        try
                        {
                            using var tile = await GetTile(z, X, Y).ConfigureAwait(false);
                            if (tile is null || IsPlaceholder(tile)) { System.Threading.Interlocked.Increment(ref bad); return; }
                            lock (lockObj) g.DrawImage(tile, (int)(X * 256 - x0), (int)(Y * 256 - y0), 256, 256);
                        }
                        finally
                        {
                            sem.Release();
                            progress?.Invoke($"下载影像 {System.Threading.Interlocked.Increment(ref done)}/{total}");
                        }
                    }));
                }
            await System.Threading.Tasks.Task.WhenAll(tasks).ConfigureAwait(false);
        }
        // more than a quarter of the tiles missing → this zoom level does not exist here
        if (bad * 4 > total) { bmp.Dispose(); return null; }
        return new MapImage { Bmp = bmp, MetersPerPx = gr, Lat0 = lat, Lon0 = lon, Zoom = z, Tiles = total, Credit = CreditText };
    }

    public static async System.Threading.Tasks.Task<Bitmap?> GetTile(int z, int x, int y)
    {
        string path = System.IO.Path.Combine(CacheDir, z.ToString(), x.ToString(), y + ".jpg");
        byte[]? bytes = null;
        try { if (System.IO.File.Exists(path)) bytes = System.IO.File.ReadAllBytes(path); } catch (Exception) { }
        if (bytes is null)
        {
            Exception? last = null;
            for (int attempt = 0; attempt < 3 && bytes is null; attempt++)
            {
                try { bytes = await Http.GetByteArrayAsync(string.Format(UrlFmt, z, y, x)).ConfigureAwait(false); }
                catch (Exception ex) { last = ex; await System.Threading.Tasks.Task.Delay(400 * (attempt + 1)).ConfigureAwait(false); }
            }
            if (bytes is null) throw new InvalidOperationException("影像服务连不上：" + last?.Message);
            try { System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); System.IO.File.WriteAllBytes(path, bytes); } catch (Exception) { }
        }
        try { using var ms = new System.IO.MemoryStream(bytes); return new Bitmap(ms); }
        catch (Exception) { return null; }
    }

    /// <summary>The service answers "Map data not yet available" with a flat grey tile.</summary>
    public static bool IsPlaceholder(Bitmap t)
    {
        int same = 0, n = 0;
        for (int j = 1; j < 8; j++)
            for (int i = 1; i < 8; i++)
            {
                var c = t.GetPixel(i * t.Width / 8, j * t.Height / 8); n++;
                if (Math.Abs(c.R - c.G) < 6 && Math.Abs(c.G - c.B) < 6 && c.R > 185 && c.R < 220) same++;
            }
        return same >= n - 2;
    }
}

/// <summary>The image resampled to a vertex grid (one colour per vertex) for DirectContext3D. Positions are metres east/north of the centre.</summary>
public sealed class MapMesh
{
    public int N;                 // vertices per side
    public byte[] Rgb = new byte[0];
    public double SideMeters;
    public string Credit = "";
    public double Lat0, Lon0;
    public int Zoom;

    public static MapMesh FromImage(MapImage img, int grid)
    {
        int w = img.Bmp.Width, h = img.Bmp.Height;
        var px = new byte[w * h * 3];
        var bd = img.Bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var row = new byte[Math.Abs(bd.Stride)];
            for (int y = 0; y < h; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, w * 3);
                Buffer.BlockCopy(row, 0, px, y * w * 3, w * 3);     // BGR order
            }
        }
        finally { img.Bmp.UnlockBits(bd); }

        grid = Math.Max(16, Math.Min(grid, Math.Min(w, h)));
        var m = new MapMesh { N = grid, Rgb = new byte[grid * grid * 3], SideMeters = img.SideMeters, Credit = img.Credit, Lat0 = img.Lat0, Lon0 = img.Lon0, Zoom = img.Zoom };
        double sx = (w - 1) / (double)(grid - 1), sy = (h - 1) / (double)(grid - 1);
        for (int j = 0; j < grid; j++)
        {
            double fy = j * sy; int y0 = (int)fy, y1 = Math.Min(h - 1, y0 + 1); double ty = fy - y0;
            for (int i = 0; i < grid; i++)
            {
                double fx = i * sx; int x0 = (int)fx, x1 = Math.Min(w - 1, x0 + 1); double tx = fx - x0;
                for (int c = 0; c < 3; c++)
                {
                    double a = px[(y0 * w + x0) * 3 + c] * (1 - tx) + px[(y0 * w + x1) * 3 + c] * tx;
                    double b = px[(y1 * w + x0) * 3 + c] * (1 - tx) + px[(y1 * w + x1) * 3 + c] * tx;
                    m.Rgb[(j * grid + i) * 3 + (2 - c)] = (byte)(a * (1 - ty) + b * ty + 0.5);   // store as R,G,B
                }
            }
        }
        return m;
    }
}
