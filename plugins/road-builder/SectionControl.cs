using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>对称断面示意（白底）。</summary>
    public class SectionControl : FrameworkElement
    {
        private RoadParams _p;
        public RoadParams P
        {
            get { return _p; }
            set { _p = value; InvalidateVisual(); }
        }

        public SectionControl()
        {
            ClipToBounds = true;
            SizeChanged += delegate { InvalidateVisual(); };
        }

        private static void Txt(DrawingContext dc, string text, double x, double y, double size, Color color)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(UiKit.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size, UiTheme.B(color));
            dc.DrawText(ft, new Point(x, y));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W0 = ActualWidth, H = ActualHeight;
            if (W0 < 10 || H < 10) return;
            dc.DrawRectangle(UiTheme.B(Colors.White), null, new Rect(0, 0, W0, H));
            var p = _p;
            if (p == null) return;

            double w = p.Width;
            double curb = p.Curb ? Geo.CURB_W : 0.0;
            double walk = p.Walk ? p.WalkW : 0.0;
            double tot = RoadConst.TotalWidth(p);
            Txt(dc, string.Format(CultureInfo.InvariantCulture, "对称断面 · 总占宽 {0:0.0} m", tot), 6, 4, 11.5, Colors.Black);

            double W = W0 - 20;
            double sc = W / Math.Max(tot, 0.1);
            double y0 = 60.0;
            double x = 10.0;
            var dark = UiTheme.B(Color.FromRgb(45, 45, 48));
            var light = UiTheme.B(Color.FromRgb(170, 170, 165));
            var cb = UiTheme.B(Color.FromRgb(215, 215, 210));
            var baseBr = UiTheme.B(Color.FromRgb(205, 190, 160));
            double rise = 8.0;

            var parts = new List<KeyValuePair<string, double>>();
            if (walk > 0) parts.Add(new KeyValuePair<string, double>("walk", walk));
            if (curb > 0) parts.Add(new KeyValuePair<string, double>("curb", curb));
            parts.Add(new KeyValuePair<string, double>("pave", w));
            if (curb > 0) parts.Add(new KeyValuePair<string, double>("curb", curb));
            if (walk > 0) parts.Add(new KeyValuePair<string, double>("walk", walk));

            foreach (var part in parts)
            {
                double ww = part.Value * sc;
                if (part.Key == "pave")
                {
                    dc.DrawRectangle(dark, null, new Rect(x, y0 + rise, ww, 6.0));
                    Txt(dc, string.Format(CultureInfo.InvariantCulture, "车行道 {0:0.##} m", w), x + ww / 2 - 30, y0 - 24, 11, Colors.Black);
                }
                else if (part.Key == "walk")
                {
                    dc.DrawRectangle(light, null, new Rect(x, y0, ww, rise + 6.0));
                    Txt(dc, string.Format(CultureInfo.InvariantCulture, "人行道 {0:0.##} m", walk), x + 2, y0 - 24, 11, Colors.Black);
                }
                else
                {
                    dc.DrawRectangle(cb, null, new Rect(x, y0 - 2, Math.Max(ww, 3.0), rise + 8.0));
                    Txt(dc, string.Format(CultureInfo.InvariantCulture, "路缘 {0:0.00}", curb), x - 10, y0 - 40, 11, Colors.Gray);
                }
                x += ww;
            }
            if (p.Base)
            {
                dc.DrawRectangle(baseBr, null, new Rect(10.0, y0 + rise + 6.0, tot * sc, 14.0));
                Txt(dc, string.Format(CultureInfo.InvariantCulture, "水泥稳定碎石垫层 · 底面齐平 · 最小厚 {0:0.00} m", p.BaseT),
                    30.0, y0 + rise + 28.0, 11, Colors.Gray);
            }
        }
    }
}
