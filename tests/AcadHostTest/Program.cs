using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Autodesk.Windows;

namespace THL.Host;

/// <summary>
///   AcadHostTest ui &lt;网站目录&gt; &lt;截图目录&gt;      功能区、商店、随启动、插件中心窗口。网站目录里有 pluginsacad.json、hostacad.json 和 dl/acad（tests/AcadHostTest/fetch_site.py 下载）
///   AcadHostTest stage &lt;THL.bundle&gt; &lt;hostacad.json&gt;   用这个 bundle 里真正的宿主 DLL 检查、下载更新，并像 AutoCAD 退出时那样启动更新程序
///   AcadHostTest rollback &lt;THL.bundle&gt;          用这个 bundle 里真正的宿主 DLL 安排退回上一版
/// 数据目录用环境变量 THL_HOME 指定。
/// </summary>
static class Program
{
    static int _failed;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "  通过  " : "  失败  ") + what); if (!ok) _failed++; }

    [STAThread]
    static int Main(string[] a)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("THL_HOME"))) { Console.WriteLine("要先设置 THL_HOME"); return 2; }
        try
        {
            switch (a.FirstOrDefault())
            {
                case "ui": Ui(a[1], a[2]); break;
                case "stage": Stage(a[1], a[2]); break;
                case "rollback": Rollback(a[1]); break;
                default: Console.WriteLine("ui / stage / rollback"); return 2;
            }
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
        Console.WriteLine(_failed == 0 ? "全部通过" : _failed + " 项失败");
        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- 真正的宿主 DLL
    static Type HostType(string bundle, string name)
    {
        var dir = Path.Combine(Path.GetFullPath(bundle), "Contents", AcadInfo.Fx);
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            var f = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        return Assembly.LoadFrom(Path.Combine(dir, "THL.Acad.dll")).GetType(name, true)!;
    }

    static T Wait<T>(object task) { var t = (Task)task; t.GetAwaiter().GetResult(); return (T)t.GetType().GetProperty("Result")!.GetValue(t)!; }

    static void Stage(string bundle, string manifest)
    {
        Store.SaveConfig(new Store.Config { HostUpdateUrl = Path.GetFullPath(manifest) });
        var u = HostType(bundle, "THL.Host.HostUpdater");
        Console.WriteLine("当前宿主 " + u.GetProperty("Current")!.GetValue(null) + " · " + AcadInfo.Fx + " · " + u.GetProperty("TargetDir")!.GetValue(null));
        var rel = Wait<object>(u.GetMethod("CheckAsync")!.Invoke(null, null)!);
        var ver = (string)rel.GetType().GetProperty("Version")!.GetValue(rel)!;
        Check((bool)u.GetMethod("IsNewer")!.Invoke(null, new object[] { ver })!, "发现新版本 " + ver);
        Wait<object>(u.GetMethod("DownloadAndStageAsync")!.Invoke(null, new object?[] { rel, (Action<string>)(m => Console.WriteLine("        " + m)) })!);
        Check((bool)u.GetMethod("LaunchApplierIfPending")!.Invoke(null, null)!, "已启动更新程序，等本进程退出");
    }

    static void Rollback(string bundle)
    {
        var u = HostType(bundle, "THL.Host.HostUpdater");
        var bak = u.GetMethod("LatestBackup", Type.EmptyTypes)!.Invoke(null, null);
        Check(bak != null, "找到上一版的备份");
        if (bak == null) return;
        var dir = bak.GetType().GetField("Item1")!.GetValue(bak); var ver = bak.GetType().GetField("Item2")!.GetValue(bak);
        Check((bool)u.GetMethod("LaunchRollback")!.Invoke(null, new[] { dir, ver })!, $"已安排退回 {ver}，等本进程退出");
    }

    // ---------------------------------------------------------------- 功能区、商店、窗口
    static void Ui(string site, string shots)
    {
        Directory.CreateDirectory(shots);
        Store.SaveConfig(new Store.Config { CatalogUrl = Path.GetFullPath(Path.Combine(site, "pluginsacad.json")), HostUpdateUrl = Path.GetFullPath(Path.Combine(site, "hostacad.json")) });
        RibbonLayout();
        var catalog = StoreFlow();
        RibbonObjects();
        StartupPlugins();
        CenterWindow(catalog, shots);
    }

    static void RibbonLayout()
    {
        Console.WriteLine("功能区排版");
        List<(string Id, string Cat)> Make(params (string Cat, int N)[] g) => g.SelectMany(x => Enumerable.Range(1, x.N).Select(i => (x.Cat + i, x.Cat))).ToList();
        string Show(IEnumerable<RibbonPlan.Panel<(string Id, string Cat)>> p) => string.Join(" ", p.Select(x => $"{x.Title}:{x.Direct.Count}+{x.More.Count}"));
        string Plan(List<(string Id, string Cat)> items) => Show(RibbonPlan.Build(items, x => x.Cat, new[] { "出图", "审图", "数据" }));
        Check(Plan(new()) == "", "没有插件");
        Check(Plan(Make(("数据", 1), ("出图", 9))) == "出图:9+0 数据:1+0", "10 个以内全部直接显示，分类按商店顺序");
        Check(Plan(Make(("出图", 9), ("审图", 4), ("数据", 1))) == "出图:3+6 审图:4+0 数据:1+0", "多了以后每类 3 个，只多一个时不做下拉");
        Check(Plan(Make(("新分类", 1), ("", 2), ("出图", 1))) == "出图:1+0 新分类:1+0 其它:2+0", "清单里没有的分类和没写分类的排后面");
    }

    static List<CatalogItem> StoreFlow()
    {
        Console.WriteLine("商店：读清单、搜索、安装、停用、卸载");
        var catalog = Store.FetchCatalogAsync().GetAwaiter().GetResult();
        Check(catalog.Count >= 6, $"读到 {catalog.Count} 个插件");
        string First(string q) => FuzzySearch.Rank(catalog, c => c.SearchDoc, q).FirstOrDefault()?.Id ?? "";
        Check(First("jxxtq") == "well-extract" && First("jingxinxi") == "well-extract", "首字母、拼音搜到 井信息提取");
        Check(First("瘦身") == "dwg-slim" && First("套图") == "dwg-underlay", "中文搜索");
        foreach (var c in catalog)
        {
            var m = Store.InstallFromCatalogAsync(c).GetAwaiter().GetResult();
            var p = Store.List().FirstOrDefault(x => x.Manifest.Id == m.Id);
            Check(p != null && File.Exists(p.DllPath) && Store.SignatureOf(p).Level == SigLevel.Verified, $"安装 {c.Name} {m.Version}（天河落签名，{AcadInfo.Fx} 的 DLL 在）");
        }
        Store.InstallFromCatalogAsync(catalog[0]).GetAwaiter().GetResult();
        Check(Store.List().Count == catalog.Count, "重复安装就是覆盖更新");
        var bad = JsonSerializer.Deserialize<CatalogItem>(JsonSerializer.Serialize(catalog[0]))!;
        bad.Sha256 = new string('0', 64);
        string? why = null;
        try { Store.InstallFromCatalogAsync(bad).GetAwaiter().GetResult(); } catch (Exception ex) { why = ex.Message; }
        Check(why != null && Store.List().Any(x => x.Manifest.Id == bad.Id), "校验不过的包拒绝安装，原来的还在");
        Store.SetEnabled("dwg-slim", false);
        Check(Store.List().Single(x => x.Manifest.Id == "dwg-slim").Enabled == false, "停用");
        Store.SetEnabled("dwg-slim", true);
        Store.Uninstall("dwg-slim");
        Check(Store.List().All(x => x.Manifest.Id != "dwg-slim") && !Directory.Exists(Path.Combine(Store.PluginsDir, "dwg-slim")), "卸载");
        return catalog;
    }

    sealed class Clicks : ICommand
    {
        public readonly List<string> Sent = new();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? p) => true;
        public void Execute(object? p) => Sent.Add((p as RibbonButton)?.CommandParameter as string ?? "?");
    }

    static Installed Fake(string id, string cat, bool session = false) => new() { Manifest = new Manifest { Id = id, Name = "插件" + id, Version = "1.0.0", Category = cat, Description = "说明", Session = session } };

    static void RibbonObjects()
    {
        Console.WriteLine("功能区对象（真的 AdWindows）");
        var click = new Clicks();
        var tab = RibbonUi.CreateTab(click);
        string Dump() => string.Join(" ", tab.Panels.Select(p => p.Source.Title + ":" + p.Source.Items.Count));
        Check(RibbonUi.Sync(tab, new List<Installed>(), click) && RibbonUi.Buttons(tab).Any(b => b.Id == "THL_P_EMPTY"), "没装插件时引导去商店：" + Dump());
        var real = Store.List();
        Check(RibbonUi.Sync(tab, real, click) && RibbonUi.Buttons(tab).Count(b => b.Id.StartsWith("THL_P_")) == real.Count, "每个已装插件一个按钮：" + Dump());
        Check(!RibbonUi.Sync(tab, real, click), "没变化时不重建");
        var many = Enumerable.Range(1, 30).Select(i => Fake("p" + i, i <= 20 ? "出图" : i <= 24 ? "审图" : "数据提取", session: i == 30)).ToList();
        RibbonUi.Sync(tab, many, click);
        var ids = RibbonUi.Buttons(tab).Select(b => b.Id).ToList();
        Check(many.All(p => ids.Contains("THL_P_" + p.Manifest.Id)) && ids.Distinct().Count() == ids.Count, "30 个插件都有按钮、不重复：" + Dump());
        Check(tab.Panels.First(p => p.Source.Title == "出图").Source.Items.OfType<RibbonSplitButton>().Single().Items.Count == 17, "多出来的在「更多」里");
        foreach (var id in new[] { "THL_P_p20", "THL_P_p30", "THL_OPEN" }) { var b = RibbonUi.Buttons(tab).First(x => x.Id == id); b.CommandHandler.Execute(b); }
        Check(string.Join("|", click.Sent) == "THLRUN p20|THLRUNS p30|THL", "按钮发出的命令：" + string.Join("|", click.Sent));
        Check(RibbonUi.Buttons(tab).All(b => b.LargeImage != null && b.Image != null), "按钮都有图标");
    }

    static void StartupPlugins()
    {
        Console.WriteLine("随 AutoCAD 启动");
        void Plugin(string id, bool startup)
        {
            var d = Path.Combine(Store.PluginsDir, id);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "plugin.json"), JsonSerializer.Serialize(new Manifest { Id = id, Name = id, Version = "1.0.0", Revit = "2018+", Dll = "x.dll", Entry = "X", Startup = startup }));
        }
        foreach (var id in new[] { "sa", "sb", "sc", "sd" }) Plugin(id, id != "sd");
        foreach (var id in new[] { "sa", "sb", "sc", "sd" }) Store.SetStartup(id, true);
        // 上次启动时 sc 把 AutoCAD 带崩了：留下了标记
        Directory.CreateDirectory(Path.Combine(Store.Root, "logs"));
        File.WriteAllText(Path.Combine(Store.Root, "logs", "startup-running-999999.txt"), "sc");
        var ran = new List<string>();
        AutoStart.Arm();
        while (AutoStart.RunNext(x => { ran.Add(x); return x.StartsWith("sb") ? throw new InvalidOperationException("坏了") : null; })) { }
        var cfg = Store.LoadConfig();
        Check(string.Join(",", ran) == "sa?startup=1,sb?startup=1", "只运行打开了的、支持的、没崩过的：" + string.Join(",", ran));
        Check(cfg.Startup.Contains("sa") && !cfg.Startup.Contains("sb") && !cfg.Startup.Contains("sc") && cfg.StartupErrors.Count == 2, "出错和崩溃的只关掉自己");
        foreach (var id in new[] { "sa", "sb", "sc", "sd" }) Store.Uninstall(id);
    }

    static void Pump(int ms)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); f.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(f);
    }

    static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var x in Find<T>(c)) yield return x;
        }
    }

    static void Shot(Window w, string file)
    {
        w.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        bmp.Render(bg); bmp.Render((Visual)w.Content);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

    static void CenterWindow(List<CatalogItem> catalog, string shots)
    {
        Console.WriteLine("插件中心窗口");
        var w = new LauncherWindow { ShowInTaskbar = false };
        w.Show();
        Pump(2500);
        List<string> Texts() => Find<TextBlock>(w).Where(t => t.IsVisible).Select(t => t.Text ?? "").ToList();
        Button? Btn(string text) => Find<Button>(w).FirstOrDefault(b => b.IsVisible && b.Content is string s && s.StartsWith(text));
        // 经过 Dispatcher 点：和真实点击一样，async 处理里 await 之后回到界面线程
        void Click(Button b) { w.Dispatcher.Invoke(() => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent))); Pump(2000); }
        void Press(string text) => Click(Btn(text)!);
        Shot(w, Path.Combine(shots, AcadInfo.Fx + "-installed.png"));
        Check(Texts().Any(t => t.Contains("宿主有新版本 v")), "横幅提示宿主有新版本");
        Check(!Texts().Any(t => t.Contains("Revit 启动") || t.Contains("关闭 Revit")), "界面上没有 Revit 字样的提示");
        Press("商店");
        Shot(w, Path.Combine(shots, AcadInfo.Fx + "-store.png"));
        var slim = catalog.Single(c => c.Id == "dwg-slim").Name;
        Check(Texts().Any(t => t.Contains(slim)) && Btn("出图") != null, "商店页列出插件和分类按钮");
        Click(Find<Button>(w).Single(b => b.IsVisible && b.Content as string == "安装"));   // 只有刚卸载的 DWG 瘦身是「安装」
        Check(Store.List().Any(x => x.Manifest.Id == "dwg-slim"), "点「安装」装上了，不用重启");
        Find<TextBox>(w).First().Text = "jxx";
        Pump(1200);
        Shot(w, Path.Combine(shots, AcadInfo.Fx + "-search.png"));
        Check(Texts().Any(t => t.Contains("井信息提取")) && !Texts().Any(t => t == slim), "窗口里搜首字母");
        Press("下载更新");
        Pump(1500);
        Check(HostUpdater.Pending() != null && Texts().Any(t => t.Contains("关闭 AutoCAD 后会自动安装")), "点「下载更新」后等关闭 AutoCAD 安装");
        w.Close();
        Check(App.Synced > 0, "功能区跟着同步");
    }
}
