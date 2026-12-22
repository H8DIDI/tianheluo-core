# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "剖面立面\n符号整理"
__author__ = "tianheluo"
__doc__ = ("平面里剖面、立面、详图索引符号太多太乱？一次隐藏没上图纸的、属于别的图纸的，或比例不合适的。\n"
           "列出每个符号对应的视图放在哪张图纸上，双击打开那个视图。\n"
           "可以一次处理很多张平面，也能一键全部恢复显示。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def should_hide(sheet, here, rule):
    """sheet: 符号对应视图所在图号（没上图纸是空串）；here: 当前视图所在图号。"""
    if rule == "没放到图纸上的":
        return not sheet
    if rule == "不在同一张图纸上的":
        return sheet != here
    return False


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
from System.Collections.Generic import List

TITLE = "剖面立面符号整理"


def marks(doc, view):
    """视图里的符号 → [(图元, 对应视图)]"""
    names = {}
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View):
        if not v.IsTemplate:
            names[v.Name] = v
    out = []
    for e in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Viewers).WhereElementIsNotElementType():
        v = names.get(e.Name)
        if v is not None and v.Id != view.Id and (not e.IsHidden(view)) and e.CanBeHidden(view):
            out.append((e, v))
    return out


def sheets_of(doc):
    out = {}
    for p in DB.FilteredElementCollector(doc).OfClass(DB.Viewport):
        s = doc.GetElement(p.SheetId)
        if s is not None:
            out[thl_eid(p.ViewId)] = s.SheetNumber
    return out


def visible(doc, view):
    return set(thl_eid(i) for i in DB.FilteredElementCollector(doc, view.Id).ToElementIds())


def plans(doc):
    return [v for v in rk_views(doc) if v.ViewType not in (DB.ViewType.ThreeD, DB.ViewType.Legend, DB.ViewType.DraftingView, DB.ViewType.Rendering, DB.ViewType.Walkthrough)]


def do_hide(rule):
    doc = revit.doc
    vs = rk_pick(plans(doc), rk_vlabel, "在哪些视图里隐藏「%s」符号" % rule, multi=True)
    if not vs:
        return
    on, n = sheets_of(doc), [0]

    def go(v):
        see = visible(doc, v)
        ids = List[DB.ElementId]()
        for e, t in marks(doc, v):
            if thl_eid(e.Id) in see and should_hide(on.get(thl_eid(t.Id), ""), on.get(thl_eid(v.Id), ""), rule):
                ids.Add(e.Id)
        if not ids.Count:
            return "没有要隐藏的"
        v.HideElements(ids)
        n[0] += ids.Count
    done, bad = rk_each(doc, TITLE, vs, go, rk_vlabel)
    rk_report(TITLE, "在 %d 个视图里隐藏了 %d 个符号。" % (len(done), n[0]), [b for b in bad if not b.endswith("没有要隐藏的")], "Ctrl+Z 可撤销，以后也可以用「全部恢复显示」。")


def do_show():
    doc = revit.doc
    vs = rk_pick(plans(doc), rk_vlabel, "在哪些视图里恢复显示", multi=True)
    if not vs:
        return
    es = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Viewers).WhereElementIsNotElementType())
    n = [0]

    def go(v):
        ids = List[DB.ElementId]()
        for e in es:
            if e.IsHidden(v):
                ids.Add(e.Id)
        if not ids.Count:
            return "没有隐藏的"
        v.UnhideElements(ids)
        n[0] += ids.Count
    done, bad = rk_each(doc, TITLE, vs, go, rk_vlabel)
    rk_report(TITLE, "在 %d 个视图里恢复了 %d 个符号。" % (len(done), n[0]), [b for b in bad if not b.endswith("没有隐藏的")], "Ctrl+Z 可撤销。")


def do_list():
    doc, uidoc = revit.doc, revit.uidoc
    v = doc.ActiveView
    on, see = sheets_of(doc), visible(doc, v)
    rows = [([RK_VT.get("%s" % t.ViewType, ""), t.Name, on.get(thl_eid(t.Id), "没上图纸"), "1:%d" % t.Scale], (e, t)) for e, t in marks(doc, v) if thl_eid(e.Id) in see]
    if not rows:
        forms.alert("当前视图里没有剖面、立面或详图索引符号。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "当前视图里有 %d 个符号。双击打开对应视图。" % len(rows), [("种类", 70), ("对应视图", 400), ("所在图纸", 120), ("比例", 70)], rows, ["打开视图", "在当前视图隐藏"], size=(760, 560))
    if not act or not pick:
        return
    if act == "打开视图":
        uidoc.ActiveView = pick[0][1]
        return
    with RkTx(doc, TITLE):
        v.HideElements(rk_ids([e for e, _ in pick]))


def main():
    a, b = "没放到图纸上的", "不在同一张图纸上的"
    rk_menu(TITLE, [("列出当前视图里的符号", do_list), ("隐藏「%s」" % a, lambda: do_hide(a)), ("隐藏「%s」" % b, lambda: do_hide(b)), ("全部恢复显示", do_show)])


if __name__ == "__main__":
    main()
