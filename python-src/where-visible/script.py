# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件出现在\n哪些图纸"
__author__ = "tianheluo"
__doc__ = ("选中一个或几个构件，查出它们在哪些视图里可见、这些视图放在哪些图纸上（图号、图名）。\n"
           "改模型前先看影响哪几张图；在结果里选一行可以直接打开那张图纸（没上图纸的打开视图）。\n"
           "只读，不修改模型。视图多时需要一点时间。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def group_rows(hits, sheet_of):
    """hits: [(视图名, 视图id)]；sheet_of: {视图id: (图号, 图名)}。
    返回按图号排序的行：(图号, 图名, 视图名, 视图id)；没上图纸的排在最后，图号为空。"""
    rows = []
    for name, vid in hits:
        no, title = sheet_of.get(vid, ("", ""))
        rows.append((no, title, name, vid))
    rows.sort(key=lambda r: (r[0] == "", r[0], r[2]))
    return rows


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "构件出现在哪些图纸"
SKIP = tuple(getattr(DB.ViewType, n) for n in (
    "Schedule", "DrawingSheet", "Legend", "ProjectBrowser", "SystemBrowser", "Internal", "Undefined", "Report",
    "DraftingView", "CostReport", "LoadsReport", "PresureLossReport", "PanelSchedule", "ColumnSchedule",
    "SystemsAnalysisReport") if hasattr(DB.ViewType, n))


def main():
    doc, uidoc = revit.doc, revit.uidoc
    ids = list(uidoc.Selection.GetElementIds())
    if not ids:
        forms.alert("请先选中要查的构件。", title=TITLE)
        return
    want = set(thl_eid(i) for i in ids)
    sheet_of = {}
    for vp in DB.FilteredElementCollector(doc).OfClass(DB.Viewport):
        sh = doc.GetElement(vp.SheetId)
        if sh is not None:
            sheet_of[thl_eid(vp.ViewId)] = (sh.SheetNumber, sh.Name)
    views = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View)
             if not v.IsTemplate and v.ViewType not in SKIP]
    hits = []
    with forms.ProgressBar(title="正在逐个视图查找…") as pb:
        for k, v in enumerate(views):
            try:
                ok = False
                for i in DB.FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().ToElementIds():
                    if thl_eid(i) in want:
                        ok = True
                        break
                if ok:
                    hits.append((v.Name, thl_eid(v.Id)))
            except Exception:
                pass
            if k % 10 == 0:
                pb.update_progress(k, len(views))
    if not hits:
        forms.alert("选中的构件在任何视图里都不可见。", title=TITLE)
        return
    rows = group_rows(hits, sheet_of)
    n_sheet = len(set(r[0] for r in rows if r[0]))
    labels = ["{} {}  ←  {}".format(r[0], r[1], r[2]) if r[0] else "（未上图纸）{}".format(r[2]) for r in rows]
    pick = forms.SelectFromList.show(labels, title="出现在 {} 个视图、{} 张图纸 — 选一行打开".format(len(rows), n_sheet),
                                     button_name="打开")
    if not pick:
        return
    r = rows[labels.index(pick)]
    target = doc.GetElement(thl_make_eid(r[3]))
    if r[0]:
        for sh in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet):
            if sh.SheetNumber == r[0]:
                target = sh
                break
    uidoc.ActiveView = target


if __name__ == "__main__":
    main()
