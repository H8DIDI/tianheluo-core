# -*- coding: utf-8 -*-
"""天河落族库 zu.tianheluo.com 服务端（只用 Python 标准库，3.8+）。

  python3 app.py serve                 启动（默认 127.0.0.1:8090，前面用 Caddy 做 HTTPS）
  python3 app.py import <文件夹> [作者]  把服务器上某个文件夹里的族/模型批量入库（含子文件夹）
  python3 app.py reclassify            按当前规则重新自动分类（管理员手动改过的不动）
  python3 app.py rescan                重新读取所有 Revit 文件的版本/类别/参数/预览图

环境变量：
  ZU_DATA=/var/lib/zu   数据目录（files/ thumbs/ zu.db）
  ZU_HOST / ZU_PORT     监听地址，默认 127.0.0.1 / 8090
  ZU_ADMIN_PASSWORD     后台 /admin 的密码（不设则后台关闭）
  ZU_MAX_MB=200         单文件上限
  ZU_UPLOADS_PER_HOUR=200  每个 IP 每小时最多上传几个文件（插件批量上传要够用）
  ZU_REVIEW=0           设 1：新上传先进「待审核」，后台通过后才公开
"""
import hashlib
import hmac
import html
import io
import json
import os
import re
import secrets
import shutil
import sqlite3
import sys
import threading
import time
import zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, quote, urlencode, urlparse

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import classify as C          # noqa: E402
import multipart as MP        # noqa: E402
import rfa_info               # noqa: E402

DATA = os.environ.get("ZU_DATA") or os.path.join(HERE, "data")
HOST = os.environ.get("ZU_HOST", "127.0.0.1")
PORT = int(os.environ.get("ZU_PORT", "8090"))
ADMIN_PASSWORD = os.environ.get("ZU_ADMIN_PASSWORD", "")
MAX_BYTES = int(float(os.environ.get("ZU_MAX_MB", "200")) * 1024 * 1024)
PER_HOUR = int(os.environ.get("ZU_UPLOADS_PER_HOUR", "200"))
REVIEW = os.environ.get("ZU_REVIEW", "0") == "1"
PAGE_SIZE = 48
VERSION = "0.2.0"

_lock = threading.Lock()
_rate = {}


# ============================================================ 存储
def db():
    con = sqlite3.connect(os.path.join(DATA, "zu.db"), timeout=30)
    con.row_factory = sqlite3.Row
    con.execute("PRAGMA journal_mode=WAL")
    return con


SCHEMA = """
CREATE TABLE IF NOT EXISTS families (
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  sha256 TEXT UNIQUE NOT NULL,
  name TEXT NOT NULL,
  filename TEXT NOT NULL,
  ext TEXT NOT NULL,
  size INTEGER NOT NULL,
  author TEXT DEFAULT '',
  description TEXT DEFAULT '',
  discipline TEXT DEFAULT '通用族',
  class_reason TEXT DEFAULT '',
  class_source TEXT DEFAULT 'auto',
  revit_category TEXT DEFAULT '',
  revit_version INTEGER DEFAULT 0,
  omniclass TEXT DEFAULT '',
  types_json TEXT DEFAULT '[]',
  groups_json TEXT DEFAULT '{}',
  meta_json TEXT DEFAULT '{}',
  type_count INTEGER DEFAULT 0,
  has_thumb INTEGER DEFAULT 0,
  tags TEXT DEFAULT '',
  status TEXT DEFAULT 'public',
  downloads INTEGER DEFAULT 0,
  client TEXT DEFAULT '',
  created_at INTEGER NOT NULL,
  updated_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_fam_disc ON families(discipline);
CREATE INDEX IF NOT EXISTS ix_fam_status ON families(status);
CREATE TABLE IF NOT EXISTS settings (k TEXT PRIMARY KEY, v TEXT);
"""


def init():
    for d in ("files", "thumbs", "tmp"):
        os.makedirs(os.path.join(DATA, d), exist_ok=True)
    with db() as con:
        con.executescript(SCHEMA)


def get_setting(k, default):
    with db() as con:
        r = con.execute("SELECT v FROM settings WHERE k=?", (k,)).fetchone()
    if not r:
        return default
    try:
        return json.loads(r["v"])
    except ValueError:
        return default


def set_setting(k, v):
    with db() as con:
        con.execute("INSERT OR REPLACE INTO settings(k, v) VALUES(?, ?)", (k, json.dumps(v, ensure_ascii=False)))


def disciplines():
    return get_setting("disciplines", C.DEFAULT_DISCIPLINES)


def custom_rules():
    return [(d, kws) for d, kws in get_setting("rules", [])]


def secret_key():
    p = os.path.join(DATA, "secret.key")
    if not os.path.exists(p):
        with open(p, "w") as f:
            f.write(secrets.token_hex(32))
        os.chmod(p, 0o600)
    with open(p) as f:
        return f.read().strip().encode()


def file_path(sha, ext):
    return os.path.join(DATA, "files", sha[:2], sha + ext)


def thumb_path(sha):
    return os.path.join(DATA, "thumbs", sha[:2], sha + ".png")


# ============================================================ 入库
def safe_name(s, limit=120):
    s = re.sub(r"[\x00-\x1f\\/:*?\"<>|]", "_", s or "").strip(" .")
    return s[:limit]


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def analyse(path, ext):
    """读文件内容 → (info dict, png bytes 或 None)。"""
    info = {}
    png = None
    if ext in C.REVIT_EXTS:
        try:
            with open(path, "rb") as f:
                inf = rfa_info.read_info(f.read())
            png = inf.pop("png", None)
            inf.pop("streams", None)
            info = inf
        except Exception as e:  # 损坏或不是 Revit 文件
            info = {"error": str(e)[:200]}
    elif ext == ".zip":
        try:
            with zipfile.ZipFile(path) as z:
                names = z.namelist()
                man = [n for n in names if n.split("/")[-1] == "manifest.json"]
                info["zip_files"] = len(names)
                if man:
                    m = json.loads(z.read(man[0]).decode("utf-8", "replace"))
                    if m.get("format") == "thl-model-pack":
                        info["pack"] = {"source": m.get("source", ""),
                                        "items": [{"name": it.get("name", ""), "params": it.get("params", {})}
                                                  for it in (m.get("items") or [])[:200]]}
        except Exception as e:
            info = {"error": str(e)[:200]}
    return info, png


def add_file(tmp_path, filename, author=u"", name=u"", hint=u"", description=u"", meta=None, thumb=None, client=u""):
    """→ (id, 是否新入库, 提示)。tmp_path 会被移走或删除。"""
    filename = safe_name(os.path.basename(filename or "file"))
    ext = os.path.splitext(filename)[1].lower()
    if ext not in C.ALLOWED_EXTS:
        os.unlink(tmp_path)
        raise ValueError(u"不支持的文件类型：%s" % (ext or u"无扩展名"))
    sha = sha256_file(tmp_path)
    with db() as con:
        old = con.execute("SELECT id FROM families WHERE sha256=?", (sha,)).fetchone()
    if old:
        os.unlink(tmp_path)
        return old["id"], False, u"族库里已有同一个文件"
    size = os.path.getsize(tmp_path)
    info, png = analyse(tmp_path, ext)
    meta = meta if isinstance(meta, dict) else {}
    rcat = info.get("category") or meta.get("revit_category") or u""
    types = info.get("types") or meta.get("types") or []
    groups = info.get("groups") or meta.get("groups") or {}
    ver = info.get("version") or meta.get("revit_version") or u""
    try:
        ver = int(str(ver)[:4])
    except ValueError:
        ver = 0
    title = safe_name(name or info.get("title") or os.path.splitext(filename)[0], 80) or u"未命名"
    disc, reason = C.classify(title, rcat, ext, hint, custom_rules(), disciplines())
    dst = file_path(sha, ext)
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.move(tmp_path, dst)
    if thumb and thumb[:8] == rfa_info.PNG_SIG and len(thumb) < 4 * 1024 * 1024:
        png = thumb
    if png:
        tp = thumb_path(sha)
        os.makedirs(os.path.dirname(tp), exist_ok=True)
        with open(tp, "wb") as f:
            f.write(png)
    extra = {k: v for k, v in info.items() if k in ("pack", "zip_files", "error", "product_version")}
    for k in ("source", "source_file", "units", "plugin"):
        if k in meta:
            extra[k] = meta[k]
    now = int(time.time())
    with _lock, db() as con:
        cur = con.execute(
            "INSERT INTO families(sha256,name,filename,ext,size,author,description,discipline,class_reason,class_source,"
            "revit_category,revit_version,omniclass,types_json,groups_json,meta_json,type_count,has_thumb,status,client,"
            "created_at,updated_at) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",
            (sha, title, filename, ext, size, safe_name(author, 40), (description or u"")[:2000], disc, reason,
             "user" if reason == u"上传者选择" else "auto", rcat[:60], ver, info.get("omniclass", u"")[:40],
             json.dumps(types[:500], ensure_ascii=False), json.dumps(groups, ensure_ascii=False),
             json.dumps(extra, ensure_ascii=False), len(types), 1 if png else 0,
             "pending" if REVIEW else "public", client[:40], now, now))
        return cur.lastrowid, True, reason


def reclassify_all():
    n = 0
    with db() as con:
        rows = con.execute("SELECT id,name,revit_category,ext FROM families WHERE class_source='auto'").fetchall()
    rules, discs = custom_rules(), disciplines()
    with _lock, db() as con:
        for r in rows:
            d, why = C.classify(r["name"], r["revit_category"], r["ext"], u"", rules, discs)
            con.execute("UPDATE families SET discipline=?, class_reason=? WHERE id=?", (d, why, r["id"]))
            n += 1
    return n


def rescan_all():
    with db() as con:
        rows = con.execute("SELECT id,sha256,ext FROM families").fetchall()
    n = 0
    for r in rows:
        p = file_path(r["sha256"], r["ext"])
        if r["ext"] not in C.REVIT_EXTS or not os.path.exists(p):
            continue
        info, png = analyse(p, r["ext"])
        if "error" in info:
            continue
        ver = int(str(info.get("version") or 0)[:4] or 0)
        if png:
            tp = thumb_path(r["sha256"])
            os.makedirs(os.path.dirname(tp), exist_ok=True)
            with open(tp, "wb") as f:
                f.write(png)
        with _lock, db() as con:
            con.execute("UPDATE families SET revit_category=?, revit_version=?, omniclass=?, types_json=?, groups_json=?,"
                        " type_count=?, has_thumb=MAX(has_thumb, ?) WHERE id=?",
                        (info.get("category", ""), ver, info.get("omniclass", ""),
                         json.dumps(info.get("types", [])[:500], ensure_ascii=False),
                         json.dumps(info.get("groups", {}), ensure_ascii=False), len(info.get("types", [])),
                         1 if png else 0, r["id"]))
        n += 1
    return n


# ============================================================ 查询
SORTS = {"new": "created_at DESC", "hot": "downloads DESC, created_at DESC", "name": "name COLLATE NOCASE"}


def query(params, admin=False):
    """params: q, disc, rcat, maxver, kind, status, sort, page → (rows, total)。"""
    where, args = [], []
    if not admin:
        where.append("status='public'")
    elif params.get("status"):
        where.append("status=?")
        args.append(params["status"])
    q = (params.get("q") or "").strip()
    for kw in q.split()[:6]:
        where.append("(name LIKE ? OR filename LIKE ? OR revit_category LIKE ? OR tags LIKE ? OR author LIKE ?"
                     " OR types_json LIKE ?)")
        like = "%" + kw.replace("%", "").replace("_", "") + "%"
        args += [like] * 6
    if params.get("disc"):
        where.append("discipline=?")
        args.append(params["disc"])
    if params.get("rcat"):
        where.append("revit_category=?")
        args.append(params["rcat"])
    try:
        mv = int(params.get("maxver") or 0)
    except ValueError:
        mv = 0
    if mv:
        where.append("revit_version<=?")
        args.append(mv)
    kind = params.get("kind") or ""
    if kind == "family":
        where.append("ext='.rfa'")
    elif kind == "project":
        where.append("ext IN ('.rvt','.rte','.rft')")
    elif kind == "source":
        where.append("ext NOT IN ('.rfa','.rvt','.rte','.rft')")
    sql_where = (" WHERE " + " AND ".join(where)) if where else ""
    try:
        page = max(1, int(params.get("page") or 1))
    except ValueError:
        page = 1
    try:
        size = min(200, max(1, int(params.get("size") or PAGE_SIZE)))
    except ValueError:
        size = PAGE_SIZE
    order = SORTS.get(params.get("sort") or "new", SORTS["new"])
    with db() as con:
        total = con.execute("SELECT COUNT(*) FROM families" + sql_where, args).fetchone()[0]
        rows = con.execute("SELECT * FROM families%s ORDER BY %s LIMIT ? OFFSET ?" % (sql_where, order),
                           args + [size, (page - 1) * size]).fetchall()
    return rows, total


def facet_counts(admin=False):
    w = "" if admin else " WHERE status='public'"
    with db() as con:
        disc = {r[0]: r[1] for r in con.execute("SELECT discipline, COUNT(*) FROM families%s GROUP BY discipline" % w)}
        rc = con.execute("SELECT discipline, revit_category, COUNT(*) FROM families%s GROUP BY discipline, revit_category"
                         " ORDER BY 3 DESC" % w).fetchall()
        total = con.execute("SELECT COUNT(*) FROM families" + w).fetchone()[0]
    rcats = {}
    for d, c, n in rc:
        if c:
            rcats.setdefault(d, []).append((c, n))
    return disc, rcats, total


def row_json(r, full=False):
    d = {"id": r["id"], "name": r["name"], "filename": r["filename"], "ext": r["ext"], "size": r["size"],
         "author": r["author"], "discipline": r["discipline"], "revit_category": r["revit_category"],
         "revit_version": r["revit_version"] or None, "type_count": r["type_count"], "downloads": r["downloads"],
         "created_at": r["created_at"], "thumb": ("/thumb/%d.png" % r["id"]) if r["has_thumb"] else None,
         "download": "/f/%d/download" % r["id"], "page": "/f/%d" % r["id"], "tags": r["tags"]}
    if full:
        d["description"] = r["description"]
        d["types"] = json.loads(r["types_json"] or "[]")
        d["groups"] = json.loads(r["groups_json"] or "{}")
        d["meta"] = json.loads(r["meta_json"] or "{}")
        d["class_reason"] = r["class_reason"]
        d["omniclass"] = r["omniclass"]
        d["sha256"] = r["sha256"]
    return d


# ============================================================ 页面
E = html.escape

CSS = """
*{box-sizing:border-box}body{margin:0;font:14px/1.6 -apple-system,"Segoe UI","Microsoft YaHei",sans-serif;background:#0f172a;color:#e2e8f0}
a{color:#7dd3fc;text-decoration:none}a:hover{text-decoration:underline}
header{display:flex;align-items:center;gap:16px;padding:14px 24px;background:#111827;border-bottom:1px solid #1f2937;flex-wrap:wrap}
header h1{font-size:20px;margin:0}header h1 a{color:#f8fafc}header .sub{color:#94a3b8;font-size:13px}
header form{margin-left:auto;display:flex;gap:6px;flex-wrap:wrap}
input,select,textarea,button{font:inherit;color:#e2e8f0;background:#1e293b;border:1px solid #334155;border-radius:6px;padding:6px 10px}
button,.btn{background:#0284c7;border-color:#0284c7;color:#fff;cursor:pointer;border-radius:6px;padding:6px 14px;display:inline-block}
button.gray,.btn.gray{background:#334155;border-color:#334155}button.red{background:#b91c1c;border-color:#b91c1c}
.wrap{display:flex;gap:20px;padding:20px 24px;align-items:flex-start}
aside{width:200px;flex:none;position:sticky;top:12px}aside a{display:flex;justify-content:space-between;padding:5px 10px;border-radius:6px;color:#cbd5e1}
aside a.on,aside a:hover{background:#1e293b;color:#fff;text-decoration:none}aside small{color:#64748b}
main{flex:1;min-width:0}.chips{display:flex;flex-wrap:wrap;gap:6px;margin-bottom:12px}
.chips a{padding:2px 10px;border:1px solid #334155;border-radius:999px;font-size:12px;color:#cbd5e1}.chips a.on{background:#0284c7;border-color:#0284c7;color:#fff}
.grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(180px,1fr));gap:14px}
.card{background:#111827;border:1px solid #1f2937;border-radius:10px;overflow:hidden;display:flex;flex-direction:column}
.card:hover{border-color:#0284c7}.card .img{aspect-ratio:4/3;background:#1e293b;display:flex;align-items:center;justify-content:center;color:#475569;font-size:28px}
.card .img img{width:100%;height:100%;object-fit:contain;background:#fff}.card .b{padding:8px 10px}
.card .t{color:#f1f5f9;font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.meta{color:#94a3b8;font-size:12px}.badge{display:inline-block;font-size:11px;padding:0 6px;border-radius:4px;background:#334155;color:#e2e8f0;margin-right:4px}
.badge.v{background:#065f46}.badge.s{background:#7c2d12}.badge.p{background:#854d0e}
.pager{margin:18px 0;display:flex;gap:6px;flex-wrap:wrap}.pager a,.pager span{padding:4px 10px;border:1px solid #334155;border-radius:6px}
.box{background:#111827;border:1px solid #1f2937;border-radius:10px;padding:16px 18px;margin-bottom:16px}
table{border-collapse:collapse;width:100%}th,td{border-bottom:1px solid #1f2937;padding:5px 8px;text-align:left;vertical-align:top}
th{color:#94a3b8;font-weight:500;white-space:nowrap}.scroll{overflow:auto;max-height:520px}
.note{color:#94a3b8;font-size:12px}.empty{padding:40px;text-align:center;color:#64748b}
.detail{display:flex;gap:20px;flex-wrap:wrap}.detail .pic{width:320px;max-width:100%;aspect-ratio:4/3;background:#fff;border-radius:8px;display:flex;align-items:center;justify-content:center;color:#475569}
.detail .pic img{max-width:100%;max-height:100%}.up label{display:block;margin:8px 0 2px;color:#94a3b8}
.flash{background:#064e3b;border:1px solid #065f46;padding:10px 14px;border-radius:8px;margin-bottom:14px}.flash.err{background:#7f1d1d;border-color:#991b1b}
@media(max-width:760px){.wrap{flex-direction:column}aside{width:100%;position:static}}
"""


def page(title, body, head_extra=""):
    return (u"<!doctype html><html lang='zh-CN'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>"
            u"<title>%s</title><style>%s</style>%s</head><body>%s"
            u"<footer class='note' style='padding:20px 24px;border-top:1px solid #1f2937'>天河落族库 v%s · "
            u"<a href='https://tianheluo.com/'>天河落插件商店</a> · 在 Revit 里批量上传、搜索载入：安装插件「项目族一键上传」「云族库搜索载入」"
            u" · SU / 犀牛模型转族：插件「SU/犀牛转族」 · <a href='/api'>开放接口</a></footer></body></html>"
            % (E(title), CSS, head_extra, body, VERSION))


def header(q=u"", params=None):
    params = params or {}
    hidden = u"".join(u"<input type='hidden' name='%s' value='%s'>" % (k, E(params[k]))
                      for k in ("disc", "maxver", "kind") if params.get(k))
    return (u"<header><h1><a href='/'>天河落族库</a></h1><span class='sub'>Revit 族公开分享 · 自动识别版本与参数</span>"
            u"<form action='/' method='get'><input name='q' value='%s' placeholder='搜族名、类别、参数…' size='22'>%s"
            u"<button>搜索</button></form><a class='btn gray' href='/upload'>上传</a></header>" % (E(q), hidden))


def link(params, **kw):
    p = {k: v for k, v in params.items() if v}
    for k, v in kw.items():
        if v:
            p[k] = v
        else:
            p.pop(k, None)
    p.pop("page", None) if "page" not in kw else None
    return "/?" + urlencode(p) if p else "/"


def fmt_size(n):
    for u in ("B", "KB", "MB", "GB"):
        if n < 1024 or u == "GB":
            return ("%.0f %s" if u in ("B", "KB") else "%.1f %s") % (n, u)
        n /= 1024.0


def ver_badge(r):
    if r["revit_version"]:
        return u"<span class='badge v' title='用 Revit %d 保存，%d 及以上版本能打开'>%d+</span>" % (
            r["revit_version"], r["revit_version"], r["revit_version"])
    if r["ext"] in C.REVIT_EXTS:
        return u"<span class='badge'>版本未知</span>"
    return u"<span class='badge s'>%s</span>" % E(r["ext"][1:].upper())


def card(r):
    img = (u"<img loading='lazy' src='/thumb/%d.png' alt=''>" % r["id"]) if r["has_thumb"] else E(r["ext"][1:].upper())
    sub = r["revit_category"] or r["discipline"]
    return (u"<a class='card' href='/f/%d'><div class='img'>%s</div><div class='b'><div class='t' title='%s'>%s</div>"
            u"<div class='meta'>%s<span>%s</span></div><div class='meta'>%s · %s 次下载</div></div></a>"
            % (r["id"], img, E(r["name"]), E(r["name"]), ver_badge(r), E(sub),
               E(fmt_size(r["size"])), r["downloads"]))


def list_page(params, flash=u""):
    rows, total = query(params)
    disc_counts, rcats, all_total = facet_counts()
    cur = params.get("disc", "")
    side = [u"<a class='%s' href='%s'>全部<small>%d</small></a>" % ("on" if not cur else "", link(params, disc=""), all_total)]
    for d in disciplines():
        n = disc_counts.get(d, 0)
        side.append(u"<a class='%s' href='%s'>%s<small>%d</small></a>" % ("on" if d == cur else "", link(params, disc=d), E(d), n))
    vers = u"".join(u"<option value='%d'%s>Revit %d 能打开的</option>" % (v, " selected" if str(v) == params.get("maxver") else "", v)
                    for v in range(2026, 2017, -1))
    kinds = [("", u"全部类型"), ("family", u"族 .rfa"), ("project", u"项目/样板"), ("source", u"SU/犀牛/3D 源模型")]
    kind_opts = u"".join(u"<option value='%s'%s>%s</option>" % (k, " selected" if params.get("kind", "") == k else "", t) for k, t in kinds)
    sorts = [("new", u"最新"), ("hot", u"下载最多"), ("name", u"名称")]
    sort_opts = u"".join(u"<option value='%s'%s>%s</option>" % (k, " selected" if params.get("sort", "new") == k else "", t) for k, t in sorts)
    keep = u"".join(u"<input type='hidden' name='%s' value='%s'>" % (k, E(params[k])) for k in ("q", "disc", "rcat") if params.get(k))
    filt = (u"<form class='chips' method='get' action='/'>%s<select name='maxver' onchange='this.form.submit()'>"
            u"<option value=''>所有版本</option>%s</select><select name='kind' onchange='this.form.submit()'>%s</select>"
            u"<select name='sort' onchange='this.form.submit()'>%s</select></form>" % (keep, vers, kind_opts, sort_opts))
    chips = u""
    if cur and rcats.get(cur):
        chips = u"<div class='chips'>" + u"".join(
            u"<a class='%s' href='%s'>%s %d</a>" % ("on" if c == params.get("rcat") else "", link(params, rcat="" if c == params.get("rcat") else c), E(c), n)
            for c, n in rcats[cur][:40]) + u"</div>"
    grid = u"<div class='grid'>%s</div>" % u"".join(card(r) for r in rows) if rows else \
        u"<div class='empty'>没有找到。可以换个关键字，或<a href='/upload'>上传第一个</a>。</div>"
    pages = (total + PAGE_SIZE - 1) // PAGE_SIZE
    pcur = int(params.get("page") or 1) if str(params.get("page") or "1").isdigit() else 1
    pager = u""
    if pages > 1:
        items = []
        for p in range(1, pages + 1):
            if p in (1, pages) or abs(p - pcur) <= 3:
                items.append(u"<span>%d</span>" % p if p == pcur else u"<a href='%s'>%d</a>" % (link(params, page=str(p)), p))
            elif items and items[-1] != u"…":
                items.append(u"…")
        pager = u"<div class='pager'>%s</div>" % u"".join(items)
    fl = u"<div class='flash'>%s</div>" % flash if flash else u""
    body = (header(params.get("q", ""), params) + u"<div class='wrap'><aside>%s<p class='note' style='padding:8px 10px'>分类由族类别和名称自动识别，管理员会定期整理。</p></aside>"
            u"<main>%s%s%s<p class='meta'>共 %d 个</p>%s%s</main></div>" % (u"".join(side), fl, filt, chips, total, grid, pager))
    return page(u"天河落族库 - Revit 族文件下载", body)


def detail_page(r):
    d = row_json(r, full=True)
    pic = (u"<img src='/thumb/%d.png' alt=''>" % r["id"]) if r["has_thumb"] else E(r["ext"][1:].upper())
    ver = (u"Revit %d（%d 及以上版本能打开，更早的版本打不开）" % (r["revit_version"], r["revit_version"])) if r["revit_version"] else u"—"
    rows = [(u"专业分类", u"%s <span class='note'>（%s）</span>" % (E(r["discipline"]), E(r["class_reason"] or ""))),
            (u"Revit 族类别", E(r["revit_category"] or u"—")), (u"保存版本", E(ver)),
            (u"文件", u"%s · %s" % (E(r["filename"]), fmt_size(r["size"]))),
            (u"类型数", str(r["type_count"] or u"—")), (u"上传者", E(r["author"] or u"匿名")),
            (u"上传时间", time.strftime("%Y-%m-%d %H:%M", time.localtime(r["created_at"]))),
            (u"下载", u"%d 次" % r["downloads"])]
    if r["omniclass"]:
        rows.append((u"OmniClass", E(r["omniclass"])))
    if r["tags"]:
        rows.append((u"标签", E(r["tags"])))
    info = u"".join(u"<tr><th>%s</th><td>%s</td></tr>" % (k, v) for k, v in rows)
    extra = u""
    if r["ext"] in C.SOURCE_EXTS or d["meta"].get("pack"):
        extra += (u"<div class='box'><b>这是 SU / 犀牛 / 3D 源模型</b><p class='note'>下载后在 Revit 里用天河落插件「SU/犀牛转族」转成族："
                  u".obj / 导出包全版本可用（带参数）；.skp 直接导入全版本可用；.3dm / .stl 需 Revit 2022 及以上，或先在犀牛里用天河落导出脚本导出。</p></div>")
    types = d["types"]
    if types:
        cols = []
        for t in types:
            for k in t.get("params", {}):
                if k not in cols:
                    cols.append(k)
        cols = cols[:40]
        head = u"<tr><th>类型</th>%s</tr>" % u"".join(u"<th>%s</th>" % E(c) for c in cols)
        body = u"".join(u"<tr><td>%s</td>%s</tr>" % (E(t.get("name", "")), u"".join(u"<td>%s</td>" % E(str(t.get("params", {}).get(c, ""))) for c in cols))
                        for t in types[:300])
        extra += u"<div class='box'><b>族类型与参数（%d 个类型）</b><div class='scroll'><table>%s%s</table></div></div>" % (len(types), head, body)
    if d["groups"]:
        g = u"".join(u"<tr><th>%s</th><td>%s</td></tr>" % (E(gn), u"；".join(u"%s = %s" % (E(k), E(str(v))) for k, v in vals.items()))
                     for gn, vals in d["groups"].items())
        extra += u"<div class='box'><b>族参数</b><table>%s</table></div>" % g
    pack = d["meta"].get("pack")
    if pack:
        it = u"".join(u"<tr><td>%s</td><td>%s</td></tr>" % (E(i.get("name", "")), E(u"；".join(u"%s=%s" % (k, v) for k, v in (i.get("params") or {}).items())[:400]))
                      for i in pack.get("items", []))
        extra += u"<div class='box'><b>模型包内容（来自 %s）</b><table><tr><th>名称</th><th>参数</th></tr>%s</table></div>" % (E(pack.get("source", "")), it)
    desc = u"<p>%s</p>" % E(r["description"]).replace(u"\n", u"<br>") if r["description"] else u""
    body = (header() + u"<div class='wrap'><main><p><a href='/'>← 返回族库</a></p><div class='box detail'><div class='pic'>%s</div>"
            u"<div style='flex:1;min-width:260px'><h2 style='margin:0 0 8px'>%s</h2>%s<table>%s</table>"
            u"<p style='margin-top:14px'><a class='btn' href='/f/%d/download'>下载 %s</a></p></div></div>%s</main></div>"
            % (pic, E(r["name"]), desc, info, r["id"], E(r["ext"]), extra))
    return page(u"%s - 天河落族库" % r["name"], body)


def upload_page(flash=u"", err=False):
    opts = u"<option value=''>自动识别（推荐）</option>" + u"".join(u"<option>%s</option>" % E(d) for d in disciplines())
    fl = u"<div class='flash%s'>%s</div>" % (" err" if err else "", flash) if flash else u""
    exts = u" ".join(C.ALLOWED_EXTS)
    body = (header() + u"<div class='wrap'><main style='max-width:720px'>%s<div class='box up'><h2 style='margin-top:0'>上传族文件</h2>"
            u"<form method='post' action='/upload' enctype='multipart/form-data'>"
            u"<label>文件（可多选）</label><input type='file' name='file' multiple required accept='%s'>"
            u"<label>分类</label><select name='category'>%s</select>"
            u"<label>署名（可不填）</label><input name='author' maxlength='40'>"
            u"<label>说明（可不填）</label><textarea name='description' rows='3' style='width:100%%'></textarea>"
            u"<p><button>上传</button></p></form>"
            u"<p class='note'>支持 %s，单文件 ≤%d MB。上传后自动读出 Revit 版本、族类别、类型参数和预览图并分类。"
            u"上传即公开分享，请勿上传公司保密或侵权文件，管理员可删除。<br>"
            u"想一次传整个项目或整个族库文件夹：在 Revit 里用天河落插件「项目族一键上传」。<br>"
            u"版本小提示：Revit 族只能往高版本升级，不能降级。用越低的版本保存，能用的人越多。</p></div></main></div>"
            % (fl, E(",".join(C.ALLOWED_EXTS)), opts, E(exts), MAX_BYTES // 1024 // 1024))
    return page(u"上传 - 天河落族库", body)


API_DOC = u"""天河落族库开放接口（JSON，UTF-8）

GET  /api/families?q=&disc=&rcat=&maxver=&kind=&sort=&page=&size=
     q 关键字（空格分隔多个）；disc 专业分类；rcat Revit 族类别；maxver 只要这个 Revit 版本能打开的；
     kind family|project|source；sort new|hot|name；size ≤200
     → {"total": N, "page": 1, "items": [{id, name, ext, revit_version, revit_category, discipline, thumb, download, ...}]}
GET  /api/families/<id>        → 单个族的完整信息（含每个类型的参数）
GET  /api/categories           → {"disciplines": [...], "counts": {...}, "revit_categories": {...}}
GET  /f/<id>/download          → 下载文件
GET  /thumb/<id>.png           → 预览图
POST /upload                   multipart：file（必填）、author、name、category（专业，可空=自动）、description、
                               meta（JSON，可选）、thumb（PNG，可选）；带 ?json=1 或 Accept: application/json 返回 JSON
"""


# ============================================================ 后台
def admin_token():
    return hmac.new(secret_key(), b"admin:" + ADMIN_PASSWORD.encode(), hashlib.sha256).hexdigest()


def admin_page(params, flash=u""):
    rows, total = query(dict(params, size="200"), admin=True)
    discs = disciplines()
    disc_opts = u"".join(u"<option>%s</option>" % E(d) for d in discs)
    st_opts = u"".join(u"<option value='%s'%s>%s</option>" % (k, " selected" if params.get("status") == k else "", t)
                       for k, t in (("", u"全部状态"), ("public", u"公开"), ("pending", u"待审核"), ("hidden", u"隐藏")))
    fdisc = u"<option value=''>全部专业</option>" + u"".join(u"<option%s>%s</option>" % (" selected" if params.get("disc") == d else "", E(d)) for d in discs)
    trs = []
    for r in rows:
        st = {"public": u"公开", "pending": u"<span class='badge p'>待审核</span>", "hidden": u"<span class='badge s'>隐藏</span>"}.get(r["status"], r["status"])
        src = u"手动" if r["class_source"] == "admin" else (u"上传者" if r["class_source"] == "user" else u"自动")
        trs.append(u"<tr><td><input type='checkbox' name='ids' value='%d'></td><td><a href='/admin/f/%d'>%s</a><div class='note'>%s</div></td>"
                   u"<td>%s<div class='note'>%s · %s</div></td><td>%s</td><td>%s</td><td>%s</td><td>%s</td><td>%d</td></tr>"
                   % (r["id"], r["id"], E(r["name"]), E(r["filename"]), E(r["discipline"]), src, E(r["class_reason"] or ""),
                      E(r["revit_category"] or u"—"), r["revit_version"] or u"—", st, E(r["author"] or ""), r["downloads"]))
    body = (u"<header><h1><a href='/admin'>族库后台</a></h1><span class='sub'>共 %d 条（本页最多 200）</span>"
            u"<a class='btn gray' href='/admin/settings'>分类与规则设置</a><a class='btn gray' href='/'>看前台</a>"
            u"<a class='btn gray' href='/admin/logout'>退出</a></header><div class='wrap'><main>%s"
            u"<form class='chips' method='get' action='/admin'><input name='q' value='%s' placeholder='关键字'>"
            u"<select name='disc'>%s</select><select name='status'>%s</select><button>筛选</button></form>"
            u"<form method='post' action='/admin/batch'><div class='box' style='display:flex;gap:8px;flex-wrap:wrap;align-items:center'>"
            u"勾选的条目：<select name='disc'><option value=''>改专业为…</option>%s</select>"
            u"<input name='rcat' placeholder='改 Revit 类别为…' size='14'><input name='tags' placeholder='设标签（逗号分隔）' size='16'>"
            u"<button name='act' value='set'>应用</button><button class='gray' name='act' value='public'>公开</button>"
            u"<button class='gray' name='act' value='hidden'>隐藏</button><button class='gray' name='act' value='auto'>恢复自动分类</button>"
            u"<button class='red' name='act' value='delete' onclick=\"return confirm('删除勾选的文件？不能恢复')\">删除</button></div>"
            u"<div class='box scroll' style='max-height:none'><table><tr><th><input type='checkbox' onclick=\"for(const c of document.getElementsByName('ids'))c.checked=this.checked\"></th>"
            u"<th>名称</th><th>专业</th><th>Revit 类别</th><th>版本</th><th>状态</th><th>上传者</th><th>下载</th></tr>%s</table></div></form></main></div>"
            % (total, (u"<div class='flash'>%s</div>" % flash) if flash else u"", E(params.get("q", "")), fdisc, st_opts,
               disc_opts, u"".join(trs) or u"<tr><td colspan='8' class='empty'>没有</td></tr>"))
    return page(u"族库后台", body)


def admin_edit_page(r):
    discs = disciplines()
    opts = u"".join(u"<option%s>%s</option>" % (" selected" if d == r["discipline"] else "", E(d)) for d in discs)
    sts = u"".join(u"<option value='%s'%s>%s</option>" % (k, " selected" if r["status"] == k else "", t)
                   for k, t in (("public", u"公开"), ("pending", u"待审核"), ("hidden", u"隐藏")))
    body = (u"<header><h1><a href='/admin'>族库后台</a></h1></header><div class='wrap'><main style='max-width:720px'><div class='box up'>"
            u"<form method='post' action='/admin/f/%d'><label>名称</label><input name='name' value='%s' style='width:100%%'>"
            u"<label>专业分类</label><select name='discipline'>%s</select>"
            u"<label>Revit 族类别</label><input name='revit_category' value='%s'>"
            u"<label>标签（逗号分隔）</label><input name='tags' value='%s' style='width:100%%'>"
            u"<label>署名</label><input name='author' value='%s'><label>说明</label><textarea name='description' rows='4' style='width:100%%'>%s</textarea>"
            u"<label>状态</label><select name='status'>%s</select><p><button>保存</button> <a href='/f/%d'>看前台页面</a></p></form>"
            u"<p class='note'>当前分类理由：%s。手动保存后，自动分类不会再改它（批量操作里可「恢复自动分类」）。</p></div></main></div>"
            % (r["id"], E(r["name"]), opts, E(r["revit_category"]), E(r["tags"]), E(r["author"]), E(r["description"]), sts, r["id"], E(r["class_reason"] or "")))
    return page(u"编辑 - 族库后台", body)


def admin_settings_page(flash=u""):
    rules = u"\n".join(u"%s: %s" % (d, u", ".join(k)) for d, k in custom_rules())
    body = (u"<header><h1><a href='/admin'>族库后台</a></h1><span class='sub'>分类与规则</span></header><div class='wrap'><main style='max-width:820px'>%s"
            u"<form method='post' action='/admin/settings'><div class='box up'><label>专业分类（一行一个，顺序就是前台左侧顺序）</label>"
            u"<textarea name='disciplines' rows='12' style='width:100%%'>%s</textarea>"
            u"<label>自定义关键字规则（一行一条：<code>专业: 关键字, 关键字</code>，优先于内置规则）</label>"
            u"<textarea name='rules' rows='8' style='width:100%%' placeholder='市政: 阀门井, 排泥井'>%s</textarea>"
            u"<p><button>保存</button> <button class='gray' name='reclassify' value='1'>保存并重新自动分类</button></p>"
            u"<p class='note'>重新自动分类只改「自动」的条目，管理员手动改过的、上传者自己选的都不动。"
            u"内置规则：先看 Revit 族类别（照明设备→电气、卫浴装置→给排水、风道末端→暖通…），管件/机械设备/常规模型等各专业通用的类别再看族名关键字。</p></div></form>"
            u"<form method='post' action='/admin/rescan'><div class='box'><button class='gray'>重新读取所有 Revit 文件的版本/参数/预览图</button></div></form></main></div>"
            % ((u"<div class='flash'>%s</div>" % flash) if flash else u"", E(u"\n".join(disciplines())), E(rules)))
    return page(u"设置 - 族库后台", body)


def login_page(err=False):
    body = (u"<header><h1>族库后台</h1></header><div class='wrap'><main style='max-width:360px'><div class='box up'>%s"
            u"<form method='post' action='/admin/login'><label>密码</label><input type='password' name='password' autofocus style='width:100%%'>"
            u"<p><button>登录</button></p></form></div></main></div>" % (u"<div class='flash err'>密码不对</div>" if err else u""))
    return page(u"登录 - 族库后台", body)


# ============================================================ HTTP
def client_ip(h):
    ip = h.client_address[0]
    if ip in ("127.0.0.1", "::1"):
        fwd = h.headers.get("X-Forwarded-For", "")
        if fwd:
            ip = fwd.split(",")[0].strip()
    return ip


def rate_ok(ip, n=1):
    now = time.time()
    with _lock:
        lst = [t for t in _rate.get(ip, []) if now - t < 3600]
        if len(lst) + n > PER_HOUR:
            _rate[ip] = lst
            return False
        lst += [now] * n
        _rate[ip] = lst
        return True


class Handler(BaseHTTPRequestHandler):
    server_version = "THL-Zu/" + VERSION
    protocol_version = "HTTP/1.1"

    def log_message(self, fmt, *args):
        sys.stderr.write("%s %s\n" % (time.strftime("%m-%d %H:%M:%S"), fmt % args))

    # ---------- 工具
    def send(self, code, body, ctype="text/html; charset=utf-8", headers=None):
        if isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("X-Content-Type-Options", "nosniff")
        for k, v in (headers or {}).items():
            self.send_header(k, v)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def json(self, obj, code=200):
        self.send(code, json.dumps(obj, ensure_ascii=False), "application/json; charset=utf-8",
                  {"Access-Control-Allow-Origin": "*", "Cache-Control": "no-store"})

    def redirect(self, url, headers=None):
        h = {"Location": url}
        h.update(headers or {})
        self.send(303, b"", "text/plain", h)

    def wants_json(self, qs):
        return "json" in qs or "application/json" in self.headers.get("Accept", "")

    def is_admin(self):
        if not ADMIN_PASSWORD:
            return False
        for c in self.headers.get("Cookie", "").split(";"):
            k, _, v = c.strip().partition("=")
            if k == "zu_admin" and hmac.compare_digest(v, admin_token()):
                return True
        return False

    def read_form(self):
        n = int(self.headers.get("Content-Length") or 0)
        if n > 1 << 20:
            raise ValueError("表单太大")
        raw = self.rfile.read(n).decode("utf-8", "replace")
        return {k: v for k, v in parse_qs(raw, keep_blank_values=True).items()}

    def not_found(self):
        self.send(404, page(u"找不到", header() + u"<div class='empty'>找不到这个页面。<a href='/'>回族库首页</a></div>"))

    def get_row(self, fid, admin=False):
        with db() as con:
            r = con.execute("SELECT * FROM families WHERE id=?", (fid,)).fetchone()
        if r is None or (not admin and r["status"] != "public"):
            return None
        return r

    # ---------- GET
    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        u = urlparse(self.path)
        qs = {k: v[0] for k, v in parse_qs(u.query).items()}
        p = u.path.rstrip("/") or "/"
        try:
            if p == "/":
                return self.send(200, list_page(qs, flash=u"上传成功：%s" % E(qs["ok"]) if qs.get("ok") else u""))
            if p == "/upload":
                return self.send(200, upload_page())
            if p == "/api":
                return self.send(200, API_DOC, "text/plain; charset=utf-8")
            if p == "/api/families":
                rows, total = query(qs)
                return self.json({"total": total, "page": int(qs.get("page") or 1) if str(qs.get("page") or "1").isdigit() else 1,
                                  "items": [row_json(r) for r in rows]})
            if p == "/api/categories":
                dc, rc, total = facet_counts()
                return self.json({"disciplines": disciplines(), "counts": dc, "total": total,
                                  "revit_categories": {k: [{"name": c, "count": n} for c, n in v] for k, v in rc.items()}})
            if p == "/healthz":
                return self.send(200, "ok", "text/plain")
            m = re.match(r"^/api/families/(\d+)$", p)
            if m:
                r = self.get_row(int(m.group(1)))
                return self.json(row_json(r, True)) if r else self.json({"error": "not found"}, 404)
            m = re.match(r"^/f/(\d+)$", p)
            if m:
                r = self.get_row(int(m.group(1)), self.is_admin())
                return self.send(200, detail_page(r)) if r else self.not_found()
            m = re.match(r"^/f/(\d+)/download$", p)
            if m:
                return self.download(int(m.group(1)))
            m = re.match(r"^/thumb/(\d+)\.png$", p)
            if m:
                r = self.get_row(int(m.group(1)), self.is_admin())
                if not r or not r["has_thumb"] or not os.path.exists(thumb_path(r["sha256"])):
                    return self.send(404, b"", "text/plain")
                with open(thumb_path(r["sha256"]), "rb") as f:
                    return self.send(200, f.read(), "image/png", {"Cache-Control": "public, max-age=86400"})
            if p.startswith("/admin"):
                return self.admin_get(p, qs)
            return self.not_found()
        except BrokenPipeError:
            pass

    def download(self, fid):
        r = self.get_row(fid, self.is_admin())
        if not r:
            return self.not_found()
        path = file_path(r["sha256"], r["ext"])
        if not os.path.exists(path):
            return self.not_found()
        size = os.path.getsize(path)
        fname = r["filename"] if r["filename"].lower().endswith(r["ext"]) else r["filename"] + r["ext"]
        ascii_name = re.sub(r"[^A-Za-z0-9._-]", "_", fname) or ("family" + r["ext"])
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(size))
        self.send_header("Content-Disposition", "attachment; filename=\"%s\"; filename*=UTF-8''%s" % (ascii_name, quote(fname)))
        self.send_header("X-Revit-Version", str(r["revit_version"] or ""))
        self.end_headers()
        if self.command == "HEAD":
            return
        with _lock, db() as con:
            con.execute("UPDATE families SET downloads=downloads+1 WHERE id=?", (fid,))
        with open(path, "rb") as f:
            shutil.copyfileobj(f, self.wfile, 1 << 16)

    def admin_get(self, p, qs):
        if not ADMIN_PASSWORD:
            return self.send(403, page(u"后台未开启", header() + u"<div class='empty'>后台未开启：服务器上设置环境变量 ZU_ADMIN_PASSWORD 后重启。</div>"))
        if p == "/admin/logout":
            return self.redirect("/", {"Set-Cookie": "zu_admin=; Path=/; Max-Age=0"})
        if not self.is_admin():
            return self.send(200, login_page())
        if p == "/admin":
            return self.send(200, admin_page(qs, qs.get("msg", "")))
        if p == "/admin/settings":
            return self.send(200, admin_settings_page(qs.get("msg", "")))
        m = re.match(r"^/admin/f/(\d+)$", p)
        if m:
            r = self.get_row(int(m.group(1)), True)
            return self.send(200, admin_edit_page(r)) if r else self.not_found()
        return self.not_found()

    # ---------- POST
    def do_POST(self):
        u = urlparse(self.path)
        qs = {k: v[0] for k, v in parse_qs(u.query).items()}
        p = u.path.rstrip("/")
        try:
            if p == "/upload":
                return self.upload(qs)
            if p.startswith("/admin"):
                return self.admin_post(p)
            return self.not_found()
        except BrokenPipeError:
            pass

    def upload(self, qs):
        wj = self.wants_json(qs)
        ip = client_ip(self)
        if not rate_ok(ip):
            msg = u"上传太频繁：每个 IP 每小时最多 %d 个文件，请稍后再试。" % PER_HOUR
            return self.json({"ok": False, "error": msg}, 429) if wj else self.send(429, upload_page(msg, True))
        try:
            parts = MP.parse(self.rfile, self.headers.get("Content-Type", ""), int(self.headers.get("Content-Length") or -1),
                             MAX_BYTES + 4 * 1024 * 1024, os.path.join(DATA, "tmp"))
        except (MP.MultipartError, ValueError) as e:
            self.close_connection = True
            msg = u"上传失败：%s（单文件上限 %d MB）" % (e, MAX_BYTES // 1024 // 1024)
            return self.json({"ok": False, "error": msg}, 400) if wj else self.send(400, upload_page(msg, True))
        try:
            files = [x for x in parts.get("_files", []) if x.name == "file" and x.path and x.size > 0]
            if not files:
                raise ValueError(u"没有选择文件")
            if len(files) > 1 and not rate_ok(ip, len(files) - 1):
                raise ValueError(u"上传太频繁：每个 IP 每小时最多 %d 个文件" % PER_HOUR)
            meta = {}
            try:
                meta = json.loads(MP.text(parts, "meta") or "{}")
            except ValueError:
                pass
            thumb = None
            tp = parts.get("thumb")
            if tp is not None and tp.path and tp.size < 4 * 1024 * 1024:
                with open(tp.path, "rb") as fh:
                    thumb = fh.read()
            results, errors = [], []
            for f in files:
                if f.size > MAX_BYTES:
                    errors.append(u"%s：超过 %d MB" % (f.filename, MAX_BYTES // 1024 // 1024))
                    continue
                try:
                    fid, new, why = add_file(f.path, f.filename, MP.text(parts, "author"),
                                             MP.text(parts, "name") if len(files) == 1 else u"",
                                             MP.text(parts, "category"), MP.text(parts, "description"),
                                             meta if len(files) == 1 else None, thumb if len(files) == 1 else None,
                                             self.headers.get("X-THL-Client", "web"))
                    results.append((fid, new, why))
                except ValueError as e:
                    errors.append(u"%s：%s" % (f.filename, e))
                f.path = None
            if not results:
                raise ValueError(u"；".join(errors) or u"上传失败")
            if wj:
                fid, new, why = results[0]
                with db() as con:
                    r = con.execute("SELECT * FROM families WHERE id=?", (fid,)).fetchone()
                return self.json({"ok": True, "new": new, "id": fid, "message": why, "item": row_json(r),
                                  "url": "/f/%d" % fid, "pending": r["status"] == "pending",
                                  "results": [{"id": a, "new": b, "message": c} for a, b, c in results], "errors": errors})
            if len(results) == 1 and not errors:
                return self.redirect("/f/%d" % results[0][0])
            msg = u"新增 %d 个，已存在 %d 个" % (sum(1 for x in results if x[1]), sum(1 for x in results if not x[1]))
            if errors:
                msg += u"；失败：" + u"；".join(errors[:10])
            return self.redirect("/?ok=" + quote(msg))
        except ValueError as e:
            return self.json({"ok": False, "error": str(e)}, 400) if wj else self.send(400, upload_page(E(str(e)), True))
        finally:
            MP.cleanup(parts)

    def admin_post(self, p):
        if not ADMIN_PASSWORD:
            return self.send(403, b"admin disabled", "text/plain")
        if p == "/admin/login":
            form = self.read_form()
            pw = (form.get("password") or [""])[0]
            if hmac.compare_digest(pw.encode(), ADMIN_PASSWORD.encode()):
                return self.redirect("/admin", {"Set-Cookie": "zu_admin=%s; Path=/; HttpOnly; Secure; SameSite=Strict; Max-Age=2592000" % admin_token()})
            time.sleep(1.0)
            return self.send(200, login_page(True))
        if not self.is_admin():
            return self.send(403, login_page())
        form = self.read_form()
        g = lambda k: (form.get(k) or [""])[0].strip()
        if p == "/admin/batch":
            ids = [int(x) for x in form.get("ids", []) if x.isdigit()]
            act = g("act")
            if not ids:
                return self.redirect("/admin?msg=" + quote(u"没有勾选"))
            marks = ",".join("?" * len(ids))
            with _lock, db() as con:
                if act == "set":
                    if g("disc"):
                        con.execute("UPDATE families SET discipline=?, class_source='admin', class_reason='管理员设置' WHERE id IN (%s)" % marks, [g("disc")] + ids)
                    if g("rcat"):
                        con.execute("UPDATE families SET revit_category=? WHERE id IN (%s)" % marks, [g("rcat")] + ids)
                    if g("tags"):
                        con.execute("UPDATE families SET tags=? WHERE id IN (%s)" % marks, [g("tags")] + ids)
                elif act in ("public", "hidden"):
                    con.execute("UPDATE families SET status=? WHERE id IN (%s)" % marks, [act] + ids)
                elif act == "auto":
                    con.execute("UPDATE families SET class_source='auto' WHERE id IN (%s)" % marks, ids)
                elif act == "delete":
                    for r in con.execute("SELECT sha256, ext FROM families WHERE id IN (%s)" % marks, ids).fetchall():
                        for fp in (file_path(r["sha256"], r["ext"]), thumb_path(r["sha256"])):
                            try:
                                os.unlink(fp)
                            except OSError:
                                pass
                    con.execute("DELETE FROM families WHERE id IN (%s)" % marks, ids)
            if act == "auto":
                reclassify_all()
            return self.redirect("/admin?msg=" + quote(u"已处理 %d 条" % len(ids)))
        if p == "/admin/settings":
            discs = [x.strip() for x in g("disciplines").splitlines() if x.strip()] or C.DEFAULT_DISCIPLINES
            rules = []
            for line in g("rules").splitlines():
                if ":" in line or u"：" in line:
                    d, _, kws = line.replace(u"：", ":").partition(":")
                    kw = [k.strip() for k in re.split(u"[,，、\\s]+", kws) if k.strip()]
                    if d.strip() and kw:
                        rules.append([d.strip(), kw])
            set_setting("disciplines", discs)
            set_setting("rules", rules)
            msg = u"已保存"
            if g("reclassify"):
                msg += u"，重新分类了 %d 条" % reclassify_all()
            return self.redirect("/admin/settings?msg=" + quote(msg))
        if p == "/admin/rescan":
            return self.redirect("/admin/settings?msg=" + quote(u"重新读取了 %d 个文件" % rescan_all()))
        m = re.match(r"^/admin/f/(\d+)$", p)
        if m:
            fid = int(m.group(1))
            with _lock, db() as con:
                old = con.execute("SELECT discipline FROM families WHERE id=?", (fid,)).fetchone()
                if old is None:
                    return self.not_found()
                manual = g("discipline") != old["discipline"]
                con.execute("UPDATE families SET name=?, discipline=?, revit_category=?, tags=?, author=?, description=?, status=?,"
                            " updated_at=?%s WHERE id=?" % (", class_source='admin', class_reason='管理员设置'" if manual else ""),
                            (safe_name(g("name"), 80) or u"未命名", g("discipline"), g("revit_category")[:60], g("tags")[:200],
                             g("author")[:40], g("description")[:2000], g("status") if g("status") in ("public", "pending", "hidden") else "public",
                             int(time.time()), fid))
            return self.redirect("/admin?msg=" + quote(u"已保存"))
        return self.not_found()


# ============================================================ 命令行
def cmd_import(folder, author=u""):
    n_new = n_dup = n_bad = 0
    for dp, _dn, fns in os.walk(folder):
        for fn in sorted(fns):
            ext = os.path.splitext(fn)[1].lower()
            if ext not in C.ALLOWED_EXTS or re.search(r"\.\d{4}\.rfa$", fn, re.I):
                continue
            src = os.path.join(dp, fn)
            tmp = os.path.join(DATA, "tmp", "imp_" + secrets.token_hex(6))
            shutil.copyfile(src, tmp)
            rel = os.path.relpath(dp, folder)
            hint = rel.split(os.sep)[0] if rel != "." else u""
            try:
                fid, new, why = add_file(tmp, fn, author, u"", hint if hint in disciplines() else u"", u"", None, None, "import")
                n_new += new
                n_dup += not new
                print(("新增" if new else "已有"), fid, fn, why)
            except Exception as e:
                n_bad += 1
                print("失败", fn, e)
    print("完成：新增 %d，已有 %d，失败 %d" % (n_new, n_dup, n_bad))


def main(argv):
    init()
    cmd = argv[1] if len(argv) > 1 else "serve"
    if cmd == "serve":
        srv = ThreadingHTTPServer((HOST, PORT), Handler)
        srv.daemon_threads = True
        print("天河落族库 %s 监听 http://%s:%d  数据目录 %s  后台%s" % (VERSION, HOST, PORT, DATA, "已开启" if ADMIN_PASSWORD else "未开启（设 ZU_ADMIN_PASSWORD）"))
        srv.serve_forever()
    elif cmd == "import":
        cmd_import(argv[2], argv[3] if len(argv) > 3 else u"")
    elif cmd == "reclassify":
        print("重新分类 %d 条" % reclassify_all())
    elif cmd == "rescan":
        print("重新读取 %d 个文件" % rescan_all())
    else:
        print(__doc__)


if __name__ == "__main__":
    main(sys.argv)
