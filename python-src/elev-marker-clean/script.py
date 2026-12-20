# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "空立面符号\n清理"
__author__ = "tianheluo"
__doc__ = ("找出平面里已经没有立面视图的「空」立面符号（删立面视图后留下的小圆圈），以及只剩部分立面的符号，列出数量后一次删掉空的。\n"
           "只删一个立面都没有的符号，不会删任何立面视图；删除前会确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def classify(count, maximum):
    """立面符号上的视图数 → 'empty' / 'partial' / 'full'。"""
    if count <= 0:
        return "empty"
    if maximum and count < maximum:
        return "partial"
    return "full"


def report(kinds):
    """kinds=['empty'|'partial'|'full', …] → 说明文字。"""
    e = kinds.count("empty")
    p = kinds.count("partial")
    return "共 {} 个立面符号：空的 {} 个，部分立面 {} 个，完整 {} 个。".format(len(kinds), e, p, len(kinds) - e - p)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "空立面符号清理"


def main():
    doc = revit.doc
    markers = list(DB.FilteredElementCollector(doc).OfClass(DB.ElevationMarker))
    if not markers:
        forms.alert("模型里没有立面符号。", title=TITLE)
        return
    kinds, empty = [], []
    for m in markers:
        k = classify(m.CurrentViewCount, m.MaximumViewCount)
        kinds.append(k)
        if k == "empty":
            empty.append(m)
    msg = report(kinds)
    if not empty:
        forms.alert(msg + "\n没有空的立面符号。", title=TITLE)
        return
    if not forms.alert(msg + "\n\n删除 {} 个空的立面符号吗？".format(len(empty)), title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for m in empty:
            try:
                if m.Pinned:
                    m.Pinned = False
                doc.Delete(m.Id)
                ok += 1
            except Exception:
                pass
    forms.alert("已删除 {} 个空立面符号。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
