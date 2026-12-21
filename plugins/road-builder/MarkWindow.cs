using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>放置道路标线：设置相对标高 + 选一种标线（或完成）。</summary>
    public class MarkWindow : Window
    {
        public string SelectedOp;
        public double Elevation;

        private NumBox _elev;
        public static readonly string[] Ops =
        {
            "人行横道（点两点：横穿方向）",
            "禁停网格（点对角两点）",
            "直行箭头（点尾部、再点箭头方向）",
            "停止线（点两点）"
        };

        public MarkWindow(double elev, int placedCount, IntPtr owner)
        {
            Title = "道路标线";
            Width = 440;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiTheme.B(UiTheme.C_Bg);
            FontFamily = UiKit.Font;
            UseLayoutRounding = true;
            if (owner != IntPtr.Zero)
            {
                try { new System.Windows.Interop.WindowInteropHelper(this).Owner = owner; } catch { }
            }

            var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16), Background = UiTheme.B(UiTheme.C_Bg) };
            root.Children.Add(new TextBlock
            {
                Text = "道路标线",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.B(UiTheme.C_Text),
                Margin = new Thickness(0, 0, 0, 8)
            });
            _elev = new NumBox(elev, -50, 50, 3, 0.1);
            root.Children.Add(UiKit.Row("所在路面相对标高（m）", _elev, 170));
            var info = UiKit.Label("选一种标线，然后在平面上点两个点（已放 " + placedCount + " 个）。", 12, false, UiTheme.C_Sub);
            info.TextWrapping = TextWrapping.Wrap;
            info.Margin = new Thickness(0, 8, 0, 6);
            root.Children.Add(info);

            foreach (string op in Ops)
            {
                string opText = op;
                var b = UiKit.Btn(opText, false);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.Height = 32;
                b.Margin = new Thickness(0, 0, 0, 6);
                b.Click += delegate { Elevation = _elev.Value; SelectedOp = opText; DialogResult = true; };
                root.Children.Add(b);
            }
            var done = UiKit.Btn("完成", true, 90);
            done.HorizontalAlignment = HorizontalAlignment.Right;
            done.Margin = new Thickness(0, 6, 0, 0);
            done.IsCancel = true;
            done.Click += delegate { SelectedOp = null; DialogResult = false; };
            root.Children.Add(done);

            Content = root;
        }
    }
}
