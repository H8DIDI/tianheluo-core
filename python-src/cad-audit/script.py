# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "CAD 导入\n链接清点"
__author__ = "tianheluo"
__doc__ = ("列出模型里所有 CAD：是「导入」还是「链接」、在哪个视图里、有没有锁定，勾选后一次删除；还能清掉 DWG 带进来的 IMPORT- 线型图案。\n"
           "导入的 CAD 会让模型变大变慢，交图前清一遍。清点是只读的；删除前会再确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def row(name, linked, view, pinned):
    return "{}  {}  ·  {}{}".format("链接" if linked else "导入", name, view or "三维（所有视图）", "  · 已锁定" if pinned else "")


def is_imported_pattern(name):
    n = (name or "").strip().upper()
    return n.startswith("IMPORT-") or n.startswith("IMPORT_")


def summary(rows):
    """rows=[是否链接, …]，返回 (导入数, 链接数)。"""
    imp = sum(1 for r in rows if not r)
    return imp, len(rows) - imp


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "CAD 导入链接清点"


def cad_name(e):
    try:
        c = e.Category
        if c is not None and c.Name:
            return c.Name
    except Exception:
        pass
    return e.Name


def main():
    doc = revit.doc
    cads = list(DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance))
    pats = [p for p in DB.FilteredElementCollector(doc).OfClass(DB.LinePatternElement) if is_imported_pattern(p.Name)]
    imp, lnk = summary([c.IsLinked for c in cads])
    mode = forms.CommandSwitchWindow.show(
        ["清点并删除 CAD（导入 {} 个，链接 {} 个）".format(imp, lnk), "清除 IMPORT- 线型图案（{} 个）".format(len(pats))],
        message=TITLE)
    if not mode:
        return
    if mode.startswith("清点"):
        if not cads:
            forms.alert("模型里没有 CAD。", title=TITLE)
            return
        items = []
        for c in cads:
            v = doc.GetElement(c.OwnerViewId) if c.ViewSpecific else None
            items.append((row(cad_name(c), c.IsLinked, v.Name if v is not None else "", c.Pinned), c))
        items.sort(key=lambda x: x[0])
        labels = [x[0] for x in items]
        picked = forms.SelectFromList.show(labels, title="勾选要删除的 CAD（不勾直接关掉就是只看）", multiselect=True, button_name="删除所选")
        if not picked:
            return
        targets = [c for l, c in items if l in picked]
        if not forms.alert("删除 {} 个 CAD？链接的 CAD 删除后会从「管理链接」里移除。".format(len(targets)), title=TITLE, yes=True, no=True):
            return
        ok = 0
        with revit.Transaction(TITLE):
            for c in targets:
                try:
                    if c.Pinned:
                        c.Pinned = False
                    doc.Delete(c.Id)
                    ok += 1
                except Exception:
                    pass
        forms.alert("已删除 {} 个 CAD。".format(ok), title=TITLE)
        return
    if not pats:
        forms.alert("没有 IMPORT- 开头的线型图案。", title=TITLE)
        return
    names = sorted(p.Name for p in pats)
    picked = forms.SelectFromList.show(names, title="勾选要删除的线型图案（用到它的线会变成实线）", multiselect=True, button_name="删除")
    if not picked:
        return
    if not forms.alert("删除 {} 个线型图案？".format(len(picked)), title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for p in pats:
            if p.Name in picked:
                try:
                    doc.Delete(p.Id)
                    ok += 1
                except Exception:
                    pass
    forms.alert("已删除 {} 个线型图案。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
