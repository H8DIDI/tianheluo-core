# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "显示视图\n隐藏构件"
__author__ = "tianheluo"
__doc__ = ("找出当前视图里被「在视图中隐藏 → 图元」逐个藏起来的构件，按类别列出数量，可全部或按类别恢复显示。\n"
           "顺便关闭临时隐藏/隔离。不动被类别、过滤器、视图样板隐藏的构件。\n"
           "恢复前确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def count_by(items):
    """items: [(id, 类别名)] → [(类别名, 数量)]，数量多的在前。"""
    d = {}
    for _, c in items:
        d[c] = d.get(c, 0) + 1
    return sorted(d.items(), key=lambda x: (-x[1], x[0]))


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "显示视图隐藏构件"


def main():
    doc = revit.doc
    view = doc.ActiveView
    hidden = []
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        try:
            if e.Category is not None and e.IsHidden(view) and e.CanBeHidden(view):
                hidden.append((e.Id, e.Category.Name))
        except Exception:
            continue
    temp = view.IsTemporaryHideIsolateActive()
    if not hidden and not temp:
        forms.alert("当前视图里没有逐个隐藏的构件，也没有临时隐藏。", title=TITLE)
        return
    stats = count_by(hidden)
    labels = ["{}（{} 个）".format(c, n) for c, n in stats]
    picked = labels
    if labels:
        picked = forms.SelectFromList.show(labels, title="共 {} 个被隐藏 — 勾选要恢复显示的类别".format(len(hidden)),
                                           multiselect=True, button_name="恢复显示")
        if not picked:
            return
    cats = set(stats[labels.index(p)][0] for p in picked)
    ids = [i for i, c in hidden if c in cats]
    with revit.Transaction(TITLE):
        if temp:
            view.DisableTemporaryViewMode(DB.TemporaryViewMode.TemporaryHideIsolate)
        if ids:
            view.UnhideElements(List[DB.ElementId](ids))
    forms.alert("已恢复显示 {} 个构件{}。".format(len(ids), "，并关闭了临时隐藏/隔离" if temp else ""), title=TITLE)


if __name__ == "__main__":
    main()
