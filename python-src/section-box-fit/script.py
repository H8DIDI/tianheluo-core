# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "三维剖切框\n框住所选"
__author__ = "tianheluo"
__doc__ = ("选中构件后运行，在三维视图里把剖切框收到这些构件周围（可留边距），快速局部看节点、碰撞位置。\n"
           "当前是三维视图就直接改它；当前是平面/剖面时改用「{三维}」视图（没有就新建一个），并切换过去。\n"
           "一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def fit_box(boxes, margin, min_size=1.0):
    """boxes: [((x0,y0,z0),(x1,y1,z1))] → 外扩 margin 后的 (min, max)；每个方向至少 min_size（英尺）。"""
    if not boxes:
        return None
    lo = [min(b[0][i] for b in boxes) - margin for i in range(3)]
    hi = [max(b[1][i] for b in boxes) + margin for i in range(3)]
    for i in range(3):
        if hi[i] - lo[i] < min_size:
            c = (hi[i] + lo[i]) / 2.0
            lo[i], hi[i] = c - min_size / 2.0, c + min_size / 2.0
    return tuple(lo), tuple(hi)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "三维剖切框框住所选"


def default_3d(doc):
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not v.IsTemplate and not v.IsPerspective and v.Name in ("{3D}", "{三维}"):
            return v
    return None


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    boxes = []
    for e in elems:
        bb = e.get_BoundingBox(None) if e is not None else None
        if bb is not None:
            t = bb.Transform
            a, b = t.OfPoint(bb.Min), t.OfPoint(bb.Max)
            boxes.append(((min(a.X, b.X), min(a.Y, b.Y), min(a.Z, b.Z)), (max(a.X, b.X), max(a.Y, b.Y), max(a.Z, b.Z))))
    if not boxes:
        forms.alert("请先选中要查看的构件（在平面、剖面或三维里选都可以）。", title=TITLE)
        return
    s = forms.ask_for_string(default="500", prompt="剖切框外扩边距（毫米）", title=TITLE)
    if s is None:
        return
    try:
        margin = float(s or 0) / 304.8
    except ValueError:
        return
    lo, hi = fit_box(boxes, margin)
    view = doc.ActiveView
    with revit.Transaction(TITLE):
        if not isinstance(view, DB.View3D) or view.IsTemplate:
            view = default_3d(doc)
            if view is None:
                vft = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType)
                       if t.ViewFamily == DB.ViewFamily.ThreeDimensional][0]
                view = DB.View3D.CreateIsometric(doc, vft.Id)
        bb = DB.BoundingBoxXYZ()
        bb.Min = DB.XYZ(*lo)
        bb.Max = DB.XYZ(*hi)
        view.SetSectionBox(bb)
        if hasattr(view, "IsSectionBoxActive"):
            view.IsSectionBoxActive = True
    if uidoc.ActiveView.Id != view.Id:
        uidoc.ActiveView = view
    try:
        for uv in uidoc.GetOpenUIViews():
            if uv.ViewId == view.Id:
                uv.ZoomToFit()
    except Exception:
        pass


if __name__ == "__main__":
    main()
