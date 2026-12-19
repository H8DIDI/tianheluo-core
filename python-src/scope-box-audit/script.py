# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "范围框\n使用情况"
__author__ = "tianheluo"
__doc__ = ("列出模型里每个范围框被多少个视图、轴网和标高用着，点一个就能看到具体是哪些视图；没人用的范围框可以勾选后一次删掉。\n"
           "查看是只读的；删除前会再确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def tally(boxes, uses):
    """boxes={id:name}；uses=[(box_id, 'view'|'datum', 名称)]。
    返回 {id: {'name','views':[...],'datums':[...]}}，不认识的 id 忽略。"""
    out = {}
    for k, n in boxes.items():
        out[k] = {"name": n, "views": [], "datums": []}
    for k, kind, label in uses:
        if k in out:
            out[k]["views" if kind == "view" else "datums"].append(label)
    return out


def line(rec):
    if not rec["views"] and not rec["datums"]:
        return "{}  —  没有用到".format(rec["name"])
    return "{}  —  {} 个视图，{} 个轴网/标高".format(rec["name"], len(rec["views"]), len(rec["datums"]))


def unused(table):
    return sorted([k for k, r in table.items() if not r["views"] and not r["datums"]], key=lambda k: table[k]["name"])


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "范围框使用情况"


def collect(doc):
    boxes = {}
    for b in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType():
        boxes[thl_eid(b.Id)] = b.Name
    uses = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View):
        if v.IsTemplate:
            continue
        p = v.get_Parameter(DB.BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)
        if p is not None and p.AsElementId() is not None and thl_eid(p.AsElementId()) > 0:
            uses.append((thl_eid(p.AsElementId()), "view", v.Name))
    for cls in (DB.Grid, DB.Level, DB.ReferencePlane):
        for e in DB.FilteredElementCollector(doc).OfClass(cls):
            p = e.get_Parameter(DB.BuiltInParameter.DATUM_VOLUME_OF_INTEREST)
            if p is not None and p.AsElementId() is not None and thl_eid(p.AsElementId()) > 0:
                uses.append((thl_eid(p.AsElementId()), "datum", e.Name))
    return tally(boxes, uses)


def main():
    doc = revit.doc
    table = collect(doc)
    if not table:
        forms.alert("模型里没有范围框。", title=TITLE)
        return
    free = unused(table)
    mode = forms.CommandSwitchWindow.show(["查看每个范围框用在哪", "删除没用到的范围框（{} 个）".format(len(free))],
                                          message="共 {} 个范围框".format(len(table)))
    if not mode:
        return
    if mode.startswith("查看"):
        keys = sorted(table, key=lambda k: table[k]["name"])
        lines = [line(table[k]) for k in keys]
        pick = forms.SelectFromList.show(lines, title="选一个看明细", button_name="看明细")
        if not pick:
            return
        rec = table[keys[lines.index(pick)]]
        body = "视图：\n" + ("\n".join(sorted(rec["views"])[:60]) or "（无）")
        body += "\n\n轴网/标高/参照平面：\n" + ("\n".join(sorted(rec["datums"])[:60]) or "（无）")
        forms.alert(body, title=rec["name"])
        return
    if not free:
        forms.alert("每个范围框都有视图或轴网在用，没有可删的。", title=TITLE)
        return
    names = [table[k]["name"] for k in free]
    picked = forms.SelectFromList.show(names, title="勾选要删除的范围框", multiselect=True, button_name="删除")
    if not picked:
        return
    if not forms.alert("删除 {} 个没用到的范围框？".format(len(picked)), title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for k in free:
            if table[k]["name"] in picked:
                try:
                    doc.Delete(thl_make_eid(k))
                    ok += 1
                except Exception:
                    pass
    forms.alert("已删除 {} 个范围框。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
