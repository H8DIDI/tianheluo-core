# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "尺寸文字\n复制"
__author__ = "tianheluo"
__doc__ = ("把一个尺寸标注上手填的前缀、后缀、上方文字、下方文字或替换文字，复制到其它尺寸上，例如统一加「(净)」「EQ」「±0.000」。\n"
           "先选中要改的尺寸再运行（也可运行后再框选），点一个尺寸当样板，勾选要复制哪几项；连续尺寸的每一段都会改；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
FIELDS = [("前缀", "Prefix"), ("后缀", "Suffix"), ("上方文字", "Above"), ("下方文字", "Below"), ("替换文字", "ValueOverride")]


def pick_values(src, labels):
    """src={属性名: 文字或None}；labels=要复制的中文项。返回 {属性名: 文字}（None 当空串）。"""
    out = {}
    for label, attr in FIELDS:
        if label in labels:
            out[attr] = src.get(attr) or ""
    return out


def describe(values):
    names = dict((a, l) for l, a in FIELDS)
    parts = []
    for label, attr in FIELDS:
        if attr in values:
            parts.append("{}「{}」".format(names[attr], values[attr]) if values[attr] else "{}（清空）".format(names[attr]))
    return "，".join(parts)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
from pyrevit import revit, DB, forms
from Autodesk.Revit.UI.Selection import ObjectType

# @include _shared/compat.py

TITLE = "尺寸文字复制"


def texts(obj):
    d = {}
    for label, attr in FIELDS:
        try:
            d[attr] = getattr(obj, attr)
        except Exception:
            d[attr] = None
    return d


def apply(obj, values):
    n = 0
    for attr, v in values.items():
        try:
            if (getattr(obj, attr) or "") != v:
                setattr(obj, attr, v)
                n += 1
        except Exception:
            pass
    return n


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    targets = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    targets = [d for d in targets if isinstance(d, DB.Dimension)]
    try:
        ref = uidoc.Selection.PickObject(ObjectType.Element, "点一个尺寸当样板（Esc 取消）")
    except Exception:
        return
    src = doc.GetElement(ref.ElementId)
    if not isinstance(src, DB.Dimension):
        forms.alert("点的不是尺寸标注。", title=TITLE)
        return
    if not targets:
        try:
            refs = uidoc.Selection.PickObjects(ObjectType.Element, "框选要改的尺寸，完成后点左上角「完成」")
        except Exception:
            return
        targets = [doc.GetElement(r.ElementId) for r in refs]
        targets = [d for d in targets if isinstance(d, DB.Dimension)]
    targets = [d for d in targets if thl_eid(d.Id) != thl_eid(src.Id)]
    if not targets:
        forms.alert("没有选到要改的尺寸。", title=TITLE)
        return
    base = src.Segments[0] if src.Segments.Size > 0 else src
    labels = forms.SelectFromList.show([l for l, a in FIELDS], title="复制哪几项", multiselect=True, button_name="复制")
    if not labels:
        return
    values = pick_values(texts(base), labels)
    if not forms.alert("把 {} 复制到 {} 个尺寸？".format(describe(values), len(targets)), title=TITLE, yes=True, no=True):
        return
    n = 0
    with revit.Transaction(TITLE):
        for d in targets:
            if d.Segments.Size > 0:
                for s in d.Segments:
                    n += apply(s, values)
            else:
                n += apply(d, values)
    forms.alert("已改 {} 处尺寸文字。".format(n), title=TITLE)


if __name__ == "__main__":
    main()
