using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using KaifaTools.Kit;
using KaifaTools.Pano;
using SD = System.Drawing;

namespace KaifaTools.Commands;

/// <summary>在房间里或点选的位置出 360° 全景，存成能拖着看的网页和 2:1 全景图。</summary>
public class Pano360Command : KitCommand
{
    protected override string Title => "360 全景";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "用 Revit 的真实显示样式出图，不是照片级渲染。每个点位出六张图，大约十几秒。", "在选中的房间中心", "在平面上点位置", "用当前相机视图的位置"); if (m < 0) return; var pts = new List<(string N, XYZ P, XYZ F)>();
        if (m == 0) foreach (var r in c.SelectedOrPick(e => e is Room { Area: > 0 }, "房间").Cast<Room>()) { var p = (r.Location as LocationPoint)?.Point; if (p != null) pts.Add(($"{r.Number} {r.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString()}", p.At(r.Level?.ProjectElevation ?? p.Z), XYZ.BasisY)); }
        else if (m == 1) { if (c.View is not ViewPlan) throw new KitException("请先打开平面视图。"); double z = c.Level().ProjectElevation; try { for (int i = 1; i <= 50; i++) pts.Add(($"点位 {i}", c.PickPoint($"点第 {i} 个位置，按 Esc 结束").At(z), XYZ.BasisY)); } catch (Autodesk.Revit.Exceptions.OperationCanceledException) { } }
        else { if (c.View is not View3D { IsPerspective: true } v) throw new KitException("请先打开一个相机视图。"); var o = v.GetOrientation(); var f = o.ForwardDirection.Flat(); pts.Add((v.Name, o.EyePosition, f.GetLength() > 0.01 ? f.Normalize() : XYZ.BasisY)); }
        if (pts.Count == 0) return; var tpl = new[] { "不套" }.Concat(c.All<View3D>().Where(v => v.IsTemplate).Select(v => v.Name)).ToArray(); var a = new Ask(Title, $"{pts.Count} 个点位。", "pano-360"); if (m != 2) a.Num("eye", "眼睛离地高 mm", 1600, 100, 20000); a.Choice("st", "显示样式", new[] { "真实", "着色", "一致的颜色" }).Choice("tp", "视图样板", tpl).Num("px", "每面图片 像素", 1400, 300, 4000).Bool("eq", "另存 2:1 全景图（能传到全景平台）", true); if (!a.Show()) return; var fn = c.SaveFile("网页|*.html", d.Title + " 全景.html"); if (fn is null) return;
        var vt = c.All<ViewFamilyType>().FirstOrDefault(x => x.ViewFamily == ViewFamily.ThreeDimensional) ?? throw new KitException("项目里没有三维视图类型。"); string tmp = Path.Combine(Path.GetTempPath(), "thl-pano-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmp); int px = (int)a.N("px"); var res = new List<(string, string[])>(); var bad = new List<string>(); try
        {
            foreach (var (name, p0, fwd) in pts) try
                {
                    XYZ eye = m == 2 ? p0 : p0 + XYZ.BasisZ * K.Ft(a.N("eye")), r = fwd.CrossProduct(XYZ.BasisZ); var dirs = new[] { (fwd, XYZ.BasisZ), (r, XYZ.BasisZ), (-fwd, XYZ.BasisZ), (-r, XYZ.BasisZ), (XYZ.BasisZ, -fwd), (-XYZ.BasisZ, fwd) }; var files = new string[6]; Shot.Temp(c, () =>
                    {
                        for (int i = 0; i < 6; i++) { View3D v = null!; int k = i; c.Tx("相机", () => { v = View3D.CreatePerspective(d, vt.Id); if (a.I("tp") > 0) { v.ViewTemplateId = c.All<View3D>().First(x => x.IsTemplate && x.Name == tpl[a.I("tp")]).Id; d.Regenerate(); v.ViewTemplateId = ElementId.InvalidElementId; } v.SetOrientation(new ViewOrientation3D(eye, dirs[k].Item2, dirs[k].Item1)); v.DisplayStyle = a.I("st") switch { 0 => DisplayStyle.Realistic, 1 => DisplayStyle.ShadingWithEdges, _ => DisplayStyle.FlatColors }; v.CropBoxActive = true; v.CropBoxVisible = false; v.get_Parameter(BuiltInParameter.VIEWER_BOUND_ACTIVE_FAR)?.Set(0); }); Square(c, v); files[i] = Shot.Png(d, v.Id, Path.Combine(tmp, $"{res.Count}_{i}.png"), px); }
                    }); if (a.B("eq")) { int w = Math.Min(8192, px * 4); var im = PanoMath.Equi(files.Select(f => Pix(f, px)).ToList(), px, w); string nm = name; foreach (char ch in Path.GetInvalidFileNameChars()) nm = nm.Replace(ch, '_'); Jpg(im, w, w / 2, Path.Combine(Path.GetDirectoryName(fn)!, $"{Path.GetFileNameWithoutExtension(fn)} {nm}.jpg")); }
                    res.Add((name, files.Select(f => { string j = Path.ChangeExtension(f, ".jpg"); Jpg(Pix(f, px), px, px, j); return Convert.ToBase64String(File.ReadAllBytes(j)); }).ToArray()));
                }
                catch (Exception ex) when (ex is KitException or IOException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add($"{name}：{ex.Message}"); }
            if (res.Count == 0) throw new KitException("一个点位也没做成。\n" + string.Join("\n", bad.Take(4))); File.WriteAllText(fn, PanoMath.Html(d.Title + " 全景", res), new UTF8Encoding(false));
        }
        finally { try { Directory.Delete(tmp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } } c.Done($"{res.Count} 个点位做好了，一个网页就能看，手机也能打开：\n{fn}" + (a.B("eq") ? "\n每个点位的 2:1 全景图在同一个文件夹。" : ""), bad);
    }

    /// <summary>只读相机参数，不输出模型。</summary>
    private sealed class Cam : IExportContext
    {
        public double W, H, D; public RenderNodeAction OnViewBegin(ViewNode n) { using var k = n.GetCameraInfo(); if (k != null) { W = k.HorizontalExtent; H = k.VerticalExtent; D = k.TargetDistance; } return RenderNodeAction.Skip; }
        public bool Start() => true; public void Finish() { } public bool IsCanceled() => false; public void OnViewEnd(ElementId e) { } public RenderNodeAction OnElementBegin(ElementId e) => RenderNodeAction.Skip; public void OnElementEnd(ElementId e) { } public RenderNodeAction OnInstanceBegin(InstanceNode n) => RenderNodeAction.Skip; public void OnInstanceEnd(InstanceNode n) { } public RenderNodeAction OnLinkBegin(LinkNode n) => RenderNodeAction.Skip; public void OnLinkEnd(LinkNode n) { } public RenderNodeAction OnFaceBegin(FaceNode n) => RenderNodeAction.Skip; public void OnFaceEnd(FaceNode n) { } public void OnRPC(RPCNode n) { } public void OnLight(LightNode n) { } public void OnMaterial(MaterialNode n) { } public void OnPolymesh(PolymeshTopology n) { }
    }
    /// <summary>把相机裁剪框调成正好 90° 见方：读出真实视角，按比例缩放裁剪框，最多调五次。</summary>
    private static void Square(Ctx c, View3D v)
    {
        for (int i = 0; ; i++)
        {
            var k = new Cam(); using (var e = new CustomExporter(c.Doc, k) { IncludeGeometricObjects = false, ShouldStopOnError = false }) e.Export(new List<ElementId> { v.Id }); if (k.D <= 0 || k.W <= 0 || k.H <= 0) throw new KitException("读不到相机视角"); double fx = 2 * k.D / k.W, fy = 2 * k.D / k.H; if (Math.Abs(fx - 1) < 0.002 && Math.Abs(fy - 1) < 0.002) return; if (i == 5) throw new KitException("相机视角调不到 90°"); c.Tx("视角", () => { var b = v.CropBox; double hw = (b.Max.X - b.Min.X) / 2 * fx, hh = (b.Max.Y - b.Min.Y) / 2 * fy; b.Min = new XYZ(-hw, -hh, b.Min.Z); b.Max = new XYZ(hw, hh, b.Max.Z); v.CropBox = b; });
        }
    }
    private static int[] Pix(string f, int n) { using var s = new SD.Bitmap(f); using var b = new SD.Bitmap(n, n, SD.Imaging.PixelFormat.Format32bppRgb); using (var g = SD.Graphics.FromImage(b)) { g.Clear(SD.Color.White); g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.Half; g.DrawImage(s, 0, 0, n, n); } var k = b.LockBits(new SD.Rectangle(0, 0, n, n), SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppRgb); var r = new int[n * n]; for (int y = 0; y < n; y++) Marshal.Copy(k.Scan0 + y * k.Stride, r, y * n, n); b.UnlockBits(k); return r; }
    private static void Jpg(int[] p, int w, int h, string f) { using var b = new SD.Bitmap(w, h, SD.Imaging.PixelFormat.Format32bppRgb); var k = b.LockBits(new SD.Rectangle(0, 0, w, h), SD.Imaging.ImageLockMode.WriteOnly, SD.Imaging.PixelFormat.Format32bppRgb); for (int y = 0; y < h; y++) Marshal.Copy(p, y * w, k.Scan0 + y * k.Stride, w); b.UnlockBits(k); var c = SD.Imaging.ImageCodecInfo.GetImageEncoders().First(x => x.MimeType == "image/jpeg"); using var e = new SD.Imaging.EncoderParameters(1); e.Param[0] = new SD.Imaging.EncoderParameter(SD.Imaging.Encoder.Quality, 88L); b.Save(f, c, e); }
}
