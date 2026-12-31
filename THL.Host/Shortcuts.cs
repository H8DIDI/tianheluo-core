using System.Xml.Linq;

namespace THL.Host;

/// <summary>插件快捷键。写进 Revit 自己的 KeyboardShortcuts.xml，所以和原生命令一样敲字母就能启动，
/// 其他插件用户在「视图 → 用户界面 → 快捷键」里自己设。规则：只给常用插件配默认键；
/// 不覆盖任何已有的快捷键（相同或前缀重合都算冲突）；用户改过、删掉的不再动。</summary>
public static class Shortcuts
{
    public const string Center = "thl-center";

    /// <summary>默认键是功能区按钮名字（见 Preset.Short）的拼音首字母。前两个字母避开了 Revit 自带的双字母快捷键，
    /// 所以少数几个换了叫法（注释里写明）。</summary>
    public static readonly (string Id, string Key)[] Defaults =
    {
        (Center, "CJZX"),
        ("mep-bridge", "LJ"),
        ("break-tool", "DD"),
        ("mep-tidy", "ZL"),
        ("mep-focus", "GZSW"),
        ("link-bar", "KGLJ"),   // 开关链接：LJ 开头是连接工具
        ("id-walk", "QDDW"),
        ("spot-level", "GXGC"),
        ("hanger-auto", "ZJBZ"),
        ("duct-snap", "PGTJ"),
        ("duct-route", "PGBR"),
        ("duct-elev", "PGBG"),
        ("well-depth", "JSJZ"),
        ("well-annotate", "DYBZ"),
        ("well-sheets", "ZKT"),   // 井展开图：JZ 被 Revit 占了
        ("sheet-organize", "TZBH"),   // 图纸编号：避开图纸管理 TZGL
        ("export-dwg", "TZDC"),
        ("export-nwc", "NWCD"),
        ("web-preview", "WYMY"),
        ("model-export", "MXDC"),
        ("sheet-manager", "TZGL"),
        ("tag-tidy", "BJZL"),
        ("anno-avoid", "BZBR"),
        ("plan-batch", "LPM"),   // 批量平面：PL、PM 被占
        ("view-manager", "SGL"),   // 视图管理：ST 被占
        ("schedule-excel", "BGHD"),
        ("family-rename", "GMGJ"),
        ("quantity-export", "KXTL"),
        ("model-cleanup", "MXQL"),
        ("cmd-search", "MLSS"),
        ("desk-cat", "GWXY"),
        ("news-nook", "JRCC"),
        ("desk-pulse", "GWC"),
        ("task-hud", "DSDB"),
        ("word-float", "NDC"),   // 单词扭蛋：DC 被 Revit 占了
        ("section-box-fit", "JBPQ"),
        ("why-hidden", "YCYY"),
        ("clash-any", "PZJC"),
        ("rebar-3d-view", "GJSW"),
        ("lan-view", "KMX"),   // 扫码看模型：SM 被 Revit 占了
        ("mep-opening", "KDTG"),
        ("cable-3d", "QJDL"),
        ("circuit-kit", "DQHL"),
        ("panel-sld", "XTTZ"),
        ("elec-calc", "FHJS"),
        ("join-batch", "HBLJ"),
        ("wall-kit", "QZTZ"),
        ("elem-split", "GJFD"),
        ("rebar-bsw", "LBPJ"),
        ("conc-face", "MBMH"),
        ("brick-layout", "QTPZ"),
        ("infill-frame", "QLGZ"),
        ("opening-detail", "MCDY"),
        ("room-finish", "FJMC"),
        ("tile-layout", "QDPT"),
        ("stud-frame", "BZLG"),
        ("room-unfold", "QMZK"),
        ("int-elevs", "FJLM"),
        ("road-builder", "XJDL"),
        ("topo-fit", "DXTH"),
        ("pit-earth", "JKTF"),
        ("site-layout", "SGCB"),
    };

    public sealed record Button(string Id, string CommandId, string Name, string Path);

    static string Keys(XElement? e) => (string?)e?.Attribute("Shortcuts") ?? "";

    static XElement? Entry(XElement root, string commandId) =>
        root.Elements("ShortcutItem").FirstOrDefault(e => (string?)e.Attribute("CommandId") == commandId);

    static XElement Ensure(XElement root, Button b)
    {
        var e = Entry(root, b.CommandId);
        if (e != null) return e;
        e = new XElement("ShortcutItem", new XAttribute("CommandName", b.Name), new XAttribute("CommandId", b.CommandId), new XAttribute("Paths", b.Path));
        root.Add(e);
        return e;
    }

    static bool Taken(XElement root, string key) =>
        root.Elements("ShortcutItem").SelectMany(e => Keys(e).Split(new[] { '#' }, StringSplitOptions.RemoveEmptyEntries))
            .Any(k => k.StartsWith(key, StringComparison.OrdinalIgnoreCase) || key.StartsWith(k, StringComparison.OrdinalIgnoreCase));

    /// <summary>按当前功能区按钮更新快捷键表。commandIds / done 会被改写（调用方负责保存）。返回表有没有改动。</summary>
    public static bool Apply(XElement root, IEnumerable<Button> buttons, Dictionary<string, string> commandIds, List<string> done, Action<string>? log = null, bool add = true)
    {
        bool changed = false;
        foreach (var b in buttons)
        {
            // 插件换了面板或进了「更多」，控件路径会变：把原来的快捷键搬过去
            if (commandIds.TryGetValue(b.Id, out var old) && old != b.CommandId && Entry(root, old) is { } prev)
            {
                if (Keys(prev).Length > 0 && Keys(Entry(root, b.CommandId)).Length == 0)
                {
                    Ensure(root, b).SetAttributeValue("Shortcuts", Keys(prev));
                    changed = true;
                }
                prev.Remove();
                changed = true;
            }
            commandIds[b.Id] = b.CommandId;

            var key = Array.Find(Defaults, d => d.Id == b.Id).Key;
            if (!add || key == null || done.Contains(b.Id)) continue;
            // 表里已经有键（我们上次写的，或用户自己设的）：以后不再管它
            if (Keys(Entry(root, b.CommandId)).Length > 0) { done.Add(b.Id); continue; }
            if (Taken(root, key)) { log?.Invoke($"快捷键 {key}（{b.Name}）和已有快捷键冲突，没有设置。"); continue; }
            Ensure(root, b).SetAttributeValue("Shortcuts", key);
            changed = true;
        }
        return changed;
    }

    /// <summary>在「命令 id → 快捷键」整张表上做同样的事（表来自 Revit 自己，含默认键）。
    /// 按钮按控件路径最后一段认（Revit 实际的 id 和我们拼的可能差几个前缀）；saved 是用户原有的快捷键文件，
    /// 用来把换了面板的按钮上的键带过来。返回改了哪些命令。</summary>
    public static List<string> Merge(IDictionary<string, List<string>> table, IEnumerable<Button> buttons, XElement? saved,
        Dictionary<string, string> commandIds, List<string> done, Action<string>? log = null, bool add = true)
    {
        var real = new List<Button>();
        foreach (var b in buttons)
        {
            var tail = "%" + b.CommandId.Split('%').Last();
            var key = table.Keys.FirstOrDefault(k => k.EndsWith(tail, StringComparison.Ordinal));
            if (key != null) real.Add(b with { CommandId = key });
            else log?.Invoke($"Revit 的命令表里没有「{b.Name}」，快捷键没有设置。");
        }
        var root = new XElement("Shortcuts", table.Select(p =>
            new XElement("ShortcutItem", new XAttribute("CommandId", p.Key), new XAttribute("Shortcuts", string.Join("#", p.Value)))));
        foreach (var b in real)
            if (commandIds.TryGetValue(b.Id, out var old) && !table.ContainsKey(old) && saved != null && Entry(saved, old) is { } prev)
                root.Add(new XElement(prev));
        Apply(root, real, commandIds, done, log, add);
        var changed = new List<string>();
        foreach (var b in real)
        {
            var now = Keys(Entry(root, b.CommandId)).Split(new[] { '#' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            if (now.SequenceEqual(table[b.CommandId])) continue;
            table[b.CommandId] = now;
            changed.Add(b.CommandId);
        }
        return changed;
    }

    static string UserFile(int year) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "Revit", "Autodesk Revit " + year, "KeyboardShortcuts.xml");

    /// <summary>用 Revit 界面库里的快捷键服务（和它自带的「快捷键」对话框同一套）：从没改过快捷键的电脑上
    /// 也能拿到含默认键的完整表，保存后马上生效，不用重启。要在功能区建好以后调用。
    /// 返回 false 表示这个版本的 Revit 用不了这条路（改走写文件）。</summary>
    public static bool ApplyLive(int year, IReadOnlyList<Button> buttons, Action<string>? log = null)
    {
        // 有些年份启动时还没加载 UIFrameworkServices（用到才加载），没有就从 Revit 目录加载
        Type? Find(string assembly, string type)
        {
            var a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == assembly);
            try { a ??= System.Reflection.Assembly.Load(assembly); } catch (Exception ex) { log?.Invoke($"快捷键：加载不了 {assembly}：{ex.Message}"); }
            return a?.GetType(type);
        }
        bool No(string why) { log?.Invoke("快捷键：Revit 自己的快捷键服务用不了（" + why + "），改走写文件。"); return false; }
        var helper = Find("UIFramework", "UIFramework.ShortcutsHelper");
        var service = Find("UIFrameworkServices", "UIFrameworkServices.KeyboardShortcutService");
        var load = helper?.GetMethod("LoadShortcuts", Type.EmptyTypes);
        var save = helper?.GetMethods().FirstOrDefault(m => m.Name == "SaveShortcuts" && m.GetParameters().Length == 1);
        var live = service?.GetMethod("applyShortcutChanges");
        if (load == null || save == null || live == null) return No($"类 {helper != null}/{service != null}，方法 {load != null}/{save != null}/{live != null}");

        // 2018~2023 把内置默认键表缓存在这个字段里，而 applyShortcutChanges 会把传进去的条目里已经绑定的键删掉：
        // 缓存用一次就空了，再读就缺默认键。所以每次用之前、用完之后都清掉，让 Revit 重新读一份（2024 起没有这个缓存）。
        var cache = helper!.GetField("mPredefinedShortcuts", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        void Fresh() => cache?.SetValue(null, null);
        try
        {
            Fresh();
            helper.GetMethod("LoadCommands", Type.EmptyTypes)?.Invoke(null, null);
            Fresh();
            if (load.Invoke(null, null) is not System.Collections.IDictionary items) return No("读不到命令表");
            // LoadShortcuts 只给「已经有键」的命令（实测 2025：202 条，没有我们的按钮）；
            // 全部命令在 Commands 里，把我们的按钮从那里补进表。不能整张换成 Commands。
            if (helper.GetProperty("Commands")?.GetValue(null) is System.Collections.IDictionary all)
                foreach (var b in buttons)
                {
                    var tail = "%" + b.CommandId.Split('%').Last();
                    bool Ours(object k) => k is string id && id.EndsWith(tail, StringComparison.Ordinal);
                    if (items.Keys.Cast<object>().Any(Ours)) continue;
                    if (all.Keys.Cast<object>().FirstOrDefault(Ours) is { } key) items[key] = all[key];
                }
            // 从内置表新读的条目没有名字和位置，存进文件前从命令表补上（和 Revit 自己的做法一样）
            if (cache != null && helper.GetProperty("Commands")?.GetValue(null) is System.Collections.IDictionary named)
                foreach (System.Collections.DictionaryEntry e in items)
                    if (e.Value != null && named[e.Key] is { } from)
                        foreach (var name in new[] { "CommandName", "CommandPaths" })
                            if (e.Value.GetType().GetProperty(name) is { } prop && string.IsNullOrEmpty(prop.GetValue(e.Value) as string))
                                prop.SetValue(e.Value, prop.GetValue(from));
            var table = new Dictionary<string, List<string>>();
            System.Collections.IList? KeysOf(object? item) => item?.GetType().GetProperty("Shortcuts")?.GetValue(item) as System.Collections.IList;
            foreach (System.Collections.DictionaryEntry e in items)
                if (e.Key is string id && KeysOf(e.Value) is { } keys) table[id] = keys.Cast<string>().ToList();
            // Revit 自带几十条默认键；表里看不到它们说明没读全，宁可不写，免得把默认键冲掉
            int native = table.Count(p => p.Key.StartsWith("ID_", StringComparison.Ordinal) && p.Value.Count > 0);
            if (native < 20) return No($"命令表 {table.Count} 条，自带键只有 {native} 条");

            var user = UserFile(year);
            var saved = File.Exists(user) ? XDocument.Load(user).Root : null;
            var cfg = Store.LoadConfig();
            var changed = Merge(table, buttons, saved, cfg.CommandIds, cfg.ShortcutDone, log, add: !cfg.NoShortcuts);
            if (changed.Count > 0)
            {
                if (saved != null && !File.Exists(user + ".thl-bak")) File.Copy(user, user + ".thl-bak");
                foreach (var id in changed)
                {
                    var keys = KeysOf(items[id])!;
                    keys.Clear();
                    foreach (var k in table[id]) keys.Add(k);
                }
                save.Invoke(null, new object?[] { items.Values });      // 先存再生效：生效那一步会改动这张表
                live.Invoke(null, new object[] { items });
                if (cache != null) service!.GetMethod("addHardCodedShortcuts", Type.EmptyTypes)?.Invoke(null, null);
            }
            Store.SaveConfig(cfg);
            log?.Invoke($"快捷键：Revit 命令表 {table.Count} 条，自带键 {native} 条，新设 {changed.Count} 个。");
            return true;
        }
        finally { Fresh(); }
    }

    /// <summary>读写 Revit 的快捷键文件。用户从没改过快捷键时没有这个文件，从 Revit 自带的完整默认表复制一份再加；
    /// 两个都找不到就什么也不做（不能写出一份只有我们几条的表）。</summary>
    public static void ApplyToRevit(int year, IReadOnlyList<Button> buttons, Action<string>? log = null)
    {
        var user = UserFile(year);
        var userDir = Path.GetDirectoryName(user)!;
        var factory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + year, "UserDataCache", "KeyboardShortcuts.xml");
        var source = File.Exists(user) ? user : File.Exists(factory) ? factory : null;
        if (source == null) { log?.Invoke($"找不到 Revit {year} 的快捷键文件，默认快捷键没有设置（可在「视图 → 用户界面 → 快捷键」里自己设）。"); return; }

        var doc = XDocument.Load(source);
        if (doc.Root?.Name.LocalName != "Shortcuts") return;
        var cfg = Store.LoadConfig();
        if (Apply(doc.Root, buttons, cfg.CommandIds, cfg.ShortcutDone, log, add: !cfg.NoShortcuts))
        {
            Directory.CreateDirectory(userDir);
            if (File.Exists(user) && !File.Exists(user + ".thl-bak")) File.Copy(user, user + ".thl-bak");   // 第一次改之前留一份原样
            doc.Save(user);
        }
        Store.SaveConfig(cfg);
    }
}
