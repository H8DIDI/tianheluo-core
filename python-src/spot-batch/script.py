# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "高程点坐标点\n批量标注"
__author__ = "tianheluo"
__doc__ = ("在平面里给一批构件自动放高程点或坐标点：楼板、屋顶、坡道、柱、基础、设备都行。\n"
           "点放在构件顶面中间，引线方向和长度自己定；已经标过的会跳过。\n"
           "还能给当前平面里的楼梯一次加上走向路径。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def lead(p, dx, dy, shelf):
    """引线拐点和文字端点（模型单位）：先斜出 (dx, dy)，再水平 shelf。"""
    s = shelf if dx >= 0 else -shelf
    return (p[0] + dx, p[1] + dy), (p[0] + dx + s, p[1] + dy)


def centroid(tris):
    """tris: [(p0, p1, p2)]。面积最大的三角形的重心，保证点落在面上。"""
    def area(t):
        (ax, ay, az), (bx, by, bz), (cx, cy, cz) = t
        ux, uy, uz, vx, vy, vz = bx - ax, by - ay, bz - az, cx - ax, cy - ay, cz - az
        return ((uy * vz - uz * vy) ** 2 + (uz * vx - ux * vz) ** 2 + (ux * vy - uy * vx) ** 2) ** 0.5
    t = max(tris, key=area)
    return tuple(sum(p[i] for p in t) / 3.0 for i in range(3))


# ============================================================
# Revit
# ============================================================
import os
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
TITLE = "高程点坐标点批量标注"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def solids(geo, tf=None):
    """(实体, 坐标变换, 是否来自族几何)"""
    for g in geo or []:
        if isinstance(g, DB.Solid):
            if g.Faces.Size:
                yield g, tf
        elif isinstance(g, DB.GeometryInstance):
            t = g.Transform if tf is None else tf.Multiply(g.Transform)
            for x in solids(g.GetSymbolGeometry(), t):
                yield x


def top(doc, e, view):
    """构件最高的朝上平面 → (Reference, 面上的点)。"""
    o = DB.Options()
    o.ComputeReferences = True
    o.View = view
    best = None
    for s, tf in solids(e.get_Geometry(o)):
        for f in s.Faces:
            if not isinstance(f, DB.PlanarFace) or f.Reference is None:
                continue
            n = f.FaceNormal if tf is None else tf.OfVector(f.FaceNormal)
            if n.Z < 0.2:
                continue
            m = f.Triangulate()
            tris = []
            for i in range(m.NumTriangles):
                t = m.get_Triangle(i)
                tris.append([(p.X, p.Y, p.Z) for p in (t.get_Vertex(0), t.get_Vertex(1), t.get_Vertex(2))])
            if not tris:
                continue
            c = DB.XYZ(*centroid(tris))
            c = c if tf is None else tf.OfPoint(c)
            k = (round(c.Z, 3), f.Area)
            if best is None or k > best[0]:
                best = (k, f.Reference, c, tf)
    if best is None:
        return None
    ref = best[1]
    if best[3] is not None:      # 族几何的参照要补上实例编号才能标注
        s = ref.ConvertToStableRepresentation(doc)
        if not s.startswith(e.UniqueId):
            ref = DB.Reference.ParseFromStableRepresentation(doc, "%s:0:INSTANCE:%s" % (e.UniqueId, s))
    return ref, best[2]


def do_spots(coord):
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    sel = [e for e in rk_sel(uidoc) if e.Category is not None]
    if not sel:
        by = {}
        for e in rk_elems(doc, view):
            by.setdefault(e.Category.Name, []).append(e)
        pick = rk_pick(sorted(by), lambda n: "%s（%d）" % (n, len(by[n])), "没有选中构件，按类别标当前视图里的", multi=True)
        if not pick:
            return
        sel = [e for n in pick for e in by[n]]
    st = DB.DimensionStyleType.SpotCoordinate if coord else DB.DimensionStyleType.SpotElevation
    types = sorted([t for t in DB.FilteredElementCollector(doc).OfClass(DB.SpotDimensionType) if t.StyleType == st], key=lambda t: natural_key(rk_name(t)))
    names = [rk_name(t) for t in types]
    if not names:
        forms.alert("项目里没有%s样式。" % ("坐标点" if coord else "高程点"), title=TITLE)
        return
    c = rk_load("spot-batch", {})
    r = rk_form(TITLE, "引线长度按图纸上的毫米算；都填 0 就不带引线。",
                [("typ", "样式", "combo", names[0], names), ("dx", "引线向右（负数向左）", "text", c.get("dx", "5")), ("dy", "引线向上（负数向下）", "text", c.get("dy", "5")),
                 ("sh", "水平段长度", "text", c.get("sh", "3")), ("skip", "已经标过的跳过", "check", True)], ok="标注 %d 个构件" % len(sel))
    if not r:
        return
    v = [rk_num(r[k], n) for k, n in (("dx", "引线向右"), ("dy", "引线向上"), ("sh", "水平段长度"))]
    if None in v:
        return
    rk_save("spot-batch", r)
    f = view.Scale / RK_FT
    has = set()
    if r["skip"]:
        for s in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.SpotDimension):
            if s.DimensionType.StyleType == st:
                has.update(thl_eid(x.ElementId) for x in s.References)
    todo = [e for e in sel if thl_eid(e.Id) not in has]
    typ = types[names.index(r["typ"])]
    leader = bool(v[0] or v[1])

    def go(e):
        got = top(doc, e, view)
        if got is None:
            return "没有朝上的平面"
        ref, p = got
        a, b = lead((p.X, p.Y), v[0] * f, v[1] * f, v[2] * f)
        fn = doc.Create.NewSpotCoordinate if coord else doc.Create.NewSpotElevation
        s = fn(view, ref, p, DB.XYZ(a[0], a[1], p.Z), DB.XYZ(b[0], b[1], p.Z), p, leader)
        if s is None:
            return "Revit 没有生成标注"
        if s.GetTypeId() != typ.Id:
            s.ChangeTypeId(typ.Id)
    done, bad = rk_each(doc, TITLE, todo, go, lambda e: "%s %s" % (rk_type_name(e), thl_eid(e.Id)))
    n = len(sel) - len(todo)
    rk_report(TITLE, "标了 %d 个。%s" % (len(done), "跳过已经标过的 %d 个。" % n if n else ""), bad, "Ctrl+Z 可撤销。")


def do_stairs():
    doc = revit.doc
    view = doc.ActiveView
    A = DB.Architecture
    has = set()
    for p in DB.FilteredElementCollector(doc, view.Id).OfClass(A.StairsPath):
        has.add(thl_eid(p.StairsId.HostElementId))
    st = [s for s in DB.FilteredElementCollector(doc, view.Id).OfClass(A.Stairs) if thl_eid(s.Id) not in has]
    types = sorted(DB.FilteredElementCollector(doc).OfClass(A.StairsPathType), key=lambda t: natural_key(rk_name(t)))
    if not st or not types:
        forms.alert("当前平面里没有缺路径标注的楼梯。" if types else "项目里没有楼梯路径样式。", title=TITLE)
        return
    t = types[0] if len(types) == 1 else rk_pick(types, rk_name, "给 %d 部楼梯加路径，选样式" % len(st))
    if t is None:
        return

    def go(s):
        if A.StairsPath.Create(doc, DB.LinkElementId(s.Id), t.Id, view.Id) is None:
            return "Revit 没有生成路径"
    done, bad = rk_each(doc, "楼梯路径", st, go, lambda s: "楼梯 %s" % thl_eid(s.Id))
    rk_report(TITLE, "给 %d 部楼梯加了路径。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.ActiveView.ViewType not in PLANS:
        forms.alert("请在平面视图里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("批量标高程点", lambda: do_spots(False)), ("批量标坐标点", lambda: do_spots(True)), ("楼梯走向路径", do_stairs)])


if __name__ == "__main__":
    main()
