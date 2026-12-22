# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "Excel表格\n放进图纸"
__author__ = "tianheluo"
__doc__ = ("把 Excel 里的表格画成绘图视图，合并格、字号、对齐、边框都保留，可放到图纸。\n"
           "表格改了以后点「更新」，按原来的文件重新画一遍，图纸上的位置不变。\n"
           "不需要装 Excel，支持 .xlsx；画出来的是详图线和文字，打印导出都正常。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re
import datetime as _dt
import zipfile as _zip
import xml.etree.ElementTree as _et

_NS = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
_RNS = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}"
PT = 0.352778      # 1 磅 = 0.3528 mm


def col_no(s):
    n = 0
    for ch in s:
        n = n * 26 + ord(ch) - 64
    return n - 1


def ref_rc(ref):
    m = _re.match(r"\$?([A-Z]+)\$?(\d+)$", ref.strip().upper())
    if not m:
        raise ValueError("单元格写法不对：%s" % ref)
    return int(m.group(2)) - 1, col_no(m.group(1))


def parse_range(s):
    """「A1:F20」→ (r0, c0, r1, c1)；空串返回 None（用整张表的已用区域）。"""
    s = (s or "").strip()
    if not s:
        return None
    a, _, b = s.partition(":")
    r0, c0 = ref_rc(a)
    r1, c1 = ref_rc(b or a)
    return min(r0, r1), min(c0, c1), max(r0, r1), max(c0, c1)


def fmt_number(v, code):
    """按 Excel 数字格式显示（常用的：小数位、千分位、百分比、日期）；其它格式去掉多余的 0。"""
    x = float(v)
    c = _re.sub(r'"[^"]*"|\[[^\]]*\]|\\.', "", code or "General").split(";")[0]
    if _re.search(r"[ymdhs]", c, _re.I) and "0" not in c.replace("00", "") and c != "General":
        d = _dt.datetime(1899, 12, 30) + _dt.timedelta(days=x)
        if _re.search(r"[yd]", c, _re.I):
            return "%04d-%02d-%02d" % (d.year, d.month, d.day) if "d" in c.lower() else "%04d-%02d" % (d.year, d.month)
        return "%02d:%02d" % (d.hour, d.minute)
    pct = "%" in c
    if pct:
        x *= 100
    m = _re.search(r"[0#](?:\.([0#]+))?(?=[^0#]*$)", c)
    if "General" in c or not m:
        s = "%.10g" % x
    else:
        n = len(m.group(1) or "")
        s = "%.*f" % (n, x)
        if "#,##" in c:
            a, dot, b = s.partition(".")
            neg, a = a.startswith("-"), a.lstrip("-")
            a = _re.sub(r"(?<=\d)(?=(\d{3})+$)", ",", a)
            s = ("-" if neg else "") + a + dot + b
        opt = len(_re.sub("0+", "", m.group(1) or ""))      # 「0.##」里的 # 位是可省的 0
        for _ in range(opt):
            if "." in s and s.endswith("0"):
                s = s[:-1]
        s = s.rstrip(".") if "." in s and s.endswith(".") else s
    pre = _re.findall(r'"([^"]*)"', (code or "").split(";")[0])
    tail = "".join(pre) if pre and (code or "").split(";")[0].rstrip().endswith('"') else ""
    return s + ("%" if pct else "") + tail


_BUILTIN = {0: "General", 1: "0", 2: "0.00", 3: "#,##0", 4: "#,##0.00", 9: "0%", 10: "0.00%", 14: "yyyy-mm-dd", 15: "d-mmm-yy", 17: "mmm-yy",
            20: "h:mm", 21: "h:mm:ss", 22: "yyyy-mm-dd h:mm", 37: "#,##0", 38: "#,##0", 39: "#,##0.00", 40: "#,##0.00", 49: "@", 57: "yyyy-mm", 58: "m-d", 31: "yyyy-m-d"}


def _on(node, tag):
    x = node.find(_NS + tag) if node is not None else None
    return x is not None and x.get("val") not in ("0", "false")


def _styles(z):
    if "xl/styles.xml" not in z.namelist():
        return []
    root = _et.fromstring(z.read("xl/styles.xml"))
    fm = dict(_BUILTIN)
    for n in root.iter(_NS + "numFmt"):
        fm[int(n.get("numFmtId"))] = n.get("formatCode")
    fonts = []
    for f in root.find(_NS + "fonts"):
        sz = f.find(_NS + "sz")
        fonts.append((float(sz.get("val")) if sz is not None else 11.0, _on(f, "b")))
    borders = []
    for b in root.find(_NS + "borders"):
        borders.append(tuple(bool(b.find(_NS + k) is not None and b.find(_NS + k).get("style") not in (None, "none")) for k in ("left", "right", "top", "bottom")))
    out = []
    for x in root.find(_NS + "cellXfs"):
        al = x.find(_NS + "alignment")
        size, bold = fonts[int(x.get("fontId") or 0)]
        out.append(dict(fmt=fm.get(int(x.get("numFmtId") or 0), "General"), size=size, bold=bold, border=borders[int(x.get("borderId") or 0)],
                        h=(al.get("horizontal") if al is not None else None) or "", v=(al.get("vertical") if al is not None else None) or "bottom",
                        wrap=al is not None and al.get("wrapText") in ("1", "true")))
    return out


def sheet_names(path):
    z = _zip.ZipFile(path)
    try:
        return [s.get("name") for s in _et.fromstring(z.read("xl/workbook.xml")).iter(_NS + "sheet")]
    finally:
        z.close()


def read_table(path, sheet, rng=None):
    """读一张表 → {cols:[mm], rows:[mm], cells:[{r,c,rs,cs,text,size,bold,h,v,wrap,border}]}；隐藏的行列不要。"""
    z = _zip.ZipFile(path)
    try:
        shared = []
        if "xl/sharedStrings.xml" in z.namelist():
            for si in _et.fromstring(z.read("xl/sharedStrings.xml")).iter(_NS + "si"):
                shared.append("".join(t.text or "" for p in ([si] if si.find(_NS + "r") is None else si.findall(_NS + "r")) for t in p.findall(_NS + "t")))
        target = dict((r.get("Id"), r.get("Target")) for r in _et.fromstring(z.read("xl/_rels/workbook.xml.rels")))
        rid = [s.get(_RNS + "id") for s in _et.fromstring(z.read("xl/workbook.xml")).iter(_NS + "sheet") if s.get("name") == sheet]
        if not rid:
            raise ValueError("文件里没有工作表「%s」" % sheet)
        t = target[rid[0]]
        root = _et.fromstring(z.read(t.lstrip("/") if t.startswith("/") else "xl/" + t))
        styles = _styles(z)
    finally:
        z.close()
    fp = root.find(_NS + "sheetFormatPr")
    dw = float(fp.get("defaultColWidth") or 8.43) if fp is not None else 8.43
    dh = float(fp.get("defaultRowHeight") or 15) if fp is not None else 15.0
    widths, hidden_c = {}, set()
    for c in root.iter(_NS + "col"):
        for i in range(int(c.get("min")) - 1, min(int(c.get("max")), 2000)):
            widths[i] = float(c.get("width") or dw)
            if c.get("hidden") in ("1", "true"):
                hidden_c.add(i)
    heights, hidden_r, cell = {}, set(), {}
    for row in root.iter(_NS + "row"):
        r = int(row.get("r")) - 1
        if row.get("ht"):
            heights[r] = float(row.get("ht"))
        if row.get("hidden") in ("1", "true"):
            hidden_r.add(r)
        for c in row.findall(_NS + "c"):
            rr, cc = ref_rc(c.get("r"))
            st = styles[int(c.get("s") or 0)] if styles else dict(fmt="General", size=11.0, bold=False, border=(False,) * 4, h="", v="bottom", wrap=False)
            v, tp, num = c.find(_NS + "v"), c.get("t"), False
            if tp == "s" and v is not None:
                txt = shared[int(v.text)]
            elif tp == "inlineStr":
                txt = "".join(x.text or "" for x in c.iter(_NS + "t"))
            elif v is None or v.text is None:
                txt = ""
            elif tp == "b":
                txt = "TRUE" if v.text == "1" else "FALSE"
            elif tp in ("str", "e"):
                txt = v.text
            else:
                txt, num = fmt_number(v.text, st["fmt"]), True
            cell[rr, cc] = (txt, st, num)
    merges = [ref_rc(m.get("ref").split(":")[0]) + ref_rc(m.get("ref").split(":")[-1]) for m in root.iter(_NS + "mergeCell")]
    if rng is None:
        used = [k for k, (txt, st, _) in cell.items() if txt or any(st["border"])]
        if not used:
            raise ValueError("工作表「%s」是空的" % sheet)
        rng = (min(k[0] for k in used), min(k[1] for k in used), max(k[0] for k in used), max(k[1] for k in used))
    r0, c0, r1, c1 = rng
    if (r1 - r0 + 1) * (c1 - c0 + 1) > 20000:
        raise ValueError("区域太大（%d 行 × %d 列），请填要用的单元格范围" % (r1 - r0 + 1, c1 - c0 + 1))
    rs = [r for r in range(r0, r1 + 1) if r not in hidden_r]
    cs = [c for c in range(c0, c1 + 1) if c not in hidden_c]
    ri, ci = dict((r, i) for i, r in enumerate(rs)), dict((c, i) for i, c in enumerate(cs))
    span, covered = {}, set()
    for a, b, c, d in merges:
        rr, cc = [r for r in range(a, c + 1) if r in ri], [x for x in range(b, d + 1) if x in ci]
        if rr and cc:
            span[rr[0], cc[0]] = (a, b, c, d, len(rr), len(cc))
            covered.update((r, x) for r in rr for x in cc)
            covered.discard((rr[0], cc[0]))
    out = []
    for r in rs:
        for c in cs:
            if (r, c) in covered:
                continue
            m = span.get((r, c))
            src = cell.get((m[0], m[1]) if m else (r, c))
            if src is None:
                continue
            txt, st, num = src
            bd = st["border"]
            if m:      # 合并格的右、下边框写在最后一格上
                last = cell.get((m[2], m[3]))
                lb = last[1]["border"] if last else bd
                bd = (bd[0], lb[1], bd[2], lb[3])
            out.append(dict(r=ri[r], c=ci[c], rs=m[4] if m else 1, cs=m[5] if m else 1, text=txt, size=st["size"], bold=st["bold"], wrap=st["wrap"],
                            h=st["h"] if st["h"] in ("left", "center", "right") else ("center" if st["h"] else ("right" if num else "left")), v=st["v"], border=bd))
    # Excel 列宽单位约是「0 的宽度」：像素 = 字符数 × 7 + 5，96 像素 = 25.4 mm
    return dict(cols=[(widths.get(c, dw) * 7 + 5) * 25.4 / 96 for c in cs], rows=[heights.get(r, dh) * PT for r in rs], cells=out)


def grid_lines(tb, all_lines=False):
    """要画的线段（合并共线相接的）：[(x0, y0, x1, y1)]，毫米，左上角为原点、y 向下为负。"""
    X, Y = [0.0], [0.0]
    for w in tb["cols"]:
        X.append(X[-1] + w)
    for h in tb["rows"]:
        Y.append(Y[-1] - h)
    H, V = set(), set()
    seen = set()
    for c in tb["cells"]:
        r0, c0, r1, c1 = c["r"], c["c"], c["r"] + c["rs"], c["c"] + c["cs"]
        seen.update((r, k) for r in range(r0, r1) for k in range(c0, c1))
        l, r, t, b = (True,) * 4 if all_lines else c["border"]
        if t:
            H.update((r0, k) for k in range(c0, c1))
        if b:
            H.update((r1, k) for k in range(c0, c1))
        if l:
            V.update((c0, k) for k in range(r0, r1))
        if r:
            V.update((c1, k) for k in range(r0, r1))
    if all_lines:
        for r in range(len(tb["rows"])):
            for k in range(len(tb["cols"])):
                if (r, k) not in seen:
                    H.update([(r, k), (r + 1, k)])
                    V.update([(k, r), (k + 1, r)])
    out = []

    def runs(S, make):
        for i in sorted(set(a for a, _ in S)):
            ks = sorted(k for a, k in S if a == i)
            s = p = ks[0]
            for k in ks[1:] + [None]:
                if k is None or k != p + 1:
                    out.append(make(i, s, p + 1))
                    s = k
                p = k
    runs(H, lambda i, a, b: (X[a], Y[i], X[b], Y[i]))
    runs(V, lambda i, a, b: (X[i], Y[a], X[i], Y[b]))
    return out


# ============================================================
# Revit
# ============================================================
import os
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py
import io
import json
# @include _shared/rv_store.py

TITLE = "Excel 表格放进图纸"
GUID = "6d0a3c1e-52d7-4b0f-9f5a-7c4e1b8a2d10"
SCHEMA = "THL_ExcelTable"


def text_type(doc, mm, bold, font, cache):
    mm = round(mm * 10) / 10.0
    key = (mm, bold)
    if key in cache:
        return cache[key]
    name = "THL 表格 %s %.1fmm%s" % (font, mm, " 粗" if bold else "")
    hit = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.TextNoteType) if rk_name(t) == name]
    if hit:
        cache[key] = hit[0]
        return hit[0]
    base = doc.GetElement(doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType))
    if base is None:
        base = DB.FilteredElementCollector(doc).OfClass(DB.TextNoteType).FirstElement()
    t = base.Duplicate(name)
    B = DB.BuiltInParameter
    for b, v in ((B.TEXT_SIZE, mm / RK_FT), (B.TEXT_FONT, font), (B.TEXT_STYLE_BOLD, 1 if bold else 0), (B.TEXT_STYLE_ITALIC, 0), (B.TEXT_STYLE_UNDERLINE, 0),
                 (B.TEXT_WIDTH_SCALE, 0.8), (B.TEXT_BACKGROUND, 1), (B.TEXT_BOX_VISIBILITY, 0), (B.LEADER_OFFSET_SHEET, 0.2 / RK_FT)):
        p = t.get_Parameter(b)
        if p is not None and not p.IsReadOnly:
            p.Set(v)
    cache[key] = t
    return t


def draw(doc, view, tb, cfg):
    k = cfg["scale"] / 100.0
    P = lambda x, y: DB.XYZ(x * k / RK_FT, y * k / RK_FT, 0)
    short = doc.Application.ShortCurveTolerance
    for x0, y0, x1, y1 in grid_lines(tb, cfg["all"]):
        a, b = P(x0, y0), P(x1, y1)
        if a.DistanceTo(b) > short * 1.01:
            doc.Create.NewDetailCurve(view, DB.Line.CreateBound(a, b))
    X, Y = [0.0], [0.0]
    for w in tb["cols"]:
        X.append(X[-1] + w)
    for h in tb["rows"]:
        Y.append(Y[-1] - h)
    cache, notes = {}, []
    HA = {"left": DB.HorizontalTextAlignment.Left, "center": DB.HorizontalTextAlignment.Center, "right": DB.HorizontalTextAlignment.Right}
    for c in tb["cells"]:
        s = c["text"].strip()
        if not s:
            continue
        x0, x1, y0, y1 = X[c["c"]], X[c["c"] + c["cs"]], Y[c["r"]], Y[c["r"] + c["rs"]]
        hmm = c["size"] * PT * 0.78      # Excel 磅值含行距，Revit 字高按大写字母高
        op = DB.TextNoteOptions(text_type(doc, hmm * k, c["bold"], cfg["font"], cache).Id)
        op.HorizontalAlignment = HA[c["h"]]
        pad = 0.8
        x = {"left": x0 + pad, "center": (x0 + x1) / 2.0, "right": x1 - pad}[c["h"]]
        n = None
        if c["wrap"]:
            wd = max((x1 - x0 - 2 * pad) * k / RK_FT, DB.TextElement.GetMinimumAllowedWidth(doc, op.TypeId) * 1.01)
            n = DB.TextNote.Create(doc, view.Id, P(x, y0), wd, s, op)
        else:
            n = DB.TextNote.Create(doc, view.Id, P(x, y0), s, op)
        notes.append((n, x, y0, y1, c["v"]))
    doc.Regenerate()
    for n, x, y0, y1, va in notes:      # 按真实高度上下对齐
        h = n.Height * RK_FT / k
        room = (y0 - y1) - h
        d = room / 2.0 if va == "center" else (0.3 if va == "top" else room - 0.3)
        n.Coord = DB.XYZ(n.Coord.X, (y0 - d) * k / RK_FT, 0)
    return len(notes)


def ask(cfg):
    names = sheet_names(cfg["path"])
    fonts = ["宋体", "仿宋", "黑体", "微软雅黑", "Arial"]
    r = rk_form(TITLE, "文件：%s\n范围留空 = 整张表的已用区域。" % cfg["path"],
                [("sheet", "工作表", "combo", cfg.get("sheet", names[0]), names), ("range", "单元格范围（如 A1:H30）", "text", cfg.get("range", "")),
                 ("scale", "缩放 %", "text", "%g" % cfg.get("scale", 100)), ("font", "字体", "edit", cfg.get("font", "宋体"), fonts),
                 ("all", "所有格子都画边框（不勾 = 按 Excel 里的边框）", "check", cfg.get("all", False)),
                 ("name", "绘图视图名", "text", cfg.get("name", os.path.splitext(os.path.basename(cfg["path"]))[0]))], ok="画表")
    if not r:
        return None
    sc = rk_num(r["scale"], "缩放", 10, 500)
    if sc is None:
        return None
    try:
        parse_range(r["range"])
    except ValueError as ex:
        forms.alert("%s" % ex, title=TITLE)
        return None
    r["scale"], r["path"] = sc, cfg["path"]
    return r


def load(cfg):
    return read_table(cfg["path"], cfg["sheet"], parse_range(cfg["range"]))


def do_new():
    doc = revit.doc
    path = forms.pick_file(file_ext="xlsx", title="选 Excel 文件（.xlsx）")
    if not path:
        return
    try:
        cfg = ask({"path": path})
        if not cfg:
            return
        tb = load(cfg)
    except (IOError, ValueError, KeyError) as ex:
        forms.alert("读不了这个文件：%s\n如果文件正在 Excel 里打开，先关掉再试。" % rk_err(ex), title=TITLE)
        return
    vt = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Drafting]
    if not vt:
        forms.alert("项目里没有「绘图视图」类型。", title=TITLE)
        return
    act = doc.ActiveView
    with RkTx(doc, TITLE):
        v = DB.ViewDrafting.Create(doc, vt[0].Id)
        v.Name = rk_free(rk_view_name(cfg["name"]), rk_view_names(doc))
        v.Scale = 1
        n = draw(doc, v, tb, cfg)
        rs_put(v, GUID, SCHEMA, json.dumps(cfg))
        if isinstance(act, DB.ViewSheet) and not act.IsPlaceholder:
            doc.Regenerate()
            o = act.Outline
            DB.Viewport.Create(doc, act.Id, v.Id, DB.XYZ((o.Min.U + o.Max.U) / 2.0, (o.Min.V + o.Max.V) / 2.0, 0))
    where = "并放在当前图纸中间，请拖到合适位置。" if isinstance(act, DB.ViewSheet) else "从项目浏览器拖到图纸上即可（比例 1:1）。"
    if not isinstance(act, DB.ViewSheet):
        revit.uidoc.ActiveView = v
    forms.alert("已画好 %d 行 × %d 列，%d 段文字，视图「%s」，%s" % (len(tb["rows"]), len(tb["cols"]), n, v.Name, where), title=TITLE)


def tables(doc):
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewDrafting):
        s = "" if v.IsTemplate else rs_get(v, GUID)
        if s:
            out.append((v, json.loads(s)))
    return out


def do_update():
    doc = revit.doc
    ts = tables(doc)
    pick = rk_pick(ts, lambda t: "%s  ←  %s [%s]" % (t[0].Name, t[1]["path"], t[1]["sheet"]), "勾选要更新的表格", multi=True)
    if not pick:
        return
    ready, bad = [], []
    for v, cfg in pick:
        if not os.path.exists(cfg["path"]):
            if rk_yes("「%s」的 Excel 文件找不到了：\n%s\n要重新指定文件吗？" % (v.Name, cfg["path"]), TITLE):
                p = forms.pick_file(file_ext="xlsx", title="选新的 Excel 文件")
                if p:
                    cfg["path"] = p
        try:
            ready.append((v, cfg, load(cfg)))
        except Exception as ex:
            bad.append("%s：%s" % (v.Name, rk_err(ex)))

    def go(it):
        v, cfg, tb = it
        old = [e for e in DB.FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType() if isinstance(e, (DB.TextNote, DB.DetailCurve))]
        if old:
            doc.Delete(rk_ids(old))
        draw(doc, v, tb, cfg)
        rs_put(v, GUID, SCHEMA, json.dumps(cfg))
    if ready and rk_yes("将重画 %d 张表格。这些绘图视图里的线和文字会先清掉（包括你手动加的），图纸上的位置不变。继续吗？" % len(ready), TITLE):
        done, b2 = rk_each(doc, "更新 Excel 表格", ready, go, lambda it: it[0].Name)
        rk_report(TITLE, "已更新 %d 张表格。" % len(done), bad + b2, "Ctrl+Z 可撤销。")
    elif bad:
        rk_report(TITLE, "没有更新。", bad)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    n = len(tables(doc))
    if not n:
        do_new()
        return
    rk_menu(TITLE, [("放一张新表格", do_new), ("更新已有表格（%d 张）" % n, do_update)])


if __name__ == "__main__":
    main()
