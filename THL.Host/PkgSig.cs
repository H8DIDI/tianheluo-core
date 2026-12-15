using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace THL.Host;

/// <summary>插件签名状态：已认证（天河落签名有效）/ 未签名（自己开发或别处来的）/ 签名不符（被改过）。</summary>
public enum SigLevel { Unsigned, Verified, Bad }

public sealed class SigResult
{
    public SigLevel Level { get; init; }
    public string Detail { get; init; } = "";
    public static readonly SigResult None = new() { Level = SigLevel.Unsigned, Detail = "没有天河落签名" };
}

/// <summary>
/// 插件包签名校验。签名端是 tools/thl_sign.py（私钥只在维护者电脑上），这里只有公钥：只能验，不能签。
/// 包里的 signature.json 列出除它以外每个文件的 SHA-256，并对清单做 ECDSA P-256 签名（r||s）。
/// 规则：商店安装必须「已认证」；本地 .thlp 未签名也能装（直接安装，不弹确认框）；「签名不符」一律拒绝。
/// </summary>
internal static class PkgSig
{
    // 天河落插件签名公钥（2026-12-12 生成，kid 是公钥指纹前 16 位）。换密钥要同时发布新宿主。
    const string Kid = "407ebdfea94ebae3";
    const string PubX = "ZR2YYV0RXBwXQhSGhE117OZ02vMoht/hpFE6JMlHJcI=";
    const string PubY = "Kum2f1uKPpFVAgTVY1qCg3nr+pifMWJXgfhZ090cQHU=";

    public const string FileName = "signature.json";
    const string Magic = "THL-SIG-1\n";

    // 文件夹校验时，清单外多出来的这类文件视为「被改过」（可能被插件加载执行）；其它多出来的文件（日志、缓存）不管
    static readonly HashSet<string> CodeExt = new(StringComparer.OrdinalIgnoreCase) { ".py", ".dll", ".exe", ".ps1", ".bat", ".cmd", ".js", ".vbs" };

    /// <summary>校验 .thlp（zip）。</summary>
    public static SigResult CheckZip(ZipArchive zip)
    {
        var sigEntry = zip.GetEntry(FileName);
        if (sigEntry == null) return SigResult.None;
        string text;
        using (var r = new StreamReader(sigEntry.Open(), Encoding.UTF8)) text = r.ReadToEnd();
        var actual = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
        {
            if (string.IsNullOrEmpty(e.Name) || e.FullName == FileName) continue;
            using var s = e.Open();
            actual[e.FullName.Replace('\\', '/')] = Hash(s);
        }
        return Check(text, actual, extra => true);
    }

    /// <summary>校验已安装的插件文件夹（结果按文件大小和修改时间缓存，文件没变就不重算）。</summary>
    public static SigResult CheckDir(string dir)
    {
        try
        {
            var sigPath = Path.Combine(dir, FileName);
            if (!File.Exists(sigPath)) return SigResult.None;
            var files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar).Contains("__pycache__") && !f.EndsWith(".pyc", StringComparison.OrdinalIgnoreCase))
                .Select(f => new FileInfo(f)).OrderBy(f => f.FullName, StringComparer.Ordinal).ToList();
            var stamp = string.Join("|", files.Select(f => f.FullName + ":" + f.Length + ":" + f.LastWriteTimeUtc.Ticks));
            if (_cache.TryGetValue(dir, out var c) && c.Stamp == stamp) return c.Result;

            var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var actual = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in files)
            {
                var rel = f.FullName.Substring(root.Length).Replace('\\', '/');
                if (rel == FileName) continue;
                using var s = f.OpenRead();
                actual[rel] = Hash(s);
            }
            var res = Check(File.ReadAllText(sigPath, Encoding.UTF8), actual, rel => CodeExt.Contains(Path.GetExtension(rel)));
            _cache[dir] = (stamp, res);
            return res;
        }
        catch (Exception ex) { return new SigResult { Level = SigLevel.Bad, Detail = "无法校验：" + ex.Message }; }
    }

    static readonly ConcurrentDictionary<string, (string Stamp, SigResult Result)> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="extraMatters">清单外多出来的文件是否算「被改过」</param>
    static SigResult Check(string sigJson, Dictionary<string, string> actual, Func<string, bool> extraMatters)
    {
        List<(string Path, string Sha)> listed;
        byte[] sig;
        try
        {
            using var doc = JsonDocument.Parse(sigJson);
            var root = doc.RootElement;
            if (root.GetProperty("v").GetInt32() != 1 || root.GetProperty("alg").GetString() != "ES256")
                return Bad("签名格式不受支持（请更新宿主）");
            if (root.GetProperty("kid").GetString() != Kid) return Bad("不是天河落的签名");
            listed = root.GetProperty("files").EnumerateArray().Select(a => (a[0].GetString() ?? "", a[1].GetString() ?? "")).ToList();
            sig = Convert.FromBase64String(root.GetProperty("sig").GetString() ?? "");
        }
        catch (Exception) { return Bad("signature.json 损坏"); }

        var sb = new StringBuilder(Magic);
        foreach (var (p, h) in listed) sb.Append(p).Append('\n').Append(h).Append('\n');
        bool ok;
        try
        {
            using var ec = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = Convert.FromBase64String(PubX), Y = Convert.FromBase64String(PubY) },
            });
            ok = sig.Length == 64 && ec.VerifyData(Encoding.UTF8.GetBytes(sb.ToString()), sig, HashAlgorithmName.SHA256);
        }
        catch (Exception) { ok = false; }
        if (!ok) return Bad("签名无效（清单被改过，或不是天河落签的）");

        foreach (var (p, h) in listed)
        {
            if (!actual.TryGetValue(p, out var got)) return Bad("缺少文件 " + p);
            if (!string.Equals(got, h, StringComparison.OrdinalIgnoreCase)) return Bad("文件被改过：" + p);
        }
        var names = new HashSet<string>(listed.Select(l => l.Path), StringComparer.Ordinal);
        var extra = actual.Keys.FirstOrDefault(k => !names.Contains(k) && extraMatters(k));
        if (extra != null) return Bad("多出了签名清单外的文件：" + extra);
        return new SigResult { Level = SigLevel.Verified, Detail = "天河落认证" };
    }

    static SigResult Bad(string why) => new() { Level = SigLevel.Bad, Detail = why };

    static string Hash(Stream s)
    {
        using var h = SHA256.Create();
        var sb = new StringBuilder(64);
        foreach (var b in h.ComputeHash(s)) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}
