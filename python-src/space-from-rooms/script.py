# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按链接房间\n建空间"
__author__ = "tianheluo"
__doc__ = ("机电模型里按链接的建筑模型房间自动创建「空间」，并把房间的名称、编号（以及你选的其他参数）写到空间上。\n"
           "已有空间的位置只更新参数不重复建；当前项目缺少对应标高的房间会跳过并列出。\n"
           "也可以选「只更新已有空间的参数」。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def match_level(elev, levels, tol=0.01):
    """elev: 房间所在标高高度；levels: [(id, 高度)]。返回高度相差 tol 以内的那个 id，没有返回 None。"""
    best, bd = None, None
    for i, z in levels:
        d = abs(z - elev)
        if d <= tol and (bd is None or d < bd):
            best, bd = i, d
    return best


def parse_map(text):
    """「部门>部门, 面积>备注」→ [(房间参数, 空间参数)]。"""
    out = []
    for part in (text or "").replace("，", ",").split(","):
        if ">" in part:
            a, b = part.split(">", 1)
            if a.strip() and b.strip():
                out.append((a.strip(), b.strip()))
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "按链接房间建空间"


def pstr(e, name):
    p = e.LookupParameter(name)
    if p is None or not p.HasValue:
        return None
    if p.StorageType == DB.StorageType.String:
        return p.AsString()
    return p.AsValueString()


def main():
    doc = revit.doc
    links = [l for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance) if l.GetLinkDocument() is not None]
    if not links:
        forms.alert("没有已载入的 Revit 链接。", title=TITLE)
        return
    lname = forms.SelectFromList.show(sorted(l.Name for l in links), title="从哪个链接取房间", button_name="下一步")
    if not lname:
        return
    link = [l for l in links if l.Name == lname][0]
    ldoc = link.GetLinkDocument()
    tf = link.GetTotalTransform()
    rooms = [r for r in DB.FilteredElementCollector(ldoc).OfCategory(DB.BuiltInCategory.OST_Rooms)
             .WhereElementIsNotElementType() if r.Area > 0 and r.Location is not None]
    if not rooms:
        forms.alert("链接里没有已放置的房间。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(["创建缺少的空间并更新参数", "只更新已有空间的参数"],
                                          message="链接里有 {} 个房间".format(len(rooms)))
    if not mode:
        return
    extra = forms.ask_for_string(default="", title=TITLE,
                                 prompt="除名称、编号外还要带过去的参数（房间参数>空间参数，逗号分隔，可留空），例如：部门>部门")
    if extra is None:
        return
    pmap = parse_map(extra)
    levels = [(l.Id, l.Elevation) for l in DB.FilteredElementCollector(doc).OfClass(DB.Level)]
    phase = doc.Phases[doc.Phases.Size - 1]
    created, updated, skipped = 0, 0, []
    with revit.Transaction(TITLE):
        for r in rooms:
            try:
                pt = tf.OfPoint(r.Location.Point)
                lv_link = ldoc.GetElement(r.LevelId)
                z = tf.OfPoint(DB.XYZ(0, 0, lv_link.Elevation)).Z if lv_link is not None else pt.Z
                lid = match_level(z, levels)
                if lid is None:
                    skipped.append("{} {}（当前项目缺对应标高）".format(r.Number, r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or ""))
                    continue
                sp = doc.GetSpaceAtPoint(DB.XYZ(pt.X, pt.Y, z + 0.5), phase)
                if sp is None:
                    if mode.startswith("只更新"):
                        continue
                    sp = doc.Create.NewSpace(doc.GetElement(lid), phase, DB.UV(pt.X, pt.Y))
                    created += 1
                else:
                    updated += 1
                rn = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString()
                sp.get_Parameter(DB.BuiltInParameter.ROOM_NAME).Set(rn or "")
                sp.get_Parameter(DB.BuiltInParameter.ROOM_NUMBER).Set(r.Number or "")
                for a, b in pmap:
                    v = pstr(r, a)
                    q = sp.LookupParameter(b)
                    if v is not None and q is not None and not q.IsReadOnly:
                        if q.StorageType == DB.StorageType.String:
                            q.Set(v)
                        else:
                            q.SetValueString(v)
            except Exception as ex:
                skipped.append("{}：{}".format(r.Number, ex))
    msg = "新建空间 {} 个，更新已有空间 {} 个。".format(created, updated)
    if skipped:
        msg += "\n\n跳过 {} 个：\n".format(len(skipped)) + "\n".join(skipped[:12])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
