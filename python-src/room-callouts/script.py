# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间放大\n平面批量建"
__author__ = "tianheluo"
__doc__ = ("在楼层平面里给选中的房间（不选就从列表勾选）各建一个详图索引放大平面，范围按房间外框四周外扩，视图名自动起成「101 卫生间-放大平面」。卫生间、楼梯间、机房大样一次建好。\n"
           "可设外扩距离、比例和视图样板；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def callout_box(minx, miny, maxx, maxy, offset):
    return minx - offset, miny - offset, maxx + offset, maxy + offset


def unique_name(base, taken):
    name = base
    i = 2
    while name in taken:
        name = "{}({})".format(base, i)
        i += 1
    taken.add(name)
    return name


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "房间放大平面批量建"


def room_label(r):
    p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    return "{} {}".format(r.Number or "", p.AsString() if p is not None else "").strip()


def main():
    doc = revit.doc
    plan = doc.ActiveView
    if plan.ViewType != DB.ViewType.FloorPlan:
        forms.alert("请在楼层平面里运行。", title=TITLE)
        return
    rooms = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    rooms = [r for r in rooms if isinstance(r, DB.SpatialElement) and r.Area > 0]
    if not rooms:
        allr = [r for r in DB.FilteredElementCollector(doc, plan.Id).OfCategory(DB.BuiltInCategory.OST_Rooms) if r.Area > 0]
        if not allr:
            forms.alert("当前平面里没有已放置的房间。", title=TITLE)
            return
        labels = sorted(set(room_label(r) for r in allr))
        picked = forms.SelectFromList.show(labels, title="勾选要出放大平面的房间", multiselect=True, button_name="下一步")
        if not picked:
            return
        rooms = [r for r in allr if room_label(r) in picked]
    s = forms.ask_for_string(default="500", prompt="四周外扩（毫米）", title=TITLE)
    try:
        off = float(s) / 304.8
    except Exception:
        return
    s = forms.ask_for_string(default="50", prompt="放大平面比例 1:", title=TITLE)
    try:
        scale = int(s)
    except Exception:
        return
    tpls = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan) if v.IsTemplate]
    tpl = None
    if tpls:
        tn = forms.SelectFromList.show(["（不套样板）"] + sorted(v.Name for v in tpls), title="套用视图样板", button_name="生成")
        if not tn:
            return
        tpl = ([v for v in tpls if v.Name == tn] or [None])[0]
    taken = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    z = plan.GenLevel.Elevation if plan.GenLevel is not None else 0.0
    made, bad = 0, []
    with revit.Transaction(TITLE):
        for r in rooms:
            bb = r.get_BoundingBox(None)
            if bb is None:
                bad.append(room_label(r))
                continue
            x0, y0, x1, y1 = callout_box(bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y, off)
            try:
                v = DB.ViewSection.CreateCallout(doc, plan.Id, plan.GetTypeId(), DB.XYZ(x0, y0, z), DB.XYZ(x1, y1, z))
            except Exception:
                bad.append(room_label(r))
                continue
            try:
                v.Name = unique_name("{}-放大平面".format(room_label(r)), taken)
                v.Scale = scale
                if tpl is not None:
                    v.ViewTemplateId = tpl.Id
            except Exception:
                pass
            made += 1
    msg = "已建 {} 个放大平面。".format(made)
    if bad:
        msg += "\n没建成的房间：" + "、".join(bad[:20])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
