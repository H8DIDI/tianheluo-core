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
        public PermissionMode Permission { get; set; } = PermissionMode.ReadOnly;   // 默认只读，用户在面板里手动放开
        public long TotalRequests;
        public string LastCommand { get; private set; } = "等待连接";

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
                item.Tcs.TrySetResult(MakeError(-32001, "Revit 主线程执行超时（请检查 Revit 是否有未关闭的模态弹窗）"));
            });
            return item.Tcs.Task;
        }

        public void Execute(UIApplication app)
        {
            while (_queue.TryDequeue(out var item))
            {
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
