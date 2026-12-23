// 天河落 · PDF 合并拆分盖章。读写 PDF 用开源库 PDFsharp（MIT）。不引用 AutoCAD。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace Thl.Acad.PdfKit
{
    public static class PdfRules
    {
        static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        public static PdfDocument Open(string file)
        {
            if (!File.Exists(file)) throw new ToolMsg("找不到：" + file);
            try { return PdfReader.Open(file, PdfDocumentOpenMode.Import); }
            catch (Exception x) when (!(x is ToolMsg)) { throw new ToolMsg($"「{Path.GetFileName(file)}」读不了：" + (x.Message.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 ? "有密码保护。" : x is IOException ? "文件正被别的程序打开。" : "文件损坏，或格式太新。")); }
        }

        /// <summary>「1-3,8,12-,-2」这种写法变成页码（从 1 起，按写的先后）。空的就是全部；5-1 是倒着来。</summary>
        public static List<int> Pages(string s, int n)
        {
            var r = new List<int>(); if (string.IsNullOrWhiteSpace(s)) return Enumerable.Range(1, n).ToList();
            foreach (var t in Vals.Split(s)) { int k = t.IndexOf('-'); int I(string x, int d) => x.Trim() == "" ? d : int.TryParse(x, out var q) && q >= 1 ? Math.Min(q, n + 1) : throw new ToolMsg($"页码「{t}」看不懂，写成 1-3,8 这样。"); if (k < 0) { int p = I(t, 1); if (p <= n) r.Add(p); } else { int a = I(t.Substring(0, k), 1), b = Math.Min(n, I(t.Substring(k + 1), n)); if (a > n) continue; for (int p = a; a <= b ? p <= b : p >= b; p += a <= b ? 1 : -1) r.Add(p); } }
            return r;
        }

        public static int Merge(IList<string> files, string dst, bool marks) { using (var o = new PdfDocument()) { foreach (var f in files) using (var d = Open(f)) { bool first = true; foreach (PdfPage p in d.Pages) { var q = o.AddPage(p); if (first && marks) o.Outlines.Add(Path.GetFileNameWithoutExtension(f), q, true); first = false; } } if (o.PageCount == 0) throw new ToolMsg("没有页面。"); o.Save(dst); return o.PageCount; } }

        /// <summary>取出这些页存成新文件；turn 是顺时针再转多少度。</summary>
        public static void Take(string file, IList<int> pages, string dst, int turn = 0) { if (pages.Count == 0) throw new ToolMsg("没有选到页面。"); using (var d = Open(file)) using (var o = new PdfDocument()) { foreach (var i in pages) { var q = o.AddPage(d.Pages[i - 1]); q.Rotate = ((q.Rotate + turn) % 360 + 360) % 360; } o.Save(dst); } }

        /// <summary>每 n 页一个文件。names 按先后给文件起名，不够的用「原名-页码」。</summary>
        public static List<string> Split(string file, int n, IList<string> names, string dir)
        {
            var r = new List<string>(); int total; using (var d = Open(file)) total = d.PageCount; Directory.CreateDirectory(dir); var bas = Path.GetFileNameWithoutExtension(file);
            for (int a = 1, k = 0; a <= total; a += n, k++) { var name = k < names.Count && names[k].Trim() != "" ? names[k].Trim() : bas + "-" + a.ToString("D" + total.ToString().Length); foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); var p = Path.Combine(dir, name + ".pdf"); for (int q = 2; File.Exists(p); q++) p = Path.Combine(dir, name + $" ({q}).pdf"); Take(file, Enumerable.Range(a, Math.Min(n, total - a + 1)).ToList(), p); r.Add(p); }
            return r;
        }

        /// <summary>页面看起来的宽高（毫米），转过的按转完算。</summary>
        public static (double W, double H) Size(PdfPage p) { var b = Box(p); double w = (b[2] - b[0]) * 25.4 / 72, h = (b[3] - b[1]) * 25.4 / 72; return p.Rotate % 180 == 0 ? (w, h) : (h, w); }
        static double[] Box(PdfPage p) { var b = p.Elements.ContainsKey("/CropBox") && !p.CropBox.IsEmpty ? p.CropBox : p.MediaBox; return new[] { Math.Min(b.X1, b.X2), Math.Min(b.Y1, b.Y2), Math.Max(b.X1, b.X2), Math.Max(b.Y1, b.Y2) }; }
        /// <summary>归到 A0 到 A4，加长的写成 A1 加长；差 6 毫米以内算同一种。</summary>
        public static string Paper(double w, double h) { double a = Math.Min(w, h), b = Math.Max(w, h); double[] s = { 841, 594, 420, 297, 210 }, l = { 1189, 841, 594, 420, 297 }; for (int i = 0; i < 5; i++) if (Math.Abs(a - s[i]) < 6) { if (Math.Abs(b - l[i]) < 6) return "A" + i; if (b > l[i]) return $"A{i} 加长"; } return $"{Math.Round(a)}×{Math.Round(b)}"; }

        /// <summary>一个字形或图形：若干封闭的环，单位是「字高 = 1」，y 向上，左下角在原点附近。</summary>
        public sealed class Shape { public double W; public string Path = ""; }

        /// <summary>给每一页盖上图形。at：0 到 8 是九宫格（左下起，向右向上），9 是斜着铺满。</summary>
        public static int Stamp(string file, string dst, Func<int, int, Shape> shape, double size, int at, double mx, double my, double angle, double alpha, double[] rgb, IList<int> pages = null)
        {
            using (var d = Open(file)) using (var o = new PdfDocument())
            {
                var gn = "/THL" + Guid.NewGuid().ToString("N").Substring(0, 8); int i = 0, n = d.PageCount, done = 0; var only = pages == null ? null : new HashSet<int>(pages); foreach (PdfPage p0 in d.Pages)
                {
                    i++; var p = o.AddPage(p0); if (only != null && !only.Contains(i)) continue; var sh = shape(i, n); if (sh == null) continue; double mm = 72 / 25.4, k = size * mm; var b = Box(p); double W = b[2] - b[0], H = b[3] - b[1]; int rot = (p.Rotate % 360 + 360) % 360; if (rot % 180 != 0) { var t = W; W = H; H = t; }
                    // 把「看起来的左下角」变回页面自己的坐标
                    var m = rot == 90 ? $"0 1 -1 0 {F(b[2])} {F(b[1])} cm" : rot == 180 ? $"-1 0 0 -1 {F(b[2])} {F(b[3])} cm" : rot == 270 ? $"0 -1 1 0 {F(b[0])} {F(b[3])} cm" : $"1 0 0 1 {F(b[0])} {F(b[1])} cm";
                    var s = new StringBuilder("Q\nq\n").Append(m).Append("\n" + gn + " gs\n").Append($"{F(rgb[0])} {F(rgb[1])} {F(rgb[2])} rg\n"); double w = sh.W * k, ca = Math.Cos(angle * Math.PI / 180), sa = Math.Sin(angle * Math.PI / 180);
                    void One(double cx, double cy) { double x = cx - (w * ca - k * .7 * sa) / 2, y = cy - (w * sa + k * .7 * ca) / 2; s.Append($"q {F(ca * k)} {F(sa * k)} {F(-sa * k)} {F(ca * k)} {F(x)} {F(y)} cm\n").Append(sh.Path).Append("f\nQ\n"); }
                    if (at == 9) { double gx = Math.Max(w * .9, 60) + mx * mm, gy = Math.Max(w * .5, 60) + my * mm; int r = 0; for (double y = gy / 2; y < H + gy / 2; y += gy, r++) for (double x = r % 2 == 0 ? gx / 2 : 0; x < W + gx / 2; x += gx) One(x, y); }
                    else { double bw = Math.Abs(w * ca) + Math.Abs(k * .7 * sa), bh = Math.Abs(w * sa) + Math.Abs(k * .7 * ca); int c = at % 3, q = at / 3; One(c == 0 ? mx * mm + bw / 2 : c == 1 ? W / 2 : W - mx * mm - bw / 2, q == 0 ? my * mm + bh / 2 : q == 1 ? H / 2 : H - my * mm - bh / 2); }
                    s.Append("Q\n"); p.Contents.PrependContent().CreateStream(Encoding.ASCII.GetBytes("q\n")); p.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(s.ToString()));
                    // 透明度要登记在页面资源里
                    var res = p.Elements.GetDictionary("/Resources"); if (res == null) { res = new PdfDictionary(o); p.Elements["/Resources"] = res; } var eg = res.Elements.GetDictionary("/ExtGState"); if (eg == null) { eg = new PdfDictionary(o); res.Elements["/ExtGState"] = eg; } var gs = new PdfDictionary(o); gs.Elements["/ca"] = new PdfReal(alpha); eg.Elements[gn] = gs; done++;
                }
                o.Save(dst); return done;
            }
        }
    }
}
