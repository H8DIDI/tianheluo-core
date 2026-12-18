# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "Navisworks\n碰撞回传"
__author__ = "tianheluo"
__doc__ = ("把 Navisworks 碰撞检测（Clash Detective）导出的 XML 报告读回 Revit：\n"
           "按测试和状态筛选，每个碰撞一张带剖面框的三维视图（一方标红、一方标黄），一键跳过去选中两个构件改；\n"
           "也能把碰撞构件全部选中，或导出带 Revit 族类型、楼层、系统的 Excel 碰撞清单。\n"
           "会新建三维视图（可撤销，也能一键清掉本插件建的视图），不改构件本身。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re
import xml.etree.ElementTree as ET

PREFIX = "THL碰撞"
ID_NAME = re.compile(r"^\s*(element\s*id|元素\s*id|图元\s*id|id)\s*$", re.I)
STATUS = {"new": "新建", "active": "活动", "reviewed": "已审阅", "approved": "已核准", "resolved": "已解决"}
OPEN_STATUS = ("新建", "活动", "已审阅")


def _tag(el):
    t = el.tag
    return t.split("}", 1)[1] if "}" in t else t


def _kids(el, name):
    return [c for c in el if _tag(c) == name]


def _kid(el, name):
    for c in el:
        if _tag(c) == name:
            return c
    return None


def _text(el, name):
    c = _kid(el, name) if el is not None else None
    return (c.text or "").strip() if c is not None and c.text else ""


def norm_status(s):
    s = (s or "").strip()
    return STATUS.get(s.lower(), s or "新建")


def _obj(co):
    o = {"id": None, "file": "", "layer": _text(co, "layer"), "name": ""}
    for oa in _kids(co, "objectattribute"):
        if ID_NAME.match(_text(oa, "name")):
            v = re.sub(r"[^\d-]", "", _text(oa, "value"))
            if v and v != "-":
                o["id"] = int(v)
    pl = _kid(co, "pathlink")
    if pl is not None:
        for n in _kids(pl, "node"):
            t = (n.text or "").strip()
            if re.search(r"\.(rvt|nwc|nwd|nwf|ifc|dwg)$", t, re.I):
                o["file"] = t
    st = _kid(co, "smarttags")
    if st is not None:
        for sm in _kids(st, "smarttag"):
            nm = _text(sm, "name")
            if nm in ("Item Name", "项目 名称", "项目名称", "Item 名称"):
                o["name"] = _text(sm, "value")
    return o


def _iter_results(el):
    for c in el:
        if _tag(c) == "clashresult":
            yield c
        elif _tag(c) in ("clashresults", "clashgroup"):
            for r in _iter_results(c):
                yield r


def parse_report(data):
    """Navisworks Clash Detective 的 XML 报告 → [{"test", "name", "status", "distance", "grid", "point", "objs": [..]}]。"""
    root = ET.fromstring(data)
    out = []
    for test in root.iter():
        if _tag(test) != "clashtest":
            continue
        tname = test.get("name") or ""
        res = _kid(test, "clashresults")
        if res is None:
            continue
        for r in _iter_results(res):
            p = None
            cp = _kid(r, "clashpoint")
            pos = _kid(cp, "pos3f") if cp is not None else None
            if pos is not None:
                try:
                    p = (float(pos.get("x")), float(pos.get("y")), float(pos.get("z")))
                except Exception:
                    p = None
            try:
                dist = float(r.get("distance") or 0.0)
            except Exception:
                dist = 0.0
            objs = []
            cos = _kid(r, "clashobjects")
            if cos is not None:
                objs = [_obj(co) for co in _kids(cos, "clashobject")]
            out.append({"test": tname, "name": r.get("name") or "", "guid": r.get("guid") or "",
                        "status": norm_status(r.get("status") or _text(r, "resultstatus")),
                        "distance": dist, "grid": _text(r, "gridlocation"), "point": p, "objs": objs,
                        "desc": _text(r, "description")})
    return out


def stem(path):
    n = re.split(r"[\\/]", path or "")[-1]
    return re.sub(r"\.(rvt|nwc|nwd|nwf|ifc|dwg)$", "", n, flags=re.I).lower()


def same_model(file_name, doc_title):
    """报告里的文件名是不是当前模型（nwc 常带「_视图名」「_detached」等后缀，所以按前缀比）。"""
    if not file_name:
        return True
    a, b = stem(file_name), stem(doc_title)
    return a == b or a.startswith(b + "_") or a.startswith(b + "-") or b.startswith(a + "_")


def summary(clashes):
    """→ {测试: {状态: 数}}"""
    out = {}
    for c in clashes:
        d = out.setdefault(c["test"], {})
        d[c["status"]] = d.get(c["status"], 0) + 1
    return out


def view_name(c):
    s = "%s %s · %s" % (PREFIX, c["test"], c["name"])
    if c.get("grid"):
        s += " · " + c["grid"]
    for ch in "{}[]|;<>?`~:\\":
        s = s.replace(ch, " ")
    return s.strip()[:120]


def union_box(boxes, margin):
    bs = [b for b in boxes if b]
    if not bs:
        return None
    return (min(b[0] for b in bs) - margin, min(b[1] for b in bs) - margin, min(b[2] for b in bs) - margin,
            max(b[3] for b in bs) + margin, max(b[4] for b in bs) + margin, max(b[5] for b in bs) + margin)


# ============================================================
# Revit
# ============================================================
import io
import os
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/xlsx_lite.py

import System
from System.Collections.Generic import List

TITLE = "Navisworks 碰撞回传"
MAX_VIEWS = 60


def _bb(e):
    bb = e.get_BoundingBox(None) if e is not None else None
    if bb is None:
        return None
    return (bb.Min.X, bb.Min.Y, bb.Min.Z, bb.Max.X, bb.Max.Y, bb.Max.Z)


def resolve(doc, clashes):
    """给每个构件标上在本模型里是否找到。"""
    found = 0
    for c in clashes:
        for o in c["objs"]:
            e = None
            if o["id"] is not None and same_model(o["file"], doc.Title):
                try:
                    e = doc.GetElement(thl_make_eid(o["id"]))
                except Exception:
                    e = None
            o["el"] = e
            if e is not None:
                found += 1
    return found


def _p(e, name):
    b = getattr(DB.BuiltInParameter, name, None)
    p = e.get_Parameter(b) if (b is not None and e is not None) else None
    if p is None or not p.HasValue:
        return ""
    try:
        return p.AsString() or p.AsValueString() or ""
    except Exception:
        return ""


def describe(doc, e):
    if e is None:
        return ["", "", "", ""]
    t = doc.GetElement(e.GetTypeId())
    fam = ""
    if t is not None:
        fam = getattr(t, "FamilyName", "") or ""
        tn = revit.query.get_name(t)
        fam = (fam + " : " + tn) if fam and tn else (fam or tn or "")
    lv = ""
    try:
        l = doc.GetElement(e.LevelId)
        lv = l.Name if l is not None else ""
    except Exception:
        pass
    if not lv:
        lv = _p(e, "FAMILY_LEVEL_PARAM") or _p(e, "RBS_START_LEVEL_PARAM")
    sysn = _p(e, "RBS_SYSTEM_NAME_PARAM")
    return [e.Category.Name if e.Category else "", fam, lv, sysn]


def _view_type(doc):
    for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType):
        if t.ViewFamily == DB.ViewFamily.ThreeDimensional:
            return t
    return None


def _solid(doc):
    for fp in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        try:
            if fp.GetFillPattern().IsSolidFill:
                return fp
        except Exception:
            pass
    return None


def _ogs(doc, rgb):
    ogs = DB.OverrideGraphicSettings()
    col = DB.Color(rgb[0], rgb[1], rgb[2])
    ogs.SetProjectionLineColor(col)
    fp = _solid(doc)
    if fp is not None:
        if hasattr(ogs, "SetSurfaceForegroundPatternId"):
            ogs.SetSurfaceForegroundPatternId(fp.Id)
            ogs.SetSurfaceForegroundPatternColor(col)
        else:
            ogs.SetProjectionFillPatternId(fp.Id)
            ogs.SetProjectionFillColor(col)
    return ogs


def old_views(doc):
    return [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate and v.Name.startswith(PREFIX)]


def build_views(doc, clashes):
    vt = _view_type(doc)
    if vt is None:
        raise Exception("工程里没有三维视图类型")
    red, yellow = _ogs(doc, (230, 40, 40)), _ogs(doc, (245, 190, 20))
    taken = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    made = []
    margin = 1500.0 / 304.8
    for c in clashes:
        els = [o["el"] for o in c["objs"] if o.get("el") is not None]
        box = union_box([_bb(e) for e in els], margin)
        if box is None:
            continue
        v = DB.View3D.CreateIsometric(doc, vt.Id)
        nm = base = view_name(c)
        k = 2
        while nm in taken:
            nm = "%s (%d)" % (base, k)
            k += 1
        taken.add(nm)
        try:
            v.Name = nm
        except Exception:
            pass
        bb = DB.BoundingBoxXYZ()
        bb.Min = DB.XYZ(box[0], box[1], box[2])
        bb.Max = DB.XYZ(box[3], box[4], box[5])
        v.SetSectionBox(bb)
        cen = DB.XYZ((box[0] + box[3]) / 2.0, (box[1] + box[4]) / 2.0, (box[2] + box[5]) / 2.0)
        fwd = DB.XYZ(-1, 1, -1).Normalize()
        up = fwd.CrossProduct(DB.XYZ.BasisZ).CrossProduct(fwd).Normalize()
        try:
            v.SetOrientation(DB.ViewOrientation3D(cen - fwd * 50.0, up, fwd))
        except Exception:
            pass
        for i, e in enumerate(els):
            try:
                v.SetElementOverrides(e.Id, red if i == 0 else yellow)
            except Exception:
                pass
        made.append((v, c))
    return made


def export_xlsx(doc, clashes, path):
    rows = [["测试", "碰撞", "状态", "距离", "轴网位置", "说明",
             "构件1 ID", "构件1 类别", "构件1 族类型", "构件1 楼层", "构件1 系统", "构件1 来源文件",
             "构件2 ID", "构件2 类别", "构件2 族类型", "构件2 楼层", "构件2 系统", "构件2 来源文件"]]
    for c in clashes:
        r = [c["test"], c["name"], c["status"], c["distance"], c["grid"], c["desc"]]
        for o in (c["objs"] + [{"id": None, "file": "", "el": None}] * 2)[:2]:
            r += [o["id"] if o["id"] is not None else ""] + describe(doc, o.get("el")) + [o.get("file", "")]
        rows.append(r)
    xlsx_write(path, [("碰撞清单", rows, {"widths": [18, 12, 8, 8, 18, 10] + [10, 12, 30, 10, 16, 20] * 2, "header_rows": 1})])


def select(uidoc, els):
    ids = List[DB.ElementId]()
    seen = set()
    for e in els:
        k = thl_eid(e.Id)
        if k not in seen:
            seen.add(k)
            ids.Add(e.Id)
    uidoc.Selection.SetElementIds(ids)
    return ids.Count


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    old = old_views(doc)
    first = ["读碰撞报告（XML）"]
    if old:
        first.append("清掉之前的 %d 个碰撞视图" % len(old))
    first.append("取消")
    pick = forms.CommandSwitchWindow.show(first, message="Navisworks：Clash Detective → 报告 → 格式选「XML」→ 写报告。")
    if not pick or pick == "取消":
        return
    if pick.startswith("清掉"):
        act = doc.ActiveView
        n = 0
        with revit.Transaction("清除碰撞视图", doc=doc):
            for v in old:
                if act is not None and v.Id == act.Id:
                    continue
                doc.Delete(v.Id)
                n += 1
        forms.alert("已删除 %d 个碰撞视图（当前打开的那个没删）。" % n, title=TITLE)
        return
    path = forms.pick_file(file_ext="xml", title="选 Navisworks 碰撞报告（XML）")
    if not path:
        return
    with io.open(path, "rb") as f:
        data = f.read()
    try:
        clashes = parse_report(data)
    except Exception as ex:
        forms.alert("读不了这个 XML：%s\n请确认是 Clash Detective「报告」页导出的 XML 格式。" % ex, title=TITLE)
        return
    if not clashes:
        forms.alert("报告里没有碰撞结果。", title=TITLE)
        return
    found = resolve(doc, clashes)
    tests = sorted(set(c["test"] for c in clashes))
    sm = summary(clashes)
    lines = ["%s：%s" % (t, "，".join("%s %d" % kv for kv in sorted(sm[t].items()))) for t in tests]
    if found == 0:
        forms.alert("报告里共 %d 个碰撞，但构件 ID 在当前模型里都找不到。\n\n"
                    "请在导出 NWC 的那个 Revit 模型里运行；报告要勾选「Element ID」（Navisworks 报告内容里的「项目」属性）。\n\n%s"
                    % (len(clashes), "\n".join(lines)), title=TITLE)
        return
    if len(tests) > 1:
        got = forms.SelectFromList.show(tests, title="要处理哪些碰撞测试？", multiselect=True)
        if not got:
            return
        clashes = [c for c in clashes if c["test"] in got]
    scope = forms.CommandSwitchWindow.show(["只看没解决的（新建 / 活动 / 已审阅）", "全部状态", "取消"],
                                           message="共 %d 个碰撞，%d 个构件在本模型里找到。\n%s" % (len(clashes), found, "\n".join(lines)))
    if not scope or scope == "取消":
        return
    if scope.startswith("只看"):
        clashes = [c for c in clashes if c["status"] in OPEN_STATUS]
    clashes = [c for c in clashes if any(o.get("el") is not None for o in c["objs"])]
    if not clashes:
        forms.alert("筛选后没有能在本模型里定位的碰撞。", title=TITLE)
        return
    while True:
        act = forms.CommandSwitchWindow.show(
            ["每个碰撞建一张三维视图（最多 %d 张）" % MAX_VIEWS, "选中全部碰撞构件", "导出 Excel 碰撞清单", "结束"],
            message="%d 个碰撞。" % len(clashes))
        if not act or act == "结束":
            return
        if act.startswith("选中"):
            n = select(uidoc, [o["el"] for c in clashes for o in c["objs"] if o.get("el") is not None])
            forms.alert("已选中 %d 个构件。" % n, title=TITLE)
            return
        if act.startswith("导出"):
            out = forms.save_file(file_ext="xlsx", default_name="碰撞清单_%s.xlsx" % doc.Title, title=TITLE)
            if out:
                export_xlsx(doc, clashes, out)
                forms.alert("已导出 %d 个碰撞：\n%s" % (len(clashes), out), title=TITLE)
            continue
        todo = clashes[:MAX_VIEWS]
        with revit.Transaction("建碰撞视图", doc=doc):
            made = build_views(doc, todo)
        msg = "已建 %d 张碰撞视图（名字以「%s」开头），一方标红、一方标黄。" % (len(made), PREFIX)
        if len(clashes) > MAX_VIEWS:
            msg += "\n碰撞太多，只建了前 %d 个；可在 Navisworks 里先分组或筛选再导出报告。" % MAX_VIEWS
        forms.alert(msg, title=TITLE)
        names = [v.Name for v, _ in made]
        got = forms.SelectFromList.show(names, title="去哪个碰撞？（打开视图并选中两个构件）", multiselect=False)
        if got:
            v, c = made[names.index(got)]
            uidoc.ActiveView = v
            select(uidoc, [o["el"] for o in c["objs"] if o.get("el") is not None])
        return


if __name__ == "__main__":
    main()
