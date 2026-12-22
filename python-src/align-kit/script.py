# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件对齐\n与排布"
__author__ = "tianheluo"
__doc__ = ("多个构件一次对齐：左、右、上、下、居中，或等距分布；高度也能对齐到同一标高。\n"
           "沿一条线等距复制构件，方向可以跟着线走；把一批构件的旋转角度对成和某一个一样。\n"
           "还能按基点精确移动或复制、随机旋转（树木、人物排得更自然）。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math


def align_moves(boxes, how):
    """boxes: [(x0, y0, x1, y1)]，第一个是基准（对齐）；分布时两端不动、中间按中心等距。返回 [(dx, dy)]。"""
    cx = [(b[0] + b[2]) / 2.0 for b in boxes]
    cy = [(b[1] + b[3]) / 2.0 for b in boxes]
    if how in ("水平等距", "垂直等距"):
        c = cx if how == "水平等距" else cy
        o = sorted(range(len(c)), key=lambda i: c[i])
        a, b = c[o[0]], c[o[-1]]
        out = [None] * len(c)
        for k, i in enumerate(o):
            d = a + (b - a) * k / max(1, len(c) - 1) - c[i]
            out[i] = (d, 0.0) if how == "水平等距" else (0.0, d)
        return out
    b = boxes[0]
    f = {"左对齐": lambda i, x: (b[0] - x[0], 0.0), "右对齐": lambda i, x: (b[2] - x[2], 0.0), "上对齐": lambda i, x: (0.0, b[3] - x[3]), "下对齐": lambda i, x: (0.0, b[1] - x[1]),
         "左右居中": lambda i, x: (cx[0] - cx[i], 0.0), "上下居中": lambda i, x: (0.0, cy[0] - cy[i])}[how]
    return [f(i, x) for i, x in enumerate(boxes)]


def stations(length, step, mode):
    """沿线布置的位置。mode：「固定间距」从起点起；「等分」把间距调到刚好走满。"""
    if mode == "固定间距":
        return [i * step for i in range(int(math.floor(length / step + 1e-9)) + 1)]
    n = max(1, int(round(length / step)))
    return [length * i / n for i in range(n + 1)]


def turn(a, b):
    """从角度 a 转到 b 的最小转角（弧度，-π~π）。"""
    d = (b - a) % (2 * math.pi)
    return d - 2 * math.pi if d > math.pi else d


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
import random
from Autodesk.Revit.UI.Selection import ObjectType
from Autodesk.Revit.Exceptions import InvalidOperationException, OperationCanceledException

TITLE = "构件对齐与排布"
HOW = ["左对齐", "右对齐", "上对齐", "下对齐", "左右居中", "上下居中", "水平等距", "垂直等距"]


def movable():
    es = [e for e in rk_sel(revit.uidoc) if not e.Pinned and (e.Location is not None or e.ViewSpecific)]
    if not es:
        forms.alert("请先选中构件（锁定的不处理）。", title=TITLE)
    return es


def lab(e):
    return "%s %s" % (rk_cat(e), thl_eid(e.Id))


def finish(done, bad, word):
    rk_report(TITLE, "%s %d 个。" % (word, len(done)), bad, "Ctrl+Z 可撤销。")


def pick_base(es, msg):
    """点一个基准构件，放到列表第一位。"""
    r = revit.uidoc.Selection.PickObject(ObjectType.Element, msg)
    b = revit.doc.GetElement(r.ElementId)
    return [b] + [e for e in es if e.Id != b.Id]


def do_align():
    es = movable()
    if len(es) < 2:
        return
    how = forms.CommandSwitchWindow.show(HOW, message="按当前视图的上下左右对齐")
    if not how:
        return
    if "等距" not in how:
        es = pick_base(es, "点一个构件作基准（它不动）")
    v = revit.doc.ActiveView
    R, U = v.RightDirection, v.UpDirection
    bs, ok = [], []
    for e in es:
        bb = e.get_BoundingBox(v) or e.get_BoundingBox(None)
        if bb is None:
            continue
        ps = [DB.XYZ(x, y, z) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
        xs, ys = [p.DotProduct(R) for p in ps], [p.DotProduct(U) for p in ps]
        bs.append((min(xs), min(ys), max(xs), max(ys)))
        ok.append(e)
    jobs = [(e, R.Multiply(d[0]) + U.Multiply(d[1])) for e, d in zip(ok, align_moves(bs, how)) if abs(d[0]) + abs(d[1]) > 1e-6]

    def go(j):
        DB.ElementTransformUtils.MoveElement(revit.doc, j[0].Id, j[1])
    if not jobs:
        forms.alert("已经是对齐的。", title=TITLE)
        return
    d, bad = rk_each(revit.doc, how, jobs, go, lambda j: lab(j[0]))
    finish(d, bad, "移动了")


def do_level():
    es = movable()
    if not es:
        return
    doc = revit.doc
    r = rk_form(TITLE, "把构件的底部或顶部对到同一个高度。", [("w", "对齐", "combo", "底部", ["底部", "顶部"]), ("l", "标高", "combo", None, [rk_name(l) for l in sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)]), ("o", "再往上抬 mm", "text", "0")], ok="对齐")
    o = rk_num(r["o"], "往上抬") if r else None
    if o is None:
        return
    z = [l for l in DB.FilteredElementCollector(doc).OfClass(DB.Level) if rk_name(l) == r["l"]][0].ProjectElevation + o / RK_FT

    def go(e):
        bb = e.get_BoundingBox(None)
        if bb is None:
            return "没有几何"
        d = z - (bb.Min.Z if r["w"] == "底部" else bb.Max.Z)
        DB.ElementTransformUtils.MoveElement(doc, e.Id, DB.XYZ(0, 0, d))
        doc.Regenerate()
        n = e.get_BoundingBox(None)
        if abs(z - (n.Min.Z if r["w"] == "底部" else n.Max.Z)) > 0.5 / RK_FT:
            return "高度由约束控制，没能移动到位"
    d, bad = rk_each(doc, "高度对齐", es, go, lab)
    finish(d, bad, "对齐了")


def do_along():
    es = movable()
    if len(es) != 1:
        forms.alert("请先只选中一个要沿线复制的构件。", title=TITLE)
        return
    e, doc, uidoc = es[0], revit.doc, revit.uidoc
    if not isinstance(e.Location, DB.LocationPoint):
        forms.alert("这种构件没有插入点（比如墙、管线），不能沿线复制。", title=TITLE)
        return
    x = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, "点路径（模型线、详图线、墙、管线、轴网都行）"))
    c = getattr(x.Location, "Curve", None) or getattr(x, "Curve", None) or getattr(x, "GeometryCurve", None)
    if c is None or not c.IsBound:
        forms.alert("点到的不是有起点终点的线。", title=TITLE)
        return
    r = rk_form(TITLE, "路径长 %.0f mm。" % (c.Length * RK_FT), [("s", "间距 mm", "text", rk_load("align-kit", {}).get("s", "3000")), ("m", "布置方式", "combo", "固定间距", ["固定间距", "等分（间距自动微调到走满）"]), ("t", "方向跟着线转", "check", True), ("z", "高度跟着线走（不勾 = 保持原高度）", "check", False), ("f", "跳过起点", "check", False)], ok="布置")
    s = rk_num(r["s"], "间距", 1) if r else None
    if s is None:
        return
    rk_save("align-kit", {"s": r["s"]})
    p0 = e.Location.Point
    st = stations(c.Length, s / RK_FT, "固定间距" if r["m"].startswith("固定") else "等分")
    if len(st) > 500 and not rk_yes("要放 %d 个，继续吗？" % len(st), TITLE):
        return
    d0 = c.ComputeDerivatives(0.0, True).BasisX

    def go(t):
        k = t / c.Length
        p = c.Evaluate(k, True)
        if not r["z"]:
            p = DB.XYZ(p.X, p.Y, p0.Z)
        ids = DB.ElementTransformUtils.CopyElement(doc, e.Id, p - p0)
        if r["t"]:
            d = c.ComputeDerivatives(k, True).BasisX
            a = math.atan2(d.Y, d.X) - (e.Location.Rotation if isinstance(e, DB.FamilyInstance) else math.atan2(d0.Y, d0.X))
            for i in ids:
                DB.ElementTransformUtils.RotateElement(doc, i, DB.Line.CreateBound(p, p + DB.XYZ.BasisZ), a)
    d, bad = rk_each(doc, "沿线复制", st[1:] if r["f"] else st, go, lambda t: "%.0f mm 处" % (t * RK_FT))
    finish(d, bad, "放了")


def rotate(e, a):
    p = e.Location.Point
    DB.ElementTransformUtils.RotateElement(revit.doc, e.Id, DB.Line.CreateBound(p, p + DB.XYZ.BasisZ), a)


def points(es):
    return [e for e in es if isinstance(e.Location, DB.LocationPoint) and isinstance(e, DB.FamilyInstance)]


def do_match():
    es = points(movable())
    if not es:
        return
    b = revit.doc.GetElement(revit.uidoc.Selection.PickObject(ObjectType.Element, "点参考构件（把方向转成和它一样）"))
    if isinstance(b.Location, DB.LocationPoint):
        a = b.Location.Rotation
    elif getattr(b.Location, "Curve", None) is not None:
        d = b.Location.Curve.ComputeDerivatives(0.5, True).BasisX
        a = math.atan2(d.Y, d.X)
    else:
        forms.alert("参考构件没有方向。", title=TITLE)
        return

    def go(e):
        t = turn(e.Location.Rotation, a)
        if abs(t) > 1e-7:
            rotate(e, t)
    d, bad = rk_each(revit.doc, "角度对齐", [e for e in es if e.Id != b.Id], go, lab)
    finish(d, bad, "转好了")


def do_spin():
    es = points(movable())
    if not es:
        return
    r = rk_form(TITLE, "各自绕插入点转。", [("m", "怎么转", "combo", "转固定角度", ["转固定角度", "随机角度"]), ("a", "角度（逆时针为正；随机时是最大角度）", "text", "90")], ok="旋转")
    a = rk_num(r["a"], "角度", -360, 360) if r else None
    if a is None:
        return

    def go(e):
        rotate(e, math.radians(a if r["m"] == "转固定角度" else random.uniform(0, abs(a))))
    d, bad = rk_each(revit.doc, "批量旋转", es, go, lab)
    finish(d, bad, "转了")


def do_base(copy):
    es = movable()
    if not es:
        return
    s = revit.uidoc.Selection
    p = s.PickPoint("点基点")
    n = 0
    while True:
        try:
            q = s.PickPoint("点目标点" + ("（可以一直点，Esc 结束）" if copy else ""))
        except OperationCanceledException:
            break
        with RkTx(revit.doc, "带基点复制" if copy else "按基点移动"):
            if copy:
                DB.ElementTransformUtils.CopyElements(revit.doc, rk_ids(es), q - p)
            else:
                DB.ElementTransformUtils.MoveElements(revit.doc, rk_ids(es), q - p)
        n += 1
        if not copy:
            break


def main():
    try:
        rk_menu(TITLE, [("对齐 / 等距分布", do_align), ("高度对到同一标高", do_level), ("沿线等距复制", do_along), ("角度和某个构件一致", do_match), ("批量旋转 / 随机旋转", do_spin), ("按基点移动", lambda: do_base(False)), ("带基点连续复制", lambda: do_base(True))])
    except OperationCanceledException:
        pass
    except InvalidOperationException:
        forms.alert("当前视图没有工作平面，不能点点。请换到平面视图，或先用「建筑 → 工作平面 → 设置」指定一个。", title=TITLE)


if __name__ == "__main__":
    main()
