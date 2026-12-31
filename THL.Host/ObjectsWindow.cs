using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace THL.Host;

/// <summary>问一句「平时处理哪些构件」。第一次启动弹一次，以后在插件中心里改。只用深色底、蓝、灰白三种颜色。</summary>
public static class ObjectsWindow
{
    static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    /// <summary>返回用户是否点了「好了」。第一次问时关掉或点「跳过」记成空（只装通用），不再问。</summary>
    public static bool Ask(Window? owner = null)
    {
        var current = Store.LoadConfig().Objects;
        var picked = current ?? Preset.Guess();
        Brush bg = B("#0B0B0E"), card = B("#14141A"), line = B("#26262F"), fg = B("#F2F4F7"), mute = B("#8E96A3"), blue = B("#3B9BFF");

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = "平时处理哪些构件？", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = fg });
        panel.Children.Add(new TextBlock { Text = "可以多选，决定默认装哪些插件。通用的都会装，以后在插件中心里能改。", FontSize = 12, Foreground = mute, Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap });

        var chips = new WrapPanel();
        var boxes = new List<(string Name, ToggleButton Box)>();
        foreach (var (name, hint) in Obj.All)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = hint, FontSize = 11, Opacity = 0.75 });
            var box = new ToggleButton { Content = text, IsChecked = picked.Contains(name), Width = 150, Height = 58, Margin = new Thickness(0, 0, 8, 8), Template = Template(), Cursor = System.Windows.Input.Cursors.Hand };
            void Paint() { bool on = box.IsChecked == true; box.Background = on ? blue : card; box.BorderBrush = on ? blue : line; box.Foreground = on ? Brushes.White : fg; }
            box.Checked += (_, _) => Paint(); box.Unchecked += (_, _) => Paint(); Paint();
            boxes.Add((name, box)); chips.Children.Add(box);
        }
        panel.Children.Add(chips);

        Button Make(string content, bool primary) => new()
        {
            Content = content, Width = 92, Height = 32, Margin = new Thickness(8, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand,
            Background = primary ? blue : bg, BorderBrush = primary ? blue : line, Foreground = primary ? Brushes.White : mute, Template = Template(typeof(Button)),
        };
        var ok = Make("好了", true); ok.IsDefault = true;
        var skip = Make(current == null ? "跳过" : "取消", false); skip.IsCancel = true;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(skip); row.Children.Add(ok);
        panel.Children.Add(row);

        var win = new Window
        {
            Title = "天河落", Width = 532, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Background = bg, Content = panel,
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Topmost = owner == null,
        };
        if (owner != null) win.Owner = owner;
        ok.Click += (_, _) => win.DialogResult = true;

        bool accepted = win.ShowDialog() == true;
        if (accepted) Preset.Choose(boxes.Where(b => b.Box.IsChecked == true).Select(b => b.Name));
        else if (current == null) Preset.Choose(Array.Empty<string>());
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
