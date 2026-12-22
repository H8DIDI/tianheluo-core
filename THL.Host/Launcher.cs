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
    public static Result Run(Installed p, ExternalCommandData data, ref string message, ElementSet elements)
    {
        if (p.Manifest.HostApi > Store.HostApiVersion) { message = $"「{p.Manifest.Name}」需要更新的宿主（插件接口 v{p.Manifest.HostApi}）。请在插件中心更新宿主。"; return Result.Failed; }
        if (p.Manifest.IsPython) return PyRunner.Run(p, data, ref message);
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
    /// <summary>功能区槽位按钮 → 第 n 个已启用的插件。</summary>
    public static Result RunSlot(int slot, ExternalCommandData data, ref string message, ElementSet elements)
    {
        var id = Store.PluginInSlot(slot);
        var plugin = id == null ? null : Store.List().FirstOrDefault(p => p.Manifest.Id == id && p.Enabled);
        if (plugin == null)
        {
            TaskDialog.Show("天河落", "这个按钮对应的插件已被卸载或停用。请打开「插件中心」。");
            App.SyncRibbon();
            return Result.Cancelled;
        }
        return HotLoader.Run(plugin, data, ref message, elements);
    }
}

/// <summary>「插件中心」按钮：打开启动器窗口，选中后运行。</summary>
[Transaction(TransactionMode.Manual)]
public class OpenLauncher : IExternalCommand
{
    public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
    {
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
        if (win.RunTarget is { } p) return HotLoader.Run(p, data, ref message, elements);
        return Result.Succeeded;
    }
}
