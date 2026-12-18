# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "分层分类\n工程量汇总"
__author__ = "tianheluo"
__doc__ = ("按「楼层 × 类别 × 类型」汇总全模型（或当前视图）的构件数量、长度、面积、体积，导出 CSV（Excel 能直接打开），只读不改模型。\n"
           "每次汇总会在本机留一份快照，下次可以和上次比：哪些类别/类型数量变了、新增了、没了，方便核对改图前后的工程量。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def add_row(table, key, length=0.0, area=0.0, volume=0.0):
    """table: {(楼层, 类别, 类型): [数量, 长度, 面积, 体积]}"""
    r = table.setdefault(key, [0, 0.0, 0.0, 0.0])
    r[0] += 1
    r[1] += length
    r[2] += area
    r[3] += volume


def diff(old, new):
    """old/new: {"楼层|类别|类型": 数量}。返回 [(键, 旧, 新)]，只含变化项，按变化量从大到小。"""
    keys = set(old) | set(new)
    out = [(k, old.get(k, 0), new.get(k, 0)) for k in keys if old.get(k, 0) != new.get(k, 0)]
    out.sort(key=lambda t: (-abs(t[2] - t[1]), t[0]))
    return out


def to_rows(table, ft=304.8):
    """把英尺制的汇总表转成导出用的行（米 / 平方米 / 立方米，保留 3 位）。"""
    m, m2, m3 = ft / 1000.0, (ft / 1000.0) ** 2, (ft / 1000.0) ** 3
    rows = []
    for (lv, cat, typ), (n, L, A, V) in sorted(table.items()):
        rows.append([lv, cat, typ, n, round(L * m, 3), round(A * m2, 3), round(V * m3, 3)])
    return rows


# ============================================================
# Revit
# ============================================================
import io
import csv
import json
import os
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py

TITLE = "分层分类工程量汇总"
HEAD = ["楼层", "类别", "类型", "数量", "长度(m)", "面积(m²)", "体积(m³)"]
LEVEL_BIPS = [b for b in (getattr(DB.BuiltInParameter, n, None) for n in (
    "RBS_START_LEVEL_PARAM", "FAMILY_LEVEL_PARAM", "SCHEDULE_LEVEL_PARAM", "INSTANCE_REFERENCE_LEVEL_PARAM",
    "WALL_BASE_CONSTRAINT", "LEVEL_PARAM", "STAIRS_BASE_LEVEL_PARAM")) if b is not None]


def _level(doc, e):
    lid = e.LevelId
    if lid is None or lid == DB.ElementId.InvalidElementId:
        for b in LEVEL_BIPS:
            p = e.get_Parameter(b)
            if p is not None and p.StorageType == DB.StorageType.ElementId and p.AsElementId() != DB.ElementId.InvalidElementId:
                lid = p.AsElementId()
                break
    lv = doc.GetElement(lid) if lid is not None else None
    return lv.Name if isinstance(lv, DB.Level) else "（无楼层）"


def _num(e, bip):
    p = e.get_Parameter(bip)
    return p.AsDouble() if p is not None and p.HasValue and p.StorageType == DB.StorageType.Double else 0.0


def collect(doc, view):
    col = DB.FilteredElementCollector(doc, view.Id) if view is not None else DB.FilteredElementCollector(doc)
    table = {}
    for e in col.WhereElementIsNotElementType():
        c = e.Category
        if c is None or c.CategoryType != DB.CategoryType.Model or isinstance(e, (DB.Level, DB.Grid)):
            continue
        if e.ViewSpecific:
            continue
        t = doc.GetElement(e.GetTypeId())
        typ = revit.query.get_name(t) if t is not None else ""
        L = _num(e, DB.BuiltInParameter.CURVE_ELEM_LENGTH)
        if L == 0.0 and isinstance(e.Location, DB.LocationCurve):
            try:
                L = e.Location.Curve.Length
            except Exception:
                pass
        A = _num(e, DB.BuiltInParameter.HOST_AREA_COMPUTED)
        V = _num(e, DB.BuiltInParameter.HOST_VOLUME_COMPUTED)
        add_row(table, (_level(doc, e), c.Name, typ), L, A, V)
    return table


def main():
    doc = revit.doc
    scope = forms.CommandSwitchWindow.show(["全模型", "只统计当前视图里可见的"], message=TITLE)
    if not scope:
        return
    view = doc.ActiveView if scope != "全模型" else None
    table = collect(doc, view)
    if not table:
        forms.alert("没有可统计的模型构件。", title=TITLE)
        return
    rows = to_rows(table)
    snap_path = script.get_document_data_file("qty-summary", "json")
    old = {}
    if os.path.exists(snap_path):
        try:
            with io.open(snap_path, 'r', encoding='utf-8') as f:
                old = json.load(f).get(scope, {})
        except Exception:
            old = {}
    new = dict(("|".join(k), v[0]) for k, v in table.items())
    total = sum(v[0] for v in table.values())
    msg = "共 {} 个构件，{} 个楼层 × 类别 × 类型 组合。".format(total, len(table))
    opts = ["导出 CSV"]
    if old:
        opts.append("和上次汇总比较")
    opts.append("关闭")
    while True:
        pick = forms.CommandSwitchWindow.show(opts, message=msg)
        if pick == "导出 CSV":
            path = forms.save_file(file_ext='csv', default_name="工程量汇总.csv", title=TITLE)
            if path:
                with io.open(path, 'w', encoding='utf-8-sig', newline='') as f:
                    w = csv.writer(f)
                    w.writerow(HEAD)
                    w.writerows(rows)
                forms.alert("已导出 {} 行：\n{}".format(len(rows), path), title=TITLE)
        elif pick == "和上次汇总比较":
            d = diff(old, new)
            if not d:
                forms.alert("和上次相比，各楼层/类别/类型的数量都没有变化。", title=TITLE)
            else:
                lines = ["{}：{} → {}（{:+d}）".format(k.replace("|", " / "), a, b, b - a) for k, a, b in d[:30]]
                forms.alert("和上次相比有 {} 项数量变化：".format(len(d)), title=TITLE, sub_msg="\n".join(lines))
        else:
            break
    try:
        data = {}
        if os.path.exists(snap_path):
            with io.open(snap_path, 'r', encoding='utf-8') as f:
                data = json.load(f)
        data[scope] = new
        with io.open(snap_path, 'w', encoding='utf-8') as f:
            f.write(json.dumps(data, ensure_ascii=False))
    except Exception:
        pass


if __name__ == "__main__":
    main()
