# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管线标高\n对齐"
__author__ = "tianheluo"
__doc__ = ("先点一根「基准」管道 / 风管 / 桥架 / 线管，再选要对齐的管线，把它们的中心、顶或底对齐到基准的同一高度（水平管段）。\n"
           "例如让一排风管底平、让桥架顶平。只移动水平管段（有坡度或立管会跳过并列出）。\n"
           "一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def target_dz(mode, src_center, src_half, cur_center, cur_half):
    """mode: 中心/顶/底；*_half: 管线截面竖向半高（圆管为半径）。返回需要上下移动的距离。"""
    if mode == "中心":
        return src_center - cur_center
    if mode == "顶":
        return (src_center + src_half) - (cur_center + cur_half)
    return (src_center - src_half) - (cur_center - cur_half)


def is_level(z0, z1, tol=1.0 / 304.8):
    return abs(z1 - z0) <= tol


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from Autodesk.Revit.UI.Selection import ObjectType, ISelectionFilter
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "管线标高对齐"


class _MepOnly(ISelectionFilter):
    def AllowElement(self, e):
        return isinstance(e, DB.MEPCurve)

    def AllowReference(self, r, p):
        return False


def half_height(e):
    for bip in ("RBS_PIPE_OUTER_DIAMETER", "RBS_CURVE_DIAMETER_PARAM"):
        b = getattr(DB.BuiltInParameter, bip, None)
        p = e.get_Parameter(b) if b is not None else None
        if p is not None and p.HasValue and p.AsDouble() > 0:
            return p.AsDouble() / 2.0
    for bip in ("RBS_CURVE_HEIGHT_PARAM", "RBS_CABLETRAY_HEIGHT_PARAM", "RBS_CONDUIT_OUTER_DIAM_PARAM"):
        b = getattr(DB.BuiltInParameter, bip, None)
        p = e.get_Parameter(b) if b is not None else None
        if p is not None and p.HasValue and p.AsDouble() > 0:
            return p.AsDouble() / 2.0
    return 0.0


def ends(e):
    c = e.Location.Curve
    return c.GetEndPoint(0), c.GetEndPoint(1)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    try:
        ref = uidoc.Selection.PickObject(ObjectType.Element, _MepOnly(), "点选基准管线（管道/风管/桥架/线管）")
    except Exception:
        return
    src = doc.GetElement(ref)
    a, b = ends(src)
    if not is_level(a.Z, b.Z):
        forms.alert("基准管线不是水平的，请选一根水平管段。", title=TITLE)
        return
    try:
        refs = uidoc.Selection.PickObjects(ObjectType.Element, _MepOnly(), "框选 / 点选要对齐的管线，完成后点「完成」")
    except Exception:
        return
    targets = [doc.GetElement(r) for r in refs if thl_eid(r.ElementId) != thl_eid(src.Id)]
    if not targets:
        return
    mode = forms.CommandSwitchWindow.show(["中心", "顶", "底"], message="对齐到基准的…")
    if not mode:
        return
    sc, sh = (a.Z + b.Z) / 2.0, half_height(src)
    ok, skipped, bad = 0, [], []
    with revit.Transaction(TITLE):
        for e in targets:
            try:
                p0, p1 = ends(e)
                if not is_level(p0.Z, p1.Z):
                    skipped.append("{}（有坡度或立管）".format(thl_eid(e.Id)))
                    continue
                dz = target_dz(mode, sc, sh, (p0.Z + p1.Z) / 2.0, half_height(e))
                if abs(dz) < 1e-6:
                    continue
                DB.ElementTransformUtils.MoveElement(doc, e.Id, DB.XYZ(0, 0, dz))
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    msg = "已对齐 {} 根（{}对齐）。".format(ok, mode)
    if skipped:
        msg += "\n跳过 {} 根：\n".format(len(skipped)) + "\n".join(skipped[:10])
    if bad:
        msg += "\n失败 {} 根（可能和管件相连受约束）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
