# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "DWG 图层\n批量开关"
__author__ = "tianheluo"
__doc__ = ("在当前视图里按图层名批量隐藏或显示链接/导入 DWG 的图层，也可以「只显示勾选的图层」，不用进可见性对话框一层层找。同名图层在多个 DWG 里一起处理。\n"
           "先选中 DWG 则只处理它们，否则处理当前视图里所有 DWG；只改当前视图（视图样板管着的会提示），一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def plan(layers, picked, mode):
    """layers={key:(图层名, 当前是否隐藏)}；picked=勾选的图层名集合；mode: 'hide'/'show'/'only'。
    返回 {key: 目标隐藏状态}，只含需要改的。"""
    out = {}
    for k, (name, hidden) in layers.items():
        if mode == "hide":
            want = True if name in picked else hidden
        elif mode == "show":
            want = False if name in picked else hidden
        else:
            want = name not in picked
        if want != hidden:
            out[k] = want
    return out


def label(name, total, hidden):
    s = name
    if total > 1:
        s += "（{} 个文件）".format(total)
    if hidden:
        s += "  · 已隐藏"
    return s


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "DWG 图层批量开关"
MODES = [("隐藏勾选的图层", "hide"), ("显示勾选的图层", "show"), ("只显示勾选的图层（其余隐藏）", "only")]


def main():
    doc = revit.doc
    view = doc.ActiveView
    sel = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    cads = [e for e in sel if isinstance(e, DB.ImportInstance)]
    if not cads:
        cads = list(DB.FilteredElementCollector(doc, view.Id).OfClass(DB.ImportInstance))
    if not cads:
        forms.alert("当前视图里没有 DWG。", title=TITLE)
        return
    layers, by_name = {}, {}
    seen_cat = set()
    for c in cads:
        cat = c.Category
        if cat is None or thl_eid(cat.Id) in seen_cat:
            continue
        seen_cat.add(thl_eid(cat.Id))
        for sub in cat.SubCategories:
            try:
                if not view.CanCategoryBeHidden(sub.Id):
                    continue
            except Exception:
                pass
            k = thl_eid(sub.Id)
            layers[k] = (sub.Name, view.GetCategoryHidden(sub.Id))
            by_name.setdefault(sub.Name, []).append(k)
    if not layers:
        forms.alert("这些 DWG 的图层在当前视图里不能单独隐藏（可能被视图样板控制）。", title=TITLE)
        return
    names = sorted(by_name)
    labels = [label(n, len(by_name[n]), all(layers[k][1] for k in by_name[n])) for n in names]
    picked = forms.SelectFromList.show(labels, title="勾选图层（共 {} 个图层名）".format(len(names)), multiselect=True, button_name="下一步")
    if not picked:
        return
    picked_names = set(names[labels.index(p)] for p in picked)
    m = forms.CommandSwitchWindow.show([x[0] for x in MODES], message="勾选了 {} 个图层".format(len(picked_names)))
    if not m:
        return
    todo = plan(layers, picked_names, [x[1] for x in MODES if x[0] == m][0])
    if not todo:
        forms.alert("图层状态已经是这样了，没有要改的。", title=TITLE)
        return
    if thl_eid(view.ViewTemplateId) > 0:
        forms.alert("提示：当前视图套了视图样板，如果样板管着「导入的类别」，改动可能不生效。", title=TITLE)
    ok = 0
    with revit.Transaction(TITLE):
        for k, hide in todo.items():
            try:
                view.SetCategoryHidden(thl_make_eid(k), hide)
                ok += 1
            except Exception:
                pass
    forms.alert("已改 {} 个图层的显示状态（仅当前视图）。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
