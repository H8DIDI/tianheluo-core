# ---- zu_client（天河落共用片段：族库 zu.tianheluo.com 客户端，打包时内联进脚本）----------------
# 只访问 ZU_BASE 这一个地址：上传族文件（multipart）、查列表（JSON）、下载文件。
# 2018–2024（.NET Framework）和 2025+（.NET 8）都用 WebClient，.NET 8 里它在单独的程序集。
import clr as _zc_clr
for _zc_asm in ("System.Private.Uri", "System.Runtime", "System.Net.WebClient", "System.Net.ServicePoint",
                "System.Net.Requests", "System.Net.Primitives", "System.Collections.Specialized"):
    try:
        _zc_clr.AddReference(_zc_asm)
    except Exception:
        pass
import json as _zc_json
import System as _zc_System

ZU_BASE = "https://zu.tianheluo.com"
ZU_UA = "THL-Zu-Client/0.2 (Revit)"


def _zc_tls():
    try:
        _zc_System.Net.ServicePointManager.SecurityProtocol = (
            _zc_System.Net.ServicePointManager.SecurityProtocol | _zc_System.Net.SecurityProtocolType.Tls12)
    except Exception:
        pass


def _zc_wc():
    _zc_tls()
    wc = _zc_System.Net.WebClient()
    wc.Headers.Add("User-Agent", ZU_UA)
    wc.Headers.Add("X-THL-Client", "revit-plugin")
    wc.Encoding = _zc_System.Text.Encoding.UTF8
    return wc


def _zc_err_text(ex):
    """WebException → 服务器返回的错误说明（JSON 的 error 字段）或异常文字。"""
    try:
        resp = ex.Response
        if resp is not None:
            sr = _zc_System.IO.StreamReader(resp.GetResponseStream(), _zc_System.Text.Encoding.UTF8)
            body = sr.ReadToEnd()
            try:
                return _zc_json.loads(body).get("error") or body[:200]
            except Exception:
                return body[:200] or str(ex.Message)
    except Exception:
        pass
    try:
        return str(ex.Message)
    except Exception:
        return str(ex)


def zu_multipart(fields, files):
    """fields: {名: 文字}；files: [(字段名, 文件名, bytes 或 本地路径)] → (body bytes(.NET), content-type)。"""
    boundary = "----THLZu" + _zc_System.Guid.NewGuid().ToString("N")
    ms = _zc_System.IO.MemoryStream()
    enc = _zc_System.Text.Encoding.UTF8

    def w(s):
        b = enc.GetBytes(s)
        ms.Write(b, 0, b.Length)

    for k, v in fields.items():
        if v is None:
            continue
        w("--%s\r\nContent-Disposition: form-data; name=\"%s\"\r\n\r\n%s\r\n" % (boundary, k, v))
    for name, fname, data in files:
        safe = (fname or "file").replace("\"", "_").replace("\r", "").replace("\n", "")
        w("--%s\r\nContent-Disposition: form-data; name=\"%s\"; filename=\"%s\"\r\nContent-Type: application/octet-stream\r\n\r\n"
          % (boundary, name, safe))
        if isinstance(data, str):
            data = _zc_System.IO.File.ReadAllBytes(data)
        ms.Write(data, 0, data.Length)
        w("\r\n")
    w("--%s--\r\n" % boundary)
    return ms.ToArray(), "multipart/form-data; boundary=" + boundary


def zu_upload(path, fname, fields=None, thumb_png=None):
    """上传一个文件 → (ok, dict 或 错误文字)。dict 里 new=False 表示族库里已有同一个文件。"""
    files = [("file", fname, path)]
    if thumb_png is not None:
        files.append(("thumb", "thumb.png", thumb_png))
    body, ctype = zu_multipart(fields or {}, files)
    wc = _zc_wc()
    wc.Headers.Add("Content-Type", ctype)
    wc.Headers.Add("Accept", "application/json")
    try:
        raw = wc.UploadData(ZU_BASE + "/upload?json=1", "POST", body)
        d = _zc_json.loads(_zc_System.Text.Encoding.UTF8.GetString(raw))
        return bool(d.get("ok")), d if d.get("ok") else d.get("error", u"上传失败")
    except _zc_System.Net.WebException as ex:
        return False, _zc_err_text(ex)
    except Exception as ex:
        return False, str(ex)


def zu_get_json(path_and_query):
    """GET 族库接口 → dict；失败抛 RuntimeError(说明)。"""
    wc = _zc_wc()
    wc.Headers.Add("Accept", "application/json")
    try:
        return _zc_json.loads(wc.DownloadString(ZU_BASE + path_and_query))
    except _zc_System.Net.WebException as ex:
        raise RuntimeError(_zc_err_text(ex))


def zu_download(path, local_file):
    """下载族库文件（path 如 /f/12/download）到本地。失败抛 RuntimeError。"""
    wc = _zc_wc()
    try:
        wc.DownloadFile(ZU_BASE + path, local_file)
    except _zc_System.Net.WebException as ex:
        raise RuntimeError(_zc_err_text(ex))


def zu_query(params):
    """{q, disc, maxver, kind, page, size...} → URL 查询串（中文做 URL 编码）。"""
    parts = []
    for k, v in params.items():
        if v in (None, ""):
            continue
        parts.append("%s=%s" % (k, _zc_System.Uri.EscapeDataString(u"%s" % v)))
    return "&".join(parts)
