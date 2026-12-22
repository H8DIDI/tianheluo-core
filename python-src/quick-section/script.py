# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "快速剖面"
__author__ = "tianheluo"
__doc__ = ("点两下就出剖面：在平面里拉一条线，或者选中墙、梁、管线，自动建平行或垂直的剖面并打开。\n"
           "剖面的宽度、深度、上下范围按构件自动收紧，边距可调，视图名按构件自动起。\n"
           "一次选很多个构件就一次建很多个剖面。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math


def cut_line(a, b, across, half=None):
    """构件中心线 a→b（二维）→ 剖切线 (中点, 单位方向, 半长)。across=True 时垂直于构件。"""
    dx, dy = b[0] - a[0], b[1] - a[1]
    l = math.hypot(dx, dy)
    u = (dx / l, dy / l)
    m = ((a[0] + b[0]) / 2.0, (a[1] + b[1]) / 2.0)
    if across:
        u = (-u[1], u[0])
        return m, u, half
    return m, u, l / 2.0


def look_up(u):
    """让剖面朝上看或朝左看（习惯方向）：剖切线方向统一成从左到右、从下到上。"""
    x, y = u
    if x < -1e-6 or (abs(x) <= 1e-6 and y < 0):
        return -x, -y
    return x, y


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

TITLE = "快速剖面"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def types(doc):
    F = DB.ViewFamily
    return sorted([t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily in (F.Section, F.Detail)], key=lambda t: (t.ViewFamily != F.Section, natural_key(rk_name(t))))


def create(doc, vt, mid, u, half, z0, z1, depth, front, name, scale):
    """切面过 mid 往前退 front，往里看 depth；看的方向是 u 的左手边。"""
    bx = DB.XYZ(u[0], u[1], 0)
    bz = bx.CrossProduct(DB.XYZ.BasisZ)
    tf = DB.Transform.Identity
    tf.Origin = DB.XYZ(mid[0], mid[1], 0) + bz.Multiply(front)
    tf.BasisX, tf.BasisY, tf.BasisZ = bx, DB.XYZ.BasisZ, bz
    box = DB.BoundingBoxXYZ()
    box.Transform = tf
    box.Min = DB.XYZ(-half, z0, -(depth + front))
    box.Max = DB.XYZ(half, z1, 0)
    fn = DB.ViewSection.CreateSection if vt.ViewFamily == DB.ViewFamily.Section else DB.ViewSection.CreateDetail
    v = fn(doc, vt.Id, box)
    v.Name = rk_free(rk_view_name(name), rk_view_names(doc))
    v.Scale = scale
    return v


def line_of(e):
    c = getattr(e.Location, "Curve", None)
    if c is None:
        return None
    a, b = c.GetEndPoint(0), c.GetEndPoint(1)
    return (a, b) if math.hypot(a.X - b.X, a.Y - b.Y) > 0.03 else None


def main():
    doc, uidoc = revit.doc, revit.uidoc
    es = [e for e in rk_sel(uidoc) if line_of(e) is not None]
    if not es and doc.ActiveView.ViewType not in PLANS:
        forms.alert("请先选中墙、梁、管线这类有长度的构件；或在平面视图里运行，直接点两个点。", title=TITLE)
        return
    ts = types(doc)
    s = rk_load("quick-section", {})
    names = [rk_name(t) for t in ts]
    fs = [("typ", "剖面类型", "combo", s.get("typ", names[0]), names), ("scale", "比例 1:", "edit", s.get("scale", "50"), ["20", "25", "30", "50", "100"]), ("depth", "往里看的深度 mm", "text", s.get("depth", "1000")),
          ("side", "左右外扩 mm", "text", s.get("side", "500")), ("v", "上下外扩 mm", "text", s.get("v", "500"))]
    ways = ["垂直于构件（横剖）", "平行于构件（纵剖）"]
    if es:
        fs.insert(0, ("way", "方向", "combo", s.get("way", ways[0]), ways))
    fs.append(("flip", "反过来看", "check", False))
    r = rk_form(TITLE, "选中了 %d 个构件，每个建一个剖面。" % len(es) if es else "确定后在平面里点两个点拉出剖切线，上下范围取本层。", fs, ok="生成" if es else "开始画线")
    if not r:
        return
    v = [rk_num(r[k], n, lo) for k, n, lo in (("scale", "比例", 1), ("depth", "深度", 1), ("side", "左右外扩", 0), ("v", "上下外扩", 0))]
    if None in v:
        return
    s.update(r)
    rk_save("quick-section", s)
    vt, scale = ts[names.index(r["typ"])], int(v[0])
    depth, side, up = v[1] / RK_FT, v[2] / RK_FT, v[3] / RK_FT
    made = []
    if es:
        across = r["way"] == ways[0]

        def go(e):
            a, b = line_of(e)
            bb = e.get_BoundingBox(None)
            w = 1.0
            for n in ("Width", "Diameter"):
                try:
                    w = max(w, getattr(e, n))
                except Exception:
                    pass
            m, u, half = cut_line((a.X, a.Y), (b.X, b.Y), across, w / 2.0)
            u = look_up(u)
            if r["flip"]:
                u = (-u[0], -u[1])
            mark = rk_pstr(e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)) or "%s" % thl_eid(e.Id)
            z0, z1 = bb.Min.Z, bb.Max.Z
            if across:      # 斜管在剖切处的标高，不用整根管的上下范围
                mz = (a.Z + b.Z) / 2.0
                if isinstance(e, DB.MEPCurve):
                    z0, z1 = mz - w / 2.0, mz + w / 2.0
            made.append(create(doc, vt, m, u, half + side, z0 - up, z1 + up, depth, 0.0 if across else w / 2.0 + 0.3, "剖面 %s %s" % (rk_name(rk_type(e)) or rk_cat(e), mark), scale))
        done, bad = rk_each(doc, TITLE, es, go, lambda e: "%s" % thl_eid(e.Id))
        if made and len(done) == 1:
            uidoc.ActiveView = made[-1]
        if len(done) != 1 or bad:
            rk_report(TITLE, "建了 %d 个剖面，名字以「剖面」开头。" % len(done), bad, "Ctrl+Z 可撤销。")
        return
    try:
        p = uidoc.Selection.PickPoint("点剖切线起点")
        q = uidoc.Selection.PickPoint("点剖切线终点")
    except OperationCanceledException:
        return
    if math.hypot(p.X - q.X, p.Y - q.Y) < 0.1:
        return
    m, u, half = cut_line((p.X, p.Y), (q.X, q.Y), False)
    if r["flip"]:
        u = (-u[0], -u[1])
    ls = sorted(l.ProjectElevation for l in DB.FilteredElementCollector(doc).OfClass(DB.Level))
    lv = doc.ActiveView.GenLevel
    z0 = lv.ProjectElevation if lv is not None else ls[0]
    hi = [z for z in ls if z > z0 + 1.0]
    with RkTx(doc, TITLE):
        sec = create(doc, vt, m, u, half + side, z0 - up, (hi[0] if hi else z0 + 13.0) + up, depth, 0.0, "剖面 %s" % doc.ActiveView.Name, scale)
    uidoc.ActiveView = sec


if __name__ == "__main__":
    main()
