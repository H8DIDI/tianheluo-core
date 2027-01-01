using System.Reflection;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace THL.Host;

/// <summary>Revit 启动时建立「天河落」功能区；之后安装/卸载/停用插件会即时同步功能区（无需重启）。</summary>
public class App : IExternalApplication
{
    const string TabName = "天河落";
    static string _asmPath = "";
    static readonly Dictionary<string, PushButton> _buttons = new();              // 插件 id → 按钮
    static readonly Dictionary<int, string> _slotIds = new();                     // SlotNN 的编号 → 插件 id
    static readonly List<(RibbonPanel Panel, List<string> Ids, PulldownButton? More, List<string> MoreIds)> _panels = new();
    static PulldownButton? _fresh;                                                // 本次运行中新装的插件
    static readonly List<Shortcuts.Button> _shortcutButtons = new();
    static long _msPanels, _msSync;                                               // 启动各段用时，写进 startup.log

    internal static string? PluginOfButton(int slot) => _slotIds.TryGetValue(slot, out var id) ? id : null;

    public Result OnStartup(UIControlledApplication app)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var r = StartupCore(app);
            try { Egg.ArmAutoTest(app); } catch { }
            try { AutoStart.Arm(app); } catch (Exception ex) { Log("随启动准备失败（不影响宿主）：" + ex.Message); }
            Log($"启动成功 · Revit {app.ControlledApplication.VersionNumber} ({app.ControlledApplication.VersionBuild}) · .NET {Environment.Version} · 宿主 {typeof(App).Assembly.GetName().Version} · 用时 {clock.ElapsedMilliseconds} 毫秒（面板 {_msPanels}，图标文字 {_msSync}），{_buttons.Count} 个按钮");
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

    /// <summary>出错时记下同名依赖到底加载了哪一份（别家附加模块常带旧版）。</summary>
    static string LoadedDeps()
    {
        try
        {
            var names = new[] { "System.Runtime.CompilerServices.Unsafe", "System.Memory", "System.Text.Json", "System.Buffers" };
            return string.Join("; ", AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && names.Contains(a.GetName().Name)).Select(a => $"{a.GetName().Name} {a.GetName().Version} {a.Location}"));
        }
        catch (Exception ex) { return ex.Message; }
    }

    internal static string LogFile => LogPath;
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
        BuildHub(app, hub);
        try { HideHubText(); } catch (Exception ex) { Log("插件中心按钮的文字没藏掉（不影响使用）：" + ex.Message); }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try { Store.Batch(() => BuildPanels(app, tab)); } catch (Exception ex) { Log("功能区布局失败（不影响插件中心）：" + ex + "\n已加载的依赖：" + LoadedDeps()); }
        _msPanels = clock.ElapsedMilliseconds;
        SyncRibbon();
        _msSync = clock.ElapsedMilliseconds - _msPanels;
        if (tab != null)   // 退到「附加模块」时控件路径不一样，不设默认快捷键
            try
            {
                _shortcutButtons.Add(new Shortcuts.Button(Shortcuts.Center, $"CustomCtrl_%CustomCtrl_%{TabName}%天河落%THL_Open", "插件中心", TabName + ">天河落"));
                // 等界面起好（第一次空闲）再设：那时 Revit 的命令表里才有我们的按钮
                void Once(object? sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
                {
                    app.Idling -= Once;
                    try
                    {
                        if (!Shortcuts.ApplyLive(Store.HostRevitYear, _shortcutButtons, Log))
                            Shortcuts.ApplyToRevit(Store.HostRevitYear, _shortcutButtons, Log);
                    }
                    catch (Exception ex) { Log("默认快捷键设置失败（不影响宿主）：" + (ex.InnerException ?? ex).Message); }
                }
                app.Idling += Once;
            }
            catch (Exception ex) { Log("默认快捷键设置失败（不影响宿主）：" + ex.Message); }
        // 常用插件等 Revit 启动完、第一次空闲以后再在后台下载，不和启动抢磁盘和 CPU；装齐以后不再联网。
        // 这里不碰功能区（只能在 Revit 主线程改）
        void Download(object? sender, Autodesk.Revit.UI.Events.IdlingEventArgs args)
        {
            app.Idling -= Download;
            Task.Run(async () =>
            {
                try { await Task.Delay(5000).ConfigureAwait(false);
                    _ = Preset.KeepInstallingAsync(Log);   // 缺的常用插件装齐
                    await Preset.FollowHostAsync(HostUpdater.Current.ToString(), Log).ConfigureAwait(false); }   // 宿主刚换了新版：插件也跟着更新
                catch (Exception ex) { Log("常用插件自动安装出错：" + ex); }
            });
        }
        app.Idling += Download;
        return Result.Succeeded;
    }

    /// <summary>第一个面板：插件中心（一个不带字的大图标，AI 端口的开关在里面）；有新装插件时旁边出现「新装 ▾」。</summary>
    void BuildHub(UIControlledApplication app, RibbonPanel hub)
    {
        // 按钮上不写字只能事后隐藏（见 HideHubText）：Revit 的 API 不收空串、空格和零宽字符。
        var open = new PushButtonData("THL_Open", "插件中心", _asmPath, typeof(OpenLauncher).FullName);
        open.ToolTip = "插件中心：搜索、运行、安装、更新、停用和卸载天河落插件";
        open.LongDescription = "天河落 THL：Revit 插件宿主。";
        try { open.LargeImage = Icons.Logo(32); open.Image = Icons.Logo(16); } catch { }

        // AI 端口（MCP）：启动时只做准备，不开端口，开关在插件中心里；出错不影响宿主其它功能
        try { Mcp.McpHost.Init(app); }
        catch (Exception ex) { Log("AI 端口初始化失败（不影响插件中心）：" + ex); }

        var fresh = new PulldownButtonData("THL_Fresh", "新装 ▾") { ToolTip = "这次打开 Revit 后新装的插件；重启 Revit 后归到各自的面板" };
        try { fresh.LargeImage = Icons.Logo(32); fresh.Image = Icons.Logo(16); } catch { }
        hub.AddItem(open);
        // 堆叠至少要两个：垫一个看不见的格子，免得「新装」变成大图标
        var items = hub.AddStackedItems(fresh, new PulldownButtonData("THL_Pad_Hub", "更多 ▾"));
        items[1].Visible = false;
        _fresh = (PulldownButton)items[0];
        _fresh.Visible = false;
    }

    /// <summary>把插件中心大按钮下面的字藏起来。公开 API 做不到，用 Revit 自带的功能区控件库（AdWindows.dll）按名字找到它。
    /// 走反射、不加编译引用；找不到就保持带字，什么都不影响。</summary>
    static void HideHubText()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AdWindows")?.GetType("Autodesk.Windows.ComponentManager");
        var ribbon = type?.GetProperty("Ribbon")?.GetValue(null);
        static System.Collections.IEnumerable Many(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o) as System.Collections.IEnumerable ?? Array.Empty<object>();
        if (ribbon == null) return;
        foreach (var tab in Many(ribbon, "Tabs").Cast<object>())
            foreach (var panel in Many(tab, "Panels").Cast<object>())
            {
                var source = panel.GetType().GetProperty("Source")?.GetValue(panel);
                if (source == null) continue;
                foreach (var item in Many(source, "Items").Cast<object>())
                    if (item.GetType().GetProperty("Id")?.GetValue(item) is string id && id.EndsWith("%THL_Open", StringComparison.Ordinal))
                        item.GetType().GetProperty("ShowText")?.SetValue(item, false);
            }
    }

    /// <summary>启动时按用途建面板（见 Layout）。Revit 的功能区建好后不能挪动，顺序改动下次启动生效。</summary>
    void BuildPanels(UIControlledApplication app, string? tab)
    {
        try { Store.RetireMerged(Log); Store.AdoptNewLayout(); } catch (Exception ex) { Log("整理布局失败：" + ex.Message); }
        var installed = Store.List();
        var pending = Preset.Pending();
        var alive = installed.Select(i => i.Manifest.Id).Concat(pending.Select(i => i.Id)).ToList();
        Store.ReleaseMissingSlots(alive);
        // 顺序：用户在插件中心排过的在前，其余常用插件按默认顺序
        var slots = Store.SlotMap();
        var order = alive.OrderBy(id => slots.TryGetValue(id, out var n) ? n : int.MaxValue)
            .ThenBy(id => { int i = Array.FindIndex(Preset.Items, x => x.Id == id); return i < 0 ? int.MaxValue : i; }).ToList();
        Store.SetSlotOrder(order);

        var byId = installed.ToDictionary(i => i.Manifest.Id);
        var shown = order.Where(id => !byId.TryGetValue(id, out var p) || p.Enabled).Take(Store.MaxSlots)
            .Select(id => (id, byId.TryGetValue(id, out var p) ? Store.CategoryOf(p.Manifest) : ""));
        string Text(string id) => byId.TryGetValue(id, out var p) ? Store.RibbonName(p.Manifest) : Preset.ButtonText(id, Preset.Find(id)?.Name ?? id);
        // 屏幕多宽就排多宽（已按系统缩放折算）；关掉的面板不占地方
        double room = 0;
        try { room = System.Windows.SystemParameters.PrimaryScreenWidth; } catch { }
        var off = new HashSet<string>(Store.LoadConfig().HiddenPanels);
        foreach (var plan in Layout.Fit(shown, room, Text, off))
        {
            try
            {
                var panel = tab != null ? app.CreateRibbonPanel(tab, plan.Title) : app.CreateRibbonPanel(plan.Title);
                PulldownButton? more = null;
                var ids = new List<string>();
                for (int c = 0; c < plan.Columns.Count; c++)
                {
                    var column = plan.Columns[c];
                    var data = column.Select(id => id == null ? MoreData(plan.Title) : (RibbonItemData)NewButton(id, alive)!).ToList();
                    bool alone = data.Count == 1;                  // 单独一个会变成大图标：垫一个看不见的格子
                    if (alone) data.Add(new PulldownButtonData("THL_Pad_" + plan.Title + c, "更多 ▾"));
                    var items = data.Count == 2 ? panel.AddStackedItems(data[0], data[1]) : panel.AddStackedItems(data[0], data[1], data[2]);
                    for (int k = 0; k < column.Count; k++)
                        if (column[k] is { } id) { _buttons[id] = (PushButton)items[k]; ids.Add(id); Remember(id, plan.Title, inMore: false); }
                        else more = (PulldownButton)items[k];
                    if (alone) items[1].Visible = false;
                }
                if (more != null)
                    foreach (var id in plan.More) { _buttons[id] = more.AddPushButton(NewButton(id, alive)!); Remember(id, plan.Title, inMore: true); }
                _panels.Add((panel, ids, more, plan.More));
            }
            catch (Exception ex) { Log($"面板「{plan.Title}」创建失败：{ex.GetType().Name}: {ex.Message}"); }
        }
    }

    static PulldownButtonData MoreData(string panel)
    {
        var data = new PulldownButtonData("THL_More_" + panel, "更多 ▾") { ToolTip = panel + "：更多插件（在插件中心点「排序」可以换前面的）" };
        try { data.LargeImage = Icons.Logo(32); data.Image = Icons.Logo(16); } catch { }
        return data;
    }

    /// <summary>快捷键按控件路径认按钮，这里记下每个按钮的路径。</summary>
    static void Remember(string id, string panel, bool inMore)
    {
        var name = $"THL_Slot{1000 + Store.LoadConfig().Buttons[id]}";
        var commandId = inMore
            ? $"CustomCtrl_%CustomCtrl_%CustomCtrl_%{TabName}%{panel}%THL_More_{panel}%{name}"
            : $"CustomCtrl_%CustomCtrl_%{TabName}%{panel}%{name}";
        _shortcutButtons.Add(new Shortcuts.Button(id, commandId, Preset.ButtonText(id, Preset.Find(id)?.Name ?? Store.List().FirstOrDefault(p => p.Manifest.Id == id)?.Manifest.Name ?? id), TabName + ">" + panel));
    }

    /// <summary>给一个插件分配按钮类（每个插件编号固定）；名字和图标随后由 SyncRibbon 填。编号用完返回 null。
    /// 控件名从 1001 起：旧版「命令搜索」按槽位号认按钮，编号错开它就改用插件 id 运行，不会点错。</summary>
    static PushButtonData? NewButton(string id, ICollection<string> alive)
    {
        int n = Store.ButtonNumber(id, alive);
        if (n == 0) return null;
        _slotIds[n] = id;
        return new PushButtonData($"THL_Slot{1000 + n}", Preset.Find(id)?.Name ?? id, _asmPath, $"THL.Host.Slot{n:00}");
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
        Assembly? Resolve(string fullName)
        {
            try
            {
                var want = new AssemblyName(fullName);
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
        }
        // 谁先登记谁先答：Revit 自带或别家附加模块的处理器排在前面时，会把旧版 DLL 塞给我们
        // （12-31 实机：Revit 2019 里拿到 Unsafe 4.0.2.0，存设置就报错）。所以插到最前面答。
        // 用 LoadFrom 载入的 DLL（我们在 Revit 里就是）要依赖时 RequestingAssembly 是 null，分不清是谁要的：
        // 只答下面这几个基础库、且我们这份不低于所要的版本；明确是别家要的不碰。
        bool Ours(Assembly? a)
        {
            try { return a is { IsDynamic: false } && (a == typeof(App).Assembly || string.Equals(Path.GetDirectoryName(a.Location), dir, StringComparison.OrdinalIgnoreCase)); }
            catch { return false; }
        }
        var basics = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System.Runtime.CompilerServices.Unsafe", "System.Memory", "System.Buffers", "System.Numerics.Vectors", "System.Text.Json",
            "System.Text.Encodings.Web", "System.Threading.Tasks.Extensions", "Microsoft.Bcl.AsyncInterfaces",
        };
        bool Basic(string fullName)
        {
            try
            {
                var want = new AssemblyName(fullName);
                var f = Path.Combine(dir, want.Name + ".dll");
                return basics.Contains(want.Name) && File.Exists(f) && (want.Version == null || AssemblyName.GetAssemblyName(f).Version >= want.Version);
            }
            catch { return false; }
        }
        try
        {
            var field = typeof(AppDomain).GetField("_AssemblyResolve", BindingFlags.Instance | BindingFlags.NonPublic);
            ResolveEventHandler first = (_, args) => (args.RequestingAssembly == null ? Basic(args.Name) : Ours(args.RequestingAssembly)) ? Resolve(args.Name) : null;
            // 加锁：系统登记处理器时锁的也是这个对象，不锁的话别家同时在登记，我们这条可能被冲掉（2027-01-01 Revit 2019 偶发）
            lock (AppDomain.CurrentDomain)
                field?.SetValue(AppDomain.CurrentDomain, Delegate.Combine(first, field.GetValue(AppDomain.CurrentDomain) as ResolveEventHandler));
        }
        catch (Exception ex) { Log("依赖加载顺序没调成（一般不影响）：" + ex.Message); }
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(args.Name);
    }
#endif

    public Result OnShutdown(UIControlledApplication app)
    {
        Mcp.McpHost.Shutdown();
        // 有已下载的宿主更新：Revit 退出后由独立脚本替换文件（运行中的 DLL 无法替换自己）
        if (HostUpdater.LaunchApplierIfPending()) Log("已启动宿主更新程序，Revit 退出后将自动安装更新。");
        return Result.Succeeded;
    }

    /// <summary>让功能区和磁盘上的已安装插件一致：卸载/停用的隐藏，本次新装的放进「新装 ▾」。无需重启。</summary>
    public static void SyncRibbon()
    {
        if (_fresh == null) return;
        try { Store.Batch(SyncCore); }
        catch (Exception ex) { Log("功能区同步失败（不影响插件中心）：" + ex); }
    }

    static void SyncCore()
    {
        {
            Store.RetireMerged(Log);
            var installed = Store.List();
            var pending = Preset.Pending();
            Store.ReleaseMissingSlots(installed.Select(i => i.Manifest.Id).Concat(pending.Select(i => i.Id)));
            Store.MakeRoomForEnabled(installed.Where(i => i.Enabled).Select(i => i.Manifest.Id));
            var byId = installed.ToDictionary(i => i.Manifest.Id);

            foreach (var p in installed.Where(i => i.Enabled))
            {
                var id = p.Manifest.Id;
                Store.AssignSlot(id);
                if (!_buttons.ContainsKey(id))
                    try { if (NewButton(id, byId.Keys) is { } data) _buttons[id] = _fresh.AddPushButton(data); }
                    catch (Exception ex) { Log($"功能区按钮（{id}）创建失败：{ex.GetType().Name}: {ex.Message}"); }
            }

            var visible = new HashSet<string>();
            foreach (var kv in _buttons)
                try
                {
                    if (byId.TryGetValue(kv.Key, out var p) && p.Enabled) ConfigureButton(kv.Value, p);
                    else if (pending.FirstOrDefault(i => i.Id == kv.Key) is { } item) ConfigurePending(kv.Value, item);
                    else { kv.Value.Visible = false; continue; }
                    visible.Add(kv.Key);
                }
                catch (Exception ex) { Log($"功能区按钮（{kv.Key}）更新失败：{ex.GetType().Name}: {ex.Message}"); }   // 一个插件出错不影响后面的按钮

            var placed = new HashSet<string>();
            var hidden = Store.LoadConfig().HiddenPanels;
            foreach (var (panel, ids, more, moreIds) in _panels)
            {
                placed.UnionWith(ids); placed.UnionWith(moreIds);
                try
                {
                    bool anyMore = moreIds.Any(visible.Contains);
                    if (more != null) more.Visible = anyMore;
                    panel.Visible = !hidden.Contains(panel.Name) && (anyMore || ids.Any(visible.Contains));
                }
                catch { }
            }
            try { _fresh.Visible = visible.Any(id => !placed.Contains(id)); } catch { }
        }
    }

    static void ConfigurePending(PushButton btn, Preset.Item item)
    {
        btn.ItemText = Preset.ButtonText(item.Id, item.Name);
        btn.ToolTip = item.Name + "\n常用插件，正在后台下载；点一下会立即下载并运行。";
        try { var m = item.AsManifest(); btn.LargeImage = Icons.Generate(m, 32); btn.Image = Icons.Generate(m, 16); } catch { }
        btn.Visible = true;
    }

    static void ConfigureButton(PushButton btn, Installed p)
    {
        var name = Store.DisplayName(p.Manifest);
        var pitch = Store.PitchOf(p.Manifest.Id);
        var author = Store.AuthorOf(p.Manifest);
        btn.ItemText = Store.RibbonName(p.Manifest);
        // 提示第一行就是一句话看懂；附上作者；详细说明放到按住不放才出来的长说明里
        var tip = pitch?.Tip ?? (string.IsNullOrWhiteSpace(p.Manifest.Description) ? name : p.Manifest.Description);
        if (!string.IsNullOrWhiteSpace(author)) tip += $"\n作者：{author}";
        if (btn.ItemText != name) tip = name + "\n" + tip;      // 按钮上是短名，提示里给全名
        btn.ToolTip = tip;
        if (pitch != null && !string.IsNullOrWhiteSpace(p.Manifest.Description)) btn.LongDescription = p.Manifest.Description;
        try { btn.LargeImage = Icons.ForPlugin(p, 32); btn.Image = Icons.ForPlugin(p, 16); } catch { }
        btn.Visible = true;
    }
}
