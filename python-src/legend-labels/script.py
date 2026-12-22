# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图例构件\n批量标注"
__author__ = "tianheluo"
__doc__ = ("在当前图例视图里，给每个图例构件下方写上它的类型标记、类型名称或项目里的数量，门窗表、设备图例不用再一个个手打。\n"
           "再运行一次会更新已写的文字（构件下方原有的那条文字直接改内容），数量随模型变化重新统计；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================

MODES = ["类型标记", "类型名称", "族名：类型名", "类型标记 + 数量", "类型名称 + 数量", "只写数量"]


def label_text(mode, mark, type_name, family_name, count):
    """按模式拼出要写的文字。没有类型标记时用类型名称兜底，免得出现空白。"""
    mark = (mark or "").strip()
    type_name = (type_name or "").strip()
    family_name = (family_name or "").strip()
    main = mark or type_name
    if mode == "类型标记":
        return main
    if mode == "类型名称":
        return type_name or mark
    if mode == "族名：类型名":
        return "{}：{}".format(family_name, type_name) if family_name else type_name
    qty = "{} 个".format(count)
    if mode == "类型标记 + 数量":
        return "{}  {}".format(main, qty)
    if mode == "类型名称 + 数量":
        return "{}  {}".format(type_name or mark, qty)
    return qty


def label_point(box, gap):
    """box=(xmin, ymin, xmax, ymax)，返回构件正下方、隔 gap 的文字插入点（水平居中）。"""
    return ((box[0] + box[2]) / 2.0, box[1] - gap)


def find_label(box, points, zone, pad):
    """在构件下方 zone 高、左右各放宽 pad 的范围里找已有文字，返回离构件底边中点最近的那个下标，没有返回 None。
    points=[(x, y)] 是文字插入点。"""
    cx = (box[0] + box[2]) / 2.0
    best, bd = None, None
    for i, (x, y) in enumerate(points):
        if box[0] - pad <= x <= box[2] + pad and box[1] - zone <= y <= box[1] + pad:
            d = abs(x - cx) + abs(box[1] - y)
            if bd is None or d < bd:
                best, bd = i, d
    return best


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "图例构件批量标注"
MM = 1.0 / 304.8


def type_count(doc, type_ids):
    """项目里每个类型有多少实例（图例构件本身不算）。"""
    want = set(thl_eid(t) for t in type_ids)
    cnt = dict((k, 0) for k in want)
    legend_cat = thl_eid(DB.ElementId(DB.BuiltInCategory.OST_LegendComponents))
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        try:
            tid = thl_eid(e.GetTypeId())
        except Exception:
            continue
        if tid in want:
            c = e.Category
            if c is None or thl_eid(c.Id) == legend_cat:
                continue
            cnt[tid] += 1
    return cnt


def type_info(doc, t):
    p = t.get_Parameter(DB.BuiltInParameter.WINDOW_TYPE_ID)
    mark = p.AsString() if p else ""
    name = DB.Element.Name.GetValue(t)
    fam = ""
    try:
        fam = t.FamilyName
    except Exception:
        pass
    return mark, name, fam


def main():
    doc = revit.doc
    view = doc.ActiveView
    if view.ViewType != DB.ViewType.Legend:
        forms.alert("请先打开一个图例视图再运行。", title=TITLE)
        return
    comps = list(DB.FilteredElementCollector(doc, view.Id).OfCategory(DB.BuiltInCategory.OST_LegendComponents)
                 .WhereElementIsNotElementType())
    if not comps:
        forms.alert("这个图例视图里没有图例构件。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(MODES, message="图例里有 {} 个构件，写什么？".format(len(comps)))
    if not mode:
        return
    ttypes = sorted(DB.FilteredElementCollector(doc).OfClass(DB.TextNoteType), key=lambda t: DB.Element.Name.GetValue(t))
    if not ttypes:
        forms.alert("项目里没有文字类型。", title=TITLE)
        return
    default_id = doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType)
    names = [DB.Element.Name.GetValue(t) for t in ttypes]
    order = sorted(range(len(ttypes)), key=lambda i: 0 if ttypes[i].Id == default_id else 1)
    pick = forms.SelectFromList.show([names[i] for i in order], title="新写的文字用哪个文字类型", button_name="确定")
    if not pick:
        return
    ttype = ttypes[names.index(pick)]

    right, up = view.RightDirection, view.UpDirection
    org = view.Origin
    scale = max(view.Scale, 1)

    def uv(p):
        q = p - org
        return q.DotProduct(right), q.DotProduct(up)

    items = []
    for c in comps:
        p = c.get_Parameter(DB.BuiltInParameter.LEGEND_COMPONENT)
        t = doc.GetElement(p.AsElementId()) if p else None
        bb = c.get_BoundingBox(view)
        if t is None or bb is None:
            continue
        xs, ys = [], []
        for x in (bb.Min.X, bb.Max.X):
            for y in (bb.Min.Y, bb.Max.Y):
                for z in (bb.Min.Z, bb.Max.Z):
                    u, v = uv(DB.XYZ(x, y, z))
                    xs.append(u)
                    ys.append(v)
        items.append((c, t, (min(xs), min(ys), max(xs), max(ys))))
    if not items:
        forms.alert("读不到图例构件的类型或范围。", title=TITLE)
        return
    counts = type_count(doc, [t.Id for _, t, _ in items]) if "数量" in mode else {}

    notes = list(DB.FilteredElementCollector(doc, view.Id).OfClass(DB.TextNote))
    pts = [uv(n.Coord) for n in notes]
    used = set()
    gap, zone, pad = 3 * MM * scale, 12 * MM * scale, 2 * MM * scale
    made = changed = 0
    opts = DB.TextNoteOptions(ttype.Id)
    opts.HorizontalAlignment = DB.HorizontalTextAlignment.Center
    with revit.Transaction(TITLE):
        for c, t, box in items:
            mark, name, fam = type_info(doc, t)
            text = label_text(mode, mark, name, fam, counts.get(thl_eid(t.Id), 0))
            if not text:
                continue
            free = [(pts[i] if i not in used else (1e18, 1e18)) for i in range(len(pts))]
            k = find_label(box, free, zone, pad)
            if k is not None:
                used.add(k)
                if notes[k].Text.rstrip("\r") != text:
                    notes[k].Text = text
                    changed += 1
                continue
            x, y = label_point(box, gap)
            pt = org + right.Multiply(x) + up.Multiply(y)
            DB.TextNote.Create(doc, view.Id, pt, text, opts)
            made += 1
    forms.alert("新写 {} 条，更新 {} 条。\n已有文字只要在构件正下方约 12 mm（图纸上）以内，就当作它的标注来更新。".format(made, changed), title=TITLE)


if __name__ == "__main__":
    main()
