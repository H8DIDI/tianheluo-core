// 天河落 · 图片转线（image-trace）
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using Image = System.Drawing.Image;

namespace Thl.Acad.ImageTrace
{
    public sealed class Plugin : ToolPlugin
    {
        protected override string Id => "image-trace"; protected override string Name => "图片转线";
        string _key; Gray _g;

        /// <summary>读图片并缩到最长边不超过 max；透明的地方当白色。</summary>
        Gray Load(string file, int max)
        {
            if (!File.Exists(file)) throw new ToolMsg("先选一张图片。"); var key = file + "|" + max + "|" + File.GetLastWriteTimeUtc(file).Ticks; if (key == _key) return _g;
            try
            {
                using (var src = new MemoryStream(File.ReadAllBytes(file))) using (var im = Image.FromStream(src))
                {
                    double k = Math.Min(1, (double)max / Math.Max(im.Width, im.Height)); int w = Math.Max(1, (int)(im.Width * k)), h = Math.Max(1, (int)(im.Height * k)); using (var b = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                    {
                        using (var g = Graphics.FromImage(b)) { g.Clear(Color.White); g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(im, new Rectangle(0, 0, w, h), 0, 0, im.Width, im.Height, GraphicsUnit.Pixel); }
                        var d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb); var o = new Gray(w, h); var row = new byte[d.Stride]; for (int y = 0; y < h; y++) { Marshal.Copy(d.Scan0 + y * d.Stride, row, 0, d.Stride); for (int x = 0; x < w; x++) o[x, y] = (row[x * 3] * .114f + row[x * 3 + 1] * .587f + row[x * 3 + 2] * .299f) / 255; } b.UnlockBits(d); _key = key; return _g = o;
                    }
                }
            }
            catch (Exception x) when (x is ArgumentException || x is OutOfMemoryException || x is ExternalException) { throw new ToolMsg("读不了这张图片，换成 PNG 或 JPG 试试。"); }
        }

        Sketch Trace(Vals v, int max)
        {
            var g = Load(v.S("f"), max); double full = Math.Max(g.W, g.H), rel = full / Math.Max(1, v.N("max")); if (v.B("inv")) g = TraceRules.Invert(g); if (v.I("bl") > 0) g = TraceRules.Blur(g, v.I("bl")); double th = v.I("a") == 0 ? TraceRules.Auto(g) : v.N("th") / 100, tol = Math.Max(.05, v.N("tol") * Math.Min(1, rel)), sm = v.N("min") * Math.Min(1, rel); var s = new Sketch(); s.On(v.S("l").Trim().Length > 0 ? v.S("l").Trim() : "THL-描图", 7); double k = v.N("w") / g.W; List<Pt> S(IEnumerable<Pt> p) => p.Select(q => new Pt(q.X * k, q.Y * k)).ToList();
            if (v.I("m") < 2) foreach (var p in TraceRules.Outline(g, th, sm * sm, tol)) { var q = TraceRules.Square(p, true, v.N("sq")); if (v.I("m") == 1) { if (TraceRules.Area(q) > 0) s.Fill(S(q)); } else s.Poly(S(q), true); } else foreach (var (p, c) in TraceRules.Center(g, th, sm, tol)) s.Poly(S(TraceRules.Square(p, c, v.N("sq"))), c && p.Count > 2);
            if (s.Items.Count == 0) throw new ToolMsg("没描出东西。改一下深浅分界，或者把最小尺寸调小。"); return s;
        }

        protected override void Define()
        {
            Add("trace", "图片描成线", "扫描图、手绘、标志、照片变成多段线。线稿选「中心线」，标志、色块选「外轮廓」。预览用缩小的图，实际更细。", v => { var s = Trace(v, v.I("max")); if (s.Items.Count > 20000) throw new ToolMsg($"描出来 {s.Items.Count} 条线，太多了。把最小尺寸或偏差调大。"); return Place(s, "描图") + $"\n一共 {s.Items.Sum(i => i.P.Count)} 个点。"; })
                .Open("f", "图片", "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff").Choice("m", "描什么", new[] { "外轮廓", "填实的色块", "线条的中心线" }).Num("w", "图片整个宽，画出来多宽", 10000, 0.0001).Choice("a", "深浅分界", new[] { "自动", "自己定" }).Num("th", "比这个深的算线 %", 50, 1, 99).If(v => v.I("a") == 1).Bool("inv", "深底浅线（反过来）", false).Num("bl", "先抹平几次", 1, 0, 10, "照片、扫描件多抹几次").Num("min", "小于多少像素不要", 6, 0, 1000).Num("tol", "允许偏差（像素）", 0.8, 0, 50, "越大点越少").Num("sq", "掰正横竖线 °", 0, 0, 20, "0 = 不掰").Num("max", "最长边按多少像素", 1600, 100, 6000).Text("l", "图层", "THL-描图").Preview(v => Trace(v, Math.Min(500, v.I("max"))));
            Add("pts", "从图表取数", "图里插了曲线图、性能曲线的图片时用：先点两个已知坐标的点，再沿曲线点，得到数据表。", v =>
            {
                var a = At("点第一个已知点"); var b = At("点第二个已知点", a); if (Math.Abs(a.X - b.X) < 1e-9 || Math.Abs(a.Y - b.Y) < 1e-9) throw new ToolMsg("两个已知点横竖都要错开。"); if (v.B("lx") && v.N("x1") * v.N("x2") <= 0 || v.B("ly") && v.N("y1") * v.N("y2") <= 0) throw new ToolMsg("对数坐标的数要大于 0。"); var rows = new List<string[]> { new[] { "序号", v.S("nx"), v.S("ny") } }; while (Try(() => At($"沿曲线点第 {rows.Count} 个点（回车结束）"), out var p)) { var q = TraceRules.Axis(new Pt(p.X, p.Y), new Pt(a.X, a.Y), new Pt(v.N("x1"), v.N("y1")), new Pt(b.X, b.Y), new Pt(v.N("x2"), v.N("y2")), v.B("lx"), v.B("ly")); rows.Add(new[] { rows.Count.ToString(), q.X.ToString("G5", Args.IC), q.Y.ToString("G5", Args.IC) }); }
                if (rows.Count < 2) return "没点。"; return Table(v, "图表取数", rows);
            }).Num("x1", "第一个点的 X", 0).Num("y1", "第一个点的 Y", 0).Num("x2", "第二个点的 X", 100).Num("y2", "第二个点的 Y", 100).Bool("lx", "X 是对数坐标", false).Bool("ly", "Y 是对数坐标", false).Text("nx", "X 叫什么", "流量").Text("ny", "Y 叫什么", "扬程").Out();
        }
    }
}
