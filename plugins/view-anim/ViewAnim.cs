using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Autodesk.Revit.DB;
using KaifaTools.Kit;
using KaifaTools.ViewAnim;
using SD = System.Drawing;

namespace KaifaTools.Commands;

/// <summary>三维视图做动画：剖切推进、环绕、逐层长高、从一个视角飞到另一个视角。导出图片序列、动图和网页。</summary>
public class ViewAnimCommand : KitCommand
{
    protected override string Title => "剖切与环绕动画";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; if (c.View is not View3D v || v.IsTemplate) throw new KitException("请先切换到一个三维视图。"); int m = Menu.Show(Title, "按当前三维视图的显示样式一张张导出，模型不会改动。", "剖切面推进（像切开蛋糕一样看进去）", "绕着模型转一圈", "从下往上长出来", "从当前视角飞到另一个三维视图"); if (m < 0) return; if ((m is 1 or 3) && v.IsPerspective) throw new KitException("环绕和飞行要用正交的三维视图，不能用相机视图。");
        var others = c.All<View3D>().Where(x => !x.IsTemplate && !x.IsPerspective && x.Id != v.Id).OrderBy(x => x.Name, StringComparer.CurrentCulture).ToList(); if (m == 3 && others.Count == 0) throw new KitException("项目里没有别的正交三维视图。先复制一个，转到想要的角度。"); var a = new Ask(Title, "帧数越多越顺，也越慢，一张大约一到几秒。", "view-anim-" + m); if (m == 0) a.Choice("dir", "切的方向", new[] { "从前往后（Y）", "从后往前（-Y）", "从左往右（X）", "从右往左（-X）", "从上往下（-Z）" }); if (m == 1) a.Num("deg", "转多少度", 360, -720, 720); if (m == 3) a.Choice("to", "目标视图", others.Select(x => x.Name).ToArray()); a.Num("n", "帧数", 48, 4, 600).Num("fps", "每秒几帧", 12, 1, 30).Num("px", "图片宽 像素", 1600, 300, 6000).Bool("gif", "另存一张动图（GIF）", true).Num("gw", "动图宽 像素", 800, 160, 1600); if (!a.Show()) return; var fn = c.SaveFile("网页|*.html", d.Title + " 动画.html"); if (fn is null) return; string dir = Path.Combine(Path.GetDirectoryName(fn)!, Path.GetFileNameWithoutExtension(fn) + "_图片"); Directory.CreateDirectory(dir); foreach (var o in Directory.GetFiles(dir, "????.png")) File.Delete(o);
        int n = (int)a.N("n"); var fr = new List<string>(); Shot.Temp(c, () =>
        {
            View3D q = null!; XYZ lo = XYZ.Zero, hi = XYZ.Zero; Transform T = Transform.Identity; var o0 = v.GetOrientation(); c.Tx("建视图", () =>
            {
                q = Shot.Copy(v); if (v.IsSectionBoxActive) { var b = v.GetSectionBox(); T = b.Transform; lo = b.Min; hi = b.Max; } else { (lo, hi) = Shot.Bounds(v); double g = K.Ft(100); lo -= new XYZ(g, g, g); hi += new XYZ(g, g, g); }
                // 裁剪框定死画面范围，不然每张图的大小都不一样
                if (!q.IsPerspective) { if (m is 0 or 2 && v.CropBoxActive) { } else { XYZ mid = T.OfPoint((lo + hi) / 2); double r = (hi - lo).GetLength() / 2 * 1.02; q.CropBoxActive = true; if (m == 1) q.SetOrientation(Eye(mid, o0.ForwardDirection, o0.UpDirection, r)); Crop(q, mid, m is 1 or 3 ? r : 0, lo, hi, T); } } q.CropBoxVisible = false;
            }); XYZ ce = T.OfPoint((lo + hi) / 2); double rad = (hi - lo).GetLength() / 2 * 1.02; var o1 = m == 3 ? others[a.I("to")].GetOrientation() : o0;
            for (int i = 0; i < n; i++)
            {
                double t = n > 1 ? (double)i / (m == 1 && Math.Abs(Math.Abs(a.N("deg")) - 360) < 0.1 ? n : n - 1) : 0; c.Tx("帧", () =>
                {
                    if (m is 0 or 2) { double k = 0.02 + 0.98 * t; XYZ s = hi - lo, x = lo, y = hi; if (m == 2) y = new XYZ(hi.X, hi.Y, lo.Z + s.Z * k); else { k = 1 - 0.98 * t; switch (a.I("dir")) { case 0: x = new XYZ(lo.X, hi.Y - s.Y * k, lo.Z); break; case 1: y = new XYZ(hi.X, lo.Y + s.Y * k, hi.Z); break; case 2: x = new XYZ(hi.X - s.X * k, lo.Y, lo.Z); break; case 3: y = new XYZ(lo.X + s.X * k, hi.Y, hi.Z); break; default: y = new XYZ(hi.X, hi.Y, lo.Z + s.Z * k); break; } } var b = q.GetSectionBox(); b.Transform = T; b.Min = x; b.Max = y; q.SetSectionBox(b); return; }
                    XYZ f, u; if (m == 1) { var r = Transform.CreateRotation(XYZ.BasisZ, a.N("deg") * Math.PI / 180 * t); f = r.OfVector(o0.ForwardDirection); u = r.OfVector(o0.UpDirection); } else { double e = t * t * (3 - 2 * t); (f, u) = Turn(o0, o1, e); } q.SetOrientation(Eye(ce, f, u, rad)); Crop(q, ce, rad, lo, hi, T);
                }); string file = Path.Combine(dir, $"{i + 1:0000}.png"); Shot.Png(d, q.Id, file, (int)a.N("px")); fr.Add(file);
            }
        }); int ms = (int)Math.Round(1000 / a.N("fps")); File.WriteAllText(fn, Gif.Html(fr.Select(f => Path.GetFileName(dir) + "/" + Path.GetFileName(f)).ToList(), Path.GetFileNameWithoutExtension(fn), ms), new UTF8Encoding(false)); string gf = ""; if (a.B("gif")) { int gw = (int)a.N("gw"), gh; using (var b = new SD.Bitmap(fr[0])) gh = Math.Max(16, b.Height * gw / b.Width); gf = Path.ChangeExtension(fn, ".gif"); Gif.Write(gf, gw, gh, fr.Select(f => Pix(f, gw, gh)), Math.Max(2, ms / 10)); }
        c.Say($"导出了 {fr.Count} 张图，双击网页就能播放：\n{fn}" + (gf.Length > 0 ? $"\n动图：{gf}（{new FileInfo(gf).Length / 1048576.0:0.#} MB）" : "") + "\n要做成视频，把图片文件夹导入剪映、PR 等软件的图片序列就行。");
    }

    private static ViewOrientation3D Eye(XYZ mid, XYZ f, XYZ u, double r) => new ViewOrientation3D(mid - f * (r * 3), u, f);
    /// <summary>两个朝向之间插值：前向和上向分别插值后重新正交。</summary>
    private static (XYZ F, XYZ U) Turn(ViewOrientation3D a, ViewOrientation3D b, double t)
    {
        XYZ fa = a.ForwardDirection, fb = b.ForwardDirection; XYZ ax = fa.CrossProduct(fb); double g = fa.AngleTo(fb); XYZ f; if (ax.GetLength() < 1e-6) { f = g < 1 ? fa : Transform.CreateRotation(a.UpDirection, Math.PI * t).OfVector(fa); } else f = Transform.CreateRotation(ax.Normalize(), g * t).OfVector(fa); XYZ u = a.UpDirection * (1 - t) + b.UpDirection * t; u -= f * u.DotProduct(f); if (u.GetLength() < 1e-3) { u = XYZ.BasisZ - f * f.Z; if (u.GetLength() < 1e-3) u = XYZ.BasisY; } return (f.Normalize(), u.Normalize());
    }
    /// <summary>设正交视图的裁剪框：r 大于 0 用固定半径，否则刚好包住范围框的八个角。</summary>
    private static void Crop(View3D q, XYZ mid, double r, XYZ lo, XYZ hi, Transform T)
    {
        var b = q.CropBox; var inv = b.Transform.Inverse; XYZ c = inv.OfPoint(mid); double x0 = c.X - r, x1 = c.X + r, y0 = c.Y - r * 0.62, y1 = c.Y + r * 0.62; if (r <= 0) { var p = Enumerable.Range(0, 8).Select(i => inv.OfPoint(T.OfPoint(new XYZ((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z)))).ToList(); x0 = p.Min(k => k.X); x1 = p.Max(k => k.X); y0 = p.Min(k => k.Y); y1 = p.Max(k => k.Y); double g = 0.03 * Math.Max(x1 - x0, y1 - y0); x0 -= g; x1 += g; y0 -= g; y1 += g; } b.Min = new XYZ(x0, y0, b.Min.Z); b.Max = new XYZ(x1, y1, b.Max.Z); q.CropBox = b;
    }
    private static int[] Pix(string f, int w, int h)
    {
        using var s = new SD.Bitmap(f); using var b = new SD.Bitmap(w, h, SD.Imaging.PixelFormat.Format32bppRgb); using (var g = SD.Graphics.FromImage(b)) { g.Clear(SD.Color.White); g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(s, 0, 0, w, h); } var k = b.LockBits(new SD.Rectangle(0, 0, w, h), SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppRgb); var r = new int[w * h]; for (int y = 0; y < h; y++) Marshal.Copy(k.Scan0 + y * k.Stride, r, y * w, w); b.UnlockBits(k); return r;
    }
}
