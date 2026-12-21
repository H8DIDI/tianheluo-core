using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace RoadBuilder
{
    /// <summary>
    /// 「创建道路 - 中心线编辑与预览」窗口（白底浅色）：
    /// 左侧参数 + 每条道路宽度表；右侧平面预览 + 对称断面；底部生成 / 取消。
    /// </summary>
    public class RoadDialog : Window
    {
        private readonly List<List<V2>> _polylines;
        private readonly bool _editing;
        public RoadParams P;
        public List<double> Widths;
        public string Action;

        private bool _busy;
        private NumBox _nW, _nWalk, _nR, _nBase, _nPave, _nElev, _nArrow, _nArrowRange;
        private ComboBox _cLanes, _cLaneW, _cbRad;
        private RadioButton _rbBi, _rbOne, _rbDirFwd, _rbDirRev;
        private Grid _oneRow;
        private TextBlock _lRadHint;
        private CheckBox _cLock, _cCurb, _cWalk, _cBase, _cMarks, _cDel;
        private ToggleButton _tgLights, _tgTrees;
        private readonly Dictionary<string, CheckBox> _mk = new Dictionary<string, CheckBox>();
        private TextBlock _lTot, _lLanes, _lLights, _status;
        private StackPanel _rowsPanel, _cornerPanel;
        private List<RoadRowInfo> _rows = new List<RoadRowInfo>();
        private readonly List<CornerRow> _cornerRows = new List<CornerRow>();
        private TextBlock _lCornerInfo;

        /// <summary>逐个路口/折弯的转角半径行（可单独设数值，也可选场景预设）。</summary>
        private class CornerRow
        {
            public int NodeIndex;
            public bool Custom;
            public double Value;
            public ComboBox Preset;
            public TextBox Radius;
        }
        private PreviewControl _pv;
        private SectionControl _sec;

        public RoadDialog(List<List<V2>> polylines, List<double> widths, RoadParams p, bool editing, IntPtr owner)
        {
            _polylines = polylines ?? new List<List<V2>>();
            _editing = editing;
            P = p != null ? p.Clone() : RoadConst.DefaultParams();
            Widths = widths != null ? new List<double>(widths) : new List<double>();

            Title = "创建道路 - 中心线编辑与预览" + (editing ? "（编辑已有道路）" : "");
            Width = 1120;
            Height = 720;
            MinWidth = 900;
            MinHeight = 600;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = UiTheme.B(UiTheme.C_Bg);
            FontFamily = UiKit.Font;
            UseLayoutRounding = true;
            if (owner != IntPtr.Zero)
            {
                try { new System.Windows.Interop.WindowInteropHelper(this).Owner = owner; } catch { }
            }

            MigrateOldParams();
            BuildUi();
            FillGrid();
            FillCornerTable();
            RefreshUi();
        }

        // ============================== UI ==============================
        private void BuildUi()
        {
            _busy = true;
            var root = new Grid { Margin = new Thickness(10), Background = UiTheme.B(UiTheme.C_Bg) };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(436) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ── 左列：参数 + 状态 ──
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(0, 0, 6, 0)
            };
            var lp = new StackPanel();

            // 顶部两个按钮
            var rowTop = new Grid();
            rowTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var bPick = UiKit.Btn("选择中心线", false);
            bPick.Height = 32;
            bPick.Margin = new Thickness(0, 0, 4, 0);
            bPick.Click += delegate { CloseWith("pick"); };
            Grid.SetColumn(bPick, 0);
            rowTop.Children.Add(bPick);
            var bEx = UiKit.Btn("选择已有道路", false);
            bEx.Height = 32;
            bEx.Margin = new Thickness(4, 0, 0, 0);
            bEx.Click += delegate { CloseWith("existing"); };
            Grid.SetColumn(bEx, 1);
            rowTop.Children.Add(bEx);
            lp.Children.Add(rowTop);

            // 行车方向：双向 / 单向
            var lDir = UiKit.Label("行车方向", 12.5, true);
            lDir.Margin = new Thickness(0, 8, 0, 3);
            lp.Children.Add(lDir);
            var dirRow = new StackPanel { Orientation = Orientation.Horizontal };
            string dirGroup = "rb_dir_" + Guid.NewGuid().ToString("N");
            _rbBi = new RadioButton
            {
                Content = "双向（两侧对向行车）",
                GroupName = dirGroup,
                IsChecked = !P.OneWay,
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Foreground = UiTheme.B(UiTheme.C_Text),
                Margin = new Thickness(0, 0, 12, 2)
            };
            _rbOne = new RadioButton
            {
                Content = "单向（整幅同向行车）",
                GroupName = dirGroup,
                IsChecked = P.OneWay,
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Foreground = UiTheme.B(UiTheme.C_Text),
                Margin = new Thickness(0, 0, 8, 2)
            };
            _rbBi.Checked += delegate { OnLaneSetup(); };
            _rbOne.Checked += delegate { OnLaneSetup(); };
            dirRow.Children.Add(_rbBi);
            dirRow.Children.Add(_rbOne);
            lp.Children.Add(dirRow);

            // 单向行驶方向：沿中心线绘制方向 / 反向（双向时隐藏）
            var onePanel = new StackPanel();
            var oneRadios = new StackPanel { Orientation = Orientation.Horizontal };
            string oneGroup = "rb_oneway_" + Guid.NewGuid().ToString("N");
            _rbDirFwd = new RadioButton
            {
                Content = "沿中心线绘制方向",
                GroupName = oneGroup,
                IsChecked = !P.OneWayReverse,
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Foreground = UiTheme.B(UiTheme.C_Text),
                Margin = new Thickness(0, 0, 12, 0)
            };
            _rbDirRev = new RadioButton
            {
                Content = "反向",
                GroupName = oneGroup,
                IsChecked = P.OneWayReverse,
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Foreground = UiTheme.B(UiTheme.C_Text),
                Margin = new Thickness(0, 0, 8, 0)
            };
            _rbDirFwd.Checked += delegate { RefreshUi(); };
            _rbDirRev.Checked += delegate { RefreshUi(); };
            oneRadios.Children.Add(_rbDirFwd);
            oneRadios.Children.Add(_rbDirRev);
            onePanel.Children.Add(oneRadios);
            var lOneHint = UiKit.Label("单向行驶时：车辆驶入端箭头朝路内、不画停止线；驶向路口端箭头朝路口并有停止线。可在右侧预览确认，方向反了选「反向」。", 11, false, UiTheme.C_Sub);
            lOneHint.TextWrapping = TextWrapping.Wrap;
            lOneHint.Margin = new Thickness(0, 2, 0, 0);
            onePanel.Children.Add(lOneHint);
            _oneRow = UiKit.Row("单向行驶方向", onePanel, 175);
            _oneRow.Visibility = P.OneWay ? Visibility.Visible : Visibility.Collapsed;
            lp.Children.Add(_oneRow);

            // 车道数 + 每车道宽：下拉可选常用值，也可直接手填
            _cLanes = MakeEditCombo(new[] { "1", "2", "3", "4", "5", "6", "7", "8" },
                P.Lanes.ToString(CultureInfo.InvariantCulture));
            lp.Children.Add(UiKit.Row("车道数（双向填每向）", _cLanes, 175));
            _cLanes.SelectionChanged += delegate { OnLaneSetup(); };
            _cLanes.LostFocus += delegate { CommitLaneText(); };
            _cLanes.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitLaneText(); e.Handled = true; }
            };

            _cLaneW = MakeEditCombo(new[] { "3.0", "3.25", "3.5", "3.75", "4.0" },
                P.LaneW.ToString("0.##", CultureInfo.InvariantCulture));
            lp.Children.Add(UiKit.Row("每车道宽（m，可选可填）", _cLaneW, 175));
            _cLaneW.SelectionChanged += delegate { OnLaneSetup(); };
            _cLaneW.LostFocus += delegate { CommitLaneText(); };
            _cLaneW.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { CommitLaneText(); e.Handled = true; }
            };

            // 隐藏控件：保存当前车行道总宽（= 车道数 × 车道宽），供宽度表与生成逻辑读取
            _nW = new NumBox(P.Width, 2.0, 60.0, 3, 0.5);
            _nW.ValueChanged += delegate { OnWidth(); };

            _lLanes = UiKit.Label("", 12.5, true, UiTheme.C_Primary);
            _lLanes.Margin = new Thickness(2, 4, 0, 4);
            _lLanes.TextWrapping = TextWrapping.Wrap;
            lp.Children.Add(_lLanes);

            _lTot = UiKit.Label("", 12.5, true, UiTheme.C_Primary);
            _lTot.Margin = new Thickness(0, 4, 0, 4);
            lp.Children.Add(_lTot);

            _cLock = UiKit.Check("锁定同宽（所有道路一起改）", P.LockSame);
            _cLock.Checked += delegate { RefreshUi(); };
            _cLock.Unchecked += delegate { RefreshUi(); };
            lp.Children.Add(_cLock);

            // 道路宽度表
            var tableCard = new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 4, 0, 6)
            };
            _rowsPanel = new StackPanel();
            tableCard.Child = _rowsPanel;
            lp.Children.Add(tableCard);

            _cCurb = UiKit.Check("生成两侧路缘石", P.Curb);
            _cCurb.Checked += delegate { RefreshUi(); };
            _cCurb.Unchecked += delegate { RefreshUi(); };
            lp.Children.Add(_cCurb);

            _cWalk = UiKit.Check("生成两侧人行道", P.Walk);
            _cWalk.Checked += delegate { RefreshUi(); };
            _cWalk.Unchecked += delegate { RefreshUi(); };
            lp.Children.Add(_cWalk);

            _nWalk = new NumBox(P.WalkW, 0.5, 10.0, 3, 0.25);
            lp.Children.Add(UiKit.Row("每侧人行道（m）", _nWalk));
            _nWalk.ValueChanged += delegate { RefreshUi(); };

            // 转角半径：先选场景预设（大多数人不知道填多少），也可手动改数值（自动切到自定义）
            _cbRad = new ComboBox { FontFamily = UiKit.Font, FontSize = 12.5, Height = 24 };
            foreach (var rp in RoadConst.RadiusPresets)
                _cbRad.Items.Add(rp.Name + "（R=" + rp.Radius.ToString("0.#", CultureInfo.InvariantCulture) + " m）");
            _cbRad.Items.Add("自定义（手动输入）");
            int rpIdx = RoadConst.FindRadiusPreset(P.Radius);
            _cbRad.SelectedIndex = rpIdx >= 0 ? rpIdx : RoadConst.RadiusPresets.Length;
            _cbRad.SelectionChanged += delegate { OnRadiusPresetChanged(); };
            lp.Children.Add(UiKit.Row("转角半径预设", _cbRad, 175));

            _nR = new NumBox(P.Radius, 0.5, 50.0, 3, 0.5);
            lp.Children.Add(UiKit.Row("路缘转角半径（m）", _nR));
            _nR.ValueChanged += delegate { OnRadiusNumChanged(); };

            _lRadHint = UiKit.Label("", 11, false, UiTheme.C_Sub);
            _lRadHint.TextWrapping = TextWrapping.Wrap;
            _lRadHint.Margin = new Thickness(0, 0, 0, 4);
            lp.Children.Add(_lRadHint);

            // 逐个路口/折弯转角半径（每个都能单独设：选预设或直接填数值；留「跟随默认」时随上面的默认半径）
            var radCard = new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 6)
            };
            var radWrap = new StackPanel();
            var radHead = new Grid { Margin = new Thickness(0, 0, 0, 3) };
            radHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            radHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lRadTitle = UiKit.Label("逐个路口 / 折弯转角半径（不单独设 = 跟随默认）", 11.5, true, UiTheme.C_Text);
            Grid.SetColumn(lRadTitle, 0);
            radHead.Children.Add(lRadTitle);
            var lReset = UiKit.Label("全部跟随默认", 11, false, UiTheme.C_Primary);
            lReset.Cursor = Cursors.Hand;
            lReset.ToolTip = "所有路口/折弯恢复为上面的默认半径";
            lReset.MouseLeftButtonUp += delegate { ResetCornerRowsToDefault(); };
            Grid.SetColumn(lReset, 1);
            radHead.Children.Add(lReset);
            radWrap.Children.Add(radHead);

            var cornerScroll = new ScrollViewer
            {
                MaxHeight = 168,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            _cornerPanel = new StackPanel();
            cornerScroll.Content = _cornerPanel;
            radWrap.Children.Add(cornerScroll);

            _lCornerInfo = UiKit.Label("", 10.5, false, UiTheme.C_Sub);
            _lCornerInfo.TextWrapping = TextWrapping.Wrap;
            _lCornerInfo.Margin = new Thickness(0, 3, 0, 0);
            radWrap.Children.Add(_lCornerInfo);
            radCard.Child = radWrap;
            lp.Children.Add(radCard);

            _cBase = UiKit.Check("生成节点垫层（底面齐平）", P.Base);
            _cBase.Checked += delegate { RefreshUi(); };
            _cBase.Unchecked += delegate { RefreshUi(); };
            lp.Children.Add(_cBase);

            _nBase = new NumBox(P.BaseT, 0.05, 2.0, 3, 0.05);
            lp.Children.Add(UiKit.Row("垫层最小厚度（m）", _nBase));
            _nBase.ValueChanged += delegate { RefreshUi(); };

            _nPave = new NumBox(P.PaveT, 0.05, 1.0, 3, 0.05);
            lp.Children.Add(UiKit.Row("路面结构厚（m）", _nPave));
            _nPave.ValueChanged += delegate { RefreshUi(); };

            _nElev = new NumBox(P.Elev, -50.0, 50.0, 3, 0.1);
            lp.Children.Add(UiKit.Row("路面相对标高（m）", _nElev));
            _nElev.ValueChanged += delegate { RefreshUi(); };

            _cMarks = UiKit.Check("生成道路标线", P.Marks);
            _cMarks.Checked += delegate { RefreshUi(); };
            _cMarks.Unchecked += delegate { RefreshUi(); };
            _cMarks.Margin = new Thickness(0, 8, 0, 2);
            lp.Children.Add(_cMarks);

            var mkGrid = new UniformGrid { Columns = 3, Rows = 2 };
            AddMark(mkGrid, "m_center", "中心黄线", P.MCenter);
            AddMark(mkGrid, "m_edge", "白色边缘线", P.MEdge);
            AddMark(mkGrid, "m_lane", "同向分道虚线", P.MLane);
            AddMark(mkGrid, "m_stop", "停止线", P.MStop);
            AddMark(mkGrid, "m_zebra", "人行横道", P.MZebra);
            AddMark(mkGrid, "m_arrow", "导向箭头", P.MArrow);
            lp.Children.Add(mkGrid);

            _nArrow = new NumBox(P.ArrowGap, 8.0, 100.0, 3, 1.0);
            lp.Children.Add(UiKit.Row("箭头间距（m）", _nArrow));
            _nArrow.ValueChanged += delegate { RefreshUi(); };

            _nArrowRange = new NumBox(P.ArrowRange, 0.0, 500.0, 0, 10.0);
            lp.Children.Add(UiKit.Row("箭头范围（m，0=全程）", _nArrowRange, 175));
            _nArrowRange.ValueChanged += delegate { RefreshUi(); };

            var hint = UiKit.Label("默认 100：按常见做法，导向箭头只布置在距路口 100 米内；填 0 = 整条路全程布置。", 11, false, UiTheme.C_Sub);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 0, 0, 4);
            lp.Children.Add(hint);

            var lightRow = new Grid { Margin = new Thickness(0, 4, 0, 2) };
            lightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            lightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            lightRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var bLights = UiKit.Btn("路灯 / 行道树…", false);
            bLights.Height = 30;
            bLights.HorizontalAlignment = HorizontalAlignment.Stretch;
            bLights.Click += delegate { OnLights(); };
            Grid.SetColumn(bLights, 0);
            lightRow.Children.Add(bLights);

            _tgLights = UiKit.Toggle("路灯", P.Lights);
            _tgLights.Margin = new Thickness(6, 0, 0, 0);
            _tgLights.Checked += delegate { OnQuickToggle(); };
            _tgLights.Unchecked += delegate { OnQuickToggle(); };
            Grid.SetColumn(_tgLights, 1);
            lightRow.Children.Add(_tgLights);

            _tgTrees = UiKit.Toggle("行道树", P.Trees);
            _tgTrees.Margin = new Thickness(6, 0, 0, 0);
            _tgTrees.Checked += delegate { OnQuickToggle(); };
            _tgTrees.Unchecked += delegate { OnQuickToggle(); };
            Grid.SetColumn(_tgTrees, 2);
            lightRow.Children.Add(_tgTrees);
            lp.Children.Add(lightRow);

            _lLights = UiKit.Label("", 12, false, UiTheme.C_Text);
            _lLights.Margin = new Thickness(2, 2, 0, 4);
            lp.Children.Add(_lLights);

            _cDel = UiKit.Check("删除原始辅助线（选中的中心线）", P.DeleteLines);
            _cDel.Checked += delegate { RefreshUi(); };
            _cDel.Unchecked += delegate { RefreshUi(); };
            lp.Children.Add(_cDel);

            scroll.Content = lp;
            Grid.SetRow(scroll, 0);
            left.Children.Add(scroll);

            _status = UiKit.Label("", 11.5, false, UiTheme.C_Sub);
            _status.TextWrapping = TextWrapping.Wrap;
            _status.Margin = new Thickness(2, 8, 2, 0);
            Grid.SetRow(_status, 1);
            left.Children.Add(_status);

            Grid.SetColumn(left, 0);
            root.Children.Add(left);

            // ── 右列：预览 + 断面 + 按钮 ──
            var right = new Grid { Margin = new Thickness(10, 0, 0, 0) };
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(175) });
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _pv = new PreviewControl();
            var pvBorder = new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = _pv,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(pvBorder, 0);
            right.Children.Add(pvBorder);

            _sec = new SectionControl();
            var secBorder = new Border
            {
                Background = UiTheme.B(Colors.White),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Child = _sec,
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(secBorder, 1);
            right.Children.Add(secBorder);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = UiKit.Btn("生成", true, 110);
            ok.Height = 32;
            ok.IsDefault = true;
            ok.Click += delegate { CloseWith("ok"); };
            var ca = UiKit.Btn("取消", false, 110);
            ca.Height = 32;
            ca.Margin = new Thickness(8, 0, 0, 0);
            ca.IsCancel = true;
            ca.Click += delegate { Action = null; DialogResult = false; };
            btns.Children.Add(ok);
            btns.Children.Add(ca);
            Grid.SetRow(btns, 2);
            right.Children.Add(btns);

            Grid.SetColumn(right, 1);
            root.Children.Add(right);

            Content = root;
            _busy = false;
        }

        private void AddMark(UniformGrid grid, string key, string label, bool val)
        {
            var cb = UiKit.Check(label, val, 122);
            cb.Checked += delegate { RefreshUi(); };
            cb.Unchecked += delegate { RefreshUi(); };
            _mk[key] = cb;
            grid.Children.Add(cb);
        }

        private static ComboBox MakeEditCombo(string[] choices, string initial)
        {
            var cb = new ComboBox
            {
                FontFamily = UiKit.Font,
                FontSize = 12.5,
                Height = 24,
                IsEditable = true,
                Background = UiTheme.B(Colors.White),
                Foreground = UiTheme.B(UiTheme.C_Text),
                BorderBrush = UiTheme.B(UiTheme.C_Border),
                ToolTip = "可从下拉选择，也可直接手动输入"
            };
            foreach (string s in choices) cb.Items.Add(s);
            cb.Text = initial;
            return cb;
        }

        private int ParseLanes(string txt)
        {
            string s = (txt ?? "").Trim();
            int iv;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out iv))
                return Math.Min(8, Math.Max(1, iv));
            double dv;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                return Math.Min(8, Math.Max(1, (int)Math.Round(dv)));
            return Math.Max(1, P.Lanes);
        }

        private double ParseLaneW(string txt)
        {
            string s = (txt ?? "").Trim();
            double dv;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out dv))
                return Math.Min(5.0, Math.Max(2.0, Math.Round(dv, 2)));
            return P.LaneW > 0.5 ? P.LaneW : 3.5;
        }

        /// <summary>下拉/手填值规范化（失焦或回车时把文字整理成合法数字并刷新）。</summary>
        private void CommitLaneText()
        {
            if (_busy || _cLanes == null || _cLaneW == null) return;
            int lanes = ParseLanes(_cLanes.Text);
            double laneW = ParseLaneW(_cLaneW.Text);
            string ls = lanes.ToString(CultureInfo.InvariantCulture);
            string ws = laneW.ToString("0.##", CultureInfo.InvariantCulture);
            _busy = true;
            if (_cLanes.Text != ls) _cLanes.Text = ls;
            if (_cLaneW.Text != ws) _cLaneW.Text = ws;
            _busy = false;
            OnLaneSetup();
        }

        private void CloseWith(string act)
        {
            CommitLaneText();
            Read();
            Action = act;
            DialogResult = true;
        }

        // ============================== 事件 ==============================
        /// <summary>旧存档（用预设的老参数）迁移到「方向 + 车道数」模式：保留原来的车行道宽与转角半径效果。</summary>
        private void MigrateOldParams()
        {
            if (P.LaneMode) return;
            double oldR = RoadConst.CornerRadius(P);   // 旧：Preset 的半径 × 全局效果系数
            P.Corner = 0;
            P.Radius = Math.Max(0.5, oldR);
            P.OneWay = false;
            if (P.Lanes < 1) P.Lanes = Geo.LanesPerSide(P.Width, P.LaneW, false);
            if (P.Lanes < 1) P.Lanes = 1;
            // 用原宽度反推每车道宽，迁移后打开窗口不改变原宽
            double lw = Math.Round(P.Width / (2.0 * P.Lanes), 2);
            P.LaneW = Math.Min(5.0, Math.Max(2.0, lw));
            P.LaneMode = true;
        }

        /// <summary>转角半径预设下拉改变：套用预设值（自定义则保留当前数值）。</summary>
        private void OnRadiusPresetChanged()
        {
            if (_busy || _cbRad == null || _nR == null) return;
            int idx = _cbRad.SelectedIndex;
            if (idx < 0) return;
            if (idx < RoadConst.RadiusPresets.Length)
            {
                _busy = true;
                _nR.Value = RoadConst.RadiusPresets[idx].Radius;
                _busy = false;
            }
            SyncCornerRowsToDefault();
            RefreshUi();
        }

        /// <summary>手动改数值：与某预设一致则选中它，否则自动切到「自定义」。</summary>
        private void OnRadiusNumChanged()
        {
            if (_busy || _cbRad == null || _nR == null) return;
            int hit = RoadConst.FindRadiusPreset(_nR.Value);
            int want = hit >= 0 ? hit : RoadConst.RadiusPresets.Length;
            if (_cbRad.SelectedIndex != want)
            {
                _busy = true;
                _cbRad.SelectedIndex = want;
                _busy = false;
            }
            SyncCornerRowsToDefault();
            RefreshUi();
        }

        // ============================== 逐个路口/折弯转角半径 ==============================
        private static Grid MakeCornerGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(126) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            return g;
        }

        private static TextBlock CornerCell(string text, int col)
        {
            var t = UiKit.Label(text, 11, true, UiTheme.C_Sub);
            Grid.SetColumn(t, col);
            return t;
        }

        /// <summary>按当前中心线列出所有「有转角」的节点：路口（交汇）与折弯（拐弯）；每个一行，可单独选预设/填数值。</summary>
        private void FillCornerTable()
        {
            if (_cornerPanel == null) return;
            _cornerPanel.Children.Clear();
            _cornerRows.Clear();
            var nodes = RoadGeo.CornerNodes(_polylines, 0.05);
            if (nodes.Count == 0)
            {
                _cornerPanel.Children.Add(UiKit.Label("（当前中心线没有路口或折弯；端点与直线段无转角）", 11, false, UiTheme.C_Sub));
                if (_pv != null) _pv.Corners = new List<PreviewControl.CornerBadge>();
                UpdateCornerInfo();
                return;
            }
            var hdr = MakeCornerGrid();
            hdr.Children.Add(CornerCell("路口 / 折弯（预览图橙色编号）", 0));
            hdr.Children.Add(CornerCell("场景预设", 1));
            hdr.Children.Add(CornerCell("半径(m)", 2));
            _cornerPanel.Children.Add(hdr);

            double global = _nR != null ? _nR.Value : P.Radius;
            int no = 0;
            var badges = new List<PreviewControl.CornerBadge>();
            foreach (var nd in nodes)
            {
                no++;
                string tag = nd.Kind + (string.IsNullOrEmpty(nd.Roads) ? "" : " " + nd.Roads);
                badges.Add(new PreviewControl.CornerBadge { NodeIndex = nd.Index, Text = no.ToString() });
                var row = new CornerRow { NodeIndex = nd.Index };
                double stored;
                if (P.NodeRadius != null && P.NodeRadius.TryGetValue(nd.Index.ToString(), out stored) && stored >= 0.3)
                {
                    row.Value = stored;
                    row.Custom = Math.Abs(stored - global) >= 0.005;
                }
                else
                {
                    row.Value = global;
                    row.Custom = false;
                }

                var g = MakeCornerGrid();
                g.Margin = new Thickness(0, 1, 0, 1);
                var lbl = UiKit.Label(string.Format(CultureInfo.InvariantCulture, "{0}. {1}", no, tag), 11);
                lbl.TextTrimming = TextTrimming.CharacterEllipsis;
                lbl.ToolTip = string.Format(CultureInfo.InvariantCulture, "预览图橙色编号 {0} · 节点 #{1} · {2}（{3:0.0}, {4:0.0}）", no, nd.Index, nd.Kind, nd.X, nd.Y);
                Grid.SetColumn(lbl, 0);
                g.Children.Add(lbl);

                var cb = new ComboBox { FontFamily = UiKit.Font, FontSize = 11, Height = 22 };
                for (int i = 0; i < RoadConst.RadiusPresets.Length; i++)
                    cb.Items.Add(string.Format(CultureInfo.InvariantCulture, "{0} R{1:0.#}",
                        RoadConst.RadiusPresets[i].Short, RoadConst.RadiusPresets[i].Radius));
                cb.Items.Add("自定义");
                int hit = RoadConst.FindRadiusPreset(row.Value);
                cb.SelectedIndex = hit >= 0 ? hit : RoadConst.RadiusPresets.Length;
                cb.SelectionChanged += delegate { OnCornerPresetChanged(row); };
                Grid.SetColumn(cb, 1);
                g.Children.Add(cb);

                var tb = new TextBox
                {
                    Text = row.Value.ToString("0.##", CultureInfo.InvariantCulture),
                    FontFamily = UiKit.Font,
                    FontSize = 11,
                    Height = 22,
                    Padding = new Thickness(2, 0, 2, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Background = UiTheme.B(Colors.White),
                    Foreground = UiTheme.B(UiTheme.C_Text),
                    BorderBrush = UiTheme.B(UiTheme.C_Border),
                    ToolTip = "直接填半径（m），0.5~50"
                };
                tb.LostFocus += delegate { CommitCornerRow(row); };
                tb.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { CommitCornerRow(row); e.Handled = true; }
                };
                Grid.SetColumn(tb, 2);
                g.Children.Add(tb);

                row.Preset = cb;
                row.Radius = tb;
                _cornerRows.Add(row);
                _cornerPanel.Children.Add(g);
            }
            if (_pv != null) _pv.Corners = badges;
            UpdateCornerInfo();
        }

        private void OnCornerPresetChanged(CornerRow row)
        {
            if (_busy || row == null || row.Preset == null) return;
            int idx = row.Preset.SelectedIndex;
            if (idx >= 0 && idx < RoadConst.RadiusPresets.Length)
            {
                double v = RoadConst.RadiusPresets[idx].Radius;
                _busy = true;
                if (row.Radius != null) row.Radius.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
                _busy = false;
                SetCornerRowValue(row, v);
            }
            // 「自定义」：保留当前数值，直接改右侧输入框即可
        }

        private void CommitCornerRow(CornerRow row)
        {
            if (_busy || row == null || row.Radius == null) return;
            double v;
            if (!double.TryParse((row.Radius.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                v = row.Value;
            v = Math.Min(50.0, Math.Max(0.5, Math.Round(v, 3)));
            SetCornerRowValue(row, v);
        }

        /// <summary>写入某行半径：等于默认值时自动归回「跟随默认」，否则视为单独覆盖。</summary>
        private void SetCornerRowValue(CornerRow row, double v)
        {
            double global = _nR != null ? _nR.Value : P.Radius;
            row.Value = v;
            row.Custom = Math.Abs(v - global) >= 0.005;
            _busy = true;
            if (row.Radius != null) row.Radius.Text = v.ToString("0.##", CultureInfo.InvariantCulture);
            if (row.Preset != null)
            {
                int hit = RoadConst.FindRadiusPreset(v);
                int want = hit >= 0 ? hit : RoadConst.RadiusPresets.Length;
                if (row.Preset.SelectedIndex != want) row.Preset.SelectedIndex = want;
            }
            _busy = false;
            RefreshUi();
        }

        /// <summary>默认半径改变时：所有「跟随默认」的行同步为新默认值（单独设置的行保留不动）。</summary>
        private void SyncCornerRowsToDefault()
        {
            if (_cornerRows == null || _cornerRows.Count == 0) return;
            double global = _nR != null ? _nR.Value : P.Radius;
            bool old = _busy;
            _busy = true;
            foreach (var row in _cornerRows)
            {
                if (row.Custom) continue;
                row.Value = global;
                if (row.Radius != null) row.Radius.Text = global.ToString("0.##", CultureInfo.InvariantCulture);
                if (row.Preset != null)
                {
                    int hit = RoadConst.FindRadiusPreset(global);
                    int want = hit >= 0 ? hit : RoadConst.RadiusPresets.Length;
                    if (row.Preset.SelectedIndex != want) row.Preset.SelectedIndex = want;
                }
            }
            _busy = old;
        }

        /// <summary>「全部跟随默认」：清掉所有单独覆盖。</summary>
        private void ResetCornerRowsToDefault()
        {
            if (_busy || _cornerRows.Count == 0) return;
            double global = _nR != null ? _nR.Value : P.Radius;
            bool old = _busy;
            _busy = true;
            foreach (var row in _cornerRows)
            {
                row.Custom = false;
                row.Value = global;
                if (row.Radius != null) row.Radius.Text = global.ToString("0.##", CultureInfo.InvariantCulture);
                if (row.Preset != null)
                {
                    int hit = RoadConst.FindRadiusPreset(global);
                    int want = hit >= 0 ? hit : RoadConst.RadiusPresets.Length;
                    if (row.Preset.SelectedIndex != want) row.Preset.SelectedIndex = want;
                }
            }
            _busy = old;
            RefreshUi();
        }

        private void UpdateCornerInfo()
        {
            if (_lCornerInfo == null) return;
            if (_cornerRows.Count == 0) { _lCornerInfo.Text = ""; return; }
            int nc = 0;
            foreach (var r in _cornerRows) if (r.Custom) nc++;
            double global = _nR != null ? _nR.Value : P.Radius;
            _lCornerInfo.Text = nc > 0
                ? string.Format(CultureInfo.InvariantCulture,
                    "共 {0} 处转角：{1} 处单独设置、{2} 处跟随默认（{3:0.##} m）。修改后右侧预览会立即更新。",
                    _cornerRows.Count, nc, _cornerRows.Count - nc, global)
                : string.Format(CultureInfo.InvariantCulture,
                    "共 {0} 处转角，全部跟随默认 {1:0.##} m；可在「场景预设」里选，或在「半径(m)」直接填数值单独覆盖。",
                    _cornerRows.Count, global);
        }

        /// <summary>方向 / 车道数 / 车道宽 改变：重算车行道总宽并同步宽度表。</summary>
        private void OnLaneSetup()
        {
            if (_busy) return;
            bool oneWay = _rbOne != null && _rbOne.IsChecked == true;
            int lanes = _cLanes != null ? ParseLanes(_cLanes.Text) : Math.Max(1, P.Lanes);
            double laneW = _cLaneW != null ? ParseLaneW(_cLaneW.Text) : (P.LaneW > 0.5 ? P.LaneW : 3.5);
            double w = laneW * lanes * (oneWay ? 1.0 : 2.0);
            _busy = true;
            if (_nW != null) _nW.Value = w;
            _busy = false;
            if (_cLock != null && _cLock.IsChecked == true)
            {
                for (int i = 0; i < Widths.Count; i++) Widths[i] = w;
                FillGrid();
            }
            RefreshUi();
        }

        private void OnWidth()
        {
            if (_busy) return;
            if (_cLock.IsChecked == true)
            {
                double w = _nW.Value;
                for (int i = 0; i < Widths.Count; i++) Widths[i] = w;
                FillGrid();
            }
            RefreshUi();
        }

        private void OnCell(int index, string txt)
        {
            double v;
            if (!double.TryParse(txt, NumberStyles.Any, CultureInfo.InvariantCulture, out v) || v < 2.0 || v > 60.0)
            {
                FillGrid();
                return;
            }
            if (_cLock.IsChecked == true)
            {
                for (int i = 0; i < Widths.Count; i++) Widths[i] = v;
                _busy = true;
                _nW.Value = v;
                _busy = false;
                FillGrid();
            }
            else if (index >= 0 && index < Widths.Count)
            {
                Widths[index] = v;
            }
            RefreshUi();
        }

        private void OnLights()
        {
            Read();
            var fields = new List<FieldDef>
            {
                new FieldDef { Key = "lights", Label = "放置路灯", Kind = "bool" },
                new FieldDef { Key = "light_gap", Label = "间距（m）", Kind = "num", Min = 2, Max = 200, Inc = 1.0 },
                new FieldDef { Key = "light_off", Label = "距路缘石外缘（m）", Kind = "num", Min = 0, Max = 20, Inc = 0.05 },
                new FieldDef { Key = "light_side", Label = "布置侧", Kind = "choice",
                    ChoiceValues = new[] { "0", "1", "2" }, ChoiceLabels = new[] { "双侧", "左侧", "右侧" } },
                new FieldDef { Key = "trees", Label = "放置行道树", Kind = "bool" },
                new FieldDef { Key = "tree_gap", Label = "间距（m）", Kind = "num", Min = 2, Max = 200, Inc = 1.0 },
                new FieldDef { Key = "tree_off", Label = "距路缘石外缘（m）", Kind = "num", Min = 0, Max = 20, Inc = 0.05 },
                new FieldDef { Key = "tree_side", Label = "布置侧", Kind = "choice",
                    ChoiceValues = new[] { "0", "1", "2" }, ChoiceLabels = new[] { "双侧", "左侧", "右侧" } }
            };
            var vals = new Dictionary<string, object>
            {
                { "lights", P.Lights }, { "light_gap", P.LightGap }, { "light_off", P.LightOff }, { "light_side", P.LightSide.ToString() },
                { "trees", P.Trees }, { "tree_gap", P.TreeGap }, { "tree_off", P.TreeOff }, { "tree_side", P.TreeSide.ToString() }
            };
            string intro = "建议：灯距 20 米，树距 6 米；灯放在人行道带内，离路缘石至少 0.3 米。\n"
                         + "生成时会让你挑一个已载入的族类型（照明设备/植物/场地/常规模型），只支持不需要主体的族。";
            var win = new FieldsWindow("路灯 / 行道树", intro, fields, vals, new System.Windows.Interop.WindowInteropHelper(this).Handle);
            if (win.ShowDialog() == true && win.Result != null)
            {
                var r = win.Result;
                P.Lights = r.ContainsKey("lights") && (bool)r["lights"];
                P.LightGap = (double)r["light_gap"];
                P.LightOff = (double)r["light_off"];
                int ls; int.TryParse(Convert.ToString(r["light_side"]), out ls); P.LightSide = ls;
                P.Trees = r.ContainsKey("trees") && (bool)r["trees"];
                P.TreeGap = (double)r["tree_gap"];
                P.TreeOff = (double)r["tree_off"];
                int ts; int.TryParse(Convert.ToString(r["tree_side"]), out ts); P.TreeSide = ts;
                _busy = true;
                if (_tgLights != null) _tgLights.IsChecked = P.Lights;
                if (_tgTrees != null) _tgTrees.IsChecked = P.Trees;
                _busy = false;
                RefreshUi();
            }
        }

        /// <summary>快捷开关：直接切换路灯 / 行道树是否布置（不必打开参数窗）。</summary>
        private void OnQuickToggle()
        {
            if (_busy) return;
            RefreshUi();
        }

        // ============================== 状态 ==============================
        private void FillGrid()
        {
            if (_rowsPanel == null) return;
            _rows = RoadGeo.RoadList(_polylines, 0.05);
            double defW = _nW != null ? _nW.Value : P.Width;
            while (Widths.Count < _rows.Count) Widths.Add(defW);
            if (Widths.Count > _rows.Count) Widths.RemoveRange(_rows.Count, Widths.Count - _rows.Count);

            _rowsPanel.Children.Clear();
            // 表头
            var hdr = MakeTableGrid();
            hdr.Children.Add(TableCell("关联道路", 0, false));
            hdr.Children.Add(TableCell("车行道宽度（m）", 1, false));
            hdr.Children.Add(TableCell("长度（m）", 2, false));
            _rowsPanel.Children.Add(hdr);

            for (int i = 0; i < _rows.Count; i++)
            {
                int idx = i;
                var row = _rows[i];
                var g = MakeTableGrid();
                g.Margin = new Thickness(0, 2, 0, 2);
                var lbl = UiKit.Label(string.Format("路网{0} - 道路{1}", row.Net, row.Index), 11.5);
                Grid.SetColumn(lbl, 0);
                g.Children.Add(lbl);

                double wv = i < Widths.Count ? Widths[i] : defW;
                var tb = new TextBox
                {
                    Text = wv.ToString("0.###", CultureInfo.InvariantCulture),
                    FontFamily = UiKit.Font,
                    FontSize = 11.5,
                    Height = 22,
                    Padding = new Thickness(3, 0, 3, 0),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Background = UiTheme.B(Colors.White),
                    BorderBrush = UiTheme.B(UiTheme.C_Border),
                    IsEnabled = !(_cLock != null && _cLock.IsChecked == true)
                };
                tb.LostFocus += delegate { OnCell(idx, tb.Text); };
                tb.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { OnCell(idx, tb.Text); e.Handled = true; }
                };
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);

                var len = UiKit.Label(row.Len.ToString("0.0", CultureInfo.InvariantCulture), 11.5, false, UiTheme.C_Sub);
                Grid.SetColumn(len, 2);
                g.Children.Add(len);

                _rowsPanel.Children.Add(g);
            }
            if (_rows.Count == 0)
            {
                _rowsPanel.Children.Add(UiKit.Label("（还没有中心线）", 11.5, false, UiTheme.C_Sub));
            }
        }

        private static Grid MakeTableGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.75, GridUnitType.Star) });
            return g;
        }

        private static TextBlock TableCell(string text, int col, bool bold)
        {
            var t = UiKit.Label(text, 11.5, true, UiTheme.C_Sub);
            Grid.SetColumn(t, col);
            return t;
        }

        private void Read()
        {
            if (_nW == null) return;
            P.Preset = 2;   // 旧预设已废弃，仅保留字段兼容
            P.LaneMode = true;
            P.OneWay = _rbOne != null && _rbOne.IsChecked == true;
            P.OneWayReverse = _rbDirRev != null && _rbDirRev.IsChecked == true;
            P.Lanes = _cLanes != null ? ParseLanes(_cLanes.Text) : Math.Max(1, P.Lanes);
            P.LaneW = _cLaneW != null ? ParseLaneW(_cLaneW.Text) : P.LaneW;
            P.Width = _nW.Value;
            P.LockSame = _cLock.IsChecked == true;
            P.Curb = _cCurb.IsChecked == true;
            P.Walk = _cWalk.IsChecked == true;
            P.WalkW = _nWalk.Value;
            P.Corner = 0;   // 直接使用下方转角半径，不再乘全局效果系数
            P.Radius = _nR.Value;
            var nr = new Dictionary<string, double>();
            if (_cornerRows != null)
            {
                foreach (var cr in _cornerRows)
                {
                    if (cr.Custom && Math.Abs(cr.Value - P.Radius) >= 0.005)
                        nr[cr.NodeIndex.ToString()] = Math.Round(cr.Value, 3);
                }
            }
            P.NodeRadius = nr;
            P.Base = _cBase.IsChecked == true;
            P.BaseT = _nBase.Value;
            P.PaveT = _nPave.Value;
            P.Elev = _nElev.Value;
            P.Marks = _cMarks.IsChecked == true;
            P.MCenter = _mk["m_center"].IsChecked == true;
            P.MEdge = _mk["m_edge"].IsChecked == true;
            P.MLane = _mk["m_lane"].IsChecked == true;
            P.MStop = _mk["m_stop"].IsChecked == true;
            P.MZebra = _mk["m_zebra"].IsChecked == true;
            P.MArrow = _mk["m_arrow"].IsChecked == true;
            P.ArrowGap = _nArrow.Value;
            P.ArrowRange = _nArrowRange != null ? _nArrowRange.Value : P.ArrowRange;
            P.DeleteLines = _cDel.IsChecked == true;
            if (_tgLights != null) P.Lights = _tgLights.IsChecked == true;
            if (_tgTrees != null) P.Trees = _tgTrees.IsChecked == true;
            while (Widths.Count < _rows.Count) Widths.Add(P.Width);
            if (Widths.Count > _rows.Count) Widths.RemoveRange(_rows.Count, Widths.Count - _rows.Count);
        }

        private void RefreshUi()
        {
            if (_busy) return;
            Read();

            if (_oneRow != null) _oneRow.Visibility = P.OneWay ? Visibility.Visible : Visibility.Collapsed;
            if (_nR != null) _nR.IsEnabled = true;
            if (_lRadHint != null)
            {
                int ri = _cbRad != null ? _cbRad.SelectedIndex : -1;
                if (ri >= 0 && ri < RoadConst.RadiusPresets.Length)
                    _lRadHint.Text = "参考：" + RoadConst.RadiusPresets[ri].Note;
                else
                    _lRadHint.Text = "自定义：直接填数值。参考 小区 6 m / 园区 9 m / 支路 12 m / 次干路 15 m / 主干路 20 m。";
            }
            if (_nWalk != null) _nWalk.IsEnabled = P.Walk;
            foreach (var c in _mk.Values) c.IsEnabled = P.Marks;

            if (_lLanes != null)
            {
                double lw = P.LaneW > 0.5 ? P.LaneW : 3.5;
                int n = Geo.LanesPerSide(P.Width, lw, P.OneWay);   // 双向=每向车道数；单向=总车道数
                double actual = P.OneWay ? P.Width / n : P.Width / 2.0 / n;
                if (P.OneWay)
                    _lLanes.Text = string.Format(CultureInfo.InvariantCulture,
                        "单向 {0} 车道 × {1:0.##} m = 车行道宽 {2:0.###} m",
                        n, actual, P.Width);
                else
                    _lLanes.Text = string.Format(CultureInfo.InvariantCulture,
                        "双向 {0} 车道（每向 {1} 车道 × {2:0.##} m）= 车行道宽 {3:0.###} m",
                        n * 2, n, actual, P.Width);
            }
            if (_lTot != null)
            {
                int nCustomRad = 0;
                foreach (var cr in _cornerRows) if (cr.Custom) nCustomRad++;
                _lTot.Text = string.Format(CultureInfo.InvariantCulture, "道路总占宽：{0:0.0} m　　默认转角半径：{1:0.0} m{2}",
                    RoadConst.TotalWidth(P), RoadConst.CornerRadius(P),
                    nCustomRad > 0 ? "（" + nCustomRad + " 处单独设置）" : "");
            }
            UpdateCornerInfo();
            if (_lLights != null)
                _lLights.Text = string.Format(CultureInfo.InvariantCulture, "路灯：{0}　　行道树：{1}",
                    P.Lights ? P.LightGap.ToString("0.###", CultureInfo.InvariantCulture) + " m" : "关闭",
                    P.Trees ? P.TreeGap.ToString("0.###", CultureInfo.InvariantCulture) + " m" : "关闭");

            // 表里已有行的可编辑状态跟随「锁定同宽」
            if (_rowsPanel != null)
            {
                bool locked = _cLock != null && _cLock.IsChecked == true;
                foreach (var ch in _rowsPanel.Children)
                {
                    var g = ch as Grid;
                    if (g == null) continue;
                    foreach (var cell in g.Children)
                    {
                        var tb = cell as TextBox;
                        if (tb != null) tb.IsEnabled = !locked;
                    }
                }
            }

            RoadPlan plan = null;
            string msg = "";
            if (_polylines.Count > 0)
            {
                try { plan = RoadGeo.PlanRoad(_polylines, Widths, P, 0.05); }
                catch (Exception ex) { msg = "预览计算失败：" + ex.Message; }
            }
            if (_pv != null) { _pv.Plan = plan; _pv.InvalidateVisual(); }
            if (_sec != null) { _sec.P = P.Clone(); _sec.InvalidateVisual(); }

            if (plan != null)
            {
                msg = string.Format(CultureInfo.InvariantCulture,
                    "{0} 组路网，{1} 条道路，{2} 个路口\n预览已校验，按「生成」写入模型（一个事务，可撤销）\n标线 {3} 块{4}",
                    plan.StatNetworks, plan.StatRoads, plan.StatJunctions, plan.Marks.Count,
                    plan.Lights.Count > 0 ? "，路灯 " + plan.Lights.Count + " 处" : "");
            }
            else if (string.IsNullOrEmpty(msg))
            {
                msg = "还没有中心线。";
            }
            if (_status != null) _status.Text = msg;
        }
    }
}
