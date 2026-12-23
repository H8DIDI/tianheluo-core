# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按构件\n画云线"
__author__ = "tianheluo"
__doc__ = ("先选中改过的构件，一键在当前视图里沿它们的外框画修订云线并挂到指定的修订上，不用再手画云线；可以每个构件一朵，也可以合成一朵。\n"
           "平面、立面、剖面、详图视图都能用；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def rect(points, pad):
    """视图平面里的二维点 → 外扩 pad 的矩形 (u0,v0,u1,v1)。"""
    us = [p[0] for p in points]
    vs = [p[1] for p in points]
    return min(us) - pad, min(vs) - pad, max(us) + pad, max(vs) + pad


def union(rects):
    return (min(r[0] for r in rects), min(r[1] for r in rects), max(r[2] for r in rects), max(r[3] for r in rects))


def corners(r):
    u0, v0, u1, v1 = r
    return [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]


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
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "按构件画云线"


def main():
    doc = revit.doc
    view = doc.ActiveView
    if isinstance(view, DB.View3D) or view.ViewType in (DB.ViewType.Schedule, DB.ViewType.ProjectBrowser):
        forms.alert("请在平面、立面、剖面、详图或图纸视图里运行。", title=TITLE)
        return
    elems = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    elems = [e for e in elems if e is not None and e.get_BoundingBox(view) is not None]
    if not elems:
        forms.alert("请先选中要圈出的构件。", title=TITLE)
        return
    revs = [doc.GetElement(i) for i in DB.Revision.GetAllRevisionIds(doc)]
    if not revs:
        forms.alert("项目里还没有修订，请先在「视图 > 修订」里加一个。", title=TITLE)
        return
    labels = ["{} {}  {}".format(r.RevisionNumber or "", r.Description or "", r.RevisionDate or "").strip() for r in revs]
    c = rk_ask("rev-cloud-elements", TITLE, "给选中的 %d 个构件画修订云线。" % len(elems), [
        ("rev", "云线挂到哪个修订", "combo", labels[-1], labels[::-1]), ("mode", "怎么圈", "combo", "每个构件一朵", ["每个构件一朵", "合成一朵"]),
        ("pad", "离构件外扩（模型毫米）", "text", "300"), ("mark", "写进云线备注（可空）", "text", "")], {"pad": (0, 100000)}, "画云线", ("rev", "mark"))
    if c is None:
        return
    rev = revs[labels.index(c["rev"])]
    mode, pad = c["mode"], c["pad"] / RK_FT
    o, r, u = view.Origin, view.RightDirection, view.UpDirection
    rects = []
    for e in elems:
        bb = e.get_BoundingBox(view)
        pts = []
        for x in (bb.Min.X, bb.Max.X):
            for y in (bb.Min.Y, bb.Max.Y):
                for z in (bb.Min.Z, bb.Max.Z):
                    q = bb.Transform.OfPoint(DB.XYZ(x, y, z)) - o
                    pts.append((q.DotProduct(r), q.DotProduct(u)))
        rects.append(rect(pts, pad))
    if mode == "合成一朵":
        rects = [union(rects)]
    ok = 0
    with revit.Transaction(TITLE):
        for rc in rects:
            cs = [o + r.Multiply(a) + u.Multiply(b) for a, b in corners(rc)]
            curves = List[DB.Curve]()
            for i in range(4):
                curves.Add(DB.Line.CreateBound(cs[i], cs[(i + 1) % 4]))
            try:
                cl = DB.RevisionCloud.Create(doc, view, rev.Id, curves)
                if c["mark"].strip():
                    q = cl.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
                    if q is not None and not q.IsReadOnly:
                        q.Set(c["mark"].strip())
                ok += 1
            except Exception:
                pass
    forms.alert("已画 {} 朵云线。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
