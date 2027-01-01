using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using IronPython.Hosting;
using Microsoft.Scripting.Hosting;

namespace THL.Host;

/// <summary>
/// 运行原样的 pyRevit 脚本（script.py），不需要用户安装 pyRevit。
/// 宿主自带 IronPython，并提供一个很薄的 `pyrevit` 兼容模块（revit / forms / DB / UI）。
/// </summary>
internal static class PyRunner
{
    /// <summary>当前正在运行的命令上下文，供 Python 兼容层读取。</summary>
    public static UIApplication? UIApp { get; internal set; }
    /// <summary>正在运行的插件 id（script.get_config 用它给每个插件分开存设置）。</summary>
    public static string PluginId { get; internal set; } = "";

    static string ShimDir => Path.Combine(Store.Root, "pylib");

    /// <summary>建一个与插件运行时完全相同的 IronPython 引擎（标准库、pyrevit 兼容层、Revit API 都已登记）。AI 端口也用它。</summary>
    internal static ScriptEngine NewEngine(params string[] extraDirs)
    {
        if (!_shimWritten) { WriteShim(); _shimWritten = true; }
        var engine = Python.CreateEngine();
        var paths = engine.GetSearchPaths().ToList();
        var hostDir = Path.GetDirectoryName(typeof(PyRunner).Assembly.Location)!;
        paths.Add(Path.Combine(hostDir, "lib")); // IronPython 标准库（随宿主一起部署）
        if (RuntimePack.PyLibDir() is { } online) paths.Add(online);   // 在线更新的兼容层优先；没有就用内置的
        paths.Add(ShimDir);
        foreach (var d in extraDirs) if (!string.IsNullOrEmpty(d)) paths.Add(d);
        engine.SetSearchPaths(paths);
        // 把已加载的 Revit API / 宿主程序集直接登记给 IronPython，clr.AddReference 才能按名字找到
        engine.Runtime.LoadAssembly(typeof(Autodesk.Revit.DB.Document).Assembly);
        engine.Runtime.LoadAssembly(typeof(Autodesk.Revit.UI.UIApplication).Assembly);
        engine.Runtime.LoadAssembly(typeof(PyRunner).Assembly);
        // pyRevit 自带运行环境会预先引用这些 .NET 组件；这里同样登记，否则
        // `from System.ComponentModel import INotifyPropertyChanged` 之类的导入会失败
        foreach (var t in new[]
        {
            typeof(System.ComponentModel.INotifyPropertyChanged),
            typeof(System.Collections.ObjectModel.ObservableCollection<object>),
            typeof(System.Data.DataTable), typeof(System.Xml.XmlDocument),
            typeof(System.Linq.Enumerable), typeof(System.Diagnostics.Process),
            typeof(System.Windows.Markup.XamlReader), typeof(System.Windows.Window),
            typeof(System.Text.RegularExpressions.Regex), typeof(System.Threading.Tasks.Task),
        })
            engine.Runtime.LoadAssembly(t.Assembly);
        return engine;
    }

    static bool _shimWritten;

    /// <summary>
    /// 每个插件一套引擎 + 编译好的脚本，第二次点同一个插件时直接复用：省掉新建引擎、重新编译脚本和
    /// 重新导入标准库（IronPython 没有 .pyc 缓存，json/re/os 每次都要从源码编译）的几百毫秒到几秒。
    /// 为了和以前「每次全新运行」的结果一致：每次运行用新的 scope，并把插件目录里导入的模块从 sys.modules 清掉
    /// （下次 import 重新执行）；脚本内容变了（更新插件）、上次运行出错，都会丢掉旧引擎重建。最多留几个，最久没用的先丢。
    /// </summary>
    sealed class Cached
    {
        public ScriptEngine Engine = null!;
        public CompiledCode Code = null!;
        public string Hash = "";
        public string Dir = "";
        public long LastUsed;
    }
    const int MaxCachedEngines = 6;
    static readonly Dictionary<string, Cached> _engines = new(StringComparer.OrdinalIgnoreCase);
    static long _tick;

    static Cached GetCached(Installed p, string script)
    {
        var bytes = File.ReadAllBytes(script);
        string hash;
        using (var h = System.Security.Cryptography.SHA256.Create()) hash = Convert.ToBase64String(h.ComputeHash(bytes));
        hash += "|" + RuntimePack.PyLibDir();   // 在线兼容层换了版本也要重建
        var key = p.Manifest.Id;
        var ran = hash + "|" + p.Manifest.Version;
        // 插件更新过了：旧版常驻小窗先关掉，不然点一下只是把旧窗口翻到前面，看着像没更新
        if (_ran.TryGetValue(key, out var before) && before != ran) ClosePanel(key);
        _ran[key] = ran;
        // 插件自己声明、或商店清单里关掉了复用：每次新建
        var st = Store.Settings;
        bool clean = !st.EngineCache || st.CleanEngine.Contains(key) || string.Equals(p.Manifest.Engine, "clean", StringComparison.OrdinalIgnoreCase);
        if (_engines.TryGetValue(key, out var c) && !clean && c.Hash == hash && string.Equals(c.Dir, p.Dir, StringComparison.OrdinalIgnoreCase))
        {
            c.LastUsed = ++_tick;
            return c;
        }
        Drop(key);
        var engine = NewEngine(p.Dir);
        // 关键：必须在编译选项里把模块名设成 __main__，脚本末尾的
        // `if __name__ == '__main__': main()` 才会执行（仅 SetVariable 无效，会得到 "<module>"）。
        // 编译结果在同一引擎的新 scope 里重复执行，__name__ 仍是 __main__。
        var opts = (IronPython.Compiler.PythonCompilerOptions)engine.GetCompilerOptions(engine.CreateScope());
        opts.ModuleName = "__main__";
        var code = engine.CreateScriptSourceFromFile(script, System.Text.Encoding.UTF8).Compile(opts);
        c = new Cached { Engine = engine, Code = code, Hash = hash, Dir = p.Dir, LastUsed = ++_tick };
        if (clean) return c;
        _engines[key] = c;
        while (_engines.Count > MaxCachedEngines)
            Drop(_engines.OrderBy(kv => kv.Value.LastUsed).First().Key);
        return c;
    }

    static readonly Dictionary<string, string> _ran = new(StringComparer.OrdinalIgnoreCase);   // 插件 → 上次运行的脚本内容指纹

    /// <summary>关掉这个插件开着的常驻小窗（python-src/_shared/thl_panel.py 把窗口登记在 thl.panel.编号 里）。</summary>
    static void ClosePanel(string id)
    {
        try { if (AppDomain.CurrentDomain.GetData("thl.panel." + id) is System.Windows.Window { IsLoaded: true } w) w.Close(); }
        catch (Exception ex) { App.Log($"更新后关旧窗口（{id}）没成：{ex.Message}"); }
    }

    static void Drop(string key)
    {
        if (!_engines.TryGetValue(key, out var c)) return;
        _engines.Remove(key);   // 不调 Shutdown：插件开着的常驻小窗可能还在用这套引擎，交给垃圾回收
    }

    /// <summary>把插件目录里的模块（含上次的 __main__）从 sys.modules 去掉，下次 import 重新执行，模块级变量不会带到下一次。</summary>
    static void ForgetPluginModules(ScriptEngine engine, string dir)
    {
        try
        {
            var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (engine.GetSysModule().GetVariable("modules") is not IronPython.Runtime.PythonDictionary mods) return;
            var drop = new List<object>();
            foreach (var kv in mods)
            {
                string? f = null;
                try { if (kv.Value is IronPython.Runtime.PythonModule && engine.Operations.TryGetMember(kv.Value, "__file__", out object v)) f = v as string; } catch { }
                if (f != null && Path.GetFullPath(f).StartsWith(root, StringComparison.OrdinalIgnoreCase)) drop.Add(kv.Key);
            }
            foreach (var k in drop) mods.Remove(k);
        }
        catch { /* 清不掉就按原样运行 */ }
    }

    public static Result Run(Installed p, ExternalCommandData data, ref string message, bool startup = false)
    {
        var script = Path.Combine(p.Dir, p.Manifest.Script);
        if (!File.Exists(script)) { message = "找不到脚本 " + script; return Result.Failed; }

        UIApp = data.Application;
        PluginId = p.Manifest.Id;

        ScriptEngine? engine = null;
        var stream = new MemoryStream();
        try
        {
            var cached = GetCached(p, script);
            engine = cached.Engine;
            ForgetPluginModules(engine, p.Dir);

            engine.Runtime.IO.SetOutput(stream, System.Text.Encoding.UTF8);
            engine.Runtime.IO.SetErrorOutput(stream, System.Text.Encoding.UTF8);

            var scope = engine.CreateScope();
            scope.SetVariable("__revit__", data.Application);
            scope.SetVariable("__file__", script);
            scope.SetVariable("__thl_startup__", startup);   // 随 Revit 启动自动运行时为 True，插件可以据此不弹设置窗口

            try { cached.Code.Execute(scope); }
            catch (Exception ex) when (IsExit(ex)) { /* sys.exit() 视为正常结束 */ }

            SaveLog(p, stream);
            return Result.Succeeded;
        }
        catch (Exception ex) when (IsUserCancel(ex))
        {
            SaveLog(p, stream);
            return Result.Cancelled;   // 选构件时按了 Esc，插件没接住：当作取消，不弹报错
        }
        catch (Exception ex)
        {
            string detail;
            try { detail = engine?.GetService<ExceptionOperations>().FormatException(ex) ?? ex.ToString(); }
            catch { detail = ex.ToString(); }
            SaveLog(p, stream, detail);
            Drop(p.Manifest.Id);   // 出错后不复用这套引擎，下次全新开始
            if (startup) { message = ex.Message; return Result.Failed; }   // 启动时不弹框，日志里有详细内容
            TaskDialog.Show("天河落 · 脚本出错：" + p.Manifest.Name, detail);
            // 上面已经弹过说明：不再写 message，否则 Revit 会接着弹一个「错误 - 不能忽略」框
            return Result.Failed;
        }
        finally { UIApp = null; }
    }

    /// <summary>错误的完整说明；Python 插件的带上脚本文件名和行号。</summary>
    internal static string Describe(Exception ex)
    {
        try
        {
            var last = _engines.Values.OrderByDescending(c => c.LastUsed).FirstOrDefault();
            if (last != null) return last.Engine.GetService<ExceptionOperations>().FormatException(ex) + "\n" + ex;
        }
        catch { }
        return ex.ToString();
    }

    /// <summary>用户在 Revit 里按 Esc 取消了选择。</summary>
    internal static bool IsUserCancel(Exception? ex)
    {
        for (; ex != null; ex = ex.InnerException) if (ex is Autodesk.Revit.Exceptions.OperationCanceledException) return true;
        return false;
    }

    /// <summary>IronPython 在 .NET 8/10 上把 print 输出按 UTF-16 写进流（.NET Framework 上是 UTF-8）：按内容判断后解码。</summary>
    internal static string DecodeOutput(MemoryStream ms)
    {
        var b = ms.ToArray();
        int zeros = 0, n = 0;
        for (int i = 1; i < b.Length && n < 400; i += 2, n++) if (b[i] == 0) zeros++;
        return n > 0 && zeros * 10 >= n * 4 ? System.Text.Encoding.Unicode.GetString(b) : System.Text.Encoding.UTF8.GetString(b);
    }

    static bool IsExit(Exception ex) => ex.GetType().Name == "SystemExitException";

    static void SaveLog(Installed p, MemoryStream s, string? error = null)
    {
        try
        {
            if (s.Length == 0 && error == null) return;
            var dir = Path.Combine(Store.Root, "logs");
            Directory.CreateDirectory(dir);
            var text = DecodeOutput(s);
            if (error != null) text += $"\n[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {p.Manifest.Name} v{p.Manifest.Version} 出错 · Revit {Store.HostRevitYear} · 宿主 {HostUpdater.Current}\n{error}\n";
            File.WriteAllText(Path.Combine(dir, p.Manifest.Id + ".log"), text);
        }
        catch { }
    }

    /// <summary>把内置的 pyrevit 兼容模块写到用户目录（内容变了才覆盖）。</summary>
    static void WriteShim()
    {
        var dir = Path.Combine(ShimDir, "pyrevit");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "__init__.py");
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("THL.Host.pyrevit_shim.py")
            ?? throw new InvalidOperationException("缺少内置 pyrevit 兼容模块");
        using var r = new StreamReader(s, System.Text.Encoding.UTF8);
        var text = r.ReadToEnd();
        if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text, new System.Text.UTF8Encoding(false));
    }
}
