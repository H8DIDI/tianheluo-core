# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管道坡度\n检查"
__author__ = "tianheluo"
__doc__ = ("检查重力管（排水、雨水、污水等）的坡度：列出坡度小于下限或大于上限的横管，导出 CSV 并选中。\n"
           "也可点选两个构件，量它们之间的高差、水平距离和坡度（%、‰、角度）。\n"
           "只读，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math as _m


def slope_of(p0, p1):
    """两点 (x,y,z) → (高差, 水平距离, 坡度小数)。水平距离为 0 时坡度为 None。"""
    dz = p1[2] - p0[2]
    run = _m.hypot(p1[0] - p0[0], p1[1] - p0[1])
    return dz, run, (abs(dz) / run if run > 1e-9 else None)


def classify(slope, lo, hi):
    """slope 小数，lo/hi 百分数。返回 '' / '偏小' / '偏大' / '立管'。"""
    if slope is None:
        return "立管"
    pct = slope * 100.0
    if pct < lo - 1e-9:
        return "偏小"
    if hi and pct > hi + 1e-9:
        return "偏大"
    return ""


def fmt_slope(s):
    if s is None:
        return "—"
    return "{:.2f}% / {:.1f}‰ / {:.2f}°".format(s * 100, s * 1000, _m.degrees(_m.atan(s)))


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import os
import codecs
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "管道坡度检查"
GRAVITY = ("排水", "污水", "废水", "雨水", "通气", "Sanitary", "Storm", "Waste", "Vent", "Drain")


def pt(e):
    lc = e.Location
    if isinstance(lc, DB.LocationPoint):
        p = lc.Point
    else:
        bb = e.get_BoundingBox(None)
        p = (bb.Min + bb.Max) / 2.0
    return (p.X, p.Y, p.Z)


def two_points():
    from Autodesk.Revit.UI.Selection import ObjectType
    uidoc = revit.uidoc
    a = uidoc.Selection.PickObject(ObjectType.Element, "点选第一个构件")
    b = uidoc.Selection.PickObject(ObjectType.Element, "点选第二个构件")
    pa, pb = pt(revit.doc.GetElement(a)), pt(revit.doc.GetElement(b))
    dz, run, s = slope_of(pa, pb)
    forms.alert("高差 {:.0f} mm，水平距离 {:.0f} mm\n坡度 {}".format(dz * 304.8, run * 304.8, fmt_slope(s)), title=TITLE)


def system_name(p):
    for bip in ("RBS_PIPING_SYSTEM_TYPE_PARAM", "RBS_SYSTEM_NAME_PARAM"):
        b = getattr(DB.BuiltInParameter, bip, None)
        if b is None:
            continue
        q = p.get_Parameter(b)
        if q is not None and q.HasValue:
            return q.AsValueString() or q.AsString() or ""
    return ""


def check_pipes():
    doc = revit.doc
    pipes = list(DB.FilteredElementCollector(doc).OfClass(DB.Plumbing.Pipe))
    systems = sorted(set(system_name(p) for p in pipes))
    default = [s for s in systems if any(k.lower() in s.lower() for k in GRAVITY)]
    picked = forms.SelectFromList.show(systems, title="检查哪些系统（重力管）" + ("，建议：" + "、".join(default[:4]) if default else ""),
                                       multiselect=True, button_name="下一步")
    if not picked:
        return
    c = rk_ask("pipe-slope", TITLE, "查所选系统里横管的坡度，立管不查。", [
        ("lo", "最小坡度（%）", "text", "0.5"), ("hi", "最大坡度（%，0 = 不查）", "text", "0"),
        ("short", "短于多少毫米的管不查", "text", "0"), ("csv", "把明细写到桌面 CSV", "check", True)],
        {"lo": (0, 100), "hi": (0, 100), "short": (0, 100000)}, "检查")
    if c is None:
        return
    lo, hi = c["lo"], c["hi"]
    bad = []
    for p in pipes:
        if system_name(p) not in picked:
            continue
        ln = p.Location.Curve
        if ln.Length * RK_FT < c["short"]:
            continue
        a, b = ln.GetEndPoint(0), ln.GetEndPoint(1)
        dz, run, sl = slope_of((a.X, a.Y, a.Z), (b.X, b.Y, b.Z))
        k = classify(sl, lo, hi)
        if k and k != "立管":
            bad.append((p, k, sl, run))
    if not bad:
        forms.alert("所选系统的横管坡度都在 {}% {} 范围内。".format(lo, "~ {}%".format(hi) if hi else "以上"), title=TITLE)
        return
    out = os.path.join(os.path.expanduser("~"), "Desktop", "管道坡度检查.csv")
    if c["csv"]:
        try:
            with codecs.open(out, "w", "utf-8-sig") as f:
                f.write("ID,系统,问题,坡度%,长度mm\n")
                for p, k, sl, run in bad:
                    f.write('{},"{}",{},{:.3f},{:.0f}\n'.format(thl_eid(p.Id), system_name(p), k, sl * 100, run * 304.8))
        except Exception:
            out = "（CSV 未能写到桌面）"
    else:
        out = "没有写 CSV"
    revit.uidoc.Selection.SetElementIds(List[DB.ElementId]([p.Id for p, _, _, _ in bad]))
    n_small = sum(1 for b in bad if b[1] == "偏小")
    forms.alert("{} 根管段坡度不合格（偏小 {}，偏大 {}），已选中。\n明细：{}".format(len(bad), n_small, len(bad) - n_small, out),
                title=TITLE)


def main():
    mode = forms.CommandSwitchWindow.show(["检查重力管坡度", "点选两个构件量坡度"], message=TITLE)
    if mode == "检查重力管坡度":
        check_pipes()
    elif mode:
        two_points()


if __name__ == "__main__":
    main()
