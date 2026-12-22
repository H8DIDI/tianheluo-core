// 批量升级的纯计算：不引用 Revit，离线测试在 tests/GapToolsTest。
using System.Text.RegularExpressions;

namespace KaifaTools.BatchUpgrade;

internal enum FileState { Upgrade, Same, Newer, Exists, Open, Unreadable }

internal static class UpgradePlan
{
    private static readonly Regex Backup = new Regex(@"\.\d{4}\.(rvt|rfa|rte)$", RegexOptions.IgnoreCase);
    private static readonly Regex Year = new Regex(@"\b(20\d\d)\b");

    /// <summary>Revit 自动留的备份（xxx.0001.rvt）不算。</summary>
    public static bool IsBackup(string name) => Backup.IsMatch(name);

    /// <summary>从 BasicFileInfo 的版本文字里取年份：新版只写「2020」，旧版写「Autodesk Revit 2018 (Build: ...)」。取不到返回 0。</summary>
    public static int YearOf(string? s)
    {
        var m = Year.Match(s ?? "");
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    public static FileState Decide(int year, int current, bool targetExists, bool isOpen)
    {
        if (year == 0) return FileState.Unreadable;
        if (year > current) return FileState.Newer;
        if (isOpen) return FileState.Open;
        if (year == current) return FileState.Same;
        return targetExists ? FileState.Exists : FileState.Upgrade;
    }

    public static string Text(FileState s, int current) => s switch
    {
        FileState.Upgrade => "升级到 " + current,
        FileState.Same => "已经是 " + current + "，不用升",
        FileState.Newer => "版本比当前 Revit 新，打不开",
        FileState.Exists => "目标里已有同名文件，跳过",
        FileState.Open => "正在 Revit 里打开着，先关掉再升",
        _ => "读不出版本，跳过",
    };

    /// <summary>默认另存到旁边的「原文件夹名_Revit2026」。</summary>
    public static string DefaultTarget(string source, int current)
    {
        string s = source.TrimEnd('\\', '/');
        return s.EndsWith(":", StringComparison.Ordinal) ? s + "\\升级_Revit" + current : s + "_Revit" + current;
    }

    /// <summary>路径 a 是不是在文件夹 dir 里面（或就是它）。</summary>
    public static bool Within(string a, string dir)
    {
        string x = a.Replace('/', '\\').TrimEnd('\\') + "\\", y = dir.Replace('/', '\\').TrimEnd('\\') + "\\";
        return x.StartsWith(y, StringComparison.OrdinalIgnoreCase);
    }

    public static string Relative(string file, string root)
    {
        string r = root.TrimEnd('\\', '/');
        return file.Substring(r.Length).TrimStart('\\', '/');
    }
}
