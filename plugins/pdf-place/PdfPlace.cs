using System.IO;
using Autodesk.Revit.DB;
using KaifaTools.Kit;

namespace KaifaTools.Commands;

/// <summary>一批 PDF、图片按页放进绘图视图或图纸。</summary>
public class PdfPlaceCommand : KitCommand
{
    protected override string Title => "PDF 图片批量放置";

    internal override void Run(Ctx c)
    {
        var d = c.Doc; int m = Menu.Show(Title, "放进来的是图片，不能编辑里面的线和字。", "每页一张绘图视图", "每页放到一张新图纸上", "全部放在当前视图里，自动排开", "按文件夹更新已放的图（同名文件换新）"); if (m < 0) return;
        // 放图片的接口 2020 才有，按名字找，2018、2019 上能装，打开时提示
        static Type T(string n) => typeof(Document).Assembly.GetType("Autodesk.Revit.DB." + n) ?? throw new KitException("Revit 2020 起才能用程序放 PDF 和图片，这个版本用不了。");
        static object St(string t, string m, params object[] a) { try { return T(t).InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public, null, null, a)!; } catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; } }
        static dynamic Opt(string f, int pg, double dpi)
        {   // 2021 起构造函数多了来源参数
            var t = T("ImageTypeOptions"); var c3 = t.GetConstructors().FirstOrDefault(x => x.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof(string)); dynamic o = c3 != null ? c3.Invoke(new object[] { f, false, Enum.Parse(c3.GetParameters()[2].ParameterType, "Import") }) : Activator.CreateInstance(t, f, false)!; if (IsPdf(f)) o.PageNumber = pg; o.Resolution = dpi; return o;
        }
        using var dlg = new System.Windows.Forms.OpenFileDialog { Title = "选文件，可以多选", Filter = "PDF 和图片|*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tif;*.tiff", Multiselect = true }; if (dlg.ShowDialog(Owner.Me) != System.Windows.Forms.DialogResult.OK) return; var files = dlg.FileNames.OrderBy(x => x, StringComparer.CurrentCulture).ToList(); var bad = new List<string>();
        if (m == 3) { var olds = c.All<ImageType>().ToList(); int k = 0; c.Tx(Title, () => { foreach (var f in files) foreach (var t in olds.Where(t => string.Equals(Path.GetFileName(t.Path), Path.GetFileName(f), StringComparison.OrdinalIgnoreCase))) try { ((dynamic)t).ReloadFrom(Opt(f, Math.Max(1, (int)((dynamic)t).PageNumber), 150)); k++; } catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException) { bad.Add($"{Path.GetFileName(f)}：{ex.Message}"); } }); c.Done($"更新了 {k} 张图。", bad); return; }
        var tb = c.Symbols(BuiltInCategory.OST_TitleBlocks); var a = new Ask(Title, $"{files.Count} 个文件。", "pdf-place-" + m).Text("pg", "PDF 页码（如 1-3,5；留空 = 全部）", "").Num("dpi", "清晰度 DPI", 150, 72, 600, "越高越清楚，模型文件也越大").Num("sc", "放大倍数（相对原尺寸）", 1, 0.01, 1000); if (m == 1) a.Choice("tb", "图框", new[] { "不用图框" }.Concat(tb.Select(K.TypeName)).ToArray()).Text("no", "图号前缀", "PDF-"); if (m == 2) a.Num("col", "每行几张", 3, 1, 50).Num("gap", "间距 mm（图纸上）", 20, 0, 1000); a.Bool("bk", "放在图元后面（背景）", true); if (!a.Show()) return;
        var pick = Pages(a.S("pg")); var jobs = new List<(string F, int P)>(); foreach (var f in files) { if (!IsPdf(f)) jobs.Add((f, 1)); else { int n = Count(f); foreach (int p in pick ?? Enumerable.Range(1, n > 0 ? n : 1)) if (n <= 0 || p <= n) jobs.Add((f, p)); if (n <= 0 && pick is null) bad.Add($"{Path.GetFileName(f)}：读不出页数，只放第 1 页。要放别的页请填页码"); } } if (jobs.Count == 0) throw new KitException("没有要放的页。"); if (jobs.Count > 300) throw new KitException($"有 {jobs.Count} 页，太多了，请分几次。");
        View? last = null; int ok = 0; double x = 0, y = 0, row = 0; int col = 0; XYZ at0 = m == 2 ? c.PickPoint("点左上角的位置") : XYZ.Zero; var vw = c.View; if (m == 2 && vw is View3D) throw new KitException("三维视图里放不了图片。"); c.Tx(Title, () =>
        {
            foreach (var (f, p) in jobs) using (var st = new SubTransaction(d))
                {
                    st.Start(); string nm = Path.GetFileNameWithoutExtension(f) + (IsPdf(f) ? $" 第{p}页" : ""); try
                    {
                        var t = (ImageType)St("ImageType", "Create", d, (object)Opt(f, p, a.N("dpi"))); View v = vw; XYZ at = XYZ.Zero; if (m == 0) v = K.Drafting(d, nm, 1); else if (m == 1) { var sh = ViewSheet.Create(d, a.I("tb") > 0 ? tb[a.I("tb") - 1].Id : ElementId.InvalidElementId); sh.Name = nm; var used = new HashSet<string>(c.All<ViewSheet>().Where(q => q.Id != sh.Id).Select(q => q.SheetNumber)); int i = 1; string s; do s = $"{a.S("no")}{i++:00}"; while (used.Contains(s)); sh.SheetNumber = s; v = sh; d.Regenerate(); var bb = new FilteredElementCollector(d, sh.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).FirstElement()?.get_BoundingBox(sh); if (bb != null) at = (bb.Min + bb.Max) / 2; }
                        dynamic im = St("ImageInstance", "Create", d, v, t.Id, Activator.CreateInstance(T("ImagePlacementOptions"), at, BoxPlacement.Center)!); im.EnableSnaps = false; if (Math.Abs(a.N("sc") - 1) > 1e-9) { im.LockProportions = true; im.Width *= a.N("sc"); } if (a.B("bk")) im.DrawLayer = (dynamic)Enum.Parse(T("DrawLayer"), "Background"); d.Regenerate(); if (m == 2) { double gap = K.Ft(a.N("gap")) * vw.Scale; if (col == (int)a.N("col")) { col = 0; x = 0; y -= row + gap; row = 0; } im.SetLocation(at0 + vw.RightDirection * x + vw.UpDirection * y, BoxPlacement.TopLeft); x += (double)im.Width + gap; row = Math.Max(row, (double)im.Height); col++; } last = v; ok++; st.Commit();
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.ApplicationException) { st.RollBack(); bad.Add($"{nm}：{ex.Message.Split('\n')[0]}"); }
                }
        }); if (ok > 0 && m < 2) c.Ui.ActiveView = last!; c.Done($"放好了 {ok} 页。", bad);
    }

    private static bool IsPdf(string f) => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
    /// <summary>1-3,5 → 1,2,3,5；空的返回 null。</summary>
    private static List<int>? Pages(string s) { s = s.Replace('，', ',').Replace(" ", ""); if (s.Length == 0) return null; var l = new List<int>(); foreach (var p in s.Split(',')) { var q = p.Split('-'); if (!int.TryParse(q[0], out int a) || !int.TryParse(q[q.Length - 1], out int b) || a < 1 || b < a || b > 5000 || q.Length > 2) throw new KitException("页码写法是 1-3,5。"); l.AddRange(Enumerable.Range(a, b - a + 1)); } return l.Distinct().ToList(); }
    /// <summary>数 PDF 页数：找页面树里最大的 /Count。对象流压缩过的读不到，返回 0。</summary>
    private static int Count(string f) { try { var s = System.Text.Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(f)); int n = System.Text.RegularExpressions.Regex.Matches(s, @"/Type\s*/Page(?![s\w])").Count, m = 0; foreach (System.Text.RegularExpressions.Match x in System.Text.RegularExpressions.Regex.Matches(s, @"/Count\s+(\d{1,5})(?=[^\d])")) m = Math.Max(m, int.Parse(x.Groups[1].Value)); return s.Contains("/Pages") && m > 0 && n > 0 ? Math.Min(n, m) : n; } catch (IOException) { return 0; } }
}
