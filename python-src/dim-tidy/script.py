# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "尺寸标注\n整理"
__author__ = "tianheluo"
__doc__ = ("把标好的尺寸整理清爽：平行尺寸线等距排开，挤在一起的小数字错开避让。\n"
           "还能找出被手工改过数字的尺寸并恢复真实值，批量锁定、解锁、文字复位。\n"
           "处理选中的尺寸；没选就处理当前视图里全部的。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def spread(offs, gap):
    """offs: 各条平行尺寸线的位置。最靠近构件的一条（第一条）不动，其余按顺序等距。返回每条要移动的距离。"""
    order = sorted(range(len(offs)), key=lambda i: offs[i])
    out = [0.0] * len(offs)
    for k, i in enumerate(order):
        out[i] = offs[order[0]] + k * gap - offs[i]
    return out


def text_width(s, h):
    """文字大致宽度：中文 1 倍字高，其他 0.62 倍。"""
    return sum(h if ord(c) > 255 else 0.62 * h for c in s)


def stagger(segs):
    """segs: [(段长, 文字宽)]。放不下的段按 1、2、1、2 层错开，放得下的回到 0 层。"""
    out, k = [], 0
    for l, w in segs:
        if w <= l * 0.95:
            out.append(0)
            k = 0
        else:
            k = 1 if k != 1 else 2
            out.append(k)
    return out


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
TITLE = "尺寸标注整理"


def dims(doc, uidoc):
    sel = [e for e in rk_sel(uidoc) if isinstance(e, DB.Dimension)]
    if not sel:
        sel = list(DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(DB.Dimension))
    return [d for d in sel if not isinstance(d, DB.SpotDimension) and d.View is not None]


def linear(ds):
    return [d for d in ds if isinstance(d.Curve, DB.Line)]


def num(d):
    p = d.DimensionType.get_Parameter(DB.BuiltInParameter.TEXT_SIZE)
    return p.AsDouble() if p is not None else 2.5 / RK_FT


def do_space():
    doc, uidoc = revit.doc, revit.uidoc
    ds = linear([e for e in rk_sel(uidoc) if isinstance(e, DB.Dimension)])
    if len(ds) < 2:
        forms.alert("请先选中两条以上平行的尺寸线（离构件最近的一条不动）。", title=TITLE)
        return
    c = rk_ask("dim-tidy-space", TITLE, "把选中的 %d 条尺寸线排成等间距，离构件最近的一条不动。" % len(ds), [
        ("g", "尺寸线间距（图纸毫米）", "edit", "8", ["6", "7", "8", "10"])], {"g": (1, 100)})
    if c is None:
        return
    g = c["g"]
    view = doc.ActiveView
    gap = g / RK_FT * view.Scale
    up = view.ViewDirection
    groups = []
    for d in ds:
        u = d.Curve.Direction
        for k in groups:
            if k[0].CrossProduct(u).GetLength() < 1e-6:
                k[1].append(d)
                break
        else:
            groups.append((u, [d]))
    jobs = []
    for u, xs in groups:
        n = up.CrossProduct(u).Normalize()
        offs = [d.Curve.Origin.DotProduct(n) for d in xs]
        # 构件在哪一侧：看各尺寸第一个参照的位置，拿不到时按先后
        side = 1
        for d in xs:
            for r in d.References:
                e = doc.GetElement(r.ElementId)
                bb = e.get_BoundingBox(view) if e is not None and not isinstance(e, DB.Grid) else None
                if bb is not None:
                    c = (bb.Min + bb.Max).Multiply(0.5).DotProduct(n)
                    side = 1 if c <= min(offs) else -1 if c >= max(offs) else side
                    break
            else:
                continue
            break
        mv = spread([o * side for o in offs], gap)
        jobs += [(d, n.Multiply(m * side)) for d, m in zip(xs, mv) if abs(m) > 1e-6]
    if not jobs:
        forms.alert("间距已经一致。", title=TITLE)
        return

    def go(j):
        DB.ElementTransformUtils.MoveElement(doc, j[0].Id, j[1])
    done, bad = rk_each(doc, "尺寸线等距", jobs, go, lambda j: "尺寸 %s" % thl_eid(j[0].Id))
    rk_report(TITLE, "移动了 %d 条尺寸线。" % len(done), bad, "Ctrl+Z 可撤销。")


def parts(d):
    """连续尺寸返回各段，单段尺寸返回它自己。"""
    return list(d.Segments) if d.NumberOfSegments > 1 else [d]


def do_stagger():
    doc, uidoc = revit.doc, revit.uidoc
    ds = linear(dims(doc, uidoc))
    if not ds:
        forms.alert("没有直线尺寸。", title=TITLE)
        return
    moved = [0]

    def go(d):
        h = num(d) * d.View.Scale
        ps = parts(d)
        lay = stagger([(p.Value or 0, text_width(p.ValueString or "", h)) for p in ps])
        n = None
        for p, k in zip(ps, lay):
            if not p.IsTextPositionAdjustable():
                continue
            p.ResetTextPosition()
            if k:
                doc.Regenerate()
                o, t = p.Origin, p.TextPosition
                if n is None:
                    n = d.View.ViewDirection.CrossProduct(d.Curve.Direction).Normalize()
                    if (t - o).DotProduct(n) < 0:
                        n = n.Negate()
                p.TextPosition = t + n.Multiply(k * 1.25 * h)
                moved[0] += 1
    done, bad = rk_each(doc, "尺寸文字避让", ds, go, lambda d: "尺寸 %s" % thl_eid(d.Id))
    rk_report(TITLE, "检查了 %d 条尺寸，移开了 %d 个放不下的数字。" % (len(done), moved[0]), bad, "Ctrl+Z 可撤销。")


def do_fake():
    doc, uidoc = revit.doc, revit.uidoc
    rows = []
    for d in DB.FilteredElementCollector(doc).OfClass(DB.Dimension):
        if isinstance(d, DB.SpotDimension) or d.View is None:
            continue
        for p in parts(d):
            if p.ValueOverride:
                rows.append(([rk_vlabel(d.View), p.ValueOverride, p.ValueString or "", "%s" % thl_eid(d.Id)], (d, p)))
    if not rows:
        forms.alert("整个项目没有被手工改过数字的尺寸。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "有 %d 处尺寸显示的不是真实值。双击跳过去看。" % len(rows), [("视图", 330), ("显示成", 180), ("真实值", 120), ("ID", 90)], rows, ["定位", "恢复真实值"])
    if not act or not pick:
        return
    if act == "定位":
        d = pick[0][0]
        uidoc.ActiveView = d.View
        rk_show(uidoc, [d])
        return

    def go(it):
        it[1].ValueOverride = ""
    done, bad = rk_each(doc, "恢复尺寸真实值", pick, go, lambda it: "尺寸 %s" % thl_eid(it[0].Id))
    rk_report(TITLE, "恢复了 %d 处。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_lock(on):
    doc, uidoc = revit.doc, revit.uidoc
    ds = [d for d in dims(doc, uidoc) if d.IsLocked != on]
    if not ds or not rk_yes("%s %d 条尺寸？%s" % ("锁定" if on else "解锁", len(ds), "\n锁定后被标的构件间距固定，移动一个另一个会跟着动。" if on else ""), TITLE):
        if not ds:
            forms.alert("没有需要%s的尺寸。" % ("锁定" if on else "解锁"), title=TITLE)
        return

    def go(d):
        d.IsLocked = on
    done, bad = rk_each(doc, "锁定尺寸" if on else "解锁尺寸", ds, go, lambda d: "尺寸 %s" % thl_eid(d.Id))
    rk_report(TITLE, "%s了 %d 条。" % ("锁定" if on else "解锁", len(done)), bad, "Ctrl+Z 可撤销。")


def do_reset():
    doc, uidoc = revit.doc, revit.uidoc

    def go(d):
        for p in parts(d):
            if p.IsTextPositionAdjustable():
                p.ResetTextPosition()
    done, bad = rk_each(doc, "尺寸文字复位", linear(dims(doc, uidoc)), go, lambda d: "尺寸 %s" % thl_eid(d.Id))
    rk_report(TITLE, "复位了 %d 条尺寸的文字。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    rk_menu(TITLE, [("小数字错开避让", do_stagger), ("平行尺寸线等距排开（先选中）", do_space), ("找出改过数字的尺寸", do_fake), ("尺寸文字全部复位", do_reset),
                    ("批量锁定", lambda: do_lock(True)), ("批量解锁", lambda: do_lock(False))])


if __name__ == "__main__":
    main()
