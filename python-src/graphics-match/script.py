# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图形替换\n格式刷"
__author__ = "tianheluo"
__doc__ = ("像格式刷一样：点一个已经改过颜色、线型、填充或透明度的构件，把它在当前视图里的「替换视图中的图形」原样刷到其它构件上。\n"
           "先选中要刷的构件再运行（也可运行后框选），只影响当前视图；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def targets(source, ids):
    """去掉样板本身和重复，保持顺序。"""
    out = []
    for i in ids:
        if i != source and i not in out:
            out.append(i)
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
from pyrevit import revit, DB, forms
from Autodesk.Revit.UI.Selection import ObjectType

# @include _shared/compat.py

TITLE = "图形替换格式刷"


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    view = doc.ActiveView
    pre = [thl_eid(i) for i in uidoc.Selection.GetElementIds()]
    try:
        ref = uidoc.Selection.PickObject(ObjectType.Element, "点样板构件（Esc 取消）")
    except Exception:
        return
    src = thl_eid(ref.ElementId)
    ids = targets(src, pre)
    if not ids:
        try:
            refs = uidoc.Selection.PickObjects(ObjectType.Element, "框选要刷的构件，完成后点左上角「完成」")
        except Exception:
            return
        ids = targets(src, [thl_eid(r.ElementId) for r in refs])
    if not ids:
        return
    ov = view.GetElementOverrides(ref.ElementId)
    ok = 0
    with revit.Transaction(TITLE):
        for i in ids:
            try:
                view.SetElementOverrides(thl_make_eid(i), ov)
                ok += 1
            except Exception:
                pass
    forms.alert("已把样板的图形替换刷到 {} 个构件（仅当前视图）。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
