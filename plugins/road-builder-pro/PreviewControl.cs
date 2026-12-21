using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>平面预览：按路网图层绘制车行道 / 路缘石 / 人行道 / 标线 / 方向箭头 / 路灯 / 行道树。</summary>
    public class PreviewControl : FrameworkElement
    {
        private RoadPlan _plan;
        private double _zoom = 1.0;
        private List<CornerBadge> _corners = new List<CornerBadge>();

        /// <summary>路口/折弯编号徽标（与左下角逐项半径表序号一致）。</summary>
        public class CornerBadge
        {
            public int NodeIndex;
            public string Text;
        }

        public List<CornerBadge> Corners
        {
            get { return _corners; }
            set { _corners = value ?? new List<CornerBadge>(); InvalidateVisual(); }
        }

        public RoadPlan Plan
        {
            get { return _plan; }
            set { _plan = value; InvalidateVisual(); }
        }

        public PreviewControl()
        {
            ClipToBounds = true;
            Focusable = true;
            MouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                _zoom = Math.Min(20.0, Math.Max(0.3, _zoom * (e.Delta > 0 ? 1.2 : 1.0 / 1.2)));
                InvalidateVisual();
            };
            SizeChanged += delegate { InvalidateVisual(); };
            MouseEnter += delegate { try { Focus(); } catch { } };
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
            double W = ActualWidth, H = ActualHeight;
            if (W < 10 || H < 10) return;
            Color bg = Color.FromRgb(244, 245, 248);
            dc.DrawRectangle(UiTheme.B(bg), null, new Rect(0, 0, W, H));
            Txt(dc, "平面预览 · 橙色编号=路口/折弯（对应左侧逐项半径表）· 蓝色箭头显示方向 · 滚轮缩放", 6, 4, 11, Colors.DimGray);

            var pl = _plan;
            if (pl == null)
            {
                Txt(dc, "先点「选择中心线」，在平面里选几条模型线（直线、圆弧都行）。", 20, 40, 11, Colors.Gray);
                return;
            }

            string key = pl.Layers.ContainsKey("walk") ? "walk" : (pl.Layers.ContainsKey("curb") ? "curb" : "carriage");
            if (!pl.Layers.ContainsKey(key)) return;
            var bb = Geo.LoopsBbox(pl.Layers[key]);
            if (bb == null) return;

            double cw = W - 30, chH = H - 40;
            double sc = Math.Min(cw / Math.Max(bb[2] - bb[0], 1.0), chH / Math.Max(bb[3] - bb[1], 1.0)) * _zoom;
            double cx = (bb[0] + bb[2]) / 2.0, cy = (bb[1] + bb[3]) / 2.0;

            Func<V2, Point> T = delegate(V2 p)
            {
                return new Point(W / 2.0 + (p.X - cx) * sc, H / 2.0 + 10 - (p.Y - cy) * sc);
            };

            Func<List<V2>, StreamGeometry> polyGeom = delegate(List<V2> pts)
            {
                var g = new StreamGeometry();
                using (StreamGeometryContext ctx = g.Open())
                {
                    ctx.BeginFigure(T(pts[0]), true, true);
                    for (int i = 1; i < pts.Count; i++) ctx.LineTo(T(pts[i]), false, false);
                }
                return g;
            };

            Action<List<LoopPair>, Color, Color> fill = delegate(List<LoopPair> loops, Color color, Color holeColor)
            {
                var br = UiTheme.B(color);
                var hb = UiTheme.B(holeColor);
                foreach (var lp in loops)
                {
                    var core = Geo.LoopPoints(lp.Outer, 6);
                    if (core.Count >= 3) dc.DrawGeometry(br, null, polyGeom(core));
                    foreach (var h in lp.Holes)
                    {
                        var hp = Geo.LoopPoints(h, 6);
                        if (hp.Count >= 3) dc.DrawGeometry(hb, null, polyGeom(hp));
                    }
                }
            };

            if (pl.Layers.ContainsKey("walk"))
                fill(pl.Layers["walk"], Color.FromRgb(160, 160, 155), bg);
            if (pl.Layers.ContainsKey("curb"))
                fill(pl.Layers["curb"], Color.FromRgb(225, 225, 220),
                    pl.Layers.ContainsKey("walk") ? Color.FromRgb(160, 160, 155) : bg);
            fill(pl.Layers["carriage"], Color.FromRgb(50, 50, 52), Color.FromRgb(225, 225, 220));

            var wb = UiTheme.B(Colors.White);
            var yb = UiTheme.B(Color.FromRgb(245, 190, 0));
            foreach (var mk in pl.Marks)
            {
                if (mk.Poly.Count >= 3) dc.DrawGeometry(mk.Color == "yellow" ? yb : wb, null, polyGeom(mk.Poly));
            }

            var pen = new Pen(UiTheme.B(Color.FromRgb(0, 150, 230)), 1.5);
            double s = 2.0 / Math.Max(sc, 0.01);
            foreach (var ch in pl.Chains)
            {
                var pts = ch.Select(i => pl.Nodes[i]).ToList();
                double L = Geo.PolylineLength(pts);
                if (L < 1e-6) continue;
                V2 d;
                V2 mid = Geo.PointAt(pts, L / 2.0, out d);
                var a = T(mid - d * (s * 6));
                var b = T(mid + d * (s *6));
                dc.DrawLine(pen, a, b);
                var tip = b;
                V2 n = Geo.Left(d);
                var h1 = T(mid + d * (s * 3) + n * (s * 2));
                var h2 = T(mid + d * (s * 3) - n * (s * 2));
                dc.DrawLine(pen, tip, h1);
                dc.DrawLine(pen, tip, h2);
            }

            var lightBrush = UiTheme.B(Color.FromRgb(0, 191, 255));
            foreach (var q in pl.Lights)
            {
                var t = T(q.Pt);
                dc.DrawEllipse(lightBrush, null, t, 3, 3);
            }
            var treeBrush = UiTheme.B(Color.FromRgb(34, 139, 34));
            foreach (var q in pl.Trees)
            {
                var t = T(q.Pt);
                dc.DrawEllipse(treeBrush, null, t, 4, 4);
            }

            // 路口/折弯编号徽标（橙色实心圆 + 白色数字），与左侧逐项半径表行号一一对应
            var badgeBrush = UiTheme.B(Color.FromRgb(230, 120, 20));
            var badgePen = new Pen(UiTheme.B(Colors.White), 1.6);
            var tfBold = new Typeface(UiKit.Font, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            foreach (var cb in _corners)
            {
                if (cb == null || cb.NodeIndex < 0 || cb.NodeIndex >= pl.Nodes.Count) continue;
                var t = T(pl.Nodes[cb.NodeIndex]);
                if (t.X < -20 || t.X > W + 20 || t.Y < -20 || t.Y > H + 20) continue;
                dc.DrawEllipse(badgeBrush, badgePen, t, 10, 10);
                var ft = new FormattedText(cb.Text ?? "", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    tfBold, 11, UiTheme.B(Colors.White));
                dc.DrawText(ft, new Point(t.X - ft.Width / 2.0, t.Y - ft.Height / 2.0 - 0.5));
            }
        }
    }
}
