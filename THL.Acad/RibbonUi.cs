using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Windows;

namespace THL.Host;

/// <summary>「天河落」选项卡的内容。只用 AdWindows，不碰图纸和文档，所以能在 AutoCAD 外测试（tests/AcadHostTest）。</summary>
public static class RibbonUi
{
    public const string TabId = "THL_TAB";
    const string HubPanelId = "THL_PANEL_HUB";
    const string PluginPanelPrefix = "THL_PANEL_P_";

    public static RibbonTab CreateTab(ICommand handler)
    {
        var tab = new RibbonTab { Title = "天河落", Id = TabId };
        var hub = new RibbonPanelSource { Title = "天河落", Id = HubPanelId };
        hub.Items.Add(MakeButton("THL_OPEN", "插件中心", "THL", "搜索、运行、安装、更新、停用和卸载天河落插件（命令：THL）", Icons.Logo(32), Icons.Logo(16), handler));
        tab.Panels.Add(new RibbonPanel { Source = hub });
        return tab;
    }

    /// <summary>让插件面板和已安装插件一致；内容没变就不动，避免功能区闪烁。返回是否重建了。</summary>
    public static bool Sync(RibbonTab tab, IReadOnlyList<Installed> enabled, ICommand handler)
    {
        var plan = RibbonPlan.Build(enabled, p => Store.CategoryOf(p.Manifest), Store.Groups);
        var signature = string.Join("\n", plan.Select(g => g.Title + "|" + string.Join("|", g.Direct.Concat(g.More).Select(p =>
            p.Manifest.Id + "," + p.Manifest.Version + "," + p.Manifest.Session + "," + Store.DisplayName(p.Manifest) + "," + TipOf(p))) + "|" + g.Direct.Count));
        if (tab.Tag as string == signature) return false;

        // 先把新面板全部建好再换上去：中途出错时原来的按钮还在
        var fresh = new List<RibbonPanel>();
        foreach (var g in plan)
        {
            var src = new RibbonPanelSource { Title = g.Title, Id = PluginPanelPrefix + g.Title };
            foreach (var p in g.Direct) src.Items.Add(PluginButton(p, handler, large: true));
            if (g.More.Count > 0)
            {
                var more = new RibbonSplitButton
                {
                    Id = "THL_MORE_" + g.Title, Text = "更多", ShowText = true, ShowImage = true, Size = RibbonItemSize.Large, Orientation = Orientation.Vertical,
                    LargeImage = MoreIcon(g.Title, 32), Image = MoreIcon(g.Title, 16), ToolTip = $"「{g.Title}」里的另外 {g.More.Count} 个插件",
                    IsSplit = false, IsSynchronizedWithCurrentItem = false, ListStyle = RibbonSplitButtonListStyle.List,
                };
                foreach (var p in g.More) more.Items.Add(PluginButton(p, handler, large: false));
                src.Items.Add(more);
            }
            fresh.Add(new RibbonPanel { Source = src });
        }
        if (plan.Count == 0)
        {
            var src = new RibbonPanelSource { Title = "已装插件", Id = PluginPanelPrefix + "EMPTY" };
            src.Items.Add(MakeButton("THL_P_EMPTY", "去商店\n装插件", "THL", "还没有安装插件。打开插件中心 → 商店。", Icons.Logo(32), Icons.Logo(16), handler));
            fresh.Add(new RibbonPanel { Source = src });
        }
        foreach (var old in tab.Panels.Where(x => x.Source?.Id?.StartsWith(PluginPanelPrefix, StringComparison.Ordinal) == true).ToList()) tab.Panels.Remove(old);
        foreach (var x in fresh) tab.Panels.Add(x);
        tab.Tag = signature;
        return true;
    }

    /// <summary>选项卡里的所有按钮（含「更多」下拉里的）。</summary>
    public static IEnumerable<RibbonButton> Buttons(RibbonTab tab)
    {
        foreach (var item in tab.Panels.Where(p => p.Source != null).SelectMany(p => p.Source.Items))
        {
            if (item is RibbonSplitButton split) foreach (var b in split.Items.OfType<RibbonButton>()) yield return b;
            else if (item is RibbonButton b) yield return b;
        }
    }

    static ImageSource MoreIcon(string category, int px) => Icons.Generate(new Manifest { Name = "更多", Glyph = "…", Category = category, Color = Store.GroupColor(category) ?? "#64748B" }, px);

    static string TipOf(Installed p)
        => Store.PitchOf(p.Manifest.Id)?.Tip ?? (string.IsNullOrWhiteSpace(p.Manifest.Description) ? Store.DisplayName(p.Manifest) : p.Manifest.Description);

    static RibbonButton PluginButton(Installed p, ICommand handler, bool large)
    {
        ImageSource? l = null, s = null;
        try { l = Icons.ForPlugin(p, 32); s = Icons.ForPlugin(p, 16); } catch { }
        var cmd = CommandOf(p.Manifest);
        var b = MakeButton("THL_P_" + p.Manifest.Id, Store.DisplayName(p.Manifest), cmd, TipOf(p) + "\n命令：THLRUN " + p.Manifest.Id, l, s, handler);
        if (!large) { b.Size = RibbonItemSize.Standard; b.Orientation = Orientation.Horizontal; }
        return b;
    }

    /// <summary>普通插件在当前图纸里运行；plugin.json 写了 session 的在应用级运行（能打开、切换、关闭图纸）。</summary>
    public static string CommandOf(Manifest m) => (m.Session ? "THLRUNS " : "THLRUN ") + m.Id;

    static RibbonButton MakeButton(string id, string text, string command, string tip, ImageSource? large, ImageSource? small, ICommand handler) => new()
    {
        Id = id, Text = text, ShowText = true, ShowImage = true, Size = RibbonItemSize.Large, Orientation = Orientation.Vertical,
        LargeImage = large, Image = small, ToolTip = tip, CommandParameter = command, CommandHandler = handler,
    };
}
