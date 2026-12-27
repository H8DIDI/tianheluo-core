using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace THL.Host;

/// <summary>Revit 启动时建立「天河落」功能区；之后安装/卸载/停用插件会即时同步功能区（无需重启）。</summary>
public class App : IExternalApplication
{
    const string TabName = "天河落";
    public const int MaxSlots = Store.MaxSlots;
    static RibbonPanel? _panel;
    static PulldownButton? _more;
    static string _asmPath = "";
    static readonly Dictionary<int, PushButton> _buttons = new();       // 1..DirectSlots 直显
    static readonly Dictionary<int, PushButton> _moreButtons = new();   // DirectSlots+1..MaxSlots 在「更多 ▾」下拉

    public Result OnStartup(UIControlledApplication app)
    {
        try
        {
            var r = StartupCore(app);
            try { Egg.ArmAutoTest(app); } catch { }
            try { AutoStart.Arm(app); } catch (Exception ex) { Log("随启动准备失败（不影响宿主）：" + ex.Message); }
            Log($"启动成功 · Revit {app.ControlledApplication.VersionNumber} ({app.ControlledApplication.VersionBuild}) · .NET {Environment.Version} · 宿主 {typeof(App).Assembly.GetName().Version}");
            return r;
        }
        catch (Exception ex)
        {
            Log($"启动失败 · Revit {SafeVersion(app)} · .NET {Environment.Version}\n{ex}");
            try { ShowStartupError(ex); } catch { }
            return Result.Failed;
        }
    }

    /// <summary>启动失败：如果更新前的版本还在，给一个「恢复上一版」，用户不用自己重装。</summary>
    static void ShowStartupError(Exception ex)
    {
        var dlg = new Autodesk.Revit.UI.TaskDialog("天河落 · 启动失败")
        {
            MainContent = $"{ex.GetType().Name}: {ex.Message}\n\n详细信息已保存到：\n{LogPath}\n请把这个文件发给供应商。",
            CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Close,
        };
        var bak = HostUpdater.LatestBackup();
        if (bak != null) dlg.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink1, $"恢复上一版（v{bak.Value.Version}）", "关闭 Revit 后自动恢复，已装插件和设置不受影响。");
        if (dlg.Show() == Autodesk.Revit.UI.TaskDialogResult.CommandLink1 && bak != null)
            Log(HostUpdater.LaunchRollback(bak.Value.Dir, bak.Value.Version) ? $"已安排恢复到 v{bak.Value.Version}，Revit 关闭后执行" : "安排恢复上一版失败");
    }

    static string SafeVersion(UIControlledApplication app)
    {
        try { return $"{app.ControlledApplication.VersionNumber} ({app.ControlledApplication.VersionBuild})"; } catch { return "?"; }
    }

    static string LogPath => Path.Combine(Store.Root, "logs", "startup.log");

    internal static void Log(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            if (new FileInfo(LogPath) is { Exists: true, Length: > 1024 * 1024 }) File.Delete(LogPath);   // 不让日志无限变大
            File.AppendAllText(LogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n");
        }
        catch { }
    }

    Result StartupCore(UIControlledApplication app)
    {
        try { Directory.CreateDirectory(Store.PluginsDir); } catch { }
        try { HostUpdater.CleanupIfApplied(); } catch { }
        Store.CleanupLeftovers();
        RuntimePack.Cleanup();
        _asmPath = Assembly.GetExecutingAssembly().Location;
#if NETFRAMEWORK
        InstallDependencyResolver();
#endif

        // Revit 对 API 新建的选项卡数量有上限（装了很多插件的机器会用完名额，CreateRibbonTab 抛 InvalidOperationException）。
        // 建不出「天河落」选项卡时，退回 Revit 官方建议的做法：把面板放进「附加模块（Add-Ins）」选项卡。
        // 选项卡已存在（别的插件先建了同名「天河落」）也会抛异常：这种情况直接用已有的，不要退到附加模块。
        string? tab = TabName;
        try { app.CreateRibbonTab(TabName); }
        catch (Exception ex)
        {
            bool exists;
            try { app.GetRibbonPanels(TabName); exists = true; } catch { exists = false; }
            if (!exists)
            {
                tab = null;
                Log($"无法新建「{TabName}」选项卡，改放到「附加模块」选项卡：{ex.GetType().Name}: {ex.Message}");
            }
        }
        var hub = tab != null ? app.CreateRibbonPanel(tab, "天河落") : app.CreateRibbonPanel("天河落");
        var open = (PushButton)hub.AddItem(new PushButtonData("THL_Open", "插件中心", _asmPath, typeof(OpenLauncher).FullName)
        {
            ToolTip = "搜索、运行、安装、更新、停用和卸载天河落插件",
            LongDescription = "天河落 THL：Revit 插件宿主。",
        });
        try { open.LargeImage = Icons.Logo(32); open.Image = Icons.Logo(16); } catch { }
        SetHelp(open, "/install");

        // AI 端口（MCP）：启动时只做准备，不开端口；出错不影响宿主其它功能
        try
        {
            Mcp.McpHost.Init(app);
            var ai = (PushButton)hub.AddItem(new PushButtonData("THL_AiPort", "AI 端口", _asmPath, typeof(Mcp.OpenAiPortCommand).FullName)
            {
                ToolTip = "让 Claude / Cursor / WorkBuddy 等 AI 通过 MCP 读取和操作当前模型。点开后点「启动」即可；默认全权限，可在窗口里改成只读。",
            });
            try { var m = new Manifest { Name = "AI 端口", Glyph = "AI", Color = "#0EA5E9" }; ai.LargeImage = Icons.Generate(m, 32); ai.Image = Icons.Generate(m, 16); } catch { }
            SetHelp(ai, "/ai-port");
        }
        catch (Exception ex) { Log("AI 端口初始化失败（不影响插件中心）：" + ex); }

        _panel = tab != null ? app.CreateRibbonPanel(tab, "已装插件") : app.CreateRibbonPanel("已装插件");
        SyncRibbon();
        return Result.Succeeded;
    }


#if NETFRAMEWORK
    /// <summary>
    /// .NET Framework 不会按“版本号不同但名字相同”自动重定向（Revit 没有给我们的 DLL 配 binding redirect）：
    /// IronPython、System.Text.Json 各自引用的 System.Memory 等版本略有差别时会报“找不到程序集”。
    /// 这里按名字从宿主目录兜底加载，保证随宿主一起部署的依赖都能用。
    /// </summary>
    static void InstallDependencyResolver()
    {
        var dir = Path.GetDirectoryName(_asmPath)!;
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            try
            {
                var want = new AssemblyName(args.Name);
                var name = want.Name;
                if (name.EndsWith(".resources", StringComparison.OrdinalIgnoreCase)) return null;
                var f = Path.Combine(dir, name + ".dll");
                if (!File.Exists(f)) return null;
                // 已加载的同名程序集只有「版本不低于要求」才复用：老版本 Revit 里 Dynamo / pyRevit 常常先加载了
                // IronPython 2.7，按名字直接复用会把 2.7 当成 3.4 给我们，运行脚本时才炸。
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.IsDynamic) continue;
                    var an = a.GetName();
                    if (string.Equals(an.Name, name, StringComparison.OrdinalIgnoreCase)
                        && (want.Version == null || (an.Version != null && an.Version >= want.Version))) return a;
                }
                return Assembly.LoadFrom(f);
            }
            catch { return null; }
        };
    }
#endif

    public Result OnShutdown(UIControlledApplication app)
    {
        Mcp.McpHost.Shutdown();
        // 有已下载的宿主更新：Revit 退出后由独立脚本替换文件（运行中的 DLL 无法替换自己）
        if (HostUpdater.LaunchApplierIfPending()) Log("已启动宿主更新程序，Revit 退出后将自动安装更新。");
        return Result.Succeeded;
    }

    /// <summary>让功能区和磁盘上的已安装插件一致：前 18 个直显，其余进「更多 ▾」下拉；卸载/停用的隐藏。无需重启。</summary>
    public static void SyncRibbon()
    {
        if (_panel == null) return;
        try
        {
            var installed = Store.List();
            Store.ReleaseMissingSlots(installed.Select(i => i.Manifest.Id));
            Store.MakeRoomForEnabled(installed.Where(i => i.Enabled).Select(i => i.Manifest.Id));
            // 槽位 → 插件（只排已启用的；Store 的 Slots 顺序就是用户在插件中心拖出来的顺序）
            var bySlot = new Dictionary<int, Installed>();
            foreach (var p in installed.Where(i => i.Enabled))
            {
                int slot = Store.AssignSlot(p.Manifest.Id);
                if (slot >= 1 && slot <= Store.MaxSlots) bySlot[slot] = p;
            }
            bool needMore = bySlot.Keys.Any(s => s > Store.DirectSlots);
            if (needMore) EnsureMore();

            for (int slot = 1; slot <= Store.MaxSlots; slot++)
            {
                bool direct = slot <= Store.DirectSlots;
                var map = direct ? _buttons : _moreButtons;
                bySlot.TryGetValue(slot, out var p);
                try
                {
                    if (p == null) { if (map.TryGetValue(slot, out var hide)) hide.Visible = false; continue; }
                    if (!map.TryGetValue(slot, out var btn))
                    {
                        var data = new PushButtonData($"THL_Slot{slot:00}", p.Manifest.Name, _asmPath, $"THL.Host.Slot{slot:00}");
                        btn = direct ? (PushButton)_panel!.AddItem(data) : _more!.AddPushButton(data);
                        map[slot] = btn;
                    }
                    ConfigureButton(btn, p);
                }
                catch (Exception ex) { Log($"功能区第 {slot} 个按钮（{p?.Manifest.Id}）更新失败：{ex.GetType().Name}: {ex.Message}"); }   // 一个插件出错不影响后面的按钮
            }
            if (_more != null) try { _more.Visible = needMore; } catch { }
        }
        catch (Exception ex) { Log("功能区同步失败（不影响插件中心）：" + ex); }
    }

    /// <summary>第一次有插件溢出到第 19 位时，建一个「更多 ▾」下拉按钮。</summary>
    static void EnsureMore()
    {
        if (_more != null || _panel == null) return;
        var data = new PulldownButtonData("THL_More", "更多 ▾") { ToolTip = "更多已装插件（在插件中心拖动可调整哪些直显）" };
        _more = (PulldownButton)_panel.AddItem(data);
        try { _more.LargeImage = Icons.Logo(32); _more.Image = Icons.Logo(16); } catch { }
        SetHelp(_more, "/store");
    }

    /// <summary>F1 上下文帮助：鼠标停在按钮上按 F1，打开网站上对应的说明页（Autodesk 商店的要求）。
    /// 地址跟着 config.json 的 apiBase 走（内网部署时指向内网站点）。设置失败只记日志，不影响按钮。</summary>
    static void SetHelp(RibbonItem item, string path)
    {
        try { item.SetContextualHelp(new ContextualHelp(ContextualHelpType.Url, Store.ApiBase + path)); }
        catch (Exception ex) { Log($"按钮「{item.Name}」设置 F1 帮助失败：{ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>插件按钮的 F1 帮助：商店里有的插件打开它在网站上的详情页（/plugins/&lt;id&gt;），本地装的社区插件打开商店页。</summary>
    internal static string HelpPathFor(string id, bool inCatalog)
        => inCatalog && IsSafeId(id) ? "/plugins/" + Uri.EscapeDataString(id) : "/store";

    static bool IsSafeId(string id) => id.Length > 0 && id.All(c => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.');

    static void ConfigureButton(PushButton btn, Installed p)
    {
        var name = Store.DisplayName(p.Manifest);
        var pitch = Store.PitchOf(p.Manifest.Id);
        var author = Store.AuthorOf(p.Manifest);
        btn.ItemText = name;
        // 提示第一行就是一句话看懂；附上作者；详细说明放到按住不放才出来的长说明里
        var tip = pitch?.Tip ?? (string.IsNullOrWhiteSpace(p.Manifest.Description) ? name : p.Manifest.Description);
        if (!string.IsNullOrWhiteSpace(author)) tip += $"\n作者：{author}";
        btn.ToolTip = tip;
        if (pitch != null && !string.IsNullOrWhiteSpace(p.Manifest.Description)) btn.LongDescription = p.Manifest.Description;
        try { btn.LargeImage = Icons.ForPlugin(p, 32); btn.Image = Icons.ForPlugin(p, 16); } catch { }
        // 槽位按钮会换成别的插件，所以每次同步都重新设一遍 F1 帮助
        SetHelp(btn, HelpPathFor(p.Manifest.Id, Store.Cached(p.Manifest.Id) != null));
        btn.Visible = true;
    }
}
