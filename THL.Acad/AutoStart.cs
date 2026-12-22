using System.Diagnostics;

namespace THL.Host;

/// <summary>
/// 插件随 AutoCAD 启动。规则和 Revit 宿主一样：plugin.json 写 "startup": true 才有这个选项，用户在插件中心逐个打开，默认全关。
/// AutoCAD 第一次空闲后逐个运行（args 里有 startup=1）；出错只关掉它自己的随启动。
/// 运行前留一个标记文件：插件把 AutoCAD 卡死或带崩时，下次启动看到标记就不再自动运行它。
/// </summary>
internal static class AutoStart
{
    static readonly Queue<string> Pending = new();
    static string Dir => Path.Combine(Store.Root, "logs");
    static int Pid { get { using var p = Process.GetCurrentProcess(); return p.Id; } }

    public static void Arm()
    {
        CheckCrashed();
        foreach (var id in Store.LoadConfig().Startup) Pending.Enqueue(id);
    }

    /// <summary>空闲时调用，一次只跑一个。返回还有没有。</summary>
    public static bool RunNext(Func<string, string?> run)
    {
        if (Pending.Count == 0) return false;
        var id = Pending.Dequeue();
        try { RunOne(id, run); }
        catch (Exception ex) { Fail(id, ex.Message); }
        return Pending.Count > 0;
    }

    static void RunOne(string id, Func<string, string?> run)
    {
        var p = Store.List().FirstOrDefault(x => x.Manifest.Id == id);
        if (p == null || !p.Enabled || !p.Manifest.Startup) return;   // 卸载、停用了，或新版本不再支持
        if (Store.SignatureOf(p).Level == SigLevel.Bad) { Fail(id, "插件文件被改动过，没有自动运行"); return; }
        Directory.CreateDirectory(Dir);
        var marker = Path.Combine(Dir, $"startup-running-{Pid}.txt");
        File.WriteAllText(marker, id);
        try
        {
            var err = run(id + "?startup=1");
            if (err != null) Fail(id, err); else App.Log($"随启动：{id} 已运行");
        }
        finally { try { File.Delete(marker); } catch { } }
    }

    static void CheckCrashed()
    {
        if (!Directory.Exists(Dir)) return;
        foreach (var f in Directory.GetFiles(Dir, "startup-running-*.txt"))
        {
            try
            {
                if (int.TryParse(Path.GetFileNameWithoutExtension(f).Substring("startup-running-".Length), out var pid) && pid != Pid && AcadAlive(pid)) continue;
                var id = File.ReadAllText(f).Trim();
                File.Delete(f);
                if (id.Length > 0) Fail(id, "没有运行完，AutoCAD 就退出了");
            }
            catch (Exception ex) { App.Log("随启动：检查上次的标记失败：" + ex.Message); }
        }
    }

    static bool AcadAlive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName.StartsWith("acad", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    static void Fail(string id, string why)
    {
        Store.StartupFailed(id, why);
        App.Log($"随启动：{id} 出错，已关掉它的随启动：{why}");
    }
}
