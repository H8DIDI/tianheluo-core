#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using THL.Host.Mcp.Handlers;

namespace THL.Host.Mcp
{
    public enum PermissionMode
    {
        ReadOnly = 0,
        ReadWrite = 1,
        Full = 2
    }

    internal class McpRequestItem
    {
        public string Method { get; set; }
        public JObject Params { get; set; }
        public TaskCompletionSource<JObject> Tcs { get; set; }
    }

    internal class RevitDispatcher : IExternalEventHandler
    {
        private readonly ConcurrentQueue<McpRequestItem> _queue = new ConcurrentQueue<McpRequestItem>();
        private ExternalEvent _externalEvent;
        /// <summary>默认全权限（开箱即用）；用户在 AI 端口窗口里改成只读/读写后会记住（%AppData%\Tianheluo\mcp-settings.json，所有 Revit 年份共用）。</summary>
        public PermissionMode Permission
        {
            get => _permission;
            set { _permission = value; SavePermission(value); }
        }
        private PermissionMode _permission = LoadPermission();

        static string SettingsFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tianheluo", "mcp-settings.json");

        static PermissionMode LoadPermission()
        {
            try
            {
                if (System.IO.File.Exists(SettingsFile))
                {
                    var s = JObject.Parse(System.IO.File.ReadAllText(SettingsFile)).Value<string>("permission");
                    if (Enum.TryParse(s, out PermissionMode m) && Enum.IsDefined(typeof(PermissionMode), m)) return m;
                }
            }
            catch { }
            return PermissionMode.Full;
        }

        static void SavePermission(PermissionMode m)
        {
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile));
                System.IO.File.WriteAllText(SettingsFile, new JObject { ["permission"] = m.ToString() }.ToString());
            }
            catch { }
        }
        public long TotalRequests;
        public string LastCommand { get; private set; } = "等待连接";

        public bool HasPending => !_queue.IsEmpty;

        public void Initialize()
        {
            _externalEvent = ExternalEvent.Create(this);
        }

        public Task<JObject> EnqueueAsync(string method, JObject parameters, int timeoutMs = 120000)
        {
            var item = new McpRequestItem
            {
                Method = method,
                Params = parameters ?? new JObject(),
                Tcs = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            _queue.Enqueue(item);
            try
            {
                _externalEvent?.Raise();
            }
            catch (Exception ex)
            {
                item.Tcs.TrySetResult(MakeError(-32603, "ExternalEvent.Raise failed: " + ex.Message));
            }

            var cts = new CancellationTokenSource(timeoutMs);
            cts.Token.Register(() =>
            {
                item.Tcs.TrySetResult(MakeError(-32001, "Revit 主线程执行超时（请检查 Revit 是否有未关闭的模态弹窗）。还没开始执行的指令已作废；如果当时正在执行，可能仍会完成，重试前请先查询模型确认。"));
            });
            item.Tcs.Task.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);
            return item.Tcs.Task;
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var item))
            {
                // 已经向 AI 报过超时的请求不能再执行：AI 往往已经重试，再跑一次会重复建构件
                if (item.Tcs.Task.IsCompleted) continue;
                Interlocked.Increment(ref TotalRequests);
                LastCommand = $"{DateTime.Now:HH:mm:ss} {item.Method}";
                Compat.Warnings = new List<string>();
                try
                {
                    var result = CommandRouter.Dispatch(app, item.Method, item.Params, Permission);
                    var resp = new JObject
                    {
                        ["ok"] = true,
                        ["result"] = result
                    };
                    // 写入事务里被静默处理的 Revit 警告：原文交给 AI，由它告诉用户
                    if (Compat.Warnings.Count > 0) resp["revitWarnings"] = new JArray(Compat.Warnings.Distinct().ToArray());
                    item.Tcs.TrySetResult(resp);
                }
                catch (UnauthorizedAccessException uex)
                {
                    item.Tcs.TrySetResult(MakeError(-32003, uex.Message));
                }
                catch (Exception ex)
                {
                    item.Tcs.TrySetResult(MakeError(-32000, ex.Message + (ex.InnerException != null ? " | " + ex.InnerException.Message : "")));
                }
            }
            // 并发请求：正好在循环结束时进队的那条，它的 Raise 可能被当成「已在排队」而不再触发，这里补一次
            if (!_queue.IsEmpty) _externalEvent?.Raise();
        }

        public string GetName() => "THL.Mcp.RevitDispatcher";

        public static JObject MakeError(int code, string message)
        {
            return new JObject
            {
                ["ok"] = false,
                ["error"] = new JObject
                {
                    ["code"] = code,
                    ["message"] = message ?? "Unknown error"
                }
            };
        }
    }
}
