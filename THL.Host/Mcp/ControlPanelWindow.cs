#nullable disable
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp
{
    internal class ControlPanelWindow : Window
    {
        private readonly McpBridgeServer _server;
        private readonly RevitDispatcher _dispatcher;
        private readonly string _revitYear;
        private readonly long _seqAtOpen;
        private readonly DispatcherTimer _refreshTimer;
        private DispatcherTimer _autoCloseTimer;
        private bool _autoClosing;

        private Border _connBanner;
        private TextBlock _tbConnBanner;
        private TextBlock _tbStatus;
        private TextBlock _tbToast;
        private ComboBox _cbPerm;
        private CheckBox _chkAutoClose;
        private Button _btnToggle;
        private TextBox _tbConfig;

        public ControlPanelWindow(McpBridgeServer server, RevitDispatcher dispatcher, string revitYear)
        {
            _server = server;
            _dispatcher = dispatcher;
            _revitYear = revitYear;
            _seqAtOpen = _server != null ? _server.ClientActivitySeq : 0;

            Title = "天河落 AI 端口 (Revit 全量 MCP)";
            Width = 620;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanMinimize;
            Background = new SolidColorBrush(Color.FromRgb(246, 248, 251));
            FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei");

            Content = BuildLayout();
            RefreshUi();

            if (_server != null)
                _server.OnClientActivity += OnServerClientActivity;

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _refreshTimer.Tick += (s, e) => RefreshStatusOnly();
            _refreshTimer.Start();

            Closed += OnWindowClosed;
        }

        private void OnWindowClosed(object sender, EventArgs e)
        {
            try
            {
                if (_server != null) _server.OnClientActivity -= OnServerClientActivity;
                _refreshTimer?.Stop();
                _autoCloseTimer?.Stop();
            }
            catch { }
        }

        private void OnServerClientActivity(string method)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RefreshStatusOnly();
                    if (!_autoClosing && _chkAutoClose != null && _chkAutoClose.IsChecked == true &&
                        _server != null && _server.ClientActivitySeq > _seqAtOpen)
                    {
                        TriggerAutoClose(method);
                    }
                }));
            }
            catch { }
        }

        private void TriggerAutoClose(string method)
        {
            _autoClosing = true;
            _connBanner.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
            _connBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
            _tbConnBanner.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
            _tbConnBanner.Text = $"● AI 已连接！（{method}）正在自动关闭端口窗口，现在可直接操作模型…";
            _tbToast.Text = "✓ AI 已连接，窗口即将自动关闭";

            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _autoCloseTimer.Tick += (s, e) =>
            {
                _autoCloseTimer.Stop();
                try { Close(); } catch { }
            };
            _autoCloseTimer.Start();
        }

        private UIElement BuildLayout()
        {
            var root = new StackPanel { Margin = new Thickness(20) };

            root.Children.Add(new TextBlock
            {
                Text = "天河落 AI 端口（全量 Revit MCP）",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 41, 66))
            });
            root.Children.Add(new TextBlock
            {
                Text = "支持 WorkBuddy / Claude / ChatGPT / DeepSeek / Antigravity / Cursor 统一接入（非模态，不阻塞 Revit 操作）",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(82, 101, 122)),
                Margin = new Thickness(0, 4, 0, 12)
            });

            // Connection status banner
            _connBanner = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(239, 246, 255)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 10)
            };
            _tbConnBanner = new TextBlock
            {
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216))
            };
            _connBanner.Child = _tbConnBanner;
            root.Children.Add(_connBanner);

            // Status card
            var statusBorder = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var spStatus = new StackPanel();
            _tbStatus = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59)) };
            spStatus.Children.Add(_tbStatus);

            var rowCtrl = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            _btnToggle = new Button { Height = 30, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 12, 0), Cursor = System.Windows.Input.Cursors.Hand };
            _btnToggle.Click += OnToggleServer;
            rowCtrl.Children.Add(_btnToggle);

            rowCtrl.Children.Add(new TextBlock { Text = "权限级别：", VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 });
            _cbPerm = new ComboBox { Width = 240, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
            _cbPerm.Items.Add("只读模式 (ReadOnly - 仅查询与导图)");
            _cbPerm.Items.Add("读写模式 (ReadWrite - 建模/改参/出图)");
            _cbPerm.Items.Add("全权限模式 (Full - 含任意 Python 脚本，慎用)");
            _cbPerm.SelectedIndex = (int)_dispatcher.Permission;
            _cbPerm.SelectionChanged += OnPermChanged;
            rowCtrl.Children.Add(_cbPerm);

            spStatus.Children.Add(rowCtrl);

            _chkAutoClose = new CheckBox
            {
                Content = "AI 连接成功后自动关闭此窗口（可随时点「AI 端口」重新打开）",
                IsChecked = true,
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromRgb(71, 85, 105)),
                Margin = new Thickness(0, 10, 0, 0)
            };
            spStatus.Children.Add(_chkAutoClose);

            statusBorder.Child = spStatus;
            root.Children.Add(statusBorder);

            // Config & AI Prompt preview
            root.Children.Add(new TextBlock
            {
                Text = "一键复制给 AI（含 MCP 配置 + 使用提示词，直接发给 WorkBuddy / Claude / DeepSeek / ChatGPT / Antigravity 即可开始调试）：",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(51, 65, 85)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6)
            });

            _tbConfig = new TextBox
            {
                IsReadOnly = true,
                Height = 195,
                FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(8),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1),
                Text = BuildAiHandoffPrompt()
            };
            root.Children.Add(_tbConfig);

            var bottomGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            _tbToast = new TextBlock
            {
                Text = "",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(22, 163, 74))
            };
            bottomGrid.Children.Add(_tbToast);

            var rowBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var btnCopyJson = new Button
            {
                Content = "仅复制 JSON",
                Height = 32,
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 8, 0),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btnCopyJson.Click += (s, e) =>
            {
                _tbToast.Text = ClipboardUtil.TrySet(BuildMcpConfigSnippet())
                    ? "✓ 已复制纯 JSON 配置" : "剪贴板被别的程序占用，没复制上，请再点一次";
            };

            var btnCopyPrompt = new Button
            {
                Content = "一键复制给 AI（配置 + 提示词）",
                Height = 32,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(0, 0, 8, 0),
                Background = new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                FontWeight = FontWeights.SemiBold,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btnCopyPrompt.Click += (s, e) =>
            {
                string prompt = BuildAiHandoffPrompt();
                _tbConfig.Text = prompt;
                _tbToast.Text = ClipboardUtil.TrySet(prompt)
                    ? "✓ 已复制完整提示词，粘贴给 AI 连上后窗口将自动关闭"
                    : "剪贴板被别的程序占用，没复制上；可在文字框里 Ctrl+A、Ctrl+C";
            };
            var btnClose = new Button { Content = "关闭", Width = 72, Height = 32, Cursor = System.Windows.Input.Cursors.Hand };
            btnClose.Click += (s, e) => Close();
            rowBtns.Children.Add(btnCopyJson);
            rowBtns.Children.Add(btnCopyPrompt);
            rowBtns.Children.Add(btnClose);
            bottomGrid.Children.Add(rowBtns);
            root.Children.Add(bottomGrid);

            return root;
        }

        private string BuildAiHandoffPrompt()
        {
            string jsonCfg = BuildMcpConfigSnippet();
            string serverScript = FindServerScriptPath();
            string exe = McpExe.Path();
            return
                (_server.IsRunning ? "" : "【AI 端口尚未启动：请先点上方「启动 AI 端口」】\r\n\r\n") +
                "我已在本地 Revit " + _revitYear + " 中开启了「天河落 AI 端口（全量 Revit + CAD MCP）」，当前文档为「" + (_server.CurrentDocTitle ?? "") + "」，监听本地端口 127.0.0.1:" + _server.Port + "（权限：" + _dispatcher.Permission + "）。\r\n\r\n" +
                "请先接入或调用下方 MCP 服务（thl-revit-omni，支持模型全要素读写、族/参数/视图/图纸/明细表/导图复核、天河落插件联动以及 revit_run_python 全权限脚本" + (exe == null ? "、CAD 翻模" : "；脚本传 dry_run 可试运行并看改前改后的图") + "）：\r\n\r\n" +
                "```json\r\n" + jsonCfg + "\r\n```\r\n\r\n" +
                (exe != null ? "（不需要 Python。CAD 图纸解析的 cad_* 工具要用 Python 版：装 Python 3.10+，MCP 命令改为 python，参数为 \"" + serverScript + "\"。）\r\n" : "") +
                "（Python 版首次使用执行一次：`python -m pip install -r \"" + Path.Combine(Path.GetDirectoryName(serverScript) ?? "", "requirements.txt") + "\"`。）\r\n" +
                "（如使用 HTTP/远程客户端，请先运行 `python \"" + serverScript + "\" --http --port 18080` 并连接 `http://127.0.0.1:18080/mcp`。）\r\n\r\n" +
                "调试与使用规则（请严格遵守）：\r\n" +
                "1. 接入后先调用 `revit_get_project_overview` 和 `revit_model_statistics` 验证连通性并汇报当前项目概况；\r\n" +
                "2. 所有长度、标高、坐标参数统一使用毫米（mm）；\r\n" +
                "3. 严禁调用任何会阻塞界面的弹窗（禁止 TaskDialog.Show / forms.alert / MessageBox），所有结果一律通过返回值 JSON 输出；\r\n" +
                "4. 返回结果里如有 revitWarnings，必须原样转告我；\r\n" +
                "5. 查图纸请默认用 `revit_list_sheets(include_viewport_centers=False)` 避免大模型全图重建；修改模型尽量保持单事务可 Ctrl+Z 撤销。";
        }

        private string BuildMcpConfigSnippet()
        {
            string exe = McpExe.Path();
            var server = exe != null
                ? new JObject { ["command"] = exe, ["args"] = new JArray() }
                : new JObject { ["command"] = "python", ["args"] = new JArray(FindServerScriptPath()) };
            var cfg = new JObject
            {
                ["mcpServers"] = new JObject
                {
                    ["thl-revit-omni"] = server
                }
            };
            return cfg.ToString(Formatting.Indented);
        }

        /// <summary>MCP 服务端脚本随宿主一起安装在宿主目录的 mcp-server 子目录（宿主更新时一起更新）。</summary>
        private static string FindServerScriptPath()
        {
            string hostDir = Path.GetDirectoryName(typeof(ControlPanelWindow).Assembly.Location) ?? "";
            return Path.Combine(hostDir, "mcp-server", "thl_mcp_server.py");
        }

        private void OnToggleServer(object sender, RoutedEventArgs e)
        {
            if (_server.IsRunning) _server.Stop();
            else _server.Start();
            RefreshUi();
        }

        private void OnPermChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_cbPerm.SelectedIndex >= 0)
            {
                _dispatcher.Permission = (PermissionMode)_cbPerm.SelectedIndex;
                if (_server.IsRunning) _server.RegisterInstance();
                RefreshUi();
            }
        }

        private void RefreshStatusOnly()
        {
            if (_server == null) return;
            string st = _server.IsRunning
                ? $"运行中（本地端口 127.0.0.1:{_server.Port}）"
                : "已停止";
            _tbStatus.Text = $"端口服务：{st}\nRevit 版本：Revit {_revitYear} ｜ 当前文档：{_server.CurrentDocTitle}\n权限：{_dispatcher.Permission} ｜ 已处理指令：{_dispatcher.TotalRequests} 次（最近：{_dispatcher.LastCommand}）";

            if (!_autoClosing)
            {
                if (!_server.IsRunning)
                {
                    _connBanner.Background = new SolidColorBrush(Color.FromRgb(254, 242, 242));
                    _connBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(252, 165, 165));
                    _tbConnBanner.Foreground = new SolidColorBrush(Color.FromRgb(185, 28, 28));
                    _tbConnBanner.Text = "● AI 端口已停止（请点击下方「启动 AI 端口」恢复连接）";
                }
                else if (_server.IsAiConnected)
                {
                    _connBanner.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
                    _connBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                    _tbConnBanner.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
                    _tbConnBanner.Text = $"● AI 已连接（最近通信：{_server.LastActivitySummary}，累计执行 {_dispatcher.TotalRequests} 次）";
                }
                else
                {
                    _connBanner.Background = new SolidColorBrush(Color.FromRgb(239, 246, 255));
                    _connBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(147, 197, 253));
                    _tbConnBanner.Foreground = new SolidColorBrush(Color.FromRgb(29, 78, 216));
                    _tbConnBanner.Text = "○ 等待 AI 接入…（复制下方提示词发给 AI，连上后将显示「已连接」并自动关闭本窗口）";
                }
            }
        }

        private void RefreshUi()
        {
            RefreshStatusOnly();
            _btnToggle.Content = _server.IsRunning ? "停止 AI 端口" : "启动 AI 端口";
            _btnToggle.Background = _server.IsRunning
                ? new SolidColorBrush(Color.FromRgb(254, 242, 242))
                : new SolidColorBrush(Color.FromRgb(236, 253, 245));
            if (_tbConfig != null) _tbConfig.Text = BuildAiHandoffPrompt();
        }
    }
}
