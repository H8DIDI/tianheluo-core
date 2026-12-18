# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "单价表\n造价估算"
__author__ = "tianheluo"
__doc__ = ("按类型统计工程量，配上你的单价表，算出分项和总造价。\n"
           "第一步导出「类别 / 族类型 / 计量单位 / 工程量 / 单价」表（墙楼板按面积、梁管线按长度、结构混凝土可选体积，其余按个数），在 Excel 里填单价；"
           "第二步读回，生成带合价和总计的造价表 CSV。单价表可以一直沿用，下次只需重新导出工程量再读入。\n"
           "只读，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def unit_for(cat, by_volume=False):
    """类别名 → 计量单位。"""
    area = ("墙", "楼板", "屋顶", "天花板", "幕墙", "Walls", "Floors", "Roofs", "Ceilings")
    length = ("梁", "结构框架", "管道", "风管", "电缆桥架", "线管", "栏杆", "Framing", "Pipes", "Ducts", "Cable Tray", "Conduits", "Railings")
    vol = ("结构基础", "结构柱", "Foundation", "Structural Columns")
    if by_volume and (any(k in cat for k in vol) or any(k in cat for k in area)):
        return "m3"
    if any(k in cat for k in area):
        return "m2"
    if any(k in cat for k in length):
        return "m"
    return "个"


def price_index(rows):
    """CSV 行（含表头 类别,族类型,单位,工程量,单价）→ {(类别,族类型,单位): 单价}；单价空或非数字的跳过。"""
    out = {}
    for r in rows[1:]:
        if len(r) < 5:
            continue
        try:
            out[(r[0], r[1], r[2])] = float(r[4].replace(",", "").strip())
        except ValueError:
            continue
    return out


def estimate(qty, prices):
    """qty: {(类别,族类型,单位): 数量} → (行列表 [(类别,族类型,单位,数量,单价,合价)], 总计, 缺单价的键列表)。"""
    rows, total, missing = [], 0.0, []
    for k in sorted(qty):
        q = qty[k]
        if k in prices:
            amt = q * prices[k]
            total += amt
            rows.append(k + (q, prices[k], amt))
        else:
            missing.append(k)
            rows.append(k + (q, None, None))
    return rows, total, missing


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import io
import csv
import codecs
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "单价表造价估算"
FT2M = 0.3048


def measure(e, unit):
    def dbl(bip):
        b = getattr(DB.BuiltInParameter, bip, None)
        p = e.get_Parameter(b) if b is not None else None
        return p.AsDouble() if p is not None and p.HasValue else 0.0
    if unit == "个":
        return 1.0
    if unit == "m":
        v = dbl("CURVE_ELEM_LENGTH")
        if not v:
            v = dbl("INSTANCE_LENGTH_PARAM")
        return v * FT2M
    if unit == "m2":
        return dbl("HOST_AREA_COMPUTED") * FT2M * FT2M
    return dbl("HOST_VOLUME_COMPUTED") * FT2M ** 3


def quantities(doc, cats, by_volume):
    qty = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        c = e.Category
        if c is None or c.Name not in cats:
            continue
        t = doc.GetElement(e.GetTypeId())
        if t is None:
            continue
        name = "{} : {}".format(getattr(t, "FamilyName", "") or "", revit.query.get_name(t))
        u = unit_for(c.Name, by_volume)
        k = (c.Name, name, u)
        qty[k] = qty.get(k, 0.0) + measure(e, u)
    return qty


def main():
    doc = revit.doc
    step = forms.CommandSwitchWindow.show(["① 导出工程量和单价表", "② 读入单价表，算造价"], message=TITLE)
    if not step:
        return
    present = sorted(set(e.Category.Name for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType()
                         if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model
                         and thl_eid(e.GetTypeId()) > 0))
    cats = forms.SelectFromList.show(present, title="统计哪些类别", multiselect=True, button_name="下一步")
    if not cats:
        return
    by_volume = forms.alert("墙、楼板、结构柱、基础按体积（m3）计量吗？", title=TITLE, yes=True, no=True,
                            sub_msg="选「否」按面积 / 个数计量")
    qty = quantities(doc, set(cats), by_volume)
    if step.startswith("①"):
        path = forms.save_file(file_ext="csv", default_name="{}_单价表.csv".format(doc.Title))
        if not path:
            return
        with io.open(path, "w", encoding="utf-8-sig", newline="") as f:
            w = csv.writer(f)
            w.writerow(["类别", "族类型", "单位", "工程量", "单价"])
            for k in sorted(qty):
                w.writerow(list(k) + ["{:.3f}".format(qty[k]), ""])
        forms.alert("已导出 {} 行：\n{}\n\n在「单价」列填好（已有单价表也可以直接用），再运行「② 读入单价表」。".format(len(qty), path), title=TITLE)
        return
    path = forms.pick_file(file_ext="csv")
    if not path:
        return
    with io.open(path, "r", encoding="utf-8-sig", newline="") as f:
        prices = price_index(list(csv.reader(f)))
    rows, total, missing = estimate(qty, prices)
    out = path[:-4] + "_造价.csv"
    with io.open(out, "w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(["类别", "族类型", "单位", "工程量", "单价", "合价"])
        for r in rows:
            w.writerow([r[0], r[1], r[2], "{:.3f}".format(r[3]),
                        "" if r[4] is None else r[4], "" if r[5] is None else "{:.2f}".format(r[5])])
        w.writerow(["总计", "", "", "", "", "{:.2f}".format(total)])
    msg = "总造价 {:,.2f}（{} 项）。\n造价表：{}".format(total, len(rows) - len(missing), out)
    if missing:
        msg += "\n\n{} 项没有单价（未计入）：\n".format(len(missing)) + "\n".join("{} / {}".format(k[0], k[1]) for k in missing[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
