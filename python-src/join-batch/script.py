# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "批量连接\n取消连接"
__author__ = "tianheluo"
__doc__ = ("对选中的墙、楼板、梁、柱、基础批量处理几何连接：\n"
           "① 取消连接：去掉它们和指定类别（梁/柱/楼板/墙/基础）之间的连接与剪切；\n"
           "② 批量连接：找出和它们实际相交、但还没连接的指定类别构件，一次连上。\n"
           "先告诉你「将处理 N 对」再执行；一个事务，Ctrl+Z 可撤销；失败的对数单独列出。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def pair_key(a, b):
    """无序的一对 ID，用来去重（A-B 和 B-A 算同一对）。"""
    return (a, b) if a <= b else (b, a)


def unique_pairs(pairs):
    seen, out = set(), []
    for a, b in pairs:
        if a == b:
            continue
        k = pair_key(a, b)
        if k not in seen:
            seen.add(k)
            out.append(k)
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "批量连接 / 取消连接"
UNJOIN, JOIN = "取消连接", "批量连接相交的构件"
CATS = [
    ("结构框架（梁）", DB.BuiltInCategory.OST_StructuralFraming),
    ("结构柱", DB.BuiltInCategory.OST_StructuralColumns),
    ("建筑柱", DB.BuiltInCategory.OST_Columns),
    ("楼板", DB.BuiltInCategory.OST_Floors),
    ("墙", DB.BuiltInCategory.OST_Walls),
    ("结构基础", DB.BuiltInCategory.OST_StructuralFoundation),
    ("屋顶", DB.BuiltInCategory.OST_Roofs),
]


def _cat_int(e):
    return thl_eid(e.Category.Id) if e is not None and e.Category is not None else 0


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None and e.Category is not None and not isinstance(e, DB.ElementType)]
    if not sel:
        forms.alert("请先选中要处理的构件（墙、楼板、梁、柱、基础等）。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show([UNJOIN, JOIN], message="已选 {} 个构件".format(len(sel)))
    if not mode:
        return
    picked = forms.SelectFromList.show([c[0] for c in CATS], title="和哪些类别{}？（可多选）".format("取消连接" if mode == UNJOIN else "连接"),
                                       multiselect=True, button_name="下一步")
    if not picked:
        return
    bics = [b for n, b in CATS if n in picked]
    cat_ids = set(thl_eid(DB.Category.GetCategory(doc, b).Id) for b in bics if DB.Category.GetCategory(doc, b) is not None)
    sel_ids = set(thl_eid(e.Id) for e in sel)

    pairs = []
    if mode == UNJOIN:
        for e in sel:
            for nid in DB.JoinGeometryUtils.GetJoinedElements(doc, e):
                n = doc.GetElement(nid)
                if _cat_int(n) in cat_ids:
                    pairs.append((thl_eid(e.Id), thl_eid(nid)))
    else:
        flt = DB.ElementMulticategoryFilter(List[DB.BuiltInCategory](bics))
        for e in sel:
            try:
                near = DB.FilteredElementCollector(doc).WherePasses(flt).WhereElementIsNotElementType() \
                    .WherePasses(DB.ElementIntersectsElementFilter(e)).ToElementIds()
            except Exception:
                continue
            for nid in near:
                if not DB.JoinGeometryUtils.AreElementsJoined(doc, e, doc.GetElement(nid)):
                    pairs.append((thl_eid(e.Id), thl_eid(nid)))
    pairs = unique_pairs(pairs)
    if not pairs:
        forms.alert("没有需要{}的构件对。".format("取消连接" if mode == UNJOIN else "连接"), title=TITLE)
        return
    if not forms.alert("将{} {} 对构件。继续吗？".format("取消连接" if mode == UNJOIN else "连接", len(pairs)),
                       title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE + "：" + mode):
        for a, b in pairs:
            ea, eb = doc.GetElement(thl_make_eid(a)), doc.GetElement(thl_make_eid(b))
            try:
                if mode == UNJOIN:
                    DB.JoinGeometryUtils.UnjoinGeometry(doc, ea, eb)
                else:
                    DB.JoinGeometryUtils.JoinGeometry(doc, ea, eb)
                ok += 1
            except Exception as ex:
                bad.append("{} - {}：{}".format(a, b, ex))
    msg = "完成 {} 对。".format(ok)
    if bad:
        msg += "\n失败 {} 对（这两类构件 Revit 不允许连接，或一方被锁定）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
