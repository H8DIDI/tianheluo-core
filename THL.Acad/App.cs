using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;
using Autodesk.Windows;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

[assembly: ExtensionApplication(typeof(THL.Host.App))]
[assembly: CommandClass(typeof(THL.Host.Commands))]

namespace THL.Host;

/// <summary>
/// AutoCAD 启动时（THL.bundle 自动加载）建立「天河落」功能区选项卡：插件中心 + 每个分类一个面板（装/卸/停用后立刻同步，不用重启）。
/// 按钮发命令 THLRUN &lt;插件id&gt;，在文档上下文里运行（命令行也能直接敲）。
/// 启动和空闲回调里的任何错误都只写日志：宿主出问题不能影响 AutoCAD 启动和画图。
/// </summary>
public class App : IExtensionApplication
{
    static bool _ribbonHooked, _updateLaunched;

    // 真正的工作放在单独的方法里：万一缺程序集，JIT 时的异常也能在这里接住
    public void Initialize()
    {
        try { StartupCore(); }
        catch (System.Exception ex) { Log("启动失败\n" + ex); try { ReportStartupFailure(ex); } catch { } }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void StartupCore()
    {
#if NETFRAMEWORK
        InstallDependencyResolver();   // 要在第一次用到 Store（System.Text.Json）之前
#endif
        Step("建目录", () => Directory.CreateDirectory(Store.PluginsDir));
        Step("清理已装好的更新", HostUpdater.CleanupIfApplied);
        Step("清理装到一半的插件", Store.CleanupLeftovers);
        Log($"启动 · AutoCAD {AcadInfo.Year} ({AcApp.GetSystemVariable("ACADVER")}) · .NET {Environment.Version} · {AcadInfo.Fx} · 宿主 {HostUpdater.Current}");
        HookRibbon();
        // 切换工作空间时 AutoCAD 会重建功能区，自建的选项卡会丢：重新补上
        AcApp.SystemVariableChanged += (_, e) => { if (string.Equals(e.Name, "WSCURRENT", StringComparison.OrdinalIgnoreCase)) HookRibbon(); };
        // 有的版本退出时不一定调 Terminate，两处都接，只启动一次
        Step("登记退出事件", () => AcApp.QuitWillStart += (_, _) => LaunchPendingUpdate());
        Step("准备随启动插件", () => { AutoStart.Arm(); AcApp.Idle += RunAutoStart; });
        Step("测试收件箱", TestInbox.Start);
    }

    static void Step(string what, Action act)
    {
        try { act(); } catch (System.Exception ex) { Log(what + "失败（不影响其它功能）\n" + ex); }
    }

    /// <summary>启动失败：更新前的版本还在就给一个「恢复上一版」，用户不用自己重装。</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReportStartupFailure(System.Exception ex)
    {
        var bak = HostUpdater.LatestBackup();
        var text = $"天河落没有启动成功，AutoCAD 可以照常使用。\n\n{ex.GetType().Name}: {ex.Message}\n\n详细信息：{LogPath}";
        if (bak == null) { System.Windows.MessageBox.Show(text, "天河落 · 启动失败"); return; }
        var yes = System.Windows.MessageBox.Show(text + $"\n\n要恢复上一版（v{bak.Value.Version}）吗？关闭 AutoCAD 后自动恢复，已装插件和设置不受影响。", "天河落 · 启动失败", System.Windows.MessageBoxButton.YesNo);
        if (yes == System.Windows.MessageBoxResult.Yes) Log(HostUpdater.LaunchRollback(bak.Value.Dir, bak.Value.Version) ? $"已安排恢复到 v{bak.Value.Version}" : "安排恢复上一版失败");
    }

    static void RunAutoStart(object? sender, EventArgs e)
    {
        try { if (!AutoStart.RunNext(id => Launcher.Run(AcApp.DocumentManager.MdiActiveDocument, id, quiet: true))) AcApp.Idle -= RunAutoStart; }
        catch (System.Exception ex) { AcApp.Idle -= RunAutoStart; Log("随启动出错\n" + ex); }
    }

    public void Terminate() => LaunchPendingUpdate();

    /// <summary>有已下载的宿主更新：AutoCAD 退出后由独立脚本替换 THL.bundle（运行中的 DLL 无法替换自己）。</summary>
    static void LaunchPendingUpdate()
    {
        if (_updateLaunched) return;
        try { if (HostUpdater.LaunchApplierIfPending()) { _updateLaunched = true; Log("已启动宿主更新程序，AutoCAD 退出后将自动安装更新。"); } } catch { }
    }

    public static string LogPath => Path.Combine(Store.Root, "logs", "startup.log");

    public static void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            if (new FileInfo(LogPath) is { Exists: true, Length: > 1024 * 1024 }) File.Delete(LogPath);   // 不让日志无限变大
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch { }
    }

#if NETFRAMEWORK
    /// <summary>.NET Framework 只在 acad.exe 目录里找依赖：System.Text.Json 等随宿主带的 DLL 从宿主目录兜底加载。</summary>
    static void InstallDependencyResolver()
    {
        var dir = Path.GetDirectoryName(typeof(App).Assembly.Location)!;
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            try
            {
                var want = new AssemblyName(args.Name);
                var name = want.Name;
                if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
                var f = Path.Combine(dir, name + ".dll");
                if (!File.Exists(f)) return null;
                // 宿主带的版本比要的旧：不给，让插件用自己目录里的那份
                if (want.Version != null && AssemblyName.GetAssemblyName(f).Version < want.Version) return null;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.IsDynamic) continue;
                    var an = a.GetName();
                    if (string.Equals(an.Name, name, StringComparison.OrdinalIgnoreCase) && (want.Version == null || an.Version >= want.Version)) return a;
                }
                return Assembly.LoadFrom(f);
            }
            catch { return null; }
        };
    }
#endif

    // ---------------------------------------------------------------- 功能区
    /// <summary>功能区在 AutoCAD 启动后期才建好：等空闲时再建选项卡。</summary>
    static void HookRibbon()
    {
        if (_ribbonHooked) return;
        _ribbonHooked = true;
        AcApp.Idle += OnIdle;
    }

    static void OnIdle(object? sender, EventArgs e)
    {
        try
        {
            if (ComponentManager.Ribbon == null) return;   // 还没建好（或用户关了功能区），下次空闲再看
            AcApp.Idle -= OnIdle;
            _ribbonHooked = false;
            EnsureRibbon();
        }
        catch (System.Exception ex) { AcApp.Idle -= OnIdle; _ribbonHooked = false; Log("建功能区失败\n" + ex); }
    }

    public static void EnsureRibbon()
    {
        try
        {
            var rc = ComponentManager.Ribbon;
            if (rc == null) return;
            if (rc.FindTab(RibbonUi.TabId) == null) { rc.Tabs.Add(RibbonUi.CreateTab(RunCommandHandler.Instance)); Log("功能区已建立：选项卡「天河落」"); }
            SyncRibbon();
        }
        catch (System.Exception ex) { Log("建功能区失败\n" + ex); }
    }

    /// <summary>让功能区和磁盘上的已安装插件一致。顺序用插件中心「排序」里设的。</summary>
    public static void SyncRibbon()
    {
        try
        {
            var tab = ComponentManager.Ribbon?.FindTab(RibbonUi.TabId);
            if (tab == null) return;
            var slots = Store.SlotMap();
            var enabled = Store.List().Where(i => i.Enabled).OrderBy(p => slots.TryGetValue(p.Manifest.Id, out var n) ? n : int.MaxValue).ToList();
            RibbonUi.Sync(tab, enabled, RunCommandHandler.Instance);
        }
        catch (System.Exception ex) { Log("同步功能区失败\n" + ex); }
    }
}

/// <summary>
/// 自动测试收件箱：只有环境变量 THL_TEST=1 且设置了 THL_TEST_INBOX=&lt;目录&gt; 时才启用。
/// 空闲时每秒看一次目录，有 *.cmd 文件就读出内容（UTF-8，AutoCAD 命令行文字）、删掉文件、发给当前文档执行。
/// 用来在不碰屏幕的情况下驱动一个专门开的测试实例；正常使用不会启用。
/// </summary>
static class TestInbox
{
    static string? _dir;
    static DateTime _next;

    public static void Start()
    {
        if (Environment.GetEnvironmentVariable("THL_TEST") != "1") return;
        _dir = Environment.GetEnvironmentVariable("THL_TEST_INBOX");
        if (string.IsNullOrEmpty(_dir)) return;
        Directory.CreateDirectory(_dir);
        AcApp.Idle += Poll;
        App.Log("测试收件箱已启用：" + _dir);
    }

    static void Poll(object? sender, EventArgs e)
    {
        if (DateTime.Now < _next) return;
        _next = DateTime.Now.AddSeconds(1);
        try
        {
            var f = Directory.GetFiles(_dir!, "*.cmd").OrderBy(x => x, StringComparer.Ordinal).FirstOrDefault();
            if (f == null) return;
            var text = File.ReadAllText(f);
            File.Delete(f);
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            App.Log("测试收件箱执行 " + Path.GetFileName(f) + "：" + text.Replace("\n", "⏎"));
            if (doc != null) doc.SendStringToExecute(text, true, false, false);
            else if (text.StartsWith("OPEN ", StringComparison.Ordinal)) AcApp.DocumentManager.Open(text.Substring(5).Trim(), false);
        }
        catch (System.Exception ex) { App.Log("测试收件箱出错 " + ex.Message); }
    }
}

/// <summary>功能区按钮 → 往当前文档发命令（文档上下文里才能安全改图）；没有打开的图时直接在应用上下文里跑。</summary>
sealed class RunCommandHandler : ICommand
{
    public static readonly RunCommandHandler Instance = new();
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter)
    {
        try
        {
            var cmd = (parameter as RibbonButton)?.CommandParameter as string ?? parameter as string;
            if (string.IsNullOrWhiteSpace(cmd)) return;
            var doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc != null) { doc.SendStringToExecute("_" + cmd + "\n", true, false, true); return; }
            // 开始页（没有图纸）：插件中心、批量类插件也能用
            if (cmd == "THL") Commands.OpenCenter(null);
            else Launcher.Run(null, cmd!.Substring(cmd.IndexOf(' ') + 1));
        }
        catch (System.Exception ex) { App.Log("点按钮出错\n" + ex); }
    }
}

public class Commands
{
    /// <summary>THL：打开插件中心。</summary>
    [CommandMethod("THL", "THL", CommandFlags.Modal)]
    public void Center() => OpenCenter(AcApp.DocumentManager.MdiActiveDocument);

    /// <summary>THLRUN &lt;插件id&gt;[?参数]：运行一个已装插件。参数（key=value;key=value）给批处理/测试用，插件可以跳过对话框。</summary>
    [CommandMethod("THL", "THLRUN", CommandFlags.Modal)]
    public void RunPlugin() => RunTyped(sessionCommand: false);

    /// <summary>THLRUNS &lt;插件id&gt;：在应用级运行（plugin.json 写了 session 的插件，要打开、切换或关闭图纸）。一般由宿主自动选用。</summary>
    [CommandMethod("THL", "THLRUNS", CommandFlags.Session)]
    public void RunSessionPlugin() => RunTyped(sessionCommand: true);

    static void RunTyped(bool sessionCommand)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc == null) return;
        var r = doc.Editor.GetString(new PromptStringOptions("\n插件 id") { AllowSpaces = true });
        if (r.Status != PromptStatus.OK || string.IsNullOrWhiteSpace(r.StringResult)) return;
        var text = r.StringResult.Trim();
        if (!sessionCommand && Launcher.NeedsSession(text)) { doc.SendStringToExecute("_THLRUNS " + text + "\n", true, false, false); return; }
        Launcher.Run(doc, text);
    }

    /// <summary>THLROLLBACK：换回更新前的宿主版本。功能区出不来时也能在命令行用。</summary>
    [CommandMethod("THL", "THLROLLBACK", CommandFlags.Modal)]
    public void Rollback()
    {
        var ed = AcApp.DocumentManager.MdiActiveDocument?.Editor;
        if (ed == null) return;
        var bak = HostUpdater.LatestBackup();
        if (bak == null) { ed.WriteMessage("\n天河落：没有可以恢复的旧版本。\n"); return; }
        var ask = new PromptKeywordOptions($"\n把天河落从 v{HostUpdater.Current} 换回 v{bak.Value.Version}？已装插件和设置不变") { AllowNone = true };
        ask.Keywords.Add("Yes", "Y", "是(Y)"); ask.Keywords.Add("No", "N", "否(N)"); ask.Keywords.Default = "No";
        var r = ed.GetKeywords(ask);
        if (r.Status != PromptStatus.OK || r.StringResult != "Yes") return;
        ed.WriteMessage(HostUpdater.LaunchRollback(bak.Value.Dir, bak.Value.Version)
            ? "\n已安排好，关闭 AutoCAD 后自动换回，再打开就是旧版。\n"
            : "\n没能启动恢复程序（可能被安全软件拦截）。可以关闭 AutoCAD 后双击安装包里的「退回上一版.bat」。\n");
    }

    /// <summary>自动测试用（只有设置了环境变量 THL_TEST=1 才可用）：按 Id 找功能区按钮，走它真正的点击处理（和用户点按钮完全同一条路），并把功能区内容写进日志。</summary>
    [CommandMethod("THL", "THLTESTPRESS", CommandFlags.Modal)]
    public void TestPress()
    {
        if (Environment.GetEnvironmentVariable("THL_TEST") != "1") return;
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (ComponentManager.Ribbon?.FindTab(RibbonUi.TabId) == null) App.EnsureRibbon();
        var tab = ComponentManager.Ribbon?.FindTab(RibbonUi.TabId);
        if (tab != null) tab.IsActive = true;
        var dump = tab == null ? "功能区里没有「天河落」选项卡" :
            $"选项卡「{tab.Title}」：" + string.Join("；", tab.Panels.Select(p => p.Source.Title + " = " + string.Join("、", p.Source.Items.Select(i => i.Text?.Replace("\n", "") + "[" + i.Id + "]"))));
        App.Log("功能区检查：" + dump);
        var r = doc.Editor.GetString(new PromptStringOptions("\n按钮 Id") { AllowSpaces = false });
        if (r.Status != PromptStatus.OK) return;
        var btn = (tab == null ? null : RibbonUi.Buttons(tab))?.FirstOrDefault(b => b.Id == r.StringResult);
        if (btn == null) { App.Log("没找到按钮 " + r.StringResult); return; }
        App.Log($"测试点击按钮 {btn.Id}（{btn.Text}）→ {btn.CommandParameter}");
        btn.CommandHandler.Execute(btn);
    }

    public static void OpenCenter(Document? doc)
    {
        var win = new LauncherWindow();
        var snap = Environment.GetEnvironmentVariable("THL_SNAP_DIR");
        if (!string.IsNullOrEmpty(snap))
        {
            // 自动测试：窗口显示几秒（等商店清单加载）后截图存 launcher.png 并关闭
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    Directory.CreateDirectory(snap);
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(win);
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(win.ActualWidth * dpi.DpiScaleX), (int)(win.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                    // 先铺窗口背景（只渲染内容时背景是透明的，深色主题的白字会看不见）
                    var bg = new System.Windows.Media.DrawingVisual();
                    using (var dc = bg.RenderOpen())
                        dc.DrawRectangle(win.Background ?? System.Windows.Media.Brushes.White, null, new System.Windows.Rect(0, 0, win.ActualWidth, win.ActualHeight));
                    rtb.Render(bg);
                    rtb.Render((System.Windows.Media.Visual)win.Content);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using var fs = File.Create(Path.Combine(snap, "launcher.png"));
                    enc.Save(fs);
                }
                catch (System.Exception ex) { App.Log("截图失败 " + ex.Message); }
                win.Close();
            };
            win.Loaded += (_, _) => timer.Start();
        }
        try { AcApp.ShowModalWindow(win); }
        catch (System.Exception ex)
        {
            App.Log("插件中心出错\n" + ex);
            try { win.Close(); } catch { }
            System.Windows.MessageBox.Show(ex.GetType().Name + ": " + ex.Message + "\n\n可以重新打开插件中心再试。详细信息：" + App.LogPath, "天河落 · 插件中心出错");
        }
        App.EnsureRibbon();   // 装/卸/停用后，功能区立刻跟上
        if (win.RunTarget is not { } p) return;
        if (doc != null && p.Manifest.Session) doc.SendStringToExecute("_" + RibbonUi.CommandOf(p.Manifest) + "\n", true, false, true);
        else Launcher.Run(doc, p.Manifest.Id);
    }
}
