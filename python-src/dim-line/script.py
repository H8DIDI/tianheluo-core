# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "沿线\n标尺寸"
__author__ = "tianheluo"
__doc__ = ("在平面里点两个点拉一条线，线穿过的墙、轴网、柱、门窗自动标成一条连续尺寸。\n"
           "墙标两侧面或只标外侧面，柱标中心或边，门窗标洞口边或中心，都能选；斜墙也行。\n"
           "可以一直点下去，按 Esc 结束；每条尺寸单独可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math


def cross_t(p, q, a, b):
    """线段 pq 和 ab（二维）相交时返回在 pq 上的位置 0~1，不相交返回 None。"""
    dx, dy, ex, ey = q[0] - p[0], q[1] - p[1], b[0] - a[0], b[1] - a[1]
    d = dx * ey - dy * ex
    if abs(d) < 1e-9:
        return None
    t = ((a[0] - p[0]) * ey - (a[1] - p[1]) * ex) / d
    s = ((a[0] - p[0]) * dy - (a[1] - p[1]) * dx) / d
    return t if -1e-9 <= t <= 1 + 1e-9 and -1e-9 <= s <= 1 + 1e-9 else None


def hits_box(p, q, box):
    """线段穿过矩形 (x0, y0, x1, y1)。"""
    t0, t1 = 0.0, 1.0
    for i in (0, 1):
        d = q[i] - p[i]
        lo, hi = box[i], box[i + 2]
        if abs(d) < 1e-12:
            if p[i] < lo or p[i] > hi:
                return False
            continue
        a, b = (lo - p[i]) / d, (hi - p[i]) / d
        t0, t1 = max(t0, min(a, b)), min(t1, max(a, b))
        if t0 > t1:
            return False
    return True


def main_dir(p, q, normals):
    """要标的方向：在各构件的法线方向里，选数量最多的一组（一样多时选更贴近所画线的）。
    返回 (单位方向, [属于这组的序号])；和所画线夹角超过 60 度的不要。"""
    l = math.hypot(q[0] - p[0], q[1] - p[1])
    u = ((q[0] - p[0]) / l, (q[1] - p[1]) / l)
    groups = []
    for i, n in enumerate(normals):
        c = n[0] * u[0] + n[1] * u[1]
        if c < 0:
            n, c = (-n[0], -n[1]), -c
        if c < 0.5:
            continue
        for g in groups:
            if abs(g[0][0] * n[1] - g[0][1] * n[0]) < 1e-4:
                g[2].append(i)
                break
        else:
            groups.append([n, c, [i]])
    if not groups:
        return None, []
    g = max(groups, key=lambda g: (len(g[2]), g[1]))
    return g[0], g[2]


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
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "沿线标尺寸"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def gather(doc, view, p, q, o):
    """线穿过的构件 → [(法线, [Reference])]"""
    out = []
    P, Q = (p.X, p.Y), (q.X, q.Y)
    if o["wall"] != "不标":
        for w in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Wall):
            c = getattr(w.Location, "Curve", None)
            if not isinstance(c, DB.Line) or w.WallType.Kind == DB.WallKind.Curtain:
                continue
            a, b = c.GetEndPoint(0), c.GetEndPoint(1)
            if cross_t(P, Q, (a.X, a.Y), (b.X, b.Y)) is None:
                continue
            refs = list(DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Exterior))[:1]
            if o["wall"] == "两侧面":
                refs += list(DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Interior))[:1]
            n = w.Orientation
            out.append(((n.X, n.Y), refs))
    if o["grid"]:
        for g in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Grid):
            c = g.Curve
            if not isinstance(c, DB.Line):
                continue
            a, b = c.GetEndPoint(0), c.GetEndPoint(1)
            if cross_t(P, Q, (a.X, a.Y), (b.X, b.Y)) is None:
                continue
            d = c.Direction
            out.append(((-d.Y, d.X), [DB.Reference(g)]))
    T = DB.FamilyInstanceReferenceType
    want = [(("OST_Columns", "OST_StructuralColumns"), o["col"]), (("OST_Doors", "OST_Windows"), o["open"])]
    for cats, how in want:
        if how == "不标":
            continue
        for cn in cats:
            for e in DB.FilteredElementCollector(doc, view.Id).OfCategory(getattr(DB.BuiltInCategory, cn)).OfClass(DB.FamilyInstance):
                bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
                if bb is None or not hits_box(P, Q, (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)):
                    continue
                h, f = e.HandOrientation, e.FacingOrientation
                pairs = [(h, (T.CenterLeftRight,) if how == "中心" else (T.Left, T.Right))]
                if cn in cats and cats[0] == "OST_Columns":
                    pairs.append((f, (T.CenterFrontBack,) if how == "中心" else (T.Front, T.Back)))
                for n, kinds in pairs:
                    refs = [r for k in kinds for r in e.GetReferences(k)]
                    if refs:
                        out.append(((n.X, n.Y), refs))
    return out


def make(doc, view, line, refs, typ):
    """建尺寸；量出来是 0 的段（两个参照重合）去掉再建一次。返回尺寸或 None。"""
    for _ in range(3):
        ra = DB.ReferenceArray()
        for r in refs:
            ra.Append(r)
        d = doc.Create.NewDimension(view, line, ra, typ) if typ is not None else doc.Create.NewDimension(view, line, ra)
        if d is None:
            return None
        doc.Regenerate()
        zero = [i for i, s in enumerate(d.Segments) if s.Value is not None and s.Value < 0.5 / RK_FT]
        if not zero:
            return d
        rs = list(d.References)
        refs = [r for i, r in enumerate(rs) if i - 1 not in zero]
        doc.Delete(d.Id)
        if len(refs) < 2:
            return None
    return None


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    if view.ViewType not in PLANS:
        forms.alert("请在平面视图里运行。", title=TITLE)
        return
    types = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.DimensionType) if t.StyleType == DB.DimensionStyleType.Linear and rk_name(t)]
    types.sort(key=lambda t: natural_key(rk_name(t)))
    names = ["（当前默认）"] + [rk_name(t) for t in types]
    s = rk_load("dim-line", {})
    r = rk_form(TITLE, "确定后在平面里点两个点拉线，尺寸线就放在你画的位置。线要大致垂直于要标的墙或轴线。",
                [("wall", "墙", "combo", s.get("wall", "两侧面"), ["两侧面", "只标外侧面", "不标"]), ("col", "柱", "combo", s.get("col", "不标"), ["中心", "两边", "不标"]),
                 ("open", "门窗", "combo", s.get("open", "两边"), ["两边", "中心", "不标"]), ("grid", "标轴网", "check", s.get("grid", True)), ("typ", "尺寸样式", "combo", s.get("typ", names[0]), names)], ok="开始画线")
    if not r:
        return
    rk_save("dim-line", r)
    typ = types[names.index(r["typ"]) - 1] if r["typ"] != names[0] else None
    n, bad = 0, []
    while True:
        try:
            p = uidoc.Selection.PickPoint("点第一个点（Esc 结束）")
            q = uidoc.Selection.PickPoint("点第二个点")
        except OperationCanceledException:
            break
        if p.DistanceTo(q) < 0.1:
            continue
        got = gather(doc, view, p, q, r)
        u, idx = main_dir((p.X, p.Y), (q.X, q.Y), [g[0] for g in got])
        refs = [x for i in idx for x in got[i][1]]
        if len(refs) < 2:
            forms.alert("这条线没有穿过两个以上能标的构件。", title=TITLE)
            continue
        try:
            with RkTx(doc, TITLE):
                line = DB.Line.CreateBound(p, DB.XYZ(p.X + u[0] * p.DistanceTo(q), p.Y + u[1] * p.DistanceTo(q), p.Z))
                if make(doc, view, line, refs, typ) is None:
                    raise Exception("参照都重合，标不出尺寸")
            n += 1
        except Exception as ex:
            bad.append("第 %d 条线：%s" % (n + len(bad) + 1, rk_err(ex)))
            forms.alert("这条没标成：%s" % rk_err(ex), title=TITLE)
    if n or bad:
        rk_report(TITLE, "共标了 %d 条尺寸。" % n, bad, "每条尺寸是一步，Ctrl+Z 逐条撤销。")


if __name__ == "__main__":
    main()
