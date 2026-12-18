# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型巡检\n视点"
__author__ = "tianheluo"
__doc__ = ("像无人机巡检一样把模型「飞」一遍：收集 Revit 警告、管线没接上的开口端，按楼层和位置聚成若干个巡检点，\n"
           "每个点自动建一张带剖面框的三维视图、把问题构件标红，按问题多少排序。\n"
           "看完一个点跳下一个点，也能导出 Excel 问题清单。会新建三维视图（可撤销，可一键清掉本插件建的视图）。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math

PREFIX = "THL巡检"


def level_of(z, levels):
    """z（同单位）所在楼层：取标高 ≤ z+容差 的最高一层；都比它高就取最低层。levels: [(标高, 名)] 已排序。"""
    if not levels:
        return ""
    name = levels[0][1]
    for el, nm in levels:
        if el <= z + 0.5:
            name = nm
    return name


def cluster(issues, cell):
    """issues: [{"pt": (x, y, z), "level": 名, ...}] → {(楼层, i, j): [issue, ...]}，按 cell × cell 的方格分组。"""
    out = {}
    for it in issues:
        x, y, z = it["pt"]
        k = (it.get("level", ""), int(math.floor(x / cell)), int(math.floor(y / cell)))
        out.setdefault(k, []).append(it)
    return out


def merge_small(groups, min_n):
    """问题太少的格子并到同楼层相邻、问题最多的格子里，免得巡检点太碎。"""
    keys = sorted(groups, key=lambda k: -len(groups[k]))
    for k in reversed(keys):
        if k not in groups or len(groups[k]) >= min_n:
            continue
        best = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                n = (k[0], k[1] + dx, k[2] + dy)
                if n != k and n in groups and (best is None or len(groups[n]) > len(groups[best])):
                    best = n
        if best is not None:
            groups[best].extend(groups.pop(k))
    return groups


def box_of(items, margin):
    xs = [it["pt"][0] for it in items]
    ys = [it["pt"][1] for it in items]
    zs = [it["pt"][2] for it in items]
    for it in items:
        b = it.get("box")
        if b:
            xs += [b[0], b[3]]
            ys += [b[1], b[4]]
            zs += [b[2], b[5]]
    return (min(xs) - margin, min(ys) - margin, min(zs) - margin, max(xs) + margin, max(ys) + margin, max(zs) + margin)


def plan_stops(issues, cell, margin, max_stops, min_n=2):
    """→ [{"level", "items", "box", "kinds": {类型: 数}}]，按问题数从多到少，最多 max_stops 个。"""
    groups = merge_small(cluster(issues, cell), min_n)
    stops = []
    for k, items in groups.items():
        kinds = {}
        for it in items:
            kinds[it["kind"]] = kinds.get(it["kind"], 0) + 1
        stops.append({"level": k[0], "items": items, "box": box_of(items, margin), "kinds": kinds})
    stops.sort(key=lambda s: (-len(s["items"]), s["level"], s["box"][0], s["box"][1]))
    return stops[:max_stops]


def stop_name(i, stop, where):
    top = sorted(stop["kinds"].items(), key=lambda kv: -kv[1])[0][0]
    return "%s %02d · %s%s · %d 项（%s）" % (PREFIX, i + 1, stop["level"] or "无楼层", (" " + where) if where else "",
                                           len(stop["items"]), top)


def safe_view_name(name):
    for ch in "{}[]|;<>?`~:\\":
        name = name.replace(ch, " ")
    return name.strip()


def dedupe_ids(items):
    seen = set()
    out = []
    for it in items:
        for e in it.get("ids", []):
            if e not in seen:
                seen.add(e)
                out.append(e)
    return out


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py

import System
from System.Collections.Generic import List

TITLE = "模型巡检视点"
FT = 304.8
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "模型巡检设置.json")
DEFAULTS = {"warnings": True, "open_ends": True, "cell": 15.0, "margin": 1.5, "max_stops": 20, "min_n": 2}


def load_settings():
    d = dict(DEFAULTS)
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_settings(d):
    try:
        if not os.path.isdir(os.path.dirname(SETTINGS)):
            os.makedirs(os.path.dirname(SETTINGS))
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def ask(cur):
    fields = [
        {"key": "h1", "label": "巡检什么", "kind": "header"},
        {"key": "warnings", "label": "Revit 警告", "kind": "bool", "hint": "重叠、房间不闭合、标识重复等 Revit 自己报的警告。"},
        {"key": "open_ends", "label": "管线开口端", "kind": "bool", "hint": "管道、风管、线管、桥架末端没接任何东西。"},
        {"key": "h2", "label": "巡检点怎么分", "kind": "header"},
        {"key": "cell", "label": "巡检格子大小 (m)", "kind": "num", "min": 3, "max": 200, "hint": "同一楼层里这么大范围内的问题算一个巡检点。"},
        {"key": "margin", "label": "剖面框外扩 (m)", "kind": "num", "min": 0, "max": 50},
        {"key": "max_stops", "label": "最多几个巡检点", "kind": "num", "min": 1, "max": 100, "int": True},
        {"key": "min_n", "label": "少于几项就并到旁边", "kind": "num", "min": 1, "max": 20, "int": True},
    ]
    return su_fields_dialog(TITLE, "每个巡检点会新建一张三维视图（名字以「%s」开头），问题构件标红。可以随时一键清掉这些视图。" % PREFIX,
                            fields, cur, DEFAULTS, height=520)


def _levels(doc):
    lv = sorted(((l.Elevation, l.Name) for l in DB.FilteredElementCollector(doc).OfClass(DB.Level)), key=lambda t: t[0])
    return lv


def _center(e):
    bb = e.get_BoundingBox(None)
    if bb is None:
        loc = getattr(e, "Location", None)
        if isinstance(loc, DB.LocationPoint):
            p = loc.Point
            return (p.X, p.Y, p.Z), None
        if isinstance(loc, DB.LocationCurve):
            p = loc.Curve.Evaluate(0.5, True)
            return (p.X, p.Y, p.Z), None
        return None, None
    c = (bb.Min + bb.Max) / 2.0
    return (c.X, c.Y, c.Z), (bb.Min.X, bb.Min.Y, bb.Min.Z, bb.Max.X, bb.Max.Y, bb.Max.Z)


def collect(doc, cfg):
    levels = _levels(doc)
    issues = []
    if cfg.get("warnings"):
        for w in doc.GetWarnings():
            ids = list(w.GetFailingElements())
            text = w.GetDescriptionText()
            pts = []
            boxes = []
            for i in ids:
                e = doc.GetElement(i)
                if e is None:
                    continue
                c, b = _center(e)
                if c is not None:
                    pts.append(c)
                    boxes.append(b)
            if not pts:
                continue
            x = sum(p[0] for p in pts) / len(pts)
            y = sum(p[1] for p in pts) / len(pts)
            z = sum(p[2] for p in pts) / len(pts)
            box = None
            bs = [b for b in boxes if b]
            if bs:
                box = (min(b[0] for b in bs), min(b[1] for b in bs), min(b[2] for b in bs),
                       max(b[3] for b in bs), max(b[4] for b in bs), max(b[5] for b in bs))
            issues.append({"kind": "警告", "text": text, "pt": (x, y, z), "box": box,
                           "ids": [thl_eid(i) for i in ids], "level": level_of(z, levels)})
    if cfg.get("open_ends"):
        for e in DB.FilteredElementCollector(doc).OfClass(DB.MEPCurve).WhereElementIsNotElementType():
            try:
                cm = e.ConnectorManager
            except Exception:
                continue
            if cm is None:
                continue
            for c in cm.Connectors:
                try:
                    if c.ConnectorType != DB.ConnectorType.End or c.IsConnected:
                        continue
                    p = c.Origin
                except Exception:
                    continue
                issues.append({"kind": "开口端", "text": "%s 末端没接东西" % (e.Category.Name if e.Category else "管线"),
                               "pt": (p.X, p.Y, p.Z), "box": None, "ids": [thl_eid(e.Id)], "level": level_of(p.Z, levels)})
    return issues


def _view_type(doc):
    for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType):
        if t.ViewFamily == DB.ViewFamily.ThreeDimensional:
            return t
    return None


def _solid_fill(doc):
    for fp in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        try:
            if fp.GetFillPattern().IsSolidFill:
                return fp
        except Exception:
            pass
    return None


def _red(doc):
    ogs = DB.OverrideGraphicSettings()
    red = DB.Color(230, 40, 40)
    ogs.SetProjectionLineColor(red)
    fp = _solid_fill(doc)
    if fp is not None:
        if hasattr(ogs, "SetSurfaceForegroundPatternId"):
            ogs.SetSurfaceForegroundPatternId(fp.Id)
            ogs.SetSurfaceForegroundPatternColor(red)
        else:
            ogs.SetProjectionFillPatternId(fp.Id)
            ogs.SetProjectionFillColor(red)
    return ogs


def _where(doc, stop):
    b = stop["box"]
    p = DB.XYZ((b[0] + b[3]) / 2.0, (b[1] + b[4]) / 2.0, (b[2] + b[5]) / 2.0)
    try:
        rm = doc.GetRoomAtPoint(p)
        if rm is not None:
            return rm.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or ""
    except Exception:
        pass
    return ""


def old_views(doc):
    return [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate and v.Name.startswith(PREFIX)]


def build(doc, stops, cfg):
    vt = _view_type(doc)
    if vt is None:
        raise Exception("工程里没有三维视图类型")
    ogs = _red(doc)
    taken = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    made = []
    for i, s in enumerate(stops):
        v = DB.View3D.CreateIsometric(doc, vt.Id)
        nm = safe_view_name(stop_name(i, s, _where(doc, s)))
        base, k = nm, 2
        while nm in taken:
            nm = "%s (%d)" % (base, k)
            k += 1
        taken.add(nm)
        try:
            v.Name = nm
        except Exception:
            pass
        b = s["box"]
        bb = DB.BoundingBoxXYZ()
        bb.Min = DB.XYZ(b[0], b[1], b[2])
        bb.Max = DB.XYZ(b[3], b[4], b[5])
        v.SetSectionBox(bb)
        c = DB.XYZ((b[0] + b[3]) / 2.0, (b[1] + b[4]) / 2.0, (b[2] + b[5]) / 2.0)
        fwd = DB.XYZ(-1, 1, -1).Normalize()
        eye = c - fwd * 50.0
        up = fwd.CrossProduct(DB.XYZ.BasisZ).CrossProduct(fwd).Normalize()
        try:
            v.SetOrientation(DB.ViewOrientation3D(eye, up, fwd))
        except Exception:
            pass
        for n in dedupe_ids(s["items"]):
            try:
                v.SetElementOverrides(thl_make_eid(n), ogs)
            except Exception:
                pass
        made.append((v, s))
    return made


def export(stops_made, path):
    rows = [["巡检点", "视图", "楼层", "类型", "说明", "构件 ID"]]
    for i, (v, s) in enumerate(stops_made):
        for it in s["items"]:
            rows.append([i + 1, v.Name, s["level"], it["kind"], it["text"], ", ".join(str(x) for x in it["ids"])])
    xlsx_write(path, [("巡检清单", rows, {"widths": [8, 46, 14, 10, 70, 30], "header_rows": 1})])


def tour(doc, uidoc, made):
    names = [v.Name for v, _ in made]
    while True:
        got = forms.SelectFromList.show(names + ["导出 Excel 问题清单", "结束"], title="去哪个巡检点？（打开视图并选中问题构件）", multiselect=False)
        if not got or got == "结束":
            return
        if got == "导出 Excel 问题清单":
            path = forms.save_file(file_ext="xlsx", default_name="模型巡检清单.xlsx", title=TITLE)
            if path:
                export(made, path)
                forms.alert("已导出：\n" + path, title=TITLE)
            continue
        v, s = made[names.index(got)]
        uidoc.ActiveView = v
        ids = List[DB.ElementId]()
        for n in dedupe_ids(s["items"]):
            ids.Add(thl_make_eid(n))
        try:
            uidoc.Selection.SetElementIds(ids)
        except Exception:
            pass
        return


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    old = old_views(doc)
    opts = ["开始巡检"]
    if old:
        opts.append("清掉之前的 %d 个巡检视图" % len(old))
    opts.append("取消")
    pick = forms.CommandSwitchWindow.show(opts, message="收集问题 → 分成巡检点 → 每个点一张三维视图。")
    if not pick or pick == "取消":
        return
    if pick.startswith("清掉"):
        act = doc.ActiveView
        with revit.Transaction("清除巡检视图", doc=doc):
            n = 0
            for v in old:
                if act is not None and v.Id == act.Id:
                    continue
                doc.Delete(v.Id)
                n += 1
        forms.alert("已删除 %d 个巡检视图（当前打开的那个没删）。" % n, title=TITLE)
        return
    cfg = ask(load_settings())
    if not cfg:
        return
    save_settings(cfg)
    issues = collect(doc, cfg)
    if not issues:
        forms.alert("没发现问题：没有 Revit 警告，也没有没接上的管线末端。", title=TITLE)
        return
    cell = float(cfg["cell"]) * 1000.0 / FT
    margin = float(cfg["margin"]) * 1000.0 / FT
    stops = plan_stops(issues, cell, margin, int(cfg["max_stops"]), int(cfg["min_n"]))
    with revit.Transaction("建巡检视图", doc=doc):
        made = build(doc, stops, cfg)
    covered = sum(len(s["items"]) for s in stops)
    msg = "共发现 %d 个问题，排成 %d 个巡检点（覆盖 %d 个问题），已建好三维视图并把问题构件标红。" % (len(issues), len(made), covered)
    if covered < len(issues):
        msg += "\n还有 %d 个零散问题没排进巡检点，可调大「最多几个巡检点」。" % (len(issues) - covered)
    forms.alert(msg, title=TITLE)
    tour(doc, uidoc, made)


if __name__ == "__main__":
    main()
