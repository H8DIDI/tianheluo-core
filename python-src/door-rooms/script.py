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
    picked = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    did = set(thl_eid(d.Id) for d in doors)
    picked = [d for d in picked if d is not None and thl_eid(d.Id) in did]
    phases = list(doc.Phases)
    names = set()
    for d in doors[:50]:
        for p in d.Parameters:
            if not p.IsReadOnly and p.StorageType == DB.StorageType.String:
                names.add(p.Definition.Name)
    names = sorted(names)
    if not names:
        forms.alert("门上没有可写的文字型实例参数，请先用「共享参数批量添加」给门加两个文字参数。", title=TITLE)
        return
    every, chosen = "全部 %d 樘门" % len(doors), "选中的 %d 樘门" % len(picked)
    v = rk_ask("door-rooms", TITLE, "两个房间可以分开写到两个参数；选同一个参数就合写成「A → B」。", [
        ("scope", "处理哪些", "combo", chosen if picked else every, [chosen, every] if picked else [every]),
        ("phase", "按哪个阶段找房间", "combo", phases[-1].Name, [p.Name for p in phases]),
        ("from", "「从」房间写到", "combo", NONE, [NONE] + names),
        ("to", "「到」房间写到", "combo", NONE, [NONE] + names),
        ("fmt", "写什么", "combo", FMTS[0][0], [x[0] for x in FMTS]),
        ("sep", "合写时的分隔", "edit", " → ", [" → ", " / ", " - ", "；"]),
        ("empty", "没有房间的一侧写", "text", "室外"),
        ("keep", "参数里已经有内容的不改", "check", False)], None, "预览", fresh=("scope",))
    if v is None:
        return
    p_from, p_to, empty = v["from"], v["to"], v["empty"]
    if p_from == NONE and p_to == NONE:
        forms.alert("「从」和「到」至少选一个要写的参数。", title=TITLE)
        return
    phase = [p for p in phases if p.Name == v["phase"]][0]
    fmt = [x[1] for x in FMTS if x[0] == v["fmt"]][0]
    if picked and v["scope"] == chosen:
        doors = picked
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
            vals = [(p_from, pair_text(a, b, v["sep"]))]
        else:
            vals = [(n, v) for n, v in ((p_from, a), (p_to, b)) if n != NONE]
        for n, s in vals:
            p = d.LookupParameter(n)
            if p is not None and not p.IsReadOnly and p.StorageType == DB.StorageType.String and (p.AsString() or "") != s \
                    and not (v["keep"] and (p.AsString() or "").strip()):
                plan.append((p, s))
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
        for p, s in plan:
            try:
                p.Set(s)
                ok += 1
            except Exception:
                pass
    forms.alert("已写入 {} 个参数值。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
