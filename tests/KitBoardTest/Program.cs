using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using KaifaTools.ConcFace;
using KaifaTools.ElecCalc;
using KaifaTools.Kit;
using KaifaTools.PitEarth;

namespace KaifaTools { internal static class DpiFit { public static void Apply(Form f) { } public static float Scale(Control c) => 1f; } }
namespace KaifaTools.Kit
{
    internal sealed class KitException : Exception { public KitException(string m) : base(m) { } }
    internal sealed class Owner : IWin32Window { public static readonly Owner Me = new Owner(); public IntPtr Handle => IntPtr.Zero; }
    internal static class KitLog { public static readonly string File = ""; public static void Write(string t, Exception e) => Console.WriteLine(e); }
}

internal static class Program
{
    private static int _bad; private static string _out = "."; private static string _only = "";
    private static void Check(string n, bool ok, object? info = null) { if (!ok) _bad++; Console.WriteLine((ok ? "通过 " : "失败 ") + n + (ok ? "" : "  " + info)); }

    [STAThread]
    private static int Main(string[] a)
    {
        _out = a.Length > 0 ? a[0] : "."; _only = a.Length > 1 ? a[1] : ""; Directory.CreateDirectory(_out); Application.EnableVisualStyles();
        // 从默认参数测起。会删掉存着的参数，所以只在 CI 或 Linux 上跑，别在自己电脑上跑
        if (Environment.OSVersion.Platform != PlatformID.Unix && Environment.GetEnvironmentVariable("CI") == null) { Console.WriteLine("只在 CI 或 Linux 上跑。"); return 2; }
        string docs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "KaifaTools"); foreach (var id in new[] { "elec-calc", "conc-face", "pit-earth" }) { string p = Path.Combine(docs, id + ".txt"); if (File.Exists(p)) File.Delete(p); }

        if (Do("elec"))
        {
            var rnd = new Random(1); string[] ln = { "照明", "插座", "空调", "水泵", "风机" };
            var cs = Enumerable.Range(0, 3000).Select(i => new Circuit { Id = 1000 + i, Panel = "AL" + (i % 4 + 1), No = (i / 4 + 1).ToString(), Load = ln[i % 5], Va = 800 + rnd.Next(12000), Three = i % 5 > 2, Len = 10 + rnd.Next(60) }).ToList(); cs[3].Va = 900000; cs[3].Three = true; cs[7].Va = 0;
            var b = ElecBoard.Make("回路负荷与电缆选型", cs, new[] { "（不写）", "注释" }); int wrote = 0; b.Main("先勾选回路", r => { wrote = r.Count; return $"写回了 {r.Count} 个回路，可以 Ctrl+Z 撤销。"; }, r => $"写回 {r.Count} 个回路");
            using var f = Open(b, "elec"); Check("回路：读不到负荷的不列", b.Rows.Count == 2999, b.Rows.Count); var big = b.Rows.First(r => (long)r.Tag! == 1003); Check("回路：不够的标橙、不勾", big.Warn && !big.On, big.V[8]);
            string old = (string)b.Rows[0].V[7]!; Set(f, "3", "0.5"); Check("回路：改压降后重算", b.Rows.Any(r => (string)r.V[11]! == "电压降"), old); Set(f, "0.5", "abc"); Check("回路：填错有提示", b.Rows.Count == 0 && Text(f).Contains("要填数字")); Set(f, "abc", "3");
            Btn(f, "写回").PerformClick(); Wait(b, f); Check("回路：写回勾选的", wrote > 2900 && Text(f).Contains("写回了"), wrote); Shot(f, "elec-2");
        }
        if (Do("conc"))
        {
            int loads = 0; IEnumerable<string> Load(bool conc, List<Piece> into) { loads++; string[] c = { "结构柱", "结构框架", "楼板" }; for (int i = 0; i < 400; i++) { var p = new Piece { Id = i, Level = "F" + (i % 5 + 1), LevelNo = i % 5, Cat = c[i % 3], Type = new[] { "混凝土柱 500x500", "混凝土梁 300x600", "现浇板 120" }[i % 3] }; p.Faces.Add(new FaceArea { Kind = 2, Gross = 7.2, Net = 6 }); p.Faces.Add(new FaceArea { Kind = 1, Gross = 2, Net = 1.5 }); p.Faces.Add(new FaceArea { Kind = 0, Gross = 2, Net = 2 }); into.Add(p); yield return $"正在算第 {i} 个"; } }
            var b = ConcBoard.Make("模板与抹灰面积", "当前视图里的", Load, new[] { "注释" }); b.Pick("去图上框选", () => { }); b.Button("删除面板", _ => ""); b.Button("生成面板", _ => "", true); b.Main("面积写进参数", _ => "", r => $"面积写进 {r.Sum(x => ((List<long>)x.Tag!).Count)} 个构件");
            using var f = Open(b, "conc"); double All() => b.Rows.Sum(r => (double)r.V[4]!); Check("模板：侧面+底面", Math.Abs(All() - 3000) < 1e-6, All()); Pick(f, 3); Check("模板：加顶面", Math.Abs(All() - 3800) < 1e-6, All()); Pick(f, 2); Check("模板：只算侧面、没有重算几何", Math.Abs(All() - 2400) < 1e-6 && loads == 1, (All(), loads));
        }
        if (Do("pit"))
        {
            var src = Enumerable.Range(0, 6).Select(i => new Dug { Name = $"承台 CT{i + 1}（{5000 + i}）", Ids = { 5000 + i }, Hull = new List<P2> { new P2(i * 30, 0), new P2(i * 30 + 10, 0), new P2(i * 30 + 10, 10), new P2(i * 30, 10) }, Bottom = -8, Below = _ => 300 }).ToList(); var pits = new List<Pit>();
            var b = PitBoard.Make("基坑土方量", src, new List<string>(), null, 0, pits); b.Pick("选坑底轮廓线", () => { }); b.Pick("选基础、集水井", () => { }); b.Button("删除坑面", _ => ""); b.Main("生成坑面", _ => "", r => $"生成 {r.Count} 个坑面");
            using var f = Open(b, "pit"); double h = 8 + 100 / 304.8, w = 10 + 2 * 300 / 304.8, want = PitMath.Frustum(w, w, h, 0.33) * 0.0283168; Check("基坑：和棱台公式差 2% 以内", Math.Abs((double)b.Rows[0].V[6]! - want) < want * 0.02, (b.Rows[0].V[6], want)); Set(f, "0.33", "0"); Check("基坑：直壁", Math.Abs((double)b.Rows[0].V[6]! - w * w * h * 0.0283168) < 0.6, b.Rows[0].V[6]);
            using var e = PitBoard.Make("基坑土方量", new List<Dug>(), new List<string>(), null, 0, pits); e.Pick("选坑底轮廓线", () => { }); e.Pick("选基础、集水井", () => { }); e.Main("生成坑面", _ => ""); using var g = Open(e, "pit-empty");
        }
        foreach (var (id, clips) in new[] { ("elec", ElecBoard.Clips), ("conc", ConcBoard.Clips), ("pit", PitBoard.Clips) }) if (Do(id)) for (int i = 0; i < clips.Length; i++) { using var h = HowTo.Make("怎么用", clips); h.Show(); var d = All(h).OfType<DemoBox>().First(); d.Index = i; foreach (float t in new[] { .45f, .8f }) { d.Still = t; d.Refresh(); Shot(h, $"{id}-help-{i}-{(int)(t * 100)}"); } }
        Console.WriteLine(_bad == 0 ? "全部通过" : $"{_bad} 项失败"); return _bad;
    }

    private static bool Do(string id) => _only.Length == 0 || _only == id;
    private static Form Open(KitBoard b, string name)
    {
        var w = System.Diagnostics.Stopwatch.StartNew(); var f = b.Make(); var g = All(f).OfType<DataGridView>().First(); g.ColumnHeadersDefaultCellStyle.Font = g.DefaultCellStyle.Font = f.Font; /* mono 表格不会自己继承字体 */
        f.Show(); long a = w.ElapsedMilliseconds; Wait(b, f); Console.WriteLine($"{name}：窗口 {a} ms，算完 {w.ElapsedMilliseconds} ms，{b.Rows.Count} 行"); Shot(f, name); return f;
    }
    private static void Wait(KitBoard b, Form f) { var w = System.Diagnostics.Stopwatch.StartNew(); do { Application.DoEvents(); System.Threading.Thread.Sleep(5); } while (w.ElapsedMilliseconds < 450 || b.Busy && w.ElapsedMilliseconds < 20000); }
    private static void Set(Form f, string from, string to) { All(f).OfType<TextBox>().Where(t => t.Parent is Panel { AutoScroll: true }).First(t => t.Text == from).Text = to; var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 1500) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
    private static void Pick(Form f, int i) { All(f).OfType<ComboBox>().First().SelectedIndex = i; var w = System.Diagnostics.Stopwatch.StartNew(); while (w.ElapsedMilliseconds < 700) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
    private static Button Btn(Form f, string s) => All(f).OfType<Button>().First(b => b.Text.StartsWith(s));
    private static string Text(Form f) => string.Join("\n", All(f).OfType<Label>().Select(l => l.Text));
    private static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => new[] { x }.Concat(All(x)));
    private static void Shot(Form f, string n)
    {
        for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
        using var b = new Bitmap(f.Width, f.Height); using (var g = Graphics.FromImage(b)) g.CopyFromScreen(f.Left, f.Top, 0, 0, b.Size); b.Save(Path.Combine(_out, n + ".png"), ImageFormat.Png);
    }
}
