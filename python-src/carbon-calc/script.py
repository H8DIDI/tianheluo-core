# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "建材碳排\n估算"
__author__ = "tianheluo"
__doc__ = ("按材质统计用量，乘上碳排放因子，估算建材生产阶段的碳排放，算出每平方米多少。\n"
           "因子按材质名字自动猜一遍，可以导出 Excel 改成你们项目用的，再导回来，会记住。\n"
           "方案比选、报告初稿用；正式报告请以认可的因子和核算软件为准。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
# (关键词, 因子, 单位, 密度 t/m³)。单位 m3 = 每立方米，t = 每吨，单位 kgCO2e。
# 常用参考值，参照《建筑碳排放计算标准》GB/T 51366-2019 附录 D 的常见取值，用前请核对。
FACTORS = [("C50", 385, "m3", 0), ("C30", 295, "m3", 0), ("钢筋", 2340, "t", 7.85), ("不锈钢", 6800, "t", 7.9), ("钢", 2050, "t", 7.85), ("铝", 20300, "t", 2.7), ("混凝土", 295, "m3", 0), ("砼", 295, "m3", 0),
           ("加气", 250, "m3", 0), ("砌块", 250, "m3", 0), ("砖", 336, "m3", 0), ("砂浆", 735 * 0.25, "t", 1.8), ("水泥", 735, "t", 1.8), ("玻璃", 1130, "t", 2.5), ("岩棉", 1980, "t", 0.14), ("聚苯", 5020, "t", 0.03),
           ("挤塑", 5020, "t", 0.035), ("石膏", 32.8, "t", 0.9), ("碎石", 2.18, "t", 1.6), ("砂", 2.51, "t", 1.5), ("木", 178, "m3", 0)]


def guess(name):
    """按材质名字猜因子：(因子, 单位, 密度, 依据)；猜不出返回 None。"""
    for k, f, u, d in FACTORS:
        if k.lower() in name.lower():
            return f, u, d, k
    return None


def carbon(vol, f, unit, dens):
    """kgCO2e"""
    return vol * f * (dens if unit == "t" else 1.0)


def read_table(rows):
    """因子表（材质, 体积, 因子, 单位, 密度）→ ({材质: [因子, 单位, 密度]}, 提示)。因子空着的跳过。"""
    out, bad = {}, []
    for r in rows[1:]:
        r = [("%s" % c).strip() for c in r] + [""] * 5
        if not r[0] or not r[2]:
            continue
        try:
            u = {"m³": "m3", "m3": "m3", "t": "t", "吨": "t"}[r[3].lower()]
            f, d = float(r[2]), float(r[4] or 0)
            if u == "t" and d <= 0:
                raise ValueError
            out[r[0]] = [f, u, d]
        except (KeyError, ValueError):
            bad.append(r[0])
    return out, bad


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
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

TITLE = "建材碳排估算"
HEAD = ["材质", "体积 m³", "碳排因子 kgCO₂e", "单位（m3 或 t）", "密度 t/m³"]


def volumes(doc):
    by = {}
    es = [e for e in rk_elems(doc) if e.Category.HasMaterialQuantities]
    with forms.ProgressBar(title="正在统计 {value}/{max_value}…", cancellable=True) as pb:
        for i, e in enumerate(es):
            if i % 100 == 0:
                if pb.cancelled:
                    return None
                pb.update_progress(i, len(es))
            for m in e.GetMaterialIds(False):
                v = e.GetMaterialVolume(m) * 0.0283168466
                if v > 0:
                    by[thl_eid(m)] = by.get(thl_eid(m), 0) + v
    return sorted([(doc.GetElement(thl_make_eid(k)).Name, v) for k, v in by.items()], key=lambda t: natural_key(t[0]))


def main():
    doc = revit.doc
    vs = volumes(doc)
    if vs is None:
        return
    if not vs:
        forms.alert("模型里没有带材质的实体构件。", title=TITLE)
        return
    mem = rk_load("carbon-calc", {})
    mine = mem.setdefault("f", {})
    ps = [f.get_Parameter(DB.BuiltInParameter.HOST_AREA_COMPUTED) for f in DB.FilteredElementCollector(doc).OfClass(DB.Floor)]
    fa = sum(p.AsDouble() for p in ps if p is not None) * 0.09290304
    r = rk_form(TITLE, "建筑面积默认填的是全部楼板面积之和，请改成实际的。", [("a", "建筑面积 m²", "text", "%.0f" % fa)], ok="计算")
    area = rk_num(r["a"], "建筑面积", 0) if r else None
    if area is None:
        return
    while True:
        rows, tot, miss, cells = [], 0.0, 0, []
        for n, v in vs:
            g = mine.get(n)
            src = "自己填的" if g else ""
            if not g:
                x = guess(n)
                g, src = (list(x[:3]), "按「%s」猜" % x[3]) if x else (None, "没有因子")
            c = carbon(v, *g) / 1000.0 if g else 0.0
            tot += c
            miss += 0 if g else 1
            cells.append([n, round(v, 3)] + (["%.10g" % g[0], g[1], "%.10g" % g[2] if g[2] else ""] if g else ["", "", ""]) + [round(c, 3), src])
        for c in sorted(cells, key=lambda t: -t[5]):
            rows.append((["%s" % c[0], "%.2f" % c[1], c[2], {"m3": "每 m³", "t": "每吨", "": ""}[c[3]], c[4], "%.2f" % c[5], "%.1f%%" % (c[5] / tot * 100) if tot else "", c[6]], c))
        act, _ = rk_table(TITLE, "合计约 %.1f tCO₂e%s。%s\n只算材料生产阶段，不含运输、施工和运行；因子是参考值，请核对后再用。" % (tot, "，每平方米 %.0f kg" % (tot * 1000 / area) if area else "", "有 %d 种材质没有因子，没有计入。" % miss if miss else ""),
                          [("材质", 260), ("体积 m³", 90), ("因子", 80), ("单位", 70), ("密度", 60), ("碳排 t", 90), ("占比", 60), ("因子来源", 120)], rows, ["导出因子表去改", "导回因子表", "导出结果"], size=(900, 620))
        if act is None:
            return
        if act == "导回因子表":
            p = forms.pick_file(file_ext="xlsx", title="选改好的因子表")
            if p:
                got, bad = read_table(xlsx_read(p)[0][1])
                mine.update(got)
                rk_save("carbon-calc", mem)
                rk_report(TITLE, "读入 %d 种材质的因子。" % len(got), ["%s：因子、单位或密度填得不对" % b for b in bad])
            continue
        path = forms.save_file(file_ext="xlsx", default_name="碳排因子表.xlsx" if act == "导出因子表去改" else "建材碳排估算_%s.xlsx" % rk_safe_file(doc.Title), title="保存到")
        if not path:
            continue
        if act == "导出因子表去改":
            xlsx_write(path, [("因子", [HEAD] + [c[:5] for c in cells], {"widths": [40, 12, 20, 18, 14]})])
        else:
            xlsx_write(path, [("碳排", [HEAD + ["碳排 tCO₂e", "因子来源"]] + sorted(cells, key=lambda t: -t[5]) + [["合计", "", "", "", "", round(tot, 2), ""], ["每平方米 kgCO₂e", "", "", "", "", round(tot * 1000 / area, 1) if area else "", ""]], {"widths": [40, 12, 20, 18, 14, 14, 18]})])
        forms.alert("已导出：\n%s" % path, title=TITLE)


if __name__ == "__main__":
    main()
