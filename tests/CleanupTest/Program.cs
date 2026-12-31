using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using KaifaTools.Cleanup;
using KaifaTools.Kit;

namespace KaifaTools { internal static class DpiFit { public static void Apply(Form f) { } public static float Scale(Control c) => 1f; } }
namespace KaifaTools.Kit
{
    internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }
    internal sealed class Owner : IWin32Window { public static readonly Owner Me = new Owner(); public IntPtr Handle => IntPtr.Zero; }
    internal static class KitLog { public static readonly string File = ""; public static void Write(string t, Exception e) => Console.WriteLine(e); }
}

/// <summary>假模型：6000 项，第 7 项删不掉。</summary>
internal sealed class Fake : ICleanModel
{
    public readonly List<Item> Left = new List<Item>(); public int Ran;
    public string DocName => "教学楼 3 号.rvt"; public int WarningCount => Left.Count(i => i.Kind.Key != "purge");
    public Fake(int n)
    {
        int id = 351200; string[] cat = { "风管", "管道", "墙", "桥架" }; void A(string k, string name, string c, string note = "") => Left.Add(new Item(Kind.Of(k), ++id, name, c, note));
        for (int i = 0; i < 9; i++) A("dup", "矩形风管：送风 " + (400 + i * 50) + "x200", cat[i % 4], "和 " + (id - 40) + " 重叠");
        for (int i = 0; i < 5; i++) A("unjoin", "混凝土梁：300x600", "结构框架", "和 现浇板 120（342118）取消连接");
        for (int i = 0; i < 4; i++) A("offaxis", "基本墙：加气块 200", "墙", "偏了 0.0" + (i + 1) + "°，转正");
        A("mark", "单扇门：M0921", "门", "M1 改成 M1-2"); A("room_open", "办公室 203", "房间", "没有围合"); A("other", "地漏：DN50", "卫浴装置", "高亮显示的构件不在任何空间里。");
        for (int i = 0; i < n; i++) A("purge", (i % 3 == 0 ? "双扇防火门：FM" : i % 3 == 1 ? "矩形弯头：法兰 " : "基本墙：测试墙 ") + (i + 1), i % 3 == 0 ? "门" : i % 3 == 1 ? "风管管件" : "墙");
    }
    public IEnumerable<string> Scan(CleanRules r, List<Item> into)
    {
        yield return "正在读警告…"; into.AddRange(Left.Where(i => i.Kind.Key != "purge").Select(Copy));
        yield return "正在找未使用的族和类型，大模型要等一会儿…"; into.AddRange(Left.Where(i => i.Kind.Key == "purge").Select(Copy));
    }
    private static Item Copy(Item i) => new Item(i.Kind, i.Id, i.Name, i.Cat, i.Note);
    public CleanResult Run(CleanRules r, IList<Item> items, bool all, Action<string> p)
    {
        Ran++; var res = new CleanResult { WarningsBefore = WarningCount };
        foreach (var i in items) { p(i.Name); if (i.Id == 351207) { i.Note = "Revit 不允许删除（系统自带，或必须保留一个）"; res.Failed.Add(i); } else { Left.RemoveAll(x => x.Id == i.Id); if (i.Kind.Deletes) res.Deleted++; else res.Fixed++; } }
        res.WarningsAfter = WarningCount; return res;
    }
    public void Locate(IEnumerable<Item> i) { }
}

internal static class Program
{
    private static int _bad; private static string _out = ".";
    private static void Check(string n, bool ok, object? info = null) { if (!ok) _bad++; Console.WriteLine((ok ? "通过 " : "失败 ") + n + (ok ? "" : "  " + info)); }

    [STAThread]
    private static int Main(string[] a)
    {
        _out = a.Length > 0 ? a[0] : "."; Directory.CreateDirectory(_out);
        string C(string s) => CleanMath.Classify(s).Key;
        Check("警告分类", C("高亮显示的图元已连接，但不相交。") == "unjoin" && C("Highlighted elements are joined but do not intersect.") == "unjoin" && C("线稍微偏离轴，可能导致不准确。") == "offaxis" && C("Elements have duplicate \"Mark\" values.") == "mark" && C("Elements have duplicate \"Type Mark\" values.") == "other"
            && C("Highlighted lines overlap. One of them may be ignored when Revit finds room boundaries.") == "lines" && C("Multiple Rooms are in the same enclosed region.") == "room_multi" && C("Room is not in a properly enclosed region") == "room_open" && C("Room Tag is outside of its Room.") == "tag_out" && C("随便什么") == "other");
        var used = new HashSet<string> { "A1", "A1-2" }; Check("标记编号", CleanMath.NextMark("A1", "-", used) == "A1-3" && CleanMath.NextMark("A1", "-", used) == "A1-4");
        double R(double d) => d * Math.PI / 180; Check("转正", Math.Abs(CleanMath.Snap(Math.Cos(R(0.5)), Math.Sin(R(0.5)), 2) - R(0.5)) < 1e-9 && CleanMath.Snap(1, 1, 2) == 0 && CleanMath.Snap(1, 0, 2) == 0 && CleanMath.Snap(Math.Cos(R(1.5)), Math.Sin(R(1.5)), 1) == 0);
        double[] L(double x0, double y0, double z0, double x1, double y1, double z1) => new[] { x0, y0, z0, x1, y1, z1 };
        Check("线被盖住", CleanMath.Covers(L(0, 0, 0, 10, 0, 0), L(2, 0, 0, 5, 0, 0), .003) && !CleanMath.Covers(L(0, 0, 0, 10, 0, 0), L(2, .1, 0, 5, 0, 0), .003) && !CleanMath.Covers(L(0, 0, 0, 10, 0, 0), L(8, 0, 0, 12, 0, 0), .003) && !CleanMath.Covers(L(0, 0, 0, 10, 0, 0), L(2, 0, 1, 5, 0, 1), .003) && CleanMath.Covers(L(0, 0, 0, 0, 0, 9), L(0, 0, 5, 0, 0, 1), .003));
        var bad = new List<int>(); int tries = 0; CleanMath.Bisect(Enumerable.Range(0, 1000).ToList(), b => { tries++; return b.Contains(3) || b.Contains(700) ? "x" : null; }, (i, _) => bad.Add(i)); Check("对半定位", string.Join(",", bad) == "3,700" && tries < 60, tries);
        Check("不删的名字", new CleanRules { KeepNames = CleanRules.Words("公司标准、 图框；\n") }.Keeps("a图框b") && CleanRules.Words("、；").Length == 0);

        Application.EnableVisualStyles();
        var m = new Fake(60000); var f = new CleanForm(m, new CleanRules()); var gv = All(f).OfType<DataGridView>().First(); gv.ColumnHeadersDefaultCellStyle.Font = gv.DefaultCellStyle.Font = f.Font; /* mono 表格不会自己继承字体 */ var w = System.Diagnostics.Stopwatch.StartNew(); f.Show(); Application.DoEvents(); long open = w.ElapsedMilliseconds;
        Button B(string s) => All(f).OfType<Button>().First(b => b.Text.StartsWith(s));
        var go = All(f).OfType<Button>().First(b => b.Height == 38);
        void Wait(Func<bool> ok) { for (int i = 0; i < 2000 && !ok(); i++) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
        Wait(() => go.Enabled); Console.WriteLine($"6 万行：窗口 {open} ms 出来，{w.ElapsedMilliseconds} ms 填完");
        Shot(f, "clean-1"); Check("默认只勾稳妥的", go.Text == "删除 60009 项，修正 10 项", go.Text);
        var g = All(f).OfType<ListBox>().First(); g.SelectedIndex = 1; Shot(f, "clean-2"); B("全不选").PerformClick(); Check("只取消这一类", go.Text == "删除 60000 项，修正 10 项", go.Text);
        B("全选").PerformClick(); go.PerformClick(); Wait(() => go.Text == "先勾选要清理的"); g.SelectedIndex = 0; Shot(f, "clean-3");
        Check("清完：没做成的留着并写明原因", m.Ran == 1 && m.Left.Count == 3 && All(f).OfType<Label>().Any(l => l.Text.Contains("有 1 项没做成")), m.Left.Count);
        f.Close();
        int k = 0; foreach (var c in CleanHelp.Clips) { using var h = HowTo.Make("模型清理", CleanHelp.Clips); h.Show(); var d = All(h).OfType<DemoBox>().First(); d.Index = k; foreach (float t in new[] { .45f, .75f }) { d.Still = t; d.Refresh(); Shot(h, $"help-{k}-{(int)(t * 100)}"); } k++; }
        var tm = new System.Windows.Forms.Timer { Interval = 1200 }; tm.Tick += (_, _) => { tm.Stop(); foreach (Form x in Application.OpenForms.Cast<Form>().ToList()) { Shot(x, "settings"); x.Close(); } }; tm.Start(); CleanSettings.Edit(new CleanRules());
        Console.WriteLine(_bad == 0 ? "全部通过" : $"{_bad} 项失败"); return _bad;
    }
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));
    private static void Shot(Form f, string n)
    {
        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
        using var b = new Bitmap(f.Width, f.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Left, f.Top, 0, 0, b.Size); b.Save(Path.Combine(_out, n + ".png"), ImageFormat.Png);
    }
}
