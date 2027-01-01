namespace THL.Host;

/// <summary>默认常用插件：装好宿主第一次打开时自动从商店装上，功能区的按钮从第一次启动就在。
/// 每个只自动装一次（记在 config.json 的 presetDone），用户卸载后不会再装回来。
/// 2027-01 起全部默认装齐，不再按构件分；在后台一个个下，先下功能区上直接看得到的。</summary>
public static class Preset
{
    public sealed class Item
    {
        public string Id = "", Name = "", Glyph = "", Color = "", Panel = "";
        /// <summary>功能区和插件中心用这个名字，不用商店里的（商店改名之前先这样顶上）。</summary>
        public bool Rename;
        public Manifest AsManifest() => new() { Id = Id, Name = Name, Glyph = Glyph, Color = Color };
    }

    static Item I(string id, string name, string glyph, string color, string panel) => new() { Id = id, Name = name, Glyph = glyph, Color = color, Panel = panel };

    static Item Renamed(Item i) { i.Rename = true; return i; }

    /// <summary>功能区按钮上的短名（统一四个字左右，面板才整齐）；插件中心和商店仍用全名，悬停提示第一行也是全名。
    /// 表里没有的，原名本来就够短。</summary>
    public static readonly Dictionary<string, string> Short = new()
    {
        ["hanger-auto"] = "支架布置", ["cable-3d"] = "桥架电缆", ["rebar-bsw"] = "梁板配筋", ["infill-frame"] = "圈梁构柱",
        ["room-finish"] = "房间面层", ["tile-layout"] = "墙地铺贴", ["site-layout"] = "施工场布", ["join-batch"] = "合并连接", ["stud-frame"] = "布置龙骨", ["road-builder"] = "新建道路", ["mep-opening"] = "开洞套管",
        ["duct-snap"] = "排管贴井", ["duct-route"] = "排管避让", ["duct-elev"] = "排管标高", ["well-depth"] = "井深校正",
        ["wall-kit"] = "墙柱调整", ["elem-split"] = "构件分段", ["mep-focus"] = "管综三维", ["link-bar"] = "链接开关",
        ["id-walk"] = "清单定位", ["section-box-fit"] = "局部剖切", ["why-hidden"] = "隐藏原因", ["spot-level"] = "管线高程",
        ["well-annotate"] = "大样标注", ["anno-avoid"] = "标注避让", ["panel-sld"] = "系统图纸", ["well-sheets"] = "井展开图",
        ["sheet-organize"] = "图纸编号", ["opening-detail"] = "门窗大样", ["room-unfold"] = "墙面展开", ["int-elevs"] = "房间立面",
        ["export-dwg"] = "图纸导出", ["plan-batch"] = "批量平面", ["mep-clash"] = "管线碰撞", ["clash-any"] = "碰撞检查",
        ["model-cleanup"] = "模型清理", ["elec-calc"] = "负荷计算", ["conc-face"] = "模板抹灰", ["pit-earth"] = "基坑土方",
        ["circuit-kit"] = "电气回路", ["schedule-excel"] = "表格互导", ["family-rename"] = "改名工具", ["project-element-count"] = "构件统计", ["view-type-count"] = "视图统计", ["wall-type-length"] = "墙长统计",
        ["export-nwc"] = "NWC导出", ["web-preview"] = "网页漫游", ["model-export"] = "模型导出", ["lan-view"] = "扫码看模型", ["rebar-3d-view"] = "钢筋三维",
        ["mep-vt-kit"] = "视图样板", ["cad-place"] = "识图布点", ["pile-cushion"] = "木桩垫层", ["issue-manager"] = "图纸签发", ["pipe-connect"] = "管线连接",
    };

    /// <summary>按钮上的字：短名表里有就用；没有的从全名里取，最多六个字宽，免得一个长名字把整个面板撑宽、把后面的面板挤出屏幕。</summary>
    public static string ButtonText(string id, string name)
    {
        if (Short.TryGetValue(id, out var s)) return s;
        var cut = name.Split('（', '(', '·', '：', '，')[0].Trim();
        if (cut.Length == 0) cut = name.Trim();
        if (cut.Length == 0) return id;
        if (Layout.TextWidth(cut) <= 6 * Layout.CharWidth) return cut;
        int n = cut.Length;
        while (n > 1 && Layout.TextWidth(cut.Substring(0, n)) > 5 * Layout.CharWidth) n--;
        return cut.Substring(0, n).TrimEnd() + "…";
    }

    /// <summary>已经并进别处的旧插件：新工具装着（且版本够新）时，旧的自动停用一次，功能区只留新工具。
    /// 只是停用，插件中心里随时能再打开。</summary>
    public static readonly (string Into, string MinVersion, string[] Old)[] Merged =
    {
        ("break-tool", "0.3.1", new[] { "mep-break", "bank-break", "curtain-split" }),      // 只做两点打断（用户定的），旧的单点断开不带过来
        ("mep-bridge", "0.7.0", new[] { "mep-detour", "mep-hop", "mep-outline", "mep-corridor", "bank-detour", "bank-hop" }),
        ("mep-tidy", "0.4.0", new[] { "match-elevation", "mep-align", "diffuser-ceiling", "elev-align", "mep-spread", "mep-layer" }),
        ("clash-any", "0.3.0", new[] { "mep-clash" }),
    };

    /// <summary>现在该停用哪些旧插件。done 是停用过的：用户自己又打开的不再动。</summary>
    public static List<string> ToRetire(IReadOnlyCollection<(string Id, string Version)> enabled, ICollection<string> done)
    {
        var result = new List<string>();
        foreach (var (into, min, old) in Merged)
            if (enabled.Any(e => e.Id == into && System.Version.TryParse(e.Version, out var v) && v >= new System.Version(min)))
                result.AddRange(old.Where(o => !done.Contains(o) && enabled.Any(e => e.Id == o)));
        return result;
    }

    /// <summary>顺序就是面板里的默认顺序。这里的编号必须在两份商店清单里都有。</summary>
    public static readonly Item[] Items =
    {
        I("hanger-auto", "支吊架布置", "架", "#006EDC", Layout.Build),
        I("cable-3d", "桥架电缆实体", "桥", "#006EDC", Layout.Build),
        I("rebar-bsw", "梁板墙批量配筋", "梁", "#006EDC", Layout.Build),
        I("brick-layout", "砌体排砖", "砌", "#006EDC", Layout.Build),
        I("room-finish", "房间装修面层生成", "房", "#006EDC", Layout.Build),
        I("infill-frame", "二次结构布置", "二", "#006EDC", Layout.Build),
        I("tile-layout", "墙地砖铺贴排版", "墙", "#006EDC", Layout.Build),
        I("stud-frame", "龙骨布置", "龙", "#006EDC", Layout.Build),
        I("road-builder", "道路生成", "道", "#006EDC", Layout.Build),
        I("site-layout", "施工场地布置", "施", "#006EDC", Layout.Build),

        I("mep-bridge", "连接工具", "接", "#006EDC", Layout.Edit),
        I("break-tool", "打断工具", "断", "#D9650A", Layout.Edit),
        I("mep-tidy", "整理工具", "整", "#006EDC", Layout.Edit),
        I("mep-opening", "管线开洞与套管", "管", "#006EDC", Layout.Edit),
        Renamed(I("join-batch", "批量连接", "批", "#006EDC", Layout.Edit)),
        I("wall-kit", "墙柱梁调整", "墙", "#006EDC", Layout.Edit),
        I("elem-split", "构件分段打断", "构", "#006EDC", Layout.Edit),
        I("topo-fit", "地形贴合", "地", "#006EDC", Layout.Edit),
        I("duct-snap", "排管贴井内壁", "贴", "#006EDC", Layout.Edit),
        I("duct-route", "排管竖向避让优化", "避", "#006EDC", Layout.Edit),
        I("duct-elev", "排管标高批量调整", "标", "#006EDC", Layout.Edit),
        I("well-depth", "井深校正", "深", "#006EDC", Layout.Edit),

        I("mep-focus", "管综三维助手", "聚", "#006EDC", Layout.Look),
        I("link-bar", "链接开关条", "链", "#006EDC", Layout.Look),
        I("id-walk", "ID 清单定位", "I", "#006EDC", Layout.Look),
        I("section-box-fit", "局部三维剖切框", "局", "#006EDC", Layout.Look),
        I("why-hidden", "构件为什么看不见", "构", "#006EDC", Layout.Look),
        I("rebar-3d-view", "钢筋实体显示", "筋", "#006EDC", Layout.Look),

        I("spot-level", "管线高程点", "高", "#006EDC", Layout.Anno),
        I("well-annotate", "井大样标注", "标", "#006EDC", Layout.Anno),
        I("tag-tidy", "标记整理", "整", "#006EDC", Layout.Anno),
        I("anno-avoid", "标注综合避让", "让", "#006EDC", Layout.Anno),

        I("sheet-organize", "图纸归类编号", "归", "#006EDC", Layout.Sheet),
        I("export-dwg", "图纸批量导出", "DWG", "#006EDC", Layout.Sheet),
        I("sheet-manager", "图纸管理", "图", "#006EDC", Layout.Sheet),
        I("plan-batch", "批量生成平面图", "平", "#006EDC", Layout.Sheet),
        I("view-manager", "视图管理", "视", "#006EDC", Layout.Sheet),
        I("opening-detail", "门窗大样与门窗表", "门", "#006EDC", Layout.Sheet),
        I("int-elevs", "房间室内立面一键生成", "房", "#006EDC", Layout.Sheet),
        I("room-unfold", "房间墙面展开图", "房", "#006EDC", Layout.Sheet),
        I("panel-sld", "配电箱系统图", "配", "#006EDC", Layout.Sheet),
        I("well-sheets", "井展开图生成", "展", "#006EDC", Layout.Sheet),

        I("clash-any", "任意类别碰撞检查", "任", "#006EDC", Layout.Check),
        I("model-cleanup", "模型清理瘦身", "清", "#006EDC", Layout.Check),

        I("elec-calc", "回路负荷与电缆选型", "回", "#006EDC", Layout.Calc),
        I("conc-face", "模板与抹灰面积", "模", "#006EDC", Layout.Calc),
        I("pit-earth", "基坑土方量", "基", "#006EDC", Layout.Calc),
        I("quantity-export", "框选提量", "量", "#006EDC", Layout.Calc),

        I("circuit-kit", "电气回路批量工具", "电", "#006EDC", Layout.Data),
        I("schedule-excel", "明细表Excel互导", "表", "#006EDC", Layout.Data),
        I("family-rename", "族与类型批量改名", "名", "#006EDC", Layout.Data),

        // NWC 导出要另装 Autodesk 导出组件，不默认带，要用的人在插件中心装
        I("web-preview", "模型网页预览漫游", "网", "#006EDC", Layout.Share),
        I("lan-view", "局域网扫码看模型", "扫", "#006EDC", Layout.Share),
        I("model-export", "IFC 与三维格式批量导出", "IFC", "#006EDC", Layout.Share),

        I("desk-cat", "工位猫", "猫", "#006EDC", Layout.Tools),
        Renamed(I("news-nook", "今日瞅瞅", "瞅", "#006EDC", Layout.Tools)),
        Renamed(I("desk-pulse", "工位操", "操", "#006EDC", Layout.Tools)),
        I("task-hud", "毒舌待办", "毒", "#006EDC", Layout.Tools),
        Renamed(I("word-float", "单词扭蛋", "蛋", "#006EDC", Layout.Tools)),
        I("cmd-search", "命令搜索", "搜", "#006EDC", Layout.Tools),
    };

    public static Item? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    /// <summary>还没自动装过、现在也没装的常用插件（功能区先放占位按钮）。</summary>
    public static List<Item> Pending()
    {
        var cfg = Store.LoadConfig();
        var done = new HashSet<string>(cfg.PresetDone);
        var installed = new HashSet<string>(Store.List().Select(p => p.Manifest.Id));
        return Items.Where(i => !done.Contains(i.Id) && !installed.Contains(i.Id)).ToList();
    }

    /// <summary>下载顺序：每个面板排在前面的先下（直接露在功能区上），收在「更多」里的后下。</summary>
    public static List<Item> DownloadOrder(IEnumerable<Item> items)
    {
        var rank = Items.GroupBy(i => i.Panel).SelectMany(g => g.Select((i, n) => (i.Id, n))).ToDictionary(x => x.Id, x => x.n);
        return items.OrderBy(i => rank[i.Id]).ToList();
    }

    /// <summary>已装几个、缺几个（缺的里面 Waiting 个还没下完，其余是用户卸载过的）。</summary>
    public static (int Installed, int Missing, int Waiting) Progress()
    {
        var installed = new HashSet<string>(Store.List().Select(p => p.Manifest.Id));
        int have = Items.Count(i => installed.Contains(i.Id));
        return (have, Items.Length - have, Pending().Count);
    }

    /// <summary>用户自己点「补齐」：卸载过的常用插件也重新装。</summary>
    public static void Restore()
    {
        var installed = new HashSet<string>(Store.List().Select(p => p.Manifest.Id));
        var cfg = Store.LoadConfig();
        if (cfg.PresetDone.RemoveAll(id => !installed.Contains(id)) > 0) Store.SaveConfig(cfg);
    }

    static readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>把还没装过的常用插件装上。一个失败不影响其它，下次启动再试。返回没装成的个数。</summary>
    public static async Task<int> InstallMissingAsync(Action<string>? log = null)
    {
        MarkDone(Store.List().Select(p => p.Manifest.Id).Where(id => Find(id) != null).ToList());
        var todo = DownloadOrder(Pending());
        if (todo.Count == 0) return 0;
        List<CatalogItem> catalog;
        try { catalog = await Store.CatalogAsync().ConfigureAwait(false); }
        catch (Exception ex) { LastError = ex; log?.Invoke($"还有 {todo.Count} 个常用插件没下（读不到商店清单，联网后接着下）：" + Store.Describe(ex)); return todo.Count; }
        int failed = 0, inRow = 0;
        foreach (var item in todo)
        {
            try { await InstallOneAsync(item.Id, catalog).ConfigureAwait(false); inRow = 0; }
            catch (Exception ex)
            {
                failed++; LastError = ex; log?.Invoke($"常用插件 {item.Id} 没装成：{Store.Describe(ex)}");
                if (Store.IsOffline(ex) || (Store.Network(ex) && ++inRow >= 2)) return Pending().Count;   // 断网了，后面的也下不了，等联网再接着
            }
        }
        return failed;
    }

    /// <summary>最近一次没装成的原因（给界面说明用）。</summary>
    public static Exception? LastError { get; private set; }

    /// <summary>宿主换了新版后第一次启动：把已装的插件也顺带更新到最新（只做一次）。没网就隔一会儿再试，还不行等下次启动。</summary>
    public static async Task FollowHostAsync(string hostVersion, Action<string>? log = null)
    {
        foreach (int minutes in new[] { 0, 2, 10, 30 })
        {
            if (Store.LoadConfig().HostSeen == hostVersion) return;
            if (minutes > 0) await Task.Delay(TimeSpan.FromMinutes(minutes)).ConfigureAwait(false);
            bool cut = false;
            try
            {
                int ok = 0; var failed = new List<string>();
                if (Store.List().Count > 0)
                    foreach (var c in Store.Outdated(await Store.FetchCatalogAsync().ConfigureAwait(false)))
                    {
                        try { await Store.InstallLatestAsync(c).ConfigureAwait(false); ok++; }
                        catch (Exception ex) when (!Store.Network(ex)) { failed.Add($"{c.Id}（{Store.Describe(ex)}）"); }
                    }
                if (ok + failed.Count > 0) log?.Invoke($"宿主换到 {hostVersion}，顺带更新了 {ok} 个插件" + (failed.Count > 0 ? "，没成：" + string.Join("、", failed) : ""));
            }
            catch (Exception ex) { cut = true; log?.Invoke("宿主更新后顺带更新插件：没连上网站，稍后再试：" + Store.Describe(ex)); }
            if (cut) continue;
            var cfg = Store.LoadConfig(); cfg.HostSeen = hostVersion; Store.SaveConfig(cfg);
            return;
        }
    }

    static int _keeping;

    /// <summary>在后台把常用插件装齐：没网或出错就隔一会儿再接着，网络一恢复马上接着，直到装齐。装齐了就什么都不做，也不联网。</summary>
    public static async Task KeepInstallingAsync(Action<string>? log = null)
    {
        if (Interlocked.Exchange(ref _keeping, 1) == 1) return;
        var back = new SemaphoreSlim(0);
        void Changed(object? sender, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e) { if (e.IsAvailable) back.Release(); }
        try
        {
            if (await InstallMissingAsync(log).ConfigureAwait(false) == 0) return;
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += Changed;
            foreach (int minutes in new[] { 1, 2, 5, 10 }.Concat(Enumerable.Repeat(30, 48)))
            {
                if (await back.WaitAsync(TimeSpan.FromMinutes(minutes)).ConfigureAwait(false)) await Task.Delay(3000).ConfigureAwait(false);   // 刚连上，等域名能解析
                if (await InstallMissingAsync(minutes >= 30 ? null : log).ConfigureAwait(false) == 0) return;   // 一直没网时别把日志写满
            }
        }
        finally
        {
            System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= Changed;
            Interlocked.Exchange(ref _keeping, 0);
        }
    }

    /// <summary>装一个常用插件（已经装过就直接返回）。点占位按钮时也走这里。</summary>
    public static async Task InstallOneAsync(string id, List<CatalogItem>? catalog = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Store.List().Any(p => p.Manifest.Id == id))
            {
                catalog ??= Store.CachedCatalog() ?? await Store.FetchCatalogAsync().ConfigureAwait(false);
                var c = catalog.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("商店里没有这个插件（或不支持当前 Revit 版本）。");
                await Store.InstallLatestAsync(c).ConfigureAwait(false);
            }
            MarkDone(new[] { id });
        }
        finally { _gate.Release(); }
    }

    /// <summary>记下这些常用插件已经装过（卸载时也记），以后不再自动装。</summary>
    public static void MarkDone(IReadOnlyCollection<string> ids)
    {
        var cfg = Store.LoadConfig();
        var add = ids.Where(id => !cfg.PresetDone.Contains(id)).ToList();
        if (add.Count == 0) return;
        cfg.PresetDone.AddRange(add);
        Store.SaveConfig(cfg);
    }
}
