using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>通用表单字段定义（对应 road-builder 的 su_fields_dialog 字段）。</summary>
    public class FieldDef
    {
        public string Key, Label, Kind = "text";   // header / num / bool / choice / text
        public string Hint;
        public double Min = -1e9, Max = 1e9;
        public int Decimals = 3;
        public double Inc = 0.05;
        public string[] ChoiceValues;
        public string[] ChoiceLabels;
    }

    /// <summary>通用字段表单窗口（白底浅色）：标题 + 说明 + 字段行 + 保存 / 取消。</summary>
    public class FieldsWindow : Window
    {
        public Dictionary<string, object> Result;

        private readonly List<FieldDef> _fields;
        private readonly Dictionary<string, FrameworkElement> _ctrls = new Dictionary<string, FrameworkElement>();

        public FieldsWindow(string title, string intro, List<FieldDef> fields, Dictionary<string, object> values, IntPtr owner)
        {
            _fields = fields ?? new List<FieldDef>();
            if (values == null) values = new Dictionary<string, object>();

            Title = title;
            Width = 640;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 780;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiTheme.B(UiTheme.C_Bg);
            FontFamily = UiKit.Font;
            UseLayoutRounding = true;
            if (owner != IntPtr.Zero)
            {
                try { new System.Windows.Interop.WindowInteropHelper(this).Owner = owner; } catch { }
            }

            var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14), Background = UiTheme.B(UiTheme.C_Bg) };

            // 底部按钮（先加，DockPanel 才能贴底）
            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            DockPanel.SetDock(btns, Dock.Bottom);
            var ok = UiKit.Btn("保存", true, 90);
            ok.IsDefault = true;
            ok.Click += delegate { OnSave(); };
            var cancel = UiKit.Btn("取消", false, 90);
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.IsCancel = true;
            cancel.Click += delegate { Result = null; DialogResult = false; };
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            root.Children.Add(btns);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxHeight = 620,
                Padding = new Thickness(0, 0, 8, 0)
            };
            var body = new StackPanel();
            if (!string.IsNullOrEmpty(intro))
            {
                var lbl = UiKit.Label(intro, 12, false, UiTheme.C_Sub);
                lbl.TextWrapping = TextWrapping.Wrap;
                lbl.Margin = new Thickness(0, 0, 0, 10);
                body.Children.Add(lbl);
            }

            foreach (var f in _fields)
            {
                if (f.Kind == "header")
                {
                    var h = UiKit.Label(f.Label, 12.5, true, UiTheme.C_Primary);
                    h.Margin = new Thickness(0, 10, 0, 4);
                    body.Children.Add(h);
                    continue;
                }
                object cur;
                values.TryGetValue(f.Key, out cur);
                if (f.Kind == "bool")
                {
                    bool bv = cur is bool && (bool)cur;
                    var cb = UiKit.Check(f.Label, bv);
                    _ctrls[f.Key] = cb;
                    body.Children.Add(cb);
                    continue;
                }
                FrameworkElement ctrl;
                if (f.Kind == "num")
                {
                    double dv = 0;
                    if (cur is double) dv = (double)cur;
                    else if (cur is int) dv = (int)cur;
                    ctrl = new NumBox(dv, f.Min, f.Max, f.Decimals, f.Inc);
                }
                else if (f.Kind == "choice")
                {
                    var combo = new ComboBox { FontFamily = UiKit.Font, FontSize = 12.5, Height = 24 };
                    if (f.ChoiceLabels != null) foreach (var s in f.ChoiceLabels) combo.Items.Add(s);
                    string csv = cur != null ? cur.ToString() : null;
                    int idx = 0;
                    if (f.ChoiceValues != null)
                    {
                        for (int i = 0; i < f.ChoiceValues.Length; i++)
                            if (f.ChoiceValues[i] == csv) { idx = i; break; }
                    }
                    if (combo.Items.Count > 0) combo.SelectedIndex = Math.Min(idx, combo.Items.Count - 1);
                    ctrl = combo;
                }
                else
                {
                    var tb = new TextBox
                    {
                        Text = cur != null ? cur.ToString() : "",
                        FontFamily = UiKit.Font,
                        FontSize = 12.5,
                        Height = 24,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Background = UiTheme.B(Colors.White),
                        BorderBrush = UiTheme.B(UiTheme.C_Border)
                    };
                    ctrl = tb;
                }
                _ctrls[f.Key] = ctrl;
                body.Children.Add(UiKit.Row(f.Label, ctrl, 230));
                if (!string.IsNullOrEmpty(f.Hint))
                {
                    var hint = UiKit.Label(f.Hint, 11, false, UiTheme.C_Sub);
                    hint.TextWrapping = TextWrapping.Wrap;
                    hint.Margin = new Thickness(234, 0, 0, 4);
                    body.Children.Add(hint);
                }
            }
            scroll.Content = body;
            root.Children.Add(scroll);
            Content = root;
        }

        private void OnSave()
        {
            var outp = new Dictionary<string, object>();
            foreach (var f in _fields)
            {
                if (f.Kind == "header") continue;
                FrameworkElement ctrl;
                if (!_ctrls.TryGetValue(f.Key, out ctrl)) continue;
                if (f.Kind == "bool")
                {
                    outp[f.Key] = ((CheckBox)ctrl).IsChecked == true;
                }
                else if (f.Kind == "num")
                {
                    outp[f.Key] = ((NumBox)ctrl).Value;
                }
                else if (f.Kind == "choice")
                {
                    var combo = (ComboBox)ctrl;
                    int i = combo.SelectedIndex;
                    string v = (f.ChoiceValues != null && i >= 0 && i < f.ChoiceValues.Length) ? f.ChoiceValues[i] : "";
                    outp[f.Key] = v;
                }
                else
                {
                    outp[f.Key] = ((TextBox)ctrl).Text;
                }
            }
            Result = outp;
            DialogResult = true;
        }
    }
}
