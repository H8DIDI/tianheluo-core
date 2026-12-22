#if !THL_ACAD
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace THL.Host;

/// <summary>
/// 插件随 Revit 启动。插件在 plugin.json 里写 "startup": true 才有这个选项，用户在插件中心逐个打开，默认全关。
/// Revit 启动完、第一次空闲时在主线程逐个运行；一个出错只关掉它自己的随启动，不影响 Revit 和其它插件。
/// 运行前先留一个标记文件：如果插件把 Revit 卡死或带崩，下次启动看到标记就不再自动运行它。
/// 插件怎么知道自己是被自动运行的：Python 读全局变量 __thl_startup__，C# 看 commandData.JournalData 里有没有 "thl.startup"。
/// </summary>
internal static class AutoStart
{
    static readonly Queue<string> _queue = new();
    static string Dir => Path.Combine(Store.Root, "logs");
    static string Marker(int pid) => Path.Combine(Dir, $"startup-running-{pid}.txt");
    static int Pid { get { using var p = System.Diagnostics.Process.GetCurrentProcess(); return p.Id; } }

    /// <summary>宿主启动时调用。没有插件打开随启动时什么都不做。</summary>
    public static void Arm(UIControlledApplication app)
    {
        CheckCrashed();
        foreach (var id in Store.LoadConfig().Startup) _queue.Enqueue(id);
        if (_queue.Count > 0) app.Idling += OnIdle;
    }

    /// <summary>上次自动运行时没跑完 Revit 就没了：关掉那个插件的随启动。另一个还开着的 Revit 留的标记不管。</summary>
    static void CheckCrashed()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var f in Directory.GetFiles(Dir, "startup-running-*.txt"))
        {
            try
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(f).Substring("startup-running-".Length), out var pid) && pid != Pid && RevitAlive(pid)) continue;
                var id = File.ReadAllText(f).Trim();
                File.Delete(f);
                if (id.Length == 0) continue;
                Store.StartupFailed(id, "没有运行完，Revit 就退出了");
                App.Log($"随启动：{id} 上次没有运行完 Revit 就退出了，已关掉它的随启动");
            }
            catch (Exception ex) { App.Log("随启动：检查上次的标记失败：" + ex.Message); }
        }
    }

    static bool RevitAlive(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.ProcessName.StartsWith("Revit", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    static void OnIdle(object? sender, IdlingEventArgs e)
    {
        if (sender is not UIApplication ui) return;
        if (_queue.Count == 0) { ui.Idling -= OnIdle; return; }
        var id = _queue.Dequeue();   // 一次空闲只跑一个，中间让 Revit 处理界面
        try { RunOne(ui, id); }
        catch (Exception ex) { App.Log($"随启动：{id} 出错：{ex}"); }
    }

    static void RunOne(UIApplication ui, string id)
    {
        var p = Store.List().FirstOrDefault(x => x.Manifest.Id == id);
        if (p == null || !p.Enabled || !p.Manifest.Startup) return;   // 卸载、停用了，或新版本不再支持
        if (Store.SignatureOf(p).Level == SigLevel.Bad) { Fail(id, "插件文件被改动过，没有自动运行"); return; }

        var marker = Marker(Pid);
        Directory.CreateDirectory(Dir);
        File.WriteAllText(marker, id);
        try
        {
            // ExternalCommandData 只有 Revit 自己能 new（内部构造函数），属性是公开可写的，2018–2026 都一样
            var data = (ExternalCommandData)Activator.CreateInstance(typeof(ExternalCommandData), nonPublic: true)!;
            data.Application = ui;
            if (ui.ActiveUIDocument != null) data.View = ui.ActiveUIDocument.ActiveView;
            data.JournalData = new Dictionary<string, string> { ["thl.startup"] = "1" };
            string message = "";
            var r = HotLoader.Run(p, data, ref message, new ElementSet(), startup: true);
            if (r == Result.Failed) Fail(id, message.Length > 0 ? message : "插件返回失败");
            else App.Log($"随启动：{id} 已运行");
        }
        catch (Exception ex) { Fail(id, ex.Message); }
        finally { try { File.Delete(marker); } catch { } }
    }

    static void Fail(string id, string why)
    {
        Store.StartupFailed(id, why);
        App.Log($"随启动：{id} 出错，已关掉它的随启动：{why}");
    }
}
#endif
