# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件信息\n导出"
__author__ = "tianheluo"
__doc__ = ("选中构件，导出它们的完整信息：类别、族类型、标高、位置、主体、所在房间、工作集，以及全部实例参数和类型参数（含参数是否只读、存储类型）。\n"
           "输出 Markdown（适合发给同事或贴给 AI 助手分析）和 JSON 两个文件，保存在你选的位置。只读，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def to_markdown(items):
    """items: [{"id","category","type", "info":{k:v}, "inst":[(名,值,只读,类型)], "type_params":[...]}]"""
    out = []
    for it in items:
        out.append("## {} · {}（ID {}）".format(it["category"], it["type"], it["id"]))
        for k, v in it["info"].items():
            out.append("- {}：{}".format(k, v))
        for title, key in (("实例参数", "inst"), ("类型参数", "type_params")):
            rows = it.get(key) or []
            if not rows:
                continue
            out.append("\n### {}\n\n| 参数 | 值 | 只读 | 存储类型 |\n|---|---|---|---|".format(title))
            for n, v, ro, st in rows:
                out.append("| {} | {} | {} | {} |".format(_cell(n), _cell(v), "是" if ro else "", st))
        out.append("")
    return "\n".join(out)


def _cell(s):
    return ("" if s is None else str(s)).replace("|", "\\|").replace("\n", " ")


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import io
import json
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "构件信息导出"


def params(el):
    rows = []
    if el is None:
        return rows
    for p in el.Parameters:
        st = p.StorageType
        if st == DB.StorageType.String:
            v = p.AsString()
        elif st == DB.StorageType.ElementId:
            x = el.Document.GetElement(p.AsElementId())
            v = x.Name if x is not None else str(thl_eid(p.AsElementId()))
        else:
            v = p.AsValueString()
        rows.append((p.Definition.Name, v, p.IsReadOnly, str(st)))
    rows.sort(key=lambda r: r[0])
    return rows


def info(e):
    doc = e.Document
    d = {}
    lv = doc.GetElement(e.LevelId) if thl_eid(e.LevelId) > 0 else None
    d["标高"] = lv.Name if lv is not None else ""
    lc = e.Location
    if isinstance(lc, DB.LocationPoint):
        p = lc.Point
        d["位置(mm)"] = "{:.0f}, {:.0f}, {:.0f}".format(p.X * 304.8, p.Y * 304.8, p.Z * 304.8)
    elif isinstance(lc, DB.LocationCurve):
        c = lc.Curve
        a, b = c.GetEndPoint(0), c.GetEndPoint(1)
        d["起点(mm)"] = "{:.0f}, {:.0f}, {:.0f}".format(a.X * 304.8, a.Y * 304.8, a.Z * 304.8)
        d["终点(mm)"] = "{:.0f}, {:.0f}, {:.0f}".format(b.X * 304.8, b.Y * 304.8, b.Z * 304.8)
    host = getattr(e, "Host", None)
    if host is not None:
        d["主体"] = "{}（{}）".format(host.Name, thl_eid(host.Id))
    try:
        room = e.Room
        if room is not None:
            d["所在房间"] = "{} {}".format(room.Number, room.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString())
    except Exception:
        pass
    if doc.IsWorkshared:
        ws = doc.GetWorksetTable().GetWorkset(e.WorksetId)
        d["工作集"] = ws.Name if ws is not None else ""
    return d


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    elems = [e for e in elems if e is not None]
    if not elems:
        forms.alert("请先选中构件。", title=TITLE)
        return
    path = forms.save_file(file_ext="md", default_name="构件信息.md")
    if not path:
        return
    items = []
    for e in elems:
        t = doc.GetElement(e.GetTypeId())
        tn = "{} : {}".format(getattr(t, "FamilyName", "") or "", revit.query.get_name(t)) if t is not None else ""
        items.append({"id": thl_eid(e.Id), "category": e.Category.Name if e.Category is not None else "",
                      "type": tn, "info": info(e), "inst": params(e), "type_params": params(t)})
    with io.open(path, "w", encoding="utf-8") as f:
        f.write("# 构件信息 · {}\n\n".format(doc.Title) + to_markdown(items))
    jp = path[:-3] + ".json"
    with io.open(jp, "w", encoding="utf-8") as f:
        f.write(json.dumps(items, ensure_ascii=False, indent=1))
    forms.alert("已导出 {} 个构件：\n{}\n{}".format(len(items), path, jp), title=TITLE)


if __name__ == "__main__":
    main()
