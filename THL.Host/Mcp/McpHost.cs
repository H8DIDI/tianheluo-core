#nullable disable
using System;
using System.Diagnostics;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace THL.Host.Mcp
{
    /// <summary>
    /// 天河落 AI 端口（MCP 桥）：宿主启动时只做准备（建 ExternalEvent、挂文档事件），
    /// 不开端口；用户在「AI 端口」窗口里点「启动」才在 127.0.0.1 上监听。默认全权限（用户可改只读并会被记住），连接要带随机令牌。
    /// </summary>
    internal static class McpHost
    {
        internal static McpBridgeServer Server { get; private set; }
        internal static RevitDispatcher Dispatcher { get; private set; }
        internal static string RevitYear { get; private set; } = "";

        public static void Init(UIControlledApplication app)
        {
            // 以前单独装过「天河落 AI 端口」（THL.Mcp.addin）：两个端口会抢同一个实例登记，这里让位并提示重装
            var hostDir = System.IO.Path.GetDirectoryName(typeof(McpHost).Assembly.Location) ?? "";
            var legacy = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(hostDir) ?? "", "THL.Mcp.addin");
            if (System.IO.File.Exists(legacy))
                throw new InvalidOperationException("检测到旧版独立的 AI 端口插件（" + legacy + "），内置 AI 端口不启用；用最新 THL-Setup.exe 覆盖安装即可自动清理旧版。");
            RevitYear = app.ControlledApplication.VersionNumber;
            Dispatcher = new RevitDispatcher();
            Dispatcher.Initialize();
            Server = new McpBridgeServer(Dispatcher, RevitYear);
            McpExe.Refresh();
            app.ViewActivated += OnViewActivated;
            app.Idling += OnIdling;
            app.ControlledApplication.DocumentOpened += OnDocOpened;
            app.ControlledApplication.DocumentClosed += OnDocClosed;
        }

        public static void Shutdown()
        {
            try { Server?.Stop(); } catch { }
        }

        /// <summary>兜底：ExternalEvent 偶尔没把 Revit 叫起来时，Revit 一空闲就把排着的指令做掉。队列空时什么都不做。</summary>
        static void OnIdling(object sender, IdlingEventArgs e)
        {
            try
            {
                if (Dispatcher != null && Dispatcher.HasPending && sender is UIApplication app) Dispatcher.Execute(app);
            }
            catch { }
        }

        static void OnViewActivated(object sender, ViewActivatedEventArgs e)
        {
            try
            {
                if (Server == null || e?.CurrentActiveView?.Document == null) return;
                Server.CurrentDocTitle = e.CurrentActiveView.Document.Title;
                if (Server.IsRunning) Server.RegisterInstance();
            }
            catch { }
        }

        static void OnDocOpened(object sender, DocumentOpenedEventArgs e)
        {
            try
            {
                if (Server == null || e?.Document == null) return;
                Server.CurrentDocTitle = e.Document.Title;
                if (Server.IsRunning) Server.RegisterInstance();
            }
            catch { }
        }

        static void OnDocClosed(object sender, DocumentClosedEventArgs e)
        {
            try { if (Server != null && Server.IsRunning) Server.RegisterInstance(); } catch { }
        }
    }

    /// <summary>插件中心里「AI 端口详细设置」打开的非模态控制窗口（不阻塞 Revit）。</summary>
    [Transaction(TransactionMode.Manual)]
    public class OpenAiPortCommand : IExternalCommand
    {
        private static ControlPanelWindow _activeWindow;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            if (McpHost.Server == null) { message = "AI 端口未初始化（宿主启动时出错，详见 startup.log）。"; return Result.Failed; }
            var doc = commandData?.Application?.ActiveUIDocument?.Document;
            if (doc != null)
            {
                McpHost.Server.CurrentDocTitle = doc.Title;
                if (McpHost.Server.IsRunning) McpHost.Server.RegisterInstance();
            }

            if (_activeWindow != null && _activeWindow.IsLoaded)
            {
                if (_activeWindow.WindowState == System.Windows.WindowState.Minimized)
                    _activeWindow.WindowState = System.Windows.WindowState.Normal;
                _activeWindow.Activate();
                return Result.Succeeded;
            }

            var win = new ControlPanelWindow(McpHost.Server, McpHost.Dispatcher, McpHost.RevitYear);
            try
            {
                IntPtr revitHwnd = Process.GetCurrentProcess().MainWindowHandle;
                if (revitHwnd != IntPtr.Zero) new WindowInteropHelper(win).Owner = revitHwnd;
            }
            catch { }

            _activeWindow = win;
            win.Closed += (s, e) => { if (ReferenceEquals(_activeWindow, win)) _activeWindow = null; };
            win.Show();
            return Result.Succeeded;
        }
    }
}
