using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace THL.Host;

/// <summary>插件中心：搜索 / 运行 / 安装 / 更新 / 停用 / 卸载。纯代码构建的深色窗口。</summary>
public sealed class LauncherWindow : Window
{
    const string AppName = "Revit";
    /// <summary>用户选择「运行」的插件；窗口关闭后由 OpenLauncher 执行。</summary>
    public Installed? RunTarget { get; private set; }
    /// <summary>连点 Logo 5 次：关窗后由 OpenLauncher 启动彩蛋（需要 Revit API 上下文）。</summary>
    public bool EggRequested { get; private set; }

    static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    static readonly Brush Blue3 = B("#3B9BFF");
    static readonly Brush Bg = B("#0B0B0E"), Card = B("#14141A"), Line = B("#26262F"), Fg = B("#F2F4F7"),
                          Mute = B("#8E96A3"), Blue = B("#3B9BFF"), Ok = Blue3, Warn = B("#D9650A");
    // 整个项目只用三种颜色：蓝、灰白、橙（只用于警告和删除）

    readonly TextBox _search = new();
    readonly StackPanel _list = new();
    readonly TextBlock _status = new();
    readonly Button _tabInstalled = new(), _tabStore = new();
    bool _storeTab;
    List<CatalogItem>? _catalog;
    Dictionary<string, long> _counts = new();
    HostRelease? _hostRelease;
    readonly Border _banner = new();
    readonly TextBlock _bannerText = new();
    readonly Button _updateBtn = MakeButton("已是最新", false);   // 唯一的更新按钮：宿主和插件一起
    readonly Button _objectsBtn = MakeButton("设置", false);
    readonly Button _aiBtn = MakeButton("AI 端口", false);
    /// <summary>用户点了「AI 端口详细设置」：关窗后打开它的控制窗口。</summary>
    public bool AiPanelRequested { get; private set; }
    bool _busy;
    /// <summary>分类筛选：空 = 全部。</summary>
    string _category = "";
    readonly WrapPanel _cats = new() { Margin = new Thickness(20, 8, 20, 0) };
    /// <summary>搜索防抖：停顿一下再刷新列表，连续打字不会每个字都重建一遍。</summary>
    readonly System.Windows.Threading.DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    /// <summary>每次 Render 加一；分批追加的行发现编号变了就停（已经有更新的一次渲染）。</summary>
    int _renderGen;

    public LauncherWindow()
    {
        Title = "天河落 · 插件中心";
        Width = 760; Height = 600; MinWidth = 560; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Bg; Foreground = Fg;
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

        // 关窗后停掉还没执行的搜索刷新和分批追加
        Closed += (_, _) => { _renderGen++; _searchTimer.Stop(); };

        var root = new DockPanel { Margin = new Thickness(0) };

        // 搜索框
        var top = new Border { Padding = new Thickness(20, 16, 20, 12), BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1) };
        _search.FontSize = 18; _search.Background = Brushes.Transparent; _search.Foreground = Fg;
        _search.CaretBrush = Blue; _search.BorderThickness = new Thickness(0); _search.Padding = new Thickness(2, 6, 2, 6);
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Render(); };
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !_storeTab) { var first = Filter(InstalledInOrder()).FirstOrDefault(p => p.Enabled); if (first != null) Run(first); }
        };
        var ph = new TextBlock { Text = "搜索插件…  拼音、首字母、或说要干什么都行", Foreground = B("#5D5D69"), FontSize = 18, IsHitTestVisible = false, Margin = new Thickness(8, 6, 0, 0) };
        _search.TextChanged += (_, _) => ph.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var logo = new System.Windows.Controls.Image { Source = Icons.Logo(64), Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var searchGrid = new Grid { Children = { _search, ph } };
        var topRow = new DockPanel();
        DockPanel.SetDock(logo, Dock.Left);
        var aiMore = MakeButton("…", false);
        aiMore.ToolTip = "AI 端口详细设置：权限、复制接入说明";
        aiMore.Click += (_, _) => { AiPanelRequested = true; Close(); };
        aiMore.Margin = new Thickness(4, 0, 0, 0);
        _aiBtn.Margin = new Thickness(12, 0, 0, 0);
        _aiBtn.Click += (_, _) => ToggleAiPort();
        var ai = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ai.Children.Add(_aiBtn); ai.Children.Add(aiMore);
        DockPanel.SetDock(ai, Dock.Right);
        ShowAiState();
        topRow.Children.Add(logo); topRow.Children.Add(ai); topRow.Children.Add(searchGrid);
        AttachEgg(logo);
        top.Child = topRow;
        DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

        // 宿主更新横幅（默认隐藏）
        _banner.Background = B("#10263A"); _banner.BorderBrush = B("#1F4A73"); _banner.BorderThickness = new Thickness(0, 0, 0, 1);
        _banner.Padding = new Thickness(20, 9, 20, 9); _banner.Visibility = Visibility.Collapsed;
        var bannerRow = new DockPanel();
        _bannerText.Foreground = B("#BFE0FF"); _bannerText.VerticalAlignment = VerticalAlignment.Center; _bannerText.TextWrapping = TextWrapping.Wrap; _bannerText.FontSize = 13;
        bannerRow.Children.Add(_bannerText);
        _banner.Child = bannerRow;
        DockPanel.SetDock(_banner, Dock.Top); root.Children.Add(_banner);

        // 标签
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(20, 10, 20, 0) };
        StyleTab(_tabInstalled, "已安装"); StyleTab(_tabStore, "商店");
        _tabInstalled.Click += (_, _) => { _storeTab = false; _category = ""; Render(); };
        _tabStore.Click += async (_, _) => { _storeTab = true; _category = ""; Render(); await LoadCatalogAsync(); };
        tabs.Children.Add(_tabInstalled); tabs.Children.Add(_tabStore);
        // 官网地址：分享插件时别人能找到你。单击打开，右键复制
        const string SiteUrl = "https://tianheluo.com";
        var site = new TextBlock
        {
            Text = "官网 tianheluo.com", Foreground = Blue, Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 12, 20, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "单击打开官网；右键复制地址（分享插件时把这个地址发给别人）",
        };
        site.MouseLeftButtonUp += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(SiteUrl) { UseShellExecute = true }); }
            catch (Exception ex) { Flash("打开官网失败：" + ex.Message); }
        };
        site.MouseRightButtonUp += (_, _) => Flash(ClipboardUtil.TrySet(SiteUrl) ? "已复制官网地址：" + SiteUrl : "剪贴板被别的程序占用，请再试一次");
        var tabRow = new DockPanel();
        DockPanel.SetDock(site, Dock.Right);
        tabRow.Children.Add(site); tabRow.Children.Add(tabs);
        DockPanel.SetDock(tabRow, Dock.Top); root.Children.Add(tabRow);
        DockPanel.SetDock(_cats, Dock.Top); root.Children.Add(_cats);

        // 底栏
        var bottom = new Border { Padding = new Thickness(20, 10, 20, 10), BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        var bar = new DockPanel();
        var install = MakeButton("安装插件包…", false);
        install.Click += (_, _) => InstallFromFile();
        DockPanel.SetDock(install, Dock.Right);
        var feedback = MakeButton("反馈", false);
        feedback.Click += (_, _) => ShowFeedbackDialog();
        DockPanel.SetDock(feedback, Dock.Right);
        _updateBtn.Click += async (_, _) => { if (UpdateCount() > 0) await UpdateEverythingAsync(); else await CheckAllAsync(false); };
        _objectsBtn.ToolTip = "常用插件、功能区面板、快捷键、备份";
        _objectsBtn.Click += async (_, _) => await ChooseObjectsAsync();
        DockPanel.SetDock(_updateBtn, Dock.Right);
        _status.Foreground = Mute; _status.VerticalAlignment = VerticalAlignment.Center; _status.TextTrimming = TextTrimming.CharacterEllipsis;
        bar.Children.Add(install); bar.Children.Add(feedback); bar.Children.Add(_objectsBtn); bar.Children.Add(_updateBtn); bar.Children.Add(_status);
        bottom.Child = bar;
        DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

        // 列表
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Padding = new Thickness(12, 8, 12, 8) };
        root.Children.Add(scroll);
        Content = root;

        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) =>
        {
            // 先用上次存下的商店清单：商店页秒开、更新提示马上有；联网刷新完再换成最新的
            _catalog ??= Store.CachedCatalog();
            _search.Focus(); Render(); UpdateBanner();
            Flash($"天河落 v{HostUpdater.Current}");
            _ = CheckAllAsync(true);
        };
    }

    // ---------- 渲染 ----------
    IEnumerable<Installed> Filter(IEnumerable<Installed> src) => ByCategory(Search(src), p => Store.CategoryOf(p.Manifest));

    IEnumerable<Installed> Search(IEnumerable<Installed> src)
    {
        // 模糊搜索（FuzzySearch：拼音、首字母、同音错字、近义词、一句话描述），有搜索词时按相关程度排
        var q = _search.Text.Trim();
        return q.Length == 0 ? src : FuzzySearch.Rank(src, p =>
        {
            var c = Store.Cached(p.Manifest.Id);
            return FuzzySearch.ForPlugin(Store.DisplayName(p.Manifest), c?.Aliases.Concat(new[] { p.Manifest.Name }) ?? new[] { p.Manifest.Name },
                p.Manifest.Id, c?.Pitch, c?.Category ?? p.Manifest.Category, c?.Summary, p.Manifest.Description + " " + (c?.Description ?? ""), c?.Features);
        }, q);
    }

    IEnumerable<T> ByCategory<T>(IEnumerable<T> src, Func<T, string> cat)
        => _category.Length == 0 ? src : src.Where(x => cat(x) == _category);

    /// <summary>分类按钮行：「全部」+ 当前页（已按搜索过滤）里出现的分类，顺序同商店；每个带数量。</summary>
    void RenderCategories(IEnumerable<string> cats)
    {
        _cats.Children.Clear();
        var counts = cats.Where(c => !string.IsNullOrWhiteSpace(c)).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        if (_category.Length > 0 && !counts.ContainsKey(_category)) counts[_category] = 0;
        if (counts.Count < 2 && _category.Length == 0) { _cats.Visibility = Visibility.Collapsed; return; }
        _cats.Visibility = Visibility.Visible;
        var order = Store.Groups.ToList();
        var names = counts.Keys.OrderBy(c => { int i = order.IndexOf(c); return i < 0 ? int.MaxValue : i; }).ThenBy(c => c, StringComparer.CurrentCulture);
        _cats.Children.Add(CatChip("全部", "", counts.Values.Sum()));
        foreach (var c in names) _cats.Children.Add(CatChip(c, c, counts[c]));
    }

    Button CatChip(string text, string value, int n)
    {
        bool on = _category == value;
        var b = new Button
        {
            Content = text + "  " + n, FontSize = 12, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 6), Cursor = Cursors.Hand,
            Foreground = on ? Brushes.White : Mute, Background = on ? Blue : Brushes.Transparent, BorderBrush = on ? Blue : Line, BorderThickness = new Thickness(1),
        };
        b.Template = FlatTemplate(10);
        b.Click += (_, _) => { _category = value; Render(); };
        return b;
    }

    /// <summary>先同步放前 20 行（首屏马上可见），其余在界面空闲时分批追加，列表再长也不会卡住窗口。</summary>
    void AddRows<T>(IReadOnlyList<T> items, Func<T, UIElement> make)
    {
        const int First = 20, Batch = 25;
        int gen = _renderGen;
        int i = 0;
        for (; i < items.Count && i < First; i++) _list.Children.Add(make(items[i]));
        void Next(int start)
        {
            if (gen != _renderGen || start >= items.Count) return;
            int end = Math.Min(items.Count, start + Batch);
            // 这段在界面空闲时执行，窗口关了以后异常会直接落到 Revit 的消息循环里（可能带崩 Revit），所以单行出错就跳过
            for (int k = start; k < end; k++) try { _list.Children.Add(make(items[k])); } catch { }
            Dispatcher.BeginInvoke(new Action(() => Next(end)), System.Windows.Threading.DispatcherPriority.Background);
        }
        if (i < items.Count) Dispatcher.BeginInvoke(new Action(() => Next(i)), System.Windows.Threading.DispatcherPriority.Background);
    }

    void Render()
    {
        _tabInstalled.Foreground = _storeTab ? Mute : Fg; _tabStore.Foreground = _storeTab ? Fg : Mute;
        var updateCount = PluginUpdates().Count;
        _tabInstalled.Content = updateCount > 0 ? $"已安装 · {updateCount} 个可更新" : "已安装";
        ShowUpdateButton();
        _renderGen++;
        _list.Children.Clear();
        if (_storeTab) RenderStore(); else RenderInstalled();
    }

    /// <summary>已安装插件按功能区顺序（Store 的 slots）排列；没有槽位的排在后面。</summary>
    List<Installed> InstalledInOrder()
    {
        var slots = Store.SlotMap();
        return Store.List()
            .OrderBy(p => slots.TryGetValue(p.Manifest.Id, out var s) ? s : int.MaxValue)
            .ThenBy(p => Store.DisplayName(p.Manifest), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    void RenderInstalled()
    {
        var all = InstalledInOrder();
        var searched = Search(all).ToList();
        RenderCategories(searched.Select(p => Store.CategoryOf(p.Manifest)));
        var items = ByCategory(searched, p => Store.CategoryOf(p.Manifest)).ToList();
        if (items.Count == 0)
        {
            _list.Children.Add(Empty(all.Count == 0
                ? "还没有安装任何插件。\n到「商店」页一键安装，或点右下角「安装插件包…」选择 .thlp 文件。"
                : "没有匹配的插件。"));
            return;
        }
        var head = new DockPanel { Margin = new Thickness(4, 0, 0, 10), LastChildFill = false };
        var sortBtn = MakeButton("排序", false);
        sortBtn.Click += (_, _) => ShowSortDialog();
        DockPanel.SetDock(sortBtn, Dock.Right);
        head.Children.Add(sortBtn);
        int over = all.Count(p => p.Enabled) - Store.MaxSlots;
        if (over > 0)
        {
            var tip = new TextBlock
            {
                Text = $"功能区最多放 {Store.MaxSlots} 个插件，排在后面的 {over} 个没有按钮，可以在这里点「运行」。想换哪些上功能区，点「排序」把它们移到前面，或停用不常用的。",
                Foreground = Warn, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(tip, Dock.Left);
            head.Children.Add(tip);
        }
        _list.Children.Add(head);

        AddRows(items, p =>
        {
            var pid = p.Manifest.Id;
            var run = MakeButton("运行", true); run.IsEnabled = p.Enabled; run.Click += (_, _) => Run(p);
            var toggle = MakeButton(p.Enabled ? "停用" : "启用", false);
            toggle.Click += (_, _) => { Store.SetEnabled(p.Manifest.Id, !p.Enabled); Flash("已" + (p.Enabled ? "停用" : "启用") + "「" + p.Manifest.Name + "」。关闭插件中心后功能区按钮跟着更新。"); Render(); };
            var del = MakeButton("卸载", false);
            del.Click += (_, _) =>
            {
                if (MessageBox.Show($"确定卸载「{p.Manifest.Name}」？", "天河落", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                try { Store.Uninstall(p.Manifest.Id); Flash("已卸载「" + p.Manifest.Name + "」"); } catch (Exception ex) { Flash("卸载失败：" + ex.Message); }
                Render();
            };
            var upd = UpdateFor(p);
            var sig = Store.SignatureOf(p);
            var buttons = new List<Button>();
            if (upd != null)
            {
                var ub = MakeButton(GaveUp(upd) ? "再试一次" : "更新到 v" + upd.Version, !GaveUp(upd));
                ub.Click += async (_, _) => await UpdateOneAsync(upd, ub);
                buttons.Add(ub);
            }
            buttons.AddRange(new[] { run, toggle, del });
            if (sig.Level == SigLevel.Unsigned)
            {
                bool official = _catalog?.Any(c => c.Id == pid) == true || Store.Cached(pid) != null;
                if (!official)
                {
                    // 商店里没有的未签名插件 = 用户自己做/导入的脚本：给「申请上架」入口
                    var sub = MakeButton("申请上架", false);
                    sub.ToolTip = "把这个脚本连同署名、使用说明发给天河落作者审核，通过后上架到商店";
                    sub.Click += (_, _) => ShowSubmitDialog(p);
                    buttons.Add(sub);
                }
            }
            var verText = upd != null ? $"v{p.Manifest.Version} → v{upd.Version}" : "v" + p.Manifest.Version;
            return Row(Icons.ForPlugin(p, 64, dark: true), Store.DisplayName(p.Manifest), verText, p.Manifest.Description, Store.CategoryOf(p.Manifest), p.Enabled, Store.PitchOf(p.Manifest.Id), sig, Store.AuthorOf(p.Manifest), Extra(upd != null && GaveUp(upd) ? _notUpdated[pid].Why : null, StartupBox(p)), buttons.ToArray());
        });
    }

    /// <summary>卡片底下的附加行：没更新成的原因 + 随启动开关。</summary>
    static UIElement? Extra(string? why, UIElement? box)
    {
        if (why == null) return box;
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = "这次没更新成：" + why, Foreground = Warn, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 12, 0) });
        if (box != null) sp.Children.Add(box);
        return sp;
    }

    /// <summary>「随 Revit 启动」开关：只有插件自己声明支持时才出现，默认不勾。</summary>
    UIElement? StartupBox(Installed p)
    {
        if (!p.Manifest.Startup) return null;
        var id = p.Manifest.Id;
        var cfg = Store.LoadConfig();
        var box = new CheckBox
        {
            Content = "随 " + AppName + " 启动", IsChecked = cfg.Startup.Contains(id), IsEnabled = p.Enabled, Foreground = Fg, FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = $"勾上后，下次打开 {AppName} 会自动运行这个插件。出错时只会关掉它自己，不影响 {AppName} 启动。",
        };
        box.Click += (_, _) =>
        {
            bool on = box.IsChecked == true;
            Store.SetStartup(id, on);
            Flash(on ? $"「{p.Manifest.Name}」下次打开 {AppName} 时会自动运行。" : $"「{p.Manifest.Name}」不再随 {AppName} 启动。");
        };
        if (!cfg.StartupErrors.TryGetValue(id, out var why)) return box;
        var sp = new StackPanel();
        sp.Children.Add(box);
        sp.Children.Add(new TextBlock { Text = "上次随启动出错，已自动关掉：" + why, Foreground = Warn, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 12, 0) });
        return sp;
    }

    /// <summary>功能区排序设置：选中插件后置顶/上移/下移/置底（也可 Ctrl+↑/↓），保存后功能区立即按新顺序排列。</summary>
    void ShowSortDialog()
    {
        var order = InstalledInOrder().Where(p => p.Enabled).ToList();
        var disabled = InstalledInOrder().Where(p => !p.Enabled).ToList();
        if (order.Count == 0) { Flash("没有启用的插件可以排序。"); return; }

        var lb = new ListBox { Height = 400, FontSize = 14, Background = Card, Foreground = Fg, BorderBrush = Line, BorderThickness = new Thickness(1) };
        void Refill(int sel)
        {
            lb.Items.Clear();
            for (int i = 0; i < order.Count; i++)
            {
                var where = i < Store.MaxSlots ? (i + 1).ToString().PadLeft(2) + "." : "（无按钮）";
                lb.Items.Add(new ListBoxItem
                {
                    Content = where + "   " + Store.DisplayName(order[i].Manifest),
                    Foreground = i < Store.MaxSlots ? Fg : Mute,
                    Padding = new Thickness(6, 4, 6, 4),
                    BorderBrush = Line,
                    BorderThickness = new Thickness(0, 0, 0, i == Store.MaxSlots - 1 && order.Count > i + 1 ? 2 : 0),
                });
            }
            if (sel >= 0 && sel < order.Count) { lb.SelectedIndex = sel; lb.ScrollIntoView(lb.Items[sel]); lb.Focus(); }
        }
        void Move(int to)
        {
            int i = lb.SelectedIndex; if (i < 0) return;
            to = Math.Max(0, Math.Min(order.Count - 1, to)); if (to == i) return;
            var it = order[i]; order.RemoveAt(i); order.Insert(to, it); Refill(to);
        }
        lb.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.Up) { Move(lb.SelectedIndex - 1); e.Handled = true; }
            else if (e.Key == Key.Down) { Move(lb.SelectedIndex + 1); e.Handled = true; }
        };

        Button Side(string text, Action act) { var b = MakeButton(text, false); b.Margin = new Thickness(0, 0, 0, 8); b.HorizontalAlignment = HorizontalAlignment.Stretch; b.Click += (_, _) => act(); return b; }
        var side = new StackPanel { Width = 110, Margin = new Thickness(12, 0, 0, 0) };
        side.Children.Add(Side("置顶", () => Move(0)));
        side.Children.Add(Side("上移", () => Move(lb.SelectedIndex - 1)));
        side.Children.Add(Side("下移", () => Move(lb.SelectedIndex + 1)));
        side.Children.Add(Side("置底", () => Move(order.Count - 1)));
        side.Children.Add(Side("按名称排", () =>
        {
            order = order.OrderBy(p => Store.DisplayName(p.Manifest), StringComparer.CurrentCulture).ToList();
            Refill(0);
        }));

        var body = new DockPanel();
        DockPanel.SetDock(side, Dock.Right);
        body.Children.Add(side); body.Children.Add(lb);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "排序", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Fg, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(body);
        var save = MakeButton("保存", true);
        var cancelBtn = MakeButton("取消", false); cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        btnRow.Children.Add(cancelBtn); btnRow.Children.Add(save);
        panel.Children.Add(btnRow);

        var dlg = new Window { Title = "排序", Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, Background = Bg, Content = panel, ResizeMode = ResizeMode.NoResize };
        cancelBtn.Click += (_, _) => dlg.Close();
        save.Click += (_, _) =>
        {
            try
            {
                Store.SetSlotOrder(order.Select(p => p.Manifest.Id).Concat(disabled.Select(p => p.Manifest.Id)));
                try { App.SyncRibbon(); } catch { }
                Flash("排序已保存，下次打开 " + AppName + " 生效。");
                dlg.Close(); Render();
            }
            catch (Exception ex) { Flash("保存排序失败：" + Store.Describe(ex)); }
        };
        Refill(0);
        dlg.ShowDialog();
    }

    static TextBlock FieldLabel(string t) => new() { Text = t, Foreground = Mute, FontSize = 12, Margin = new Thickness(0, 0, 0, 3) };

    /// <summary>反馈弹窗：填邮箱 + 意见 → 发到服务端（再转发到作者邮箱）。</summary>
    void ShowFeedbackDialog()
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "反馈给作者", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Fg, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(new TextBlock { Text = "问题、建议都欢迎。填了邮箱才能收到回复。", Foreground = Mute, FontSize = 12, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(FieldLabel("你的邮箱（选填，用于回复）"));
        var email = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(email);
        panel.Children.Add(FieldLabel("反馈内容"));
        var msg = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(msg);
        var status = new TextBlock { Foreground = Mute, FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        var send = MakeButton("提交", true);
        var cancelBtn = MakeButton("取消", false); cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        btnRow.Children.Add(cancelBtn); btnRow.Children.Add(send);
        panel.Children.Add(btnRow);
        panel.Children.Add(status);
        var dlg = new Window { Title = "反馈", Width = 460, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, Background = Bg, Content = panel, ResizeMode = ResizeMode.NoResize };
        cancelBtn.Click += (_, _) => dlg.Close();
        send.Click += async (_, _) =>
        {
            var em = email.Text.Trim(); var m = msg.Text.Trim();
            if (m.Length == 0) { status.Foreground = Warn; status.Text = "请先写点反馈内容。"; return; }
            send.IsEnabled = false; cancelBtn.IsEnabled = false; status.Foreground = Mute; status.Text = "正在发送…";
            try
            {
                var meta = new Dictionary<string, string>
                {
                    ["product"] = "revit-host",
                    ["version"] = HostUpdater.Current.ToString(),
                };
                await Store.SendFeedbackAsync(em, m, meta);
                status.Foreground = Ok; status.Text = "已发送，谢谢！作者会尽快回复你的邮箱。";
                await Task.Delay(1300); dlg.Close();
                Flash("反馈已发送成功，谢谢！" + (em.Length > 0 ? "作者会回复到 " + em + "。" : ""));
            }
            catch (Exception ex)
            {
                status.Foreground = Warn;
                status.Text = Trouble("没发出去", ex) + "\n也可直接邮件 jj100kmyeyes@gmail.com";
                send.IsEnabled = true; cancelBtn.IsEnabled = true;
            }
        };
        dlg.ShowDialog();
    }

    /// <summary>申请上架弹窗：填署名 + 使用说明 + 邮箱，把这个（未签名）脚本打包发给作者审核。</summary>
    void ShowSubmitDialog(Installed p)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "申请上架：" + Store.DisplayName(p.Manifest), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Fg, Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(new TextBlock { Text = "提交后，脚本文件连同署名和使用说明会发到天河落作者邮箱；作者审核通过后上架到商店，并回复你。", Foreground = Mute, FontSize = 12, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(FieldLabel("署名（上架后显示为插件作者）"));
        var author = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 10), Text = Store.AuthorOf(p.Manifest) };
        panel.Children.Add(author);
        panel.Children.Add(FieldLabel("使用说明（怎么用、注意事项）"));
        var notes = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Text = p.Manifest.Description ?? "" };
        panel.Children.Add(notes);
        panel.Children.Add(FieldLabel("你的邮箱（选填，方便作者回复）"));
        var email = new TextBox { FontSize = 14, Padding = new Thickness(8, 6, 8, 6) };
        panel.Children.Add(email);
        var status = new TextBlock { Foreground = Mute, FontSize = 12, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };
        var send = MakeButton("提交申请", true);
        var cancelBtn = MakeButton("取消", false); cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        btnRow.Children.Add(cancelBtn); btnRow.Children.Add(send);
        panel.Children.Add(btnRow); panel.Children.Add(status);
        var dlg = new Window { Title = "申请上架", Width = 480, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, Background = Bg, Content = panel, ResizeMode = ResizeMode.NoResize };
        cancelBtn.Click += (_, _) => dlg.Close();
        send.Click += async (_, _) =>
        {
            var au = author.Text.Trim(); var nt = notes.Text.Trim(); var em = email.Text.Trim();
            if (au.Length == 0) { status.Foreground = Warn; status.Text = "请先填署名。"; return; }
            if (nt.Length == 0) { status.Foreground = Warn; status.Text = "请先填使用说明。"; return; }
            send.IsEnabled = false; cancelBtn.IsEnabled = false; status.Foreground = Mute; status.Text = "正在打包并发送…";
            try
            {
                await Store.SubmitPluginAsync(p, au, nt, em);
                status.Foreground = Ok; status.Text = "已提交，谢谢！作者审核通过后会上架，并回复你的邮箱。";
                await Task.Delay(1500); dlg.Close();
                Flash("「" + Store.DisplayName(p.Manifest) + "」上架申请已提交成功，审核结果会回复你。");
            }
            catch (Exception ex)
            {
                status.Foreground = Warn;
                status.Text = Trouble("没交上去", ex) + "\n也可把插件文件直接发到 jj100kmyeyes@gmail.com";
                send.IsEnabled = true; cancelBtn.IsEnabled = true;
            }
        };
        dlg.ShowDialog();
    }

    void RenderStore()
    {
        if (_catalog is null or { Count: 0 } && _waiting) { _cats.Visibility = Visibility.Collapsed; _list.Children.Add(Empty("商店还没连上，连上后会自动显示。\n已装的插件不受影响，在「已安装」里照常用。")); return; }
        if (_catalog == null) { _cats.Visibility = Visibility.Collapsed; _list.Children.Add(Empty("正在连接商店…")); return; }
        var installed = Store.List().ToDictionary(i => i.Manifest.Id, i => i.Manifest.Version);
        var q = _search.Text.Trim();
        var searched = FuzzySearch.Rank(_catalog, c => c.SearchDoc, q);   // 有搜索词时按相关程度排
        RenderCategories(searched.Select(c => c.Category));
        var items = ByCategory(searched, c => c.Category).ToList();
        if (items.Count == 0)
        {
            _list.Children.Add(Empty(q.Length > 0 || _category.Length > 0 ? "没有匹配的插件。\n可以试试拼音（daochu）、首字母（dc），或换个说法（删除重复构件）。" : "商店里暂时没有可安装的插件。"));
            return;
        }
        AddRows(items, c =>
        {
            string label; bool can = true; bool primary = true;
            if (c.HostApi > Store.HostApiVersion) { label = "需先更新宿主"; can = false; primary = false; }
            else if (!installed.TryGetValue(c.Id, out var local)) label = "安装";
            else if (Store.IsNewer(c.Version, local)) label = "更新到 v" + c.Version;
            else { label = "已是最新"; can = false; primary = false; }
            var btn = MakeButton(label, primary); btn.IsEnabled = can;
            btn.Click += async (_, _) =>
            {
                btn.IsEnabled = false; Flash("正在下载「" + c.Name + "」…");
                try { var m = await InstallFreshAsync(c); Flash($"已安装「{m.Name}」v{m.Version}，现在就能用，无需重启。"); }
                catch (Exception ex) { Flash(Trouble("没装成", ex)); }
                Render();
            };
            return Row(Icons.Generate(new Manifest { Id = c.Id, Name = c.Name, Category = c.Category, Glyph = c.Glyph }, 64, dark: true), c.Name, "v" + c.Version + (_counts.TryGetValue(c.Id, out var dl) && dl > 0 ? $"  ·  ⬇ {dl}" : ""), c.Summary, c.Category, true, c.Pitch is { Valid: true } ? c.Pitch : null, null, c.Author, null, btn);
        });
    }

    /// <summary>读商店清单和下载数。平时只读本机存的，超过半天才问一次网站；force=true 时一定去问。结果在界面线程上写回。</summary>
    async Task RefreshCatalogAsync(bool force)
    {
        var r = await Task.Run(async () =>
        {
            bool ask = force || Store.CheckDue;
            var cat = ask ? await Store.FetchCatalogAsync() : await Store.CatalogAsync();
            if (ask) _ = Task.Run(RuntimePack.EnsureAsync);   // 清单指定了新的在线兼容层就后台下载，不耽误显示商店
            return (Catalog: cat, Counts: await Store.FetchDownloadCountsAsync(ask));
        });
        _catalog = r.Catalog; if (r.Counts.Count > 0) _counts = r.Counts;
    }

    /// <summary>从商店安装。列表可能是旧的（本地缓存或网站缓存），由 InstallLatestAsync 重新读清单再装。</summary>
    static Task<Manifest> InstallFreshAsync(CatalogItem c) => Task.Run(() => Store.InstallLatestAsync(c));

    /// <summary>界面上用人话说，原始错误写进日志。</summary>
    static string Trouble(string what, Exception ex) { App.Log($"插件中心：{what}：{Store.Describe(ex)}"); return what + "。" + Store.Explain(ex); }

    /// <summary>商店没连上时，窗口开着就悄悄再试（30 秒、1 分钟、2 分钟……最长 10 分钟一次），连上了自动换成最新清单。</summary>
    bool _waiting;
    async Task RetryLaterAsync()
    {
        if (_waiting) return;
        _waiting = true;
        try
        {
            for (int wait = 30; ; wait = Math.Min(wait * 2, 600))
            {
                await Task.Delay(wait * 1000);
                if (!IsLoaded) return;
                if (_busy) continue;
                try { await RefreshCatalogAsync(true); } catch { continue; }
                Flash("商店已连上。"); App.SyncRibbon(); UpdateBanner(); Render();
                _ = Task.Run(() => Preset.KeepInstallingAsync(App.Log));
                return;
            }
        }
        catch { }
        finally { _waiting = false; }
    }

    /// <summary>切到「商店」页：只用手上的清单，不联网。一份都没有时才去读。</summary>
    async Task LoadCatalogAsync()
    {
        if (_catalog is { Count: > 0 }) { Render(); return; }
        Flash("正在读取商店…");
        try { await RefreshCatalogAsync(false); Flash("商店共 " + _catalog!.Count + " 个可安装插件。"); App.SyncRibbon(); }
        catch (Exception ex) { _catalog ??= new(); _ = RetryLaterAsync(); Flash(Trouble("商店清单还没读到", ex)); }
        if (_storeTab) Render();
    }


    // ---------- 更新 ----------
    // 这次打开 Revit 后没更新成的：插件编号 → (版本, 原因)。写在那个插件的卡片上，不算进「可更新」反复提示；出了更新的版本或手动重查后再试
    static readonly Dictionary<string, (string Version, string Why)> _notUpdated = new();
    static bool GaveUp(CatalogItem c) => _notUpdated.TryGetValue(c.Id, out var f) && f.Version == c.Version;

    List<CatalogItem> PluginUpdates()
    {
        return _catalog == null ? new() : Store.Outdated(_catalog).Where(c => !GaveUp(c)).ToList();
    }

    CatalogItem? UpdateFor(Installed p)
        => _catalog?.FirstOrDefault(c => c.Id == p.Manifest.Id && c.HostApi <= Store.HostApiVersion && Store.IsNewer(c.Version, p.Manifest.Version));

    static DateTime _askAgain;   // 刚查过时提示「再点一次」，在这个时间之前再点就真的重查

    static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalMinutes < 1 ? "刚刚" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} 分钟前" : d.TotalHours < 24 ? $"{(int)d.TotalHours} 小时前" : $"{(int)d.TotalDays} 天前";
    }

    /// <summary>宿主有新版本、还没下载好、这次也没失败过。</summary>
    bool HostUpdate() => _hostRelease != null && HostUpdater.IsNewer(_hostRelease.Version) && HostUpdater.Pending()?.Version != _hostRelease.Version
        && !(_notUpdated.TryGetValue(HostKey, out var f) && f.Version == _hostRelease.Version);
    const string HostKey = "*host";   // 插件编号里不会有星号

    int UpdateCount() => PluginUpdates().Count + (HostUpdate() ? 1 : 0);

    /// <summary>唯一的更新按钮：有更新是蓝色「更新 (n)」，没有是「已是最新」（点它就是检查更新），有没更新成的是「重新检查」。</summary>
    void ShowUpdateButton()
    {
        int n = UpdateCount();
        bool never = _catalog == null || Store.LastCheck == null;
        _updateBtn.Content = n > 0 ? $"更新 ({n})" : _notUpdated.Count > 0 ? "重新检查" : never ? "检查更新" : "已是最新";
        _updateBtn.Background = n > 0 ? Blue : Brushes.Transparent; _updateBtn.BorderBrush = n > 0 ? Blue : Line; _updateBtn.Foreground = n > 0 ? Brushes.White : Fg;
        _updateBtn.ToolTip = n > 0 ? "宿主和插件一起更新" : "点一下检查更新" + (Store.LastCheck is { } t ? $"（{Ago(t)}查过）" : "");
    }

    string UpdateSummary()
    {
        int n = PluginUpdates().Count; bool host = HostUpdate();
        if (n == 0 && !host) return _notUpdated.Count > 0 ? "有没更新成的，原因写在上面。" : HostUpdater.Pending() != null ? $"插件都是最新，宿主重启 {AppName} 后换上。" : $"已是最新：宿主 v{HostUpdater.Current}，插件也都是最新。";
        return host && n > 0 ? $"宿主和 {n} 个插件可更新，点右边「更新」一次完成。" : host ? "宿主有新版本，点右边「更新」。" : $"{n} 个插件可更新。";
    }

    /// <summary>检查宿主和插件的新版本。silent=打开窗口时的自动检查：离上次不到半天就只看本机存的，不联网。
    /// 手动点：十分钟内查过的先告诉用户结果，再点一次才真的重查。</summary>
    async Task CheckAllAsync(bool silent)
    {
        if (_busy) return;
        if (!silent && Store.LastCheck is { } last && DateTime.UtcNow - last < TimeSpan.FromMinutes(10) && last <= DateTime.UtcNow && DateTime.UtcNow > _askAgain)
        {
            _askAgain = DateTime.UtcNow.AddSeconds(30);
            Flash($"{Ago(last)}查过了。{UpdateSummary()}要马上重查，再点一次。");
            return;
        }
        _askAgain = default;
        if (!silent) _notUpdated.Clear();   // 用户要求重查：上次没成的也重新算
        _busy = true; _updateBtn.IsEnabled = false;
        try
        {
            bool online = !silent || Store.CheckDue;
            if (online) Flash("正在检查更新…");
            async Task<Exception?> Cat()
            {
                try { await RefreshCatalogAsync(!silent); return null; }
                catch (Exception ex) { return ex; }
            }
            async Task<string?> Host()
            {
                try { _hostRelease = await Task.Run(() => HostUpdater.CheckAsync(!silent)); return null; }
                catch (Exception ex) { return Store.Describe(ex); }
            }
            var tCat = Cat(); var tHost = Host();
            var catErr = await tCat; var hostErr = await tHost;
            if (catErr == null && online) App.SyncRibbon();   // 商店里改了名字/一句话，功能区按钮跟着变（回到界面线程后才做）
            if (catErr != null) { _catalog ??= new(); _ = RetryLaterAsync(); }
            UpdateBanner(); Render();
            if (catErr != null) Flash(Trouble(_catalog is { Count: > 0 } ? "没查到更新，商店先显示上次的清单" : "商店清单还没读到", catErr));
            else
            {
                if (hostErr != null) App.Log("检查宿主更新：" + hostErr);
                Flash(UpdateSummary() + (Store.LastCheck is { } t ? $"　上次检查：{Ago(t)}" : "") + (hostErr != null ? "　宿主这次没查到，不影响使用。" : ""));
            }
        }
        finally { _busy = false; _updateBtn.IsEnabled = true; }
    }

    /// <summary>顶上那条说明：宿主等重启、宿主没更新成的原因、有新版本的说明、网站通知。只说明，不放按钮。</summary>
    void UpdateBanner()
    {
        string text = "";
        var pending = HostUpdater.Pending();
        if (pending != null)
            text = HostUpdater.IsStuck(pending)
                ? $"宿主更新 v{pending.Version} 上次没有装上（可能被安全软件拦截，或还有别的 {AppName} 开着）。请关闭所有 {AppName} 窗口再等一分钟；还不行就从 tianheluo.com 下载安装程序覆盖安装，插件和设置会保留。"
                : $"插件已经能用新版；宿主要重启 {AppName} 才换上（v{HostUpdater.Current} → v{pending.Version}）。";
        else if (_notUpdated.TryGetValue(HostKey, out var f)) text = $"宿主 v{f.Version} 没更新成：{f.Why}现在的版本照常用。";
        else if (HostUpdate()) text = $"宿主有新版本 v{_hostRelease!.Version}（当前 v{HostUpdater.Current}）。" + (string.IsNullOrWhiteSpace(_hostRelease.Notes) ? "" : "　" + _hostRelease.Notes);
        else text = Store.Settings.Notice?.Trim() ?? "";
        _bannerText.Text = text.Length > 300 ? text.Substring(0, 300) + "…" : text;
        _banner.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>刚更新的插件里，要重启才能用上新版的（名字）。</summary>
    static List<string> RestartNames(IEnumerable<string> ids)
    {
        var set = new HashSet<string>(ids);
        return Store.List().Where(p => set.Contains(p.Manifest.Id) && Store.NeedsRestart(p)).Select(p => Store.DisplayName(p.Manifest)).ToList();
    }

    async Task UpdateOneAsync(CatalogItem c, Button btn)
    {
        btn.IsEnabled = false; Flash("正在更新「" + c.Name + "」…");
        try { var m = await InstallFreshAsync(c); _notUpdated.Remove(c.Id); Flash($"已更新「{m.Name}」到 v{m.Version}，" + (RestartNames(new[] { c.Id }).Count > 0 ? $"它刚才用过，重启 {AppName} 后是新版。" : "再点它就是新版，不用重启。")); }
        catch (Exception ex) { if (!Store.IsOffline(ex)) _notUpdated[c.Id] = (c.Version, Store.Explain(ex)); Flash(Trouble("没更新成，原来的版本还在", ex)); }
        Render();
    }

    /// <summary>蓝底实心点＝开着；灰字空心点＝没开。点一下切换。</summary>
    void ShowAiState()
    {
        var server = Mcp.McpHost.Server;
        bool on = server?.IsRunning == true;
        _aiBtn.Content = server == null ? "AI 端口不可用" : on ? "● AI 端口已开启" : "○ AI 端口未开启";
        _aiBtn.IsEnabled = server != null;
        _aiBtn.Background = on ? Blue : Brushes.Transparent;
        _aiBtn.Foreground = on ? Brushes.White : Mute;
        _aiBtn.BorderBrush = on ? Blue : Line;
        _aiBtn.ToolTip = server == null ? "启动时出错，详见 startup.log" : on ? $"本地端口 127.0.0.1:{server.Port}，点一下关闭" : "点一下开启，让 Claude、Cursor 等 AI 连进来";
    }

    void ToggleAiPort()
    {
        try
        {
            var server = Mcp.McpHost.Server;
            if (server == null) return;
            if (server.IsRunning) server.Stop();
            else server.Start();
            Flash(server.IsRunning ? "AI 端口已开启。关掉插件中心后 AI 就能操作模型。" : "AI 端口已关闭。");
        }
        catch (Exception ex) { Flash("AI 端口开关失败：" + ex.Message); }
        ShowAiState();
    }

    async Task ChooseObjectsAsync()
    {
        if (_busy) return;
        _busy = true; _objectsBtn.IsEnabled = false;
        try
        {
            bool ok = ObjectsWindow.Ask(this);
            App.SyncRibbon(); Render();      // 面板开关、导入、恢复默认立刻反映出来
            if (!ok) return;
            int todo = Preset.Pending().Count;
            if (todo == 0) { Flash("设置已保存。"); return; }
            Flash($"正在装 {todo} 个插件…");
            int failed = await Task.Run(() => Preset.InstallMissingAsync(App.Log));
            if (failed > 0) _ = Task.Run(() => Preset.KeepInstallingAsync(App.Log));
            Render();
            Flash(failed == 0 ? $"装好了 {todo} 个，重启 Revit 后排进各自的面板。" : $"还有 {failed} 个没下完，后台会接着下。" + (Preset.LastError is { } le ? Store.Explain(le) : ""));
        }
        catch (Exception ex) { Flash(Trouble("没装成", ex)); }
        finally { _busy = false; _objectsBtn.IsEnabled = true; }
    }

    /// <summary>一个按钮更新全部：插件当场换好，宿主下载好、关掉 Revit 时自动换上。两边各做各的，一边没成不影响另一边。</summary>
    async Task UpdateEverythingAsync()
    {
        if (_busy) return;
        _busy = true; _updateBtn.IsEnabled = false;
        var todo = PluginUpdates(); var rel = HostUpdate() ? _hostRelease : null;
        int ok = 0, done = 0; var failed = new List<string>(); bool offline = false, hostOk = false;
        try
        {
            async Task HostPart()
            {
                if (rel == null) return;
                try { await Task.Run(() => HostUpdater.DownloadAndStageAsync(rel)); hostOk = true; _notUpdated.Remove(HostKey); }
                catch (Exception ex)
                {
                    App.Log($"插件中心：宿主更新到 {rel.Version} 没下成：{Store.Describe(ex)}");
                    if (Store.IsOffline(ex)) offline = true; else _notUpdated[HostKey] = (rel.Version, Store.Explain(ex));
                }
            }
            var host = HostPart();
            foreach (var c in todo)
            {
                _updateBtn.Content = $"更新中 {++done}/{todo.Count}";
                Flash($"正在更新：{c.Name}" + (rel != null && !host.IsCompleted ? "（宿主同时在下载）" : "") + "…");
                try { await InstallFreshAsync(c); _notUpdated.Remove(c.Id); ok++; }
                catch (Exception ex)
                {
                    App.Log($"插件中心：更新 {c.Id} 到 {c.Version} 没成：{Store.Describe(ex)}");
                    if (Store.IsOffline(ex)) { offline = true; break; }
                    _notUpdated[c.Id] = (c.Version, Store.Explain(ex)); failed.Add(c.Name);
                }
            }
            if (!host.IsCompleted) { _updateBtn.Content = "更新中…"; Flash("插件更新好了，正在下载宿主…"); }
            await host;
        }
        finally { _busy = false; _updateBtn.IsEnabled = true; }
        App.Log($"插件中心：更新了 {ok} 个插件，没成 {failed.Count} 个，宿主{(rel == null ? "不用更新" : hostOk ? "已下载" : "没下成")}，还剩 {UpdateCount()} 个可更新");
        UpdateBanner(); Render();
        var late = hostOk ? new() : RestartNames(todo.Select(c => c.Id).Where(id => !_notUpdated.ContainsKey(id)));
        var said = (ok > 0 ? $"{ok} 个插件已更新" + (hostOk ? "。" : late.Count == 0 ? "，再点就是新版，不用重启。" : $"，再点就是新版。只有「{string.Join("、", late)}」刚才用过，要重启 {AppName}。") : "") + (failed.Count > 0 ? $"没更新成：{string.Join("、", failed)}，原因写在各自的卡片上，原来的版本还能用。" : "");
        Flash(offline ? said + "断网了，剩下的联网后再点一次更新。" : hostOk ? said + $"宿主要重启 {AppName} 才换上。" : rel != null ? said + "宿主没更新成，原因写在上面。" : said);
    }

    // ---------- 操作 ----------
    void Run(Installed p) { RunTarget = p; Close(); }

    void InstallFromFile()
    {
        var dlg = new OpenFileDialog { Filter = "天河落插件包 (*.thlp)|*.thlp|所有文件|*.*", Title = "选择插件包" };
        if (dlg.ShowDialog(this) != true) return;
        // 自己做的插件（WorkBuddy / AI 生成、没有天河落签名）直接安装，不再弹「未经审核」确认框，免得打断创作；
        // 被改过的包（签名对不上）仍由 InstallPackage 拒绝，商店安装仍只收天河落签名的包。
        SigLevel level;
        try { level = Store.InspectPackage(dlg.FileName).Level; }
        catch (Exception ex) { Flash("无法读取插件包：" + ex.Message); return; }
        try
        {
            var m = Store.InstallPackage(dlg.FileName);
            Flash(level == SigLevel.Unsigned
                ? $"已安装「{m.Name}」v{m.Version}，现在就能用，无需重启。试用满意可以点卡片上的「申请上架」。"
                : $"已安装「{m.Name}」v{m.Version}，现在就能用，无需重启。");
        }
        catch (Exception ex) { Flash("安装失败：" + ex.Message); }
        _storeTab = false; Render();
    }

    void Flash(string text) => _status.Text = text;

    // ---------- 彩蛋：连点 Logo 5 次进入「像素空战」（同时是跨版本 API 自检） ----------
    const int EggClicks = 5;
    int _eggCount;
    DateTime _eggLast;
    void AttachEgg(FrameworkElement logo)
    {
        logo.Cursor = Cursors.Hand;
        var text = new TextBlock { Foreground = B("#0B0B0E"), FontSize = 13, FontWeight = FontWeights.Bold };
        var bubble = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = logo, Placement = System.Windows.Controls.Primitives.PlacementMode.Right, HorizontalOffset = 8,
            AllowsTransparency = true, StaysOpen = true, IsHitTestVisible = false,
            Child = new Border { Background = Warn, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5, 10, 5), Child = text },
        };
        var hide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        hide.Tick += (_, _) => { hide.Stop(); bubble.IsOpen = false; _eggCount = 0; };
        logo.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var now = DateTime.Now;
            if ((now - _eggLast).TotalSeconds > 1.5) _eggCount = 0;   // 停顿太久重新数
            _eggLast = now;
            _eggCount++;
            hide.Stop();
            if (_eggCount >= EggClicks)
            {
                text.Text = "✈ 起飞！";
                bubble.IsOpen = true;
                EggRequested = true;
                Dispatcher.BeginInvoke(new Action(Close), System.Windows.Threading.DispatcherPriority.Background);
                return;
            }
            text.Text = $"再点 {EggClicks - _eggCount} 次进入彩蛋";
            bubble.IsOpen = true;
            hide.Start();
        };
        Closed += (_, _) => bubble.IsOpen = false;
    }

    // ---------- 控件工厂 ----------
    void StyleTab(Button b, string text)
    {
        b.Content = text; b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0);
        b.Padding = new Thickness(12, 6, 12, 6); b.FontSize = 14; b.Cursor = Cursors.Hand; b.Margin = new Thickness(0, 0, 4, 0);
        b.Template = FlatTemplate();
    }

    static Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Content = text, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(6, 0, 0, 0), FontSize = 13, Cursor = Cursors.Hand,
            Foreground = primary ? Brushes.White : Fg, Background = primary ? Blue : B("#1C1C24"),
            BorderBrush = primary ? Blue : Line, BorderThickness = new Thickness(1),
        };
        b.Template = FlatTemplate(8);
        return b;
    }

    static ControlTemplate FlatTemplate(double radius = 6)
    {
        var f = new FrameworkElementFactory(typeof(Border));
        f.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        f.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        f.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        f.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        f.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        f.AppendChild(cp);
        var t = new ControlTemplate(typeof(Button)) { VisualTree = f };
        var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
        t.Triggers.Add(dis);
        return t;
    }

    static UIElement Empty(string text) => new TextBlock
    {
        Text = text, Foreground = Mute, FontSize = 14, TextAlignment = TextAlignment.Center,
        Margin = new Thickness(0, 60, 0, 0), TextWrapping = TextWrapping.Wrap,
    };

    // 一句话看懂的配色：与网站一致（动作=蓝底、对象=金、安全承诺：只读绿 / 先预览青 / 会改模型琥珀）
    static readonly Brush VerbBg = B("#1D3A5C"), VerbLine = B("#3B9BFF"), ObjFg = B("#F2F4F7"), ResFg = B("#CBD5E1"),
                          HowFg = B("#CBD5E1"), HowLine = B("#4A4A55");

    static Brush SafeBrush(string safe) => safe switch
    {
        "只读" => B("#8E96A3"),
        "先预览" => B("#3B9BFF"),
        _ => B("#D9650A"),
    };

    static Border Chip(string text, Brush fg, Brush line, Brush? bg = null, double size = 11, bool bold = false) => new()
    {
        Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(7, 1, 7, 1), CornerRadius = new CornerRadius(6),
        BorderBrush = line, BorderThickness = new Thickness(1), Background = bg ?? Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = size, Foreground = fg, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal },
    };

    /// <summary>【动作】对象 → 结果　[怎么用] [只读/可撤销…]</summary>
    static UIElement PitchLine(Pitch p)
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 6, 12, 0) };
        wrap.Children.Add(Chip(p.Verb, Brushes.White, VerbLine, VerbBg, 13, true));
        wrap.Children.Add(new TextBlock { Text = p.Obj, FontSize = 13.5, FontWeight = FontWeights.Bold, Foreground = ObjFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        wrap.Children.Add(new TextBlock { Text = "→ " + p.Result, FontSize = 13.5, Foreground = ResFg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), TextWrapping = TextWrapping.Wrap });
        if (p.How.Length > 0) wrap.Children.Add(Chip(p.How, HowFg, HowLine));
        if (p.Safe.Length > 0) { var s = SafeBrush(p.Safe); wrap.Children.Add(Chip(p.Safe, s, s)); }
        return wrap;
    }

    static UIElement Row(ImageSource icon, string name, string ver, string desc, string cat, bool enabled, Pitch? pitch, params Button[] buttons)
        => Row(icon, name, ver, desc, cat, enabled, pitch, null, "", null, buttons);

    /// <summary>签名标记：已认证（绿）/ 未审核（灰）/ 被改过（红）</summary>
    static Border TrustChip(SigResult s) => s.Level switch
    {
        SigLevel.Verified => WithTip(Chip("✓ 天河落认证", Ok, Ok), "这个插件由天河落签名，文件与发布时一致。"),
        SigLevel.Bad => WithTip(Chip("⚠ 文件被改过", Warn, Warn), s.Detail + "。如果不是你自己改的，建议卸载后从商店重新安装。"),
        _ => WithTip(Chip("未审核", Mute, Line), "没有天河落签名：自己开发、或从别处获得的插件。"),
    };

    static Border WithTip(Border b, string tip) { b.ToolTip = tip; b.Margin = new Thickness(8, 1, 0, 0); return b; }

    static UIElement Row(ImageSource icon, string name, string ver, string desc, string cat, bool enabled, Pitch? pitch, SigResult? sig, string author, UIElement? extra, params Button[] buttons)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Opacity = enabled ? 1 : 0.5 };
        var head = new WrapPanel();   // 右边按钮多、宽度不够时，作者和分类换到下一行，不被切掉
        head.Children.Add(new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Fg });
        head.Children.Add(new TextBlock { Text = ver, FontSize = 12, Foreground = Mute, Margin = new Thickness(8, 4, 0, 0) });
        if (!string.IsNullOrWhiteSpace(author))
            head.Children.Add(new TextBlock { Text = "· 作者 " + author, FontSize = 12, Foreground = Mute, Margin = new Thickness(6, 4, 0, 0) });
        if (!string.IsNullOrWhiteSpace(cat))
            head.Children.Add(new Border { Margin = new Thickness(8, 1, 0, 0), Padding = new Thickness(8, 1, 8, 1), CornerRadius = new CornerRadius(10), BorderBrush = Line, BorderThickness = new Thickness(1), Child = new TextBlock { Text = cat, FontSize = 11, Foreground = Mute } });
        if (sig != null && sig.Level == SigLevel.Bad) head.Children.Add(TrustChip(sig));   // 只在文件被改过时提醒
        if (!enabled) head.Children.Add(new TextBlock { Text = "已停用", FontSize = 11, Foreground = Warn, Margin = new Thickness(8, 3, 0, 0) });
        left.Children.Add(head);
        if (pitch != null) left.Children.Add(PitchLine(pitch));
        // 有一句话时，长说明收成两行（完整内容在鼠标提示里）
        var d = new TextBlock { Text = desc, Foreground = Mute, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 12, 0) };
        if (pitch != null) { d.MaxHeight = 40; d.TextTrimming = TextTrimming.CharacterEllipsis; d.ToolTip = desc; }
        left.Children.Add(d);
        if (extra != null) left.Children.Add(extra);
        var img = new System.Windows.Controls.Image { Source = icon, Width = 32, Height = 32, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = enabled ? 1 : 0.45 };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        Grid.SetColumn(img, 0); grid.Children.Add(img);
        Grid.SetColumn(left, 1); grid.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons) right.Children.Add(b);
        Grid.SetColumn(right, 2); grid.Children.Add(right);

        return new Border { Background = Card, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(0, 0, 0, 8), Child = grid };
    }
}
