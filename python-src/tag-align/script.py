# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "标记对齐\n排布"
__author__ = "tianheluo"
__doc__ = ("把选中的标记/文字在当前视图里对齐或等距排布，并能检查视图里互相压住的标记。\n"
           "① 左/右/上/下对齐、水平/竖直居中对齐；② 水平/竖直等间距排布；③ 重叠检查：找出当前视图里外框互相重叠的标记并选中它们。\n"
           "按视图自身的左右/上下方向计算，平面、立面、剖面都能用。一次操作一个事务，Ctrl+Z 可撤销。只移动标记头，不改构件。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。坐标都是视图平面里的 (u, v)：u 沿视图向右，v 沿视图向上。
# ============================================================
MODES = [
    "左对齐", "右对齐", "水平居中对齐（排成一列）",
    "上对齐", "下对齐", "竖直居中对齐（排成一行）",
    "水平等间距", "竖直等间距",
]


def plan_moves(items, mode):
    """items: [(key, u, v)]，返回 {key: (du, dv)}，只含需要移动的项。"""
    if len(items) < 2:
        return {}
    us = [it[1] for it in items]
    vs = [it[2] for it in items]
    out = {}
    if mode in ("左对齐", "右对齐", "水平居中对齐（排成一列）"):
        tgt = min(us) if mode == "左对齐" else (max(us) if mode == "右对齐" else sum(us) / len(us))
        for k, u, v in items:
            out[k] = (tgt - u, 0.0)
    elif mode in ("上对齐", "下对齐", "竖直居中对齐（排成一行）"):
        tgt = max(vs) if mode == "上对齐" else (min(vs) if mode == "下对齐" else sum(vs) / len(vs))
        for k, u, v in items:
            out[k] = (0.0, tgt - v)
    elif mode == "水平等间距":
        s = sorted(items, key=lambda it: it[1])
        a, b = s[0][1], s[-1][1]
        step = (b - a) / (len(s) - 1)
        for i, (k, u, v) in enumerate(s):
            out[k] = (a + step * i - u, 0.0)
    elif mode == "竖直等间距":
        s = sorted(items, key=lambda it: it[2])
        a, b = s[0][2], s[-1][2]
        step = (b - a) / (len(s) - 1)
        for i, (k, u, v) in enumerate(s):
            out[k] = (0.0, a + step * i - v)
    return dict((k, d) for k, d in out.items() if abs(d[0]) > 1e-9 or abs(d[1]) > 1e-9)


def rects_overlap(a, b, gap=0.0):
    """a/b: (umin, vmin, umax, vmax)。gap>0 表示两框间距小于 gap 也算重叠。"""
    return not (a[2] + gap <= b[0] or b[2] + gap <= a[0] or a[3] + gap <= b[1] or b[3] + gap <= a[1])


def overlap_pairs(rects):
    """rects: [(key, rect)]，按 u 排序后扫描，返回重叠的 (key1, key2) 列表。"""
    s = sorted(rects, key=lambda r: r[1][0])
    pairs = []
    for i in range(len(s)):
        ki, ri = s[i]
        for j in range(i + 1, len(s)):
            kj, rj = s[j]
            if rj[0] >= ri[2]:
                break
            if rects_overlap(ri, rj):
                pairs.append((ki, kj))
    return pairs


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "标记对齐排布"
CHECK = "检查视图里重叠的标记"


def _is_annot(e):
    return isinstance(e, (DB.IndependentTag, DB.SpatialElementTag, DB.TextNote))


def _head(e):
    if isinstance(e, DB.IndependentTag):
        return e.TagHeadPosition
    if isinstance(e, DB.TextNote):
        return e.Coord
    loc = e.Location
    return loc.Point if hasattr(loc, 'Point') else None


def _uv(p, view):
    o = view.Origin
    d = p - o
    return d.DotProduct(view.RightDirection), d.DotProduct(view.UpDirection)


def _rect(e, view):
    bb = e.get_BoundingBox(view)
    if bb is None:
        return None
    us, vs = [], []
    for x in (bb.Min.X, bb.Max.X):
        for y in (bb.Min.Y, bb.Max.Y):
            for z in (bb.Min.Z, bb.Max.Z):
                u, v = _uv(DB.XYZ(x, y, z), view)
                us.append(u)
                vs.append(v)
    return (min(us), min(vs), max(us), max(vs))


def do_align(doc, uidoc, view):
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None and _is_annot(e) and e.OwnerViewId == view.Id]
    if len(sel) < 2:
        forms.alert("请先在当前视图里选中至少 2 个标记或文字（构件标记、房间/空间标记、文字注释都可以）。", title=TITLE)
        return
    mode = forms.SelectFromList.show(MODES, title="选择对齐方式（已选 {} 个）".format(len(sel)), button_name="执行")
    if not mode:
        return
    items, byk = [], {}
    for e in sel:
        p = _head(e)
        if p is None:
            continue
        u, v = _uv(p, view)
        k = thl_eid(e.Id)
        items.append((k, u, v))
        byk[k] = e
    moves = plan_moves(items, mode)
    if not moves:
        forms.alert("已经是对齐状态，不需要移动。", title=TITLE)
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE + "：" + mode):
        for k, (du, dv) in moves.items():
            e = byk[k]
            delta = view.RightDirection.Multiply(du) + view.UpDirection.Multiply(dv)
            try:
                if isinstance(e, DB.IndependentTag):
                    e.TagHeadPosition = e.TagHeadPosition + delta
                else:
                    DB.ElementTransformUtils.MoveElement(doc, e.Id, delta)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(k, ex))
    msg = "已移动 {} 个。".format(ok)
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


def do_check(doc, uidoc, view):
    tags = []
    for cls in (DB.IndependentTag, DB.SpatialElementTag):
        tags.extend(DB.FilteredElementCollector(doc, view.Id).OfClass(cls).ToElements())
    rects = []
    for t in tags:
        r = _rect(t, view)
        if r is not None:
            rects.append((thl_eid(t.Id), r))
    pairs = overlap_pairs(rects)
    if not pairs:
        forms.alert("当前视图 {} 个标记，没有发现互相重叠的。".format(len(rects)), title=TITLE)
        return
    keys = sorted(set([a for a, b in pairs] + [b for a, b in pairs]))
    ids = List[DB.ElementId]([thl_make_eid(k) for k in keys])
    uidoc.Selection.SetElementIds(ids)
    lines = ["{} ↔ {}".format(a, b) for a, b in pairs[:20]]
    forms.alert("发现 {} 对重叠标记，涉及 {} 个，已在视图里选中。\n可以接着用「标记对齐排布」或手动拖开。".format(len(pairs), len(keys)),
                title=TITLE, sub_msg="ID 对（前 20 对）：\n" + "\n".join(lines))


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    if isinstance(view, DB.View3D) or isinstance(view, DB.ViewSheet) or isinstance(view, DB.ViewSchedule):
        forms.alert("请在平面、立面、剖面或详图视图里运行。", title=TITLE)
        return
    choice = forms.CommandSwitchWindow.show(["对齐 / 等距排布选中的标记", CHECK], message=TITLE)
    if choice == CHECK:
        do_check(doc, uidoc, view)
    elif choice:
        do_align(doc, uidoc, view)


if __name__ == "__main__":
    main()
