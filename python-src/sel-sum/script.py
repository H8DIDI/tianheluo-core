# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "选中构件\n长度面积合计"
__author__ = "tianheluo"
__doc__ = ("选中一批构件后运行，立刻看到按类别分组的数量、总长度（m）、总面积（m²）和总体积（m³），不用建明细表。\n"
           "管道、风管、桥架、梁、墙按长度；墙、楼板、屋顶按面积；有体积的构件按体积。结果可复制，只读，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def add(acc, cat, n, length, area, vol):
    a = acc.setdefault(cat, [0, 0.0, 0.0, 0.0])
    a[0] += n
    a[1] += length
    a[2] += area
    a[3] += vol


def report(acc):
    lines = []
    tot = [0, 0.0, 0.0, 0.0]
    for cat in sorted(acc, key=lambda c: -acc[c][0]):
        n, l, ar, v = acc[cat]
        for i, x in enumerate((n, l, ar, v)):
            tot[i] += x
        parts = ["{} 个".format(n)]
        if l > 1e-9:
            parts.append("长 {:.2f} m".format(l))
        if ar > 1e-9:
            parts.append("面积 {:.2f} m²".format(ar))
        if v > 1e-9:
            parts.append("体积 {:.3f} m³".format(v))
        lines.append("{}：{}".format(cat, "，".join(parts)))
    return lines, tot


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "选中构件长度面积合计"
FT = 0.3048


def dbl(e, name):
    b = getattr(DB.BuiltInParameter, name, None)
    p = e.get_Parameter(b) if b is not None else None
    return p.AsDouble() if p is not None and p.HasValue else 0.0


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    elems = [e for e in elems if e is not None and e.Category is not None]
    if not elems:
        forms.alert("请先选中构件。", title=TITLE)
        return
    acc = {}
    for e in elems:
        l = dbl(e, "CURVE_ELEM_LENGTH") or dbl(e, "INSTANCE_LENGTH_PARAM")
        add(acc, e.Category.Name, 1, l * FT, dbl(e, "HOST_AREA_COMPUTED") * FT * FT, dbl(e, "HOST_VOLUME_COMPUTED") * FT ** 3)
    lines, tot = report(acc)
    forms.alert("共 {} 个构件：\n{}".format(tot[0], "\n".join(lines)), title=TITLE,
                sub_msg="合计：长 {:.2f} m，面积 {:.2f} m²，体积 {:.3f} m³".format(tot[1], tot[2], tot[3]))


if __name__ == "__main__":
    main()
