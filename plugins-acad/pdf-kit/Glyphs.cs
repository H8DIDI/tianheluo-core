// 天河落 · 把文字变成轮廓写进 PDF：不用嵌字体，中文也不会缺字。用系统自带的 GDI+。
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;

namespace Thl.Acad.PdfKit
{
    static class Glyphs
    {
        /// <summary>文字轮廓，字高 = 1，左下角在原点。</summary>
        public static PdfRules.Shape Make(string text, bool bold)
        {
            using (var g = new GraphicsPath()) using (var ff = Family())
            {
                g.AddString(text, ff, (int)(bold && ff.IsStyleAvailable(FontStyle.Bold) ? FontStyle.Bold : FontStyle.Regular), 100, PointF.Empty, StringFormat.GenericTypographic); if (g.PointCount == 0) return null;
                var b = g.GetBounds(); var p = g.PathPoints; var t = g.PathTypes; var s = new StringBuilder(); double base0 = b.Bottom; string P(int i) => ((p[i].X - b.Left) / 100).ToString("0.####", CultureInfo.InvariantCulture) + " " + ((base0 - p[i].Y) / 100).ToString("0.####", CultureInfo.InvariantCulture) + " ";
                for (int i = 0; i < p.Length; i++) { int k = t[i] & 7; if (k == 0) s.Append(P(i)).Append("m\n"); else if (k == 1) s.Append(P(i)).Append("l\n"); else { s.Append(P(i)).Append(P(i + 1)).Append(P(i + 2)).Append("c\n"); i += 2; } if ((t[i] & 0x80) != 0) s.Append("h\n"); }
                return new PdfRules.Shape { W = b.Width / 100, Path = s.ToString() };
            }
        }
        static FontFamily Family() { foreach (var n in new[] { "Microsoft YaHei", "SimHei", "SimSun" }) try { return new FontFamily(n); } catch (System.ArgumentException) { } return new FontFamily(FontFamily.GenericSansSerif.Name); }
    }
}
