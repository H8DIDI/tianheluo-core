# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "局域网\n扫码看模型"
__author__ = "tianheluo"
__doc__ = ("在 Revit 里开一个只在局域网里能访问的小网站：同一个 WiFi / 内网的手机、平板、别的电脑扫二维码就能\n"
           "① 转着看、走进去看当前三维视图的模型（不用装软件）；② 浏览和下载你指定的一个文件夹（出图 PDF、照片、报告）。\n"
           "带随机访问码，只有扫到码的人能打开；关掉小窗就停止。只读，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import random

MIME = {
    ".html": "text/html; charset=utf-8", ".htm": "text/html; charset=utf-8", ".txt": "text/plain; charset=utf-8",
    ".csv": "text/csv; charset=utf-8", ".json": "application/json; charset=utf-8", ".pdf": "application/pdf",
    ".png": "image/png", ".jpg": "image/jpeg", ".jpeg": "image/jpeg", ".gif": "image/gif", ".webp": "image/webp",
    ".svg": "image/svg+xml", ".mp4": "video/mp4", ".xlsx": "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    ".docx": "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".zip": "application/zip",
}
SAFE = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_.~/"


def make_token(n=6, rng=None):
    rng = rng or random.SystemRandom()
    chars = "abcdefghjkmnpqrstuvwxyz23456789"
    return "".join(rng.choice(chars) for _ in range(n))


def url_quote(s):
    out = []
    for b in s.encode("utf-8"):
        ch = chr(b)
        out.append(ch if ch in SAFE else "%%%02X" % b)
    return "".join(out)


def url_unquote(s):
    raw = bytearray()
    s = s.replace("+", " ")
    i = 0
    hexd = "0123456789abcdefABCDEF"
    while i < len(s):
        h = s[i + 1:i + 3]
        if s[i] == "%" and len(h) == 2 and h[0] in hexd and h[1] in hexd:
            raw.append(int(h, 16))
            i += 3
        else:
            raw.extend(s[i].encode("utf-8"))
            i += 1
    return bytes(raw).decode("utf-8", "replace")


def parse_request(head):
    """请求头文字 → (方法, 路径, {查询参数})；格式不对返回 None。"""
    line = head.split("\r\n", 1)[0].split("\n", 1)[0]
    parts = line.split(" ")
    if len(parts) < 2:
        return None
    method, target = parts[0].upper(), parts[1]
    path, _, qs = target.partition("?")
    q = {}
    for kv in qs.split("&"):
        if not kv:
            continue
        k, _, v = kv.partition("=")
        q[url_unquote(k)] = url_unquote(v)
    return method, url_unquote(path), q


def safe_parts(rel):
    """「/f/」后面的相对路径 → 路径片段列表；有 .. 或盘符等越界写法返回 None。"""
    parts = [p for p in rel.replace("\\", "/").split("/") if p not in ("", ".")]
    for p in parts:
        if p == ".." or ":" in p or p.startswith("~"):
            return None
    return parts


def mime_of(name):
    i = name.rfind(".")
    return MIME.get(name[i:].lower() if i >= 0 else "", "application/octet-stream")


def pick_ip(ips):
    """本机多个 IPv4 里挑一个最像局域网的：192.168 > 10 > 172.16~31 > 其它；排除 127 和 169.254。"""
    def rank(ip):
        if ip.startswith("192.168."):
            return 0
        if ip.startswith("10."):
            return 1
        p = ip.split(".")
        if p[0] == "172" and len(p) > 1 and p[1].isdigit() and 16 <= int(p[1]) <= 31:
            return 2
        return 3
    good = [ip for ip in ips if ip and not ip.startswith("127.") and not ip.startswith("169.254.")]
    return sorted(good, key=lambda ip: (rank(ip), ip))[0] if good else None


def human_bytes(n):
    if n >= 1 << 30:
        return "%.1f GB" % (n / float(1 << 30))
    if n >= 1 << 20:
        return "%.1f MB" % (n / float(1 << 20))
    return "%d KB" % max(1, (n + 1023) // 1024)


def esc(s):
    return ("%s" % s).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\"", "&quot;")


PAGE = """<!doctype html><html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1"><title>%(title)s</title>
<style>body{margin:0;font:15px/1.6 "Microsoft YaHei",system-ui,sans-serif;background:#f4f6fa;color:#1d2433}
header{background:#1b1f27;color:#fff;padding:14px 18px}header b{font-size:17px}header small{display:block;opacity:.65}
main{padding:12px 14px;max-width:820px;margin:auto}a.card{display:block;background:#fff;border-radius:12px;padding:14px 16px;margin:10px 0;
color:inherit;text-decoration:none;box-shadow:0 1px 3px #0001}a.card b{color:#2f6fe0}ul{list-style:none;padding:0;margin:0}
li a{display:flex;justify-content:space-between;gap:10px;background:#fff;border-radius:10px;padding:11px 14px;margin:6px 0;color:inherit;text-decoration:none}
li span{opacity:.55;white-space:nowrap}h3{margin:18px 4px 6px;font-size:14px;opacity:.7}</style></head><body>
<header><b>%(title)s</b><small>天河落 · 局域网分享，只读</small></header><main>%(body)s</main></body></html>"""


def render_page(title, has_model, rel_parts, entries, token):
    """首页或某个子文件夹的页面。entries: [(名字, 是文件夹, 字节数)]。"""
    k = "?k=" + url_quote(token)
    body = []
    if not rel_parts and has_model:
        body.append('<a class="card" href="/model%s"><b>▶ 打开三维模型</b><br>转着看、双指缩放、点构件看属性；漫游模式下双指上推前进。</a>' % k)
    if entries is not None:
        where = "/".join(rel_parts)
        body.append("<h3>%s</h3><ul>" % esc("共享文件夹" + (" / " + where if where else "")))
        if rel_parts:
            up = "/".join(rel_parts[:-1])
            body.append('<li><a href="/f/%s%s"><b>⬑ 上一级</b><span></span></a></li>' % (url_quote(up + "/" if up else ""), k))
        for name, is_dir, size in sorted(entries, key=lambda t: (not t[1], t[0].lower())):
            href = "/f/" + url_quote("/".join(rel_parts + [name]) + ("/" if is_dir else ""))
            body.append('<li><a href="%s%s"><b>%s</b><span>%s</span></a></li>'
                        % (href, k, esc(name + ("/" if is_dir else "")), "文件夹" if is_dir else human_bytes(size)))
        if not entries:
            body.append("<li><a><b>（空）</b><span></span></a></li>")
        body.append("</ul>")
    return PAGE % {"title": esc(title), "body": "".join(body)}


def http_head(code, ctype, length, extra=None):
    reason = {200: "OK", 403: "Forbidden", 404: "Not Found", 400: "Bad Request", 405: "Method Not Allowed"}.get(code, "OK")
    lines = ["HTTP/1.1 %d %s" % (code, reason), "Content-Type: %s" % ctype, "Content-Length: %d" % length,
             "Connection: close", "Cache-Control: no-store", "X-Content-Type-Options: nosniff"]
    lines += extra or []
    return ("\r\n".join(lines) + "\r\n\r\n").encode("utf-8")


# ============================================================
# Revit
# ============================================================
import io
import os
import tempfile
import clr
clr.AddReference('RevitAPI')
clr.AddReference('PresentationFramework')
clr.AddReference('PresentationCore')
clr.AddReference('WindowsBase')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms, script
import json
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/web_viewer.py
# @include _shared/wv_mesh.py
# @include _shared/qr_core.py
# @include _shared/thl_panel.py

import System
from System.Net import Dns, IPAddress
from System.Net.Sockets import TcpListener, AddressFamily
import System.Threading as TH
import System.Windows as W
import System.Windows.Controls as WC
import System.Windows.Media as WM
import System.Windows.Media.Imaging as WMI

TITLE = "局域网扫码看模型"
PANEL_KEY = "lan-view"
PORTS = list(range(8765, 8776))


def _arr(b):
    return System.Array[System.Byte](b)


def local_ips():
    out = []
    try:
        for a in Dns.GetHostEntry(Dns.GetHostName()).AddressList:
            if a.AddressFamily == AddressFamily.InterNetwork:
                out.append(a.ToString())
    except Exception:
        pass
    return out


def _cfg():
    return script.get_universal_data_file("lan-view", "json")


def _clip_share(s, t):
    s.Frame(s.Ink, 26, 26, 110, 90)
    s.Text(u'Revit', 81, 64, s.Ink, 12)
    s.Button(u'开始分享', 44, 124, 76, 0.2 < t < 0.35)
    if t > 0.45:
        s.Frame(s.Blue, 190, 28, 54, 100)
        for i in range(3):
            s.Box(s.Ink, 200 + i * 14, 52, 8, 8)
            s.Box(s.Ink, 200, 52 + i * 14, 8, 8)
        s.Text(u'扫码', 217, 108, s.Blue, 11)
    s.Done(t)


def ask(doc):
    """一个窗口选好：分享哪个三维视图、要不要带一个文件夹。返回 (视图或 None, 文件夹或 None)；取消返回 None。"""
    try:
        with io.open(_cfg(), "r", encoding="utf-8") as fp:
            st = json.load(fp)
    except Exception:
        st = {}
    views = sorted((x for x in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not x.IsTemplate and not x.IsPerspective),
                   key=lambda x: x.Name)
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(520, 196)

    def ctl(cls, x, y, w, h, text=None):
        c = cls()
        if text is not None:
            c.Text = text
        c.Location = SD.Point(x, y)
        c.Size = SD.Size(w, h)
        f.Controls.Add(c)
        return c

    ctl(WF.Label, 14, 10, 492, 36, "手机和这台电脑连同一个 WiFi，扫码就能看。第一次弹 Windows 防火墙提示时选「允许」。")
    cm = ctl(WF.CheckBox, 14, 54, 120, 24, "分享模型")
    cv = ctl(WF.ComboBox, 140, 55, 366, 24)
    cv.DropDownStyle = WF.ComboBoxStyle.DropDownList
    for v in views:
        cv.Items.Add(v.Name)
    act = doc.ActiveView
    cur = [i for i, v in enumerate(views) if v.Id == act.Id] or [i for i, v in enumerate(views) if v.Name in ("{三维}", "{3D}")]
    if views:
        cv.SelectedIndex = cur[0] if cur else 0
    cm.Checked = bool(views) and st.get("model", True)
    cm.Enabled = bool(views)
    cf = ctl(WF.CheckBox, 14, 90, 120, 24, "分享文件夹")
    tf = ctl(WF.TextBox, 140, 91, 280, 24, st.get("folder") or "")
    tf.ReadOnly = True
    bf = ctl(WF.Button, 426, 89, 80, 27, "选一个")
    cf.Checked = bool(st.get("share_folder")) and os.path.isdir(tf.Text)
    msg = ctl(WF.Label, 14, 122, 492, 22, "" if views else "工程里没有三维视图，只能分享文件夹。")
    ok = ctl(WF.Button, 396, 150, 110, 34, "开始分享")
    got = []

    def choose(s, e):
        d = WF.FolderBrowserDialog()
        d.SelectedPath = tf.Text
        if d.ShowDialog() == WF.DialogResult.OK:
            tf.Text = d.SelectedPath
            cf.Checked = True

    def run(s, e):
        if cf.Checked and not os.path.isdir(tf.Text):
            choose(s, e)
            if not os.path.isdir(tf.Text):
                return
        if not cm.Checked and not cf.Checked:
            msg.Text = "模型和文件夹至少勾一个。"
            return
        got.append((views[cv.SelectedIndex] if cm.Checked else None, tf.Text if cf.Checked else None))
        try:
            with io.open(_cfg(), "w", encoding="utf-8") as fp:
                fp.write("%s" % json.dumps({"model": bool(cm.Checked), "share_folder": bool(cf.Checked), "folder": tf.Text}, ensure_ascii=False))
        except Exception:
            pass
        f.Close()

    bf.Click += choose
    ok.Click += run
    lk_help(f, TITLE, [lk_clip(u'扫码看模型', u'点「开始分享」出二维码，手机扫一下就能转着看；关掉小窗就停止。', _clip_share)], 14, 152, 78, 28)
    f.AcceptButton = ok
    lk_apply(f, ok)
    ff_fit(f)
    f.ShowDialog()
    return got[0] if got else None


def export_model(doc, view, title, path):
    els = list(DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
    ex = Exporter(doc, view, 1500000)
    with forms.ProgressBar(title="正在准备模型网页…", cancellable=True) as pb:
        for i, e in enumerate(els):
            if pb.cancelled:
                return None
            if i % 50 == 0:
                pb.update_progress(i, len(els))
            try:
                ex.add(e)
            except Exception:
                pass
            if ex.truncated:
                break
    if not ex.elems:
        return None
    html = wv_html(pack(ex.groups, ex.cats, ex.elems, title), title)
    with io.open(path, "w", encoding="utf-8") as f:
        f.write(html)
    return ex


class Server(object):
    """后台线程里跑的极简 HTTP 服务（只读）。线程里绝不能抛异常出去，否则会带崩 Revit。"""

    def __init__(self, title, model_path, folder, token):
        self.title = title
        self.model_path = model_path
        self.folder = folder
        self.token = token
        self.listener = None
        self.port = None
        self.running = False
        self.hits = 0
        self.last = ""

    def start(self):
        for p in PORTS:
            try:
                ls = TcpListener(IPAddress.Any, p)
                ls.Start()
                self.listener, self.port = ls, p
                break
            except Exception:
                continue
        if self.listener is None:
            raise Exception("端口 %d~%d 都被占用了" % (PORTS[0], PORTS[-1]))
        self.running = True
        t = TH.Thread(TH.ThreadStart(self._loop))
        t.IsBackground = True
        t.Start()

    def stop(self):
        self.running = False
        try:
            self.listener.Stop()
        except Exception:
            pass

    def _loop(self):
        while self.running:
            try:
                c = self.listener.AcceptTcpClient()
            except Exception:
                break
            try:
                TH.ThreadPool.QueueUserWorkItem(TH.WaitCallback(self._handle_safe), c)
            except Exception:
                try:
                    c.Close()
                except Exception:
                    pass

    def _handle_safe(self, c):
        try:
            self._handle(c)
        except Exception:
            pass
        try:
            c.Close()
        except Exception:
            pass

    def _send(self, st, code, ctype, body):
        data = body.encode("utf-8") if not isinstance(body, bytes) else body
        h = _arr(http_head(code, ctype, len(data)))
        st.Write(h, 0, h.Length)
        if data:
            d = _arr(data)
            st.Write(d, 0, d.Length)

    def _handle(self, c):
        c.ReceiveTimeout = 8000
        c.SendTimeout = 60000
        st = c.GetStream()
        buf = System.Array.CreateInstance(System.Byte, 8192)
        got = bytearray()
        while len(got) < 16384:
            n = st.Read(buf, 0, buf.Length)
            if n <= 0:
                break
            got.extend(bytearray(buf[i] for i in range(n)))
            if b"\r\n\r\n" in got:
                break
        req = parse_request(bytes(got).decode("utf-8", "replace"))
        if req is None:
            return self._send(st, 400, "text/plain; charset=utf-8", "bad request")
        method, path, q = req
        if method not in ("GET", "HEAD"):
            return self._send(st, 405, "text/plain; charset=utf-8", "只读")
        if path == "/favicon.ico":
            return self._send(st, 404, "text/plain", "")
        if q.get("k") != self.token:
            return self._send(st, 403, "text/html; charset=utf-8",
                              "<meta name=viewport content='width=device-width'><h3>需要访问码</h3><p>请扫 Revit 里显示的二维码打开。</p>")
        self.hits += 1
        self.last = path
        if path == "/":
            return self._send(st, 200, "text/html; charset=utf-8",
                              render_page(self.title, bool(self.model_path), [], self._list([]), self.token))
        if path == "/model" and self.model_path:
            return self._file(st, self.model_path, method)
        if path.startswith("/f/") and self.folder:
            parts = safe_parts(path[3:])
            if parts is None:
                return self._send(st, 403, "text/plain; charset=utf-8", "forbidden")
            full = os.path.join(self.folder, *parts) if parts else self.folder
            if os.path.isdir(full):
                return self._send(st, 200, "text/html; charset=utf-8",
                                  render_page(self.title, bool(self.model_path), parts, self._list(parts), self.token))
            if os.path.isfile(full):
                return self._file(st, full, method)
        return self._send(st, 404, "text/plain; charset=utf-8", "没有这个文件")

    def _list(self, parts):
        if not self.folder:
            return None
        d = os.path.join(self.folder, *parts) if parts else self.folder
        out = []
        try:
            for n in os.listdir(d):
                if n.startswith(".") or n.startswith("~$"):
                    continue
                p = os.path.join(d, n)
                isd = os.path.isdir(p)
                out.append((n, isd, 0 if isd else os.path.getsize(p)))
        except Exception:
            pass
        return out

    def _file(self, st, full, method):
        size = System.IO.FileInfo(full).Length
        name = os.path.basename(full)
        extra = []
        ct = mime_of(name)
        if ct == "application/octet-stream":
            extra.append("Content-Disposition: attachment; filename*=UTF-8''" + url_quote(name))
        h = _arr(http_head(200, ct, size, extra))
        st.Write(h, 0, h.Length)
        if method == "HEAD":
            return
        fs = System.IO.File.OpenRead(full)
        try:
            fs.CopyTo(st, 65536)
        finally:
            fs.Close()


def qr_image(text, scale=6):
    m = qr_matrix(text)
    n = len(m)
    q = 4
    size = (n + 2 * q) * scale
    px = bytearray([255]) * (size * size)
    for r in range(n):
        for c in range(n):
            if m[r][c]:
                y0 = (r + q) * scale
                x0 = (c + q) * scale
                for y in range(y0, y0 + scale):
                    base = y * size
                    for x in range(x0, x0 + scale):
                        px[base + x] = 0
    arr = _arr(bytes(px))
    return WMI.BitmapSource.Create(size, size, 96, 96, WM.PixelFormats.Gray8, None, arr, size)


def show_panel(srv, url, note):
    win = W.Window()
    win.Title = TITLE
    win.Width = 380
    win.SizeToContent = W.SizeToContent.Height
    win.ResizeMode = W.ResizeMode.CanMinimize
    win.FontFamily = WM.FontFamily("Microsoft YaHei UI")
    sp = WC.StackPanel()
    sp.Margin = W.Thickness(14)
    t1 = WC.TextBlock()
    t1.Text = "同一个 WiFi / 内网的手机扫码打开："
    t1.FontWeight = W.FontWeights.Bold
    sp.Children.Add(t1)
    img = WC.Image()
    img.Source = qr_image(url)
    img.Width = 240
    img.Height = 240
    img.Margin = W.Thickness(0, 8, 0, 8)
    sp.Children.Add(img)
    tb = WC.TextBox()
    tb.Text = url
    tb.IsReadOnly = True
    sp.Children.Add(tb)
    info = WC.TextBlock()
    info.Text = note
    info.TextWrapping = W.TextWrapping.Wrap
    info.Margin = W.Thickness(0, 8, 0, 0)
    info.Foreground = WM.Brushes.DimGray
    sp.Children.Add(info)
    stat = WC.TextBlock()
    stat.Margin = W.Thickness(0, 6, 0, 0)
    stat.Text = "已打开 0 次"
    sp.Children.Add(stat)
    row = WC.StackPanel()
    row.Orientation = WC.Orientation.Horizontal
    row.Margin = W.Thickness(0, 10, 0, 0)
    b1 = WC.Button()
    b1.Content = "复制链接"
    b1.Padding = W.Thickness(12, 4, 12, 4)
    b2 = WC.Button()
    b2.Content = "停止分享"
    b2.Padding = W.Thickness(12, 4, 12, 4)
    b2.Margin = W.Thickness(10, 0, 0, 0)
    row.Children.Add(b1)
    row.Children.Add(b2)
    sp.Children.Add(row)
    win.Content = sp

    def err(ex):
        stat.Text = "出错：%s" % ex

    def copy(s, e):
        W.Clipboard.SetText(url)
        stat.Text = "链接已复制"

    def close(s, e):
        win.Close()

    def closed(s, e):
        srv.stop()
        try:
            timer.Stop()
        except Exception:
            pass

    def tick(s, e):
        stat.Text = "已打开 %d 次%s" % (srv.hits, ("，最近：" + srv.last) if srv.last else "")

    b1.Click += panel_safe(copy, err)
    b2.Click += panel_safe(close, err)
    win.Closed += panel_safe(closed, err)
    from System.Windows.Threading import DispatcherTimer
    timer = DispatcherTimer()
    timer.Interval = System.TimeSpan.FromSeconds(2)
    timer.Tick += panel_safe(tick, err)
    timer.Start()
    panel_owner(win)
    panel_register(PANEL_KEY, win)
    win.Show()


def main():
    if panel_existing(PANEL_KEY):
        return
    doc = revit.doc
    got = ask(doc)
    if got is None:
        return
    view, folder = got
    model_path = None
    title = doc.Title
    note = []
    if view is not None:
        try:
            proj = doc.ProjectInformation.Name or ""
        except Exception:
            proj = ""
        title = (proj or doc.Title) + " · " + view.Name
        model_path = os.path.join(tempfile.gettempdir(), "thl-lan-view-%s.html" % make_token(8))
        ex = export_model(doc, view, title, model_path)
        if ex is None:
            forms.alert("视图里没有可分享的模型构件。", title=TITLE)
            return
        note.append("模型：%d 个构件（%s）" % (len(ex.elems), human_bytes(os.path.getsize(model_path))))
        if ex.truncated:
            note.append("模型太大，只放了前 150 万个三角面；可用剖面框缩小范围。")
    if folder:
        note.append("文件夹：%s" % folder)
    ip = pick_ip(local_ips())
    if not ip:
        forms.alert("这台电脑没连上局域网（找不到 192.168 / 10.x 这类地址）。", title=TITLE)
        return
    token = make_token()
    srv = Server(title, model_path, folder, token)
    try:
        srv.start()
    except Exception as ex:
        forms.alert("开不了分享：%s" % ex, title=TITLE)
        return
    url = "http://%s:%d/?k=%s" % (ip, srv.port, token)
    note.append("关掉这个小窗就停止分享。要换模型或文件夹，关掉后重新运行。")
    show_panel(srv, url, "\n".join(note))


if __name__ == "__main__":
    main()
