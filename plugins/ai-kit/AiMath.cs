using System.Text;
using KaifaTools.Kit;

namespace KaifaTools.AiKit;

/// <summary>拼 OpenAI 兼容接口的请求、读回复。</summary>
internal static class AiMath
{
    /// <summary>用户可能填到 /v1、/chat/completions 或只填域名，统一成接口根地址。</summary>
    public static string Base(string url) { url = url.Trim().TrimEnd('/'); foreach (var t in new[] { "/chat/completions", "/images/edits", "/images/generations", "/models" }) if (url.EndsWith(t, StringComparison.OrdinalIgnoreCase)) url = url.Substring(0, url.Length - t.Length); if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url; return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.AbsolutePath == "/" ? url + "/v1" : url; }
    public static string Chat(string model, string system, string user, string imageBase64 = "") => $"{{\"model\":{Kit.Json.Quote(model)},\"messages\":[{{\"role\":\"system\",\"content\":{Kit.Json.Quote(system)}}},{{\"role\":\"user\",\"content\":{(imageBase64.Length == 0 ? Kit.Json.Quote(user) : $"[{{\"type\":\"text\",\"text\":{Kit.Json.Quote(user)}}},{{\"type\":\"image_url\",\"image_url\":{{\"url\":\"data:image/png;base64,{imageBase64}\"}}}}]")}}}]}}";
    public static string Answer(object? o) => Kit.Json.Get(o, "choices", 0, "message", "content") switch { string s when s.Trim().Length > 0 => s.Trim(), List<object?> l => string.Concat(l.Select(x => Kit.Json.Get(x, "text")?.ToString())), _ => throw new KitException("服务器没有给出文字。换个模型试试。") };
    public static byte[] Form(string boundary, IEnumerable<(string K, string V)> fields, string fileKey, string fileName, byte[] file) { var b = new List<byte>(); void S(string s) => b.AddRange(Encoding.UTF8.GetBytes(s)); foreach (var (k, v) in fields) S($"--{boundary}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n"); S($"--{boundary}\r\nContent-Disposition: form-data; name=\"{fileKey}\"; filename=\"{fileName}\"\r\nContent-Type: image/png\r\n\r\n"); b.AddRange(file); S($"\r\n--{boundary}--\r\n"); return b.ToArray(); }
    /// <summary>译文按「编号|文字」逐行返回，少行、乱序都能对上。</summary>
    public static Dictionary<int, string> Numbered(string s) { var r = new Dictionary<int, string>(); foreach (var l in s.Split('\n')) { int i = l.IndexOf('|'); if (i > 0 && int.TryParse(l.Substring(0, i).Trim().Trim('`', '*', '.'), out int n) && l.Length > i + 1) r[n] = l.Substring(i + 1).Trim(); } return r; }
    public static string Number(IList<string> l, int from) => string.Join("\n", l.Select((x, i) => $"{from + i}|{x.Replace("\r", "").Replace("\n", " ⏎ ")}"));
}
