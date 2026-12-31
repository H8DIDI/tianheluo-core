using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace THL.Host;

/// <summary>插件中心的「设置」：构件、功能区面板、快捷键、备份。从插件中心打开，只用深色底、蓝、灰白三种颜色。</summary>
public static class ObjectsWindow
{
    static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    /// <summary>返回用户是否点了「好了」。</summary>
    public static bool Ask(Window owner)
    {
        var current = Store.LoadConfig().Objects;
        var picked = current ?? Preset.Guess();   // 没设过：按已经装着的插件先勾上
        Brush bg = B("#0B0B0E"), card = B("#14141A"), line = B("#26262F"), fg = B("#F2F4F7"), mute = B("#8E96A3"), blue = B("#3B9BFF");

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "按构件加装插件", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = fg });
        panel.Children.Add(new TextBlock { Text = "通用插件装好就有，这里不用选。你平时做哪类构件就勾哪类，会再加装处理它的插件；鼠标停在上面能看到是哪几个。取消勾选不会卸载。"
            + (current == null && picked.Count > 0 ? "\n现在勾上的几类，是因为这台电脑上已经装了它们的插件；新装的电脑一类都不勾。" : ""), FontSize = 12, Foreground = mute, Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap });

        var installed = new HashSet<string>(Store.List().Select(p => p.Manifest.Id));
        var chips = new WrapPanel();
        var boxes = new List<(string Name, ToggleButton Box)>();
        foreach (var (name, hint) in Obj.All)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = hint, FontSize = 11, Opacity = 0.75 });
            var mine = Preset.Items.Where(i => i.Objects.Contains(name)).ToList();
            text.Children.Add(new TextBlock { Text = $"已装 {mine.Count(i => installed.Contains(i.Id))} / {mine.Count} 个", FontSize = 11, Opacity = 0.75 });
            var box = new ToggleButton { ToolTip = string.Join("\n", mine.Select(i => (installed.Contains(i.Id) ? "✓ " : "　 ") + i.Name)), Content = text, IsChecked = picked.Contains(name), Width = 150, Height = 74, Margin = new Thickness(0, 0, 8, 8), Template = Template(), Cursor = System.Windows.Input.Cursors.Hand };
            void Paint() { bool on = box.IsChecked == true; box.Background = on ? blue : card; box.BorderBrush = on ? blue : line; box.Foreground = on ? Brushes.White : fg; }
            box.Checked += (_, _) => Paint(); box.Unchecked += (_, _) => Paint(); Paint();
            boxes.Add((name, box)); chips.Children.Add(box);
        }
        panel.Children.Add(chips);

        TextBlock Head(string text, string hint)
        {
            var t = new TextBlock { Foreground = mute, FontSize = 12, Margin = new Thickness(0, 12, 0, 8), TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(text) { Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold });
            t.Inlines.Add("   " + hint);
            return t;
        }
        var cfg = Store.LoadConfig();
        panel.Children.Add(Head("功能区面板", "不用的面板点一下关掉，马上生效。"));
        var tabs = new WrapPanel();
        var panelBoxes = new List<(string Name, ToggleButton Box)>();
        foreach (var title in Layout.Panels)
        {
            var box = new ToggleButton { Content = title, IsChecked = !cfg.HiddenPanels.Contains(title), Width = 92, Height = 30, Margin = new Thickness(0, 0, 8, 8), Template = Template(), Cursor = System.Windows.Input.Cursors.Hand };
            void Paint() { bool on = box.IsChecked == true; box.Background = on ? blue : card; box.BorderBrush = on ? blue : line; box.Foreground = on ? Brushes.White : mute; }
            box.Checked += (_, _) => Paint(); box.Unchecked += (_, _) => Paint(); Paint();
            panelBoxes.Add((title, box)); tabs.Children.Add(box);
        }
        panel.Children.Add(tabs);

        panel.Children.Add(Head("快捷键", "按钮名的拼音首字母；改键在 Revit「视图 → 用户界面 → 快捷键」。"));
        var keys = new CheckBox { Content = "给常用插件自动配快捷键", IsChecked = !cfg.NoShortcuts, Foreground = fg };
        panel.Children.Add(keys);
        var names = Store.List().Where(p => p.Enabled).ToDictionary(p => p.Manifest.Id, p => Store.RibbonName(p.Manifest));
        names[Shortcuts.Center] = "插件中心";
        var table = new WrapPanel();
        foreach (var (id, key) in Shortcuts.Defaults)
            if (names.TryGetValue(id, out var name)) table.Children.Add(new TextBlock { Text = key.PadRight(7) + name, Width = 160, Foreground = fg, FontSize = 12, Margin = new Thickness(0, 2, 0, 2) });
        panel.Children.Add(new Expander { Header = new TextBlock { Text = "看默认快捷键", Foreground = mute }, Content = table, Margin = new Thickness(0, 6, 0, 0) });

        panel.Children.Add(Head("备份", "换电脑或带给同事用。"));
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        var note = new TextBlock { Foreground = mute, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
        Button Tool(string text, Action act)
        {
            var b = new Button { Content = text, Width = 110, Height = 30, Margin = new Thickness(0, 0, 8, 0), Cursor = System.Windows.Input.Cursors.Hand, Background = card, BorderBrush = line, Foreground = fg, Template = Template(typeof(Button)) };
            b.Click += (_, _) => { try { act(); } catch (Exception ex) { note.Text = "没做成：" + ex.Message; } };
            tools.Children.Add(b); return b;
        }
        Tool("恢复默认布局", () => { Store.ResetLayout(); foreach (var (_, box) in panelBoxes) box.IsChecked = true; note.Text = "面板全部打开，按钮顺序下次启动 Revit 恢复默认。"; });
        Tool("导出设置…", () =>
        {
            var dialog = new Microsoft.Win32.SaveFileDialog { FileName = "天河落设置.json", Filter = "设置文件|*.json" };
            if (dialog.ShowDialog() == true) { Store.ExportSettings(dialog.FileName); note.Text = "已导出。"; }
        });
        Tool("导入设置…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "设置文件|*.json" };
            if (dialog.ShowDialog() != true) return;
            Store.ImportSettings(dialog.FileName);
            var now = Store.LoadConfig();
            foreach (var (name, box) in boxes) box.IsChecked = (now.Objects ?? Preset.Guess()).Contains(name);
            foreach (var (name, box) in panelBoxes) box.IsChecked = !now.HiddenPanels.Contains(name);
            keys.IsChecked = !now.NoShortcuts;
            note.Text = "已导入，点「好了」生效。";
        });
        panel.Children.Add(tools); panel.Children.Add(note);

        Button Make(string content, bool primary) => new()
        {
            Content = content, Width = 92, Height = 32, Margin = new Thickness(8, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? blue : bg, BorderBrush = primary ? blue : line, Foreground = primary ? Brushes.White : mute, Template = Template(typeof(Button)),
        };
        var ok = Make("好了", true); ok.IsDefault = true;
        var skip = Make("取消", false); skip.IsCancel = true;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(skip); row.Children.Add(ok);
        panel.Children.Add(row);

        var win = new Window
        {
            Title = "设置", Width = 548, SizeToContent = SizeToContent.Height, MaxHeight = SystemParameters.WorkArea.Height - 40, ResizeMode = ResizeMode.NoResize, Background = bg,
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = panel },
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = owner,
        };
        ok.Click += (_, _) => win.DialogResult = true;

        bool accepted = win.ShowDialog() == true;
        if (accepted)
        {
            var save = Store.LoadConfig();
            save.HiddenPanels = panelBoxes.Where(b => b.Box.IsChecked != true).Select(b => b.Name).ToList();
            save.NoShortcuts = keys.IsChecked != true;
            Store.SaveConfig(save);
            Preset.Choose(boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Name));
        }
        return accepted;
    }

    static ControlTemplate Template(Type? type = null)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        foreach (var (target, source) in new[] { (Border.BackgroundProperty, Control.BackgroundProperty), (Border.BorderBrushProperty, Control.BorderBrushProperty) })
            border.SetValue(target, new TemplateBindingExtension(source));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(content);
        return new ControlTemplate(type ?? typeof(ToggleButton)) { VisualTree = border };
    }
}
