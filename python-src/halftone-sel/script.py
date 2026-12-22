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
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "所选构件半色调透明"
MODES = ["半色调", "取消半色调", "设透明度", "半色调 + 透明度", "恢复（取消半色调、透明度归零）"]


def main():
    doc = revit.doc
    view = doc.ActiveView
    ids = list(revit.uidoc.Selection.GetElementIds())
    if not ids:
        forms.alert("请先选中构件。", title=TITLE)
        return
    m = forms.CommandSwitchWindow.show(MODES, message="选中 {} 个构件".format(len(ids)))
    if not m:
        return
    half, tr = None, None
    if m == "半色调":
        half = True
    elif m == "取消半色调":
        half = False
    elif m.startswith("恢复"):
        half, tr = False, 0
    if "透明度" in m and not m.startswith("恢复"):
        tr = parse_percent(forms.ask_for_string(default="50", prompt="表面透明度 0–100", title=TITLE))
        if tr is None:
            return
        if m.startswith("半色调"):
            half = True
    ok = 0
    with revit.Transaction(TITLE):
        for i in ids:
            try:
                ov = view.GetElementOverrides(i)
                if half is not None:
                    ov.SetHalftone(half)
                if tr is not None:
                    ov.SetSurfaceTransparency(tr)
                view.SetElementOverrides(i, ov)
                ok += 1
            except Exception:
                pass
    forms.alert("已处理 {} 个构件（仅当前视图）。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
