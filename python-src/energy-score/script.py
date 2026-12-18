# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "围护结构\n能耗粗评"
__author__ = "tianheluo"
__doc__ = ("方案阶段给建筑打个「节能分」：统计外墙、外窗、屋顶、首层地面的面积和传热系数，算各朝向窗墙比、体形系数，\n"
           "按所选气候区的度日数粗估采暖、空调用电，和「按规范限值做的同体量参照建筑」比，给出 0~100 分和改进建议。\n"
           "只读，不改模型；结果可导出 Excel。这是稳态度日法粗算，用来比方案、找短板，不能代替节能计算书。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math

# 气候区：代表城市的采暖度日数 HDD18、空调度日数 CDD26（℃·d），规范限值级别的参照传热系数 U（W/m²K），
# 空调季各朝向单位窗面积太阳辐射得热（kWh/m²，已含遮挡折减的粗略值）。数值是方案比较用的近似值。
CLIMATES = [
    ("严寒（哈尔滨）", 5032, 14, {"wall": 0.35, "roof": 0.25, "win": 2.0, "floor": 0.45, "door": 1.5},
     {"S": 120, "E": 160, "W": 160, "N": 60}),
    ("寒冷（北京）", 2699, 94, {"wall": 0.45, "roof": 0.35, "win": 2.2, "floor": 0.50, "door": 2.0},
     {"S": 180, "E": 230, "W": 230, "N": 90}),
    ("夏热冬冷（上海）", 1540, 199, {"wall": 0.80, "roof": 0.50, "win": 2.5, "floor": 1.00, "door": 2.5},
     {"S": 220, "E": 300, "W": 300, "N": 120}),
    ("夏热冬暖（广州）", 373, 313, {"wall": 1.50, "roof": 0.80, "win": 3.0, "floor": 1.50, "door": 3.0},
     {"S": 260, "E": 340, "W": 340, "N": 150}),
    ("温和（昆明）", 1103, 10, {"wall": 1.50, "roof": 0.80, "win": 3.0, "floor": 1.50, "door": 3.0},
     {"S": 150, "E": 200, "W": 200, "N": 80}),
]
KIND_NAME = {"wall": "外墙", "roof": "屋顶", "win": "外窗/幕墙", "floor": "首层地面", "door": "外门"}
ORIENTS = ["N", "E", "S", "W"]
ORIENT_NAME = {"N": "北", "E": "东", "S": "南", "W": "西"}
REF_WWR = 0.4       # 参照建筑各朝向窗墙比上限
REF_SHGC = 0.4


def climate(name):
    for c in CLIMATES:
        if c[0] == name:
            return c
    return CLIMATES[1]


def orient_of(nx, ny, north_deg=0.0):
    """外法线（项目坐标，Y 轴为项目北）→ 朝向 N/E/S/W。north_deg：正北相对项目北顺时针偏角（度）。"""
    if abs(nx) < 1e-9 and abs(ny) < 1e-9:
        return None
    az = (math.degrees(math.atan2(nx, ny)) + north_deg) % 360.0
    if az >= 315 or az < 45:
        return "N"
    if az < 135:
        return "E"
    if az < 225:
        return "S"
    return "W"


def wwr_by_orient(parts):
    """各朝向窗墙比：窗面积 /（外墙面积 + 窗面积 + 门面积）。parts: [{"kind","area","orient"}]。"""
    wall = dict((o, 0.0) for o in ORIENTS)
    win = dict((o, 0.0) for o in ORIENTS)
    for p in parts:
        o = p.get("orient")
        if o not in wall:
            continue
        if p["kind"] in ("wall", "door"):
            wall[o] += p["area"]
        elif p["kind"] == "win":
            win[o] += p["area"]
    out = {}
    for o in ORIENTS:
        g = wall[o] + win[o]
        out[o] = (win[o] / g) if g > 0 else 0.0
    return out, wall, win


def _demand(parts, volume, clim, ach, shgc_default):
    name, hdd, cdd, uref, solar = clim
    ua = {}
    for p in parts:
        u = p.get("u") or uref[p["kind"]]
        ua[p["kind"]] = ua.get(p["kind"], 0.0) + u * p["area"]
    h_inf = 0.34 * ach * volume
    loss = sum(ua.values()) + h_inf
    heat = loss * hdd * 24 / 1000.0
    sol = 0.0
    for p in parts:
        if p["kind"] == "win" and p.get("orient") in solar:
            sol += p["area"] * (p.get("shgc") or shgc_default) * solar[p["orient"]]
    cool = loss * cdd * 24 / 1000.0 + sol
    return ua, h_inf, heat, cool, sol


def reference_parts(parts, clim):
    """同体量参照建筑：U 取气候区限值，各朝向窗墙比超过 40% 的部分当成外墙，SHGC 0.4。"""
    uref = clim[3]
    wwr, wall, win = wwr_by_orient(parts)
    out = []
    for p in parts:
        if p["kind"] in ("win", "wall") and p.get("orient") in wall:
            continue
        out.append({"kind": p["kind"], "area": p["area"], "u": uref[p["kind"]], "orient": p.get("orient")})
    no_orient_win = sum(p["area"] for p in parts if p["kind"] == "win" and p.get("orient") not in wall)
    if no_orient_win:
        out.append({"kind": "win", "area": no_orient_win, "u": uref["win"], "orient": None, "shgc": REF_SHGC})
    no_orient_wall = sum(p["area"] for p in parts if p["kind"] == "wall" and p.get("orient") not in wall)
    if no_orient_wall:
        out.append({"kind": "wall", "area": no_orient_wall, "u": uref["wall"], "orient": None})
    for o in ORIENTS:
        g = wall[o] + win[o]
        w = min(win[o], REF_WWR * g)
        doors = sum(p["area"] for p in parts if p["kind"] == "door" and p.get("orient") == o)
        if w > 0:
            out.append({"kind": "win", "area": w, "u": uref["win"], "orient": o, "shgc": REF_SHGC})
        if g - w - doors > 0:
            out.append({"kind": "wall", "area": g - w - doors, "u": uref["wall"], "orient": o})
    return out


def grade(score):
    for g, lo in (("A", 85), ("B", 70), ("C", 60), ("D", 40)):
        if score >= lo:
            return g
    return "E"


def evaluate(parts, floor_area, volume, clim_name, ach=0.5, shgc=0.4, cop_heat=2.0, cop_cool=3.5):
    """主计算。parts: [{"kind": wall/win/roof/floor/door, "area": m², "u": W/m²K 或 None, "orient": N/E/S/W 或 None, "shgc"}]。
    返回 dict：各项面积、UA、窗墙比、体形系数、采暖/空调需求、单位面积用电、参照值、得分、等级、建议。"""
    clim = climate(clim_name)
    floor_area = max(1.0, floor_area)
    volume = max(1.0, volume)
    ua, h_inf, heat, cool, sol = _demand(parts, volume, clim, ach, shgc)
    ref = reference_parts(parts, clim)
    rua, rinf, rheat, rcool, rsol = _demand(ref, volume, clim, ach, REF_SHGC)
    eui = (heat / cop_heat + cool / cop_cool) / floor_area
    ref_eui = (rheat / cop_heat + rcool / cop_cool) / floor_area
    ratio = eui / ref_eui if ref_eui > 0 else 1.0
    score = int(round(max(0.0, min(100.0, 100.0 - (ratio - 0.6) * 100.0))))
    wwr, wall, win = wwr_by_orient(parts)
    env = sum(p["area"] for p in parts)
    shape = env / volume
    area = {}
    for p in parts:
        area[p["kind"]] = area.get(p["kind"], 0.0) + p["area"]
    tips = []
    loss_total = sum(ua.values()) + h_inf
    if loss_total > 0:
        worst = max(ua.items(), key=lambda kv: kv[1])
        tips.append("热损失最大的是%s（占 %d%%），优先提高它的保温或换更好的产品。"
                    % (KIND_NAME[worst[0]], int(round(worst[1] / loss_total * 100))))
    for o in ORIENTS:
        if wwr[o] > 0.5 and (wall[o] + win[o]) > 20:
            tips.append("%s向窗墙比 %d%%，偏大（参照取 40%%）：可减窗、加遮阳或用低 SHGC 玻璃。"
                        % (ORIENT_NAME[o], int(round(wwr[o] * 100))))
    if clim[2] > 100 and wwr["W"] > 0.3:
        tips.append("西向窗多，夏季西晒得热大，建议加外遮阳。")
    if shape > 0.4:
        tips.append("体形系数 %.2f 偏大（凹凸多、体量小），外表面积大会增加热损失。" % shape)
    for k in ("wall", "roof", "win"):
        missing = sum(p["area"] for p in parts if p["kind"] == k and not p.get("u"))
        if missing > 0 and area.get(k):
            tips.append("%s有 %d%% 面积的类型没填传热系数，已按限值假定；在类型属性里填上「传热系数(U)」结果会更准。"
                        % (KIND_NAME[k], int(round(missing / area[k] * 100))))
    return {"climate": clim[0], "area": area, "ua": ua, "h_inf": h_inf, "wwr": wwr, "shape": shape,
            "heat": heat, "cool": cool, "solar": sol, "eui": eui, "ref_eui": ref_eui, "ratio": ratio,
            "score": score, "grade": grade(score), "tips": tips, "floor_area": floor_area, "volume": volume}


def report_rows(r):
    """导出 Excel 的行。"""
    rows = [["项目", "数值", "单位"],
            ["气候区", r["climate"], ""],
            ["节能分", r["score"], "分（60 ≈ 刚好按规范限值）"],
            ["等级", r["grade"], ""],
            ["单位面积用电（粗估）", round(r["eui"], 1), "kWh/m²·a"],
            ["参照建筑", round(r["ref_eui"], 1), "kWh/m²·a"],
            ["采暖需热", round(r["heat"]), "kWh/a"],
            ["空调需冷", round(r["cool"]), "kWh/a"],
            ["其中窗户太阳得热", round(r["solar"]), "kWh/a"],
            ["建筑面积", round(r["floor_area"], 1), "m²"],
            ["体积", round(r["volume"], 1), "m³"],
            ["体形系数", round(r["shape"], 3), "1/m"]]
    for k in ("wall", "win", "roof", "floor", "door"):
        if k in r["area"]:
            rows.append([KIND_NAME[k] + "面积", round(r["area"][k], 1), "m²"])
            rows.append([KIND_NAME[k] + " UA", round(r["ua"].get(k, 0.0), 1), "W/K"])
    rows.append(["冷风渗透", round(r["h_inf"], 1), "W/K"])
    for o in ORIENTS:
        rows.append([ORIENT_NAME[o] + "向窗墙比", round(r["wwr"][o], 3), ""])
    for t in r["tips"]:
        rows.append(["建议", t, ""])
    return rows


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

TITLE = "围护结构能耗粗评"
M2 = 0.3048 ** 2
M3 = 0.3048 ** 3
M = 0.3048
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "能耗粗评设置.json")
DEFAULTS = {"climate": CLIMATES[1][0], "ach": 0.5, "shgc": 0.4, "cop_heat": 2.0, "cop_cool": 3.5, "height": 3.0, "true_north": True}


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
        {"key": "climate", "label": "气候区", "kind": "choice", "choices": [(c[0], c[0]) for c in CLIMATES]},
        {"key": "ach", "label": "换气次数 (次/h)", "kind": "num", "min": 0, "max": 5, "hint": "冷风渗透 + 新风，住宅一般 0.5。"},
        {"key": "shgc", "label": "默认玻璃 SHGC", "kind": "num", "min": 0.1, "max": 0.9, "hint": "窗类型没填「太阳得热系数」时用。"},
        {"key": "cop_heat", "label": "采暖效率", "kind": "num", "min": 0.5, "max": 6, "hint": "热泵约 2.5~3；燃气锅炉折电约 0.9；默认 2。"},
        {"key": "cop_cool", "label": "空调能效比", "kind": "num", "min": 1, "max": 8},
        {"key": "height", "label": "房间没算体积时的层高 (m)", "kind": "num", "min": 2, "max": 10},
        {"key": "true_north", "label": "朝向按「正北」算", "kind": "bool", "hint": "不勾按项目北（视图上方）。"},
    ]
    return su_fields_dialog(TITLE, "外墙按墙类型的「功能 = 外部」识别；窗、门取在外墙上的。传热系数取类型的「传热系数(U)」，没填就按气候区限值假定。",
                            fields, cur, DEFAULTS, height=470)


def _dbl(e, names):
    for n in names:
        b = getattr(DB.BuiltInParameter, n, None)
        if b is None:
            continue
        p = e.get_Parameter(b)
        if p is not None and p.HasValue and p.StorageType == DB.StorageType.Double and p.AsDouble() > 0:
            return p.AsDouble()
    return 0.0


def _type_u(doc, e, cache):
    tid = e.GetTypeId()
    k = thl_eid(tid)
    if k not in cache:
        t = doc.GetElement(tid)
        u = _dbl(t, ["ANALYTICAL_HEAT_TRANSFER_COEFFICIENT"]) if t is not None else 0.0
        s = _dbl(t, ["ANALYTICAL_SOLAR_HEAT_GAIN_COEFFICIENT"]) if t is not None else 0.0
        cache[k] = (u or None, s or None)
    return cache[k]


def _opening_area(doc, fi):
    w = _dbl(fi, ["WINDOW_WIDTH", "DOOR_WIDTH", "FAMILY_WIDTH_PARAM", "GENERIC_WIDTH"])
    h = _dbl(fi, ["WINDOW_HEIGHT", "DOOR_HEIGHT", "FAMILY_HEIGHT_PARAM", "GENERIC_HEIGHT"])
    if not (w and h):
        t = doc.GetElement(fi.GetTypeId())
        if t is not None:
            w = w or _dbl(t, ["WINDOW_WIDTH", "DOOR_WIDTH", "FAMILY_WIDTH_PARAM", "GENERIC_WIDTH"])
            h = h or _dbl(t, ["WINDOW_HEIGHT", "DOOR_HEIGHT", "FAMILY_HEIGHT_PARAM", "GENERIC_HEIGHT"])
    return w * h * M2


def north_angle(doc):
    try:
        return math.degrees(doc.ActiveProjectLocation.GetProjectPosition(DB.XYZ.Zero).Angle)
    except Exception:
        return 0.0


def collect(doc, cfg):
    north = north_angle(doc) if cfg.get("true_north") else 0.0
    cache = {}
    parts = []
    ext = {}
    for w in DB.FilteredElementCollector(doc).OfClass(DB.Wall):
        try:
            wt = w.WallType
            if wt is None or wt.Function != DB.WallFunction.Exterior:
                continue
            o = w.Orientation
            orient = orient_of(o.X, o.Y, north)
            area = _dbl(w, ["HOST_AREA_COMPUTED"]) * M2
            if area <= 0:
                continue
            u, s = _type_u(doc, w, cache)
            kind = "win" if wt.Kind == DB.WallKind.Curtain else "wall"
            parts.append({"kind": kind, "area": area, "u": u, "orient": orient, "shgc": s})
            ext[thl_eid(w.Id)] = orient
        except Exception:
            pass
    for bic, kind in ((DB.BuiltInCategory.OST_Windows, "win"), (DB.BuiltInCategory.OST_Doors, "door")):
        for fi in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType():
            host = getattr(fi, "Host", None)
            if host is None or thl_eid(host.Id) not in ext:
                continue
            a = _opening_area(doc, fi)
            if a <= 0:
                continue
            u, s = _type_u(doc, fi, cache)
            parts.append({"kind": kind, "area": a, "u": u, "orient": ext[thl_eid(host.Id)], "shgc": s})
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Roofs).WhereElementIsNotElementType():
        a = _dbl(r, ["HOST_AREA_COMPUTED"]) * M2
        if a > 0:
            u, s = _type_u(doc, r, cache)
            parts.append({"kind": "roof", "area": a, "u": u, "orient": None})
    floors = []
    for f in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Floors).WhereElementIsNotElementType():
        lv = doc.GetElement(f.LevelId)
        a = _dbl(f, ["HOST_AREA_COMPUTED"]) * M2
        if isinstance(lv, DB.Level) and a > 0:
            floors.append((lv.Elevation, f, a))
    slab_total = sum(a for _, _, a in floors)
    if floors:
        low = min(z for z, _, _ in floors)
        for z, f, a in floors:
            if z <= low + 0.5:
                u, s = _type_u(doc, f, cache)
                parts.append({"kind": "floor", "area": a, "u": u, "orient": None})
    area, vol = 0.0, 0.0
    for rm in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
        a = _dbl(rm, ["ROOM_AREA"]) * M2
        if a <= 0:
            continue
        v = _dbl(rm, ["ROOM_VOLUME"]) * M3
        if v <= 0:
            v = a * float(cfg.get("height", 3.0))
        area += a
        vol += v
    if area <= 0:
        area = slab_total
        vol = area * float(cfg.get("height", 3.0))
    return parts, area, vol


def main():
    doc = revit.doc
    cfg = ask(load_settings())
    if not cfg:
        return
    save_settings(cfg)
    parts, area, vol = collect(doc, cfg)
    if not any(p["kind"] in ("wall", "win") for p in parts):
        forms.alert("没找到外墙。请确认外墙的墙类型「功能」设成了「外部」。", title=TITLE)
        return
    if area <= 0:
        forms.alert("没找到房间或楼板，算不出建筑面积。", title=TITLE)
        return
    r = evaluate(parts, area, vol, cfg["climate"], float(cfg["ach"]), float(cfg["shgc"]),
                 float(cfg["cop_heat"]), float(cfg["cop_cool"]))
    wwr = "  ".join("%s %d%%" % (ORIENT_NAME[o], int(round(r["wwr"][o] * 100))) for o in ORIENTS)
    msg = ("节能分 %d（%s 级）  · %s\n单位面积用电约 %.1f kWh/m²·a（参照建筑 %.1f）\n窗墙比：%s   体形系数 %.2f"
           % (r["score"], r["grade"], r["climate"], r["eui"], r["ref_eui"], wwr, r["shape"]))
    sub = "\n".join("· " + t for t in r["tips"]) or "各项都在参照水平附近，没有明显短板。"
    if forms.alert(msg, title=TITLE, sub_msg=sub + "\n\n要导出 Excel 明细吗？", yes=True, no=True, ok=False):
        path = forms.save_file(file_ext="xlsx", default_name="能耗粗评.xlsx", title=TITLE)
        if path:
            xlsx_write(path, [("能耗粗评", report_rows(r), {"widths": [22, 60, 26], "header_rows": 1})])
            forms.alert("已导出：\n" + path, title=TITLE)


if __name__ == "__main__":
    main()
