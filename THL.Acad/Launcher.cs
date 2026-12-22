using System.Reflection;
#if !NETFRAMEWORK
using System.Runtime.Loader;
#endif
using Autodesk.AutoCAD.ApplicationServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace THL.Host;

/// <summary>
/// 运行插件（热加载）：每次都从磁盘读 DLL 字节到内存加载，所以更新插件后不用重启 AutoCAD。
///   net8（2025+）：每次运行一个新的可回收 AssemblyLoadContext，同一插件下次运行时才卸载上一个（插件可能留着非模态窗口）；
///   net48（2018~2024）：Assembly.Load(bytes)，按内容缓存（内容没变复用，变了加载新副本）。
///
/// 插件约定（不用引用宿主 DLL）：plugin.json 的 entry 指向一个 public 类，里面有其中一个方法：
///   public string Execute(Document doc, IDictionary&lt;string,string&gt; args)   // 推荐
///   public string Execute(Document doc)
/// doc 可能为 null（开始页没有打开图纸时）；args 来自 THLRUN id?key=value;key=value（批处理/自动测试用），平时为空。
/// 返回的文字写到命令行。
/// </summary>
public static class Launcher
{
#if NETFRAMEWORK
    static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<Assembly, string> DirOf = new();   // 从内存加载的插件程序集 → 它的目录
    static string? _runningDir;
    static bool _resolverOn;

    static Assembly LoadBytes(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var key = path + "|" + NetCompat.ToHex(NetCompat.Sha256(bytes));
        lock (Loaded)
        {
            if (Loaded.TryGetValue(key, out var a)) return a;
            var pdb = Path.ChangeExtension(path, ".pdb");
            a = File.Exists(pdb) ? Assembly.Load(bytes, File.ReadAllBytes(pdb)) : Assembly.Load(bytes);
            Loaded[key] = a;
            DirOf[a] = Path.GetDirectoryName(path)!;
            return a;
        }
    }

    /// <summary>插件依赖的 DLL 从插件自己的目录加载。一直挂着：插件留下的非模态窗口之后才用到的依赖也能找到。</summary>
    static Assembly? ResolvePluginDependency(object? sender, ResolveEventArgs a)
    {
        try
        {
            string? dir;
            lock (Loaded) dir = a.RequestingAssembly != null && DirOf.TryGetValue(a.RequestingAssembly, out var d) ? d : _runningDir;
            if (dir == null) return null;
            var f = Path.Combine(dir, new AssemblyName(a.Name).Name + ".dll");
            return File.Exists(f) ? LoadBytes(f) : null;
        }
        catch { return null; }
    }
#else
    static readonly Dictionary<string, AssemblyLoadContext> Contexts = new(StringComparer.OrdinalIgnoreCase);
#endif

    static Assembly LoadPlugin(Installed p)
    {
        var dir = Path.GetDirectoryName(p.DllPath)!;
#if NETFRAMEWORK
        if (!_resolverOn) { AppDomain.CurrentDomain.AssemblyResolve += ResolvePluginDependency; _resolverOn = true; }
        _runningDir = dir;
        return LoadBytes(p.DllPath);
#else
        if (Contexts.TryGetValue(p.Manifest.Id, out var old)) { Contexts.Remove(p.Manifest.Id); old.Unload(); }
        var ctx = new AssemblyLoadContext("THL-" + p.Manifest.Id + "-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        ctx.Resolving += (c, name) =>
        {
            var f = Path.Combine(dir, name.Name + ".dll");
            return File.Exists(f) ? c.LoadFromStream(new MemoryStream(File.ReadAllBytes(f))) : null;
        };
        Contexts[p.Manifest.Id] = ctx;
        using var dll = new MemoryStream(File.ReadAllBytes(p.DllPath));
        var pdb = Path.ChangeExtension(p.DllPath, ".pdb");
        return File.Exists(pdb) ? ctx.LoadFromStream(dll, new MemoryStream(File.ReadAllBytes(pdb))) : ctx.LoadFromStream(dll);
#endif
    }

    static string IdOf(string idAndArgs) { var q = idAndArgs.IndexOf('?'); return (q < 0 ? idAndArgs : idAndArgs.Substring(0, q)).Trim(); }

    public static bool NeedsSession(string idAndArgs) { var id = IdOf(idAndArgs); return Store.List().Any(x => x.Manifest.Id == id && x.Manifest.Session); }

    public static Dictionary<string, string> ParseArgs(string s)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in s.Split(';'))
        {
            var k = part.IndexOf('=');
            if (k > 0) d[part.Substring(0, k).Trim()] = part.Substring(k + 1).Trim();
            else if (part.Trim().Length > 0) d[part.Trim()] = "1";
        }
        return d;
    }

    /// <summary>运行一个插件。返回 null = 没出错；否则是原因。quiet = 随启动自动运行，出错不弹框。</summary>
    public static string? Run(Document? doc, string idAndArgs, bool quiet = false)
    {
        var q = idAndArgs.IndexOf('?');
        var id = IdOf(idAndArgs);
        var args = q < 0 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : ParseArgs(idAndArgs.Substring(q + 1));
        void Say(string m) { try { doc?.Editor.WriteMessage("\n" + m + "\n"); } catch { } }
        string Refuse(string m)
        {
            Say(m); App.Log(m);
            if (doc == null && !quiet) try { System.Windows.MessageBox.Show(m, "天河落"); } catch { }   // 开始页没有命令行
            return m;
        }

        var name = id;
        try
        {
            var p = Store.List().FirstOrDefault(x => x.Manifest.Id == id && x.Enabled);
            if (p == null) { App.SyncRibbon(); return Refuse($"天河落：没有已启用的插件「{id}」。命令 THL 打开插件中心。"); }
            name = Store.DisplayName(p.Manifest);
            if (p.Manifest.HostApi > Store.HostApiVersion) return Refuse($"「{name}」需要更新的宿主（插件接口 v{p.Manifest.HostApi}）。请在插件中心更新宿主。");
            if (!File.Exists(p.DllPath)) return Refuse($"「{name}」缺少文件，请在插件中心重新安装：{p.DllPath}");

            App.Log($"运行 {p.Manifest.Id} v{p.Manifest.Version}" + (args.Count > 0 ? "  参数 " + string.Join(";", args.Select(kv => kv.Key + "=" + kv.Value)) : ""));
            var type = LoadPlugin(p).GetType(p.Manifest.Entry, throwOnError: true)!;
            var m2 = type.GetMethod("Execute", new[] { typeof(Document), typeof(IDictionary<string, string>) });
            var m1 = type.GetMethod("Execute", new[] { typeof(Document) });
            if (m2 == null && m1 == null) return Refuse(p.Manifest.Entry + " 没有 Execute(Document[, IDictionary<string,string>]) 方法");
            var obj = Activator.CreateInstance(type);
            var ret = m2 != null ? m2.Invoke(obj, new object?[] { doc, args }) : m1!.Invoke(obj, new object?[] { doc });
            if (ret is string s && s.Length > 0) { Say(s); App.Log($"{p.Manifest.Id}：{s}"); }
            return null;
        }
        catch (System.Exception ex)
        {
            var inner = ex;
            while (inner is TargetInvocationException or TypeInitializationException && inner.InnerException != null) inner = inner.InnerException;
            if (inner is OperationCanceledException or Autodesk.AutoCAD.Runtime.Exception { ErrorStatus: Autodesk.AutoCAD.Runtime.ErrorStatus.UserBreak }) { Say("已取消。"); return null; }
            App.Log($"插件出错 {id}\n{inner}");
            var why = inner is MissingMethodException or TypeLoadException or MissingFieldException
                ? $"这个插件用到的接口在 AutoCAD {AcadInfo.Year} 里没有，请在插件中心看看有没有更新。\n{inner.Message}" : inner.Message;
            Say($"天河落 · 插件出错：{name}\n{why}");
            // 带参数 = 批处理 / 自动测试，不弹框挡住后面的命令
            if (args.Count == 0 && !quiet)
                try { System.Windows.MessageBox.Show($"{why}\n\n详细信息已记到：{App.LogPath}\n可以在插件中心点「反馈」告诉作者。", "天河落 · 插件出错：" + name); } catch { }
            return inner.Message;
        }
    }
}
