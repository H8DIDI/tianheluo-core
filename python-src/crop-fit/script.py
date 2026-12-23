# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "裁剪框\n贴合构件"
__author__ = "tianheluo"
__doc__ = ("把平面 / 天花板 / 结构平面视图的裁剪框收到视图里模型构件的外轮廓，再留一圈边距（默认 1000 mm）。\n"
           "可处理当前视图，或在列表里勾选多张平面一次处理；可选只按某些类别（如墙、柱）计算范围，避免远处的零散构件把框撑大。\n"
           "会打开「裁剪视图」；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def union_box(boxes):
    """boxes: [((x0,y0),(x1,y1))] → ((minx,miny),(maxx,maxy))；空列表返回 None。"""
    if not boxes:
        return None
    xs0 = min(b[0][0] for b in boxes)
    ys0 = min(b[0][1] for b in boxes)
    xs1 = max(b[1][0] for b in boxes)
    ys1 = max(b[1][1] for b in boxes)
    return ((xs0, ys0), (xs1, ys1))


def trim_outliers(boxes, keep=0.98):
    """按中心点去掉最远的 2% 构件（远处的孤立点、测量点等），构件少于 50 个时不剔除。"""
    if len(boxes) < 50:
        return boxes
    cx = sorted((b[0][0] + b[1][0]) / 2.0 for b in boxes)
    cy = sorted((b[0][1] + b[1][1]) / 2.0 for b in boxes)
    n = len(boxes)
    lo, hi = int(n * (1 - keep) / 2), int(n * (1 + keep) / 2) - 1
    x0, x1, y0, y1 = cx[lo], cx[hi], cy[lo], cy[hi]
    return [b for b in boxes if x0 <= (b[0][0] + b[1][0]) / 2.0 <= x1 and y0 <= (b[0][1] + b[1][1]) / 2.0 <= y1]


def grow(box, margin):
    (x0, y0), (x1, y1) = box
    return ((x0 - margin, y0 - margin), (x1 + margin, y1 + margin))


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

TITLE = "裁剪框贴合构件"
PLAN_TYPES = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def view_boxes(doc, view, cats):
    inv = view.CropBox.Transform.Inverse
    out = []
    for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType():
        c = e.Category
        if c is None or c.CategoryType != DB.CategoryType.Model:
            continue
        if cats and c.Name not in cats:
            continue
        bb = e.get_BoundingBox(view)
        if bb is None:
            continue
        a, b = inv.OfPoint(bb.Min), inv.OfPoint(bb.Max)
        out.append(((min(a.X, b.X), min(a.Y, b.Y)), (max(a.X, b.X), max(a.Y, b.Y))))
    return out


def main():
    doc = revit.doc
    views = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan)
             if not v.IsTemplate and v.ViewType in PLAN_TYPES]
    av = doc.ActiveView
    if av.ViewType in PLAN_TYPES and forms.alert("只处理当前视图「{}」吗？".format(av.Name), title=TITLE,
                                                 yes=True, no=True, sub_msg="选「否」可以勾选多张平面"):
        targets = [av]
    else:
        names = sorted(v.Name for v in views)
        picked = forms.SelectFromList.show(names, title="勾选要处理的平面视图", multiselect=True, button_name="下一步")
        if not picked:
            return
        targets = [v for v in views if v.Name in picked]
    v = rk_ask("crop-fit", TITLE, "按构件范围调整 %d 个视图的裁剪框。边距按模型尺寸填，单位毫米。" % len(targets), [
        ("l", "左边留", "text", "1000"), ("r", "右边留", "text", "1000"), ("t", "上边留", "text", "1000"), ("b", "下边留", "text", "1000"),
        ("cats", "只按部分类别计算范围（下一步勾选，避免零散构件把框撑大）", "check", False),
        ("trim", "忽略离得很远的零散构件", "check", True), ("show", "显示裁剪框", "check", True)],
        dict((k, (-100000, 1000000)) for k in "lrtb"))
    if v is None:
        return
    cats = None
    if v["cats"]:
        allc = sorted(set(e.Category.Name for e in DB.FilteredElementCollector(doc, targets[0].Id).WhereElementIsNotElementType()
                          if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model))
        cats = forms.SelectFromList.show(allc, title="按哪些类别计算范围", multiselect=True, button_name="确定")
        if not cats:
            return
        cats = set(cats)
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for w in targets:
            try:
                was = w.CropBoxActive
                w.CropBoxActive = False          # 先关掉裁剪，框外的构件也能算进来
                doc.Regenerate()
                bs = view_boxes(doc, w, cats)
                box = union_box(trim_outliers(bs) if v["trim"] else bs)
                if box is None:
                    w.CropBoxActive = was
                    bad.append("{}：视图里没有可计算范围的构件".format(w.Name))
                    continue
                (x0, y0), (x1, y1) = box
                x0, x1, y0, y1 = x0 - v["l"] / RK_FT, x1 + v["r"] / RK_FT, y0 - v["b"] / RK_FT, y1 + v["t"] / RK_FT
                if x1 <= x0 or y1 <= y0:
                    w.CropBoxActive = was
                    bad.append("{}：边距是负数，裁剪框变没了".format(w.Name))
                    continue
                cb = w.CropBox
                nb = DB.BoundingBoxXYZ()
                nb.Transform = cb.Transform
                nb.Min = DB.XYZ(x0, y0, cb.Min.Z)
                nb.Max = DB.XYZ(x1, y1, cb.Max.Z)
                w.CropBox = nb
                w.CropBoxActive = True
                w.CropBoxVisible = v["show"]
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(w.Name, ex))
    msg = "已调整 {} 个视图的裁剪框。".format(ok)
    if bad:
        msg += "\n失败 {} 个（视图样板锁定了裁剪？）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
