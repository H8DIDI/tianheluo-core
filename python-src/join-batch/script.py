# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "批量连接\n取消连接"
__author__ = "tianheluo"
__doc__ = ("对选中的墙、楼板、梁、柱、基础批量处理几何连接：\n"
           "① 取消连接：去掉它们和指定类别（梁/柱/楼板/墙/基础）之间的连接与剪切；\n"
           "② 批量连接：找出和它们实际相交、但还没连接的指定类别构件，一次连上。\n"
           "③ 调整剪切次序：已经连上的，按「柱、梁、板、墙」谁先谁后，把剪反了的调过来；\n"
           "④ 墙端、梁端连接开关：两头一起允许或禁止自动连接。\n"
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


RULES = [
    ("柱 > 梁 > 板 > 墙", ["基础", "柱", "梁", "板", "墙"]),
    ("柱 > 墙 > 梁 > 板", ["基础", "柱", "墙", "梁", "板"]),
    ("墙 > 柱 > 梁 > 板", ["基础", "墙", "柱", "梁", "板"]),
    ("板 > 梁 > 柱 > 墙", ["基础", "板", "梁", "柱", "墙"]),
]


def should_cut(kind_a, kind_b, order):
    """按次序 a 该不该剪 b：该返回 True，反过来返回 False；同类或不在次序里返回 None（不管）。"""
    if kind_a == kind_b or kind_a not in order or kind_b not in order:
        return None
    return order.index(kind_a) < order.index(kind_b)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms
from Autodesk.Revit.DB.Structure import StructuralFramingUtils

# @include _shared/compat.py

TITLE = "批量连接 / 取消连接"
UNJOIN, JOIN = "取消连接", "批量连接相交的构件"
ORDER, END_ON, END_OFF = "调整谁剪谁（连接次序）", "墙端、梁端：允许连接", "墙端、梁端：禁止连接"
KINDS = [
    ("梁", DB.BuiltInCategory.OST_StructuralFraming), ("柱", DB.BuiltInCategory.OST_StructuralColumns),
    ("柱", DB.BuiltInCategory.OST_Columns), ("板", DB.BuiltInCategory.OST_Floors), ("墙", DB.BuiltInCategory.OST_Walls),
    ("基础", DB.BuiltInCategory.OST_StructuralFoundation),
]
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


def _kind(e):
    c = _cat_int(e)
    for k, b in KINDS:
        if c == int(b):
            return k
    return None


def fix_order(doc, sel):
    pick = forms.CommandSwitchWindow.show([r[0] for r in RULES], message="前面的剪后面的（基础最优先），选一种次序")
    if not pick:
        return
    order = dict(RULES)[pick]
    pairs = []
    for e in sel:
        for nid in DB.JoinGeometryUtils.GetJoinedElements(doc, e):
            pairs.append((thl_eid(e.Id), thl_eid(nid)))
    todo, right = [], 0
    for a, b in unique_pairs(pairs):
        ea, eb = doc.GetElement(thl_make_eid(a)), doc.GetElement(thl_make_eid(b))
        want = should_cut(_kind(ea), _kind(eb), order)
        if want is None:
            continue
        if DB.JoinGeometryUtils.IsCuttingElementInJoin(doc, ea, eb) == want:
            right += 1
        else:
            todo.append((a, b))
    if not todo:
        forms.alert("没有要调整的，{} 对次序都是对的。".format(right), title=TITLE)
        return
    if not forms.alert("有 {} 对剪反了，{} 对已经是对的。现在调过来吗？".format(len(todo), right), title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE + "：调整次序"):
        for a, b in todo:
            try:
                DB.JoinGeometryUtils.SwitchJoinOrder(doc, doc.GetElement(thl_make_eid(a)), doc.GetElement(thl_make_eid(b)))
                ok += 1
            except Exception as ex:
                bad.append("{} - {}：{}".format(a, b, ex))
    report(ok, bad, "对")


def set_ends(doc, sel, on):
    ok, bad, other = 0, [], 0
    with revit.Transaction(TITLE + "：" + (END_ON if on else END_OFF)):
        for e in sel:
            k = _kind(e)
            if isinstance(e, DB.Wall):
                fn = DB.WallUtils.AllowWallJoinAtEnd if on else DB.WallUtils.DisallowWallJoinAtEnd
            elif k == "梁" and isinstance(e, DB.FamilyInstance):
                fn = StructuralFramingUtils.AllowJoinAtEnd if on else StructuralFramingUtils.DisallowJoinAtEnd
            else:
                other += 1
                continue
            try:
                fn(e, 0)
                fn(e, 1)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    report(ok, bad, "个", "\n另有 {} 个不是墙或梁，没有动。".format(other) if other else "")


def report(ok, bad, unit, more=""):
    msg = "完成 {} {}。".format(ok, unit) + more
    if bad:
        msg += "\n失败 {} {}：\n".format(len(bad), unit) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None and e.Category is not None and not isinstance(e, DB.ElementType)]
    if not sel:
        forms.alert("请先选中要处理的构件（墙、楼板、梁、柱、基础等）。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show([UNJOIN, JOIN, ORDER, END_ON, END_OFF], message="已选 {} 个构件".format(len(sel)))
    if not mode:
        return
    if mode == ORDER:
        fix_order(doc, sel)
        return
    if mode in (END_ON, END_OFF):
        set_ends(doc, sel, mode == END_ON)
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
