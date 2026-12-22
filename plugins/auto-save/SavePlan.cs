// 自动保存的纯计算：不引用 Revit，离线测试在 tests/GapToolsTest。
using System.Globalization;
using System.Text.RegularExpressions;

namespace KaifaTools.AutoSave;

internal static class SavePlan
{
    /// <summary>到点后等用户停手 idleNeed 秒再存；一直没停手，最多拖 maxDelay 秒。</summary>
    public static bool ShouldFire(DateTime now, DateTime due, double idleSeconds, double idleNeed = 4, double maxDelay = 300) =>
        now >= due && (idleSeconds >= idleNeed || (now - due).TotalSeconds >= maxDelay);

    /// <summary>随 Revit 启动时要不要开：用户以前点过「开始」、选过方式（1 只提醒，2 自动保存）才开。</summary>
    public static bool ResumeOnStartup(int savedMode) => savedMode == 1 || savedMode == 2;

    /// <summary>第一次见到的文件默认勾不勾。用户手动开启之后新打开的不自动勾；随启动运行时还没有文件可选，所以打开一个管一个。</summary>
    public static bool CheckNew(bool running, bool background) => background || !running;

    /// <summary>备份子文件夹：文件名 + 路径的短哈希，不同文件夹里的同名文件不会混在一起。</summary>
    public static string Folder(string path)
    {
        uint h = 2166136261;                                  // FNV-1a，只用来区分路径
        foreach (char c in path.ToUpperInvariant()) { h ^= c; h *= 16777619; }
        return Path.GetFileNameWithoutExtension(path.Replace('\\', '/')) + "_" + h.ToString("x8");
    }

    public static string BackupName(string path, DateTime t)
    {
        string p = path.Replace('\\', '/');
        return Path.GetFileNameWithoutExtension(p) + "_" + t.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + Path.GetExtension(p);
    }

    /// <summary>超过保留份数的旧备份。只认本插件的命名，文件夹里别的文件一律不碰。</summary>
    public static List<string> ToDelete(IEnumerable<string> names, string path, int keep)
    {
        string p = path.Replace('\\', '/');
        var rx = new Regex("^" + Regex.Escape(Path.GetFileNameWithoutExtension(p)) + @"_\d{8}-\d{6}" + Regex.Escape(Path.GetExtension(p)) + "$", RegexOptions.IgnoreCase);
        return names.Where(n => rx.IsMatch(n)).OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase).Skip(Math.Max(1, keep)).ToList();
    }
}
