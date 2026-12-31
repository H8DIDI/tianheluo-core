# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "局部三维\n剖切框"
__author__ = "tianheluo"
__doc__ = ("快速看局部三维：框住选中的构件、平面里框一块、当前剖面范围、连续几个楼层，都能一键出三维。\n"
           "可以改现成的三维视图，也可以每个构件单独建一个局部三维视图，边距自己定。\n"
           "链接模型里的构件点一下也能框住。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def fit_box(boxes, margin, min_size=1.0):
    """boxes: [((x0,y0,z0),(x1,y1,z1))] → 外扩 margin 后的 (min, max)；每个方向至少 min_size（英尺）。"""
    if not boxes:
        return None
    lo = [min(b[0][i] for b in boxes) - margin for i in range(3)]
    hi = [max(b[1][i] for b in boxes) + margin for i in range(3)]
    for i in range(3):
        if hi[i] - lo[i] < min_size:
            c = (hi[i] + lo[i]) / 2.0
            lo[i], hi[i] = c - min_size / 2.0, c + min_size / 2.0
    return tuple(lo), tuple(hi)


def corners(lo, hi):
    return [(x, y, z) for x in (lo[0], hi[0]) for y in (lo[1], hi[1]) for z in (lo[2], hi[2])]


def bounds(pts):
    return tuple(min(p[i] for p in pts) for i in range(3)), tuple(max(p[i] for p in pts) for i in range(3))


def floor_range(elevs, i, j, top=13.0):
    """连续楼层 i~j（按标高从低到高）的高度范围：到上一层标高为止，最高层没有上层时加 top。"""
    return elevs[i], elevs[j + 1] if j + 1 < len(elevs) else elevs[j] + top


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
from Autodesk.Revit.UI.Selection import ObjectType, PickBoxStyle
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "局部三维剖切框"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def box_of(bb, tf=None):
    """包围盒 → 世界坐标的 (min, max)。"""
    t = bb.Transform if tf is None else tf.Multiply(bb.Transform)
    ps = [t.OfPoint(DB.XYZ(*c)) for c in corners((bb.Min.X, bb.Min.Y, bb.Min.Z), (bb.Max.X, bb.Max.Y, bb.Max.Z))]
    return bounds([(p.X, p.Y, p.Z) for p in ps])


def default_3d(doc):
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not v.IsTemplate and not v.IsPerspective and v.Name in ("{3D}", "{三维}"):
            return v
    return None


def new_3d(doc, name=None):
    vft = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.ThreeDimensional][0]
    v = DB.View3D.CreateIsometric(doc, vft.Id)
    if name:
        v.Name = rk_free(rk_view_name(name), rk_view_names(doc))
    return v


def set_box(view, lo, hi):
    bb = DB.BoundingBoxXYZ()
    bb.Min, bb.Max = DB.XYZ(*lo), DB.XYZ(*hi)
    view.SetSectionBox(bb)
    if hasattr(view, "IsSectionBoxActive"):
        view.IsSectionBoxActive = True


def margin():
    """外扩边距（英尺），用上次设的值，默认 500 毫米。"""
    try:
        v = float(rk_load("section-box-fit", {}).get("m", "500"))
    except ValueError:
        v = 500.0
    return max(v, 0.0) / RK_FT


def set_margin():
    s = forms.ask_for_string(default=rk_load("section-box-fit", {}).get("m", "500"), prompt="剖切框比构件往外多留多少（毫米）\n设一次就记住了。", title=TITLE)
    if s is not None and rk_num(s, "边距", 0) is not None:
        rk_save("section-box-fit", {"m": s})
        main()


def show(uidoc, view):
    if uidoc.ActiveView.Id != view.Id:
        uidoc.ActiveView = view
    for uv in uidoc.GetOpenUIViews():
        if uv.ViewId == view.Id:
            uv.ZoomToFit()


def go_box(boxes, margin, name=None):
    """name 给了就新建一个这个名字的三维视图，否则改当前的三维视图或「{三维}」。"""
    doc, uidoc = revit.doc, revit.uidoc
    lo, hi = fit_box(boxes, margin)
    v = doc.ActiveView
    with RkTx(doc, TITLE):
        if name:
            v = new_3d(doc, name)
        elif not isinstance(v, DB.View3D) or v.IsTemplate:
            v = default_3d(doc) or new_3d(doc)
        set_box(v, lo, hi)
    show(uidoc, v)


def sel_boxes(es):
    out = []
    for e in es:
        bb = e.get_BoundingBox(None)
        if bb is not None:
            out.append((e, box_of(bb)))
    return out


def do_sel(es):
    got = sel_boxes(es)
    go_box([b for _, b in got], margin())


def do_each(es):
    doc = revit.doc
    got = sel_boxes(es)
    if len(got) > 50 and not rk_yes("要建 %d 个三维视图，继续吗？" % len(got), TITLE):
        return
    m = margin()

    def go(it):
        e, b = it
        mark = rk_pstr(e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK))
        v = new_3d(doc, "局部三维 %s %s" % (rk_name(rk_type(e)) or rk_cat(e), mark or thl_eid(e.Id)))
        lo, hi = fit_box([b], m)
        set_box(v, lo, hi)
    done, bad = rk_each(doc, TITLE, got, go, lambda it: "%s" % thl_eid(it[0].Id))
    rk_report(TITLE, "建了 %d 个局部三维视图，名字以「局部三维」开头。" % len(done), bad, "Ctrl+Z 可撤销。")


def levels(doc):
    return sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)


def do_region():
    doc, uidoc = revit.doc, revit.uidoc
    v = doc.ActiveView
    try:
        b = uidoc.Selection.PickBox(PickBoxStyle.Enclosing, "拖一个框，框住要看的范围")
    except OperationCanceledException:
        return
    ls = levels(doc)
    k = [i for i, l in enumerate(ls) if v.GenLevel is not None and l.Id == v.GenLevel.Id]
    z = floor_range([l.ProjectElevation for l in ls], k[0], k[0]) if k else (-10.0, 30.0)
    lo, hi = bounds([(b.Min.X, b.Min.Y, z[0]), (b.Max.X, b.Max.Y, z[1])])
    go_box([(lo, hi)], 300 / RK_FT, "局部三维 %s" % v.Name)


def do_section():
    v = revit.doc.ActiveView
    bb = v.CropBox
    far = v.get_Parameter(DB.BuiltInParameter.VIEWER_BOUND_OFFSET_FAR)
    if far is not None and far.AsDouble() > 0.01:
        bb.Min = DB.XYZ(bb.Min.X, bb.Min.Y, bb.Max.Z - far.AsDouble())
    go_box([box_of(bb)], 0.0, "局部三维 %s" % v.Name)


def do_floors():
    doc = revit.doc
    ls = levels(doc)
    r = rk_form(TITLE, "按标高截出连续的几层，平面范围取整个模型。", [("a", "从", "combo", rk_name(ls[0]), [rk_name(l) for l in ls]), ("b", "到（含这一层）", "combo", rk_name(ls[0]), [rk_name(l) for l in ls]), ("d", "楼板往下多留（毫米）", "text", "300")], ok="生成")
    if not r:
        return
    d = rk_num(r["d"], "往下多留", 0)
    if d is None:
        return
    ns = [rk_name(l) for l in ls]
    i, j = sorted((ns.index(r["a"]), ns.index(r["b"])))
    z0, z1 = floor_range([l.ProjectElevation for l in ls], i, j)
    bs = [b for _, b in sel_boxes(rk_elems(doc))]
    if not bs:
        forms.alert("模型里没有构件。", title=TITLE)
        return
    lo, hi = fit_box(bs, 1.0)
    go_box([((lo[0], lo[1], z0 - d / RK_FT), (hi[0], hi[1], z1 - d / RK_FT))], 0.0, "楼层三维 %s" % (ns[i] if i == j else "%s~%s" % (ns[i], ns[j])))


def do_link():
    doc, uidoc = revit.doc, revit.uidoc
    try:
        refs = uidoc.Selection.PickObjects(ObjectType.LinkedElement, "点选链接模型里的构件，完成后点左上角「完成」")
    except OperationCanceledException:
        return
    bs = []
    for r in refs:
        l = doc.GetElement(r.ElementId)
        d = l.GetLinkDocument()
        e = d.GetElement(r.LinkedElementId) if d is not None else None
        bb = e.get_BoundingBox(None) if e is not None else None
        if bb is not None:
            bs.append(box_of(bb, l.GetTotalTransform()))
    if bs:
        go_box(bs, margin())


def main():
    doc, uidoc = revit.doc, revit.uidoc
    es = [e for e, _ in sel_boxes(rk_sel(uidoc))]
    if len(es) == 1:
        do_sel(es)
        return
    acts = []
    if es:
        acts += [("框住选中的 %d 个构件" % len(es), lambda: do_sel(es)), ("每个构件单独建一个三维视图", lambda: do_each(es))]
    v = doc.ActiveView
    if v.ViewType in PLANS:
        acts.append(("在平面里框一块，生成本层局部三维", do_region))
    if isinstance(v, DB.ViewSection):
        acts.append(("按当前剖面 / 立面的范围生成三维", do_section))
    acts += [("连续几个楼层的三维", do_floors), ("点选链接模型里的构件", do_link),
             ("改边距（现在 %s 毫米）" % rk_load("section-box-fit", {}).get("m", "500"), set_margin)]
    rk_menu(TITLE, acts)


if __name__ == "__main__":
    main()
