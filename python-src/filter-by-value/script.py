# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按参数值\n批量建过滤器"
__author__ = "tianheluo"
__doc__ = ("选类别和参数，为当前视图里出现的每个参数值各建一个视图过滤器（名称自动生成，如「系统类型=给水」），"
           "加到当前视图并自动配色（投影线 + 实体填充）。\n"
           "和「按参数值着色」不同：过滤器是规则，以后新画的构件也会自动着色，还能用「视图过滤器复制」带到其他视图和样板。\n"
           "已有同名过滤器会直接复用。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
_BAD = '\\:{}[]|;<>?`~'


def filter_name(prefix, pname, value):
    """过滤器名不能含 \\ : { } [ ] | ; < > ? ` ~ ，替换成下划线；长度限制 100 字。"""
    s = "{}{}={}".format(prefix, pname, value if value != "" else "（空）")
    s = "".join("_" if ch in _BAD else ch for ch in s)
    return s[:100]


PALETTE = [(230, 25, 75), (60, 180, 75), (255, 225, 25), (0, 130, 200), (245, 130, 48), (145, 30, 180),
           (70, 240, 240), (240, 50, 230), (210, 245, 60), (250, 190, 212), (0, 128, 128), (170, 110, 40)]


def color_i(i):
    return PALETTE[i % len(PALETTE)]


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "按参数值批量建过滤器"


def make_rule(pid, storage, value, raw):
    F = DB.ParameterFilterRuleFactory
    if storage == DB.StorageType.String:
        try:
            return F.CreateEqualsRule(pid, value)                 # 2023+
        except Exception:
            return F.CreateEqualsRule(pid, value, True)           # 2018–2022
    if storage == DB.StorageType.Integer:
        return F.CreateEqualsRule(pid, int(raw))
    if storage == DB.StorageType.ElementId:
        return F.CreateEqualsRule(pid, raw)
    return F.CreateEqualsRule(pid, float(raw), 1e-6)


def main():
    doc = revit.doc
    view = doc.ActiveView
    if not view.AreGraphicsOverridesAllowed():
        forms.alert("当前视图不支持过滤器。", title=TITLE)
        return
    cats = {}
    for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType():
        c = e.Category
        if c is not None and c.CategoryType == DB.CategoryType.Model:
            cats.setdefault(c.Name, (c, []))[1].append(e)
    if not cats:
        forms.alert("当前视图里没有模型构件。", title=TITLE)
        return
    cname = forms.SelectFromList.show(sorted(cats), title="选类别", button_name="下一步")
    if not cname:
        return
    cat, elems = cats[cname]
    params = {}
    for p in elems[0].Parameters:
        d = p.Definition
        if p.StorageType in (DB.StorageType.String, DB.StorageType.Integer, DB.StorageType.ElementId, DB.StorageType.Double):
            params[d.Name] = p.Id
    pnames = sorted(params)
    first = next((n for n in ("系统类型", "系统分类", "类型", "标记") if n in params), pnames[0])
    styles = ["线和填充都上色", "只改填充", "只改线"]
    c = rk_ask("filter-by-value", TITLE, "「%s」在当前视图里有 %d 个。每个参数值建一个过滤器并配色。" % (cname, len(elems)), [
        ("p", "按哪个实例参数分", "combo", first, pnames),
        ("prefix", "过滤器名称前缀", "text", cname + "_"),
        ("style", "怎么上色", "combo", styles[0], styles),
        ("tr", "表面透明度 %", "text", "0"),
        ("lw", "投影线宽（0 = 不改）", "text", "0"),
        ("cut", "剖切面也上色", "check", False),
        ("keep", "视图里已有的过滤器不改颜色", "check", False)], {"tr": (0, 100), "lw": (0, 16)}, "建过滤器", fresh=("prefix",))
    if c is None:
        return
    pname, prefix = c["p"], c["prefix"]
    pid = params[pname]
    groups = {}
    storage = None
    for e in elems:
        p = e.LookupParameter(pname)
        if p is None:
            continue
        storage = p.StorageType
        if storage == DB.StorageType.String:
            raw = p.AsString() or ""
            label = raw
        elif storage == DB.StorageType.Integer:
            raw = p.AsInteger()
            label = p.AsValueString() or str(raw)
        elif storage == DB.StorageType.ElementId:
            raw = p.AsElementId()
            el = doc.GetElement(raw)
            label = el.Name if el is not None else str(thl_eid(raw))
        else:
            raw = round(p.AsDouble(), 6)
            label = p.AsValueString() or str(raw)
        groups.setdefault(label, raw)
    if not groups:
        forms.alert("这个参数在构件上没有值。", title=TITLE)
        return
    if len(groups) > 40 and not forms.alert("有 {} 个不同的值，会建 {} 个过滤器，继续吗？".format(len(groups), len(groups)),
                                            title=TITLE, yes=True, no=True):
        return
    existing = dict((f.Name, f) for f in DB.FilteredElementCollector(doc).OfClass(DB.ParameterFilterElement))
    solid = None
    for f in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        if f.GetFillPattern().IsSolidFill:
            solid = f.Id
            break
    cat_ids = List[DB.ElementId]([cat.Id])
    made, reused, bad = 0, 0, []
    with revit.Transaction(TITLE):
        for k, (label, raw) in enumerate(sorted(groups.items())):
            name = filter_name(prefix, pname, label)
            try:
                if name in existing:
                    pf = existing[name]
                    reused += 1
                else:
                    rule = make_rule(pid, storage, label if storage == DB.StorageType.String else raw, raw)
                    epf = DB.ElementParameterFilter(rule)
                    if hasattr(DB.ParameterFilterElement, "SetElementFilter"):      # 2019+
                        pf = DB.ParameterFilterElement.Create(doc, name, cat_ids, epf)
                    else:
                        pf = DB.ParameterFilterElement.Create(doc, name, cat_ids, List[DB.FilterRule]([rule]))
                    made += 1
                if view.IsFilterApplied(pf.Id):
                    if c["keep"]:
                        continue
                else:
                    view.AddFilter(pf.Id)
                r, g, b = color_i(k)
                col = DB.Color(r, g, b)
                ogs = DB.OverrideGraphicSettings()
                if c["style"] != styles[1]:
                    ogs.SetProjectionLineColor(col)
                    if c["cut"]:
                        ogs.SetCutLineColor(col)
                if c["lw"] >= 1:
                    ogs.SetProjectionLineWeight(int(c["lw"]))
                if c["tr"] > 0:
                    ogs.SetSurfaceTransparency(int(c["tr"]))
                if solid is not None and c["style"] != styles[2]:
                    new_api = hasattr(ogs, "SetSurfaceForegroundPatternId")      # 2019+
                    if new_api:
                        ogs.SetSurfaceForegroundPatternId(solid)
                        ogs.SetSurfaceForegroundPatternColor(col)
                    else:
                        ogs.SetProjectionFillPatternId(solid)
                        ogs.SetProjectionFillColor(col)
                    if c["cut"] and new_api:
                        ogs.SetCutForegroundPatternId(solid)
                        ogs.SetCutForegroundPatternColor(col)
                    elif c["cut"]:
                        ogs.SetCutFillPatternId(solid)
                        ogs.SetCutFillColor(col)
                view.SetFilterOverrides(pf.Id, ogs)
            except Exception as ex:
                bad.append("{}：{}".format(name, ex))
    msg = "新建 {} 个、复用 {} 个过滤器，已加到「{}」并配色。".format(made, reused, view.Name)
    if thl_eid(view.ViewTemplateId) > 0:
        msg += "\n注意：这个视图受视图样板控制，过滤器可能需要加到样板里才生效。"
    if bad:
        msg += "\n\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
