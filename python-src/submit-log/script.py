# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "报审\n记录台账"
__author__ = "tianheluo"
__doc__ = ("把每一次图纸报审记进模型里：哪天、报给谁、报了哪些图、当时是第几版、审查意见和回复、通过没有。\n"
           "新建报审批次时可同时建一条 Revit 修订并挂到这些图纸上（图签修订表自动出来）；\n"
           "导出图纸目录和意见回复表（Excel），审图单位的意见用 Excel 填好再导回；总览一眼看出哪些图从没报过、哪些还有意见没关。\n"
           "还能导出 AutoCAD「图集管理 → 批量报审」认的台账。记录存在模型里（可撤销），随模型走，同事打开也能看到。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
STATUSES = ["已送审", "审查中", "有意见待回复", "已回复", "已通过", "退回重报"]
OPEN_COMMENT = ("", "待回复", "未关闭", "未回复", "open")
ALIASES = {
    "no": ("序号", "意见编号", "编号", "no", "#"),
    "sheet": ("图号", "图纸编号", "图纸号", "sheet", "sheet no"),
    "text": ("审查意见", "意见", "问题", "comment", "comments"),
    "reply": ("回复", "答复", "设计回复", "reply", "response"),
    "state": ("状态", "处理状态", "是否关闭", "state", "status"),
}


def next_batch_id(batches):
    n = 0
    for b in batches:
        try:
            n = max(n, int(b.get("id", "B0")[1:]))
        except Exception:
            pass
    return "B%03d" % (n + 1)


def header_map(row):
    """表头行 → {字段: 列号}，按 ALIASES 认（去空格、不分大小写）。"""
    out = {}
    for i, c in enumerate(row):
        k = ("%s" % (c or "")).strip().lower().replace(" ", "")
        for f, names in ALIASES.items():
            if f not in out and k in [n.replace(" ", "").lower() for n in names]:
                out[f] = i
    return out


def parse_comments(rows):
    """Excel 一个工作表的行 → 意见列表。找第一行认得出「审查意见」的作为表头。"""
    for hi, row in enumerate(rows[:10]):
        hm = header_map(row)
        if "text" in hm:
            break
    else:
        return None
    out = []
    for row in rows[hi + 1:]:
        get = lambda f: ("%s" % row[hm[f]]).strip() if f in hm and hm[f] < len(row) and row[hm[f]] is not None else ""
        text = get("text")
        if not text:
            continue
        out.append({"no": get("no") or str(len(out) + 1), "sheet": get("sheet"), "text": text,
                    "reply": get("reply"), "state": get("state") or ("已回复" if get("reply") else "待回复")})
    return out


def is_open(c):
    s = (c.get("state") or "").strip().lower()
    return s in OPEN_COMMENT or ("待" in s) or ("未" in s)


def sheet_overview(batches, sheets):
    """sheets: [(图号, 图名, 当前版次)] → 每张图一行：图号、图名、当前版次、报审次数、最近批次、最近日期、最近状态、未关闭意见。"""
    rows = []
    for no, name, rev in sheets:
        hits = [b for b in batches if any(s.get("no") == no for s in b.get("sheets", []))]
        hits.sort(key=lambda b: (b.get("date", ""), b.get("id", "")))
        last = hits[-1] if hits else None
        open_n = sum(1 for b in batches for c in b.get("comments", []) if c.get("sheet") == no and is_open(c))
        rows.append([no, name, rev, len(hits), last.get("name", "") if last else "", last.get("date", "") if last else "",
                     last.get("status", "") if last else "从未报审", open_n])
    return rows


def rev_changed(batch, current):
    """报审后又升版的图：current {图号: 当前版次}。"""
    out = []
    for s in batch.get("sheets", []):
        cur = current.get(s.get("no"))
        if cur is not None and s.get("rev", "") != cur:
            out.append((s.get("no"), s.get("rev", ""), cur))
    return out


def catalog_rows(batch):
    rows = [["序号", "图号", "图名", "版次", "送审日期"]]
    for i, s in enumerate(batch.get("sheets", [])):
        rows.append([i + 1, s.get("no", ""), s.get("name", ""), s.get("rev", ""), batch.get("date", "")])
    return rows


def comment_rows(batch, blank=15):
    rows = [["序号", "图号", "审查意见", "回复", "状态"]]
    cs = batch.get("comments", [])
    for c in cs:
        rows.append([c.get("no", ""), c.get("sheet", ""), c.get("text", ""), c.get("reply", ""), c.get("state", "")])
    if not cs:
        for i in range(blank):
            rows.append([i + 1, "", "", "", ""])
    return rows


def acad_ledger(batch):
    """AutoCAD 图集管理「批量报审」台账的三张表（系统 / 图纸 / 设置）。一个报审批次 = 一个「系统」。
    系统DWG、报审图框等路径需要在 Excel 里补上。"""
    sysname = batch.get("name", "") or batch.get("id", "")
    sys_rows = [["系统", "出", "系统DWG", "报审图框", "报审编号", "标题", "Rev No", "修订说明", "出图日期", "修订人", "输出PDF"],
                [sysname, 1, "", "", batch.get("id", ""), sysname, "", batch.get("note", "") or sysname,
                 batch.get("date", ""), batch.get("by", ""), ""]]
    sheet_rows = [["系统", "出", "布局", "图号", "图名", "新版本"]]
    for s in batch.get("sheets", []):
        sheet_rows.append([sysname, 1, s.get("no", ""), s.get("no", ""), s.get("name", ""), "+1"])
    set_rows = [["项", "值"], ["送审单位", batch.get("to", "")]]
    return [("系统", sys_rows), ("图纸", sheet_rows), ("设置", set_rows)]


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import datetime
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

import System
from System.Collections.Generic import List
from Autodesk.Revit.DB.ExtensibleStorage import Schema, SchemaBuilder, Entity, AccessLevel, DataStorage

TITLE = "报审记录台账"
SCHEMA_GUID = System.Guid("6b1f6c3e-2d5a-4c71-9f3e-7a1d2b5c9e41")


def _schema():
    s = Schema.Lookup(SCHEMA_GUID)
    if s is not None:
        return s
    b = SchemaBuilder(SCHEMA_GUID)
    b.SetReadAccessLevel(AccessLevel.Public)
    b.SetWriteAccessLevel(AccessLevel.Public)
    b.SetSchemaName("THL_SubmitLog")
    b.SetDocumentation("Tianheluo submission log (JSON)")
    b.AddSimpleField("Json", System.String)
    return b.Finish()


def _storage(doc):
    s = Schema.Lookup(SCHEMA_GUID)
    if s is None:
        return None, None
    for ds in DB.FilteredElementCollector(doc).OfClass(DataStorage):
        try:
            ent = ds.GetEntity(s)
            if ent is not None and ent.IsValid():
                return ds, ent
        except Exception:
            pass
    return None, None


def load(doc):
    ds, ent = _storage(doc)
    if ent is None:
        return {"batches": []}
    try:
        d = json.loads(ent.Get[System.String]("Json") or "{}")
        d.setdefault("batches", [])
        return d
    except Exception:
        return {"batches": []}


def save(doc, data):
    """要在事务里调用。"""
    s = _schema()
    ds, _ = _storage(doc)
    if ds is None:
        ds = DataStorage.Create(doc)
        try:
            ds.Name = "THL报审记录"
        except Exception:
            pass
    ent = Entity(s)
    ent.Set[System.String]("Json", json.dumps(data, ensure_ascii=False))
    ds.SetEntity(ent)


def _p(e, name):
    b = getattr(DB.BuiltInParameter, name, None)
    p = e.get_Parameter(b) if b is not None else None
    if p is None or not p.HasValue:
        return ""
    try:
        return p.AsString() or p.AsValueString() or ""
    except Exception:
        return ""


def all_sheets(doc):
    out = [s for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet) if not s.IsPlaceholder]
    out.sort(key=lambda s: s.SheetNumber)
    return out


def current_revs(doc):
    return dict((s.SheetNumber, _p(s, "SHEET_CURRENT_REVISION")) for s in all_sheets(doc))


def pick_sheets(doc, uidoc):
    sheets = all_sheets(doc)
    if not sheets:
        forms.alert("模型里没有图纸。", title=TITLE)
        return None
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [s for s in sel if isinstance(s, DB.ViewSheet)]
    if sel:
        pick = forms.CommandSwitchWindow.show(["用项目浏览器里选中的 %d 张图纸" % len(sel), "重新勾选图纸", "取消"])
        if not pick or pick == "取消":
            return None
        if pick.startswith("用"):
            return sorted(sel, key=lambda s: s.SheetNumber)
    labels = ["%s  %s" % (s.SheetNumber, s.Name) for s in sheets]
    got = forms.SelectFromList.show(labels, title="勾选这次报审的图纸", multiselect=True)
    if not got:
        return None
    return [sheets[labels.index(g)] for g in got]


def new_batch(doc, uidoc, data):
    sheets = pick_sheets(doc, uidoc)
    if not sheets:
        return
    bs = data["batches"]
    today = datetime.date.today().strftime("%Y-%m-%d")
    cur = {"name": "第%d次报审" % (len(bs) + 1), "date": today, "to": "", "by": System.Environment.UserName, "note": "",
           "make_rev": True}
    got = su_fields_dialog(TITLE, "这次报审 %d 张图纸。" % len(sheets), [
        {"key": "name", "label": "批次名称", "kind": "text", "hint": "如「施工图第1次报审」「消防专项报审」。"},
        {"key": "date", "label": "送审日期", "kind": "text"},
        {"key": "to", "label": "送审单位", "kind": "text", "hint": "审图中心、甲方、监理……"},
        {"key": "by", "label": "报审人", "kind": "text"},
        {"key": "note", "label": "说明", "kind": "text"},
        {"key": "make_rev", "label": "同时建 Revit 修订", "kind": "bool",
         "hint": "新建一条修订（说明=批次名称、日期、发布到=送审单位）并挂到这些图纸上，图签修订表里会出现。"},
    ], cur, cur, height=440)
    if not got:
        return
    b = {"id": next_batch_id(bs), "name": got["name"], "date": got["date"], "to": got["to"], "by": got["by"],
         "note": got["note"], "status": "已送审", "rev_id": None, "sheets": [], "comments": []}
    with revit.Transaction("新建报审批次", doc=doc):
        if got.get("make_rev"):
            rv = DB.Revision.Create(doc)
            rv.Description = got["name"]
            rv.RevisionDate = got["date"]
            rv.IssuedTo = got["to"]
            rv.IssuedBy = got["by"]
            b["rev_id"] = thl_eid(rv.Id)
            for sh in sheets:
                ids = sh.GetAdditionalRevisionIds()
                ids.Add(rv.Id)
                sh.SetAdditionalRevisionIds(ids)
            doc.Regenerate()
        for sh in sheets:
            b["sheets"].append({"no": sh.SheetNumber, "name": sh.Name, "rev": _p(sh, "SHEET_CURRENT_REVISION")})
        bs.append(b)
        save(doc, data)
    forms.alert("已记下「%s」：%d 张图纸，送 %s。%s" % (b["name"], len(b["sheets"]), b["to"] or "（未填单位）",
                                               "\n已建修订并挂到图纸上。" if b["rev_id"] else ""), title=TITLE)


def pick_batch(data, title):
    bs = data["batches"]
    if not bs:
        forms.alert("还没有报审记录，先「新建报审批次」。", title=TITLE)
        return None
    labels = ["%s  %s  %s  %d张  %s" % (b["id"], b.get("date", ""), b.get("name", ""), len(b.get("sheets", [])), b.get("status", ""))
              for b in reversed(bs)]
    got = forms.SelectFromList.show(labels, title=title, multiselect=False)
    if not got:
        return None
    return list(reversed(bs))[labels.index(got)]


def set_status(doc, data):
    b = pick_batch(data, "改哪一批的状态？")
    if b is None:
        return
    st = forms.CommandSwitchWindow.show(STATUSES + ["取消"], message="「%s」现在是：%s" % (b["name"], b.get("status", "")))
    if not st or st == "取消":
        return
    with revit.Transaction("报审状态", doc=doc):
        b["status"] = st
        b["status_date"] = datetime.date.today().strftime("%Y-%m-%d")
        save(doc, data)
    forms.alert("「%s」→ %s" % (b["name"], st), title=TITLE)


def import_comments(doc, data):
    b = pick_batch(data, "审查意见导入到哪一批？")
    if b is None:
        return
    path = forms.pick_file(file_ext="xlsx", title="选审查意见 Excel（表头要有「审查意见」，可选 图号 / 回复 / 状态）")
    if not path:
        return
    cs = None
    for name, rows in xlsx_read(path):
        cs = parse_comments(rows)
        if cs is not None:
            break
    if not cs:
        forms.alert("没认出意见表：要有一行表头写着「审查意见」（或「意见」），下面每行一条。", title=TITLE)
        return
    with revit.Transaction("导入审查意见", doc=doc):
        b["comments"] = cs
        if any(is_open(c) for c in cs) and b.get("status") in ("已送审", "审查中"):
            b["status"] = "有意见待回复"
        elif cs and not any(is_open(c) for c in cs) and b.get("status") == "有意见待回复":
            b["status"] = "已回复"
        save(doc, data)
    forms.alert("「%s」导入 %d 条意见，其中 %d 条未关闭。状态：%s" % (b["name"], len(cs), sum(1 for c in cs if is_open(c)), b["status"]),
                title=TITLE)


def export_batch(doc, data):
    b = pick_batch(data, "导出哪一批的报审资料？")
    if b is None:
        return
    path = forms.save_file(file_ext="xlsx", default_name="%s_%s.xlsx" % (b["id"], b["name"]), title=TITLE)
    if not path:
        return
    xlsx_write(path, [("图纸目录", catalog_rows(b), {"widths": [6, 16, 40, 8, 12], "header_rows": 1}),
                      ("审查意见回复", comment_rows(b), {"widths": [6, 14, 60, 60, 10], "header_rows": 1})])
    msg = "已导出：\n%s\n\n「审查意见回复」表填好后，用「导入审查意见」导回。" % path
    ch = rev_changed(b, current_revs(doc))
    if ch:
        msg += "\n\n注意：有 %d 张图报审后又升版了：%s" % (len(ch), "，".join("%s(%s→%s)" % c for c in ch[:8]))
    if forms.alert(msg + "\n\n再导出一份 AutoCAD「批量报审」台账吗？（图集管理插件用它把 DWG 打成报审 PDF）",
                   title=TITLE, yes=True, no=True, ok=False):
        ap = path[:-5] + "_AutoCAD批量报审台账.xlsx"
        xlsx_write(ap, [(n, r, {"header_rows": 1}) for n, r in acad_ledger(b)])
        forms.alert("已导出：\n%s\n\n在 Excel 里补上「系统DWG」「报审图框」路径后，AutoCAD 里 图纸列表 → 批量报审 选它。" % ap, title=TITLE)


def overview(doc, data):
    sheets = [(s.SheetNumber, s.Name, _p(s, "SHEET_CURRENT_REVISION")) for s in all_sheets(doc)]
    rows = sheet_overview(data["batches"], sheets)
    never = [r for r in rows if r[3] == 0]
    open_n = sum(r[7] for r in rows)
    path = forms.save_file(file_ext="xlsx", default_name="报审台账总览_%s.xlsx" % doc.Title, title=TITLE)
    if not path:
        return
    brows = [["批次", "名称", "送审日期", "送审单位", "报审人", "图纸数", "意见数", "未关闭意见", "状态", "说明"]]
    for b in data["batches"]:
        cs = b.get("comments", [])
        brows.append([b["id"], b.get("name", ""), b.get("date", ""), b.get("to", ""), b.get("by", ""), len(b.get("sheets", [])),
                      len(cs), sum(1 for c in cs if is_open(c)), b.get("status", ""), b.get("note", "")])
    crows = [["批次", "序号", "图号", "审查意见", "回复", "状态"]]
    for b in data["batches"]:
        for c in b.get("comments", []):
            crows.append([b["id"], c.get("no", ""), c.get("sheet", ""), c.get("text", ""), c.get("reply", ""), c.get("state", "")])
    xlsx_write(path, [
        ("报审批次", brows, {"widths": [8, 24, 12, 16, 10, 8, 8, 10, 12, 30], "header_rows": 1}),
        ("图纸报审情况", [["图号", "图名", "当前版次", "报审次数", "最近批次", "最近日期", "最近状态", "未关闭意见"]] + rows,
         {"widths": [16, 40, 8, 8, 24, 12, 12, 10], "header_rows": 1}),
        ("全部意见", crows, {"widths": [8, 6, 14, 60, 60, 10], "header_rows": 1}),
    ])
    forms.alert("%d 个批次；%d 张图纸里 %d 张从没报审过；还有 %d 条意见没关闭。\n\n已导出：\n%s"
                % (len(data["batches"]), len(rows), len(never), open_n, path), title=TITLE)


def delete_batch(doc, data):
    b = pick_batch(data, "删除哪一批的记录？（Revit 修订不会删）")
    if b is None:
        return
    if not forms.alert("确定删除「%s」的记录吗？可以 Ctrl+Z 撤销。" % b["name"], title=TITLE, yes=True, no=True, ok=False):
        return
    with revit.Transaction("删除报审记录", doc=doc):
        data["batches"] = [x for x in data["batches"] if x is not b]
        save(doc, data)


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里使用。", title=TITLE)
        return
    data = load(doc)
    bs = data["batches"]
    n_open = sum(1 for b in bs for c in b.get("comments", []) if is_open(c))
    msg = "已记 %d 个报审批次，%d 条意见没关闭。" % (len(bs), n_open) if bs else "还没有报审记录。"
    acts = [("新建报审批次（选图纸，可同时建修订）", new_batch), ("改批次状态（审查中 / 通过 / 退回…）", set_status),
            ("导入审查意见（Excel）", import_comments), ("导出图纸目录和意见回复表（Excel，可附 AutoCAD 台账）", export_batch),
            ("台账总览（Excel）", overview), ("删除一个批次的记录", delete_batch)]
    pick = forms.CommandSwitchWindow.show([a for a, _ in acts] + ["取消"], message=msg)
    if not pick or pick == "取消":
        return
    fn = dict(acts)[pick]
    if fn is new_batch:
        fn(doc, uidoc, data)
    else:
        fn(doc, data)


if __name__ == "__main__":
    main()
