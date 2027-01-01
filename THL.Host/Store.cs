using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace THL.Host;

/// <summary>插件清单：plugin.json</summary>
public sealed class Manifest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "0.0.0";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("revit")] public string Revit { get; set; } = "2026";
    /// <summary>插件所需的宿主接口版本（缺省 1）。高于宿主支持的版本时拒绝安装/运行，而不是悄悄出错。</summary>
    [JsonPropertyName("hostApi")] public int HostApi { get; set; } = 1;
    /// <summary>主 DLL 文件名（在插件目录内）</summary>
    [JsonPropertyName("dll")] public string Dll { get; set; } = "";
    /// <summary>入口类的完整类型名，必须实现 IExternalCommand</summary>
    [JsonPropertyName("entry")] public string Entry { get; set; } = "";
    /// <summary>"dotnet"（默认，加载 dll）或 "python"（运行原样 pyRevit 脚本）</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "dotnet";
    /// <summary>图标上的一个字（可选）与主色（可选，如 #2F8CFF）；包里有 icon.png 时优先用图片</summary>
    [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";
    [JsonPropertyName("color")] public string Color { get; set; } = "";
    /// <summary>作者署名（可选）。显示在插件卡片和功能区按钮提示上。</summary>
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    /// <summary>type=python 时的脚本文件名</summary>
    [JsonPropertyName("script")] public string Script { get; set; } = "";
    /// <summary>Python 插件的引擎方式（可选）："clean" = 每次运行都新建引擎，不复用（插件自己不适合复用时用）。</summary>
    [JsonPropertyName("engine")] public string Engine { get; set; } = "";
    /// <summary>插件支持随 Revit 启动（可选，默认 false）。只是让插件中心多一个开关，用户不打开就不会自动运行。</summary>
    [JsonPropertyName("startup")] public bool Startup { get; set; }
    public bool IsPython => string.Equals(Type, "python", StringComparison.OrdinalIgnoreCase);
}

/// <summary>已安装插件（磁盘上的一个文件夹）</summary>
public sealed class Installed
{
    public Manifest Manifest { get; init; } = new();
    public string Dir { get; init; } = "";
    public bool Enabled { get; set; } = true;
    public string DllPath => Path.Combine(Dir, Manifest.Dll);
    public string MainFile => Manifest.IsPython ? Manifest.Script : Manifest.Dll;
}

/// <summary>商店里的一个条目（来自网站 plugins.json）</summary>
public sealed class CatalogItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("summary")] public string Summary { get; set; } = "";
    /// <summary>详细说明与功能要点：只给搜索用（按「要干什么」也能搜到）。</summary>
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("features")] public List<string> Features { get; set; } = new();
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("download")] public string Download { get; set; } = "";
    [JsonPropertyName("glyph")] public string Glyph { get; set; } = "";
    [JsonPropertyName("color")] public string Color { get; set; } = "";
    /// <summary>安装包的 SHA256（小写十六进制）。有就校验，不符拒绝安装。</summary>
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("hostApi")] public int HostApi { get; set; } = 1;
    /// <summary>official（官方）/ community（社区投稿）</summary>
    [JsonPropertyName("tier")] public string Tier { get; set; } = "";
    [JsonPropertyName("author")] public string Author { get; set; } = "";
    public bool IsCommunity => string.Equals(Tier, "community", StringComparison.OrdinalIgnoreCase);
    /// <summary>支持的 Revit 版本，写法同 plugin.json 的 revit（"2020"、"2020,2026"、"2020-2026"、"2024+"）。缺省按 2026。</summary>
    [JsonPropertyName("revit")] public string Revit { get; set; } = "2026";
    /// <summary>一句话看懂：【动作】对象 → 结果（网站 content/plugins/&lt;id&gt;.json 写的，清单里带下来）。</summary>
    [JsonPropertyName("pitch")] public Pitch? Pitch { get; set; }
    /// <summary>改名前的旧名字：搜旧名也能搜到。</summary>
    [JsonPropertyName("aliases")] public List<string> Aliases { get; set; } = new();
    public string SearchText => Name + " " + Id + " " + Summary + " " + string.Join(" ", Aliases) + " " + (Pitch?.Text ?? "");
    FuzzySearch.Doc? _doc;
    /// <summary>插件中心模糊搜索用的索引（拼音、首字母、近义词…），第一次搜时建好缓存起来。</summary>
    [JsonIgnore] public FuzzySearch.Doc SearchDoc => _doc ??= FuzzySearch.ForPlugin(Name, Aliases, Id, Pitch, Category, Summary, Description, Features);
}

/// <summary>插件一句话：verb=动作、obj=对象、result=结果、how=怎么用（一键/框选/点选/先选中/对话框）、safe=只读/先预览/可撤销/可还原/可恢复。</summary>
public sealed class Pitch
{
    [JsonPropertyName("verb")] public string Verb { get; set; } = "";
    [JsonPropertyName("obj")] public string Obj { get; set; } = "";
    [JsonPropertyName("result")] public string Result { get; set; } = "";
    [JsonPropertyName("how")] public string How { get; set; } = "";
    [JsonPropertyName("safe")] public string Safe { get; set; } = "";
    public bool Valid => Verb.Length > 0 && Obj.Length > 0;
    public string Text => Valid ? $"【{Verb}】{Obj} → {Result}" : "";
    /// <summary>功能区按钮的提示：第一行一句话，第二行怎么用 / 会不会改模型。</summary>
    public string Tip => Valid ? Text + "\n" + string.Join(" · ", new[] { How, Safe }.Where(s => s.Length > 0)) : "";
}

/// <summary>商店清单顶层的 settings：不发新宿主就能调的开关。旧宿主不认识会忽略；没写就全用默认值。
/// 清单本身没有签名，所以这里只放无害的开关；要执行的东西（runtime）另外校验天河落签名。</summary>
public sealed class CatalogSettings
{
    /// <summary>Python 引擎复用的总开关：发现问题时在清单里关掉，所有插件回到「每次新建引擎」。</summary>
    [JsonPropertyName("engineCache")] public bool EngineCache { get; set; } = true;
    /// <summary>只对这些插件 id 关掉引擎复用。</summary>
    [JsonPropertyName("cleanEngine")] public List<string> CleanEngine { get; set; } = new();
    /// <summary>插件中心顶部显示的一句通知。</summary>
    [JsonPropertyName("notice")] public string Notice { get; set; } = "";
    /// <summary>在线运行时包（见 RuntimePack）。</summary>
    [JsonPropertyName("runtime")] public RuntimeInfo? Runtime { get; set; }

    public sealed class RuntimeInfo
    {
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("hostApi")] public int HostApi { get; set; } = 1;
        [JsonPropertyName("download")] public string Download { get; set; } = "";
        [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    }
}

/// <summary>用户数据目录 + 已安装插件管理（安装 / 卸载 / 启用 / 停用）</summary>
public static class Store
{
    /// <summary>本宿主支持的插件接口版本。插件接口有增加或改动时加 1，并在发布说明里写明；
    /// 用到新接口的插件在清单里写 hostApi，旧宿主会提示更新而不是运行到一半出错。
    /// 2（2026-12）：pyrevit 兼容层补 TransactionGroup / 选择 / get_config 等，清单字段 engine / startup，按编号运行插件 PluginLauncher，在线运行时包。</summary>
    public const int HostApiVersion = 2;

    /// <summary>用户数据目录。可用环境变量 THL_HOME 覆盖（测试用）。
    /// Revit：2026 用 %AppData%\Tianheluo（老用户的数据位置不变），其它年份各用 %AppData%\Tianheluo\Revit&lt;年份&gt;——
    /// 各版本的插件包（.NET Framework / .NET 8 / .NET 10、不同 API）不能混用，已装插件和配置必须分开。
    /// 年份是运行时从 Revit 取的，所以 Root 要等第一次用到时才算（不能是静态字段初始化）。</summary>
    public static string Root => _root ??= ComputeRoot();
    static string? _root;
    static string ComputeRoot()
    {
        var env = Environment.GetEnvironmentVariable("THL_HOME");
        if (!string.IsNullOrEmpty(env)) return env!;
        var baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo");
        return HostRevitYear == 2026 ? baseDir : Path.Combine(baseDir, "Revit" + HostRevitYear);
    }
    public static string PluginsDir => Path.Combine(Root, "plugins");
    static string ConfigPath => Path.Combine(Root, "config.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip };

    public sealed class Config
    {
        // 商店清单按运行时分两份：.NET Framework（Revit 2018~2024）一份，.NET 8/10（Revit 2025、2026）一份；
        // 清单里每个插件写了适用的 Revit 年份，宿主再按当前年份过滤，所以同一份清单可以给多个年份用。
        [JsonPropertyName("catalogUrl")] public string CatalogUrl { get; set; } = DefaultCatalogUrl;
        /// <summary>宿主最新版本信息（可改成本地路径或内网地址，便于离线/测试）。</summary>
        [JsonPropertyName("hostUpdateUrl")] public string HostUpdateUrl { get; set; } = DefaultHostUpdateUrl;
        [JsonPropertyName("disabled")] public List<string> Disabled { get; set; } = new();
        /// <summary>已经自动装过一次的常用插件（见 Preset）；卸载后不会再装回来。</summary>
        [JsonPropertyName("presetDone")] public List<string> PresetDone { get; set; } = new();
        /// <summary>已经自动停用过一次的旧插件（见 Preset.Merged）。</summary>
        [JsonPropertyName("mergedDone")] public List<string> MergedDone { get; set; } = new();
        /// <summary>插件已经跟着哪一版宿主更新过（见 Preset.FollowHostAsync）。</summary>
        [JsonPropertyName("hostSeen")] public string HostSeen { get; set; } = "";
        /// <summary>设置里关掉的功能区面板。</summary>
        [JsonPropertyName("hiddenPanels")] public List<string> HiddenPanels { get; set; } = new();
        /// <summary>设置里关掉了默认快捷键（以后不再新增）。</summary>
        [JsonPropertyName("noShortcuts")] public bool NoShortcuts { get; set; }
        /// <summary>插件 id → 功能区按钮编号。固定不变，快捷键才不会串到别的插件上。</summary>
        [JsonPropertyName("buttons")] public Dictionary<string, int> Buttons { get; set; } = new();
        /// <summary>插件 id → 上次启动时按钮的控件路径；默认快捷键已经设过的插件（见 Shortcuts）。</summary>
        [JsonPropertyName("commandIds")] public Dictionary<string, string> CommandIds { get; set; } = new();
        [JsonPropertyName("shortcutDone")] public List<string> ShortcutDone { get; set; } = new();
        /// <summary>用户打开了「随 Revit 启动」的插件 id；出错被关掉的记在 startupErrors（id → 原因）。</summary>
        [JsonPropertyName("startup")] public List<string> Startup { get; set; } = new();
        [JsonPropertyName("startupErrors")] public Dictionary<string, string> StartupErrors { get; set; } = new();
        /// <summary>功能区槽位 → 插件 id。装卸插件后槽位保持稳定，按钮不会串。</summary>
        [JsonPropertyName("slots")] public Dictionary<string, string> Slots { get; set; } = new();
        /// <summary>按钮顺序是按哪一版默认布局排的（见 Store.AdoptNewLayout）。</summary>
        [JsonPropertyName("layoutVersion")] public int LayoutVersion { get; set; }
        /// <summary>服务端 API 根地址（反馈、将来的授权/云端插件都走它）。可改成内网或测试地址。</summary>
        [JsonPropertyName("apiBase")] public string ApiBase { get; set; } = "https://tianheluo.com";
    }

    /// <summary>服务端 API 根地址（去掉结尾斜杠）。</summary>
    public static string ApiBase => LoadConfig().ApiBase.TrimEnd('/');

    /// <summary>功能区可达（直接显示 + 下拉）的插件总数，等于预置的 SlotNN 类数量。超出的只能在插件中心运行。</summary>
    public const int MaxSlots = 200;

    /// <summary>这个宿主跑在哪个 Revit 年份上（运行时取：RevitAPI.dll 的主版本号 18~26 → 2018~2026）。
    /// net472 一套编译用于 2018~2024，net8 用于 2025 和 2026.0~2026.4，net10 用于 2026.5+，所以年份不能写死。
    /// 不在 Revit 里（单元测试）时取环境变量 THL_REVIT_YEAR，再没有就按编译默认（net472=2020，其余=2026）。</summary>
    public static int HostRevitYear => _year ??= DetectYear();
    static int? _year;
    static int DetectYear()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("THL_REVIT_YEAR"), out var y) && y >= 2000) return y;
        try { var major = RevitApiMajor(); if (major >= 17 && major < 100) return 2000 + major; } catch { }
#if NETFRAMEWORK
        return 2020;
#else
        return 2026;
#endif
    }
    /// <summary>进程里已加载的 RevitAPI 的主版本号（Revit 在加载外部应用之前就加载了它）；不在 Revit 里返回 0。
    /// 按名字找而不是 typeof(…)：Store.cs 也被单元测试编译，那里没有 RevitAPI 引用。</summary>
    static int RevitApiMajor()
    {
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            var n = a.GetName();
            if (n.Name == "RevitAPI") return n.Version?.Major ?? 0;
        }
        return 0;
    }

    /// <summary>.NET Framework 系（2018~2024）用 2020 那套清单；2025 / 2026 用主清单。</summary>
    public static bool IsFrameworkYear => HostRevitYear <= 2024;
    public static string DefaultCatalogUrl => IsFrameworkYear ? "https://tianheluo.com/plugins2020.json" : "https://tianheluo.com/plugins.json";
    public static string DefaultHostUpdateUrl => IsFrameworkYear ? "https://tianheluo.com/host2020.json" : "https://tianheluo.com/host.json";

    /// <summary>版本说明（"2020"、"2020,2026"、"2020-2026"、"2024+"）是否包含当前宿主的 Revit 版本。空 = 只算 2026。</summary>
    public static bool SupportsRevit(string? spec, int year = 0)
    {
        if (year == 0) year = HostRevitYear;
        if (string.IsNullOrWhiteSpace(spec)) spec = "2026";
        foreach (var raw in spec!.Split(new[] { ',', ';', ' ', '、', '，' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = raw.Trim();
            if (t.EndsWith("+")) { if (int.TryParse(t.TrimEnd('+'), out var lo) && year >= lo) return true; }
            else if (t.Contains("-")) { var ab = t.Split('-'); if (ab.Length == 2 && int.TryParse(ab[0], out var a) && int.TryParse(ab[1], out var b) && year >= a && year <= b) return true; }
            else if (int.TryParse(t, out var y) && y == year) return true;
        }
        return false;
    }

    /// <summary>给插件分配（或取回）一个功能区槽位；新插件排到末尾，顺序稳定。超过上限返回 0。</summary>
    public static int AssignSlot(string id)
    {
        var cfg = LoadConfig();
        foreach (var kv in cfg.Slots) if (kv.Value == id && int.TryParse(kv.Key, out var n)) return n;
        int next = 1;
        foreach (var k in cfg.Slots.Keys) if (int.TryParse(k, out var v) && v >= next) next = v + 1;
        if (next > MaxSlots) return 0;
        cfg.Slots[next.ToString()] = id; SaveConfig(cfg); return next;
    }

    /// <summary>插件固定的按钮编号（1～MaxSlots）。常用插件优先用名单里的位置，被占了（名单改过、老用户的旧编号）就另找空号；号用完时回收 alive 以外的；实在没有返回 0。</summary>
    public static int ButtonNumber(string id, ICollection<string> alive)
    {
        var cfg = LoadConfig();
        // 两个插件记成同一个号时（旧版本留下的），先来的保留，后来的重新分
        if (cfg.Buttons.TryGetValue(id, out var have) && cfg.Buttons.First(kv => kv.Value == have).Key == id) return have;
        // 撞过号的，记下的按钮路径和快捷键其实是别人的，一起忘掉，按默认重新设
        if (cfg.Buttons.Remove(id)) { cfg.CommandIds.Remove(id); cfg.ShortcutDone.Remove(id); }
        var used = new HashSet<int>(cfg.Buttons.Values);
        int n = Array.FindIndex(Preset.Items, x => x.Id == id) + 1;
        if (n == 0 || used.Contains(n))
        {
            n = Preset.Items.Length + 1;
            while (used.Contains(n)) n++;
            if (n > MaxSlots)
            {
                var gone = cfg.Buttons.FirstOrDefault(kv => kv.Value > Preset.Items.Length && !alive.Contains(kv.Key));
                if (gone.Key == null) return 0;
                n = gone.Value; cfg.Buttons.Remove(gone.Key); cfg.CommandIds.Remove(gone.Key);
            }
        }
        cfg.Buttons[id] = n; SaveConfig(cfg); return n;
    }

    /// <summary>按给定顺序重排功能区槽位（插件中心拖动排序用）。只排传入的 id，1 号起连续编号。</summary>
    public static void SetSlotOrder(IEnumerable<string> orderedIds)
    {
        var cfg = LoadConfig();
        var slots = new Dictionary<string, string>();
        int i = 1;
        foreach (var id in orderedIds) if (!string.IsNullOrEmpty(id)) slots[(i++).ToString()] = id;
        cfg.Slots = slots; SaveConfig(cfg);
    }

    /// <summary>插件作者署名：清单的 author 优先，其次商店目录，取不到为空。</summary>
    public static string AuthorOf(Manifest m)
    {
        if (!string.IsNullOrWhiteSpace(m.Author)) return m.Author.Trim();
        return Cached(m.Id)?.Author?.Trim() ?? "";
    }

    /// <summary>插件当前所在的功能区槽位（1 起）；没有返回 0。用于插件中心按功能区顺序排列。</summary>
    public static int SlotOf(string id)
    {
        var cfg = LoadConfig();
        foreach (var kv in cfg.Slots) if (kv.Value == id && int.TryParse(kv.Key, out var n)) return n;
        return 0;
    }

    /// <summary>所有插件 id → 槽位（读一次配置）。插件中心排序用，避免每个插件读一次配置。</summary>
    public static Dictionary<string, int> SlotMap()
    {
        var map = new Dictionary<string, int>();
        foreach (var kv in LoadConfig().Slots) if (int.TryParse(kv.Key, out var n) && !map.ContainsKey(kv.Value)) map[kv.Value] = n;
        return map;
    }

    public static string? PluginInSlot(int slot)
    {
        var cfg = LoadConfig();
        return cfg.Slots.TryGetValue(slot.ToString(), out var id) ? id : null;
    }

    /// <summary>释放已不存在的插件占用的槽位。</summary>
    public static void ReleaseMissingSlots(IEnumerable<string> installedIds)
    {
        var cfg = LoadConfig(); var keep = installedIds.ToHashSet();
        // 去掉已卸载的，并把剩下的紧凑重排成 1..N（避免卸载后留空洞导致编号越界）
        var ordered = cfg.Slots.Where(kv => int.TryParse(kv.Key, out _))
            .OrderBy(kv => int.Parse(kv.Key)).Select(kv => kv.Value)
            .Where(id => keep.Contains(id)).Distinct().ToList();
        var compact = new Dictionary<string, string>();
        for (int i = 0; i < ordered.Count; i++) compact[(i + 1).ToString()] = ordered[i];
        bool same = compact.Count == cfg.Slots.Count
            && compact.All(kv => cfg.Slots.TryGetValue(kv.Key, out var v) && v == kv.Value);
        if (!same) { cfg.Slots = compact; SaveConfig(cfg); }
    }

    /// <summary>功能区位置不够时，让停用的插件把位置让出来（位置够就不动，重新启用时还在原来的位置）。</summary>
    public static void MakeRoomForEnabled(IEnumerable<string> enabledIds)
    {
        var enabled = enabledIds.ToHashSet(); var slots = SlotMap();
        int free = MaxSlots - slots.Values.Count(n => n <= MaxSlots);
        int waiting = enabled.Count(id => !slots.TryGetValue(id, out var n) || n > MaxSlots);
        if (waiting > free && slots.Keys.Any(id => !enabled.Contains(id))) ReleaseMissingSlots(enabled);
    }

    // config.json 解析结果按文件时间+大小缓存：插件中心排序、功能区同步时每个插件都要查一次槽位，
    // 装了上百个插件时原来要把这个文件重读重解析上百次。每次调用都给一份新拷贝，调用方改了不保存也不会污染缓存。
    static string? _cfgText;
    static (DateTime, long) _cfgStamp;
    static readonly object _cfgLock = new();

    // 启动时给几十个按钮分编号、排位置，每改一处就读写一次 config.json 很慢：这段时间只在内存里改，最后存一次。
    // 只对发起的那个线程生效，后台下载线程照常读写文件。
    [ThreadStatic] static Config? _batch;
    [ThreadStatic] static bool _batchDirty;

    public static void Batch(Action work)
    {
        if (_batch != null) { work(); return; }
        _batch = LoadConfig(); _batchDirty = false;
        try { work(); }
        finally
        {
            var c = _batch; _batch = null;
            if (_batchDirty) SaveConfig(c);
        }
    }

    public static Config LoadConfig()
    {
        if (_batch != null) return _batch;
        try
        {
            var fi = new FileInfo(ConfigPath);
            if (!fi.Exists) return new();
            lock (_cfgLock)
            {
                var stamp = (fi.LastWriteTimeUtc, fi.Length);
                if (_cfgText != null && _cfgStamp == stamp) return ParseConfig(_cfgText)!;
                // 读不了（另一个 Revit 正在写、杀毒软件占用）时等一下再读：直接当成空配置的话，
                // 接下来一保存就会把用户的按钮顺序和停用记录冲掉
                for (int i = 0; ; i++)
                {
                    try
                    {
                        var text = File.ReadAllText(ConfigPath);
                        if (ParseConfig(text) is { } ok) { _cfgText = text; _cfgStamp = stamp; return ok; }
                    }
                    catch (IOException) { }
                    if (i >= 4) break;
                    Thread.Sleep(40);
                }
                // 文件坏了：留一份原件，用上一次保存的备份
                if (_cfgText != null) return ParseConfig(_cfgText)!;
                try { File.Copy(ConfigPath, ConfigPath + ".bad", true); } catch { }
                if (File.Exists(ConfigPath + ".bak") && ParseConfig(File.ReadAllText(ConfigPath + ".bak")) is { } bak) return bak;
            }
        }
        catch { /* 配置损坏时用默认值 */ }
        return new();
    }

    static Config? ParseConfig(string text)
    {
        try { return JsonSerializer.Deserialize<Config>(text, Json); } catch (JsonException) { return null; }
    }

    /// <summary>先写临时文件再整体替换：写到一半断电或 Revit 崩溃也不会留下半个文件。backup=true 时把旧文件留成 .bak。</summary>
    static void WriteAtomic(string path, string text, bool backup = false)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            File.WriteAllText(tmp, text);
            if (!File.Exists(path)) File.Move(tmp, path);
            else
                try { File.Replace(tmp, path, backup ? path + ".bak" : null); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { File.Copy(tmp, path, true); }
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    public static void SaveConfig(Config c)
    {
        if (_batch != null) { _batch = c; _batchDirty = true; return; }
        Directory.CreateDirectory(Root);
        var text = JsonSerializer.Serialize(c, Json);
        lock (_cfgLock) { WriteAtomic(ConfigPath, text, backup: true); _cfgText = null; }
    }

    // 每个插件的 plugin.json 解析结果按文件时间+大小缓存。商店包里的文件时间是固定的，0.4.1 升到 0.4.2 连大小都一样，
    // 光看这两样会一直拿到旧版本号（更新成功了还提示可更新），所以装完、卸完都要用 ForgetManifest 清掉，解压时也写上当时的时间
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime, long, Manifest?)> _mfCache = new(StringComparer.OrdinalIgnoreCase);

    static void ForgetManifest(string dir) => _mfCache.TryRemove(Path.Combine(dir, "plugin.json"), out _);

    static Manifest? ReadManifest(string mf)
    {
        var fi = new FileInfo(mf);
        if (!fi.Exists) return null;
        if (_mfCache.TryGetValue(mf, out var c) && c.Item1 == fi.LastWriteTimeUtc && c.Item2 == fi.Length) return c.Item3;
        Manifest? m = null;
        try { m = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(mf), Json); } catch { /* 损坏的清单当作没有 */ }
        _mfCache[mf] = (fi.LastWriteTimeUtc, fi.Length, m);
        return m;
    }

    /// <summary>扫描所有已安装插件（每次调用都重新看磁盘，所以装完立刻可见；没变的 plugin.json 不重复解析）。</summary>
    public static List<Installed> List()
    {
        var result = new List<Installed>();
        if (!Directory.Exists(PluginsDir)) return result;
        var cfg = LoadConfig();
        var disabled = new HashSet<string>(cfg.Disabled);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.GetDirectories(PluginsDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var mf = Path.Combine(dir, "plugin.json");
            if (Path.GetFileName(dir).Contains('.')) continue;   // 安装/卸载中途留下的 xx.new、xx.old-…（插件 id 里不会有点号）
            try
            {
                var m = ReadManifest(mf);
                if (m == null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.IsPython ? m.Script : m.Dll)) continue;
                if (!seen.Add(m.Id)) continue;         // 手工复制出来的同 id 文件夹只认第一个，否则商店页会出错
                if (!SupportsRevit(m.Revit)) continue; // 不支持当前 Revit 版本的插件不显示、不出按钮
                result.Add(new Installed { Manifest = m, Dir = dir, Enabled = !disabled.Contains(m.Id) });
            }
            catch { /* 跳过损坏的清单 */ }
        }
        return result;
    }

    /// <summary>打开/关闭某个插件的「随 Revit 启动」，并清掉上次的出错记录。</summary>
    public static void SetStartup(string id, bool on)
    {
        var cfg = LoadConfig();
        cfg.Startup.RemoveAll(x => x == id);
        cfg.StartupErrors.Remove(id);
        if (on) cfg.Startup.Add(id);
        SaveConfig(cfg);
    }

    /// <summary>自动运行出错：只关掉这一个插件的随启动，记下原因给插件中心显示。插件本身仍可手动运行。</summary>
    public static void StartupFailed(string id, string why)
    {
        var cfg = LoadConfig();
        cfg.Startup.RemoveAll(x => x == id);
        cfg.StartupErrors[id] = why;
        SaveConfig(cfg);
    }

    public static void SetEnabled(string id, bool enabled)
    {
        var cfg = LoadConfig();
        cfg.Disabled.Remove(id);
        if (!enabled) cfg.Disabled.Add(id);
        SaveConfig(cfg);
    }

    static bool ValidId(string id) =>
        id.Length is > 0 and <= 64 && id.All(c => (c < 128 && char.IsLetterOrDigit(c)) || c is '-' or '_');

    /// <summary>安装前查看插件包的签名状态（界面用来提示「未经天河落审核」）。</summary>
    public static SigResult InspectPackage(string thlpPath)
    {
        using var zip = ZipFile.OpenRead(thlpPath);
        return PkgSig.CheckZip(zip);
    }

    /// <summary>已安装插件的签名状态（有缓存，文件没变不重算）。</summary>
    public static SigResult SignatureOf(Installed p) => PkgSig.CheckDir(p.Dir);

    /// <summary>从 .thlp（zip）安装；同 id 已存在则原地更新。返回安装后的清单。
    /// 签名不符（被改过）一律拒绝；requireSigned=true（商店安装）时还必须是天河落签名的包。</summary>
    public static Manifest InstallPackage(string thlpPath, bool requireSigned = false)
    {
        using var zip = ZipFile.OpenRead(thlpPath);
        var sig = PkgSig.CheckZip(zip);
        if (sig.Level == SigLevel.Bad) throw new InvalidDataException("插件包签名校验失败：" + sig.Detail + "。可能被篡改，已拒绝安装。");
        if (requireSigned && sig.Level != SigLevel.Verified)
            throw new InvalidDataException("这个插件包没有天河落签名。商店里的插件必须经过天河落签名，已拒绝安装（可能来自非官方商店或被替换）。");
        var mfEntry = zip.GetEntry("plugin.json") ?? throw new InvalidDataException("插件包里没有 plugin.json");
        Manifest m;
        using (var s = mfEntry.Open()) m = JsonSerializer.Deserialize<Manifest>(s, Json) ?? throw new InvalidDataException("plugin.json 无法解析");
        if (!ValidId(m.Id)) throw new InvalidDataException("插件 id 只能包含字母、数字、- 和 _");
        if (!SupportsRevit(m.Revit)) throw new InvalidDataException($"「{m.Name}」不支持 Revit {HostRevitYear}（适用版本：{m.Revit}）。");
        if (m.HostApi > HostApiVersion) throw new InvalidDataException($"「{m.Name}」需要更新的宿主（插件接口 v{m.HostApi}，当前宿主支持 v{HostApiVersion}）。请先在插件中心更新宿主。");
        if (m.IsPython) { if (string.IsNullOrWhiteSpace(m.Script)) throw new InvalidDataException("plugin.json 缺少 script"); }
        else if (string.IsNullOrWhiteSpace(m.Dll) || string.IsNullOrWhiteSpace(m.Entry)) throw new InvalidDataException("plugin.json 缺少 dll 或 entry");

        var target = Path.Combine(PluginsDir, m.Id);
        var staging = target + ".new";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            var stagingFull = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;

            var now = DateTime.UtcNow;
            foreach (var e in zip.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue; // 目录项
                var dest = Path.GetFullPath(Path.Combine(staging, e.FullName));
                if (!dest.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("插件包含非法路径：" + e.FullName); // 防 zip-slip
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, overwrite: true);
                // 内容没变的带库文件保留原来的时间：网页漫游按时间认引擎，只改了脚本时不用重启
                var was = Path.Combine(target, e.FullName);
                try { File.SetLastWriteTimeUtc(dest, dest.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && SameFile(was, dest) ? File.GetLastWriteTimeUtc(was) : now); } catch { }   // 包里的时间是固定的：换成安装时间，版本号、签名、图标的缓存才认得出换过了
            }
            var main = m.IsPython ? m.Script : m.Dll;
            if (!File.Exists(Path.Combine(staging, main))) throw new InvalidDataException("插件包里找不到 " + main);

            // 热更新：宿主每次运行都是从内存加载 DLL，所以磁盘文件可以直接替换
            // 先把旧的整个挪开再换上新的（不是边删边换）：旧文件被占用时整体失败、旧插件原样可用
            var old = MoveAside(target);
            try { Directory.Move(staging, target); }
            catch { if (old != null) try { Directory.Move(old, target); } catch { } throw; }
            if (old != null) try { Directory.Delete(old, true); } catch { /* 删不掉的下次启动再清 */ }
        }
        catch
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
            throw;
        }
        finally { ForgetManifest(target); }
        // 换完再读一遍磁盘：真的变成新版本了才算成功，别让界面说「已更新」、数字却不动
        var on = ReadManifest(Path.Combine(target, "plugin.json"));
        if (on == null || on.Version != m.Version) throw new IOException($"「{m.Name}」的文件没有换成 v{m.Version}");
        return m;
    }

    static bool SameFile(string a, string b) =>
        File.Exists(a) && File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    /// <summary>这个插件更新后要不要重启 Revit 才用得上新版。插件自己的 DLL 和脚本都是每次从内存读，不用；
    /// 只有脚本自带 lib/*.dll、按文件载入过当前 Revit、而且内容真的变了才要（.NET 换不掉已载入的 DLL，目前只有网页漫游）。</summary>
    public static bool NeedsRestart(Installed p)
    {
        try
        {
            var lib = Path.Combine(p.Dir, "lib");
            if (!p.Manifest.IsPython || !Directory.Exists(lib)) return false;
            foreach (var f in Directory.GetFiles(lib, "THL*.dll"))
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (!a.IsDynamic && string.Equals(a.GetName().Name, Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase)
                        && a.Location.Length > 0 && !SameFile(a.Location, f)) return true;
        }
        catch { }
        return false;
    }

    public static void Uninstall(string id)
    {
        if (!ValidId(id)) return;
        var dir = Path.Combine(PluginsDir, id);
        var old = MoveAside(dir);
        ForgetManifest(dir);
        if (old != null) try { Directory.Delete(old, true); } catch { }
        if (Preset.Find(id) != null) Preset.MarkDone(new[] { id });   // 自己卸掉的常用插件，以后不自动装回来
        SetEnabled(id, true); // 清掉停用记录
        SetStartup(id, false);
    }

    /// <summary>把插件目录整体改名挪开（同盘改名要么成功要么什么都不动），返回新路径；目录不存在返回 null。</summary>
    static string? MoveAside(string dir)
    {
        if (!Directory.Exists(dir)) return null;
        var old = dir + ".old-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        for (int i = 0; ; i++)
        {
            try { Directory.Move(dir, old); return old; }
            catch (IOException) when (i < 4) { Thread.Sleep(150); }   // 杀毒软件扫描等短暂占用
        }
    }

    /// <summary>启动时清掉上次安装/卸载中途留下的 xx.new、xx.old-… 目录。</summary>
    public static void CleanupLeftovers()
    {
        try
        {
            if (!Directory.Exists(PluginsDir)) return;
            // 先处理 .old-（可能要靠同名的 .new 判断是不是换到一半），再处理 .new
            foreach (var d in Directory.GetDirectories(PluginsDir).OrderBy(x => x.EndsWith(".new")))
            {
                var n = Path.GetFileName(d);
                int dot = n.IndexOf('.');
                if (dot <= 0 || !(n.EndsWith(".new") || n.Contains(".old-"))) continue;
                var home = Path.Combine(PluginsDir, n.Substring(0, dot));
                try
                {
                    // 换到一半崩溃：正主没了，就把挪开的旧版放回去
                    if (n.Contains(".old-") && !Directory.Exists(home) && File.Exists(Path.Combine(d, "plugin.json")) && Directory.Exists(home + ".new")) Directory.Move(d, home);
                    else if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) > TimeSpan.FromMinutes(10) || n.Contains(".old-")) Directory.Delete(d, true);
                }
                catch { }
            }
        }
        catch { }
    }

    // ---------- 商店 ----------
    // 每次请求新建连接并自动重试：Revit 进程里长期复用的连接可能已被服务器关闭
#if NETFRAMEWORK
    static HttpClient NewClient(int timeoutSec)
    {
        // .NET Framework 默认只开 TLS 1.0/1.1；Cloudflare 要 TLS 1.2
        System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
        return new HttpClient(new HttpClientHandler { DefaultProxyCredentials = System.Net.CredentialCache.DefaultCredentials }) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
    }
#else
    static HttpClient NewClient(int timeoutSec) => new(new SocketsHttpHandler
    {
        DefaultProxyCredentials = System.Net.CredentialCache.DefaultCredentials,   // 公司代理要 Windows 账号时自动带上
        PooledConnectionLifetime = TimeSpan.FromSeconds(20),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(5),
    }) { Timeout = TimeSpan.FromSeconds(timeoutSec) };
#endif

    /// <summary>下载安装包、更新包的时限。宿主更新包约 6 MB，网速慢时 30 秒下不完。</summary>
    const int DownloadTimeout = 300;

    /// <summary>值得重试的错误：网络抖动。文件不存在（4xx）重试没用；大文件下载超时也不再从头来三遍。</summary>
    static bool Transient(Exception ex, int timeoutSec)
    {
        if (ex is TaskCanceledException) return timeoutSec < 60;
#if NETFRAMEWORK
        return !(ex is HttpRequestException && System.Text.RegularExpressions.Regex.IsMatch(ex.Message, @"\b4\d\d\b"));
#else
        return !(ex is HttpRequestException { StatusCode: { } s } && (int)s >= 400 && (int)s < 500);
#endif
    }

    static async Task<T> WithRetry<T>(Func<HttpClient, Task<T>> op, int timeoutSec = 30)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { using var c = NewClient(timeoutSec); c.DefaultRequestHeaders.UserAgent.ParseAdd("THL-Host/0.1"); return await op(c).ConfigureAwait(false); }
            catch (Exception ex) when (attempt < 3 && Transient(ex, timeoutSec) && !IsOffline(ex)) { await Task.Delay(700 * attempt).ConfigureAwait(false); }
        }
    }

    static bool NetworkUp()
    {
        try { return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(); } catch { return true; }
    }

    /// <summary>连不上任何网站（没插网线、没连 Wi-Fi、域名解析不了），而不是网站那边出错。</summary>
    public static bool IsOffline(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            if (e is System.Net.Sockets.SocketException s && s.SocketErrorCode is System.Net.Sockets.SocketError.HostNotFound or System.Net.Sockets.SocketError.TryAgain
                or System.Net.Sockets.SocketError.NoData or System.Net.Sockets.SocketError.NetworkUnreachable or System.Net.Sockets.SocketError.NetworkDown or System.Net.Sockets.SocketError.HostUnreachable) return true;
            if (e is System.Net.WebException w && w.Status is System.Net.WebExceptionStatus.NameResolutionFailure or System.Net.WebExceptionStatus.ProxyNameResolutionFailure) return true;
        }
        return Network(ex) && !NetworkUp();
    }

    internal static bool Network(Exception? ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
            if (e is HttpRequestException or TaskCanceledException or TimeoutException or System.Net.WebException or System.Net.Sockets.SocketException) return true;
        return false;
    }

    /// <summary>商店出错时给用户看的一句话：出了什么事、影响什么、要不要管。原始错误用 Describe 记进日志。</summary>
    public static string Explain(Exception ex)
    {
        if (IsOffline(ex)) return "现在没有网络。已装的插件照常能用，联网后会自动接着来。";
        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            if (e is StaleCatalogException) return "这个插件刚更新过，网站还没全部同步完。已装的照常能用，过一会儿会自动再试，不用管。";
            if (e is TaskCanceledException or TimeoutException) return "网速太慢，这次没连上。已装的插件不受影响，过一会儿再试就行。";
        }
#if NETFRAMEWORK
        bool server = System.Text.RegularExpressions.Regex.IsMatch(Describe(ex), @"\b[45]\d\d\b") && Network(ex);
#else
        bool server = ex is HttpRequestException { StatusCode: not null };
#endif
        if (ex is HttpRequestException && ex.Message.StartsWith("读到的不是商店清单")) return "这个网络可能要先在浏览器里登录（酒店、公司网络常见）。已装的插件照常能用。";
        if (server) return "商店网站暂时出错，不是你电脑的问题。已装的插件照常能用，过一会儿再试就行。";
        if (Network(ex)) return "连不上商店网站（可能被公司网络或安全软件挡住）。已装的插件照常能用。";
        if (ex is UnauthorizedAccessException or IOException) return "写不进插件文件夹（可能正被占用，或磁盘满了）。原来的插件没有动，关掉其它 Revit 再试。（" + ex.Message + "）";
        return Describe(ex);
    }

    /// <summary>下到的包和清单里的校验值对不上：插件刚更新，手里的清单还是旧的（网站缓存）。</summary>
    public sealed class StaleCatalogException : Exception
    {
        public StaleCatalogException(string message) : base(message) { }
    }

    /// <summary>把用户反馈 POST 到服务端（服务端转发到作者邮箱）。失败抛异常，由界面显示原因。</summary>
    public static async Task SendFeedbackAsync(string email, string message, IDictionary<string, string>? meta = null)
    {
        var payload = new Dictionary<string, string>
        {
            ["email"] = email ?? "",
            ["message"] = message ?? "",
            ["revit"] = HostRevitYear.ToString(),
        };
        if (meta != null) foreach (var kv in meta) payload[kv.Key] = kv.Value;
        var json = JsonSerializer.Serialize(payload);
        var url = ApiBase + "/api/feedback";
        await WithRetry(async c =>
        {
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            var resp = await c.PostAsync(url, content);
            if (!resp.IsSuccessStatusCode) throw new Exception("服务器返回 " + (int)resp.StatusCode);
            return 0;
        });
    }

    /// <summary>把一个（未签名、用户自制）插件连同署名/使用说明打包发给作者审核上架。失败抛异常。</summary>
    public static async Task SubmitPluginAsync(Installed p, string author, string notes, string email)
    {
        // 把插件目录打成 zip（内存）
        byte[] zipBytes;
        using (var ms = new MemoryStream())
        {
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            {
                var dir = new DirectoryInfo(p.Dir);
                foreach (var f in dir.GetFiles("*", SearchOption.AllDirectories))
                {
                    var rel = f.FullName.Substring(dir.FullName.Length).TrimStart('\\', '/').Replace('\\', '/');
                    if (rel.Contains("__pycache__")) continue;
                    zip.CreateEntryFromFile(f.FullName, rel);
                }
            }
            zipBytes = ms.ToArray();
        }
        if (zipBytes.Length > 8 * 1024 * 1024)
            throw new Exception("插件太大（" + (zipBytes.Length / 1024 / 1024) + "MB），请直接邮件 jj100kmyeyes@gmail.com");
        var payload = new Dictionary<string, string>
        {
            ["id"] = p.Manifest.Id,
            ["name"] = p.Manifest.Name,
            ["author"] = author ?? "",
            ["notes"] = notes ?? "",
            ["email"] = email ?? "",
            ["version"] = p.Manifest.Version ?? "",
            ["type"] = p.Manifest.Type ?? "",
            ["revit"] = HostRevitYear.ToString(),
            ["filename"] = p.Manifest.Id + "_" + (p.Manifest.Version ?? "0") + ".zip",
            ["fileB64"] = Convert.ToBase64String(zipBytes),
        };
        var json = JsonSerializer.Serialize(payload);
        var url = ApiBase + "/api/submit";
        await WithRetry(async c =>
        {
            using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            var resp = await c.PostAsync(url, content);
            if (!resp.IsSuccessStatusCode) throw new Exception("服务器返回 " + (int)resp.StatusCode);
            return 0;
        });
    }

    /// <summary>把异常链里每一层的消息拼起来，界面上才能看到真实原因。</summary>
    public static string Describe(Exception ex)
    {
        var parts = new List<string>();
        for (var e = ex; e != null; e = e.InnerException)
            if (!string.IsNullOrWhiteSpace(e.Message) && !parts.Contains(e.Message)) parts.Add(e.Message);
        return string.Join(" ← ", parts);
    }


    // ---------- 通用读取（支持 http(s) 地址、本地路径、file:// ；带重试）----------
    static string ToUrl(string urlOrPath) => urlOrPath.Contains("://") ? urlOrPath : new Uri(Path.GetFullPath(urlOrPath)).AbsoluteUri;

    public static async Task<string> ReadTextAsync(string urlOrPath)
    {
        var u = new Uri(ToUrl(urlOrPath));
        return u.IsFile ? await ReadAllTextAsyncC(u.LocalPath) : await WithRetry(c => c.GetStringAsync(u));
    }

    /// <summary>读一小段文本，force 或存的超过 CheckEvery 才联网；本地路径直接读。各年份共用。</summary>
    public static async Task<string> ReadTextCachedAsync(string url, bool force)
    {
        if (new Uri(ToUrl(url)).IsFile) return await ReadTextAsync(url).ConfigureAwait(false);
        var file = Path.Combine(SharedDir, "url-" + Sha256Hex(System.Text.Encoding.UTF8.GetBytes(url)).Substring(0, 8) + ".txt");
        try
        {
            if (!force && File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) is var age && age < CheckEvery && age > TimeSpan.FromMinutes(-5)) return File.ReadAllText(file);
        }
        catch { }
        var text = await ReadTextAsync(Fresh(url)).ConfigureAwait(false);
        try { using (JsonDocument.Parse(text)) { } Directory.CreateDirectory(SharedDir); WriteAtomic(file, text); } catch { }
        return text;
    }

    public static async Task<byte[]> ReadBytesAsync(string urlOrPath)
    {
        var u = new Uri(ToUrl(urlOrPath));
        return u.IsFile ? await ReadAllBytesAsyncC(u.LocalPath) : await WithRetry(c => c.GetByteArrayAsync(u), DownloadTimeout);
    }

    /// <summary>把相对地址（/dl/x、/api/dl/x）按基准地址补全；本地清单里的 /xxx 相对清单所在目录。</summary>
    public static string ResolveUrl(string baseUrlOrPath, string relative)
    {
        if (relative.Contains("://")) return relative;
        var b = new Uri(ToUrl(baseUrlOrPath));
        return new Uri(b, b.IsFile ? relative.TrimStart('/') : relative).ToString();
    }

    /// <summary>各插件的下载数（来自网站 /api/stats）。本地清单或联网失败时返回空，不影响商店。</summary>
    public static async Task<Dictionary<string, long>> FetchDownloadCountsAsync(bool online = true)
    {
        var result = new Dictionary<string, long>();
        try
        {
            var cat = ToUrl(LoadConfig().CatalogUrl);
            if (new Uri(cat).IsFile) return result;
            // 下载数只是看个热闹：一天问一次，其余时候用上次的
            var file = Path.Combine(SharedDir, "stats.json");
            bool fresh = File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromHours(24);
            string json;
            if (fresh || !online) { if (!File.Exists(file)) return result; json = File.ReadAllText(file); }
            else
            {
                json = await ReadTextAsync(ResolveUrl(cat, "/api/stats"));
                using (JsonDocument.Parse(json)) { }
                try { Directory.CreateDirectory(SharedDir); WriteAtomic(file, json); } catch { }
            }
            using var doc = JsonDocument.Parse(json);
            foreach (var p in doc.RootElement.GetProperty("plugins").EnumerateObject())
                result[p.Name] = p.Value.GetProperty("total").GetInt64();
        }
        catch { }
        return result;
    }

    /// <summary>清单地址后面带上时间：网站的各地缓存有时几小时还给旧清单，旧清单配新安装包会校验不过。</summary>
    static string Fresh(string url) => url + (url.Contains("?") ? "&" : "?") + "t=" + DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;

    /// <summary>自动检查的间隔。平时打开插件中心、切页、点插件都只读本机存的清单。
    /// 半天一次：紧急修好的插件当天就能到；装插件时发现清单旧了会立刻重读，不受这个限制。</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(12);

    /// <summary>上次问过网站的时间（各年份 Revit 共用）；没问过返回 null。</summary>
    public static DateTime? LastCheck
    {
        get { try { return File.Exists(CatalogCachePath) && File.Exists(CatalogBasePath) ? File.GetLastWriteTimeUtc(CatalogBasePath) : null; } catch { return null; } }
    }

    /// <summary>该不该自动检查了。时间跑到未来去的（改过系统时间）也算该查。</summary>
    public static bool CheckDue => LastCheck is not { } t || DateTime.UtcNow - t > CheckEvery || t > DateTime.UtcNow.AddMinutes(5);

    /// <summary>本机存的清单还新就用它，不联网；旧了才问网站。</summary>
    public static async Task<List<CatalogItem>> CatalogAsync()
        => (CheckDue ? null : CachedCatalog()) ?? await FetchCatalogAsync().ConfigureAwait(false);

    /// <summary>问网站要最新清单。带上次的标记去问，没变网站只回一句「没变」，不重新下载那几百 KB。</summary>
    public static async Task<List<CatalogItem>> FetchCatalogAsync()
    {
        var url = LoadConfig().CatalogUrl;
        // 支持本地路径（C:\...\plugins.json）或 file:// 地址，方便离线/内网使用
        if (!url.Contains("://")) url = new Uri(Path.GetFullPath(url)).AbsoluteUri;
        string text, tag = "";
        var baseUri = new Uri(url);
        if (baseUri.IsFile)
        {
            text = await ReadAllTextAsyncC(baseUri.LocalPath).ConfigureAwait(false);
        }
        else
        {
            var known = CachedCatalog() != null && File.Exists(CatalogTagPath) ? File.ReadAllText(CatalogTagPath).Trim() : "";
            var (body, finalUri, etag) = await WithRetry(async c =>
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, Fresh(url));
                if (known.Length > 0) req.Headers.TryAddWithoutValidation("If-None-Match", known);
                using var resp = await c.SendAsync(req).ConfigureAwait(false);
                if (known.Length > 0 && resp.StatusCode == System.Net.HttpStatusCode.NotModified) return ((string?)null, (Uri?)null, "");
                resp.EnsureSuccessStatusCode();
                return (await resp.Content.ReadAsStringAsync().ConfigureAwait(false), resp.RequestMessage?.RequestUri, resp.Headers.ETag?.ToString() ?? "");
            }).ConfigureAwait(false);
            if (body == null && CachedCatalog() is { } same)
            {
                try { File.SetLastWriteTimeUtc(CatalogBasePath, DateTime.UtcNow); } catch { }
                return same;
            }
            text = body ?? ""; tag = etag;
            // 用重定向后的最终地址作基址：国内请求清单会被主站 302 到 cn.tianheluo.com
            // (EdgeOne)，清单里的相对下载路径随之落到 cn，插件下载自动走加速；
            // 海外无重定向，finalUri 与配置地址一致，行为不变。
            if (finalUri != null) baseUri = new Uri(finalUri.GetLeftPart(UriPartial.Path));
        }
        List<CatalogItem> list;
        // 酒店、公司网络的登录页会顶替网站内容：认不出来就当没连上，不覆盖上次的好清单
        try { list = ParseCatalog(text); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { throw new HttpRequestException("读到的不是商店清单（网络可能要先登录）", ex); }
        // 存一份到本地：功能区按钮名字、提示用它（离线时也有），不用为改个名字重新发插件包；
        // 打开插件中心也先拿它，到了该检查的时候才联网
        try
        {
            Directory.CreateDirectory(SharedDir);
            if (File.Exists(CatalogTagPath)) File.Delete(CatalogTagPath);   // 先去掉标记：写到一半断了也不会拿旧内容配新标记
            WriteAtomic(CatalogCachePath, text); WriteAtomic(CatalogBasePath, baseUri.ToString());
            if (tag.Length > 0) WriteAtomic(CatalogTagPath, tag);
            _cached = null;
        }
        catch { }
        return Usable(list, baseUri);
    }

    /// <summary>站内相对下载路径补成绝对地址，并去掉计划中的、没有下载地址的、不支持当前 Revit 版本的。</summary>
    static List<CatalogItem> Usable(List<CatalogItem> list, Uri baseUri)
    {
        foreach (var c in list) // 站内相对路径（/dl/xxx.thlp）→ 绝对地址
            if (!string.IsNullOrWhiteSpace(c.Download))
            {
                // 本地清单里的 /dl/xxx 要相对清单所在目录，而不是磁盘根目录
                var rel = baseUri.IsFile ? c.Download.TrimStart('/') : c.Download;
                c.Download = new Uri(baseUri, rel).ToString();
            }
        return list.Where(c => c.Status != "planned" && !string.IsNullOrWhiteSpace(c.Download) && SupportsRevit(c.Revit)).ToList();
    }

    /// <summary>上次联网读到的商店清单（本地缓存）；没有缓存或读不了返回 null。安装时照样校验 SHA256 和签名。</summary>
    public static List<CatalogItem>? CachedCatalog()
    {
        try
        {
            if (!File.Exists(CatalogCachePath)) return null;
            var baseText = File.Exists(CatalogBasePath) ? File.ReadAllText(CatalogBasePath).Trim() : "";
            var cfgUrl = LoadConfig().CatalogUrl;
            var baseUri = baseText.Length > 0 ? new Uri(baseText) : new Uri(cfgUrl.Contains("://") ? cfgUrl : new Uri(Path.GetFullPath(cfgUrl)).AbsoluteUri);
            return Usable(ParseCatalog(File.ReadAllText(CatalogCachePath)), baseUri);
        }
        catch { return null; }
    }

    static List<CatalogItem> ParseCatalog(string text)
    {
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.TryGetProperty("groups", out var gs) && gs.ValueKind == JsonValueKind.Array)
        {
            var groups = new List<string>();
            var colors = new Dictionary<string, string>();
            foreach (var g in gs.EnumerateArray())
                if (g.ValueKind == JsonValueKind.Object && g.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                {
                    groups.Add(name);
                    if (g.TryGetProperty("color", out var col) && col.ValueKind == JsonValueKind.String && col.GetString() is { Length: > 0 } hex) colors[name] = hex;
                }
            if (groups.Count > 0) { _groups = groups; _groupColors = colors; }
        }
        var settings = new CatalogSettings();
        try { if (doc.RootElement.TryGetProperty("settings", out var st) && st.ValueKind == JsonValueKind.Object) settings = JsonSerializer.Deserialize<CatalogSettings>(st.GetRawText(), Json) ?? settings; }
        catch (JsonException) { }
        _settings = settings;
        // 一个条目写坏了（或以后换了写法）只跳过它自己，不让整个商店打不开
        var list = new List<CatalogItem>();
        foreach (var e in doc.RootElement.GetProperty("plugins").EnumerateArray())
            try { if (JsonSerializer.Deserialize<CatalogItem>(e.GetRawText(), Json) is { } c && !string.IsNullOrWhiteSpace(c.Id)) list.Add(c); }
            catch (JsonException) { }
        return list;
    }

    static CatalogSettings? _settings;
    /// <summary>最近一次商店清单（联网或本地缓存）里的开关；没有清单时是默认值。</summary>
    public static CatalogSettings Settings { get { if (_settings == null) Cached(""); return _settings ??= new(); } }

    static List<string>? _groups;
    static Dictionary<string, string> _groupColors = new();
    /// <summary>分类的主题色（商店清单 groups 里的 color）；插件没写 color 时图标用它，新分类不用改宿主。</summary>
    public static string? GroupColor(string? category)
    {
        if (string.IsNullOrEmpty(category)) return null;
        if (_groups == null) Cached("");
        return _groupColors.TryGetValue(category!, out var c) ? c : null;
    }
    /// <summary>商店的分类顺序（清单里的 groups，与网站一致）；还没读到清单时为空。</summary>
    public static IReadOnlyList<string> Groups { get { if (_groups == null) Cached(""); return _groups ?? new List<string>(); } }

    /// <summary>插件显示用的分类：以商店清单为准（维护者可以给已发布的插件重新归类），其次插件包里写的。</summary>
    public static string CategoryOf(Manifest m)
    {
        var c = Cached(m.Id)?.Category;
        return !string.IsNullOrWhiteSpace(c) ? c! : (m.Category ?? "");
    }

    /// <summary>各年份 Revit 共用的缓存目录：开几个 Revit 也只问一次网站。测试或自定义目录时就放在 Root 里。</summary>
    internal static string SharedDir => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("THL_HOME")) ? Root
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "cache");

    /// <summary>缓存文件名带上清单地址的指纹：两份清单（2018～2024、2025 以后）和自定义地址互不覆盖。</summary>
    static string CatalogCachePath
    {
        get
        {
            var url = LoadConfig().CatalogUrl;
            if (_cachePath is { } p && p.Url == url) return p.Path;
            var path = Path.Combine(SharedDir, "catalog-" + Sha256Hex(System.Text.Encoding.UTF8.GetBytes(url)).Substring(0, 8) + ".json");
            // 旧版宿主把清单存在各年份自己的目录里：第一次升级时先拿来用，断网也有图标和名字
            try
            {
                var old = Path.Combine(Root, "catalog-cache.json");
                if (!File.Exists(path) && File.Exists(old))
                {
                    Directory.CreateDirectory(SharedDir);
                    File.Copy(old, path);
                    if (File.Exists(Path.ChangeExtension(old, ".base"))) { File.Copy(Path.ChangeExtension(old, ".base"), Path.ChangeExtension(path, ".base"), true); File.SetLastWriteTimeUtc(Path.ChangeExtension(path, ".base"), DateTime.UtcNow.AddDays(-2)); }
                }
            }
            catch { }
            _cachePath = new CachePath(url, path);
            return path;
        }
    }
    sealed class CachePath { public readonly string Url, Path; public CachePath(string url, string path) { Url = url; Path = path; } }
    static CachePath? _cachePath;
    static string CatalogBasePath => Path.ChangeExtension(CatalogCachePath, ".base");
    static string CatalogTagPath => Path.ChangeExtension(CatalogCachePath, ".etag");
    static Dictionary<string, CatalogItem>? _cached;

    /// <summary>上次成功读到的商店清单（本地缓存）里的这个插件；没有缓存返回 null。</summary>
    public static CatalogItem? Cached(string id)
    {
        var cached = _cached;
        if (cached == null)
        {
            var map = new Dictionary<string, CatalogItem>();   // 建好再整个换上去：后台刷新清单时别的线程不会读到半份
            try { if (File.Exists(CatalogCachePath)) foreach (var c in ParseCatalog(File.ReadAllText(CatalogCachePath))) map[c.Id] = c; }
            catch { /* 缓存坏了就当没有 */ }
            _cached = map;
            return map.TryGetValue(id, out var first) ? first : null;
        }
        return cached.TryGetValue(id, out var item) ? item : null;
    }

    /// <summary>功能区按钮上的名字：有短名用短名。</summary>
    public static string RibbonName(Manifest m) => Preset.ButtonText(m.Id, DisplayName(m));

    /// <summary>默认布局大改过时加一。旧布局排的顺序套在新面板上会乱，升级后按新默认顺序排一次，之后用户再排的不动。</summary>
    public const int LayoutVersion = 2;

    public static void AdoptNewLayout()
    {
        var c = LoadConfig();
        if (c.LayoutVersion >= LayoutVersion) return;
        c.Slots.Clear(); c.LayoutVersion = LayoutVersion; SaveConfig(c);
    }

    /// <summary>面板全开，按钮顺序回默认（下次启动生效）。</summary>
    public static void ResetLayout() { var c = LoadConfig(); c.HiddenPanels.Clear(); c.Slots.Clear(); SaveConfig(c); }

    public static void ExportSettings(string path) => File.WriteAllText(path, JsonSerializer.Serialize(LoadConfig(), Json));

    /// <summary>只带进「个人偏好」的几项；服务器地址、按钮编号这些跟本机走，不从文件里读。</summary>
    public static void ImportSettings(string path)
    {
        var from = JsonSerializer.Deserialize<Config>(File.ReadAllText(path), Json) ?? throw new InvalidDataException("不是天河落的设置文件");
        var c = LoadConfig();
        c.HiddenPanels = from.HiddenPanels ?? new(); c.NoShortcuts = from.NoShortcuts;
        c.Disabled = from.Disabled ?? new(); c.Slots = from.Slots ?? new(); c.LayoutVersion = from.LayoutVersion;
        SaveConfig(c);
    }

    /// <summary>被新工具合并掉的旧插件停用一次（可在插件中心再打开）。</summary>
    public static void RetireMerged(Action<string>? log = null)
    {
        var cfg = LoadConfig();
        var enabled = List().Where(p => p.Enabled).Select(p => (p.Manifest.Id, p.Manifest.Version)).ToList();
        var old = Preset.ToRetire(enabled, cfg.MergedDone);
        if (old.Count == 0) return;
        foreach (var id in old) { SetEnabled(id, false); log?.Invoke($"旧插件 {id} 已并进新工具，自动停用（插件中心里可再打开）。"); }
        cfg = LoadConfig(); cfg.MergedDone.AddRange(old); SaveConfig(cfg);
    }

    /// <summary>显示用的名字：商店里改过名就用新名字，否则用插件包里的名字。</summary>
    public static string DisplayName(Manifest m)
    {
        if (Preset.Find(m.Id) is { Rename: true } renamed) return renamed.Name;
        var c = Cached(m.Id);
        return c != null && !string.IsNullOrWhiteSpace(c.Name) ? c.Name : m.Name;
    }

    public static Pitch? PitchOf(string id) => Cached(id)?.Pitch is { Valid: true } p ? p : null;

    /// <summary>下载并安装一个商店条目。</summary>
    public static async Task<Manifest> InstallFromCatalogAsync(CatalogItem item)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "thl-" + Guid.NewGuid().ToString("N") + ".thlp");
        try
        {
            var du = new Uri(item.Download);
            var bytes = du.IsFile ? await ReadAllBytesAsyncC(du.LocalPath) : await WithRetry(c => c.GetByteArrayAsync(item.Download), DownloadTimeout);
            if (!string.IsNullOrWhiteSpace(item.Sha256))
            {
                var got = Sha256Hex(bytes);
                if (!string.Equals(got, item.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                    throw new StaleCatalogException("下载的文件校验失败（SHA256 与商店清单不一致），已拒绝安装。");
            }
            await WriteAllBytesAsyncC(tmp, bytes);
            var m = InstallPackage(tmp, requireSigned: true);
            if (IsNewer(item.Version, m.Version)) throw new InvalidDataException($"网站清单写的是 v{item.Version}，下到的包却是 v{m.Version}，要等作者修正");
            return m;
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>已装插件里，清单上有更新版本、这版宿主也装得了的。</summary>
    public static List<CatalogItem> Outdated(List<CatalogItem> catalog)
    {
        var byId = new Dictionary<string, CatalogItem>();
        foreach (var c in catalog) byId[c.Id] = c;
        return List().Select(p => byId.TryGetValue(p.Manifest.Id, out var c) && c.HostApi <= HostApiVersion && IsNewer(c.Version, p.Manifest.Version) ? c : null)
            .Where(c => c != null).Select(c => c!).ToList();
    }

    static readonly SemaphoreSlim _installGate = new(1, 1);   // 后台装、界面上点更新同时来时排队，不会两边抢同一个文件夹

    /// <summary>装商店里的插件。校验不过或旧包已删，多半是清单旧了：重新读清单再装，最多三次；其它错误照样抛出。</summary>
    public static async Task<Manifest> InstallLatestAsync(CatalogItem item)
    {
        await _installGate.WaitAsync().ConfigureAwait(false);
        try { return await InstallLatestCoreAsync(item).ConfigureAwait(false); }
        finally { _installGate.Release(); }
    }

    static async Task<Manifest> InstallLatestCoreAsync(CatalogItem item)
    {
        // 同一批里前一个插件可能刚重读过清单：先用本机最新的那份，不用每个都去问一遍
        item = CachedCatalog()?.FirstOrDefault(x => x.Id == item.Id) ?? item;
        for (int attempt = 1; ; attempt++)
        {
            try { return await InstallFromCatalogAsync(item).ConfigureAwait(false); }
            catch (Exception ex) when (attempt < 3 && !IsOffline(ex) && (ex is StaleCatalogException or HttpRequestException))
            {
                if (attempt > 1) await Task.Delay(3000).ConfigureAwait(false);
                try { item = (await FetchCatalogAsync().ConfigureAwait(false)).FirstOrDefault(x => x.Id == item.Id) ?? item; } catch { }
            }
        }
    }

    // 读写文件的异步包装：.NET Framework 没有 File.ReadAllTextAsync 等
    static Task<string> ReadAllTextAsyncC(string p) => Task.Run(() => File.ReadAllText(p));
    static Task<byte[]> ReadAllBytesAsyncC(string p) => Task.Run(() => File.ReadAllBytes(p));
    static Task WriteAllBytesAsyncC(string p, byte[] b) => Task.Run(() => File.WriteAllBytes(p, b));
    public static string Sha256Hex(byte[] data)
    {
        using var h = System.Security.Cryptography.SHA256.Create();
        var sb = new System.Text.StringBuilder(64);
        foreach (var b in h.ComputeHash(data)) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public static bool IsNewer(string remote, string local) =>
        Version.TryParse(remote, out var r) && Version.TryParse(local, out var l) && r > l;
}
