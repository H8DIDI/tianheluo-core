# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图收藏\n与恢复"
__author__ = "tianheluo"
__doc__ = ("常用的视图、图纸加进收藏，下次点一下就打开，还能一次打开好几个。\n"
           "把现在开着的一组视图存下来，明天一键全部恢复。\n"
           "三维视图的视角和剖切框也能起名保存，随时调回来。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def toggle(lst, k):
    """有就去掉，没有就加上，返回新列表。"""
    return [x for x in lst if x != k] if k in lst else lst + [k]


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
import datetime

TITLE = "视图收藏与恢复"


def mem(doc):
    a = rk_load("view-state", {})
    return a, a.setdefault(doc.PathName or doc.Title, {})


def alive(doc, uids):
    return [v for v in (doc.GetElement(u) for u in uids) if v is not None and isinstance(v, DB.View)]


def lab(v):
    return ("图纸：" if isinstance(v, DB.ViewSheet) else "") + rk_vlabel(v)


def open_all(uidoc, vs):
    for v in vs:
        uidoc.ActiveView = v


def do_fav():
    doc, uidoc = revit.doc, revit.uidoc
    a, m = mem(doc)
    fav = m.setdefault("fav", [])
    vs = alive(doc, fav)
    if not vs:
        if rk_yes("还没有收藏。把当前视图「%s」加进收藏吗？" % lab(doc.ActiveView), TITLE):
            m["fav"] = [doc.ActiveView.UniqueId]
            rk_save("view-state", a)
        return
    on = doc.ActiveView.UniqueId in fav
    act, pick = rk_table(TITLE, "双击打开；勾选几个可以一起打开。", [("收藏的视图", 520)], [([lab(v)], v) for v in vs], ["打开", "取消收藏", "收藏当前视图" if not on else "取消收藏当前视图"], size=(640, 480))
    if act == "打开" and pick:
        open_all(uidoc, pick)
    elif act == "取消收藏" and pick:
        gone = set(v.UniqueId for v in pick)
        m["fav"] = [u for u in fav if u not in gone]
        rk_save("view-state", a)
    elif act and "当前视图" in act:
        m["fav"] = toggle(fav, doc.ActiveView.UniqueId)
        rk_save("view-state", a)


def ask_name(d):
    r = rk_form(TITLE, "", [("n", "名字", "edit", datetime.datetime.now().strftime("%m-%d %H:%M"), sorted(d))], ok="保存")
    return r["n"].strip() if r else ""


def do_group():
    doc, uidoc = revit.doc, revit.uidoc
    a, m = mem(doc)
    d = m.setdefault("grp", {})
    now = [doc.GetElement(u.ViewId) for u in uidoc.GetOpenUIViews()]
    rows = [([n, "%d" % len(u), "、".join(lab(v) for v in alive(doc, u))[:200]], n) for n, u in sorted(d.items())]
    act, pick = rk_table(TITLE, "现在开着 %d 个视图。" % len(now), [("名字", 160), ("视图数", 60), ("内容", 460)], rows, ["打开这一组", "保存现在开着的", "删除"], size=(740, 440))
    if act == "保存现在开着的":
        n = ask_name(d)
        if n:
            d[n] = [v.UniqueId for v in now if v is not None]
            rk_save("view-state", a)
    elif act == "打开这一组" and pick:
        open_all(uidoc, alive(doc, d[pick[0]]))
    elif act == "删除" and pick:
        for n in pick:
            d.pop(n, None)
        rk_save("view-state", a)


def do_cam():
    doc, uidoc = revit.doc, revit.uidoc
    v = doc.ActiveView
    if not isinstance(v, DB.View3D) or v.IsLocked:
        forms.alert("请在没有锁定的三维视图里用。", title=TITLE)
        return
    a, m = mem(doc)
    d = m.setdefault("cam", {})
    rows = [([n, "有剖切框" if s.get("box") else "", s.get("view", "")], n) for n, s in sorted(d.items())]
    act, pick = rk_table(TITLE, "调回到当前三维视图「%s」。" % v.Name, [("名字", 240), ("剖切框", 90), ("保存自", 200)], rows, ["调回", "保存现在的视角", "删除"], size=(620, 440))
    t = lambda p: [p.X, p.Y, p.Z]
    if act == "保存现在的视角":
        n = ask_name(d)
        if not n:
            return
        o = v.GetOrientation()
        s = {"view": v.Name, "eye": t(o.EyePosition), "up": t(o.UpDirection), "fwd": t(o.ForwardDirection)}
        if v.IsSectionBoxActive:
            b = v.GetSectionBox()
            f = b.Transform
            s["box"] = [t(b.Min), t(b.Max), t(f.Origin), t(f.BasisX), t(f.BasisY), t(f.BasisZ)]
        u = [x for x in uidoc.GetOpenUIViews() if x.ViewId == v.Id]
        if u:
            c = u[0].GetZoomCorners()
            s["zoom"] = [t(c[0]), t(c[1])]
        d[n] = s
        rk_save("view-state", a)
    elif act == "调回" and pick:
        s = d[pick[0]]
        X = lambda p: DB.XYZ(*p)
        with RkTx(doc, "调回视角"):
            if s.get("box"):
                b = DB.BoundingBoxXYZ()
                f = DB.Transform.Identity
                f.Origin, f.BasisX, f.BasisY, f.BasisZ = [X(p) for p in s["box"][2:]]
                b.Transform = f
                b.Min, b.Max = X(s["box"][0]), X(s["box"][1])
                v.SetSectionBox(b)
            else:
                v.IsSectionBoxActive = False
            v.SetOrientation(DB.ViewOrientation3D(X(s["eye"]), X(s["up"]), X(s["fwd"])))
        uidoc.RefreshActiveView()
        u = [x for x in uidoc.GetOpenUIViews() if x.ViewId == v.Id]
        if u and s.get("zoom"):
            u[0].ZoomAndCenterRectangle(X(s["zoom"][0]), X(s["zoom"][1]))
    elif act == "删除" and pick:
        for n in pick:
            d.pop(n, None)
        rk_save("view-state", a)


def main():
    rk_menu(TITLE, [("收藏的视图", do_fav), ("成组打开的视图（保存 / 恢复）", do_group), ("三维视角和剖切框（保存 / 调回）", do_cam)])


if __name__ == "__main__":
    main()
