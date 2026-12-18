# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图纸验版\n二维码"
__author__ = "tianheluo"
__doc__ = ("给图纸盖一个「验版二维码」：二维码里写着这张图的图号和打印时的版本。\n"
           "现场用手机微信/相机一扫，打开天河落验版页，和你发布的「最新版本清单」一比，就知道手里这张图是不是过期了。\n"
           "也能一键核对哪些图纸的二维码已经落后于当前版本、重新盖章，并导出最新版本清单（CSV）。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
# 二维码编码器（字节模式，纠错等级 M，版本 1~15）。按 ISO/IEC 18004 独立实现，没有用第三方库。

# 版本 -> (每块纠错码字数, [(块数, 每块数据码字数), ...])，纠错等级 M
_QR_M = {
    1: (10, [(1, 16)]), 2: (16, [(1, 28)]), 3: (26, [(1, 44)]), 4: (18, [(2, 32)]), 5: (24, [(2, 43)]),
    6: (16, [(4, 27)]), 7: (18, [(4, 31)]), 8: (22, [(2, 38), (2, 39)]), 9: (22, [(3, 36), (2, 37)]),
    10: (26, [(4, 43), (1, 44)]), 11: (30, [(1, 50), (4, 51)]), 12: (22, [(6, 36), (2, 37)]),
    13: (22, [(8, 37), (1, 38)]), 14: (24, [(4, 40), (5, 41)]), 15: (24, [(5, 41), (5, 42)]),
}
_QR_ALIGN = {
    1: [], 2: [6, 18], 3: [6, 22], 4: [6, 26], 5: [6, 30], 6: [6, 34], 7: [6, 22, 38], 8: [6, 24, 42],
    9: [6, 26, 46], 10: [6, 28, 50], 11: [6, 30, 54], 12: [6, 32, 58], 13: [6, 34, 62],
    14: [6, 26, 46, 66], 15: [6, 26, 48, 70],
}


def _gf_tables():
    exp = [0] * 512
    log = [0] * 256
    x = 1
    for i in range(255):
        exp[i] = x
        log[x] = i
        x <<= 1
        if x & 0x100:
            x ^= 0x11D
    for i in range(255, 512):
        exp[i] = exp[i - 255]
    return exp, log


_GF_EXP, _GF_LOG = _gf_tables()


def _gf_mul(a, b):
    if a == 0 or b == 0:
        return 0
    return _GF_EXP[_GF_LOG[a] + _GF_LOG[b]]


def rs_ecc(data, n):
    """Reed-Solomon 纠错码：data 是码字列表，返回 n 个纠错码字。"""
    gen = [1]
    for i in range(n):
        nxt = [0] * (len(gen) + 1)
        for j, g in enumerate(gen):
            nxt[j] ^= g
            nxt[j + 1] ^= _gf_mul(g, _GF_EXP[i])
        gen = nxt
    rem = [0] * n
    for d in data:
        f = d ^ rem[0]
        rem = rem[1:] + [0]
        for j in range(n):
            rem[j] ^= _gf_mul(gen[j + 1], f)
    return rem


def _bch(value, poly, bits):
    v = value << bits
    plen = poly.bit_length()
    while v.bit_length() >= plen:
        v ^= poly << (v.bit_length() - plen)
    return (value << bits) | v


def qr_capacity(ver):
    ec, groups = _QR_M[ver]
    data_cw = sum(n * k for n, k in groups)
    head = 4 + (8 if ver < 10 else 16)
    return (data_cw * 8 - head) // 8


def qr_pick_version(nbytes):
    for v in range(1, 16):
        if qr_capacity(v) >= nbytes:
            return v
    return None


def _codewords(data, ver):
    ec, groups = _QR_M[ver]
    data_cw = sum(n * k for n, k in groups)
    bits = []

    def put(val, n):
        for i in range(n - 1, -1, -1):
            bits.append((val >> i) & 1)
    put(4, 4)
    put(len(data), 8 if ver < 10 else 16)
    for b in data:
        put(b, 8)
    cap = data_cw * 8
    put(0, min(4, cap - len(bits)))
    while len(bits) % 8:
        bits.append(0)
    cws = [int("".join(str(b) for b in bits[i:i + 8]), 2) for i in range(0, len(bits), 8)]
    pad = [0xEC, 0x11]
    i = 0
    while len(cws) < data_cw:
        cws.append(pad[i % 2])
        i += 1
    blocks, eccs, pos = [], [], 0
    for n, k in groups:
        for _ in range(n):
            blk = cws[pos:pos + k]
            pos += k
            blocks.append(blk)
            eccs.append(rs_ecc(blk, ec))
    out = []
    for i in range(max(len(b) for b in blocks)):
        for b in blocks:
            if i < len(b):
                out.append(b[i])
    for i in range(ec):
        for e in eccs:
            out.append(e[i])
    return out


def _mask_bit(m, r, c):
    if m == 0:
        return (r + c) % 2 == 0
    if m == 1:
        return r % 2 == 0
    if m == 2:
        return c % 3 == 0
    if m == 3:
        return (r + c) % 3 == 0
    if m == 4:
        return (r // 2 + c // 3) % 2 == 0
    if m == 5:
        return (r * c) % 2 + (r * c) % 3 == 0
    if m == 6:
        return ((r * c) % 2 + (r * c) % 3) % 2 == 0
    return ((r + c) % 2 + (r * c) % 3) % 2 == 0


def _penalty(g):
    n = len(g)
    p = 0
    for lines in (g, [[g[r][c] for r in range(n)] for c in range(n)]):
        for row in lines:
            run = 1
            for i in range(1, n):
                if row[i] == row[i - 1]:
                    run += 1
                else:
                    if run >= 5:
                        p += run - 2
                    run = 1
            if run >= 5:
                p += run - 2
            s = "".join("1" if x else "0" for x in row)
            for pat in ("10111010000", "00001011101"):
                i = s.find(pat)
                while i >= 0:
                    p += 40
                    i = s.find(pat, i + 1)
    for r in range(n - 1):
        for c in range(n - 1):
            v = g[r][c]
            if v == g[r][c + 1] == g[r + 1][c] == g[r + 1][c + 1]:
                p += 3
    dark = sum(sum(1 for x in row if x) for row in g)
    p += abs(dark * 20 - n * n * 10) // (n * n) * 10
    return p


def qr_matrix(text):
    """文本（UTF-8 编码）→ 二维码模块矩阵 [[True=黑, ...], ...]，不含四周空白。太长（超过版本 15 容量）抛 ValueError。"""
    data = bytearray(text.encode("utf-8")) if not isinstance(text, (bytes, bytearray)) else bytearray(text)
    ver = qr_pick_version(len(data))
    if ver is None:
        raise ValueError("内容太长（%d 字节），二维码装不下，请缩短网址或清单地址" % len(data))
    n = ver * 4 + 17
    grid = [[False] * n for _ in range(n)]
    func = [[False] * n for _ in range(n)]

    def setf(r, c, v):
        grid[r][c] = v
        func[r][c] = True

    for (fr, fc) in ((0, 0), (0, n - 7), (n - 7, 0)):
        for dr in range(-1, 8):
            for dc in range(-1, 8):
                r, c = fr + dr, fc + dc
                if 0 <= r < n and 0 <= c < n:
                    d = max(abs(dr - 3), abs(dc - 3))
                    setf(r, c, d != 2 and d != 4)
    for i in range(8, n - 8):
        setf(6, i, i % 2 == 0)
        setf(i, 6, i % 2 == 0)
    al = _QR_ALIGN[ver]
    for r0 in al:
        for c0 in al:
            if (r0 == 6 and c0 == 6) or (r0 == 6 and c0 == al[-1]) or (r0 == al[-1] and c0 == 6):
                continue
            for dr in range(-2, 3):
                for dc in range(-2, 3):
                    setf(r0 + dr, c0 + dc, max(abs(dr), abs(dc)) != 1)
    # 预留格式信息区（先占位）
    for i in range(9):
        func[8][i] = func[i][8] = True
    for i in range(8):
        func[8][n - 1 - i] = func[n - 1 - i][8] = True
    setf(n - 8, 8, True)   # 暗模块
    if ver >= 7:
        vbits = _bch(ver, 0x1F25, 12)
        for i in range(18):
            b = bool((vbits >> i) & 1)
            r, c = i // 3, n - 11 + i % 3
            setf(r, c, b)
            setf(c, r, b)
    cws = _codewords(data, ver)
    bits = []
    for cw in cws:
        for i in range(7, -1, -1):
            bits.append(bool((cw >> i) & 1))
    k = 0
    col = n - 1
    upward = True
    while col > 0:
        if col == 6:
            col -= 1
        rows = range(n - 1, -1, -1) if upward else range(n)
        for r in rows:
            for c in (col, col - 1):
                if not func[r][c]:
                    grid[r][c] = bits[k] if k < len(bits) else False
                    k += 1
        upward = not upward
        col -= 2

    def with_mask(m):
        g = [row[:] for row in grid]
        for r in range(n):
            for c in range(n):
                if not func[r][c] and _mask_bit(m, r, c):
                    g[r][c] = not g[r][c]
        fbits = _bch((0 << 3) | m, 0x537, 10) ^ 0x5412   # 纠错等级 M = 00
        fb = [bool((fbits >> i) & 1) for i in range(15)]
        for i in range(6):
            g[i][8] = fb[i]
        g[7][8] = fb[6]
        g[8][8] = fb[7]
        g[8][7] = fb[8]
        for i in range(9, 15):
            g[8][14 - i] = fb[i]
        for i in range(8):
            g[8][n - 1 - i] = fb[i]
        for i in range(8, 15):
            g[n - 15 + i][8] = fb[i]
        g[n - 8][8] = True
        return g

    best = None
    for m in range(8):
        g = with_mask(m)
        pen = _penalty(g)
        if best is None or pen < best[0]:
            best = (pen, g)
    return best[1]


def row_runs(matrix):
    """每行连续黑模块的区段 [(行, 起列, 止列含), ...]，用来少画一点填充区域。"""
    out = []
    for r, row in enumerate(matrix):
        c = 0
        n = len(row)
        while c < n:
            if row[c]:
                s = c
                while c + 1 < n and row[c + 1]:
                    c += 1
                out.append((r, s, c))
            c += 1
    return out


def url_quote(s):
    """百分号编码（保留字母数字和 -_.~），IronPython 下不依赖 urllib。"""
    safe = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.~"
    out = []
    for b in bytearray(("%s" % s).encode("utf-8")):
        ch = chr(b)
        out.append(ch if ch in safe else "%%%02X" % b)
    return "".join(out)


def build_url(base, sheet_no, rev, date, project, src=""):
    """验版网址：base?s=图号&r=版本&d=日期&p=项目[&src=清单地址]。"""
    q = [("s", sheet_no), ("r", rev or "0"), ("d", date or ""), ("p", project or "")]
    if src:
        q.append(("src", src))
    sep = "&" if "?" in base else "?"
    return base + sep + "&".join(k + "=" + url_quote(v) for k, v in q if v != "" or k in ("s", "r"))


def stamp_tag(sheet_no, rev):
    """写进二维码填充区域「注释」参数的标记，用来认出本插件盖的章、读回盖章时的版本。"""
    return "THL-QR|%s|%s" % (sheet_no, rev or "0")


def parse_tag(text):
    """stamp_tag 的反向：返回 (图号, 版本)；不是本插件的标记返回 None。"""
    if not text or not text.startswith("THL-QR|"):
        return None
    parts = text.split("|")
    if len(parts) < 3:
        return None
    return parts[1], parts[2]


def outdated(stamps, current):
    """stamps: {图号: 盖章时版本}，current: {图号: 当前版本}。返回 [(图号, 盖章版本, 当前版本)]，按图号排序。"""
    out = []
    for no, rv in stamps.items():
        cur = current.get(no)
        if cur is not None and ("%s" % cur) != ("%s" % rv):
            out.append((no, rv, cur))
    out.sort()
    return out


def corner_origin(box, size, margin, corner):
    """box=(xmin, ymin, xmax, ymax)，返回二维码左下角坐标（同单位）。corner：右下/右上/左下/左上。"""
    x0, y0, x1, y1 = box
    x = x1 - margin - size if "右" in corner else x0 + margin
    y = y0 + margin if "下" in corner else y1 - margin - size
    return x, y


def csv_rows(sheets):
    """sheets: [(图号, 图名, 当前版本, 版本日期)] → 清单 CSV 的行（第一行表头，按图号排序）。"""
    rows = [["SheetNumber", "CurrentRevision", "LastUpdated", "SheetName"]]
    for no, name, rev, date in sorted(sheets):
        rows.append([no, rev or "0", date or "", name])
    return rows


# ============================================================
# Revit
# ============================================================
import io
import os
import csv
import json
import datetime
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py

import System

TITLE = "图纸验版二维码"
MM = 1.0 / 304.8
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "图纸验版二维码设置.json")
DEFAULTS = {"base": "https://tianheluo.com/verify", "src": "", "size": 20.0, "margin": 8.0, "corner": "右下",
            "label": True}


def load_settings():
    d = dict(DEFAULTS)
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_settings(d):
    try:
        if not os.path.isdir(os.path.dirname(SETTINGS)):
            os.makedirs(os.path.dirname(SETTINGS))
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def ask_settings(cur):
    fields = [
        {"key": "h1", "label": "验版网址", "kind": "header"},
        {"key": "base", "label": "验版页地址", "kind": "text",
         "hint": "默认用天河落官网的验版页；也可以换成你们自己的页面（会在后面加 ?s=图号&r=版本…）。"},
        {"key": "src", "label": "最新版本清单地址", "kind": "text",
         "hint": "可空。填一个公开可读的 CSV 地址（如 Google 表格「发布到网络」的 CSV、公司网盘直链），扫码时页面拿它比对。"},
        {"key": "h2", "label": "盖章位置", "kind": "header"},
        {"key": "corner", "label": "放在图框的", "kind": "choice",
         "choices": [("右下", "右下角"), ("右上", "右上角"), ("左下", "左下角"), ("左上", "左上角")]},
        {"key": "size", "label": "二维码边长 (mm)", "kind": "num", "min": 10, "max": 80, "hint": "打印尺寸；20mm 手机一般都扫得出。"},
        {"key": "margin", "label": "离图框边 (mm)", "kind": "num", "min": 0, "max": 200},
        {"key": "label", "label": "旁边写一行文字", "kind": "bool", "hint": "「扫码验版 图号 版本 日期」"},
    ]
    return su_fields_dialog(TITLE + " · 设置", "二维码里只写网址（图号、版本、日期），不含任何模型数据。清单地址只在你填了才会写进去。",
                            fields, cur, DEFAULTS, height=520)


def _p_str(e, bip_name):
    b = getattr(DB.BuiltInParameter, bip_name, None)
    if b is None:
        return ""
    p = e.get_Parameter(b)
    if p is None or not p.HasValue:
        return ""
    return p.AsString() or p.AsValueString() or ""


def sheet_info(sh):
    return (sh.SheetNumber, sh.Name, _p_str(sh, "SHEET_CURRENT_REVISION") or "0", _p_str(sh, "SHEET_CURRENT_REVISION_DATE"))


def all_sheets(doc):
    return [s for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet) if not s.IsPlaceholder]


def pick_sheets(doc, uidoc):
    sheets = all_sheets(doc)
    if not sheets:
        return []
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [s for s in sel if isinstance(s, DB.ViewSheet)]
    opts = ["全部图纸（%d 张）" % len(sheets)]
    if sel:
        opts.insert(0, "项目浏览器里选中的图纸（%d 张）" % len(sel))
    if isinstance(doc.ActiveView, DB.ViewSheet):
        opts.insert(0, "当前图纸 %s" % doc.ActiveView.SheetNumber)
    opts.append("从列表里挑")
    pick = forms.CommandSwitchWindow.show(opts, message="给哪些图纸盖章？")
    if not pick:
        return []
    if pick.startswith("当前图纸"):
        return [doc.ActiveView]
    if pick.startswith("项目浏览器"):
        return sel
    if pick.startswith("全部"):
        return sheets
    items = sorted(sheets, key=lambda s: s.SheetNumber)
    names = ["%s  %s" % (s.SheetNumber, s.Name) for s in items]
    got = forms.SelectFromList.show(names, title="选图纸", multiselect=True) or []
    got = set(got)
    return [s for s, nm in zip(items, names) if nm in got]


def solid_region_type(doc):
    """找（或建）一个实心黑色的填充区域类型。"""
    solid = None
    for fp in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        try:
            if fp.GetFillPattern().IsSolidFill:
                solid = fp
                break
        except Exception:
            pass
    has_fg = hasattr(DB.FilledRegionType, "ForegroundPatternId")
    types = list(DB.FilteredElementCollector(doc).OfClass(DB.FilledRegionType))
    for t in types:
        if t.Name == "THL 验版二维码":
            return t
    for t in types:
        try:
            pid = t.ForegroundPatternId if has_fg else t.FillPatternId
            col = t.ForegroundPatternColor if has_fg else t.Color
            if solid is not None and pid == solid.Id and col.Red == 0 and col.Green == 0 and col.Blue == 0:
                return t
        except Exception:
            pass
    if not types or solid is None:
        return None
    t = types[0].Duplicate("THL 验版二维码")
    try:
        if has_fg:
            t.ForegroundPatternId = solid.Id
            t.ForegroundPatternColor = DB.Color(0, 0, 0)
            try:
                t.BackgroundPatternId = DB.ElementId.InvalidElementId
            except Exception:
                pass
        else:
            t.FillPatternId = solid.Id
            t.Color = DB.Color(0, 0, 0)
        t.IsMasking = False
    except Exception:
        pass
    return t


def invisible_style(doc):
    try:
        cat = doc.Settings.Categories.get_Item(DB.BuiltInCategory.OST_InvisibleLines)
        return cat.GetGraphicsStyle(DB.GraphicsStyleType.Projection)
    except Exception:
        return None


def sheet_box(doc, sh):
    for tb in DB.FilteredElementCollector(doc, sh.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType():
        bb = tb.get_BoundingBox(sh)
        if bb is not None:
            return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)
    o = sh.Outline
    return (o.Min.U, o.Min.V, o.Max.U, o.Max.V)


def find_stamps(doc, sh=None):
    """本插件盖过的章：[(元素, 图号, 版本)]（填充区域和旁边那行文字都算）。"""
    out = []
    for cls in (DB.FilledRegion, DB.TextNote):
        col = DB.FilteredElementCollector(doc, sh.Id) if sh is not None else DB.FilteredElementCollector(doc)
        for e in col.OfClass(cls):
            p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            t = parse_tag(p.AsString() if p is not None else "")
            if t:
                out.append((e, t[0], t[1]))
    return out


def _rect_loop(x0, y0, x1, y1):
    pts = [DB.XYZ(x0, y0, 0), DB.XYZ(x1, y0, 0), DB.XYZ(x1, y1, 0), DB.XYZ(x0, y1, 0)]
    loop = DB.CurveLoop()
    for i in range(4):
        loop.Append(DB.Line.CreateBound(pts[i], pts[(i + 1) % 4]))
    return loop


def stamp(doc, sh, cfg, rtype, inv, project):
    no, name, rev, date = sheet_info(sh)
    for e, _, _ in find_stamps(doc, sh):
        doc.Delete(e.Id)
    url = build_url(cfg["base"], no, rev, date, project, cfg.get("src", ""))
    m = qr_matrix(url)
    n = len(m)
    size = float(cfg["size"]) * MM
    mod = size / n
    x, y = corner_origin(sheet_box(doc, sh), size, float(cfg["margin"]) * MM, cfg["corner"])
    tag = stamp_tag(no, rev)
    eps = mod * 0.02   # 相邻两行之间留一丝缝，避免两个区域边界重合报错；打印看不出来
    rows = {}
    for r, c0, c1 in row_runs(m):
        rows.setdefault(r, []).append((c0, c1))
    for r, runs in rows.items():
        top = y + size - r * mod
        loops = [_rect_loop(x + c0 * mod, top - mod + eps, x + (c1 + 1) * mod, top) for c0, c1 in runs]
        fr = DB.FilledRegion.Create(doc, rtype.Id, sh.Id, loops)
        if inv is not None:
            try:
                fr.SetLineStyleId(inv.Id)
            except Exception:
                pass
        p = fr.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
        if p is not None and not p.IsReadOnly:
            p.Set(tag)
    if cfg.get("label"):
        try:
            tnt = doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType)
            txt = "扫码验版  %s  版本 %s  %s" % (no, rev, date or datetime.date.today().isoformat())
            ty = y - 1.5 * MM if "下" not in cfg["corner"] else y + size + 3.5 * MM
            tn = DB.TextNote.Create(doc, sh.Id, DB.XYZ(x, ty, 0), txt, tnt)
            p = tn.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            if p is not None and not p.IsReadOnly:
                p.Set(tag)
        except Exception:
            pass
    return url


def export_csv(doc):
    rows = csv_rows([sheet_info(s) for s in all_sheets(doc)])
    path = forms.save_file(file_ext='csv', default_name="最新版本清单.csv", title=TITLE)
    if not path:
        return
    with io.open(path, 'w', encoding='utf-8-sig', newline='') as f:
        csv.writer(f).writerows(rows)
    forms.alert("已导出 %d 张图纸的当前版本：\n%s\n\n把这份清单放到一个公开可读的地址（例如 Google 表格「发布到网络」成 CSV），"
                "地址填进设置里的「最新版本清单地址」，扫码时就能自动比对。" % (len(rows) - 1, path), title=TITLE)


def run_stamp(doc, sheets, cfg):
    rtype = None
    project = ""
    try:
        pi = doc.ProjectInformation
        project = pi.Number or pi.Name or ""
    except Exception:
        pass
    done, errs, last = 0, [], ""
    with revit.Transaction("盖验版二维码", doc=doc):
        rtype = solid_region_type(doc)
        if rtype is None:
            forms.alert("工程里找不到可用的填充区域类型或实心填充图案，没法画二维码。", title=TITLE)
            return
        inv = invisible_style(doc)
        for sh in sheets:
            try:
                last = stamp(doc, sh, cfg, rtype, inv, project)
                done += 1
            except Exception as ex:
                errs.append("%s：%s" % (sh.SheetNumber, ex))
    msg = "已给 %d 张图纸盖上验版二维码（Ctrl+Z 可撤销）。" % done
    if errs:
        msg += "\n%d 张失败：\n%s" % (len(errs), "\n".join(errs[:10]))
    forms.alert(msg, title=TITLE, sub_msg="示例网址：\n" + last if last else None)


def run_check(doc):
    stamps = {}
    for e, no, rv in find_stamps(doc):
        stamps[no] = rv
    if not stamps:
        forms.alert("这个工程里还没有盖过验版二维码。", title=TITLE)
        return
    cur = dict((s.SheetNumber, sheet_info(s)[2]) for s in all_sheets(doc))
    bad = outdated(stamps, cur)
    if not bad:
        forms.alert("%d 张已盖章的图纸，二维码里的版本都和当前版本一致。" % len(stamps), title=TITLE)
        return
    lines = ["%s：章上是 %s，当前是 %s" % b for b in bad[:40]]
    if forms.alert("%d 张图纸的二维码已经落后于当前版本，要重新盖章吗？" % len(bad), title=TITLE,
                   sub_msg="\n".join(lines), ok=False, yes=True, no=True):
        nos = set(b[0] for b in bad)
        run_stamp(doc, [s for s in all_sheets(doc) if s.SheetNumber in nos], load_settings())


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    while True:
        pick = forms.CommandSwitchWindow.show(
            ["盖章 / 重新盖章", "核对哪些二维码过期了", "导出最新版本清单 (CSV)", "设置", "关闭"],
            message="现场扫码就知道图纸是不是最新版。")
        if pick == "盖章 / 重新盖章":
            sheets = pick_sheets(doc, uidoc)
            if sheets:
                run_stamp(doc, sheets, load_settings())
        elif pick == "核对哪些二维码过期了":
            run_check(doc)
        elif pick == "导出最新版本清单 (CSV)":
            export_csv(doc)
        elif pick == "设置":
            v = ask_settings(load_settings())
            if v:
                save_settings(v)
        else:
            break


if __name__ == "__main__":
    main()
