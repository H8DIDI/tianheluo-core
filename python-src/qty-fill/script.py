# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "数量参数\n统一填写"
__author__ = "tianheluo"
__doc__ = ("给机电和其他构件的一个数字参数（如「数量」「工程量」）统一写入计量数：个体构件写 1，管道/风管/桥架/线管写长度（m），"
           "保温层/内衬写面积（m²），墙楼板可选写面积或体积。\n"
           "这样一张明细表就能把设备个数和管线米数加在一起出材料表。按类别勾选，先预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
LINEAR = ("管道", "风管", "电缆桥架", "线管", "软管", "软风管", "Pipes", "Ducts", "Cable Trays", "Conduits", "Flex")
SURFACE = ("隔热层", "内衬", "Insulation", "Lining")


def rule_for(cat, host_mode="面积"):
    """类别名 → 'len' / 'area' / 'vol' / 'one'。"""
    if any(k in cat for k in SURFACE):
        return "area"
    if any(k in cat for k in LINEAR):
        return "len"
    if any(k in cat for k in ("墙", "楼板", "屋顶", "天花板", "Walls", "Floors", "Roofs", "Ceilings")):
        return "vol" if host_mode == "体积" else "area"
    return "one"


def value_for(rule, length_ft, area_ft2, vol_ft3, digits=3):
    if rule == "len":
        return round(length_ft * 0.3048, digits)
    if rule == "area":
        return round(area_ft2 * 0.09290304, digits)
    if rule == "vol":
        return round(vol_ft3 * 0.028316846592, digits)
    return 1.0


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "数量参数统一填写"


def dbl(e, name):
    b = getattr(DB.BuiltInParameter, name, None)
    p = e.get_Parameter(b) if b is not None else None
    return p.AsDouble() if p is not None and p.HasValue else 0.0


def main():
    doc = revit.doc
    cats = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        c = e.Category
        if c is not None and c.CategoryType == DB.CategoryType.Model and thl_eid(e.GetTypeId()) > 0:
            cats.setdefault(c.Name, []).append(e)
    picked = forms.SelectFromList.show(sorted(cats), title="给哪些类别填数量", multiselect=True, button_name="下一步")
    if not picked:
        return
    elems = [e for c in picked for e in cats[c]]
    names = set()
    for e in elems[:50]:
        for p in e.Parameters:
            if not p.IsReadOnly and p.StorageType in (DB.StorageType.Double, DB.StorageType.Integer, DB.StorageType.String):
                names.add(p.Definition.Name)
    pname = forms.SelectFromList.show(sorted(names), title="写入哪个参数（数字或文字型实例参数）", button_name="下一步")
    if not pname:
        return
    host_mode = "面积"
    if any(rule_for(c) == "area" and not any(k in c for k in SURFACE) for c in picked):
        host_mode = forms.CommandSwitchWindow.show(["面积", "体积"], message="墙、楼板、屋顶、天花板按什么计量") or "面积"
    plan = []
    for e in elems:
        r = rule_for(e.Category.Name, host_mode)
        l = dbl(e, "CURVE_ELEM_LENGTH") or dbl(e, "INSTANCE_LENGTH_PARAM")
        a = dbl(e, "RBS_CURVE_SURFACE_AREA") if r == "area" and any(k in e.Category.Name for k in SURFACE) else dbl(e, "HOST_AREA_COMPUTED")
        v = value_for(r, l, a, dbl(e, "HOST_VOLUME_COMPUTED"))
        p = e.LookupParameter(pname)
        if p is not None and not p.IsReadOnly:
            plan.append((e, p, v, r))
    if not plan:
        forms.alert("这些构件上没有可写的「{}」。".format(pname), title=TITLE)
        return
    cnt = {}
    for _, _, _, r in plan:
        cnt[r] = cnt.get(r, 0) + 1
    lab = {"one": "个数 1", "len": "长度 m", "area": "面积 m²", "vol": "体积 m³"}
    if not forms.alert("将给 {} 个构件写「{}」：\n{}".format(len(plan), pname, "\n".join("{}：{} 个".format(lab[k], v) for k, v in cnt.items())),
                       title=TITLE, yes=True, no=True,
                       sub_msg="数字参数如果带单位（如长度型），会按 Revit 内部单位换算写入；建议用「数字」类型参数。"):
        return
    ok, bad = 0, 0
    with revit.Transaction(TITLE):
        for e, p, v, _ in plan:
            try:
                if p.StorageType == DB.StorageType.String:
                    p.Set("{:g}".format(v))
                elif p.StorageType == DB.StorageType.Integer:
                    p.Set(int(round(v)))
                else:
                    p.Set(float(v))
                ok += 1
            except Exception:
                bad += 1
    forms.alert("已写入 {} 个{}。".format(ok, "，失败 {} 个".format(bad) if bad else ""), title=TITLE)


if __name__ == "__main__":
    main()
