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
    lnames = sorted(l.Name for l in links)
    modes = ["创建缺少的空间并更新参数", "只创建缺少的，不动已有空间", "只更新已有空间的参数"]
    phases = list(doc.Phases)
    c = rk_ask("space-from-rooms", TITLE, "参数对应一行一条，写成「房间参数>空间参数」，例如 部门>部门；名称和编号总会带过去。", [
        ("link", "从哪个链接取房间", "combo", lnames[0], lnames),
        ("mode", "做什么", "combo", modes[0], modes),
        ("phase", "建在哪个阶段", "combo", phases[-1].Name, [p.Name for p in phases]),
        ("pre", "空间编号前缀", "text", ""),
        ("amin", "小于这个面积的房间跳过 m²", "text", "0"),
        ("skip", "名称含这些字的跳过", "text", ""),
        ("map", "其他参数对应", "memo", "")], {"amin": (0, 100000)}, "生成")
    if c is None:
        return
    lname, mode = c["link"], modes.index(c["mode"])
    link = [l for l in links if l.Name == lname][0]
    ldoc = link.GetLinkDocument()
    tf = link.GetTotalTransform()
    rooms = [r for r in DB.FilteredElementCollector(ldoc).OfCategory(DB.BuiltInCategory.OST_Rooms)
             .WhereElementIsNotElementType() if r.Area > 0 and r.Location is not None and r.Area * 0.09290304 >= c["amin"]]
    bad = [k.strip() for k in c["skip"].replace("，", ",").split(",") if k.strip()]
    rooms = [r for r in rooms if not any(k in (r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or "") for k in bad)]
    if not rooms:
        forms.alert("链接里没有符合条件的已放置房间。", title=TITLE)
        return
    pmap = parse_map(c["map"].replace("\r", "").replace("\n", ","))
    levels = [(l.Id, l.Elevation) for l in DB.FilteredElementCollector(doc).OfClass(DB.Level)]
    phase = [p for p in phases if p.Name == c["phase"]][0]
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
                    if mode == 2:
                        continue
                    sp = doc.Create.NewSpace(doc.GetElement(lid), phase, DB.UV(pt.X, pt.Y))
                    created += 1
                elif mode == 1:
                    continue
                else:
                    updated += 1
                rn = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString()
                sp.get_Parameter(DB.BuiltInParameter.ROOM_NAME).Set(rn or "")
                sp.get_Parameter(DB.BuiltInParameter.ROOM_NUMBER).Set(c["pre"] + (r.Number or ""))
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
