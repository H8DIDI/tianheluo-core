using System.Xml.Linq;

namespace THL.Host;

/// <summary>插件快捷键。写进 Revit 自己的 KeyboardShortcuts.xml，所以和原生命令一样敲字母就能启动，
/// 其他插件用户在「视图 → 用户界面 → 快捷键」里自己设。规则：只给常用插件配默认键；
/// 不覆盖任何已有的快捷键（相同或前缀重合都算冲突）；用户改过、删掉的不再动。</summary>
public static class Shortcuts
{
    public const string Center = "thl-center";

    /// <summary>默认键是插件名字的拼音首字母。前两个字母避开了 Revit 自带的双字母快捷键，
    /// 所以少数几个换了叫法（注释里写明）。</summary>
    public static readonly (string Id, string Key)[] Defaults =
    {
        (Center, "CJZX"),
        ("mep-bridge", "LJ"),
        ("break-tool", "DD"),
        ("mep-tidy", "ZL"),
        ("mep-focus", "GZSW"),
        ("link-bar", "KGT"),   // 开关条：LJ 是连接工具
        ("id-walk", "IDDW"),
        ("spot-level", "GXGC"),
        ("mep-clash", "GXPZ"),
        ("hanger-auto", "ZDJ"),
        ("duct-snap", "PGTB"),
        ("duct-route", "PGBR"),
        ("duct-elev", "PGBG"),
        ("well-depth", "JSJZ"),
        ("well-annotate", "JDY"),
        ("well-sheets", "ZKT"),   // 井展开图：JZ 被 Revit 占了
        ("sheet-organize", "TZBH"),   // 图纸编号：避开图纸管理 TZGL
        ("export-dwg", "TZDC"),
        ("export-nwc", "MXDC"),
        ("sheet-manager", "TZGL"),
        ("tag-tidy", "BJZL"),
        ("anno-avoid", "BZBR"),
        ("plan-batch", "LPM"),   // 批量平面：PL、PM 被占
        ("view-manager", "SGL"),   // 视图管理：ST 被占
        ("schedule-excel", "MXB"),
        ("family-rename", "ZGM"),
        ("quantity-export", "KXTL"),
        ("model-cleanup", "MXQL"),
        ("cmd-search", "MLSS"),
        ("desk-cat", "GWM"),
        ("news-nook", "JRCC"),
        ("desk-pulse", "GWC"),
        ("task-hud", "DSDB"),
        ("word-float", "NDC"),   // 单词扭蛋：DC 被 Revit 占了
        ("section-box-fit", "JBPQ"),
        ("why-hidden", "GJKBJ"),
        ("clash-any", "PZRY"),
        ("mep-opening", "KDTG"),
        ("cable-3d", "QJST"),
        ("circuit-kit", "DQHL"),
        ("panel-sld", "XTPD"),
        ("elec-calc", "FHJS"),
        ("join-batch", "QXLJ"),
        ("wall-kit", "QZL"),
        ("elem-split", "GJFD"),
        ("rebar-bsw", "LBQ"),
        ("conc-face", "MBMH"),
        ("brick-layout", "QTPZ"),
        ("infill-frame", "QTJG"),
        ("opening-detail", "MCDY"),
        ("room-finish", "MCSC"),
        ("tile-layout", "QDZ"),
        ("stud-frame", "BZLG"),
        ("room-unfold", "QMZK"),
        ("int-elevs", "FJLM"),
        ("road-builder", "JDL"),
        ("topo-fit", "DXTH"),
        ("pit-earth", "JKTF"),
        ("site-layout", "SGCD"),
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
    public static bool Apply(XElement root, IEnumerable<Button> buttons, Dictionary<string, string> commandIds, List<string> done, Action<string>? log = null)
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
            if (key == null || done.Contains(b.Id)) continue;
            // 表里已经有键（我们上次写的，或用户自己设的）：以后不再管它
            if (Keys(Entry(root, b.CommandId)).Length > 0) { done.Add(b.Id); continue; }
            if (Taken(root, key)) { log?.Invoke($"快捷键 {key}（{b.Name}）和已有快捷键冲突，没有设置。"); continue; }
            Ensure(root, b).SetAttributeValue("Shortcuts", key);
            changed = true;
        }
        return changed;
    }

    /// <summary>读写 Revit 的快捷键文件。用户从没改过快捷键时没有这个文件，从 Revit 自带的完整默认表复制一份再加；
    /// 两个都找不到就什么也不做（不能写出一份只有我们几条的表）。</summary>
    public static void ApplyToRevit(int year, IReadOnlyList<Button> buttons, Action<string>? log = null)
    {
        var userDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Autodesk", "Revit", "Autodesk Revit " + year);
        var user = Path.Combine(userDir, "KeyboardShortcuts.xml");
        var factory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Autodesk", "RVT " + year, "UserDataCache", "KeyboardShortcuts.xml");
        var source = File.Exists(user) ? user : File.Exists(factory) ? factory : null;
        if (source == null) { log?.Invoke($"找不到 Revit {year} 的快捷键文件，默认快捷键没有设置（可在「视图 → 用户界面 → 快捷键」里自己设）。"); return; }

        var doc = XDocument.Load(source);
        if (doc.Root?.Name.LocalName != "Shortcuts") return;
        var cfg = Store.LoadConfig();
        if (Apply(doc.Root, buttons, cfg.CommandIds, cfg.ShortcutDone, log))
        {
            Directory.CreateDirectory(userDir);
            if (File.Exists(user) && !File.Exists(user + ".thl-bak")) File.Copy(user, user + ".thl-bak");   // 第一次改之前留一份原样
            doc.Save(user);
        }
        Store.SaveConfig(cfg);
    }
}
