# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "属性格式刷"
__author__ = "tianheluo"
__doc__ = ("像格式刷一样，把一个构件的类型和参数值刷到别的构件上，可连续点选或框选。\n"
           "先点源构件，勾选要刷哪些参数（可连类型一起），再选目标；房间、管线、门窗、标记都能用。\n"
           "选过的参数会记住，下次直接刷。每刷一次是一步，Ctrl+Z 逐步撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def default_picks(names, last, skip):
    """上次刷过、这次也有的参数；从没用过时为空。skip 里的（标记、长度这类每个构件不同的）不自动带上。"""
    return [n for n in names if n in last and n not in skip]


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
from Autodesk.Revit.UI.Selection import ISelectionFilter, ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "属性格式刷"
SKIP = ("标记", "Mark", "编号", "Number")


class SameCat(ISelectionFilter):
    __namespace__ = "THL.MatchProps"

    def __init__(self, cid, sid):
        self.cid, self.sid = cid, sid

    def AllowElement(self, e):
        return e.Category is not None and thl_eid(e.Category.Id) == self.cid and thl_eid(e.Id) != self.sid

    def AllowReference(self, r, p):
        return False


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [e for e in rk_sel(uidoc) if e.Category is not None]
    try:
        src = sel[0] if len(sel) == 1 else doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, "点选源构件（把它的属性刷给别人）"))
    except OperationCanceledException:
        return
    if src is None or src.Category is None:
        return
    cat = src.Category.Name
    names = rk_pnames([src], True, "inst")
    mem = rk_load("match-props", {})
    last = mem.get(cat, {})
    rows = []
    can_type = src.GetTypeId() != DB.ElementId.InvalidElementId and src.CanHaveTypeAssigned()
    if can_type:
        rows.append((["类型", rk_type_name(src)], "*type*"))
    for n in names:
        rows.append(([n, rk_pstr(src.LookupParameter(n))], n))
    pre = default_picks(names, last.get("params", []), SKIP)
    use = None
    if pre or last.get("type"):
        if rk_yes("沿用上次对「%s」的设置吗？\n刷：%s\n选「否」重新挑。" % (cat, "、".join((["类型"] if last.get("type") else []) + pre)), TITLE):
            use = pre + (["*type*"] if last.get("type") and can_type else [])
    if use is None:
        act, use = rk_table(TITLE, "源构件：%s。勾选要刷给其他「%s」的内容。" % (rk_type_name(src), cat), [("参数", 260), ("值", 420)], rows, ["开始刷"], size=(760, 560))
        if not act or not use:
            return
        mem[cat] = {"params": [n for n in use if n != "*type*"], "type": "*type*" in use}
        rk_save("match-props", mem)
    flt = SameCat(thl_eid(src.Category.Id), thl_eid(src.Id))
    total, bad = 0, []

    def brush(e):
        why = []
        if "*type*" in use and e.GetTypeId() != src.GetTypeId():
            e.ChangeTypeId(src.GetTypeId())
        for n in use:
            if n == "*type*":
                continue
            w = rk_pcopy(src.LookupParameter(n), e.LookupParameter(n))
            if w:
                why.append("%s %s" % (n, w))
        if why:
            bad.append("%s：%s" % (thl_eid(e.Id), "；".join(why[:3])))
    while True:
        try:
            refs = uidoc.Selection.PickObjects(ObjectType.Element, flt, "点选或框选要刷的「%s」，点左上角「完成」刷一次；按 Esc 结束" % cat)
        except OperationCanceledException:
            break
        es = [doc.GetElement(r) for r in refs]
        if not es:
            break
        done, b2 = rk_each(doc, TITLE, es, brush, lambda e: "%s" % thl_eid(e.Id))
        total += len(done)
        bad += b2
        uidoc.RefreshActiveView()
    if total or bad:
        rk_report(TITLE, "共刷了 %d 个构件。" % total, bad, "每次选择是一步，可以用 Ctrl+Z 逐步撤销。")


if __name__ == "__main__":
    main()
