using System.Reflection;
#if !NETFRAMEWORK
using System.Runtime.Loader;
#endif
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace THL.Host;

/// <summary>
/// 热加载：每次点击都从磁盘读取插件 DLL 到内存、放进一个可回收的 AssemblyLoadContext，运行后卸载。
/// 所以替换/更新插件文件后，不需要重启 Revit。
/// </summary>
internal static class HotLoader
{
#if NETFRAMEWORK
    static readonly Dictionary<string, Assembly> Loaded = new(StringComparer.OrdinalIgnoreCase);

    internal static bool IsLoaded(Assembly a) { lock (Loaded) return Loaded.ContainsValue(a); }

    /// <summary>读文件字节并加载；同一路径、同一内容只加载一次。</summary>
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
            return a;
        }
    }
#endif
    public static Result Run(Installed p, ExternalCommandData data, ref string message, ElementSet elements, bool startup = false)
    {
        if (p.Manifest.HostApi > Store.HostApiVersion) { message = $"「{p.Manifest.Name}」需要更新的宿主（插件接口 v{p.Manifest.HostApi}）。请在插件中心更新宿主。"; return Result.Failed; }
        using var guard = Guard.Enter();   // 插件窗口里的错误由宿主接住，不让 Revit 跟着退出
        if (p.Manifest.IsPython) return PyRunner.Run(p, data, ref message, startup);
        if (!File.Exists(p.DllPath)) { message = "找不到 " + p.DllPath; return Result.Failed; }

#if NETFRAMEWORK
        // .NET Framework（Revit 2020）没有可卸载的加载上下文：每次点击都从磁盘读最新的 DLL 字节、按内容缓存
        // （内容没变就复用已加载的，变了才加载新副本）。旧副本留在内存里直到 Revit 关闭，插件更新后无需重启即可生效。
        var dir = p.Dir;
        ResolveEventHandler resolver = (_, args) =>
        {
            var f = Path.Combine(dir, new AssemblyName(args.Name).Name + ".dll");
            return File.Exists(f) ? LoadBytes(f) : null;
        };
        AppDomain.CurrentDomain.AssemblyResolve += resolver;
        try
        {
            var asm = LoadBytes(p.DllPath);
            var type = asm.GetType(p.Manifest.Entry, throwOnError: true)!;
            if (Activator.CreateInstance(type) is not IExternalCommand cmd)
            { message = p.Manifest.Entry + " 没有实现 IExternalCommand"; return Result.Failed; }
            return cmd.Execute(data, ref message, elements);
        }
#else
        var dir = p.Dir;
        var ctx = new AssemblyLoadContext("THL-" + p.Manifest.Id + "-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        // 插件目录里的依赖 DLL 也从内存加载，避免文件被占用
        ctx.Resolving += (c, name) =>
        {
            var f = Path.Combine(dir, name.Name + ".dll");
            return File.Exists(f) ? c.LoadFromStream(new MemoryStream(File.ReadAllBytes(f))) : null;
        };
        try
        {
            using var dll = new MemoryStream(File.ReadAllBytes(p.DllPath));
            var pdb = Path.ChangeExtension(p.DllPath, ".pdb");
            Assembly asm = File.Exists(pdb)
                ? ctx.LoadFromStream(dll, new MemoryStream(File.ReadAllBytes(pdb)))
                : ctx.LoadFromStream(dll);

            var type = asm.GetType(p.Manifest.Entry, throwOnError: true)!;
            if (Activator.CreateInstance(type) is not IExternalCommand cmd)
            { message = p.Manifest.Entry + " 没有实现 IExternalCommand"; return Result.Failed; }
            return cmd.Execute(data, ref message, elements);
        }
#endif
        catch (Exception ex) when (PyRunner.IsUserCancel(ex)) { return Result.Cancelled; }   // 选构件时按了 Esc
        catch (Exception ex)
        {
            var inner = ex is TargetInvocationException { InnerException: not null } t ? t.InnerException! : ex;
            if (startup) { App.Log($"随启动：{p.Manifest.Id} 出错\n{inner}"); message = inner.Message; return Result.Failed; }   // 启动时不弹框
            TaskDialog.Show("天河落 · 插件出错：" + p.Manifest.Name, inner.ToString());
            // 上面已经弹过说明：不再写 message，否则 Revit 会接着弹一个「错误 - 不能忽略」框
            return Result.Failed;
        }
#if NETFRAMEWORK
        finally { AppDomain.CurrentDomain.AssemblyResolve -= resolver; }
#else
        finally { ctx.Unload(); }
#endif
    }
}

public static class Launcher
{
    /// <summary>功能区槽位按钮 → 启动时分给它的那个插件。</summary>
    public static Result RunSlot(int slot, ExternalCommandData data, ref string message, ElementSet elements)
    {
        var id = App.PluginOfButton(slot);
        // 常用插件还没下载完就点了：当场装上再运行
        if (id != null && Preset.Pending().Any(i => i.Id == id))
        {
            var name = Preset.Find(id)!.Name;
            try
            {
                // 点击时 Revit 在等，网慢就不干等：后台接着下，先让用户干别的
                if (!Task.Run(() => Preset.InstallOneAsync(id)).Wait(TimeSpan.FromSeconds(15)))
                {
                    TaskDialog.Show("天河落", $"「{name}」还在下载，网有点慢。可以先用别的，过一会儿再点。");
                    return Result.Cancelled;
                }
            }
            catch (Exception ex)
            {
                var why = ex is AggregateException { InnerException: { } inner } ? inner : ex;
                App.Log($"点按钮时下载 {id} 没成：{Store.Describe(why)}");
                TaskDialog.Show("天河落", $"「{name}」还没下载到这台电脑。\n\n" + Store.Explain(why));
                return Result.Cancelled;
            }
            App.SyncRibbon();
        }
        var plugin = id == null ? null : Store.List().FirstOrDefault(p => p.Manifest.Id == id && p.Enabled);
        if (plugin == null)
        {
            TaskDialog.Show("天河落", "这个按钮对应的插件已被卸载或停用。请打开「插件中心」。");
            App.SyncRibbon();
            return Result.Cancelled;
        }
        return PluginLauncher.RunWithNext(plugin, data, ref message, elements);
    }
}

/// <summary>
/// 按插件编号运行另一个已安装的插件（给「命令搜索」这类插件用，没排进功能区的插件也能启动）。
/// 用法：插件运行过程中调 Request(id)，返回空字符串表示已排好，等当前插件结束后马上运行；否则返回不能运行的原因，直接显示给用户即可。
/// 只运行本机已安装、启用、天河落签名校验通过的插件，不会安装或下载任何东西；一次只排一个，被这样启动的插件不能再接着排下一个。
/// </summary>
public static class PluginLauncher
{
    static bool _open;       // 正在运行从功能区或插件中心点开的插件，此时才接受请求
    static string? _next;

    public static string Request(string id)
    {
        if (!_open) return "只能在插件运行过程中调用。";
        var why = WhyNot(id, out _);
        if (why.Length == 0) _next = id;
        return why;
    }

    static string WhyNot(string id, out Installed? p)
    {
        p = Store.List().FirstOrDefault(x => string.Equals(x.Manifest.Id, id, StringComparison.OrdinalIgnoreCase));
        if (p == null) return "没有安装这个插件，请到插件中心安装。";
        var name = Store.DisplayName(p.Manifest);
        if (!p.Enabled) return $"「{name}」已停用，请先在插件中心启用。";
        return Store.SignatureOf(p).Level switch
        {
            SigLevel.Verified => "",
            SigLevel.Bad => $"「{name}」的文件被改动过，请在插件中心重新安装。",
            _ => $"「{name}」没有天河落签名，请在插件中心里点「运行」。",
        };
    }

    /// <summary>运行一个插件；它正常结束后，再运行它请求的下一个（如果有）。两个都在同一次命令里，和点按钮一样。</summary>
    internal static Result RunWithNext(Installed plugin, ExternalCommandData data, ref string message, ElementSet elements)
    {
        Result r;
        _next = null; _open = true;
        try { r = HotLoader.Run(plugin, data, ref message, elements); }
        finally { _open = false; }
        var id = _next; _next = null;
        if (id == null || r != Result.Succeeded) return r;
        var why = WhyNot(id, out var next);   // 中间可能被停用或改动，运行前再查一遍
        if (why.Length > 0) { TaskDialog.Show("天河落", why); return r; }
        return HotLoader.Run(next!, data, ref message, elements);
    }
}

/// <summary>「插件中心」按钮：打开启动器窗口，选中后运行。</summary>
[Transaction(TransactionMode.Manual)]
public class OpenLauncher : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
        // AI 端口开关在插件中心里：先告诉它当前是哪个文档
        if (Mcp.McpHost.Server is { } server && data?.Application?.ActiveUIDocument?.Document is { } doc) server.CurrentDocTitle = doc.Title;
        var win = new LauncherWindow();
        PyBridge.AttachToRevit(win);
        try { win.ShowDialog(); }
        catch (Exception ex)
        {
            // 插件中心自身出错不能把 Revit 带崩：提示并记下来，功能区照常同步
            TaskDialog.Show("天河落 · 插件中心出错", ex.GetType().Name + ": " + ex.Message + "\n\n可以重新打开插件中心再试；反复出现请点「反馈」或把下面的信息发给作者。\n\n" + ex);
            try { win.Close(); } catch { }
        }
        App.SyncRibbon(); // 装/卸/停用后，功能区立刻跟上，不用重启
        if (win.EggRequested) return Egg.Launch(data, ref message);   // 彩蛋：连点 Logo 5 次
        if (win.AiPanelRequested) return new Mcp.OpenAiPortCommand().Execute(data, ref message, elements);
        if (win.RunTarget is { } p) return PluginLauncher.RunWithNext(p, data, ref message, elements);
        return Result.Succeeded;
    }
}
