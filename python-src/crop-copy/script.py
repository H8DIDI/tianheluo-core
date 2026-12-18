# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "裁剪区域\n复制到视图"
__author__ = "tianheluo"
__doc__ = ("把当前平面视图的裁剪区域（矩形或异形）原样复制到其他平面视图，让各层、各专业平面范围一致，排图时位置对齐。\n"
           "可同时复制注释裁剪的偏移；目标视图的裁剪会被打开。只处理与源视图方向相同的平面。\n"
           "一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def same_direction(d1, d2, tol=1e-6):
    """两个视图方向向量 (x,y,z) 是否相同。"""
    return all(abs(a - b) < tol for a, b in zip(d1, d2))


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "裁剪区域复制到视图"
PLAN_TYPES = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def vec(v):
    return (v.X, v.Y, v.Z)


def main():
    doc = revit.doc
    src = doc.ActiveView
    if src.ViewType not in PLAN_TYPES or not src.CropBoxActive:
        forms.alert("请在一个已打开「裁剪视图」的平面视图里运行（它就是源视图）。", title=TITLE)
        return
    mgr = src.GetCropRegionShapeManager()
    loops = list(mgr.GetCropShape())
    if not loops:
        forms.alert("读不到源视图的裁剪区域。", title=TITLE)
        return
    shape = loops[0]
    ann = None
    try:
        if src.get_Parameter(DB.BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE).AsInteger() == 1:
            ann = (mgr.LeftAnnotationCropOffset, mgr.RightAnnotationCropOffset,
                   mgr.TopAnnotationCropOffset, mgr.BottomAnnotationCropOffset)
    except Exception:
        ann = None
    cands = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan)
             if not v.IsTemplate and v.Id != src.Id and v.ViewType in PLAN_TYPES
             and same_direction(vec(v.ViewDirection), vec(src.ViewDirection))]
    names = sorted(v.Name for v in cands)
    picked = forms.SelectFromList.show(names, title="把「{}」的裁剪区域复制到…".format(src.Name), multiselect=True,
                                       button_name="复制")
    if not picked:
        return
    targets = [v for v in cands if v.Name in picked]
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for v in targets:
            try:
                v.CropBoxActive = True
                m = v.GetCropRegionShapeManager()
                if mgr.ShapeSet or len(list(shape)) != 4:
                    m.SetCropShape(shape)
                else:
                    if m.ShapeSet:
                        m.RemoveCropRegionShape()
                    cb = src.CropBox
                    nb = v.CropBox
                    nb.Min = DB.XYZ(cb.Min.X, cb.Min.Y, nb.Min.Z)
                    nb.Max = DB.XYZ(cb.Max.X, cb.Max.Y, nb.Max.Z)
                    v.CropBox = nb
                if ann is not None:
                    v.get_Parameter(DB.BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE).Set(1)
                    m.LeftAnnotationCropOffset, m.RightAnnotationCropOffset = ann[0], ann[1]
                    m.TopAnnotationCropOffset, m.BottomAnnotationCropOffset = ann[2], ann[3]
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(v.Name, ex))
    msg = "已复制到 {} 个视图。".format(ok)
    if bad:
        msg += "\n失败 {} 个（视图样板锁定了裁剪？）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
