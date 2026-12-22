# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "多视图\n批量显隐"
__author__ = "tianheluo"
__doc__ = ("把选中的构件在很多个视图里一起隐藏或显示，或者只留在当前视图、其他视图都隐藏。\n"
           "也能按类别、按同类型构件、按链接和 CAD 文件，在勾选的视图里一次开关。\n"
           "套了样板、由样板控制的视图会单独列出来，不会悄悄失败。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def chunk_views(marks):
    """marks: [(视图名, 结果)]，结果相同的合并成一句：「样板控制：A、B、C 等 5 个」。"""
    by = {}
    for v, why in marks:
        by.setdefault(why, []).append(v)
    return ["%s：%s%s" % (w, "、".join(vs[:4]), " 等 %d 个" % len(vs) if len(vs) > 4 else "") for w, vs in sorted(by.items())]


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

TITLE = "多视图批量显隐"


def pick_views(doc, title, templates=False):
    vs = [v for v in rk_views(doc) if v.ViewType not in (DB.ViewType.Legend, DB.ViewType.DraftingView)]
    ways = ["勾选视图", "全部视图", "图纸上放了的全部视图"]
    w = forms.CommandSwitchWindow.show(ways, message=title)
    if not w:
        return None
    if w == ways[0]:
        if templates:
            vs = vs + rk_views(doc, True)
        return rk_pick(vs, lambda v: ("［样板］" if v.IsTemplate else "") + rk_vlabel(v), title, multi=True)
    if w == ways[2]:
        on = set(thl_eid(p.ViewId) for p in DB.FilteredElementCollector(doc).OfClass(DB.Viewport))
        vs = [v for v in vs if thl_eid(v.Id) in on]
    return vs


def elems(hide, same_type=False, only_here=False):
    doc, uidoc = revit.doc, revit.uidoc
    es = rk_sel(uidoc)
    if not es:
        forms.alert("请先选中构件。" + ("" if hide else "\n看不见的构件可以先在别的视图里选中，或用「三维视图」选。"), title=TITLE)
        return
    if same_type:
        ts = set(thl_eid(e.GetTypeId()) for e in es)
        es = [e for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType() if thl_eid(e.GetTypeId()) in ts and thl_eid(e.GetTypeId()) > 0]
    here = doc.ActiveView
    vs = pick_views(doc, "在哪些视图里%s这 %d 个构件" % ("隐藏" if hide else "显示", len(es)))
    if not vs:
        return
    if only_here:
        vs = [v for v in vs if v.Id != here.Id]

    def go(v):
        ids = List[DB.ElementId]()
        for e in es:
            if hide and not e.IsHidden(v) and e.CanBeHidden(v) or not hide and e.IsHidden(v):
                ids.Add(e.Id)
        if not ids.Count:
            return "没有需要改的"
        if hide:
            v.HideElements(ids)
        else:
            v.UnhideElements(ids)
    done, bad = rk_each(doc, TITLE, vs, go, rk_vlabel)
    bad = [b for b in bad if not b.endswith("没有需要改的")]
    rk_report(TITLE, "在 %d 个视图里%s了。" % (len(done), "隐藏" if hide else "显示"), bad, "其余视图本来就是这样。Ctrl+Z 可撤销。")


def cats(ids, names, hide):
    doc = revit.doc
    vs = pick_views(doc, "在哪些视图里%s：%s" % ("隐藏" if hide else "显示", "、".join(names[:5])), True)
    if not vs:
        return
    marks = []

    def go(v):
        n = 0
        for i in ids:
            if not v.CanCategoryBeHidden(i):
                continue
            if v.GetCategoryHidden(i) != hide:
                v.SetCategoryHidden(i, hide)
                n += 1
        if not n:
            t = doc.GetElement(v.ViewTemplateId) if not v.IsTemplate else None
            marks.append((v.Name, "由视图样板「%s」控制，请勾选样板再改" % rk_name(t) if t is not None and any(v.GetCategoryHidden(i) != hide for i in ids) else "本来就是这样，或这类视图不能改"))
            return "没改"
    done, bad = rk_each(doc, TITLE, vs, go, rk_vlabel)
    rk_report(TITLE, "在 %d 个视图里%s了。" % (len(done), "隐藏" if hide else "显示"), chunk_views(marks) + [b for b in bad if not b.endswith("没改")], "Ctrl+Z 可撤销。")


def do_cats():
    doc = revit.doc
    cs = [c for c in doc.Settings.Categories if c.CategoryType in (DB.CategoryType.Model, DB.CategoryType.Annotation) and doc.ActiveView.CanCategoryBeHidden(c.Id)]
    cs.sort(key=lambda c: ("%s" % c.CategoryType != "Model", c.Name))
    pick = rk_pick(cs, lambda c: ("模型  " if c.CategoryType == DB.CategoryType.Model else "注释  ") + c.Name, "勾选类别", multi=True)
    if pick:
        onoff(lambda h: cats([c.Id for c in pick], [c.Name for c in pick], h))


def do_cad():
    """DWG 每个文件自己是一个类别。"""
    doc = revit.doc
    by = {}
    for e in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance):
        if e.Category is not None:
            by[e.Category.Name] = e.Category.Id
    if not by:
        forms.alert("项目里没有 CAD 文件。", title=TITLE)
        return
    pick = rk_pick(sorted(by), lambda n: n, "勾选 CAD 文件", multi=True)
    if pick:
        onoff(lambda h: cats([by[n] for n in pick], pick, h))


def do_links():
    doc = revit.doc
    ls = sorted(DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance), key=lambda e: e.Name)
    if not ls:
        forms.alert("项目里没有 Revit 链接。", title=TITLE)
        return
    pick = rk_pick(ls, lambda e: e.Name, "勾选链接", multi=True)
    if not pick:
        return
    rk_select(revit.uidoc, pick)
    onoff(elems)


def onoff(fn):
    w = forms.CommandSwitchWindow.show(["隐藏", "显示"], message="要做什么")
    if w:
        fn(w == "隐藏")


def main():
    rk_menu(TITLE, [("隐藏选中的构件", lambda: elems(True)), ("显示选中的构件", lambda: elems(False)), ("选中的只留在当前视图，其他视图隐藏", lambda: elems(True, only_here=True)),
                    ("隐藏和选中同类型的全部构件", lambda: elems(True, True)), ("按类别开关", do_cats), ("按 Revit 链接开关", do_links), ("按 CAD 文件开关", do_cad)])


if __name__ == "__main__":
    main()
