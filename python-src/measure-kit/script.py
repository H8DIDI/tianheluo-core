# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "测量\n工具箱"
__author__ = "tianheluo"
__doc__ = ("三维里点两点就出斜长、水平、高差、坡度和角度；连续点能累计长度、算围合面积。\n"
           "量两个构件之间的最近净距、两个平行面的距离，看任意一点的坐标和标高。\n"
           "结果自动进剪贴板，历史也留着。不在模型里留任何东西。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math


def two_points(a, b):
    """两点（mm）→ 各种量。"""
    d = [b[i] - a[i] for i in range(3)]
    h = math.hypot(d[0], d[1])
    l = math.sqrt(h * h + d[2] * d[2])
    out = [("直线距离", "%.1f mm" % l), ("水平距离", "%.1f mm" % h), ("高差", "%+.1f mm" % d[2]), ("ΔX / ΔY", "%.1f / %.1f mm" % (d[0], d[1]))]
    if h > 0.1 and abs(d[2]) > 0.1:
        out += [("坡度", "%.2f%%（1:%.1f）" % (abs(d[2]) / h * 100, h / abs(d[2]))), ("倾角", "%.2f°" % math.degrees(math.atan2(abs(d[2]), h)))]
    return out


def path_len(ps):
    return sum(math.sqrt(sum((b[i] - a[i]) ** 2 for i in range(3))) for a, b in zip(ps, ps[1:]))


def area3(ps):
    """空间多边形面积（点大致共面）。"""
    s = [0.0, 0.0, 0.0]
    for a, b in zip(ps, ps[1:] + ps[:1]):
        s[0] += a[1] * b[2] - a[2] * b[1]
        s[1] += a[2] * b[0] - a[0] * b[2]
        s[2] += a[0] * b[1] - a[1] * b[0]
    return math.sqrt(sum(v * v for v in s)) / 2.0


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
from Autodesk.Revit.UI.Selection import ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "测量工具箱"
LOG = []


def mm(p):
    return (p.X * RK_FT, p.Y * RK_FT, p.Z * RK_FT)


def pt(msg):
    """平面里点任意位置；三维、剖面里没有工作平面，只能点在构件上。"""
    s = revit.uidoc.Selection
    if isinstance(revit.doc.ActiveView, (DB.ViewPlan, DB.ViewDrafting)):
        return s.PickPoint(msg)
    return s.PickObject(ObjectType.PointOnElement, msg).GlobalPoint


def show(head, rows):
    t = head + "\n" + "\n".join("%s：%s" % r for r in rows)
    LOG.append(t)
    rk_save("measure-kit", (rk_load("measure-kit", []) + [t])[-50:])
    WF.Clipboard.SetText(t)
    forms.alert(t + "\n\n（已复制到剪贴板）", title=TITLE)


def do_two():
    a = pt("点第一点")
    b = pt("点第二点")
    rows = two_points(mm(a), mm(b))
    if not isinstance(revit.doc.ActiveView, (DB.View3D, DB.ViewSection)):
        rows = [r for r in rows if r[0] in ("水平距离", "ΔX / ΔY")]      # 平面里点到的高度没有意义
    show("两点", rows)


def do_path():
    ps = []
    while True:
        try:
            ps.append(mm(pt("点第 %d 点（Esc 结束）%s" % (len(ps) + 1, "，累计 %.0f mm" % path_len(ps) if len(ps) > 1 else ""))))
        except OperationCanceledException:
            break
    if len(ps) < 2:
        return
    rows = [("点数", "%d" % len(ps)), ("累计长度", "%.1f mm" % path_len(ps))]
    if len(ps) > 2:
        rows += [("闭合周长", "%.1f mm" % path_len(ps + ps[:1])), ("围合面积", "%.3f m²" % (area3(ps) / 1e6))]
    show("连续测量", rows)


def solids(e):
    o = DB.Options()
    o.DetailLevel = DB.ViewDetailLevel.Fine
    out = []

    def walk(g):
        for x in g:
            if isinstance(x, DB.Solid) and x.Faces.Size:
                out.append(x)
            elif isinstance(x, DB.GeometryInstance):
                walk(x.GetInstanceGeometry())
    g = e.get_Geometry(o)
    if g is not None:
        walk(g)
    return out


def verts(ss):
    out = {}
    for s in ss:
        for ed in s.Edges:
            c = ed.AsCurve()
            for p in ed.Tessellate():
                out[(round(p.X, 5), round(p.Y, 5), round(p.Z, 5))] = p
            m = c.Evaluate(0.5, True)
            out[(round(m.X, 5), round(m.Y, 5), round(m.Z, 5))] = m
    return list(out.values())


def nearest(A, B):
    """A 的角点、边中点到 B 各面和各边的最近距离。"""
    best = None
    fs = [f for s in B for f in s.Faces]
    cs = [e.AsCurve() for s in B for e in s.Edges]
    for p in verts(A)[:2000]:
        for g in fs + cs:
            r = g.Project(p)
            if r is not None and (best is None or r.Distance < best[0]):
                best = (r.Distance, p, r.XYZPoint)
    return best


def do_near():
    s, doc = revit.uidoc.Selection, revit.doc
    es = rk_sel(revit.uidoc)
    if len(es) != 2:
        es = [doc.GetElement(s.PickObject(ObjectType.Element, m)) for m in ("点第一个构件", "点第二个构件")]
    A, B = solids(es[0]), solids(es[1])
    if not A or not B:
        forms.alert("有构件没有实体几何，量不了。", title=TITLE)
        return
    for x in A:
        for y in B:
            try:
                r = DB.BooleanOperationsUtils.ExecuteBooleanOperation(x, y, DB.BooleanOperationsType.Intersect)
                if r is not None and r.Volume > 1e-6:
                    show("两个构件", [("结果", "已经碰上了，相交 %.2f 升" % (r.Volume / 0.0353146667))])
                    return
            except Exception:
                pass
    b = min([x for x in (nearest(A, B), nearest(B, A)) if x is not None], key=lambda t: t[0])
    show("两个构件的净距", [("最近距离", "%.1f mm" % (b[0] * RK_FT))] + two_points(mm(b[1]), mm(b[2]))[1:3] + [("构件", "%s ／ %s" % tuple(rk_type_name(e) for e in es))])


def do_face():
    s, doc = revit.uidoc.Selection, revit.doc
    fs = []
    for m in ("点第一个面", "点第二个面"):
        r = s.PickObject(ObjectType.Face, m)
        e = doc.GetElement(r)
        f = e.GetGeometryObjectFromReference(r)
        if not isinstance(f, DB.PlanarFace):
            forms.alert("要点平的面。", title=TITLE)
            return
        n = f.FaceNormal
        if isinstance(e, DB.FamilyInstance):      # 族里的面用的是族坐标；点到的位置是项目坐标
            n = e.GetTotalTransform().OfVector(n)
        fs.append((n.Normalize(), r.GlobalPoint))
    c = abs(fs[0][0].DotProduct(fs[1][0]))
    if c < 0.99999:
        show("两个面", [("夹角", "%.2f°" % math.degrees(math.acos(min(1.0, c)))), ("说明", "不平行，没有固定距离")])
        return
    show("两个平行面", [("距离", "%.1f mm" % (abs((fs[1][1] - fs[0][1]).DotProduct(fs[0][0])) * RK_FT))])


def do_point():
    doc = revit.doc
    p = pt("点一个位置")
    q = doc.ActiveProjectLocation.GetProjectPosition(p)
    lv = [l for l in sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation) if l.ProjectElevation <= p.Z + 1e-3]
    rows = [("项目坐标 X, Y, Z", "%.1f, %.1f, %.1f mm" % mm(p)), ("测量坐标 北, 东", "%.4f, %.4f m" % (q.NorthSouth * 0.3048, q.EastWest * 0.3048)), ("绝对标高", "%.3f m" % (q.Elevation * 0.3048))]
    if lv:
        rows.append(("相对标高", "%s %+.1f mm" % (lv[-1].Name, (p.Z - lv[-1].ProjectElevation) * RK_FT)))
    show("点坐标", rows)


def do_log():
    h = rk_load("measure-kit", [])
    if not h:
        forms.alert("还没有测量记录。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "最近 50 次，新的在前。", [("记录", 700)], [([t.replace("\n", "  ")], t) for t in reversed(h)], ["复制勾选的"], size=(760, 460))
    if act and pick:
        WF.Clipboard.SetText("\r\n\r\n".join(t.replace("\n", "\r\n") for t in pick))


def main():
    try:
        rk_menu(TITLE, [("量两点", do_two), ("连续量长度、面积", do_path), ("两个构件的最近净距", do_near), ("两个面的距离 / 夹角", do_face), ("看一点的坐标和标高", do_point), ("测量记录", do_log)])
    except OperationCanceledException:
        pass


if __name__ == "__main__":
    main()
