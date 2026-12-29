#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using IronPython.Hosting;
using Microsoft.Scripting.Hosting;
using Newtonsoft.Json.Linq;

namespace THL.Host.Mcp.Handlers
{
    /// <summary>AI 端口里与天河落插件 / Python 有关的指令：直接用宿主自己的 IronPython 引擎（PyRunner.NewEngine），不再反射找程序集。</summary>
    internal static class ThlBridgeHandlers
    {
        // revit_run_python 复用同一个引擎：每次新建引擎、重新编译 json 等标准库要几百毫秒，复用只要几毫秒。
        // 每次仍用新的 scope；上次导入的用户模块会清掉（改了 .py 立即生效）；脚本出错后换新引擎。
        private static ScriptEngine _engine;
        private static List<string> _enginePaths;
        private static string _engineLib;

        private static ScriptEngine ConsoleEngine()
        {
            var lib = RuntimePack.PyLibDir() ?? "";   // 在线兼容层换了版本要重建
            if (_engine == null || _engineLib != lib || !Store.Settings.EngineCache)
            {
                _engine = PyRunner.NewEngine();
                _enginePaths = _engine.GetSearchPaths().ToList();
                _engineLib = lib;
                return _engine;
            }
            _engine.SetSearchPaths(_enginePaths);   // 脚本自己加的 sys.path 不带到下一次
            ForgetUserModules(_engine, _enginePaths);
            return _engine;
        }

        private static void ForgetUserModules(ScriptEngine engine, List<string> keepDirs)
        {
            try
            {
                if (engine.GetSysModule().GetVariable("modules") is not IronPython.Runtime.PythonDictionary mods) return;
                var keep = keepDirs.Select(d => Path.GetFullPath(d).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).ToList();
                var drop = new List<object>();
                foreach (var kv in mods)
                {
                    string f = null;
                    try { if (kv.Value is IronPython.Runtime.PythonModule && engine.Operations.TryGetMember(kv.Value, "__file__", out object v)) f = v as string; } catch { }
                    if (f != null && !keep.Any(k => Path.GetFullPath(f).StartsWith(k, StringComparison.OrdinalIgnoreCase))) drop.Add(kv.Key);
                }
                foreach (var k in drop) mods.Remove(k);
            }
            catch { _engine = null; }   // 清不掉就下次换新引擎
        }

        public static JToken ListThlPlugins(UIApplication app, JObject p)
        {
            var arr = new JArray();
            foreach (var ip in Store.List())
            {
                arr.Add(new JObject
                {
                    ["id"] = ip.Manifest.Id,
                    ["name"] = ip.Manifest.Name,
                    ["version"] = ip.Manifest.Version,
                    ["type"] = ip.Manifest.IsPython ? "python" : "dll",
                    ["enabled"] = ip.Enabled,
                    ["description"] = ip.Manifest.Description,
                    ["dir"] = ip.Dir
                });
            }
            return new JObject
            {
                ["revitYear"] = app.Application.VersionNumber,
                ["pluginsDir"] = Store.PluginsDir,
                ["count"] = arr.Count,
                ["plugins"] = arr
            };
        }

        public static JToken RunThlPlugin(UIApplication app, JObject p)
        {
            string pluginId = p.Value<string>("pluginId");
            if (string.IsNullOrWhiteSpace(pluginId))
                throw new InvalidOperationException("必须指定 pluginId。");

            var ip = Store.List().FirstOrDefault(x => string.Equals(x.Manifest.Id, pluginId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("找不到已安装的天河落插件：" + pluginId);
            if (!ip.Enabled) throw new InvalidOperationException("插件「" + ip.Manifest.Name + "」已停用，请先在插件中心启用。");
            if (!ip.Manifest.IsPython)
                throw new InvalidOperationException("「" + ip.Manifest.Name + "」是 DLL 插件，AI 端口只能直接运行 Python 插件；请让用户在功能区点按钮运行。");

            string scriptPath = Path.Combine(ip.Dir, ip.Manifest.Script);
            if (!File.Exists(scriptPath))
                throw new InvalidOperationException("找不到插件入口脚本：" + scriptPath);

            string code = File.ReadAllText(scriptPath, Encoding.UTF8);
            bool useTx = p.Value<bool?>("useTransaction") ?? false;
            return ExecuteIronPython(app, code, p["args"] as JObject ?? new JObject(), scriptPath, ip.Dir, useTx);
        }

        public static JToken RunIronPythonCode(UIApplication app, JObject p)
        {
            string code = p.Value<string>("code");
            if (string.IsNullOrWhiteSpace(code))
                throw new InvalidOperationException("必须提供 Python code 字符串。");
            var args = p["args"] as JObject ?? new JObject();
            bool useTx = p.Value<bool?>("useTransaction") ?? false;
            return ExecuteIronPython(app, code, args, "<thl-mcp>", null, useTx);
        }

        private static JToken ExecuteIronPython(UIApplication app, string code, JObject args, string scriptFilePath, string extraDir, bool useTransaction)
        {
            // 插件里的 pyrevit 兼容层（revit.doc / __revit__ 等）读的是 PyRunner.UIApp
            PyRunner.UIApp = app;
            PyRunner.PluginId = string.IsNullOrEmpty(extraDir) ? "" : Path.GetFileName(extraDir);
            try
            {
                // 插件脚本（extraDir 非空）照旧每次新建引擎
                ScriptEngine engine = extraDir == null ? ConsoleEngine() : PyRunner.NewEngine(extraDir);
                engine.Runtime.LoadAssembly(typeof(JObject).Assembly);

                var msOut = new MemoryStream();
                var msErr = new MemoryStream();
                engine.Runtime.IO.SetOutput(msOut, Encoding.UTF8);
                engine.Runtime.IO.SetErrorOutput(msErr, Encoding.UTF8);

                Document doc = app.ActiveUIDocument?.Document;
                ScriptScope scope = engine.CreateScope();
                scope.SetVariable("__name__", "__main__");
                scope.SetVariable("__file__", scriptFilePath);
                scope.SetVariable("__revit__", app);
                scope.SetVariable("uiapp", app);
                scope.SetVariable("app", app.Application);
                scope.SetVariable("uidoc", app.ActiveUIDocument);
                scope.SetVariable("doc", doc);
                scope.SetVariable("args_json", args.ToString());
                scope.SetVariable("result", (object)null);   // 必须转成 object：直接传 null 会选中 SetVariable(string, ObjectHandle) 重载并抛 handle 为空

                engine.Execute(
                    "import json as _thl_json\n" +
                    "import Autodesk.Revit.DB as DB\n" +
                    "import Autodesk.Revit.UI as UI\n" +
                    "params = _thl_json.loads(args_json)\n", scope);

                try
                {
                    if (useTransaction && doc != null)
                    {
                        using (var tx = new Transaction(doc, "天河落 AI 端口 - Python 脚本"))
                        {
                            tx.Start();
                            Compat.MakeSilent(tx);
                            engine.Execute(code, scope);
                            tx.Commit();
                        }
                    }
                    else
                    {
                        engine.Execute(code, scope);
                    }
                }
                catch (Exception ex) when (ex.GetType().Name == "SystemExitException") { /* sys.exit() 视为正常结束 */ }
                catch (Exception ex)
                {
                    if (engine == _engine) _engine = null;   // 出错后不复用这套引擎
                    string detail;
                    try { detail = engine.GetService<ExceptionOperations>().FormatException(ex); } catch { detail = ex.ToString(); }
                    throw new InvalidOperationException("Python 出错：\n" + detail + Tail(msOut, msErr));
                }

                // 用 IronPython 内置 json 将 result 序列化为标准 JSON，兼容 dict/list/ElementId 等对象
                string resJsonStr = null;
                try
                {
                    engine.Execute("_thl_res_json = None if result is None else _thl_json.dumps(result, ensure_ascii=False, default=str)", scope);
                    resJsonStr = scope.GetVariable("_thl_res_json") as string;
                }
                catch { }

                JToken resToken = null;
                if (!string.IsNullOrEmpty(resJsonStr))
                {
                    try { resToken = JToken.Parse(resJsonStr); }
                    catch { resToken = resJsonStr; }
                }

                return new JObject
                {
                    ["result"] = resToken,
                    ["stdout"] = Decode(msOut),
                    ["stderr"] = Decode(msErr)
                };
            }
            finally { PyRunner.UIApp = null; }
        }

        /// <summary>IronPython 在 .NET 8/10 上把 print 输出按 UTF-16 写进流（.NET Framework 上是 UTF-8）：按内容判断后解码。</summary>
        static string Decode(MemoryStream ms) => PyRunner.DecodeOutput(ms);

        static string Tail(MemoryStream o, MemoryStream e)
        {
            var s = (Decode(o) + Decode(e)).Trim();
            if (s.Length == 0) return "";
            if (s.Length > 4000) s = "…" + s.Substring(s.Length - 4000);
            return "\n\n脚本输出：\n" + s;
        }
    }
}
