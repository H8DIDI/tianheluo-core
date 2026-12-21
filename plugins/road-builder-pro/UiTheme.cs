using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RoadBuilder
{
    /// <summary>道路生成窗口的浅色主题取色板（白底浅色）。</summary>
    public static class UiTheme
    {
        public static readonly Color C_Bg = Color.FromRgb(0xF6, 0xF9, 0xFD);
        public static readonly Color C_Card = Colors.White;
        public static readonly Color C_Border = Color.FromRgb(0xD9, 0xE3, 0xF0);
        public static readonly Color C_Primary = Color.FromRgb(0x2F, 0x6F, 0xD6);
        public static readonly Color C_PrimarySoft = Color.FromRgb(0xEA, 0xF2, 0xFF);
        public static readonly Color C_Text = Color.FromRgb(0x1B, 0x2A, 0x3A);
        public static readonly Color C_Sub = Color.FromRgb(0x6B, 0x7C, 0x93);
        public static readonly Color C_Danger = Color.FromRgb(0xC6, 0x3A, 0x2E);

        public static SolidColorBrush B(Color c)
        {
            var br = new SolidColorBrush(c);
            br.Freeze();
            return br;
        }

        public static SolidColorBrush B(byte r, byte g, byte b)
        {
            return B(Color.FromRgb(r, g, b));
        }
    }

    /// <summary>WPF 小控件工厂（统一白底浅色风格）。</summary>
    public static class UiKit
    {
        public static readonly FontFamily Font = new FontFamily("Microsoft YaHei UI");

        public static TextBlock Label(string text, double size = 12, bool bold = false, Color? color = null)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = UiTheme.B(color ?? UiTheme.C_Text),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Button Btn(string text, bool primary = false, double width = double.NaN)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 12.5,
                FontFamily = Font,
                Padding = new Thickness(12, 5, 12, 5),
                Background = UiTheme.B(primary ? UiTheme.C_Primary : Colors.White),
                Foreground = UiTheme.B(primary ? Colors.White : UiTheme.C_Text),
                BorderBrush = UiTheme.B(primary ? UiTheme.C_Primary : UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Height = 28
            };
            if (!double.IsNaN(width)) b.Width = width;
            return b;
        }

        /// <summary>一行「左标签 + 右控件」。</summary>
        public static Grid Row(string label, FrameworkElement ctrl, double labelWidth = 154)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = Label(label, 12.5);
            Grid.SetColumn(l, 0);
            g.Children.Add(l);
            ctrl.HorizontalAlignment = HorizontalAlignment.Stretch;
            ctrl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(ctrl, 1);
            g.Children.Add(ctrl);
            return g;
        }

        public static CheckBox Check(string text, bool val, double width = double.NaN)
        {
            var c = new CheckBox
            {
                Content = text,
                IsChecked = val,
                FontSize = 12.5,
                FontFamily = Font,
                Foreground = UiTheme.B(UiTheme.C_Text),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 3, 0, 3)
            };
            if (!double.IsNaN(width)) c.Width = width;
            return c;
        }

        /// <summary>白底浅色开关按钮：文字 + 胶囊滑块，IsChecked=开；默认高度 30。</summary>
        public static ToggleButton Toggle(string label, bool isOn, double height = 30)
        {
            var txt = new TextBlock
            {
                Text = label,
                FontSize = 12,
                FontFamily = Font,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = UiTheme.B(UiTheme.C_Text)
            };
            var knob = new Ellipse { Width = 12, Height = 12, Fill = UiTheme.B(Colors.White) };
            var track = new Border
            {
                Width = 32,
                Height = 18,
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(6, 0, 0, 0),
                BorderThickness = new Thickness(1),
                Child = knob
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(txt);
            sp.Children.Add(track);

            var tb = new ToggleButton
            {
                Content = sp,
                IsChecked = isOn,
                Height = height,
                FontFamily = Font,
                Cursor = System.Windows.Input.Cursors.Hand,
                Padding = new Thickness(9, 0, 7, 0),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            Action sync = delegate
            {
                bool on = tb.IsChecked == true;
                tb.Background = UiTheme.B(on ? UiTheme.C_PrimarySoft : Colors.White);
                tb.BorderBrush = UiTheme.B(on ? UiTheme.C_Primary : UiTheme.C_Border);
                track.Background = UiTheme.B(on ? UiTheme.C_Primary : Color.FromRgb(0xC3, 0xCF, 0xDF));
                track.BorderBrush = UiTheme.B(on ? UiTheme.C_Primary : Color.FromRgb(0xC3, 0xCF, 0xDF));
                knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                knob.VerticalAlignment = VerticalAlignment.Center;
                knob.Margin = on ? new Thickness(0, 0, 2, 0) : new Thickness(2, 0, 0, 0);
                tb.ToolTip = (label + (on ? "：开（点击关闭）" : "：关（点击开启）"));
            };
            tb.Checked += delegate { sync(); };
            tb.Unchecked += delegate { sync(); };
            sync();
            return tb;
        }

        public static Border Card(UIElement child, Thickness pad)
        {
            return new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = pad,
                Child = child
            };
        }
    }

    /// <summary>数值输入框（白底，输入即校验；失焦时夹紧并格式化）。</summary>
    public class NumBox : TextBox
    {
        public double Min = -1e9, Max = 1e9;
        public int Decimals = 3;
        public double Inc = 0.5;
        public event EventHandler ValueChanged;

        private double _last;
        private bool _setting;

        public NumBox(double val, double min, double max, int decimals = 3, double inc = 0.5)
        {
            Min = min; Max = max; Decimals = decimals; Inc = inc;
            FontFamily = UiKit.Font;
            FontSize = 12.5;
            Height = 24;
            Padding = new Thickness(4, 1, 4, 1);
            VerticalContentAlignment = VerticalAlignment.Center;
            Background = UiTheme.B(Colors.White);
            Foreground = UiTheme.B(UiTheme.C_Text);
            BorderBrush = UiTheme.B(UiTheme.C_Border);
            SetValueInternal(val, false);
            TextChanged += delegate(object s, TextChangedEventArgs e)
            {
                if (_setting) return;
                double v;
                if (double.TryParse(Text, NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                {
                    if (v >= Min && v <= Max)
                    {
                        _last = v;
                        if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                    }
                }
            };
            LostFocus += delegate
            {
                if (!_setting) SetValueInternal(Value, true);
            };
            KeyDown += delegate(object s, System.Windows.Input.KeyEventArgs e)
            {
                if (e.Key == System.Windows.Input.Key.Enter)
                {
                    SetValueInternal(Value, true);
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Up)
                {
                    QuietSet(Math.Min(Max, _last + Inc));
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Down)
                {
                    QuietSet(Math.Max(Min, _last - Inc));
                    e.Handled = true;
                }
            };
        }

        private void QuietSet(double v)
        {
            SetValueInternal(v, true);
        }

        private void SetValueInternal(double v, bool notify)
        {
            v = Math.Min(Max, Math.Max(Min, v));
            _last = v;
            _setting = true;
            string fmt = Decimals <= 0 ? "0" : "0." + new string('#', Decimals);
            Text = v.ToString(fmt, CultureInfo.InvariantCulture);
            _setting = false;
            if (notify && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        public double Value
        {
            get
            {
                double v;
                if (double.TryParse(Text, NumberStyles.Any, CultureInfo.InvariantCulture, out v))
                    return Math.Min(Max, Math.Max(Min, v));
                return _last;
            }
            set { SetValueInternal(value, false); }
        }
    }
}
