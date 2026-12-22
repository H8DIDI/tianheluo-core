# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件换标高\n位置不动"
__author__ = "tianheluo"
__doc__ = ("把选中构件的参照标高换成另一个标高，同时自动改偏移量，构件在空间里的位置不动。\n"
           "支持墙（底部约束）、楼板、天花板、屋顶、柱（底部和顶部）、梁、管道/风管/桥架/线管、门窗设备等族实例。\n"
           "也可以选「自动」，每个构件各自换到离它最近的标高，跨很多层一次改完。\n"
           "适合修正画错标高、调整楼层划分。先预览，一个事务，Ctrl+Z 可撤销；改完会核对位置，有移动的会列出。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def new_offset(old_offset, old_level_elev, new_level_elev):
    """绝对高度 = 标高 + 偏移，保持不变。"""
    return old_offset + old_level_elev - new_level_elev


def nearest_level(z, elevs, below=False, tol=1.0):
    """离高度 z 最近的标高下标。below=True 时只取 z 以下的（容差 tol，板面比标高低一点仍算本层）；都在上面就取最低的。"""
    if not elevs:
        return None
    if below:
        under = [i for i, e in enumerate(elevs) if e <= z + tol]
        if not under:
            return min(range(len(elevs)), key=lambda i: elevs[i])
        return max(under, key=lambda i: elevs[i])
    return min(range(len(elevs)), key=lambda i: (abs(elevs[i] - z), elevs[i]))


# 各类构件的（标高参数，偏移参数）对，按顺序尝试；同一构件可能有多对（柱的底和顶）
PAIRS = [
    ("WALL_BASE_CONSTRAINT", "WALL_BASE_OFFSET"),
    ("FAMILY_BASE_LEVEL_PARAM", "FAMILY_BASE_LEVEL_OFFSET_PARAM"),
    ("FAMILY_TOP_LEVEL_PARAM", "FAMILY_TOP_LEVEL_OFFSET_PARAM"),
    ("LEVEL_PARAM", "FLOOR_HEIGHTABOVELEVEL_PARAM"),
    ("LEVEL_PARAM", "CEILING_HEIGHTABOVELEVEL_PARAM"),
    ("ROOF_BASE_LEVEL_PARAM", "ROOF_LEVEL_OFFSET_PARAM"),
    ("INSTANCE_REFERENCE_LEVEL_PARAM", None),
    ("RBS_START_LEVEL_PARAM", "RBS_OFFSET_PARAM"),
    ("FAMILY_LEVEL_PARAM", "INSTANCE_ELEVATION_PARAM"),
    ("FAMILY_LEVEL_PARAM", "INSTANCE_FREE_HOST_OFFSET_PARAM"),
    ("SCHEDULE_LEVEL_PARAM", "INSTANCE_ELEVATION_PARAM"),
]


def pick_pairs(available, top_too):
    """available: 构件上存在且可写的参数名集合。返回要改的 (标高, 偏移) 对；同一个标高参数只用第一对。"""
    out, used = [], set()
    for lv, off in PAIRS:
        if lv not in available or lv in used:
            continue
        if off is not None and off not in available:
            continue
        if lv == "FAMILY_TOP_LEVEL_PARAM" and not top_too:
            continue
        out.append((lv, off))
        used.add(lv)
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "构件换标高（位置不动）"


def bip(name):
    return getattr(DB.BuiltInParameter, name, None)


def writable(e):
    have = set()
    for lv, off in PAIRS:
        for n in (lv, off):
            if n is None or n in have:
                continue
            b = bip(n)
            p = e.get_Parameter(b) if b is not None else None
            if p is not None and not p.IsReadOnly:
                have.add(n)
    return have


def pick_target(e, pair, auto, target, levels, elevs):
    """这一对参数要换到哪个标高。自动时按构件现在的绝对高度找。"""
    if auto is None:
        return target
    lv, off = pair
    old = e.Document.GetElement(e.get_Parameter(bip(lv)).AsElementId())
    if old is None:
        return None
    if off is not None:
        z = old.Elevation + e.get_Parameter(bip(off)).AsDouble()
    else:
        bb = e.get_BoundingBox(None)
        if bb is None:
            return None
        z = bb.Max.Z - levels[0].ProjectElevation + levels[0].Elevation     # 梁按顶面算
    below = auto == "below" and lv != "FAMILY_TOP_LEVEL_PARAM" and off is not None
    return levels[nearest_level(z, elevs, below)]


def zmin(e):
    bb = e.get_BoundingBox(None)
    return bb.Min.Z if bb is not None else None


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    elems = [e for e in elems if e is not None and e.Category is not None]
    if not elems:
        forms.alert("请先选中要换标高的构件。", title=TITLE)
        return
    levels = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.Elevation)
    labels = ["{}（{:.0f}）".format(l.Name, l.Elevation * 304.8) for l in levels]
    AUTO = ["自动：各自换到下面最近的标高", "自动：各自换到最近的标高（上下都算）"]
    pick = forms.SelectFromList.show(AUTO + labels, title="换到哪个标高", button_name="下一步")
    if not pick:
        return
    auto = None if pick in labels else ("below" if pick == AUTO[0] else "near")
    target = levels[labels.index(pick)] if auto is None else None
    elevs = [l.Elevation for l in levels]
    top_too = False
    if any("FAMILY_TOP_LEVEL_PARAM" in writable(e) for e in elems):
        top_too = forms.alert("柱的顶部标高也一起换吗？", title=TITLE, yes=True, no=True, sub_msg="选「否」只换底部标高")
    plan, skipped = [], []
    for e in elems:
        pairs = pick_pairs(writable(e), top_too)
        if not pairs:
            skipped.append("{}（{}）".format(e.Category.Name, thl_eid(e.Id)))
        else:
            plan.append((e, pairs))
    if not plan:
        forms.alert("选中的构件都不支持换标高：\n" + "\n".join(skipped[:10]), title=TITLE)
        return
    if not forms.alert("把 {} 个构件换到「{}」，位置不动。{}继续吗？".format(
            len(plan), target.Name if auto is None else "离各自最近的标高", "\n（另有 {} 个不支持，会跳过）\n".format(len(skipped)) if skipped else ""),
            title=TITLE, yes=True, no=True):
        return
    ok, bad, moved = 0, [], []
    with revit.Transaction(TITLE):
        before = dict((thl_eid(e.Id), zmin(e)) for e, _ in plan)
        for e, pairs in plan:
            try:
                # 先把每对要换到哪算好，免得改了一个影响另一个
                goal = [(p, pick_target(e, p, auto, target, levels, elevs)) for p in pairs]
                for (lv, off), to in goal:
                    lp = e.get_Parameter(bip(lv))
                    old_lv = doc.GetElement(lp.AsElementId())
                    if old_lv is None or to is None or old_lv.Id == to.Id:
                        continue
                    if off is not None:
                        op = e.get_Parameter(bip(off))
                        v = new_offset(op.AsDouble(), old_lv.Elevation, to.Elevation)
                        lp.Set(to.Id)
                        op.Set(v)
                    else:
                        lp.Set(to.Id)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
        doc.Regenerate()
        for e, _ in plan:
            z0, z1 = before.get(thl_eid(e.Id)), zmin(e)
            if z0 is not None and z1 is not None and abs(z1 - z0) > 1.0 / 304.8:
                moved.append("{}（{}）移动了 {:.0f} mm".format(e.Category.Name, thl_eid(e.Id), (z1 - z0) * 304.8))
    msg = "已换标高 {} 个。".format(ok)
    if moved:
        msg += "\n\n以下构件位置有变化，请检查（不满意可 Ctrl+Z）：\n" + "\n".join(moved[:10])
    if bad:
        msg += "\n\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    if skipped:
        msg += "\n\n跳过 {} 个不支持的构件。".format(len(skipped))
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
