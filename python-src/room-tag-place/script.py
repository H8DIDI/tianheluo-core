# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间标记\n归位"
__author__ = "tianheluo"
__doc__ = ("把当前平面里的房间标记统一摆到房间的同一位置：房间中心、房间定位点，或左上 / 右上 / 左下 / 右下角（离墙留边距）。\n"
           "顺手可以把房间的定位点也移到中心，避免标记跑出房间；只处理当前视图（或选中的房间标记）。\n"
           "移动前确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
MODES = ["房间中心", "房间定位点", "左上角", "右上角", "左下角", "右下角"]


def target_xy(mode, bb_min, bb_max, loc, margin):
    """bb_min/bb_max: 房间平面包围盒 (x,y)；loc: 房间定位点 (x,y)；margin: 角点内缩距离（英尺）。"""
    x0, y0 = bb_min
    x1, y1 = bb_max
    m = min(margin, (x1 - x0) / 2.0, (y1 - y0) / 2.0)
    if mode == "房间中心":
        return ((x0 + x1) / 2.0, (y0 + y1) / 2.0)
    if mode == "房间定位点":
        return loc
    return {"左上角": (x0 + m, y1 - m), "右上角": (x1 - m, y1 - m),
            "左下角": (x0 + m, y0 + m), "右下角": (x1 - m, y0 + m)}[mode]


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

TITLE = "房间标记归位"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    tags = [e for e in sel if isinstance(e, DB.Architecture.RoomTag)]
    if not tags:
        tags = list(DB.FilteredElementCollector(doc, view.Id).OfClass(DB.SpatialElementTag)
                    .WhereElementIsNotElementType())
        tags = [t for t in tags if isinstance(t, DB.Architecture.RoomTag)]
    if not tags:
        forms.alert("当前视图没有房间标记。", title=TITLE)
        return
    c = rk_ask("room-tag-place", TITLE, "整理 %d 个房间标记。异形房间算出来的位置在房间外时，会放到房间定位点。" % len(tags), [
        ("mode", "摆到哪里", "combo", MODES[0], MODES), ("margin", "放角上时离边界（毫米）", "text", "600"),
        ("dx", "再往右挪（毫米，可负）", "text", "0"), ("dy", "再往上挪（毫米，可负）", "text", "0"),
        ("leader", "去掉引线", "check", True), ("loc", "放房间中心时，把房间定位点也移过去", "check", False)],
        {"margin": (0, 100000), "dx": (-100000, 100000), "dy": (-100000, 100000)}, "下一步")
    if c is None:
        return
    mode = c["mode"]
    margin_mm = c["margin"] if mode.endswith("角") else 0.0
    move_loc = mode == "房间中心" and c["loc"]
    plan = []
    for t in tags:
        try:
            room = t.Room
            if room is None or room.Area <= 0:
                continue
            bb = room.get_BoundingBox(view) or room.get_BoundingBox(None)
            lp = room.Location.Point
            tx, ty = target_xy(mode, (bb.Min.X, bb.Min.Y), (bb.Max.X, bb.Max.Y), (lp.X, lp.Y), margin_mm / 304.8)
            tx, ty = tx + c["dx"] / RK_FT, ty + c["dy"] / RK_FT
            cur = t.TagHeadPosition
            pt = DB.XYZ(tx, ty, cur.Z)
            if not room.IsPointInRoom(DB.XYZ(tx, ty, lp.Z)) and mode != "房间定位点":
                pt = DB.XYZ(lp.X, lp.Y, cur.Z)       # 异形房间中心在外面时退回定位点
            plan.append((t, room, pt))
        except Exception:
            continue
    if not plan:
        forms.alert("没有可移动的标记（房间未放置或面积为 0）。", title=TITLE)
        return
    if not forms.alert("将移动 {} 个房间标记到「{}」。继续吗？".format(len(plan), mode), title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, 0
    with revit.Transaction(TITLE):
        for t, room, pt in plan:
            try:
                if move_loc:
                    lp = room.Location.Point
                    if room.IsPointInRoom(DB.XYZ(pt.X, pt.Y, lp.Z)):
                        room.Location.Move(DB.XYZ(pt.X - lp.X, pt.Y - lp.Y, 0))
                if c["leader"]:
                    t.HasLeader = False
                cur = t.TagHeadPosition
                DB.ElementTransformUtils.MoveElement(doc, t.Id, DB.XYZ(pt.X - cur.X, pt.Y - cur.Y, 0))
                ok += 1
            except Exception:
                bad += 1
    forms.alert("已归位 {} 个标记{}。".format(ok, "，失败 {} 个".format(bad) if bad else ""), title=TITLE)


if __name__ == "__main__":
    main()
