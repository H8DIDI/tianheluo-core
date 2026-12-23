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

TITLE = "门开启方向填写"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    doors = [e for e in sel if isinstance(e, DB.FamilyInstance) and e.Category is not None
             and thl_bic(e.Category) == DB.BuiltInCategory.OST_Doors]
    def find(col):
        return [d for d in col.OfCategory(DB.BuiltInCategory.OST_Doors).WhereElementIsNotElementType() if isinstance(d, DB.FamilyInstance)]
    scopes = [(n % len(x), x) for n, x in (("选中的 %d 扇门", doors), ("当前视图的 %d 扇门", find(DB.FilteredElementCollector(doc, doc.ActiveView.Id))),
                                           ("整个模型的 %d 扇门", find(DB.FilteredElementCollector(doc)))) if x]
    if not scopes:
        forms.alert("模型里没有门。", title=TITLE)
        return
    doors = scopes[0][1]
    params = sorted(set(p.Definition.Name for p in doors[0].Parameters
                        if not p.IsReadOnly and p.StorageType == DB.StorageType.String))
    if not params:
        forms.alert("门上没有可写的文字型实例参数，请先用「共享参数批量添加」给门加一个文字参数。", title=TITLE)
        return
    bases = ["左开（大多数族）", "右开"]
    c = rk_ask("door-swing", TITLE, "按门的实际翻转状态判断左开还是右开，写进门的文字参数。", [
        ("scope", "处理哪些", "combo", scopes[0][0], [x[0] for x in scopes]),
        ("target", "写入哪个参数", "combo", params[0], params),
        ("lt", "左开写成", "text", "左开"),
        ("rt", "右开写成", "text", "右开"),
        ("base", "门族没翻转时是", "combo", bases[0], bases),
        ("other", "默认相反的族（名称含）", "text", ""),
        ("keep", "参数里已经有内容的不改", "check", False)], None, "预览", fresh=("scope",))
    if c is None:
        return
    doors = dict(scopes)[c["scope"]]
    target, lt, rt = c["target"], c["lt"].strip(), c["rt"].strip()
    base_left = c["base"] == bases[0]
    odd = [k.strip().lower() for k in c["other"].replace("，", ",").split(",") if k.strip()]
    plan = []
    for d in doors:
        opp = any(k in d.Symbol.FamilyName.lower() for k in odd)
        v = lt if swing(d.HandFlipped, d.FacingFlipped, base_left != opp) == "left" else rt
        p = d.LookupParameter(target)
        cur = p.AsString() if p is not None else None
        if p is not None and cur != v and not (c["keep"] and (cur or "").strip()):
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
