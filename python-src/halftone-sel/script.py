# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "所选构件\n半色调透明"
__author__ = "tianheluo"
__doc__ = ("把选中的构件在当前视图里设成半色调、调透明度，或者把这两项恢复，常用来把底图、链接、参考构件压淡。其它图形替换（颜色、线型）保留不动。\n"
           "先选中构件再运行；只影响当前视图，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_percent(text):
    """透明度输入 → 0–100 的整数；不是数字返回 None。"""
    try:
        v = int(round(float((text or "").strip().rstrip("%"))))
    except Exception:
        return None
    return max(0, min(100, v))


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

TITLE = "所选构件半色调透明"
HALF = ["不变", "设成半色调", "取消半色调"]


def main():
    doc = revit.doc
    view = doc.ActiveView
    ids = list(revit.uidoc.Selection.GetElementIds())
    if not ids:
        forms.alert("请先选中构件。", title=TITLE)
        return
    v = rk_ask("halftone-sel", TITLE, "选中 {} 个构件，只影响当前视图。透明度、线宽留空表示不改。".format(len(ids)), [
        ("half", "半色调", "combo", HALF[1], HALF),
        ("tr", "表面透明度 0–100", "edit", "", ["", "0", "25", "50", "75", "90"]),
        ("lw", "投影线宽 1–16", "edit", "", ["", "1", "2", "3", "5", "8"]),
        ("same", "同类型的其他构件也一起改（当前视图里）", "check", False),
        ("reset", "恢复：取消半色调、透明度归零（上面几项不管）", "check", False)], None, "应用", fresh=("same", "reset"))
    if v is None:
        return
    half = {HALF[1]: True, HALF[2]: False}.get(v["half"])
    tr, lw = None, None
    if v["tr"].strip():
        tr = parse_percent(v["tr"])
        if tr is None:
            forms.alert("透明度要填 0 到 100 的数字。", title=TITLE)
            return
    if v["lw"].strip():
        if not v["lw"].strip().isdigit() or not 1 <= int(v["lw"]) <= 16:
            forms.alert("线宽要填 1 到 16 的整数。", title=TITLE)
            return
        lw = int(v["lw"])
    if v["reset"]:
        half, tr, lw = False, 0, None
    if v["same"]:
        ts = set(thl_eid(doc.GetElement(i).GetTypeId()) for i in ids)
        have = set(thl_eid(i) for i in ids)
        ids += [e.Id for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType()
                if thl_eid(e.GetTypeId()) > 0 and thl_eid(e.GetTypeId()) in ts and thl_eid(e.Id) not in have]
    ok = 0
    with revit.Transaction(TITLE):
        for i in ids:
            try:
                ov = view.GetElementOverrides(i)
                if half is not None:
                    ov.SetHalftone(half)
                if tr is not None:
                    ov.SetSurfaceTransparency(tr)
                if lw is not None:
                    ov.SetProjectionLineWeight(lw)
                view.SetElementOverrides(i, ov)
                ok += 1
            except Exception:
                pass
    forms.alert("已处理 {} 个构件（仅当前视图）。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
