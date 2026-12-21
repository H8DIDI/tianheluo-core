using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Autodesk.Revit.DB;

namespace RoadBuilder
{
    /// <summary>选择已载入的族类型（路灯 / 行道树）。</summary>
    public class SymbolPickWindow : Window
    {
        public FamilySymbol Selected;

        private class Item
        {
            public FamilySymbol Sym;
            public override string ToString()
            {
                string cat = (Sym.Category != null) ? Sym.Category.Name : "";
                string fam = (Sym.Family != null) ? Sym.Family.Name : "";
                return cat + " · " + fam + " : " + Sym.Name;
            }
        }

        public SymbolPickWindow(string what, List<FamilySymbol> syms, IntPtr owner)
        {
            Title = "选择" + what + "族类型";
            Width = 580;
            Height = 460;
            MinWidth = 420;
            MinHeight = 320;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiTheme.B(UiTheme.C_Bg);
            FontFamily = UiKit.Font;
            UseLayoutRounding = true;
            if (owner != IntPtr.Zero)
            {
                try { new System.Windows.Interop.WindowInteropHelper(this).Owner = owner; } catch { }
            }

            var root = new DockPanel { Margin = new Thickness(16, 14, 16, 14), Background = UiTheme.B(UiTheme.C_Bg) };
            var head = UiKit.Label("选择要放置的" + what + "族类型（只列出不需要主体的照明设备 / 植物 / 场地 / 常规模型）：", 12, false, UiTheme.C_Sub);
            head.TextWrapping = TextWrapping.Wrap;
            head.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0)
            };
            DockPanel.SetDock(btns, Dock.Bottom);
            var ok = UiKit.Btn("确定", true, 90);
            var cancel = UiKit.Btn("取消", false, 90);
            cancel.Margin = new Thickness(8, 0, 0, 0);
            cancel.IsCancel = true;
            cancel.Click += delegate { Selected = null; DialogResult = false; };
            btns.Children.Add(ok);
            btns.Children.Add(cancel);
            root.Children.Add(btns);

            var list = new ListBox
            {
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1)
            };
            foreach (var s in syms) list.Items.Add(new Item { Sym = s });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            ok.Click += delegate
            {
                var it = list.SelectedItem as Item;
                Selected = it != null ? it.Sym : null;
                DialogResult = true;
            };
            list.MouseDoubleClick += delegate
            {
                var it = list.SelectedItem as Item;
                if (it != null) { Selected = it.Sym; DialogResult = true; }
            };
            root.Children.Add(list);
            Content = root;
        }
    }
}
