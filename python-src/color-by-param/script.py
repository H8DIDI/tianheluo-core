# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按参数值\n着色"
__author__ = "tianheluo"
__doc__ = ("在当前视图里，按某个参数的值给构件上色：选类别、选参数，每个不同的值自动配一种颜色（实体填充 + 投影线）。\n"
           "用来一眼看出系统、楼层、防火等级、材质、施工阶段等的分布；会在桌面输出图例 CSV。\n"
           "「清除着色」只清掉本插件上过色的构件的视图替换。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
PALETTE = [(230, 25, 75), (60, 180, 75), (255, 225, 25), (0, 130, 200), (245, 130, 48), (145, 30, 180),
           (70, 240, 240), (240, 50, 230), (210, 245, 60), (250, 190, 212), (0, 128, 128), (220, 190, 255),
           (170, 110, 40), (255, 250, 200), (128, 0, 0), (170, 255, 195), (128, 128, 0), (255, 215, 180),
           (0, 0, 128), (128, 128, 128)]


def hsv_color(i, n):
    """超过调色板时按色相均分补色。"""
    import colorsys
    h = (i * 0.618033988749895) % 1.0
    r, g, b = colorsys.hsv_to_rgb(h, 0.65, 0.95)
    return (int(r * 255), int(g * 255), int(b * 255))


def assign_colors(values):
    """values: 不同的值（字符串）。空值固定灰色。返回 {值: (r,g,b)}，按值排序后分配，结果稳定。"""
    out, i = {}, 0
    for v in sorted(set(values), key=lambda s: (s == "", s)):
        if v == "":
            out[v] = (190, 190, 190)
            continue
        out[v] = PALETTE[i] if i < len(PALETTE) else hsv_color(i, len(values))
        i += 1
    return out


def legend_rows(groups, colors):
    """groups: {值: [id...]} → [(值或<空>, 数量, '#RRGGBB')]，数量多的在前。"""
    rows = []
    for v, ids in groups.items():
        r, g, b = colors[v]
        rows.append((v if v != "" else "<空>", len(ids), "#%02X%02X%02X" % (r, g, b)))
    rows.sort(key=lambda x: (-x[1], x[0]))
    return rows


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
import codecs
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py

TITLE = "按参数值着色"


def pval(e, name):
    p = e.LookupParameter(name)
    if p is None:
        try:
            t = e.Document.GetElement(e.GetTypeId())
            p = t.LookupParameter(name) if t is not None else None
        except Exception:
            p = None
    if p is None or not p.HasValue:
        return ""
    s = p.AsValueString()
    if s is None or s == "":
        s = p.AsString() if p.StorageType == DB.StorageType.String else s
    if (s is None or s == "") and p.StorageType == DB.StorageType.ElementId:
        el = e.Document.GetElement(p.AsElementId())
        s = el.Name if el is not None else ""
    return s or ""


def solid_fill(doc):
    for fp in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        try:
            if fp.GetFillPattern().IsSolidFill:
                return fp.Id
        except Exception:
            pass
    return None


def state_file():
    return script.get_document_data_file("color-by-param", "txt")


def main():
    doc, view = revit.doc, revit.doc.ActiveView
    mode = forms.CommandSwitchWindow.show(["按参数值着色", "清除着色"], message="当前视图：" + view.Name)
    if not mode:
        return
    if mode == "清除着色":
        ids = []
        if os.path.exists(state_file()):
            ids = [int(x) for x in open(state_file()).read().split() if x.strip().lstrip("-").isdigit()]
        if not ids:
            forms.alert("没有本插件上过色的记录。", title=TITLE)
            return
        n = 0
        with revit.Transaction("清除参数着色"):
            for i in ids:
                eid = thl_make_eid(i)
                if doc.GetElement(eid) is not None:
                    view.SetElementOverrides(eid, DB.OverrideGraphicSettings())
                    n += 1
        os.remove(state_file())
        forms.alert("已清除 {} 个构件的着色。".format(n), title=TITLE)
        return

    elems = [e for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType()
             if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model]
    cats = {}
    for e in elems:
        cats.setdefault(e.Category.Name, []).append(e)
    if not cats:
        forms.alert("当前视图里没有模型构件。", title=TITLE)
        return
    cat = forms.SelectFromList.show(sorted(cats), title="选类别（括号外是类别名）", button_name="下一步")
    if not cat:
        return
    items = cats[cat]
    names = set()
    for e in items[:50]:
        for p in e.Parameters:
            names.add(p.Definition.Name)
        t = doc.GetElement(e.GetTypeId())
        if t is not None:
            for p in t.Parameters:
                names.add(p.Definition.Name)
    pname = forms.SelectFromList.show(sorted(names), title="按哪个参数着色", button_name="着色")
    if not pname:
        return
    groups = {}
    for e in items:
        groups.setdefault(pval(e, pname), []).append(e.Id)
    colors = assign_colors(list(groups))
    rows = legend_rows(groups, colors)
    preview = "\n".join("{}  {}个  {}".format(*r) for r in rows[:20])
    if not forms.alert("「{}」按「{}」分成 {} 种值，共 {} 个构件：\n{}\n\n给它们上色吗？".format(
            cat, pname, len(groups), len(items), preview), title=TITLE, yes=True, no=True):
        return
    fill = solid_fill(doc)
    ok, bad = 0, 0
    done = []
    with revit.Transaction(TITLE):
        for v, ids in groups.items():
            r, g, b = colors[v]
            c = DB.Color(r, g, b)
            ogs = DB.OverrideGraphicSettings()
            ogs.SetProjectionLineColor(c)
            if fill is not None:
                if hasattr(ogs, "SetSurfaceForegroundPatternId"):      # 2019+
                    ogs.SetSurfaceForegroundPatternId(fill)
                    ogs.SetSurfaceForegroundPatternColor(c)
                    ogs.SetCutForegroundPatternId(fill)
                    ogs.SetCutForegroundPatternColor(c)
                else:
                    ogs.SetProjectionFillPatternId(fill)
                    ogs.SetProjectionFillColor(c)
            for i in ids:
                try:
                    view.SetElementOverrides(i, ogs)
                    done.append(thl_eid(i))
                    ok += 1
                except Exception:
                    bad += 1
    with open(state_file(), "w") as f:
        f.write("\n".join(str(i) for i in done))
    out = os.path.join(os.path.expanduser("~"), "Desktop", "参数着色图例_{}.csv".format(pname.replace("/", "_")))
    try:
        with codecs.open(out, "w", "utf-8-sig") as f:
            f.write("值,数量,颜色\n")
            for r in rows:
                f.write('"{}",{},{}\n'.format(r[0].replace('"', '""'), r[1], r[2]))
    except Exception:
        out = "（图例未能写到桌面）"
    forms.alert("已上色 {} 个构件{}。\n图例：{}".format(ok, "，失败 {} 个".format(bad) if bad else "", out), title=TITLE)


if __name__ == "__main__":
    main()
