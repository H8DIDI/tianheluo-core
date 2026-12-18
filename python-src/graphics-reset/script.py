# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "清除视图\n图形替换"
__author__ = "tianheluo"
__doc__ = ("清掉视图里「替换视图中的图形」留下的颜色、线型、填充、半色调等：\n"
           "可清选中构件的、当前视图全部构件的、或同时清类别（可见性/图形）替换；也可以批量处理多个视图。\n"
           "先统计要清多少，确认后再清。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def summarize(counts):
    """counts: {视图名: (构件替换数, 类别替换数)} → 总数和说明文字。"""
    te = sum(c[0] for c in counts.values())
    tc = sum(c[1] for c in counts.values())
    lines = ["{}：构件 {}，类别 {}".format(v, c[0], c[1]) for v, c in sorted(counts.items()) if c[0] or c[1]]
    return te, tc, lines


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "清除视图图形替换"


def has_override(ogs):
    """和空白替换逐项比较，有任何一项不同就算有替换。"""
    blank = DB.OverrideGraphicSettings()
    for name in ("ProjectionLineColor", "ProjectionLineWeight", "ProjectionLinePatternId", "CutLineColor",
                 "CutLineWeight", "Halftone", "Transparency", "DetailLevel", "SurfaceForegroundPatternId",
                 "SurfaceForegroundPatternColor", "CutForegroundPatternId", "ProjectionFillPatternId",
                 "ProjectionFillColor", "CutFillPatternId", "SurfaceBackgroundPatternId", "CutBackgroundPatternId"):
        if not hasattr(ogs, name):
            continue
        a, b = getattr(ogs, name), getattr(blank, name)
        try:
            if isinstance(a, DB.Color):
                if a.IsValid != b.IsValid or (a.IsValid and (a.Red, a.Green, a.Blue) != (b.Red, b.Green, b.Blue)):
                    return True
            elif isinstance(a, DB.ElementId):
                if thl_eid(a) != thl_eid(b):
                    return True
            elif a != b:
                return True
        except Exception:
            continue
    return False


def scan(doc, view, ids, with_cats):
    elems = [i for i in ids if has_override(view.GetElementOverrides(i))]
    cats = []
    if with_cats:
        for c in doc.Settings.Categories:
            try:
                if c.get_AllowsVisibilityControl(view) and has_override(view.GetCategoryOverrides(c.Id)):
                    cats.append(c.Id)
            except Exception:
                continue
    return elems, cats


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = list(uidoc.Selection.GetElementIds())
    opts = (["清除选中构件的替换"] if sel else []) + ["清除当前视图全部构件替换", "当前视图：构件 + 类别替换都清", "批量选多个视图（构件 + 类别）"]
    mode = forms.CommandSwitchWindow.show(opts, message=TITLE)
    if not mode:
        return
    views = [doc.ActiveView]
    if mode.startswith("批量"):
        allv = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View)
                if not v.IsTemplate and v.AreGraphicsOverridesAllowed()]
        names = sorted(v.Name for v in allv)
        picked = forms.SelectFromList.show(names, title="选要清除替换的视图", multiselect=True, button_name="统计")
        if not picked:
            return
        views = [v for v in allv if v.Name in picked]
    with_cats = "类别" in mode
    plan, counts = [], {}
    for v in views:
        ids = sel if mode.startswith("清除选中") else list(DB.FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().ToElementIds())
        e, c = scan(doc, v, ids, with_cats)
        plan.append((v, e, c))
        counts[v.Name] = (len(e), len(c))
    te, tc, lines = summarize(counts)
    if not te and not tc:
        forms.alert("没有找到图形替换。", title=TITLE)
        return
    locked = [v.Name for v, e, c in plan if c and thl_eid(v.ViewTemplateId) > 0]
    if not forms.alert("将清除构件替换 {} 个、类别替换 {} 个：\n{}".format(te, tc, "\n".join(lines[:15])), title=TITLE,
                       yes=True, no=True,
                       sub_msg=("{} 个视图受样板控制，类别替换可能清不掉".format(len(locked)) if locked else None)):
        return
    ok, bad = 0, 0
    blank = DB.OverrideGraphicSettings()
    with revit.Transaction(TITLE):
        for v, e, c in plan:
            for i in e:
                try:
                    v.SetElementOverrides(i, blank)
                    ok += 1
                except Exception:
                    bad += 1
            for i in c:
                try:
                    v.SetCategoryOverrides(i, blank)
                    ok += 1
                except Exception:
                    bad += 1
    forms.alert("已清除 {} 项替换{}。".format(ok, "，{} 项失败（多为视图样板控制）".format(bad) if bad else ""), title=TITLE)


if __name__ == "__main__":
    main()
