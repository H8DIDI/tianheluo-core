# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型问题\n看板"
__author__ = "tianheluo"
__doc__ = ("在模型里记问题：选中构件写一条，带当前视角、负责人、期限和状态，跟着模型文件一起保存。\n"
           "谁打开模型都能看到，双击回到当时的视角和构件；可以追加处理意见。\n"
           "支持 BCF 导入导出，和 Navisworks、Solibri、BIMcollab 等软件互传问题；也能导出 Excel。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def tag(xml, name):
    """取第一个 <name>…</name> 的文字（BCF 的小 XML 够用）。"""
    m = _re.search(r"<%s(?:\s[^>]*)?>(.*?)</%s>" % (name, name), xml, _re.S)
    return unesc(m.group(1).strip()) if m else ""


def unesc(s):
    s = _re.sub(r"<!\[CDATA\[(.*?)\]\]>", r"\1", s, flags=_re.S)
    return s.replace("&lt;", "<").replace("&gt;", ">").replace("&quot;", '"').replace("&apos;", "'").replace("&amp;", "&")


STATES = ["待处理", "处理中", "待复核", "已关闭"]
S2B = {"待处理": "Open", "处理中": "In Progress", "待复核": "Resolved", "已关闭": "Closed"}


def state_of(s):
    s = (s or "").lower().replace(" ", "")
    return "已关闭" if s in ("closed", "done") else "待复核" if s == "resolved" else "处理中" if s in ("inprogress", "active", "assigned") else "待处理"


def parse_markup(x):
    """BCF 2.x / 3.0 的 markup.bcf → 问题字典。"""
    m = _re.search(r"<Topic\b([^>]*)>", x)
    at = dict(_re.findall(r'(\w+)="([^"]*)"', m.group(1))) if m else {}
    body = x.split("</Topic>")[0]
    cm = []
    for c in _re.findall(r"<Comment\s[^>]*Guid=.*?</Comment>\s*(?=<Comment\s|</Comments>|</Markup>|<Viewpoints|<BimSnippet|$)", x, _re.S):
        inner = c.split(">", 1)[1]
        t = tag(inner, "Comment")
        if t:
            cm.append([tag(inner, "Author"), tag(inner, "Date")[:16].replace("T", " "), t])
    return {"guid": at.get("Guid", ""), "title": tag(body, "Title"), "desc": tag(body, "Description"), "state": state_of(at.get("TopicStatus")), "who": tag(body, "AssignedTo"),
            "due": tag(body, "DueDate")[:10], "by": tag(body, "CreationAuthor"), "at": tag(body, "CreationDate")[:16].replace("T", " "), "notes": cm}


def parse_view(x):
    """viewpoint.bcfv → (IfcGuid 列表, (视点, 方向, 上) 单位米 或 None)"""
    sel = _re.search(r"<Selection>(.*?)</Selection>", x, _re.S)
    gs = _re.findall(r'IfcGuid="([^"]+)"', sel.group(1) if sel else x)
    cam = []
    for n in ("CameraViewPoint", "CameraDirection", "CameraUpVector"):
        m = _re.search(r"<%s>(.*?)</%s>" % (n, n), x, _re.S)
        if not m:
            return gs, None
        cam.append([float(tag(m.group(1), a)) for a in "XYZ"])
    return gs, cam


def overdue(due, today, state):
    return bool(due) and state != "已关闭" and due < today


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
# @include _shared/rv_store.py
# @include _shared/rv_files.py
# @include _shared/code_rules.py
# @include _shared/xlsx_lite.py
import datetime
import json
import zipfile
from Autodesk.Revit.DB.ExtensibleStorage import DataStorage

TITLE = "模型问题看板"
GUID = "7d1f0c52-5a3e-4c1b-9b7e-2f64a1d90e35"
M = 0.3048


def now():
    return datetime.datetime.now().strftime("%Y-%m-%d %H:%M")


def load(doc):
    """[(DataStorage, 问题字典)]"""
    out = []
    for d in DB.FilteredElementCollector(doc).OfClass(DataStorage):
        s = rs_get(d, GUID)
        if s:
            out.append((d, json.loads(s)))
    return sorted(out, key=lambda t: (STATES.index(t[1]["state"]), t[1]["at"]))


def put(d, q):
    rs_put(d, GUID, "THL_Issue", json.dumps(q, ensure_ascii=False))


def view_cam(v):
    """当前视角：三维记相机，其他记视图。"""
    if isinstance(v, DB.View3D):
        o = v.GetOrientation()
        t = lambda p: [p.X * M, p.Y * M, p.Z * M]
        u = lambda p: [p.X, p.Y, p.Z]
        eye = o.EyePosition
        return [t(eye), u(o.ForwardDirection), u(o.UpDirection)]
    return None


def edit(doc, q, new):
    ps = rk_form(TITLE, "", [("title", "标题", "text", q.get("title", "")), ("desc", "说明", "memo", q.get("desc", "")), ("state", "状态", "combo", q.get("state", STATES[0]), STATES),
                             ("who", "负责人", "text", q.get("who", "")), ("due", "期限（年-月-日，可空）", "text", q.get("due", ""))] + ([] if new else [("note", "追加意见", "memo", "")]), ok="保存")
    if not ps or not ps["title"].strip():
        return False
    if ps["due"].strip():
        try:
            ps["due"] = datetime.datetime.strptime(ps["due"].strip(), "%Y-%m-%d").strftime("%Y-%m-%d")
        except ValueError:
            forms.alert("期限要写成 2026-01-31 这样。", title=TITLE)
            return False
    note = ps.pop("note", "").strip()
    q.update(ps)
    if note:
        q.setdefault("notes", []).append([doc.Application.Username, now(), note])
    return True


def do_new():
    doc, uidoc = revit.doc, revit.uidoc
    es = rk_sel(uidoc)
    v = doc.ActiveView
    q = {"guid": System.Guid.NewGuid().ToString(), "by": doc.Application.Username, "at": now(), "ids": [e.UniqueId for e in es], "view": v.UniqueId, "cam": view_cam(v), "notes": [], "title": "、".join(sorted(set(rk_type_name(e) for e in es)))[:40]}
    if edit(doc, q, True):
        with RkTx(doc, "记一条问题"):
            put(DataStorage.Create(doc), q)
        forms.alert("记好了%s。保存或同步模型后，其他人就能看到。" % ("，关联了 %d 个构件" % len(es) if es else "（没有选中构件，只记了视角）"), title=TITLE)


def go_to(doc, uidoc, q):
    es = [e for e in (doc.GetElement(u) for u in q.get("ids", [])) if e is not None]
    v = doc.GetElement(q.get("view") or "") if q.get("view") else None
    if v is not None and not isinstance(v, DB.View3D):
        uidoc.ActiveView = v
        if es:
            rk_show(uidoc, es)
        return
    if es and rk_box3d(uidoc, es, 1500, "天河落 问题定位") is not None:
        cam = q.get("cam")
        if cam:
            face(doc, doc.ActiveView, cam)
        return
    if q.get("cam"):
        eye, d, u = q["cam"]
        c = DB.XYZ(*[(eye[i] + d[i] * 5) / M for i in range(3)])
        r = DB.XYZ(1, 1, 1).Multiply(10)
        nv = rk_box3d_at(uidoc, c - r, c + r, 0, "天河落 问题定位")
        face(doc, nv, q["cam"])
        return
    forms.alert("这条问题没有关联构件和视角，或构件已经删除。", title=TITLE)


def face(doc, v, cam):
    eye, d, u = [DB.XYZ(*x) for x in cam]
    try:
        with RkTx(doc, "转到问题视角"):
            v.SetOrientation(DB.ViewOrientation3D(eye.Divide(M), u.Normalize(), d.Normalize()))
        revit.uidoc.RefreshActiveView()
    except Exception:      # 视角数据不正交时保持默认方向，不影响定位
        pass


def do_board():
    doc, uidoc = revit.doc, revit.uidoc
    while True:
        qs = load(doc)
        if not qs:
            forms.alert("模型里还没有问题记录。", title=TITLE)
            return
        td = datetime.date.today().strftime("%Y-%m-%d")
        rows = [([q["state"], q["title"], q.get("who", ""), (q.get("due") or "") + ("（逾期）" if overdue(q.get("due"), td, q["state"]) else ""), "%d" % len(q.get("ids", [])), q.get("by", ""), q["at"], (q.get("notes") or [["", "", q.get("desc", "")]])[-1][2].replace("\n", " ")[:80]], (d, q)) for d, q in qs]
        act, pick = rk_table(TITLE, "共 %d 条，没关闭的 %d 条。双击回到当时的位置。" % (len(qs), sum(1 for _, q in qs if q["state"] != "已关闭")), [("状态", 70), ("标题", 240), ("负责人", 80), ("期限", 120), ("构件", 45), ("提出人", 80), ("时间", 115), ("最新意见", 240)], rows, ["定位", "编辑、回复", "关闭", "删除"], size=(1060, 580))
        if act is None:
            return
        if not pick:
            continue
        if act == "定位":
            go_to(doc, uidoc, pick[0][1])
            return
        if act == "编辑、回复":
            d, q = pick[0]
            old = "\n".join("%s %s：%s" % (a, b, c) for a, b, c in q.get("notes", []))
            if old:
                forms.alert("之前的意见：\n" + old[-1500:], title=q["title"])
            if edit(doc, q, False):
                with RkTx(doc, "更新问题"):
                    put(d, q)
        elif act == "关闭":
            with RkTx(doc, "关闭问题"):
                for d, q in pick:
                    q["state"] = "已关闭"
                    put(d, q)
        elif rk_yes("删除 %d 条问题记录？" % len(pick), TITLE):
            with RkTx(doc, "删除问题"):
                doc.Delete(rk_ids([d for d, _ in pick]))


def guid_of(e):
    p = e.get_Parameter(DB.BuiltInParameter.IFC_GUID)
    if p is not None and p.AsString():
        return p.AsString()
    try:
        return cr_ifc_guid(DB.ExportUtils.GetExportId(e.Document, e.Id).ToString("N"))
    except Exception:
        return ""


def do_import():
    doc = revit.doc
    p = rv_files("选 BCF 问题包", "BCF 问题包|*.bcfzip;*.bcf")
    if not p:
        return
    got = []
    z = zipfile.ZipFile(p)
    try:
        ns = z.namelist()
        for n in ns:
            if not n.endswith("markup.bcf"):
                continue
            q = parse_markup(z.read(n).decode("utf-8-sig"))
            q["gs"], q["cam"] = [], None
            for v in ns:
                if v.startswith(n[:-len("markup.bcf")]) and v.endswith(".bcfv"):
                    q["gs"], q["cam"] = parse_view(z.read(v).decode("utf-8-sig"))
                    break
            got.append(q)
    finally:
        z.close()
    if not got:
        forms.alert("这个文件里没有找到问题。", title=TITLE)
        return
    want = set(g for q in got for g in q["gs"])
    by = {}
    if want:
        for e in rk_elems(doc):
            g = guid_of(e)
            if g in want:
                by[g] = e.UniqueId
    old = dict((q["guid"], (d, q)) for d, q in load(doc))
    new = upd = miss = 0
    with RkTx(doc, "导入 BCF 问题"):
        for q in got:
            gs = q.pop("gs")
            q["ids"] = [by[g] for g in gs if g in by]
            miss += len(gs) - len(q["ids"])
            if q["cam"]:
                q["cam"] = [list(c) for c in q["cam"]]
            if q["guid"] in old:
                d, o = old[q["guid"]]
                have = set(tuple(n) for n in o.get("notes", []))
                o["notes"] = o.get("notes", []) + [n for n in q["notes"] if tuple(n) not in have]
                for k in ("title", "desc", "state", "who", "due"):
                    o[k] = q[k] or o.get(k, "")
                put(d, o)
                upd += 1
            else:
                q["guid"] = q["guid"] or System.Guid.NewGuid().ToString()
                q["title"] = q["title"] or "（没有标题）"
                put(DataStorage.Create(doc), q)
                new += 1
    forms.alert("新增 %d 条，更新 %d 条。%s" % (new, upd, "\n有 %d 个构件在当前模型里找不到（可能在别的模型里），仍可按视角定位。" % miss if miss else ""), title=TITLE)


def do_bcf():
    doc = revit.doc
    qs = [q for _, q in load(doc)]
    if not qs:
        forms.alert("模型里还没有问题记录。", title=TITLE)
        return
    path = forms.save_file(file_ext="bcfzip", default_name="问题_%s.bcfzip" % datetime.date.today().strftime("%Y%m%d"), title="保存到")
    if not path:
        return
    tps = []
    for q in qs:
        es = [e for e in (doc.GetElement(u) for u in q.get("ids", [])) if e is not None]
        cam = q.get("cam")
        if not cam and es:
            bb = es[0].get_BoundingBox(None)
            if bb is not None:
                cam = cr_bcf_camera([bb.Min.X * M, bb.Min.Y * M, bb.Min.Z * M], [bb.Max.X * M, bb.Max.Y * M, bb.Max.Z * M])
        notes = "\n".join("%s %s：%s" % tuple(n) for n in q.get("notes", []))
        tps.append({"guid": q["guid"], "title": q["title"], "desc": "%s\n状态：%s  负责人：%s  期限：%s%s" % (q.get("desc", ""), q["state"], q.get("who", ""), q.get("due", ""), "\n意见：\n" + notes if notes else ""),
                    "labels": [q["state"]], "components": [(g, "%s" % thl_eid(e.Id)) for e in es for g in [guid_of(e)] if g], "camera": cam})
    cr_bcf_write(path, tps, author=doc.Application.Username, date_iso=datetime.datetime.utcnow().strftime("%Y-%m-%dT%H:%M:%SZ"), project=doc.Title)
    forms.alert("已导出 %d 条：\n%s" % (len(tps), path), title=TITLE)


def do_excel():
    doc = revit.doc
    qs = [q for _, q in load(doc)]
    path = forms.save_file(file_ext="xlsx", default_name="问题清单_%s.xlsx" % datetime.date.today().strftime("%Y%m%d"), title="保存到") if qs else None
    if not path:
        return
    xlsx_write(path, [("问题", [["状态", "标题", "说明", "负责人", "期限", "提出人", "时间", "构件 ID", "意见"]] + [[q["state"], q["title"], q.get("desc", ""), q.get("who", ""), q.get("due", ""), q.get("by", ""), q["at"], "、".join("%s" % thl_eid(e.Id) for e in (doc.GetElement(u) for u in q.get("ids", [])) if e is not None),
                                                                                                   "\n".join("%s %s：%s" % tuple(n) for n in q.get("notes", []))] for q in qs], {"widths": [10, 36, 50, 12, 12, 12, 18, 24, 60]})])
    forms.alert("已导出：\n%s" % path, title=TITLE)


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("记一条问题（先选中构件）", do_new), ("查看、处理问题", do_board), ("导入 BCF", do_import), ("导出 BCF", do_bcf), ("导出 Excel", do_excel)])


if __name__ == "__main__":
    main()
