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

TITLE = "空参数批量补横杠"


def main():
    doc = revit.doc
    modes, scopes = ["给空值补占位符", "把占位符清回空值"], ["整个模型", "当前视图", "选中的构件"]
    v = rk_ask("fill-blank", TITLE, "下一步再勾选类别和参数，改之前会先统计数量。", [
        ("mode", "做什么", "combo", modes[0], modes),
        ("mark", "占位符", "edit", "—", ["—", "-", "/", "无", "待定"]),
        ("scope", "范围", "combo", scopes[0], scopes),
        ("typ", "类型参数也处理", "check", False)], None, "下一步")
    if v is None:
        return
    mode, mark = ("fill" if v["mode"] == modes[0] else "clear"), v["mark"]
    if not mark:
        forms.alert("占位符不能是空的。", title=TITLE)
        return
    if v["scope"] == scopes[2]:
        src = [e for e in (doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()) if e is not None]
    else:
        src = (DB.FilteredElementCollector(doc, doc.ActiveView.Id) if v["scope"] == scopes[1] else DB.FilteredElementCollector(doc)).WhereElementIsNotElementType()
    cats = {}
    for e in src:
        c = e.Category
        if c is not None and c.CategoryType == DB.CategoryType.Model:
            cats.setdefault(c.Name, []).append(e)
    if not cats:
        forms.alert("%s里没有模型构件。" % v["scope"], title=TITLE)
        return
    picked = forms.SelectFromList.show(sorted(cats), title="哪些类别", multiselect=True, button_name="下一步")
    if not picked:
        return
    elems = [e for c in picked for e in cats[c]]
    if v["typ"]:
        ts = dict((thl_eid(e.GetTypeId()), e.GetTypeId()) for e in elems)
        elems = [t for t in (doc.GetElement(i) for i in ts.values()) if t is not None] + elems
    names = set()
    for e in elems[:150] + elems[-150:]:
        for p in e.Parameters:
            if not p.IsReadOnly and p.StorageType == DB.StorageType.String:
                names.add(p.Definition.Name)
    pnames = forms.SelectFromList.show(sorted(names), title="哪些文字参数", multiselect=True, button_name="统计")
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
