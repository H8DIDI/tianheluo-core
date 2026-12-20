# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "门两侧\n房间写入"
__author__ = "tianheluo"
__doc__ = ("把每樘门通向的两个房间（从哪个房间、到哪个房间）写进门的文字参数，门表里直接能看到「101 办公室 → 102 走廊」，不用一张张对平面图。\n"
           "可选写编号、名称或两者；没有房间的一侧写「室外」或你指定的文字；只写有变化的，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def room_text(number, name, fmt, empty):
    """fmt: 'both' / 'number' / 'name'；房间不存在（number 和 name 都是 None）时返回 empty。"""
    if number is None and name is None:
        return empty
    number = (number or "").strip()
    name = (name or "").strip()
    if fmt == "number":
        return number or name
    if fmt == "name":
        return name or number
    return (number + " " + name).strip()


def pair_text(a, b, sep):
    return a + sep + b


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "门两侧房间写入"
NONE = "（不写）"
FMTS = [("编号 + 名称", "both"), ("只写编号", "number"), ("只写名称", "name")]


def room_info(r):
    if r is None:
        return None, None
    p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    return r.Number, (p.AsString() if p is not None else "")


def main():
    doc = revit.doc
    doors = [d for d in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Doors).WhereElementIsNotElementType()
             if isinstance(d, DB.FamilyInstance)]
    if not doors:
        forms.alert("模型里没有门。", title=TITLE)
        return
    phases = list(doc.Phases)
    phase = phases[-1]
    if len(phases) > 1:
        pick = forms.CommandSwitchWindow.show([p.Name for p in phases], message="按哪个阶段找房间（一般选最后一个）")
        if not pick:
            return
        phase = [p for p in phases if p.Name == pick][0]
    names = set()
    for d in doors[:50]:
        for p in d.Parameters:
            if not p.IsReadOnly and p.StorageType == DB.StorageType.String:
                names.add(p.Definition.Name)
    names = sorted(names)
    if not names:
        forms.alert("门上没有可写的文字型实例参数，请先用「共享参数批量添加」给门加两个文字参数。", title=TITLE)
        return
    p_from = forms.SelectFromList.show([NONE] + names, title="「从」房间写到哪个参数", button_name="下一步")
    if not p_from:
        return
    p_to = forms.SelectFromList.show([NONE] + names, title="「到」房间写到哪个参数（可与上一个相同，写成「A → B」）", button_name="下一步")
    if not p_to or (p_from == NONE and p_to == NONE):
        return
    f = forms.CommandSwitchWindow.show([x[0] for x in FMTS], message="写什么")
    if not f:
        return
    fmt = [x[1] for x in FMTS if x[0] == f][0]
    empty = forms.ask_for_string(default="室外", prompt="没有房间的一侧写什么", title=TITLE)
    if empty is None:
        return
    plan, noroom = [], 0
    for d in doors:
        try:
            a = room_text(*(room_info(d.get_FromRoom(phase)) + (fmt, empty)))
            b = room_text(*(room_info(d.get_ToRoom(phase)) + (fmt, empty)))
        except Exception:
            continue
        if a == empty and b == empty:
            noroom += 1
        if p_from != NONE and p_from == p_to:
            vals = [(p_from, pair_text(a, b, " → "))]
        else:
            vals = [(n, v) for n, v in ((p_from, a), (p_to, b)) if n != NONE]
        for n, v in vals:
            p = d.LookupParameter(n)
            if p is not None and not p.IsReadOnly and p.StorageType == DB.StorageType.String and (p.AsString() or "") != v:
                plan.append((p, v))
    msg = "共 {} 樘门，要写入 {} 个参数值。".format(len(doors), len(plan))
    if noroom:
        msg += "\n其中 {} 樘门两侧都没找到房间（可能房间没放或门不在房间边界上）。".format(noroom)
    if not plan:
        forms.alert(msg + "\n没有需要改的。", title=TITLE)
        return
    if not forms.alert(msg + "\n\n现在写入吗？", title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for p, v in plan:
            try:
                p.Set(v)
                ok += 1
            except Exception:
                pass
    forms.alert("已写入 {} 个参数值。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
