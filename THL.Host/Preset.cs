namespace THL.Host;

/// <summary>默认常用插件：装好宿主第一次打开时自动从商店装上，功能区的按钮从第一次启动就在。
/// 每个只自动装一次（记在 config.json 的 presetDone），用户卸载后不会再装回来。</summary>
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

    /// <summary>顺序就是面板里的默认顺序。这里的编号必须在两份商店清单里都有。</summary>
    public static readonly Item[] Items =
    {
        I("mep-bridge", "连接工具", "接", "#006EDC", Layout.Mep),
        I("break-tool", "打断工具", "断", "#D9650A", Layout.Mep),
        I("mep-tidy", "整理工具", "整", "#006EDC", Layout.Mep),
        I("mep-clash", "管线碰撞检查", "撞", "#006EDC", Layout.Mep),
        I("hanger-auto", "支吊架布置", "架", "#006EDC", Layout.Mep),

        I("mep-focus", "管综三维助手", "聚", "#006EDC", Layout.Look),
        I("link-bar", "链接开关条", "链", "#006EDC", Layout.Look),
        I("id-walk", "ID 清单定位", "I", "#006EDC", Layout.Look),

        I("spot-level", "管线高程点", "高", "#006EDC", Layout.Anno),
        I("anno-avoid", "标注综合避让", "让", "#006EDC", Layout.Anno),
        I("tag-tidy", "标记整理", "整", "#006EDC", Layout.Anno),

        I("duct-snap", "排管贴井内壁", "贴", "#006EDC", Layout.Duct),
        I("duct-route", "排管竖向避让优化", "避", "#006EDC", Layout.Duct),
        I("duct-elev", "排管标高批量调整", "标", "#006EDC", Layout.Duct),
        I("bank-clash", "排管碰撞检查", "撞", "#006EDC", Layout.Duct),
        I("well-depth", "井深校正", "深", "#006EDC", Layout.Duct),

        I("well-annotate", "井大样标注", "标", "#006EDC", Layout.Well),
        I("well-sheets", "井展开图生成", "展", "#006EDC", Layout.Well),
        I("sheet-organize", "图纸归类编号", "归", "#006EDC", Layout.Well),

        I("export-dwg", "图纸批量导出", "DWG", "#006EDC", Layout.Sheet),
        I("export-nwc", "模型导出 NWC", "NWC", "#006EDC", Layout.Sheet),
        I("sheet-manager", "图纸管理", "图", "#006EDC", Layout.Sheet),
        I("plan-batch", "批量生成平面图", "平", "#006EDC", Layout.Sheet),
        I("view-manager", "视图管理", "视", "#006EDC", Layout.Sheet),

        I("quantity-export", "框选提量", "量", "#006EDC", Layout.Data),
        I("schedule-excel", "明细表Excel互导", "表", "#006EDC", Layout.Data),
        I("family-rename", "族与类型批量改名", "名", "#006EDC", Layout.Data),
        I("model-cleanup", "模型清理瘦身", "清", "#006EDC", Layout.Data),

        I("desk-cat", "工位猫", "猫", "#006EDC", Layout.Tools),
        Renamed(I("news-nook", "今日瞅瞅", "瞅", "#006EDC", Layout.Tools)),
        I("desk-pulse", "工位操", "操", "#006EDC", Layout.Tools),
        I("task-hud", "毒舌待办", "毒", "#006EDC", Layout.Tools),
        Renamed(I("word-float", "单词扭蛋", "蛋", "#006EDC", Layout.Tools)),
        I("cmd-search", "命令搜索", "搜", "#006EDC", Layout.Tools),
    };

    public static Item? Find(string id) => Items.FirstOrDefault(i => i.Id == id);

    /// <summary>还没自动装过、现在也没装的常用插件（功能区先放占位按钮）。</summary>
    public static List<Item> Pending()
    {
        var done = new HashSet<string>(Store.LoadConfig().PresetDone);
        var installed = new HashSet<string>(Store.List().Select(p => p.Manifest.Id));
        return Items.Where(i => !done.Contains(i.Id) && !installed.Contains(i.Id)).ToList();
    }

    static readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>把还没装过的常用插件装上。一个失败不影响其它，下次启动再试。返回没装成的个数。</summary>
    public static async Task<int> InstallMissingAsync(Action<string>? log = null)
    {
        MarkDone(Store.List().Select(p => p.Manifest.Id).Where(id => Find(id) != null).ToList());
        var todo = Pending();
        if (todo.Count == 0) return 0;
        List<CatalogItem> catalog;
        try { catalog = await Store.FetchCatalogAsync().ConfigureAwait(false); }
        catch (Exception ex) { log?.Invoke("常用插件没装成（读不到商店清单）：" + Store.Describe(ex)); return todo.Count; }
        int failed = 0;
        foreach (var item in todo)
        {
            try { await InstallOneAsync(item.Id, catalog).ConfigureAwait(false); }
            catch (Exception ex) { failed++; log?.Invoke($"常用插件 {item.Id} 没装成：{Store.Describe(ex)}"); }
        }
        return failed;
    }

    /// <summary>装一个常用插件（已经装过就直接返回）。点占位按钮时也走这里。</summary>
    public static async Task InstallOneAsync(string id, List<CatalogItem>? catalog = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!Store.List().Any(p => p.Manifest.Id == id))
            {
                catalog ??= await Store.FetchCatalogAsync().ConfigureAwait(false);
                var c = catalog.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("商店里没有这个插件（或不支持当前 Revit 版本）。");
                await Store.InstallFromCatalogAsync(c).ConfigureAwait(false);
            }
            MarkDone(new[] { id });
        }
        finally { _gate.Release(); }
    }

    static void MarkDone(IReadOnlyCollection<string> ids)
    {
        var cfg = Store.LoadConfig();
        var add = ids.Where(id => !cfg.PresetDone.Contains(id)).ToList();
        if (add.Count == 0) return;
        cfg.PresetDone.AddRange(add);
        Store.SaveConfig(cfg);
    }
}
