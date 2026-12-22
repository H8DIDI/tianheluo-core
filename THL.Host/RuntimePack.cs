using System.IO.Compression;

namespace THL.Host;

/// <summary>
/// 在线运行时包：把以后最可能要改的 Python 兼容层（pyrevit 模块、共用库）放到一个天河落签名的小包里在线更新，
/// 补接口、修兼容问题不用再发新宿主。
///   - 商店清单 settings.runtime 写明当前该用的版本；没写就用宿主内置的那份（清单里去掉或改回旧版本 = 立即撤回）。
///   - 只认天河落签名的包；下载、校验或文件有任何问题都退回内置的那份，不影响插件运行。
///   - 包里只有 Python 文件（pylib\），打包脚本 tools/pack_runtime.py。
/// </summary>
internal static class RuntimePack
{
    const string PackId = "thl-runtime";
    static string BaseDir => Path.Combine(Store.Root, "runtime");

    static CatalogSettings.RuntimeInfo? Wanted()
    {
        var r = Store.Settings.Runtime;
        return r != null && r.HostApi <= Store.HostApiVersion && Version.TryParse(r.Version, out _) ? r : null;
    }

    static string DirOf(string version) => Path.Combine(BaseDir, Version.Parse(version).ToString());

    /// <summary>该用的在线兼容层目录（要放在内置那份前面）；没有、没下载好或被改过返回 null。</summary>
    public static string? PyLibDir()
    {
        try
        {
            var r = Wanted();
            if (r == null) return null;
            var dir = DirOf(r.Version);
            var lib = Path.Combine(dir, "pylib");
            return File.Exists(Path.Combine(lib, "pyrevit", "__init__.py")) && PkgSig.CheckDir(dir).Level == SigLevel.Verified ? lib : null;
        }
        catch { return null; }
    }

    /// <summary>读完商店清单后在后台调用：清单指定的版本本机还没有就下载。失败不提示，下次再试。</summary>
    public static async Task EnsureAsync()
    {
        try
        {
            var r = Wanted();
            if (r == null || string.IsNullOrWhiteSpace(r.Download) || string.IsNullOrWhiteSpace(r.Sha256) || PyLibDir() != null) return;
            var bytes = await Store.ReadBytesAsync(Store.ResolveUrl(Store.LoadConfig().CatalogUrl, r.Download));
            if (!string.Equals(Store.Sha256Hex(bytes), r.Sha256.Trim(), StringComparison.OrdinalIgnoreCase)) return;
            Install(bytes, r.Version);
        }
        catch { }
    }

    internal static bool Install(byte[] bytes, string version)
    {
        var dir = DirOf(version);
        var tmp = dir + ".new";
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            if (PkgSig.CheckZip(zip).Level != SigLevel.Verified) return false;
            using (var s = (zip.GetEntry("plugin.json") ?? throw new InvalidDataException("缺少 plugin.json")).Open())
            {
                var m = System.Text.Json.JsonSerializer.Deserialize<Manifest>(s);
                // 签过名的普通插件不能冒充运行时包，也不能拿别的版本顶替
                if (m == null || m.Id != PackId || m.Version != version || m.HostApi > Store.HostApiVersion) return false;
            }
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            var root = Path.GetFullPath(tmp) + Path.DirectorySeparatorChar;
            foreach (var e in zip.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;
                var dest = Path.GetFullPath(Path.Combine(tmp, e.FullName));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return false;   // 防 zip-slip
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmp, dir);
            return true;
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { } }
    }

    /// <summary>启动时清掉不再使用的旧版本（运行中不删：打开着的小窗可能还在用）。</summary>
    public static void Cleanup()
    {
        try
        {
            if (!Directory.Exists(BaseDir)) return;
            var r = Wanted();
            var keep = r == null ? "" : DirOf(r.Version);
            foreach (var d in Directory.GetDirectories(BaseDir))
                if (!string.Equals(d, keep, StringComparison.OrdinalIgnoreCase)) try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
