# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "重叠重复\n构件清理"
__author__ = "tianheluo"
__doc__ = ("找出同一位置重复放置的构件（同类型、同位置、同方向，误差 1 mm 内），例如复制粘贴两次的门、柱、设备、管段。\n"
           "每组保留 ID 最小的一个，其余列出后可一键删除；也可以只选中它们自己检查。\n"
           "删除前确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def geo_key(type_id, pts, angle=0.0, tol=1.0 / 304.8):
    """pts: 定位点列表（点构件 1 个，线构件 2 个端点，端点顺序无关）。按 tol 取整成可比较的键。"""
    def r(p):
        return tuple(int(round(c / tol)) for c in p)
    ps = sorted(r(p) for p in pts)
    return (type_id, tuple(ps), int(round(angle * 1000)))


def find_dups(items):
    """items: [(id, key)] → [(保留id, [重复id...])]，按保留 id 排序。"""
    g = {}
    for i, k in items:
        g.setdefault(k, []).append(i)
    out = []
    for ids in g.values():
        if len(ids) > 1:
            ids = sorted(ids)
            out.append((ids[0], ids[1:]))
    return sorted(out)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "重叠重复构件清理"


def key_of(e):
    lc = e.Location
    tid = thl_eid(e.GetTypeId())
    if isinstance(lc, DB.LocationPoint):
        p = lc.Point
        ang = 0.0
        try:
            ang = lc.Rotation
        except Exception:
            pass
        host = thl_eid(e.Host.Id) if getattr(e, "Host", None) is not None else -1
        return geo_key((tid, host), [(p.X, p.Y, p.Z)], ang)
    if isinstance(lc, DB.LocationCurve):
        c = lc.Curve
        a, b = c.GetEndPoint(0), c.GetEndPoint(1)
        return geo_key(tid, [(a.X, a.Y, a.Z), (b.X, b.Y, b.Z)])
    return None


def main():
    doc, uidoc = revit.doc, revit.uidoc
    scope = forms.CommandSwitchWindow.show(["当前视图", "整个模型"], message="在哪里查找重复构件")
    if not scope:
        return
    col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if scope == "当前视图" else DB.FilteredElementCollector(doc)
    items, cat_of = [], {}
    for e in col.WhereElementIsNotElementType():
        if e.Category is None or e.Category.CategoryType != DB.CategoryType.Model or isinstance(e, DB.Group):
            continue
        try:
            if e.GroupId is not None and thl_eid(e.GroupId) > 0:
                continue                      # 组内构件不动
            k = key_of(e)
        except Exception:
            continue
        if k is not None:
            i = thl_eid(e.Id)
            items.append((i, (e.Category.Name, k)))
            cat_of[i] = e.Category.Name
    dups = find_dups(items)
    if not dups:
        forms.alert("没有发现重叠的重复构件（查了 {} 个）。".format(len(items)), title=TITLE)
        return
    extra = [i for _, ds in dups for i in ds]
    by_cat = {}
    for i in extra:
        by_cat[cat_of[i]] = by_cat.get(cat_of[i], 0) + 1
    summary = "\n".join("{}：{} 个".format(c, n) for c, n in sorted(by_cat.items(), key=lambda x: -x[1]))
    act = forms.CommandSwitchWindow.show(["删除多余的 {} 个".format(len(extra)), "只选中它们"],
                                         message="{} 组重复，多余 {} 个：\n{}".format(len(dups), len(extra), summary))
    if not act:
        return
    ids = List[DB.ElementId]([thl_make_eid(i) for i in extra])
    if act.startswith("只选中"):
        uidoc.Selection.SetElementIds(ids)
        return
    if not forms.alert("确定删除 {} 个重复构件吗？（每组保留 ID 最小的一个）".format(len(extra)), title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, 0
    with revit.Transaction(TITLE):
        for i in extra:
            try:
                eid = thl_make_eid(i)
                if doc.GetElement(eid) is not None:
                    doc.Delete(eid)
                    ok += 1
            except Exception:
                bad += 1
    forms.alert("已删除 {} 个{}。".format(ok, "，失败 {} 个".format(bad) if bad else ""), title=TITLE)


if __name__ == "__main__":
    main()
