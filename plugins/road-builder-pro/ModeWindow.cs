using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>道路生成：模式选择窗口（白底浅色，三张卡片）。</summary>
    public class ModeWindow : Window
    {
        public int Mode = -1;

        private class ModeDef
        {
            public string Title, Desc;
            public ModeDef(string t, string d) { Title = t; Desc = d; }
        }

        private static readonly ModeDef[] Modes =
        {
            new ModeDef("① 中心线生成道路（带路口 / 标线）",
                "画几条模型线当道路中心线，一键生成带路口转角的道路：车行道、路缘石、人行道、垫层和标线（中心黄线、白边线、斑马线、停止线、箭头），可选路灯 / 行道树。要标线请用这一项。"),
            new ModeDef("② 闭合轮廓生成道路（不含标线）",
                "选一圈闭合轮廓线（作为车行道边界），外侧自动生成非机动车道、路缘石、人行道和垫层。注意：这个模式不生成任何标线（中心线、斑马线、停止线等不会有）。"),
            new ModeDef("③ 放置道路标线",
                "在平面上单独补放标线：人行横道、禁停网格、直行箭头、停止线（每次点两个点）。")
        };

        public ModeWindow(IntPtr owner)
        {
            Title = "道路生成";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiTheme.B(UiTheme.C_Bg);
            FontFamily = UiKit.Font;
            UseLayoutRounding = true;
            if (owner != IntPtr.Zero)
            {
                try { new System.Windows.Interop.WindowInteropHelper(this).Owner = owner; } catch (Exception ex) { RoadStore.Diag("设 Owner 失败：" + ex.Message); }
            }
            Loaded += delegate { RoadStore.Diag("ModeWindow Loaded visible=" + IsVisible + " size=" + ActualWidth.ToString("0") + "x" + ActualHeight.ToString("0") + " pos=" + Left.ToString("0") + "," + Top.ToString("0")); };
            ContentRendered += delegate { RoadStore.Diag("ModeWindow ContentRendered"); };
            Closed += delegate { RoadStore.Diag("ModeWindow Closed Mode=" + Mode); };
            BuildUi();
        }

        private void BuildUi()
        {
            var root = new StackPanel { Margin = new Thickness(24, 18, 24, 18), Background = UiTheme.B(UiTheme.C_Bg) };
            root.Children.Add(new TextBlock
            {
                Text = "道路生成",
                FontSize = 22,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.B(UiTheme.C_Text)
            });
            root.Children.Add(new TextBlock
            {
                Text = "选择生成方式",
                FontSize = 12,
                Foreground = UiTheme.B(UiTheme.C_Sub),
                Margin = new Thickness(0, 5, 0, 14)
            });

            for (int i = 0; i < Modes.Length; i++)
            {
                int idx = i;
                var card = MakeCard(Modes[i], idx);
                root.Children.Add(card);
            }

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0)
            };
            var cancel = UiKit.Btn("取消", false, 90);
            cancel.IsCancel = true;
            cancel.Click += delegate { Mode = -1; DialogResult = false; };
            btns.Children.Add(cancel);
            root.Children.Add(btns);

            Content = root;
        }

        private Border MakeCard(ModeDef def, int idx)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = def.Title,
                FontSize = 14.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.B(UiTheme.C_Text)
            });
            sp.Children.Add(new TextBlock
            {
                Text = def.Desc,
                FontSize = 12,
                Foreground = UiTheme.B(UiTheme.C_Sub),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            });
            var card = new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 10, 14, 10),
                Margin = new Thickness(0, 0, 0, 10),
                Cursor = Cursors.Hand,
                Child = sp
            };
            card.MouseEnter += delegate { card.BorderBrush = UiTheme.B(UiTheme.C_Primary); card.Background = UiTheme.B(UiTheme.C_PrimarySoft); };
            card.MouseLeave += delegate { card.BorderBrush = UiTheme.B(UiTheme.C_Border); card.Background = UiTheme.B(Colors.White); };
            card.MouseLeftButtonUp += delegate { Mode = idx; DialogResult = true; };
            return card;
        }
    }
}
