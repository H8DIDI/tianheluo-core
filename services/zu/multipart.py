# -*- coding: utf-8 -*-
"""流式解析 multipart/form-data（Python 3.13 起标准库没有 cgi 了）。
文件字段边读边写进临时文件，不把 200 MB 的文件整个读进内存。"""
import os
import re
import tempfile

CHUNK = 1 << 16


class MultipartError(ValueError):
    pass


class Part(object):
    def __init__(self, name, filename, ctype):
        self.name = name
        self.filename = filename
        self.content_type = ctype
        self.value = b""          # 普通字段
        self.path = None          # 文件字段：临时文件路径
        self.size = 0
        self.fh = None


def _parse_disposition(line):
    out = {}
    for m in re.finditer(r'(\w+\*?)=("(?:[^"\\]|\\.)*"|[^;]*)', line):
        k, v = m.group(1).lower(), m.group(2).strip()
        if v.startswith('"') and v.endswith('"'):
            v = v[1:-1].replace('\\"', '"')
        out[k] = v
    if "filename*" in out:
        v = out["filename*"]
        if "''" in v:
            from urllib.parse import unquote
            enc, _, val = v.partition("''")
            try:
                out["filename"] = unquote(val, encoding=enc or "utf-8")
            except LookupError:
                out["filename"] = unquote(val)
    return out


def parse(rfile, content_type, length, max_bytes, tmpdir=None, max_field=1 << 20):
    """→ {字段名: Part}（同名字段取第一个）；所有文件字段按顺序另放在 parts["_files"]。超过 max_bytes 抛 MultipartError。"""
    m = re.search(r'boundary=("?)([^";]+)\1', content_type or "")
    if not m:
        raise MultipartError("缺少 boundary")
    if length is None or length < 0:
        raise MultipartError("缺少 Content-Length")
    if length > max_bytes:
        raise MultipartError("文件太大")
    boundary = b"--" + m.group(2).encode("latin-1")
    delim = b"\r\n" + boundary
    remaining = [length]

    def read(n):
        n = min(n, remaining[0])
        if n <= 0:
            return b""
        b = rfile.read(n)
        remaining[0] -= len(b)
        return b

    buf = b""
    # 跳到第一个 boundary
    while True:
        i = buf.find(boundary)
        if i >= 0:
            buf = buf[i + len(boundary):]
            break
        more = read(CHUNK)
        if not more:
            raise MultipartError("格式错误：找不到 boundary")
        buf = buf[-len(boundary):] + more
    parts = {}
    created = []
    try:
        while True:
            while len(buf) < 2:
                more = read(CHUNK)
                if not more:
                    raise MultipartError("格式错误：意外结束")
                buf += more
            if buf[:2] == b"--":
                break
            if buf[:2] == b"\r\n":
                buf = buf[2:]
            # 头部
            while b"\r\n\r\n" not in buf:
                more = read(CHUNK)
                if not more:
                    raise MultipartError("格式错误：头部不完整")
                buf += more
                if len(buf) > 16384:
                    raise MultipartError("头部太长")
            head, buf = buf.split(b"\r\n\r\n", 1)
            headers = {}
            for line in head.decode("utf-8", "replace").split("\r\n"):
                if ":" in line:
                    k, v = line.split(":", 1)
                    headers[k.strip().lower()] = v.strip()
            disp = _parse_disposition(headers.get("content-disposition", ""))
            part = Part(disp.get("name", ""), disp.get("filename"), headers.get("content-type", ""))
            is_file = part.filename is not None
            if is_file:
                fd, part.path = tempfile.mkstemp(prefix="zu_up_", dir=tmpdir)
                created.append(part.path)
                part.fh = os.fdopen(fd, "wb")
            chunks = []
            while True:
                i = buf.find(delim)
                if i >= 0:
                    data, buf = buf[:i], buf[i + len(delim):]
                    done = True
                else:
                    keep = len(delim)
                    data, buf = buf[:-keep] if len(buf) > keep else b"", buf[-keep:] if len(buf) > keep else buf
                    done = False
                if data:
                    part.size += len(data)
                    if is_file:
                        part.fh.write(data)
                    else:
                        if part.size > max_field:
                            raise MultipartError("字段太长")
                        chunks.append(data)
                if done:
                    break
                more = read(CHUNK)
                if not more:
                    raise MultipartError("格式错误：文件内容不完整")
                buf += more
            if is_file:
                part.fh.close()
                part.fh = None
            else:
                part.value = b"".join(chunks)
            if is_file:
                parts.setdefault("_files", []).append(part)
            if part.name and part.name not in parts:
                parts[part.name] = part
        # 读完剩下的（结尾 --\r\n）
        while remaining[0] > 0 and read(CHUNK):
            pass
        return parts
    except Exception:
        for p in created:
            try:
                os.unlink(p)
            except OSError:
                pass
        raise


def text(parts, name, default=u""):
    p = parts.get(name)
    if isinstance(p, list):
        return default
    if p is None or p.filename is not None:
        return default
    return p.value.decode("utf-8", "replace").strip()


def cleanup(parts):
    seen = list(parts.get("_files", [])) + [v for k, v in parts.items() if k != "_files"]
    for p in seen:
        if p.path:
            try:
                os.unlink(p.path)
            except OSError:
                pass
