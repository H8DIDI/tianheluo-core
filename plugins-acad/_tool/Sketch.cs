// 天河落 · AutoCAD 工具框架：二维图形清单。计算代码只往里加线、圆、字，窗口预览和画到图上用同一份，不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Linq;

namespace Thl.Acad
{
    public struct Pt { public double X, Y, B; public Pt(double x, double y, double b = 0) { X = x; Y = y; B = b; } public static Pt operator +(Pt a, Pt b) => new Pt(a.X + b.X, a.Y + b.Y); public static Pt operator -(Pt a, Pt b) => new Pt(a.X - b.X, a.Y - b.Y); public static Pt operator *(Pt a, double k) => new Pt(a.X * k, a.Y * k); public double Len => Math.Sqrt(X * X + Y * Y); public double To(Pt o) => (this - o).Len; public override string ToString() => $"({X:0.###},{Y:0.###})"; }

    /// <summary>带高程的点。</summary>
    public struct Pt3 { public double X, Y, Z; public Pt3(double x, double y, double z) { X = x; Y = y; Z = z; } }

    public sealed class Item
    {
        public enum K { Poly, Circle, Text, Fill, Point }
        public K Kind; public List<Pt> P = new List<Pt>(); public bool Closed; public double R, H, Angle, Width, Z; public string Text = "", Layer = "", LineType = ""; public short Color = 256;
        /// <summary>文字对齐：0 左下，1 中下，2 右下，3 左中，4 正中，5 右中。</summary>
        public int Align;
        public List<double> Zs;      // 三维多段线各点高程，没有就是平面的
    }

    public sealed class Sketch
    {
        public readonly List<Item> Items = new List<Item>(); public string Layer = "THL-图形"; public short Color = 7; public string LineType = "";
        Item Add(Item i) { i.Layer = Layer; i.Color = Color; i.LineType = LineType; Items.Add(i); return i; }
        /// <summary>换图层，之后加的都在这一层。</summary>
        public Sketch On(string layer, short color, string lineType = "") { Layer = layer; Color = color; LineType = lineType; return this; }
        public Item Line(double x0, double y0, double x1, double y1) => Add(new Item { P = { new Pt(x0, y0), new Pt(x1, y1) } });
        public Item Line(Pt a, Pt b) => Line(a.X, a.Y, b.X, b.Y);
        public Item Poly(IEnumerable<Pt> p, bool closed = false, double width = 0) => Add(new Item { P = p.ToList(), Closed = closed, Width = width });
        public Item Poly3(IEnumerable<Pt3> p, bool closed = false) { var l = p.ToList(); return Add(new Item { P = l.Select(q => new Pt(q.X, q.Y)).ToList(), Zs = l.Select(q => q.Z).ToList(), Closed = closed }); }
        public Item Rect(double x, double y, double w, double h) => Poly(new[] { new Pt(x, y), new Pt(x + w, y), new Pt(x + w, y + h), new Pt(x, y + h) }, true);
        public Item Circle(double x, double y, double r) => Add(new Item { Kind = Item.K.Circle, P = { new Pt(x, y) }, R = r });
        /// <summary>圆弧，角度制，逆时针从 a0 到 a1。</summary>
        public Item Arc(double x, double y, double r, double a0, double a1) { double d = a1 - a0, t = Math.PI / 180; return Poly(new[] { new Pt(x + r * Math.Cos(a0 * t), y + r * Math.Sin(a0 * t), Math.Tan(d * t / 4)), new Pt(x + r * Math.Cos(a1 * t), y + r * Math.Sin(a1 * t)) }); }
        public Item Text(string s, double x, double y, double h, int align = 0, double angle = 0) => Add(new Item { Kind = Item.K.Text, Text = s ?? "", P = { new Pt(x, y) }, H = h, Align = align, Angle = angle });
        public Item Fill(IEnumerable<Pt> p) => Add(new Item { Kind = Item.K.Fill, P = p.ToList(), Closed = true });
        public Item Point(double x, double y, double z = 0) => Add(new Item { Kind = Item.K.Point, P = { new Pt(x, y) }, Z = z });
        /// <summary>尺寸：两点之间，off 是尺寸线离两点连线多远（左侧为正），画成线和字。</summary>
        public void Dim(Pt a, Pt b, double off, double h, string text = null)
        {
            var d = b - a; var l = d.Len; if (l < 1e-9) return; var u = d * (1 / l); var n = new Pt(-u.Y, u.X); var s = Math.Sign(off == 0 ? 1 : off); var p = a + n * off; var q = b + n * off;
            Line(a + n * (s * h * 0.6), p + n * (s * h * 0.5)); Line(b + n * (s * h * 0.6), q + n * (s * h * 0.5)); Line(p, q); var k = (u + n) * (h * 0.35); foreach (var e in new[] { p, q }) Poly(new[] { e - k, e + k }, false, h * 0.12);
            var ang = Math.Atan2(u.Y, u.X) * 180 / Math.PI; var up = n; if (ang > 90.001 || ang <= -89.999) { ang += ang > 0 ? -180 : 180; up = n * -1; } var m = (p + q) * 0.5 + up * (h * 0.35); Text(text ?? l.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), m.X, m.Y, h, 1, ang);
        }
        /// <summary>画一张表，(x,y) 是左上角，返回总高。</summary>
        public double Table(IList<string[]> rows, double x, double y, double h)
        {
            int nc = rows.Max(r => r.Length); var w = Enumerable.Range(0, nc).Select(c => h * Math.Max(3, 1.6 + rows.Max(r => c < r.Length ? Len(r[c]) : 0))).ToArray(); double W = w.Sum(), rh = h * 2;
            for (int i = 0; i <= rows.Count; i++) Line(x, y - i * rh, x + W, y - i * rh); double cx = x; for (int c = 0; c <= nc; c++) { Line(cx, y, cx, y - rows.Count * rh); if (c == nc) break; for (int r = 0; r < rows.Count; r++) if (c < rows[r].Length && !string.IsNullOrEmpty(rows[r][c])) Text(rows[r][c], cx + w[c] / 2, y - (r + 0.5) * rh, h, 4); cx += w[c]; } return rows.Count * rh;
        }
        public static double Len(string s) => (s ?? "").Sum(c => c > 255 ? 1.0 : 0.7);
        public void Add(Sketch o, double dx = 0, double dy = 0) { foreach (var i in o.Items) Items.Add(new Item { Kind = i.Kind, P = i.P.Select(p => new Pt(p.X + dx, p.Y + dy, p.B)).ToList(), Closed = i.Closed, R = i.R, H = i.H, Angle = i.Angle, Width = i.Width, Z = i.Z, Zs = i.Zs, Text = i.Text, Layer = i.Layer, Color = i.Color, LineType = i.LineType, Align = i.Align }); }

        /// <summary>折线化：弧按 bulge 展开，圆分 48 段。</summary>
        public static List<Pt> Flat(Item i)
        {
            if (i.Kind == Item.K.Circle) return Enumerable.Range(0, 49).Select(k => new Pt(i.P[0].X + i.R * Math.Cos(k * Math.PI / 24), i.P[0].Y + i.R * Math.Sin(k * Math.PI / 24))).ToList();
            var r = new List<Pt>(); int n = i.P.Count; for (int k = 0; k < (i.Closed ? n : n - 1); k++) { Pt a = i.P[k], b = i.P[(k + 1) % n]; r.Add(new Pt(a.X, a.Y)); if (Math.Abs(a.B) < 1e-9) continue; double t = 4 * Math.Atan(a.B), c = a.To(b), rad = c / 2 / Math.Sin(t / 2), h = rad * Math.Cos(t / 2); if (c < 1e-12) continue; var u = (b - a) * (1 / c); var o = (a + b) * 0.5 + new Pt(-u.Y, u.X) * h; double s = Math.Atan2(a.Y - o.Y, a.X - o.X); int m = Math.Max(2, (int)Math.Ceiling(Math.Abs(t) / 0.13)); for (int j = 1; j < m; j++) r.Add(new Pt(o.X + Math.Abs(rad) * Math.Cos(s + t * j / m), o.Y + Math.Abs(rad) * Math.Sin(s + t * j / m))); } if (n > 0) r.Add(i.Closed ? new Pt(i.P[0].X, i.P[0].Y) : new Pt(i.P[n - 1].X, i.P[n - 1].Y)); return r;
        }
        /// <summary>范围 x0,y0,x1,y1；空的返回 null。</summary>
        public double[] Box()
        {
            double a = double.MaxValue, b = a, c = double.MinValue, d = c; foreach (var i in Items) { IEnumerable<Pt> p = Flat(i); if (i.Kind == Item.K.Text) { double w = Len(i.Text) * i.H, k = i.Angle * Math.PI / 180, x0 = i.Align % 3 == 0 ? 0 : i.Align % 3 == 1 ? -w / 2 : -w, y0 = i.Align >= 3 ? -i.H / 2 : 0; p = new[] { new Pt(x0, y0), new Pt(x0 + w, y0), new Pt(x0 + w, y0 + i.H), new Pt(x0, y0 + i.H) }.Select(q => new Pt(i.P[0].X + q.X * Math.Cos(k) - q.Y * Math.Sin(k), i.P[0].Y + q.X * Math.Sin(k) + q.Y * Math.Cos(k))); } foreach (var q in p) { a = Math.Min(a, q.X); b = Math.Min(b, q.Y); c = Math.Max(c, q.X); d = Math.Max(d, q.Y); } } return a > c ? null : new[] { a, b, c, d };
        }
    }
}
