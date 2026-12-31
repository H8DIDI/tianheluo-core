using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace THL.Host;

/// <summary>
/// 图标工厂：品牌 Logo（THL）和每个插件的图标（IconSet 里的线条图形，没有的画一个字）。全部运行时绘制。
/// </summary>
public static class Icons
{
    // 整个项目只用三种颜色：蓝、灰白（墨到浅灰）、橙（只用于删除、打断和警告）
    const string Blue = "#006EDC", BlueOnDark = "#3B9BFF", Orange = "#D9650A", Ink = "#1D232B", InkOnDark = "#E6E9EE";

    /// <summary>功能区是不是深色。Revit 2024 起才有深色界面（更早的版本接口会报 Dark，界面却是浅的）。</summary>
    public static bool RibbonDark => _ribbonDark ??= ReadTheme();
    static bool? _ribbonDark;
    static bool ReadTheme()
    {
        try
        {
            var api = typeof(Autodesk.Revit.UI.UIApplication).Assembly;
            if ((api.GetName().Version?.Major ?? 0) < 24) return false;
            var current = api.GetType("Autodesk.Revit.UI.UIThemeManager")?.GetProperty("CurrentTheme")?.GetValue(null);
            return current?.ToString() == "Dark";
        }
        catch { return false; }
    }

    static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>
    /// 品牌 Logo：天河一滴水 × 0.618 黄金螺线（与网站 tianheluo-web/tools/make_logo.py 同一方程）。
    /// 16–32 px 用小尺寸版（纯色水珠 + 加粗螺线），64 px 用主图版（渐变水珠 + 细螺线）。
    /// </summary>
    public static BitmapSource Logo(int px) => DrawLogo(px, small: px < 48);

    static BitmapSource DrawLogo(int px, bool small)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 512.0, px / 512.0));   // 在 512×512 坐标里画
            Brush fill = small
                ? new SolidColorBrush(C("#1668DC"))
                : new LinearGradientBrush(C("#3FA9FF"), C("#0B4FC4"), new Point(0.5, 0), new Point(0.5, 1));
            dc.DrawGeometry(fill, null, LogoGeometry.Polyline(LogoGeometry.Drop, closed: true));
            var pen = new Pen(Brushes.White, small ? 30 : 13)
            {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
            };
            dc.DrawGeometry(null, pen, LogoGeometry.Polyline(small ? LogoGeometry.SpiralSmall : LogoGeometry.SpiralMain, closed: false));
            dc.Pop();
        }
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    // 画好的图标按内容缓存（插件中心每次刷新列表都要上百个图标，重画很慢）。图标已 Freeze，可跨窗口复用。
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BitmapSource> _cache = new();

    /// <summary>插件图标。内置线条图标优先；没有内置的用包里的 icon.png，再没有就画一个字。dark 不给时跟功能区主题。</summary>
    public static BitmapSource ForPlugin(Installed p, int px, bool? dark = null)
    {
        if (IconSet.All.ContainsKey(p.Manifest.Id)) return Generate(p.Manifest, px, dark);
        var png = Path.Combine(p.Dir, "icon.png");
        var fi = new FileInfo(png);
        if (fi.Exists)
        {
            var key = "png|" + png + "|" + fi.LastWriteTimeUtc.Ticks + "|" + fi.Length + "|" + px;
            if (_cache.TryGetValue(key, out var hit)) return hit;
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.UriSource = new Uri(png); bi.DecodePixelWidth = px; bi.EndInit(); bi.Freeze();
                return _cache[key] = bi;
            }
            catch { /* 图片坏了就用生成的 */ }
        }
        return Generate(p.Manifest, px, dark);
    }

    public static BitmapSource Generate(Manifest m, int px, bool? dark = null)
    {
        bool d = dark ?? RibbonDark;
        if (IconSet.All.TryGetValue(m.Id ?? "", out var art))
            return _cache.GetOrAdd("line|" + m.Id + "|" + px + "|" + d, _ => Line(px, art, d));
        var glyph = !string.IsNullOrWhiteSpace(m.Glyph) ? m.Glyph : GuessGlyph(m.Name);
        return _cache.GetOrAdd("char|" + glyph + "|" + px + "|" + d, _ => Letter(px, glyph, d));
    }

    static BitmapSource Line(int px, IconSet.Art art, bool dark)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(px / 16.0, px / 16.0));
            double width = px <= 20 ? 1.5 : 1.25;
            Pen Stroke(string hex) => new(new SolidColorBrush(C(hex)), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, Stroke(dark ? InkOnDark : Ink), Geometry.Parse(art.Ink));
            dc.DrawGeometry(null, Stroke(art.Warn ? Orange : dark ? BlueOnDark : Blue), Geometry.Parse(art.Accent));
            dc.Pop();
        }
        return Render(dv, px);
    }

    /// <summary>没有内置图标的插件：一个字加一道蓝色底线，不带色块。</summary>
    static BitmapSource Letter(int px, string text, bool dark)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double s = px, size = s * (text.Length > 1 ? 0.42 : 0.66);
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size, new SolidColorBrush(C(dark ? InkOnDark : Ink)), 1.0);
            dc.DrawText(ft, new Point((s - ft.Width) / 2, (s - ft.Height) / 2 - s * 0.05));
            dc.DrawRectangle(new SolidColorBrush(C(dark ? BlueOnDark : Blue)), null, new Rect(s * 0.2, s - Math.Max(1.5, s / 14), s * 0.6, Math.Max(1.5, s / 14)));
        }
        return Render(dv, px);
    }

    static BitmapSource Render(DrawingVisual dv, int px)
    {
        var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv); rtb.Freeze();
        return rtb;
    }

    /// <summary>从名字里挑一个有辨识度的字：去掉“一键/清理/强电”等前缀后的第一个字。</summary>
    static string GuessGlyph(string name)
    {
        var n = name.Trim();
        foreach (var pre in new[] { "一键", "清理重复", "清理", "强电" })
            if (n.StartsWith(pre) && n.Length > pre.Length) { n = n.Substring(pre.Length); break; }
        return n.Length > 0 ? n.Substring(0, 1) : "T";
    }
}
