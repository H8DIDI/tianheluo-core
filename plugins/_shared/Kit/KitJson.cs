using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace KaifaTools.Kit;

/// <summary>够用的 JSON 读写：对象是 Dictionary，数组是 List，数字是 double。</summary>
internal static class Json
{
    public static object? Parse(string s) { int i = 0; var v = Val(s, ref i); Ws(s, ref i); if (i < s.Length) throw new FormatException("JSON 后面有多余内容"); return v; }
    private static void Ws(string s, ref int i) { while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == '\uFEFF')) i++; }
    private static object? Val(string s, ref int i)
    {
        Ws(s, ref i); if (i >= s.Length) throw new FormatException("JSON 不完整"); char c = s[i]; if (c == '{') { var d = new Dictionary<string, object?>(); i++; Ws(s, ref i); if (s[i] == '}') { i++; return d; } while (true) { Ws(s, ref i); string k = Str(s, ref i); Ws(s, ref i); if (s[i++] != ':') throw new FormatException("JSON 缺冒号"); d[k] = Val(s, ref i); Ws(s, ref i); if (s[i] == ',') { i++; continue; } if (s[i++] == '}') return d; throw new FormatException("JSON 对象没有结束"); } }
        if (c == '[') { var l = new List<object?>(); i++; Ws(s, ref i); if (s[i] == ']') { i++; return l; } while (true) { l.Add(Val(s, ref i)); Ws(s, ref i); if (s[i] == ',') { i++; continue; } if (s[i++] == ']') return l; throw new FormatException("JSON 数组没有结束"); } } if (c == '"') return Str(s, ref i); foreach (var (w, v) in new (string, object?)[] { ("true", true), ("false", false), ("null", null) }) if (string.CompareOrdinal(s, i, w, 0, w.Length) == 0) { i += w.Length; return v; }
        int a = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++; return double.TryParse(s.Substring(a, i - a), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : throw new FormatException("JSON 里有不认识的内容");
    }
    private static string Str(string s, ref int i)
    {
        if (s[i++] != '"') throw new FormatException("JSON 缺引号"); var b = new StringBuilder(); while (i < s.Length) { char c = s[i++]; if (c == '"') return b.ToString(); if (c != '\\') { b.Append(c); continue; } c = s[i++]; if (c == 'u') { b.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; } else b.Append(c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => c }); } throw new FormatException("JSON 字符串没有结束");
    }
    public static string Quote(string s) { var b = new StringBuilder("\""); foreach (char c in s) if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c == '\n') b.Append("\\n"); else if (c < 32) b.Append($"\\u{(int)c:x4}"); else b.Append(c); return b.Append('"').ToString(); }
    /// <summary>按路径取：Get(o, "choices", 0, "message", "content")，取不到返回 null。</summary>
    public static object? Get(object? o, params object[] path) { foreach (var p in path) o = p is int i ? o is List<object?> l && i < l.Count ? l[i] : null : o is Dictionary<string, object?> d && d.TryGetValue((string)p, out var v) ? v : null; return o; }
}

/// <summary>同步网络请求。出错时把服务器说的原因带出来。</summary>
internal static class Web
{
    public static byte[] Send(string method, string url, byte[]? body = null, string type = "application/json", string bearer = "", int seconds = 60)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#pragma warning disable SYSLIB0014
        var r = (HttpWebRequest)WebRequest.Create(url);
#pragma warning restore SYSLIB0014
        r.Method = method; r.Timeout = r.ReadWriteTimeout = seconds * 1000; r.UserAgent = "Tianheluo-Plugin"; r.Accept = "*/*"; if (bearer.Length > 0) r.Headers["Authorization"] = "Bearer " + bearer; try { if (body != null) { r.ContentType = type; using var w = r.GetRequestStream(); w.Write(body, 0, body.Length); } using var a = r.GetResponse(); return All(a); }
        catch (WebException ex) { string m = ex.Status == WebExceptionStatus.Timeout ? "超时了，服务器没有在规定时间内回应。" : ex.Message; if (ex.Response is HttpWebResponse h) { string t = Encoding.UTF8.GetString(All(h)); try { t = (Json.Get(Json.Parse(t), "error", "message") ?? Json.Get(Json.Parse(t), "message") ?? t).ToString() ?? t; } catch (FormatException) { } m = $"服务器返回 {(int)h.StatusCode}：{(t.Length > 300 ? t.Substring(0, 300) : t)}"; } throw new KitException("网络请求失败。" + m); }
        catch (UriFormatException) { throw new KitException("网址写法不对：" + url); }
    }
    public static object? GetJson(string url, int seconds = 30) => ToJson(Send("GET", url, null, "", "", seconds));
    public static object? PostJson(string url, string json, string key, int seconds = 120) => ToJson(Send("POST", url, Encoding.UTF8.GetBytes(json), "application/json", key, seconds));
    public static object? ToJson(byte[] b) { try { return Json.Parse(Encoding.UTF8.GetString(b)); } catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException) { throw new KitException("服务器返回的内容看不懂，检查一下接口网址。"); } }
    private static byte[] All(WebResponse a) { using var s = a.GetResponseStream(); using var m = new MemoryStream(); s!.CopyTo(m); return m.ToArray(); }
}
