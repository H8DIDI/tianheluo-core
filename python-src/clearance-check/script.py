# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "净高与覆土\n检查"
__author__ = "tianheluo"
__doc__ = ("管综出图前查两件事：\n"
           "① 净高：水管、风管、桥架、线管、梁的底面到下方楼板/地面还剩多高，够不够规定的净高；\n"
           "② 覆土：埋地的排管、水管顶面到上方路面/地面还有多厚，够不够规定的覆土（可按路面名称分别要求，如道路 1.2 m、其他 0.7 m）。\n"
           "沿每根管线每隔约 1 m 测一次取最小值，不满足的列清单、选中，可在当前视图标红，导出 Excel 报告。只读，不改构件。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

MODE_HEAD = "净高"
MODE_COVER = "覆土"
OK, BAD, MISS = "满足", "不满足", "没测到"


def parse_rules(lines, default_mm):
    """规则行：「关键字=毫米」，如「道路=1200」「风管=2400」「其他=700」。
    关键字「其他 / 默认 / *」改默认值。返回 ([(关键字, mm)], 默认 mm)；格式不对抛 ValueError。"""
    rules = []
    dft = float(default_mm)
    for raw in lines or []:
        for part in _re.split("[;；\n\r]+", raw or ""):
            part = part.strip()
            if not part:
                continue
            m = _re.match(r"^(.+?)\s*[=＝:：]\s*(-?\d+(?:\.\d+)?)\s*(mm|毫米)?$", part)
            if not m:
                raise ValueError("规则「%s」看不懂，格式是「关键字=毫米」，例如「道路=1200」。" % part)
            key, mm = m.group(1).strip(), float(m.group(2))
            if key in ("其他", "其它", "默认", "*"):
                dft = mm
            else:
                rules.append((key, mm))
    return rules, dft


def required_for(name, rules, default_mm):
    """名字里含哪个关键字就用哪条规则（先写的优先，不分大小写）；都不含用默认值。"""
    low = (name or "").lower()
    for key, mm in rules:
        if key.lower() in low:
            return mm
    return default_mm


def sample_ts(length, step, max_n=25, inset=0.05):
    """沿曲线取测点的归一化参数：两端各缩进一点（避开接头），中间按 step 等分，最多 max_n 个。"""
    if length <= 0:
        return [0.5]
    n = int(length / step) + 1 if step > 0 else 1
    n = max(2, min(max_n, n))
    a, b = inset, 1.0 - inset
    if length * (b - a) < 1e-6:
        return [0.5]
    return [a + (b - a) * i / float(n - 1) for i in range(n)]


def judge(measured_mm, required_mm):
    """(结论, 差值 mm)。差值 = 实测 − 要求，负数表示不够。"""
    if measured_mm is None:
        return MISS, None
    d = measured_mm - required_mm
    return (OK if d >= -0.5 else BAD), d


def is_mostly_vertical(p0, p1, ratio=0.7):
    dx, dy, dz = p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2]
    l = (dx * dx + dy * dy + dz * dz) ** 0.5
    return l > 1e-9 and abs(dz) / l > ratio


def summarize(rows):
    """rows: dict(cat, verdict, gap)。按类别汇总：[(类别, 检查数, 不满足数, 没测到数, 最差差值)]。"""
    agg = {}
    for r in rows:
        a = agg.setdefault(r["cat"], [0, 0, 0, None])
        a[0] += 1
        if r["verdict"] == BAD:
            a[1] += 1
        elif r["verdict"] == MISS:
            a[2] += 1
        if r.get("gap") is not None and (a[3] is None or r["gap"] < a[3]):
            a[3] = r["gap"]
    return [(k, v[0], v[1], v[2], v[3]) for k, v in sorted(agg.items())]


def sort_rows(rows):
    """不满足的排最前（差得越多越靠前），再是没测到的，最后满足的。"""
    order = {BAD: 0, MISS: 1, OK: 2}
    return sorted(rows, key=lambda r: (order.get(r["verdict"], 3), r["gap"] if r.get("gap") is not None else 0.0))


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import datetime
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py
# @include _shared/xlsx_lite.py

TITLE = "净高与覆土检查"
FT = 304.8
EPS = 0.02          # 英尺，射线起点离开构件表面一点点
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "净高覆土检查设置.json")
DEFAULTS = {"mode": MODE_HEAD, "scope": "view", "head_mm": 2200.0, "head_rules": ["风管=2400"],
            "cover_mm": 700.0, "cover_rules": ["道路=1200", "路面=1200"],
            "pipes": True, "ducts": True, "trays": True, "conduits": True, "framing": False,
            "step_m": 1.0, "links": True, "only_bad": True, "paint": True}

CATS = [("pipes", DB.BuiltInCategory.OST_PipeCurves, "水管"),
        ("ducts", DB.BuiltInCategory.OST_DuctCurves, "风管"),
        ("trays", DB.BuiltInCategory.OST_CableTray, "桥架"),
        ("conduits", DB.BuiltInCategory.OST_Conduit, "线管"),
        ("framing", DB.BuiltInCategory.OST_StructuralFraming, "梁/排管（结构框架）")]
PAINTED_FILE = "clearance-check-painted"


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


def ask(cur, has_sel):
    scope_choices = [("view", "当前视图里看得见的")]
    if has_sel:
        scope_choices.insert(0, ("sel", "当前选中的构件"))
    if cur.get("scope") not in [v for v, _ in scope_choices]:
        cur["scope"] = scope_choices[0][0]
    fields = [
        {"key": "h0", "label": "查什么", "kind": "header"},
        {"key": "mode", "label": "检查内容", "kind": "choice",
         "choices": [(MODE_HEAD, "净高：构件底 → 下方楼板/地面"), (MODE_COVER, "覆土：构件顶 → 上方路面/地面")]},
        {"key": "scope", "label": "范围", "kind": "choice", "choices": scope_choices},
        {"key": "pipes", "label": "水管", "kind": "bool"},
        {"key": "ducts", "label": "风管", "kind": "bool"},
        {"key": "trays", "label": "桥架", "kind": "bool"},
        {"key": "conduits", "label": "线管", "kind": "bool"},
        {"key": "framing", "label": "结构框架（梁、排管）", "kind": "bool", "hint": "查梁下净高、查结构框架做的排管覆土时勾上。"},
        {"key": "h1", "label": "净高要求", "kind": "header"},
        {"key": "head_mm", "label": "默认净高 (mm)", "kind": "num", "min": 0, "max": 20000},
        {"key": "head_rules", "label": "按名称另定", "kind": "lines", "rows": 3,
         "hint": "每行「关键字=毫米」，关键字在 类别/系统/类型名 里出现就用这条，如「风管=2400」「喷淋=2300」。"},
        {"key": "h2", "label": "覆土要求", "kind": "header"},
        {"key": "cover_mm", "label": "默认覆土 (mm)", "kind": "num", "min": 0, "max": 20000},
        {"key": "cover_rules", "label": "按上方地面名称另定", "kind": "lines", "rows": 3,
         "hint": "每行「关键字=毫米」，关键字在上方楼板/地形的 类型名或名称 里出现就用这条，如「道路=1200」。"},
        {"key": "h3", "label": "其他", "kind": "header"},
        {"key": "step_m", "label": "测点间距 (m)", "kind": "num", "min": 0.2, "max": 50, "hint": "每根构件沿长度每隔这么远测一次，取最小值。"},
        {"key": "links", "label": "也测链接模型里的楼板/地形", "kind": "bool"},
        {"key": "only_bad", "label": "清单只列不满足和没测到的", "kind": "bool"},
        {"key": "paint", "label": "在当前视图把不满足的标红", "kind": "bool", "hint": "只是视图里的图形替换，不改构件；再运行可一键清掉。"},
    ]
    return su_fields_dialog(TITLE, "沿每根构件每隔约 1 m 竖向打一条射线，量到上下的楼板/地面，取最小值和要求比较。只读，不改构件。",
                            fields, cur, DEFAULTS, height=660)


def _view3d(doc):
    v = doc.ActiveView
    if isinstance(v, DB.View3D) and not v.IsTemplate and not v.IsPerspective:
        return v
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not v.IsTemplate and not v.IsPerspective and v.Name in ("{3D}", "{三维}"):
            return v
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not v.IsTemplate and not v.IsPerspective:
            return v
    return None


def _surface_cats(mode):
    cats = [DB.BuiltInCategory.OST_Floors]
    names = ["OST_Toposolid", "OST_Topography", "OST_BuildingPad"]
    if mode == MODE_HEAD:
        cats.append(DB.BuiltInCategory.OST_StructuralFoundation)
    for n in names:
        b = thl_bic_by_name(n)
        if b is not None:
            cats.append(b)
    return List[DB.BuiltInCategory](cats)


def _pname(e, bip):
    try:
        p = e.get_Parameter(bip)
        if p is not None and p.HasValue:
            return p.AsValueString() or p.AsString() or ""
    except Exception:
        pass
    return ""


def _type_name(doc, e):
    try:
        t = doc.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    except Exception:
        return ""


def _describe(doc, e):
    sysname = _pname(e, DB.BuiltInParameter.RBS_SYSTEM_NAME_PARAM) or _pname(e, DB.BuiltInParameter.RBS_SYSTEM_CLASSIFICATION_PARAM)
    return sysname, _type_name(doc, e)


def _level_name(doc, e):
    try:
        lid = e.LevelId
        if lid is None or lid == DB.ElementId.InvalidElementId:
            p = e.get_Parameter(DB.BuiltInParameter.RBS_START_LEVEL_PARAM) or e.get_Parameter(DB.BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)
            lid = p.AsElementId() if p is not None else None
        lv = doc.GetElement(lid) if lid is not None else None
        return lv.Name if lv is not None else ""
    except Exception:
        return ""


def _half_height(e):
    for bip in (DB.BuiltInParameter.RBS_PIPE_OUTER_DIAMETER, DB.BuiltInParameter.RBS_CURVE_DIAMETER_PARAM,
                DB.BuiltInParameter.RBS_CURVE_HEIGHT_PARAM, DB.BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM,
                DB.BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM):
        try:
            p = e.get_Parameter(bip)
            if p is not None and p.HasValue and p.AsDouble() > 0:
                return p.AsDouble() / 2.0
        except Exception:
            pass
    bb = e.get_BoundingBox(None)
    return (bb.Max.Z - bb.Min.Z) / 2.0 if bb is not None else 0.0


def _hit_element(doc, ref):
    try:
        if ref.LinkedElementId != DB.ElementId.InvalidElementId:
            link = doc.GetElement(ref.ElementId)
            ldoc = link.GetLinkDocument()
            return ldoc.GetElement(ref.LinkedElementId) if ldoc is not None else None
        return doc.GetElement(ref.ElementId)
    except Exception:
        return None


def _surface_name(doc, ref):
    e = _hit_element(doc, ref)
    if e is None:
        return ""
    parts = []
    try:
        t = e.Document.GetElement(e.GetTypeId())
        if t is not None:
            parts.append(revit.query.get_name(t))
    except Exception:
        pass
    try:
        if e.Name and e.Name not in parts:
            parts.append(e.Name)
    except Exception:
        pass
    try:
        c = (e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString() or "")
        if c:
            parts.append(c)
    except Exception:
        pass
    return " / ".join(parts)


def _self_face_z(ri_self, x, y, z_from, up):
    """沿竖线打到构件自己的面，返回面的 z；打不到返回 None。"""
    try:
        vec = DB.XYZ(0, 0, 1) if up else DB.XYZ(0, 0, -1)
        h = ri_self.FindNearest(DB.XYZ(x, y, z_from), vec)
        if h is None:
            return None
        return z_from + h.Proximity if up else z_from - h.Proximity
    except Exception:
        return None


def collect(doc, uidoc, cfg):
    want = [(bic, label) for key, bic, label in CATS if cfg.get(key)]
    if not want:
        return []
    if cfg["scope"] == "sel":
        ids = list(uidoc.Selection.GetElementIds())
        elems = [doc.GetElement(i) for i in ids]
        out = []
        for e in elems:
            if e is None or e.Category is None:
                continue
            for b, label in want:
                if thl_eid(e.Category.Id) == int(b):
                    out.append((e, label))
        return out
    out = []
    for b, label in want:
        for e in DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(b).WhereElementIsNotElementType():
            out.append((e, label))
    return out


def measure(doc, v3, items, cfg, head_rules, head_dft, cover_rules, cover_dft):
    mode = cfg["mode"]
    ri_env = DB.ReferenceIntersector(DB.ElementMulticategoryFilter(_surface_cats(mode)), DB.FindReferenceTarget.Face, v3)
    ri_env.FindReferencesInRevitLinks = bool(cfg.get("links"))
    step = float(cfg.get("step_m", 1.0)) * 1000.0 / FT
    rows = []
    with forms.ProgressBar(title=TITLE, cancellable=True) as pb:
        for k, (e, label) in enumerate(items):
            if pb.cancelled:
                break
            pb.update_progress(k + 1, len(items))
            loc = getattr(e, "Location", None)
            curve = getattr(loc, "Curve", None) if loc is not None else None
            if curve is None:
                continue
            p0, p1 = curve.GetEndPoint(0), curve.GetEndPoint(1)
            if mode == MODE_HEAD and is_mostly_vertical((p0.X, p0.Y, p0.Z), (p1.X, p1.Y, p1.Z)):
                continue     # 立管不查净高
            sysname, tname = _describe(doc, e)
            desc = " ".join([label, sysname, tname])
            bb = e.get_BoundingBox(None)
            if bb is None:
                continue
            try:
                ri_self = DB.ReferenceIntersector(e.Id, DB.FindReferenceTarget.Face, v3)
            except Exception:
                ri_self = None
            hh = _half_height(e)
            best = None      # (实测 ft, 要求 mm, 点, 面名)
            for t in sample_ts(curve.Length, step):
                try:
                    p = curve.Evaluate(t, True)
                except Exception:
                    continue
                if mode == MODE_HEAD:
                    z = _self_face_z(ri_self, p.X, p.Y, bb.Min.Z - 1.0, True) if ri_self is not None else None
                    if z is None:
                        z = p.Z - hh
                    org = DB.XYZ(p.X, p.Y, z - EPS)
                    h = ri_env.FindNearest(org, DB.XYZ(0, 0, -1))
                    if h is None:
                        continue
                    val = h.Proximity + EPS
                    req = required_for(desc, head_rules, head_dft)
                    sname = _surface_name(doc, h.GetReference())
                else:
                    z = _self_face_z(ri_self, p.X, p.Y, bb.Max.Z + 1.0, False) if ri_self is not None else None
                    if z is None:
                        z = p.Z + hh
                    org = DB.XYZ(p.X, p.Y, z + EPS)
                    h = ri_env.FindNearest(org, DB.XYZ(0, 0, 1))
                    if h is None:
                        continue
                    val = h.Proximity + EPS
                    sname = _surface_name(doc, h.GetReference())
                    req = required_for(sname, cover_rules, cover_dft)
                if best is None or (val * FT - req) < (best[0] * FT - best[1]):
                    best = (val, req, p, sname)
            if best is None:
                req = required_for(desc, head_rules, head_dft) if mode == MODE_HEAD else cover_dft
                verdict, gap = judge(None, req)
                rows.append({"id": thl_eid(e.Id), "cat": label, "sys": sysname, "type": tname, "level": _level_name(doc, e),
                             "meas": None, "req": req, "gap": None, "verdict": verdict, "x": None, "y": None, "z": None,
                             "surface": "下方没找到楼板/地面" if mode == MODE_HEAD else "上方没找到路面/地面"})
                continue
            meas = best[0] * FT
            verdict, gap = judge(meas, best[1])
            rows.append({"id": thl_eid(e.Id), "cat": label, "sys": sysname, "type": tname, "level": _level_name(doc, e),
                         "meas": meas, "req": best[1], "gap": gap, "verdict": verdict,
                         "x": best[2].X * FT / 1000.0, "y": best[2].Y * FT / 1000.0, "z": best[2].Z * FT / 1000.0,
                         "surface": best[3]})
    return rows


def _fmt(v, nd=0):
    if v is None:
        return ""
    return ("%." + str(nd) + "f") % v


def table(rows):
    head = ["构件 ID", "类别", "系统", "类型", "参考标高", "实测(mm)", "要求(mm)", "差值(mm)", "结论", "测点 X(m)", "测点 Y(m)", "测点 Z(m)", "量到的面"]
    out = [head]
    for r in rows:
        out.append([r["id"], r["cat"], r["sys"], r["type"], r["level"],
                     round(r["meas"]) if r["meas"] is not None else "", round(r["req"]),
                     round(r["gap"]) if r["gap"] is not None else "", r["verdict"],
                     round(r["x"], 3) if r["x"] is not None else "", round(r["y"], 3) if r["y"] is not None else "",
                     round(r["z"], 3) if r["z"] is not None else "", r["surface"]])
    return out


def export(path, mode, rows, cfg):
    summ = [["类别", "检查数", "不满足", "没测到", "最差差值(mm)"]]
    for cat, n, bad, miss, worst in summarize(rows):
        summ.append([cat, n, bad, miss, round(worst) if worst is not None else ""])
    title = [["天河落 · %s检查报告" % mode], ["时间：%s" % datetime.datetime.now().strftime("%Y-%m-%d %H:%M")],
             ["默认要求：%s mm；另定规则：%s" % (
                 cfg["head_mm"] if mode == MODE_HEAD else cfg["cover_mm"],
                 "；".join(cfg["head_rules"] if mode == MODE_HEAD else cfg["cover_rules"]) or "无")], []]
    xlsx_write(path, [("汇总", title + summ, {"widths": [22, 10, 10, 10, 14], "title_rows": 3, "header_rows": 0}),
                      ("明细", table(sort_rows(rows)), {"widths": [10, 12, 18, 24, 12, 10, 10, 10, 8, 12, 12, 10, 30], "header_rows": 1})])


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


def _painted_path(doc):
    from pyrevit import script
    return script.get_document_data_file(PAINTED_FILE, "json")


def _load_painted(doc):
    try:
        with io.open(_painted_path(doc), 'r', encoding='utf-8') as f:
            return json.load(f)
    except Exception:
        return {}


def _save_painted(doc, d):
    try:
        with io.open(_painted_path(doc), 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False))
    except Exception:
        pass


def clear_paint(doc):
    d = _load_painted(doc)
    n = 0
    with revit.Transaction("清除净高覆土标红", doc=doc):
        for vid, ids in d.items():
            v = doc.GetElement(thl_make_eid(int(vid)))
            if v is None:
                continue
            for i in ids:
                try:
                    v.SetElementOverrides(thl_make_eid(int(i)), DB.OverrideGraphicSettings())
                    n += 1
                except Exception:
                    pass
    _save_painted(doc, {})
    return n


def paint(doc, view, ids):
    ogs = _red(doc)
    d = _load_painted(doc)
    key = "%s" % thl_eid(view.Id)
    done = set(d.get(key, []))
    with revit.Transaction("标红净高覆土不满足", doc=doc):
        for i in ids:
            try:
                view.SetElementOverrides(thl_make_eid(i), ogs)
                done.add(int(i))
            except Exception:
                pass
    d[key] = sorted(done)
    _save_painted(doc, d)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    painted = _load_painted(doc)
    if any(painted.values()):
        pick = forms.CommandSwitchWindow.show(["开始检查", "清掉上次的标红", "取消"], message="上次检查在视图里标红过构件。")
        if not pick or pick == "取消":
            return
        if pick.startswith("清掉"):
            n = clear_paint(doc)
            forms.alert("已清掉 %d 个构件的标红。" % n, title=TITLE)
            return
    has_sel = len(list(uidoc.Selection.GetElementIds())) > 0
    cfg = ask(load_settings(), has_sel)
    if not cfg:
        return
    save_settings(cfg)
    try:
        head_rules, head_dft = parse_rules(cfg.get("head_rules"), cfg["head_mm"])
        cover_rules, cover_dft = parse_rules(cfg.get("cover_rules"), cfg["cover_mm"])
    except ValueError as ex:
        forms.alert("%s" % ex, title=TITLE)
        return
    v3 = _view3d(doc)
    if v3 is None:
        forms.alert("模型里没有可用的三维视图（射线要在三维视图里打）。请先建一个默认三维视图再运行。", title=TITLE)
        return
    items = collect(doc, uidoc, cfg)
    if not items:
        forms.alert("范围里没有要查的构件。请检查勾选的类别，或先选中构件 / 切到有这些构件的视图。", title=TITLE)
        return
    rows = measure(doc, v3, items, cfg, head_rules, head_dft, cover_rules, cover_dft)
    if not rows:
        forms.alert("没有测到任何构件（立管不查净高）。", title=TITLE)
        return
    mode = cfg["mode"]
    bad = [r for r in rows if r["verdict"] == BAD]
    miss = [r for r in rows if r["verdict"] == MISS]
    shown = sort_rows([r for r in rows if r["verdict"] != OK] if cfg.get("only_bad") else rows)
    intro = ("%s检查：查了 %d 个构件，不满足 %d 个，没测到 %d 个（射线在三维视图「%s」里打，看不见的面测不到）。\n"
             "点「选中并导出」：选中不满足的构件%s，并导出 Excel 报告。" % (
                 mode, len(rows), len(bad), len(miss), v3.Name, "、在当前视图标红" if cfg.get("paint") else ""))
    tb = table(shown)
    widths = [70, 80, 110, 140, 80, 70, 70, 70, 60, 70, 70, 70, 200]
    if not ui_preview(TITLE, intro, list(zip(tb[0], widths)), tb[1:], ok_text="选中并导出"):
        return
    ids = [r["id"] for r in bad]
    if ids:
        uidoc.Selection.SetElementIds(List[DB.ElementId]([thl_make_eid(i) for i in ids]))
        if cfg.get("paint"):
            try:
                paint(doc, doc.ActiveView, ids)
            except Exception:
                pass
    path = forms.save_file(file_ext="xlsx", default_name="%s检查_%s.xlsx" % (mode, datetime.datetime.now().strftime("%Y%m%d_%H%M")),
                           title="保存 Excel 报告")
    msg = "不满足 %d 个，已选中。" % len(ids)
    if path:
        try:
            export(path, mode, rows, cfg)
            msg += "\n报告已保存：%s" % path
        except Exception as ex:
            msg += "\n报告保存失败：%s" % ex
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
