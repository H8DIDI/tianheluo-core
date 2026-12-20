# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "风口\n贴吊顶"
__author__ = "tianheluo"
__doc__ = ("把风口（风道末端）的标高批量对齐到它正上方吊顶的底面，吊顶在本模型或链接的建筑模型里都行；吊顶改了高度后再跑一次就跟上。\n"
           "先选中风口则只处理所选，否则处理当前视图里的全部风口；按吊顶外包框判断位置，先预览找不到吊顶或对不上的，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def choose_ceiling(pt, ceilings, max_dz):
    """pt=(x,y,z)；ceilings=[(key,minx,miny,maxx,maxy,z)]，单位一致。
    返回 (key, z, note)；找不到时 key 为 None，note 是原因。
    只认平面外包框包含该点、且高差不超过 max_dz 的吊顶；有几个不同高度时取离风口最近的并注明。"""
    x, y, z = pt
    hits = []
    for c in ceilings:
        key, x0, y0, x1, y1, cz = c
        if x0 <= x <= x1 and y0 <= y <= y1 and abs(cz - z) <= max_dz:
            hits.append(c)
    if not hits:
        return None, None, "上下 {:.1f} m 内找不到吊顶".format(max_dz * 0.3048)
    hits.sort(key=lambda c: abs(c[5] - z))
    heights = set(round(c[5], 3) for c in hits)
    note = "" if len(heights) == 1 else "重叠 {} 个不同高度的吊顶，取最近的".format(len(heights))
    return hits[0][0], hits[0][5], note


def box_xy(corners):
    """一组 (x,y) 角点 → (minx,miny,maxx,maxy)。"""
    xs = [c[0] for c in corners]
    ys = [c[1] for c in corners]
    return min(xs), min(ys), max(xs), max(ys)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "风口贴吊顶"
MAX_DZ = 3.0 / 0.3048     # 上下 3 米内找吊顶
TOL = 0.5 / 304.8         # 已对齐（0.5 mm 内）的跳过


def ceiling_items(cdoc, tf, tag):
    out = []
    for c in DB.FilteredElementCollector(cdoc).OfCategory(DB.BuiltInCategory.OST_Ceilings).WhereElementIsNotElementType():
        bb = c.get_BoundingBox(None)
        lv = cdoc.GetElement(c.LevelId)
        p = c.get_Parameter(DB.BuiltInParameter.CEILING_HEIGHTABOVELEVEL_PARAM)
        if bb is None or lv is None or p is None:
            continue
        z = lv.Elevation + p.AsDouble()
        pts = []
        for xx in (bb.Min.X, bb.Max.X):
            for yy in (bb.Min.Y, bb.Max.Y):
                q = DB.XYZ(xx, yy, z)
                if tf is not None:
                    q = tf.OfPoint(q)
                pts.append((q.X, q.Y, q.Z))
        x0, y0, x1, y1 = box_xy(pts)
        out.append(("{}:{}".format(tag, thl_eid(c.Id)), x0, y0, x1, y1, pts[0][2]))
    return out


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    terms = [e for e in sel if e is not None and thl_bic(e.Category) == DB.BuiltInCategory.OST_DuctTerminal]
    if not terms:
        terms = list(DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(DB.BuiltInCategory.OST_DuctTerminal).WhereElementIsNotElementType())
    terms = [t for t in terms if isinstance(t, DB.FamilyInstance) and isinstance(t.Location, DB.LocationPoint)]
    if not terms:
        forms.alert("当前视图里没有风口（风道末端）。", title=TITLE)
        return
    ceilings = ceiling_items(doc, None, "本模型")
    for link in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
        ldoc = link.GetLinkDocument()
        if ldoc is not None:
            ceilings += ceiling_items(ldoc, link.GetTotalTransform(), ldoc.Title)
    if not ceilings:
        forms.alert("本模型和已载入的链接里都没有吊顶。", title=TITLE)
        return
    plan, bad, same = [], [], 0
    for t in terms:
        lp = t.Location.Point
        key, cz, note = choose_ceiling((lp.X, lp.Y, lp.Z), ceilings, MAX_DZ)
        if key is None:
            bad.append("{}  {}".format(thl_eid(t.Id), note))
            continue
        p = t.get_Parameter(DB.BuiltInParameter.INSTANCE_ELEVATION_PARAM)
        lv = doc.GetElement(t.LevelId)
        if p is None or p.IsReadOnly or lv is None:
            bad.append("{}  基于面放置或没有标高参数，改不了".format(thl_eid(t.Id)))
            continue
        target = cz - lv.Elevation
        if abs(target - p.AsDouble()) < TOL:
            same += 1
            continue
        plan.append((t, p, target))
        if note:
            bad.append("{}  {}".format(thl_eid(t.Id), note))
    msg = "共 {} 个风口：要调整 {} 个，已贴合 {} 个。".format(len(terms), len(plan), same)
    if bad:
        msg += "\n\n需要留意的（构件 ID）：\n" + "\n".join(bad[:30]) + ("\n……" if len(bad) > 30 else "")
    if not plan:
        forms.alert(msg, title=TITLE)
        return
    if not forms.alert(msg + "\n\n现在调整吗？", title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for t, p, target in plan:
            try:
                p.Set(target)
                ok += 1
            except Exception:
                pass
    forms.alert("已调整 {} 个风口的标高。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
