# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "空参数\n批量补横杠"
__author__ = "tianheluo"
__doc__ = ("给明细表要用到的文字参数里的空值统一补上「—」（或你指定的文字），出表时不再出现一格格空白；也可以反过来把「—」清回空值。\n"
           "按类别和参数勾选；只改空值（或只改等于占位符的值），先统计，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def needs(value, mode, mark):
    """mode: 'fill' 填空值 / 'clear' 清占位符。"""
    v = value if value is not None else ""
    if mode == "fill":
        return v.strip() == ""
    return v == mark


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "空参数批量补横杠"


def main():
    doc = revit.doc
    mode = forms.CommandSwitchWindow.show(["给空值补占位符", "把占位符清回空值"], message=TITLE)
    if not mode:
        return
    mode = "fill" if mode.startswith("给") else "clear"
    mark = forms.ask_for_string(default="—", prompt="占位符文字", title=TITLE)
    if not mark:
        return
    cats = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        c = e.Category
        if c is not None and c.CategoryType == DB.CategoryType.Model:
            cats.setdefault(c.Name, []).append(e)
    picked = forms.SelectFromList.show(sorted(cats), title="哪些类别", multiselect=True, button_name="下一步")
    if not picked:
        return
    elems = [e for c in picked for e in cats[c]]
    names = set()
    for e in elems[:50]:
        for p in e.Parameters:
            if not p.IsReadOnly and p.StorageType == DB.StorageType.String:
                names.add(p.Definition.Name)
    pnames = forms.SelectFromList.show(sorted(names), title="哪些文字参数（实例参数）", multiselect=True, button_name="统计")
    if not pnames:
        return
    plan = []
    for e in elems:
        for n in pnames:
            p = e.LookupParameter(n)
            if p is not None and not p.IsReadOnly and p.StorageType == DB.StorageType.String and needs(p.AsString(), mode, mark):
                plan.append(p)
    if not plan:
        forms.alert("没有需要修改的值。", title=TITLE)
        return
    if not forms.alert("将{} {} 个参数值。继续吗？".format("补上「{}」".format(mark) if mode == "fill" else "清空", len(plan)),
                       title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for p in plan:
            try:
                p.Set(mark if mode == "fill" else "")
                ok += 1
            except Exception:
                pass
    forms.alert("已修改 {} 个参数值。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
