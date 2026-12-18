# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "门开启方向\n填写"
__author__ = "tianheluo"
__doc__ = ("按门在模型里的实际朝向和翻转状态，判断左开还是右开，写进门的一个文字参数（如「开启方向」），门窗表直接可用。\n"
           "判断规则：以门族未翻转时的开启方向为准（多数门族是左开，也可选右开），左右翻转或内外翻转一次就互换一次；写入的文字可自定义（如 L/R）。\n"
           "范围：选中的门，或当前视图的全部门。先预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def swing(hand_flipped, facing_flipped, base_is_left=True):
    """族默认是左开（base_is_left=True）时：左右翻转一次或面翻转一次都会让左右互换，两次相互抵消。"""
    left = base_is_left
    if hand_flipped:
        left = not left
    if facing_flipped:
        left = not left
    return "left" if left else "right"


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "门开启方向填写"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    doors = [e for e in sel if isinstance(e, DB.FamilyInstance) and e.Category is not None
             and thl_bic(e.Category) == DB.BuiltInCategory.OST_Doors]
    if not doors:
        doors = list(DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(DB.BuiltInCategory.OST_Doors)
                     .WhereElementIsNotElementType())
        doors = [d for d in doors if isinstance(d, DB.FamilyInstance)]
    if not doors:
        forms.alert("没有选中门，当前视图里也没有门。", title=TITLE)
        return
    params = sorted(set(p.Definition.Name for p in doors[0].Parameters
                        if not p.IsReadOnly and p.StorageType == DB.StorageType.String))
    target = forms.SelectFromList.show(params, title="写入哪个参数（门的文字型实例参数）", button_name="下一步")
    if not target:
        return
    s = forms.ask_for_string(default="左开,右开", prompt="左开、右开分别写什么（逗号分隔）", title=TITLE)
    if not s or "," not in s.replace("，", ","):
        return
    lt, rt = [x.strip() for x in s.replace("，", ",").split(",", 1)]
    base = forms.CommandSwitchWindow.show(["族默认是左开（大多数族）", "族默认是右开"], message="门族放置后、没翻转时是哪种")
    if not base:
        return
    base_left = base.startswith("族默认是左开")
    plan = []
    for d in doors:
        v = lt if swing(d.HandFlipped, d.FacingFlipped, base_left) == "left" else rt
        p = d.LookupParameter(target)
        cur = p.AsString() if p is not None else None
        if p is not None and cur != v:
            plan.append((d, p, v))
    if not plan:
        forms.alert("{} 扇门的「{}」都已是正确值。".format(len(doors), target), title=TITLE)
        return
    nl = sum(1 for _, _, v in plan if v == lt)
    if not forms.alert("将给 {} 扇门写「{}」：{} {} 扇，{} {} 扇。".format(len(plan), target, lt, nl, rt, len(plan) - nl),
                       title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for d, p, v in plan:
            try:
                p.Set(v)
                ok += 1
            except Exception:
                pass
    forms.alert("已填写 {} 扇门。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
