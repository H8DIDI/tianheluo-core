#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp
{
    internal class McpBridgeServer
    {
        private readonly RevitDispatcher _dispatcher;
        private readonly string _revitYear;
        private TcpListener _listener;
        private CancellationTokenSource _cts;
        private static readonly object _regLock = new object();
        private long _clientActivitySeq;

        public int Port { get; private set; }
        /// <summary>每次启动随机生成的连接令牌：只写进当前用户的 %AppData%\Tianheluo\mcp-instances.json，
        /// 每条请求都必须带上（"token" 字段），本机其它用户/程序不知道令牌就连不上。</summary>
        public string Token { get; private set; } = "";
        public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;
        public string CurrentDocTitle { get; set; } = "(未打开文档)";
        public long ClientActivitySeq => Interlocked.Read(ref _clientActivitySeq);
        public DateTime? LastClientActivityUtc { get; private set; }
        public string LastActivitySummary { get; private set; } = "等待 AI 接入";
        public bool IsAiConnected => LastClientActivityUtc.HasValue && (DateTime.UtcNow - LastClientActivityUtc.Value).TotalMinutes < 10;
        public event Action<string> OnClientActivity;

        private void RecordClientActivity(string method)
        {
            Interlocked.Increment(ref _clientActivitySeq);
            LastClientActivityUtc = DateTime.UtcNow;
            LastActivitySummary = $"{DateTime.Now:HH:mm:ss} {method}";
            try { OnClientActivity?.Invoke(method); } catch { }
        }

        public McpBridgeServer(RevitDispatcher dispatcher, string revitYear)
        {
            _dispatcher = dispatcher;
            _revitYear = revitYear;
        }

        public void Start(int preferredPort = 0)
        {
            if (IsRunning) return;
            _cts = new CancellationTokenSource();
            var rnd = new byte[24];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(rnd);
            Token = BitConverter.ToString(rnd).Replace("-", "").ToLowerInvariant();

            int startPort = preferredPort > 0 ? preferredPort : 18500;
            TcpListener bound = null;
            for (int p = startPort; p < startPort + 100; p++)
            {
                try
                {
                    var tl = new TcpListener(IPAddress.Loopback, p);
                    tl.Start();
                    bound = tl;
                    Port = p;
                    break;
                }
                catch
                {
                    // Port busy, try next
                }
            }
            if (bound == null)
                throw new InvalidOperationException("无法绑定本地 MCP 端口（18500-18599 均被占用）。");

            _listener = bound;
            RegisterInstance();
            Task.Run(() => AcceptLoopAsync(_cts.Token));
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            _listener = null;
            UnregisterInstance();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    _ = Task.Run(() => HandleClientAsync(client, ct));
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    if (ct.IsCancellationRequested) break;
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, new UTF8Encoding(false), false, 65536, true))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 65536, true) { AutoFlush = true })
            {
                while (!ct.IsCancellationRequested && client.Connected)
                {
                    string line;
                    try
                    {
                        line = await reader.ReadLineAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                    if (line == null) break;
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    JObject response;
                    try
                    {
                        var req = JObject.Parse(line);
                        var id = req["id"];
                        string method = req.Value<string>("method") ?? "";
                        var prms = req["params"] as JObject ?? new JObject();
                        StripNulls(prms);   // Python 端可选参数传 None 会变成 JSON null：去掉，等同于没传

                        if (!TokenMatches(req.Value<string>("token")))
                        {
                            response = RevitDispatcher.MakeError(-32004, "令牌不对：请从 %AppData%\\Tianheluo\\mcp-instances.json 读取当前端口的 token（天河落 AI 端口每次启动都会换新令牌）。");
                            response["id"] = id;
                        }
                        else if (method == "ping")
                        {
                            RecordClientActivity("ping (已握手)");
                            response = new JObject
                            {
                                ["id"] = id,
                                ["ok"] = true,
                                ["result"] = new JObject
                                {
                                    ["status"] = "alive",
                                    ["revitYear"] = _revitYear,
                                    ["pid"] = Process.GetCurrentProcess().Id,
                                    ["port"] = Port,
                                    ["permission"] = _dispatcher.Permission.ToString(),
                                    ["docTitle"] = CurrentDocTitle
                                }
                            };
                        }
                        else
                        {
                            RecordClientActivity(method);
                            int timeoutMs = prms.Value<int?>("_timeout_ms") ?? 120000;
                            var execRes = await _dispatcher.EnqueueAsync(method, prms, timeoutMs).ConfigureAwait(false);
                            execRes["id"] = id;
                            response = execRes;
                        }
                    }
                    catch (Exception ex)
                    {
                        response = RevitDispatcher.MakeError(-32700, "JSON-RPC parse error: " + ex.Message);
                    }

                    try
                    {
                        await writer.WriteLineAsync(response.ToString(Formatting.None)).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }

        static void StripNulls(JToken tok)
        {
            if (tok is JObject o)
            {
                foreach (var prop in o.Properties().ToList())
                {
                    if (prop.Value.Type == JTokenType.Null) prop.Remove();
                    else StripNulls(prop.Value);
                }
            }
            else if (tok is JArray a)
            {
                foreach (var it in a) StripNulls(it);
            }
        }

                bool TokenMatches(string given)
        {
            if (string.IsNullOrEmpty(Token) || given == null || given.Length != Token.Length) return false;
            int diff = 0;
            for (int i = 0; i < Token.Length; i++) diff |= Token[i] ^ given[i];
            return diff == 0;
        }

        public void RegisterInstance()
        {
            if (!IsRunning) return;
            lock (_regLock)
            {
                try
                {
                    string path = Compat.GetThlRegistryFile();
                    var map = ReadRegistrySafe(path);
                    int pid = Process.GetCurrentProcess().Id;

                    // Prune dead processes
                    var alive = new JObject();
                    foreach (var prop in map.Properties())
                    {
                        if (int.TryParse(prop.Name, out int oldPid) && IsProcessAlive(oldPid))
                            alive[prop.Name] = prop.Value;
                    }

                    alive[pid.ToString()] = new JObject
                    {
                        ["pid"] = pid,
                        ["port"] = Port,
                        ["token"] = Token,
                        ["revitYear"] = _revitYear,
                        ["docTitle"] = CurrentDocTitle ?? "",
                        ["permission"] = _dispatcher.Permission.ToString(),
                        ["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
                    };
                    File.WriteAllText(path, alive.ToString(Formatting.Indented), new UTF8Encoding(false));
                }
                catch { }
            }
        }

        public void UnregisterInstance()
        {
            lock (_regLock)
            {
                try
                {
                    string path = Compat.GetThlRegistryFile();
                    if (!File.Exists(path)) return;
                    var map = ReadRegistrySafe(path);
                    int pid = Process.GetCurrentProcess().Id;
                    map.Remove(pid.ToString());
                    File.WriteAllText(path, map.ToString(Formatting.Indented), new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private static JObject ReadRegistrySafe(string path)
        {
            if (!File.Exists(path)) return new JObject();
            try { return JObject.Parse(File.ReadAllText(path, Encoding.UTF8)); }
            catch { return new JObject(); }
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                var p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}
