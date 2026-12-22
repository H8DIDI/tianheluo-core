# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "链接标高\n轴网核对"
__author__ = "tianheluo"
__doc__ = ("把本项目的标高、轴网和链接模型逐条比：缺哪条、名字不同、标高差多少、轴线偏了多少。\n"
           "勾选后可以把缺的复制过来、把名字改一致、把标高改成和链接一样。\n"
           "专业间提资换版后先跑一遍，免得后面全错。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def match_levels(mine, theirs, tol):
    """mine/theirs: [(键, 名字, 高度 mm)] → [(种类, 我的键, 对方键, 说明)]。先按名字配，再按高度配。"""
    out, used, left = [], set(), []
    by = dict((n, (k, z)) for k, n, z in theirs)
    for k, n, z in mine:
        if n in by:
            tk, tz = by[n]
            used.add(tk)
            if abs(tz - z) > tol:
                out.append(("标高不同", k, tk, "%s：本项目 %.0f，链接 %.0f，差 %+.0f mm" % (n, z, tz, z - tz)))
        else:
            left.append((k, n, z))
    for k, n, z in left:
        c = [(abs(tz - z), tk, tn) for tk, tn, tz in theirs if tk not in used and abs(tz - z) <= tol]
        if c:
            _, tk, tn = min(c)
            used.add(tk)
            out.append(("名字不同", k, tk, "本项目叫「%s」，链接叫「%s」（%.0f）" % (n, tn, z)))
        else:
            out.append(("链接里没有", k, None, "%s（%.0f）" % (n, z)))
    out += [("本项目缺", None, k, "%s（%.0f）" % (n, z)) for k, n, z in theirs if k not in used]
    return out


def line_off(a, b):
    """两条平面线段 ((x,y),(x,y))：返回 (夹角弧度, b 中点到 a 所在直线的距离)。"""
    import math
    (x1, y1), (x2, y2) = a
    dx, dy = x2 - x1, y2 - y1
    l = math.hypot(dx, dy)
    ex, ey = b[1][0] - b[0][0], b[1][1] - b[0][1]
    m = math.hypot(ex, ey)
    s = abs(dx * ey - dy * ex) / (l * m)
    mx, my = (b[0][0] + b[1][0]) / 2.0, (b[0][1] + b[1][1]) / 2.0
    return math.asin(min(1.0, s)), abs((mx - x1) * dy - (my - y1) * dx) / l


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
TITLE = "链接标高轴网核对"


def main():
    doc = revit.doc
    ls = [l for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance) if l.GetLinkDocument() is not None]
    if not ls:
        forms.alert("没有已载入的 Revit 链接。", title=TITLE)
        return
    lk = ls[0] if len(ls) == 1 else rk_pick(ls, lambda l: l.Name, "和哪个链接比")
    if lk is None:
        return
    d, tf = lk.GetLinkDocument(), lk.GetTotalTransform()
    F = lambda x, c: list(DB.FilteredElementCollector(x).OfClass(c))
    up = lambda l: tf.OfPoint(DB.XYZ(0, 0, l.ProjectElevation)).Z * RK_FT
    rows = []
    for kind, a, b, why in match_levels([(l.Id, l.Name, l.ProjectElevation * RK_FT) for l in F(doc, DB.Level)], [(l.Id, l.Name, up(l)) for l in F(d, DB.Level)], 1.0):
        rows.append((["标高", kind, why], ("标高", kind, a, b)))
    mine, other = dict((g.Name, g) for g in F(doc, DB.Grid)), dict((g.Name, g) for g in F(d, DB.Grid))
    seg = lambda c, t: tuple((p.X * RK_FT, p.Y * RK_FT) for p in ([t.OfPoint(c.GetEndPoint(i)) for i in (0, 1)] if t is not None else [c.GetEndPoint(i) for i in (0, 1)]))
    for n in sorted(set(mine) | set(other), key=natural_key):
        if n not in other:
            rows.append((["轴网", "链接里没有", n], ("轴网", "链接里没有", mine[n].Id, None)))
        elif n not in mine:
            rows.append((["轴网", "本项目缺", n], ("轴网", "本项目缺", None, other[n].Id)))
        else:
            a, b = mine[n].Curve, other[n].Curve
            if isinstance(a, DB.Line) and isinstance(b, DB.Line):
                ang, off = line_off(seg(a, None), seg(b, tf))
                if ang > 1e-4 or off > 1:
                    rows.append((["轴网", "位置不同", "%s：偏 %.0f mm%s" % (n, off, "，夹角 %.3f°" % (ang * 57.29578) if ang > 1e-4 else "")], ("轴网", "位置不同", mine[n].Id, other[n].Id)))
            elif isinstance(a, DB.Line) != isinstance(b, DB.Line):
                rows.append((["轴网", "位置不同", "%s：一条是直线，一条是弧线" % n], ("轴网", "位置不同", mine[n].Id, other[n].Id)))
    if not rows:
        forms.alert("标高和轴网与「%s」完全一致。" % lk.Name, title=TITLE)
        return
    act, pick = rk_table(TITLE, "和「%s」比，有 %d 处不一致。\n「按链接改」会做：缺的复制过来，名字不同的改名，标高不同的改高度（附着在上面的构件会跟着动）。轴线位置不同只列出，不自动挪。" % (lk.Name, len(rows)), [("种类", 60), ("问题", 100), ("说明", 560)], rows, ["按链接改勾选的", "选中本项目的"], size=(800, 580))
    if act == "选中本项目的":
        rk_select(revit.uidoc, [doc.GetElement(x[2]) for x in pick if x[2] is not None])
        return
    pick = [x for x in pick if x[1] in ("本项目缺", "名字不同", "标高不同")]
    if not act or not pick:
        return
    if any(x[1] == "标高不同" for x in pick) and not rk_yes("要改标高的高度，附着在这些标高上的墙、柱、楼板、管线都会跟着移动。确定吗？", TITLE):
        return
    miss = [x for x in pick if x[1] == "本项目缺"]

    def go(x):
        kind, what, a, b = x
        if what == "本项目缺":
            DB.ElementTransformUtils.CopyElements(d, rk_ids([d.GetElement(b)]), doc, tf, DB.CopyPasteOptions())
        elif what == "名字不同":
            doc.GetElement(a).Name = d.GetElement(b).Name
        else:
            l = doc.GetElement(a)
            l.Elevation = l.Elevation + (up(d.GetElement(b)) / RK_FT - l.ProjectElevation)
    done, bad = rk_each(doc, TITLE, pick, go, lambda x: d.GetElement(x[3]).Name)
    rk_report(TITLE, "处理了 %d 处。" % len(done), bad, "Ctrl+Z 可撤销。%s" % ("新复制来的标高没有平面视图，需要的话再建。" if miss else ""))


if __name__ == "__main__":
    main()
