# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "支吊架\n一键布置"
__author__ = "KAIFA"
__doc__ = ("框选水管、风管、桥架，一键按规范间距布置支吊架。\n"
           "· 并排 / 叠放的管线自动合成一组共用一个支架，按这一组的总重量（管 + 水 + 保温；风管钢板；桥架 + 电缆）和需要的宽度选角钢规格和宽度 b。\n"
           "· 按现场土建选支架类型：上方有楼板/梁 → U 型吊架（1~4 层）；下方有地面 → 落地龙门架（1~2 层），固定端自动对齐建筑完成面；"
           "单根小管 → 单根支撑；贴墙 → 水平支架 / 斜撑支架。需要先加载土建链接模型（有建筑模型时按建筑楼板完成面）。\n"
           "· 每种支架都能换成你自己的族：在「支架族与参数」里载入 .rfa，把宽度、高度、型钢规格对应到族参数，旁边实时三维预览；"
           "项目里没有支架族时，直接用内置的角钢支架生成。\n"
           "· 生成前有三维效果预览，不满意可以返回改参数；整套参数能存成方案、导出给同事。")

import math
import os
import json
import traceback
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
from Autodesk.Revit.UI.Selection import ISelectionFilter

# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/settings_ui.py
# @include _shared/ws_guard.py
# @include _shared/compat.py
# @include _shared/family_slot.py

doc = revit.doc
uidoc = revit.uidoc

TITLE = u"支吊架一键布置"
FT = 304.8
MM = 1.0 / 304.8
RULES_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools")
RULES_PATH = os.path.join(RULES_DIR, u"支吊架规则.json")
LOG_PATH = os.path.join(RULES_DIR, u"支吊架日志.txt")
APP_ID = "THLHangerAuto"       # 内置支架（DirectShape）的来源标记
TAG = u"天河落支吊架"          # 备注里的标记：重新布置 / 删除时靠它认出本插件生成的支架


def _bic(name):
    return getattr(DB.BuiltInCategory, name)


# ============================================================
# 规则（可在「规则设置」里改，保存在 文档\KaifaTools\支吊架规则.json）
# ============================================================
DEFAULT_RULES = {
    # ---- 搜索与选型 ----
    "mode": "auto",                 # auto 自动 / hang 只用吊架 / stand 只用落地龙门 / wall 只用墙边支架
    "prefer": "short",              # 上下都有依托时：short 取自由长度较短的 / hang 优先吊架 / stand 优先落地
    "finish_add_mm": 0.0,           # 完成面补偿：落地支架底 = 地面顶 + 这个值（地面模型没带面层、要另加面层厚时填）
    "hang_max_mm": 3000.0,          # 吊架最长吊杆（楼板离管底最大距离）
    "stand_max_mm": 2500.0,         # 落地支架最大高度（地面离管底最大距离）
    "wall_reach_mm": 350.0,         # 墙离最近的管外壁不超过这个距离，才考虑墙边支架
    "wall_arm_max_mm": 700.0,       # 墙边支架最长悬臂
    "wall_load_max_kg": 180.0,      # 墙边悬臂支架最大承重（超过的改用别的形式）
    "single_stand": True,           # 单根小管用「单根支撑」
    "single_od_max_mm": 220.0,      # 单根支撑最大管外径
    "single_stand_max_mm": 1200.0,  # 单根支撑最大高度
    "min_clear_mm": 60.0,           # 管底到地面 / 管顶到楼板的最小距离
    "round_variant": True,          # 全是圆管（水管）的组用「m圆形」龙门架
    # ---- 分组与间距 ----
    "group_gap_mm": 300.0,          # 并排同组的最大净距
    "group_dz_mm": 1200.0,          # 同组管线中心最大高差（再大不并组）
    "tier_tol_mm": 120.0,           # 管底高差在这个范围内算同一层
    "end_offset_mm": 300.0,         # 端头第一个支架离管端
    "span_scale_pct": 100.0,        # 间距系数：规范间距的百分之几
    "max_span_mm": 3000.0,          # 任何情况的最大间距
    "skip_existing": True,          # 已有支吊架（别的做法的）旁 250 mm 内不再布置
    # ---- 荷载与材料 ----
    "gamma": 1.35,                  # 荷载分项系数
    "steel_f": 215.0,               # 钢材设计强度 N/mm²（Q235）
    "steel_k": 0.90,                # 强度折减（焊缝、锈蚀、施工误差）
    "defl_limit": 250.0,            # 横担挠度限值 L/x
    "post_mu": 1.0,                 # 落地支架立杆计算长度系数
    "beam_pref_max": "75x6",        # 横担优先不超过这个角钢；超了先缩短间距
    "beam_hard_max": "125x10",      # 角钢最大规格（再大就是要人工设计了）
    "beam_min": "50x5",             # 横担最小规格（再轻的荷载也不小于它）
    "post_min": "50x5",             # 立杆 / 吊杆角钢最小规格
    "water_fill": True,             # 水管按充满水计算
    "ins_density": 60.0,            # 保温密度 kg/m³
    "plastic_keys": [u"HDPE", u"PE", u"PVC", u"PPR", u"UPVC", u"PP-R", u"PPH"],
    "tray_cable_kg_per_m_width": 100.0,   # 桥架电缆荷载：每米宽度每米长 kg（0.4 m 宽 → 40 kg/m）
    "clear_each_side_mm": 50.0,     # 管线两侧到立杆内侧的净空
    "pipe_table_ins": [u"15=1.5", u"20=2.0", u"25=2.5", u"32=2.5", u"40=3.0", u"50=3.0", u"70=4.0", u"80=4.0",
                       u"100=4.5", u"125=6.0", u"150=7.0", u"200=8.0", u"250=8.5", u"300=9.5"],
    "pipe_table_bare": [u"15=2.5", u"20=3.0", u"25=3.5", u"32=4.0", u"40=4.5", u"50=5.0", u"70=6.0", u"80=6.0",
                        u"100=6.5", u"125=7.0", u"150=8.0", u"200=9.5", u"250=11.0", u"300=12.0"],
    "duct_small_span_mm": 4000.0,   # 风管长边 ≤ 400 的最大间距
    "duct_big_span_mm": 3000.0,     # 风管长边 > 400 的最大间距
    "tray_span_mm": 2000.0,         # 桥架最大间距
    "plastic_span_factor": 0.5,     # 塑料管间距 = 钢管间距 × 这个系数
    # ---- 构造与编号 ----
    "round_mm": 50.0,               # 支架宽度、悬臂长按这个模数进位
    "stand_min_b_mm": 500.0,        # 落地龙门架最小外包宽
    "rod_on": True,                 # 单层轻载吊架用圆钢吊杆
    "rod_max_kg": 120.0,            # 圆钢吊杆：最大承重
    "rod_max_w_mm": 600.0,          # 圆钢吊杆：管线总宽不超过
    "brace_arm_mm": 300.0,          # 墙边支架悬臂 ≥ 这个值加斜撑
    "brace_kg": 80.0,               # 墙边支架承重 > 这个值加斜撑
    "exist_mm": 250.0,              # 旁边这个距离内已有别的支吊架就跳过
    "slope_max_pct": 20.0,          # 坡度超过这个的管线不布置
    "plate_t_mm": 10.0,             # 内置支架的底板 / 顶板厚（0 = 不要）
    "plate_w_mm": 150.0,            # 内置支架的底板 / 顶板边长
    "mark_prefix": u"ZDJ-",         # 标记前缀
    "mark_start": 1,                # 起始编号
    "mark_digits": 3,               # 编号位数
    "builtin_mode": "missing",      # missing 项目里缺哪种族就用内置的 / none 不用内置
    "families": {},                 # 各种支架用哪个族、参数怎么对应（「支架族与参数」窗口维护）
}

FIELDS = [
    {"kind": "header", "label": u"选型与搜索"},
    {"key": "mode", "label": u"支架形式", "kind": "choice",
     "choices": [("auto", u"自动（按现场土建判定）"), ("hang", u"只用吊架"), ("stand", u"只用落地龙门架"), ("wall", u"只用墙边支架")]},
    {"key": "prefer", "label": u"上下都能依托时", "kind": "choice",
     "choices": [("short", u"取自由长度短的"), ("hang", u"优先吊架"), ("stand", u"优先落地")]},
    {"key": "finish_add_mm", "label": u"完成面补偿 mm", "kind": "num", "min": -500, "max": 1000,
     "hint": u"落地支架底 = 地面顶 + 这个值。土建模型里地面已含面层就填 0。"},
    {"key": "hang_max_mm", "label": u"吊杆最长 mm", "kind": "num", "min": 200, "max": 10000},
    {"key": "stand_max_mm", "label": u"落地支架最高 mm", "kind": "num", "min": 200, "max": 10000},
    {"key": "wall_reach_mm", "label": u"墙边支架：墙离管最大距离 mm", "kind": "num", "min": 0, "max": 3000},
    {"key": "wall_arm_max_mm", "label": u"墙边支架：最长悬臂 mm", "kind": "num", "min": 100, "max": 3000},
    {"key": "wall_load_max_kg", "label": u"墙边支架：最大承重 kg", "kind": "num", "min": 10, "max": 2000},
    {"key": "single_stand", "label": u"单根小管", "kind": "bool", "bool_text": u"单根管用「单根支撑」"},
    {"key": "single_od_max_mm", "label": u"单根支撑：最大管外径 mm", "kind": "num", "min": 20, "max": 600},
    {"key": "single_stand_max_mm", "label": u"单根支撑：最大高度 mm", "kind": "num", "min": 100, "max": 5000},
    {"key": "min_clear_mm", "label": u"离地 / 离板最小距离 mm", "kind": "num", "min": 0, "max": 1000},
    {"key": "round_variant", "label": u"圆管组", "kind": "bool", "bool_text": u"全是水管的组用「m圆形」龙门架"},
    {"kind": "header", "label": u"分组与间距"},
    {"key": "group_gap_mm", "label": u"并排同组最大净距 mm", "kind": "num", "min": 0, "max": 2000},
    {"key": "group_dz_mm", "label": u"同组最大高差 mm", "kind": "num", "min": 0, "max": 5000},
    {"key": "tier_tol_mm", "label": u"同一层管底高差 mm", "kind": "num", "min": 0, "max": 1000},
    {"key": "end_offset_mm", "label": u"端头第一个支架离管端 mm", "kind": "num", "min": 0, "max": 2000},
    {"key": "span_scale_pct", "label": u"间距系数 %", "kind": "num", "min": 30, "max": 150,
     "hint": u"100 = 按规范表；想布得密一点就改小。"},
    {"key": "max_span_mm", "label": u"最大间距 mm", "kind": "num", "min": 500, "max": 12000},
    {"key": "skip_existing", "label": u"已有支架", "kind": "bool", "bool_text": u"旁边已有别的支吊架就不再布置"},
    {"key": "exist_mm", "label": u"「旁边」指多少 mm 以内", "kind": "num", "min": 0, "max": 3000},
    {"key": "slope_max_pct", "label": u"管线最大坡度 %", "kind": "num", "min": 1, "max": 60, "hint": u"比这更陡的管线跳过。"},
    {"kind": "header", "label": u"荷载与钢材"},
    {"key": "gamma", "label": u"荷载分项系数", "kind": "num", "min": 1.0, "max": 2.5},
    {"key": "steel_f", "label": u"钢材设计强度 N/mm²", "kind": "num", "min": 100, "max": 500},
    {"key": "steel_k", "label": u"强度折减系数", "kind": "num", "min": 0.3, "max": 1.0},
    {"key": "defl_limit", "label": u"横担挠度限值 L/", "kind": "num", "min": 100, "max": 1000},
    {"key": "post_mu", "label": u"立杆计算长度系数", "kind": "num", "min": 0.5, "max": 3.0},
    {"key": "beam_pref_max", "label": u"横担优先不超过", "kind": "text", "hint": u"写法：75x6（等边角钢 边宽×厚）。超过时先缩短间距。"},
    {"key": "beam_min", "label": u"横担最小规格", "kind": "text", "hint": u"荷载再小也不低于它，现场常用 50x5 或 63x5。"},
    {"key": "post_min", "label": u"立杆最小规格", "kind": "text"},
    {"key": "beam_hard_max", "label": u"横担最大规格", "kind": "text", "hint": u"再大的荷载会列出来，需要人工设计（槽钢等）。"},
    {"key": "water_fill", "label": u"水管", "kind": "bool", "bool_text": u"按管内充满水计算"},
    {"key": "tray_cable_kg_per_m_width", "label": u"桥架电缆荷载 kg/(m·m宽)", "kind": "num", "min": 0, "max": 2000},
    {"key": "clear_each_side_mm", "label": u"管线两侧净空 mm", "kind": "num", "min": 0, "max": 300},
    {"kind": "header", "label": u"最大间距表（每行 DN=间距 m）"},
    {"key": "pipe_table_ins", "label": u"保温水管", "kind": "lines", "rows": 5},
    {"key": "pipe_table_bare", "label": u"不保温水管", "kind": "lines", "rows": 5},
    {"key": "duct_small_span_mm", "label": u"风管（长边≤400）mm", "kind": "num", "min": 500, "max": 10000},
    {"key": "duct_big_span_mm", "label": u"风管（长边>400）mm", "kind": "num", "min": 500, "max": 10000},
    {"key": "tray_span_mm", "label": u"桥架 mm", "kind": "num", "min": 500, "max": 10000},
    {"key": "plastic_span_factor", "label": u"塑料管间距系数", "kind": "num", "min": 0.2, "max": 1.0},
    {"key": "plastic_keys", "label": u"算作塑料管（类型/管段名含）", "kind": "list"},
    {"kind": "header", "label": u"构造与编号"},
    {"key": "builtin_mode", "label": u"项目里缺某种支架族时", "kind": "choice",
     "choices": [("missing", u"用内置角钢支架代替"), ("none", u"不布置，列出原因")]},
    {"key": "round_mm", "label": u"支架宽度进位模数 mm", "kind": "num", "min": 1, "max": 500, "hint": u"算出的宽度和悬臂按它向上取整。"},
    {"key": "stand_min_b_mm", "label": u"落地龙门架最小宽 mm", "kind": "num", "min": 100, "max": 3000},
    {"key": "rod_on", "label": u"圆钢吊杆", "kind": "bool", "bool_text": u"单层、轻的吊架用圆钢吊杆代替角钢"},
    {"key": "rod_max_kg", "label": u"圆钢吊杆：最大承重 kg", "kind": "num", "min": 1, "max": 2000},
    {"key": "rod_max_w_mm", "label": u"圆钢吊杆：管线总宽不超过 mm", "kind": "num", "min": 50, "max": 3000},
    {"key": "brace_arm_mm", "label": u"墙边支架：悬臂多长加斜撑 mm", "kind": "num", "min": 0, "max": 3000},
    {"key": "brace_kg", "label": u"墙边支架：多重加斜撑 kg", "kind": "num", "min": 0, "max": 2000},
    {"key": "plate_w_mm", "label": u"内置支架：底板边长 mm", "kind": "num", "min": 50, "max": 600},
    {"key": "plate_t_mm", "label": u"内置支架：底板厚 mm", "kind": "num", "min": 0, "max": 50, "hint": u"填 0 不要底板。"},
    {"key": "mark_prefix", "label": u"标记前缀", "kind": "text"},
    {"key": "mark_start", "label": u"起始编号", "kind": "num", "min": 0, "max": 99999, "int": True},
    {"key": "mark_digits", "label": u"编号位数", "kind": "num", "min": 1, "max": 6, "int": True},
]

# 只影响预览的示例管线
DEMO_FIELDS = [
    {"key": "d_form", "label": u"示例：支架形式", "kind": "choice", "value": "hang",
     "choices": [("hang", u"吊架"), ("stand", u"落地龙门架"), ("wall", u"墙边支架"), ("single", u"单根支撑")]},
    {"key": "d_dn", "label": u"水管 DN × 根数", "kind": "text", "value": u"100x3"},
    {"key": "d_tiers", "label": u"层数 / 层高 mm", "kind": "text", "value": u"1/400"},
    {"key": "d_free", "label": u"离地或离板 mm", "kind": "num", "value": 800, "min": 100, "max": 9000},
]


def _u(x):
    try:
        return u"%s" % x
    except Exception:
        return u"?"


def load_rules():
    r = dict(DEFAULT_RULES)
    try:
        if os.path.isfile(RULES_PATH):
            with open(RULES_PATH, "r", encoding="utf-8") as f:
                d = json.load(f)
            for k in DEFAULT_RULES:
                if k in d:
                    r[k] = d[k]
            if not isinstance(r["families"], dict):
                r["families"] = {}
    except Exception:
        pass
    return r


def save_rules(r):
    try:
        if not os.path.isdir(RULES_DIR):
            os.makedirs(RULES_DIR)
        with open(RULES_PATH, "w", encoding="utf-8") as f:
            json.dump(r, f, ensure_ascii=False, indent=1)
    except Exception:
        pass


def parse_table(lines):
    out = {}
    for ln in lines or []:
        s = _u(ln).replace(u"：", u"=").replace(u":", u"=").replace(u"DN", u"").replace(u"dn", u"").strip()
        if not s:
            continue
        if u"=" not in s:
            raise ValueError(u"表格行「%s」要写成 DN=间距(m)，例如 100=4.5" % ln)
        a, b = s.split(u"=", 1)
        try:
            out[int(round(float(a.strip())))] = float(b.strip().rstrip(u"mM").strip()) * 1000.0
        except Exception:
            raise ValueError(u"表格行「%s」读不出数字" % ln)
    return out


def lookup(table, dn):
    """DN → 间距 mm：有这一档用这一档；介于两档之间取小的；超过表就取最后一档。"""
    keys = sorted(table)
    if not keys:
        return 3000.0
    if dn in table:
        return table[dn]
    lower = [k for k in keys if k <= dn]
    return table[lower[-1]] if lower else table[keys[0]]


# ============================================================
# 钢材：角钢规格表（几何公式算截面特性，不查表，偏保守）
# ============================================================
ANGLES = [(40, 4), (45, 4), (50, 5), (56, 5), (63, 5), (70, 6), (75, 6), (80, 6), (90, 8), (100, 8), (100, 10), (125, 10)]


def _angle_props(b, t):
    """等边角钢 边宽 b、厚 t（mm）→ 面积 mm²、绕平行边形心轴的 I mm⁴、最小 W mm³、最小回转半径 mm。"""
    a1 = float(t) * b
    a2 = float(b - t) * t
    yc = (a1 * b / 2.0 + a2 * t / 2.0) / (a1 + a2)
    ix = t * b ** 3 / 12.0 + a1 * (b / 2.0 - yc) ** 2 + (b - t) * t ** 3 / 12.0 + a2 * (t / 2.0 - yc) ** 2
    w = ix / max(yc, b - yc)
    return a1 + a2, ix, w, 0.195 * b


def angle_label(b, t):
    return u"∠%d×%d" % (b, t)


def parse_angle(text, default):
    try:
        a, b = _u(text).lower().replace(u"∠", u"").replace(u"×", u"x").split(u"x")
        return (int(float(a)), int(float(b)))
    except Exception:
        return default


# 圆钢吊杆（螺纹处有效截面 mm²）
RODS = [(8, 36.6), (10, 58.0), (12, 84.3), (14, 115.0), (16, 157.0), (20, 245.0), (24, 353.0)]
E_STEEL = 206000.0
G = 9.81


class SizeFail(Exception):
    pass


def size_beam(span_mm, load_kg_max, n_items, r):
    """横担选角钢：先看强度和挠度。返回 (b, t, 比优先上限大了吗)。"""
    pref = parse_angle(r["beam_pref_max"], (75, 6))
    hard = parse_angle(r["beam_hard_max"], (125, 10))
    P = load_kg_max * G * r["gamma"]                         # N
    c_m = 0.25 if n_items <= 1 else (1.0 / 6.0 if n_items == 2 else 0.125)
    c_d = 1.0 / 48.0 if n_items <= 1 else (1.0 / 60.0 if n_items == 2 else 5.0 / 384.0)
    M = c_m * P * span_mm
    fd = r["steel_f"] * r["steel_k"]
    lo = parse_angle(r["beam_min"], (50, 5))
    for (b, t) in ANGLES:
        if (b, t) > hard and (b, t) != hard:
            break
        if (b, t) < lo:
            continue
        A, I, W, i = _angle_props(b, t)
        d = c_d * (P / r["gamma"]) * span_mm ** 3 / (E_STEEL * I)   # 挠度用标准荷载
        if M / W <= fd and d <= span_mm / r["defl_limit"]:
            return b, t, (b, t) > pref
    raise SizeFail(u"荷载 %.0f kg、跨度 %.0f mm，超出角钢最大规格 %s（需人工设计）" % (load_kg_max, span_mm, angle_label(*hard)))


def size_post(height_mm, total_kg, r, tension=False):
    """立杆（落地）受压 / 吊杆（角钢）受拉，选角钢。"""
    N = total_kg * G * r["gamma"] / 2.0
    fd = r["steel_f"] * r["steel_k"]
    hard = parse_angle(r["beam_hard_max"], (125, 10))
    lo = parse_angle(r["post_min"], (50, 5))
    for (b, t) in ANGLES:
        if (b, t) < lo:
            continue
        A, I, W, i = _angle_props(b, t)
        if tension:
            ok = N / A <= fd
        else:
            lam = r["post_mu"] * height_mm / i
            phi = 1.0 / (1.0 + (lam / 110.0) ** 2)
            ok = lam <= 200.0 and N / A <= fd * phi
        if ok:
            return b, t
        if (b, t) == hard:
            break
    raise SizeFail(u"立杆长 %.0f mm、承重 %.0f kg，角钢立杆不够（需人工设计）" % (height_mm, total_kg))


def size_rod(total_kg, r):
    N = total_kg * G * r["gamma"] / 2.0
    ft = 140.0 * r["steel_k"] / 0.9       # 螺纹吊杆抗拉设计值（保守）
    for d, As in RODS:
        if N / As <= ft:
            return d
    raise SizeFail(u"承重 %.0f kg，圆钢吊杆最大 M24 也不够" % total_kg)


# ============================================================
# 内置支架的零件（局部坐标 mm：X 横向、Y 沿管、Z 向上，原点是族的插入点）
# ============================================================
def support_parts(kind, v):
    """v 是尺寸 dict（见 SEMS），返回 scene3d 零件表。预览和内置支架实体都用它。"""
    bb, bt = v.get("bw") or 50.0, v.get("bt") or 5.0
    pb, pt = v.get("pw") or 50.0, v.get("pt") or 5.0
    w, tk = v.get("plate_w") or 150.0, v.get("plate_t", 10.0)
    hs = [h for h in (v.get("h1"), v.get("h2"), v.get("h3"), v.get("h4")) if h]
    out = []

    def beam(x0, x1, z):            # 横担：一肢平放在上（托管），一肢朝下
        out.append(("L", (x0, 0.0, z), (x1, 0.0, z), bb, bt, 1, -1))

    def plate(x, z0, z1):
        if tk > 0:
            out.append(("B", (x - w / 2.0, -w / 2.0, z0), (x + w / 2.0, w / 2.0, z1)))
    if kind == "stand":
        x = v["b_out"] / 2.0
        top = sum(hs)
        for sg in (-1, 1):
            out.append(("L", (sg * x, 0.0, tk), (sg * x, 0.0, top), pb, pt, -sg, -1))
            plate(sg * x, 0.0, tk)
        z = 0.0
        for h in hs:
            z += h
            beam(-x, x, z)
    elif kind in ("hang", "rod"):
        rod = v.get("rod") if kind == "rod" else None
        x = v["b_in"] / 2.0 + (25.0 if rod else 0.0)
        low = -sum(hs)
        for sg in (-1, 1):
            if rod:
                out.append(("R", (sg * x, bb / 2.0, low - bb - 20.0), (sg * x, bb / 2.0, -tk), rod))
            else:
                out.append(("L", (sg * x, 0.0, low - bb), (sg * x, 0.0, -tk), pb, pt, sg, -1))
            plate(sg * x, -tk, 0.0)
        z = 0.0
        over = 30.0 if rod else pb
        for h in hs:
            z -= h
            beam(-x - over, x + over, z)
    elif kind in ("wall", "brace"):
        arm = v["b_in"]
        beam(tk, arm, 0.0)
        hb = v.get("h") or 0.0
        if tk > 0:
            out.append(("B", (0.0, -w / 2.0, -bb - 40.0), (tk, w / 2.0, 40.0)))
        if kind == "brace" and hb > bb:
            if tk > 0:
                out.append(("B", (0.0, -w / 2.0, -hb - 60.0), (tk, w / 2.0, -hb + 60.0)))
            out.append(("L", (tk, 0.0, -hb), (arm * 0.85, 0.0, -bb), bb, bt, -1, 1))
    elif kind == "single":
        h, od = v["h1"], v.get("od") or 100.0
        post = max(33.7, min(89.0, od * 0.5))
        plate(0.0, 0.0, tk)
        out.append(("R", (0.0, 0.0, tk), (0.0, 0.0, h - 8.0), post))
        out.append(("B", (-od * 0.45, -60.0, h - 8.0), (od * 0.45, 60.0, h)))
    return out


# 插件算出来、能写进族参数的尺寸：(键, 名称, 常见参数名)
S_B = ("b_in", u"净宽（立杆内侧）", [u"净宽", u"内宽", u"宽度", u"b", u"B", u"宽", u"横担长度", u"长度", u"L", u"Width"])
S_BO = ("b_out", u"外包总宽", [u"总宽", u"外宽", u"外包宽"])
S_BM = [("bw", u"横担边宽", [u"横担宽b", u"横担宽", u"横担边宽", u"型钢宽"]), ("bt", u"横担厚", [u"横担厚t", u"横担厚", u"型钢厚"])]
S_PM = [("pw", u"立杆边宽", [u"竖杆宽b", u"竖杆宽", u"立杆宽", u"立柱宽"]), ("pt", u"立杆厚", [u"竖杆厚t", u"竖杆厚", u"立杆厚", u"立柱厚"])]


def _s_h(k, label):
    return ("h%d" % k, label, [u"h%d" % k, u"H%d" % k, u"高度%d" % k] + ([u"吊杆长度", u"吊杆长", u"高度", u"立杆高度", u"h", u"H", u"Height"] if k == 1 else [u"层高%d" % k]))


def _demo_pipes(kind, tiers):
    """预览里的参照物：示例水管，以及楼板 / 地面 / 墙。"""
    def fn(sc, v):
        od = v.get("od") or 114.3
        wide = v.get("b_in") or 400.0
        hs = [h for h in (v.get("h1"), v.get("h2"), v.get("h3"), v.get("h4")) if h][:tiers]
        up = kind == "stand" or kind == "single"
        zs, z = [], 0.0
        if kind in ("wall", "brace"):
            zs = [0.0]
        else:
            for h in hs:
                z += h if up else -h
                zs.append(z)
        n = 1 if kind == "single" else max(1, int((wide - 60.0) // (od + 60.0)))
        for z in zs:
            for i in range(n):
                x = (i - (n - 1) / 2.0) * (od + 60.0) + (wide / 2.0 if kind in ("wall", "brace") else 0.0)
                sc.cyl((x, -500.0, z + od / 2.0), (x, 500.0, z + od / 2.0), od / 2.0, S3_PIPE, 1.0, 24)
        w = max(wide, 300.0) / 2.0 + 250.0
        if kind in ("wall", "brace"):
            sc.box((-120.0, -500.0, -700.0), (-0.5, 500.0, 400.0), S3_CONC)
        elif up:
            sc.box((-w, -500.0, -100.0), (w, 500.0, -0.5), S3_CONC)
        else:
            sc.box((-w, -500.0, 0.5), (w, 500.0, 100.5), S3_CONC)
    return fn


def _slot(key, kind, tiers, label, sems, sample):
    return {"key": key, "kind": kind, "tiers": tiers, "label": label, "sems": sems, "sample": sample,
            "builtin": lambda v: support_parts(kind, v), "scene": _demo_pipes(kind, tiers)}


def family_slots():
    out = []
    hv = {"b_in": 500.0, "b_out": 626.0, "h1": 800.0, "h2": 400.0, "h3": 400.0, "h4": 400.0, "bw": 50.0, "bt": 5.0, "pw": 50.0, "pt": 5.0}
    for n in (1, 2, 3, 4):
        hs = [_s_h(k, u"板底到最上层横担" if k == 1 else u"第 %d 层往下" % k) for k in range(1, n + 1)]
        out.append(_slot(u"u%d" % n, "hang", n, u"U 型吊架 %d 层" % n, [S_B, S_BO] + hs + S_BM + S_PM, hv))
    out.append(_slot(u"rod", "rod", 1, u"圆钢吊杆吊架", [S_B, S_BO, _s_h(1, u"板底到横担")] + S_BM + [("rod", u"吊杆直径", [u"吊杆直径", u"直径", u"竖杆宽b", u"d", u"D"])],
                     dict(hv, rod=10.0)))
    for key, n, label in ((u"gm1", 1, u"落地龙门架 1 层"), (u"gm1r", 1, u"落地龙门架 1 层（全是水管）"), (u"gm2", 2, u"落地龙门架 2 层")):
        hs = [_s_h(k, u"地面到最下层横担" if k == 1 else u"第 %d 层往上" % k) for k in range(1, n + 1)]
        out.append(_slot(key, "stand", n, label, [S_B, S_BO] + hs + S_BM + S_PM, hv))
    out.append(_slot(u"single", "single", 1, u"单根支撑", [_s_h(1, u"地面到管底"), ("od", u"管外径", [u"管径", u"管外径", u"外径", u"D", u"DN"])], {"h1": 500.0, "od": 114.3}))
    arm = ("b_in", u"悬臂长", [u"悬臂长", u"臂长", u"b", u"长度", u"L", u"Length"])
    wv = {"b_in": 400.0, "h": 240.0, "bw": 50.0, "bt": 5.0, "od": 114.3}
    out.append(_slot(u"wall", "wall", 1, u"墙边水平支架", [arm] + S_BM, wv))
    out.append(_slot(u"brace", "brace", 1, u"墙边斜撑支架", [arm, ("h", u"斜撑高", [u"斜撑高", u"h", u"高度", u"H"])] + S_BM, wv))
    return out


def demo_scene(r):
    """规则窗口的预览：按当前规则给一组示例水管选型，画出两榀支架。"""
    try:
        dn, n = [int(float(x)) for x in _u(r["d_dn"]).lower().replace(u"dn", u"").replace(u"×", u"x").replace(u"*", u"x").split(u"x")]
        tiers, step = [int(float(x)) for x in _u(r["d_tiers"]).split(u"/")]
    except Exception:
        raise ValueError(u"示例写法：水管 100x3（DN100 三根），层数 2/400（两层、层高 400）。")
    tiers, n = max(1, min(tiers, 4)), max(1, min(n, 12))
    form = r["d_form"]
    if form == "single":
        n = tiers = 1
    if form == "wall":
        tiers = 1
    if form == "stand" and tiers > 2:
        raise ValueError(u"落地龙门架最多 2 层。")
    row = _near(STEEL_PIPE, dn)
    od = row[1]
    idm = (od - 2 * row[2]) / 1000.0
    kg = math.pi / 4.0 * ((od / 1000.0) ** 2 - idm ** 2) * 7850.0 + (math.pi / 4.0 * idm ** 2 * 1000.0 if r["water_fill"] else 0.0)
    span = max(min(lookup(parse_table(r["pipe_table_bare"]), dn) * r["span_scale_pct"] / 100.0, r["max_span_mm"]), 600.0)
    width = n * od + (n - 1) * 80.0
    tkg = kg * n * span / 1000.0
    total = tkg * tiers
    b_in = round_up(width + 2 * r["clear_each_side_mm"], r["round_mm"])
    free = float(r["d_free"])
    v = {"b_in": b_in, "od": od, "h1": free, "plate_w": r["plate_w_mm"], "plate_t": r["plate_t_mm"]}
    for k in range(2, tiers + 1):
        v["h%d" % k] = float(step)
    kind = form
    if form == "single":
        text = u"单根支撑，高 %.0f" % free
    elif form == "wall":
        arm = round_up(width + r["clear_each_side_mm"] * 2, r["round_mm"])
        if arm > r["wall_arm_max_mm"]:
            raise ValueError(u"悬臂 %d mm 超过「最长悬臂」%.0f，实际布置会改用别的形式。" % (arm, r["wall_arm_max_mm"]))
        bb, bt, _o = size_beam(arm, total, 1, r)
        v.update({"b_in": arm, "bw": bb, "bt": bt, "h": arm * 0.6})
        kind = "brace" if arm >= r["brace_arm_mm"] or total > r["brace_kg"] else "wall"
        text = u"%s，悬臂 %d，横担 %s" % (u"斜撑支架" if kind == "brace" else u"水平支架", arm, angle_label(bb, bt))
    else:
        bb, bt, _o = size_beam(b_in + 63, tkg, n, r)
        v.update({"bw": bb, "bt": bt})
        if form == "hang" and tiers == 1 and r["rod_on"] and total <= r["rod_max_kg"] and width <= r["rod_max_w_mm"]:
            kind = "rod"
            v["rod"] = size_rod(total, r)
            text = u"圆钢吊杆 Φ%d，净宽 %d，横担 %s" % (v["rod"], b_in, angle_label(bb, bt))
        else:
            pb, pt = size_post(free if form == "hang" else free + step * (tiers - 1), total, r, tension=form == "hang")
            v.update({"pw": pb, "pt": pt, "b_out": max(round_up(b_in + 2 * pb, r["round_mm"]), r["stand_min_b_mm"]) if form == "stand" else b_in + 2 * pb})
            text = u"%s %d 层，净宽 %d，横担 %s，立杆 %s" % (u"U 型吊架" if form == "hang" else u"落地龙门架", tiers, b_in, angle_label(bb, bt), angle_label(pb, pt))
    sc = S3Scene()
    parts = support_parts(kind, v)
    for y in (0.0, span):
        s3_parts(sc, parts, S3_STEEL, 0.0, (0.0, y, 0.0))
    z = 0.0
    y0, y1 = -400.0, span + 400.0
    for k in range(tiers):
        if form in ("stand", "single"):
            z += v["h%d" % (k + 1)]
        elif form == "hang":
            z -= v["h%d" % (k + 1)]
        for i in range(n):
            x = (i - (n - 1) / 2.0) * (od + 80.0) + (v["b_in"] / 2.0 if form == "wall" else 0.0)
            sc.cyl((x, y0, z + od / 2.0), (x, y1, z + od / 2.0), od / 2.0, S3_PIPE, 1.0, 24)
    sc.note = u"%s；间距 %.0f mm，每榀承重 %.0f kg。" % (text, span, total)
    return sc


def round_up(mm, step):
    return int(math.ceil(mm / float(step) - 1e-9) * step)


# ============================================================
# 现有支架族
# ============================================================
class FamInfo(object):
    cfg = None                    # 用户指定的族：fs_cfg 配置
    builtin = False               # 内置角钢支架，没有族

    def __init__(self, key, kind, tiers, name):
        self.key = key
        self.kind = kind          # stand 落地龙门 / hang U型吊架 / rod 圆钢吊杆 / single 单根支撑 / wall 水平支架 / brace 水平斜撑
        self.tiers = tiers
        self.name = name
        self.symbol = None


def find_families(r):
    """各种支架用什么 → {key: FamInfo}：用户指定的族优先，其次按族名认 HW- 支架族，再缺的用内置角钢支架。"""
    out = _hw_families()
    hw = set(out)
    for sl in family_slots():
        key, kind, tiers = sl["key"], sl["kind"], sl["tiers"]
        c = fs_cfg(r["families"].get(key))
        fi = None
        if c["src"] == "family":
            sym = fs_symbol(doc, c["family"], c["type"])
            if sym is None:
                raise UserStop(u"「%s」指定的族「%s」不在这个项目里。请在「支架族与参数」里重新载入，或改回自动。" % (sl["label"], c["family"]))
            fi = FamInfo(key, kind, tiers, c["family"])
            fi.symbol, fi.cfg = sym, c
        elif c["src"] == "builtin" or (key not in out and r["builtin_mode"] == "missing" and _fill(key, hw)):
            fi = FamInfo(key, kind, tiers, u"内置" + sl["label"])
            fi.builtin = True
        if fi is not None:
            out[key] = fi
    return out


class UserStop(Exception):
    """要用户先处理的情况，提示文字就是说明。"""


def _fill(key, hw):
    """缺这种族时要不要用内置的补：同类已有近似的族可用时不补，避免一个项目里混两种样子。"""
    if key == u"gm1r":
        return False
    if key == u"rod":
        return u"u1" not in hw
    if key == u"brace":
        return u"wall" not in hw
    return True


def _hw_families():
    out = {}
    for f in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        n = _u(f.Name)
        if not n.startswith(u"HW-"):
            continue
        key = kind = None
        tiers = 1
        if u"龙门支架_1层" in n:
            key, kind = (u"gm1r" if u"圆形" in n else u"gm1"), u"stand"
        elif u"龙门支架_2层" in n:
            key, kind, tiers = u"gm2", u"stand", 2
        elif u"U型吊架（吊杆）" in n:
            key, kind = u"rod", u"rod"
        elif u"U型吊架（延长）" in n:
            continue
        elif u"U型吊架_" in n:
            for k in (1, 2, 3, 4):
                if u"U型吊架_%d层" % k in n:
                    key, kind, tiers = u"u%d" % k, u"hang", k
        elif u"单根支撑" in n:
            key, kind = u"single", u"single"
        elif u"水平斜撑支架" in n:
            key, kind = u"brace", u"brace"
        elif u"水平支架" in n:
            key, kind = u"wall", u"wall"
        if key is None:
            continue
        ids = list(f.GetFamilySymbolIds())
        if not ids:
            continue
        fi = FamInfo(key, kind, tiers, n)
        fi.symbol = doc.GetElement(ids[0])
        out[key] = fi
    return out


def all_support_instances():
    """项目里的支吊架：HW- 族、本插件放的任何族和内置支架 → [(构件, 是否本插件生成)]。"""
    res = []
    for e in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance):
        try:
            p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            mine = p is not None and (p.AsString() or u"").startswith(TAG)
            n = _u(e.Symbol.Family.Name)
            if mine or (n.startswith(u"HW-") and u"支墩" not in n and (u"支架" in n or u"吊架" in n or u"支撑" in n)):
                res.append((e, mine))
        except Exception:
            pass
    for e in DB.FilteredElementCollector(doc).OfClass(DB.DirectShape):
        if e.ApplicationId == APP_ID:
            res.append((e, True))
    return res


# ============================================================
# 读管线：几何 + 重量
# ============================================================
class Member(object):
    pass


def _dpar(e, bip):
    p = e.get_Parameter(bip)
    return p.AsDouble() if p is not None and p.HasValue else 0.0


def _text_of(e):
    parts = []
    try:
        t = doc.GetElement(e.GetTypeId())
        parts.append(_u(t.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM).AsString() or u""))
    except Exception:
        pass
    try:
        sp = e.get_Parameter(DB.BuiltInParameter.RBS_PIPE_SEGMENT_PARAM)
        seg = doc.GetElement(sp.AsElementId()) if sp is not None else None
        if seg is not None:
            parts.append(_u(seg.Name))
    except Exception:
        pass
    return u" ".join(parts)


def _insulation(e):
    """保温厚度（ft）；没有返回 0。"""
    try:
        ids = DB.InsulationLiningBase.GetInsulationIds(doc, e.Id)
        for i in ids:
            ins = doc.GetElement(i)
            if ins is not None:
                return ins.Thickness
    except Exception:
        pass
    return 0.0


# 钢管外径、壁厚（mm）：按 DN 取最近一档
STEEL_PIPE = [(15, 21.3, 2.8), (20, 26.9, 2.8), (25, 33.7, 3.2), (32, 42.4, 3.5), (40, 48.3, 3.5), (50, 60.3, 3.8),
              (65, 76.1, 4.0), (70, 76.1, 4.0), (80, 88.9, 4.0), (100, 114.3, 4.5), (125, 139.7, 4.5), (150, 168.3, 5.0),
              (200, 219.1, 6.0), (250, 273.0, 7.0), (300, 325.0, 8.0), (350, 377.0, 9.0), (400, 426.0, 9.0), (500, 530.0, 9.0),
              (600, 630.0, 9.0), (800, 820.0, 10.0)]
TRAY_KG = [(100, 4.0), (200, 6.0), (300, 9.0), (400, 12.0), (500, 15.0), (600, 19.0), (800, 26.0), (1000, 32.0), (1200, 40.0)]


def _near(table, x, col=1):
    best = min(table, key=lambda row: abs(row[0] - x))
    return best


def duct_sheet_mm(long_side):
    if long_side <= 320:
        return 0.5
    if long_side <= 630:
        return 0.75
    if long_side <= 1000:
        return 0.75
    if long_side <= 1250:
        return 1.0
    return 1.2


def read_member(e, r):
    """管线 → Member，或 (None, 跳过原因)。"""
    cat = int(DB.BuiltInCategory.OST_PipeCurves), int(DB.BuiltInCategory.OST_DuctCurves), int(DB.BuiltInCategory.OST_CableTray)
    c = getattr(e.Location, 'Curve', None)
    if c is None or not isinstance(c, DB.Line):
        return None, u"不是直管段"
    a, b = c.GetEndPoint(0), c.GetEndPoint(1)
    dxy = DB.XYZ(b.X - a.X, b.Y - a.Y, 0)
    L = dxy.GetLength()
    if L < 0.05:
        return None, u"竖向管线"
    if abs(b.Z - a.Z) / L > r["slope_max_pct"] / 100.0:
        return None, u"坡度太大（>%g%%）" % r["slope_max_pct"]
    m = Member()
    m.e, m.id, m.a, m.b = e, thl_eid(e.Id), a, b
    m.dir = dxy.Normalize()
    ccat = thl_eid(e.Category.Id) if e.Category is not None else 0
    ins = _insulation(e)
    m.ins = ins > 1e-6
    txt = _text_of(e).upper()
    if ccat == int(DB.BuiltInCategory.OST_PipeCurves):
        m.kind = u"pipe"
        dn = _dpar(e, DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM) * FT
        od = _dpar(e, DB.BuiltInParameter.RBS_PIPE_OUTER_DIAMETER) * FT
        if od < 1:
            od = dn
        m.dn, m.od = int(round(dn)), od
        plastic = any(_u(k).upper() in txt for k in r["plastic_keys"] if k)
        row = _near(STEEL_PIPE, dn)
        if plastic:
            wall = od / 11.0
            rho = 1000.0 if u"PE" in txt or u"PP" in txt else 1400.0
        else:
            wall = row[2]
            rho = 7850.0
        idm = max(od - 2 * wall, 0) / 1000.0
        odm = od / 1000.0
        kg = math.pi / 4.0 * (odm ** 2 - idm ** 2) * rho
        if r["water_fill"]:
            kg += math.pi / 4.0 * idm ** 2 * 1000.0
        w_out = od
        if m.ins:
            t_mm = ins * FT
            kg += math.pi / 4.0 * ((odm + 2 * t_mm / 1000.0) ** 2 - odm ** 2) * r["ins_density"]
            w_out = od + 2 * t_mm
        m.wpm, m.w, m.h = kg, w_out * MM, w_out * MM
        tab = parse_table(r["pipe_table_ins"] if m.ins else r["pipe_table_bare"])
        m.span = lookup(tab, m.dn) * (r["plastic_span_factor"] if plastic else 1.0)
        m.label = u"DN%d水管" % m.dn
    elif ccat == int(DB.BuiltInCategory.OST_DuctCurves):
        m.kind = u"duct"
        w = _dpar(e, DB.BuiltInParameter.RBS_CURVE_WIDTH_PARAM) * FT
        h = _dpar(e, DB.BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) * FT
        if w < 1:
            d = _dpar(e, DB.BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) * FT
            w = h = d
            per = math.pi * d
            long_side = d
        else:
            per = 2 * (w + h)
            long_side = max(w, h)
        kg = per / 1000.0 * duct_sheet_mm(long_side) / 1000.0 * 7850.0
        if m.ins:
            t_mm = ins * FT
            kg += (per + 8 * t_mm) / 1000.0 * t_mm / 1000.0 * r["ins_density"]
            w += 2 * t_mm
            h += 2 * t_mm
        m.dn, m.od = 0, max(w, h)
        m.wpm, m.w, m.h = kg, w * MM, h * MM
        m.span = r["duct_small_span_mm"] if long_side <= 400 else r["duct_big_span_mm"]
        m.label = u"%d×%d风管" % (int(round(w)), int(round(h)))
    elif ccat == int(DB.BuiltInCategory.OST_CableTray):
        m.kind = u"tray"
        w = _dpar(e, DB.BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM) * FT
        h = _dpar(e, DB.BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) * FT
        kg = _near(TRAY_KG, w)[1] + r["tray_cable_kg_per_m_width"] * w / 1000.0
        m.dn, m.od = 0, max(w, h)
        m.wpm, m.w, m.h = kg, w * MM, h * MM
        m.span = r["tray_span_mm"]
        m.label = u"%d×%d桥架" % (int(round(w)), int(round(h)))
    else:
        return None, u"不是水管 / 风管 / 桥架"
    return m, None


def read_members(elems, r):
    ms, skipped = [], []
    for e in elems:
        m, why = read_member(e, r)
        if m is None:
            skipped.append((e, why))
        else:
            ms.append(m)
    return ms, skipped


# ============================================================
# 分组：平行、走向重叠、净距近、高差不大 → 一组
# ============================================================
def _uf(par, i):
    while par[i] != i:
        par[i] = par[par[i]]
        i = par[i]
    return i


def _same_group(p, q, gap, dzmax):
    d = p.dir
    if abs(d.X * q.dir.X + d.Y * q.dir.Y) < 0.985:
        return False
    X = DB.XYZ(d.Y, -d.X, 0)

    def us(pt):
        w = pt - p.a
        return w.X * d.X + w.Y * d.Y, w.X * X.X + w.Y * X.Y
    ua, sa = us(q.a)
    ub, sb = us(q.b)
    lp = (p.b - p.a).X * d.X + (p.b - p.a).Y * d.Y
    if max(ua, ub) < -0.05 or min(ua, ub) > lp + 0.05:
        return False
    clear = abs((sa + sb) / 2.0) - (p.w + q.w) / 2.0
    if clear > gap:
        return False
    zp, zq = (p.a.Z + p.b.Z) / 2.0, (q.a.Z + q.b.Z) / 2.0
    return abs(zp - zq) <= dzmax


def group_members(ms, r):
    gap, dzmax = r["group_gap_mm"] * MM, r["group_dz_mm"] * MM
    cell = 5.0 / 0.3048
    grid = {}
    for i, p in enumerate(ms):
        x0, x1 = sorted((p.a.X, p.b.X))
        y0, y1 = sorted((p.a.Y, p.b.Y))
        for gx in range(int(math.floor(x0 / cell)), int(math.floor(x1 / cell)) + 1):
            for gy in range(int(math.floor(y0 / cell)), int(math.floor(y1 / cell)) + 1):
                grid.setdefault((gx, gy), set()).add(i)
    par = list(range(len(ms)))
    seen = set()
    for cs in grid.values():
        ids = sorted(cs)
        for ii in range(len(ids)):
            for jj in range(ii + 1, len(ids)):
                i, j = ids[ii], ids[jj]
                if (i, j) in seen:
                    continue
                seen.add((i, j))
                if _same_group(ms[i], ms[j], gap, dzmax):
                    ri, rj = _uf(par, i), _uf(par, j)
                    if ri != rj:
                        par[rj] = ri
    gs = {}
    for i in range(len(ms)):
        gs.setdefault(_uf(par, i), []).append(ms[i])
    return list(gs.values())


class Group(object):
    """一组管线 + 组轴线坐标：u 沿走向，s 沿横向（X = (dir.Y, -dir.X)，和族的本地 X 轴对应）。"""

    def __init__(self, members):
        self.members = members
        lead = max(members, key=lambda m: (m.b - m.a).GetLength())
        self.O = DB.XYZ(lead.a.X, lead.a.Y, 0)
        self.ax = lead.dir
        self.X = DB.XYZ(self.ax.Y, -self.ax.X, 0)
        for m in members:
            m.u0, m.s0 = self.us(m.a)
            m.u1, m.s1 = self.us(m.b)
            if m.u0 > m.u1:
                m.u0, m.u1, m.s0, m.s1 = m.u1, m.u0, m.s1, m.s0
                m.a, m.b = m.b, m.a
        self.U0 = min(m.u0 for m in members)
        self.U1 = max(m.u1 for m in members)
        self.stations = []

    def us(self, pt):
        w = pt - self.O
        return w.X * self.ax.X + w.Y * self.ax.Y, w.X * self.X.X + w.Y * self.X.Y

    def world(self, u, s, z):
        p = self.O + self.ax * u + self.X * s
        return DB.XYZ(p.X, p.Y, z)

    def at(self, m, u):
        """成员 m 在走向位置 u 处：横向中心 s、中心高 z。"""
        L = m.u1 - m.u0
        t = 0.0 if L < 1e-9 else min(max((u - m.u0) / L, 0.0), 1.0)
        return m.s0 + (m.s1 - m.s0) * t, m.a.Z + (m.b.Z - m.a.Z) * t


class Station(object):
    pass


def plan_stations(g, r):
    """沿组的走向排站位，每个站位算：在场成员、横向范围、分层、荷载。"""
    span = min(m.span for m in g.members) * r["span_scale_pct"] / 100.0
    span = max(min(span, r["max_span_mm"]), 600.0)
    return span


def make_stations(g, span_mm, r):
    L = (g.U1 - g.U0) * FT
    e = min(r["end_offset_mm"], L / 2.0)
    if L <= 2 * e + 1:
        us = [(g.U0 + g.U1) / 2.0]
    else:
        n = int(math.ceil((L - 2 * e) / span_mm)) + 1
        us = [g.U0 + (e + (L - 2 * e) * k / float(n - 1)) * MM for k in range(n)]
    sts = []
    for k, u in enumerate(us):
        st = Station()
        st.g, st.u, st.idx = g, u, k
        prev_u = us[k - 1] if k > 0 else None
        next_u = us[k + 1] if k + 1 < len(us) else None
        left = (u - prev_u) / 2.0 if prev_u is not None else e * MM
        right = (next_u - u) / 2.0 if next_u is not None else e * MM
        st.trib_mm = max((left + right) * FT, 500.0)
        st.active = [m for m in g.members if m.u0 - 0.05 <= u <= m.u1 + 0.05]
        sts.append(st)
    return [s for s in sts if s.active]


def analyse_station(st, r):
    """站位几何：横向范围、分层（自下而上）、荷载。"""
    g = st.g
    tol = r["tier_tol_mm"] * MM
    items = []
    for m in st.active:
        s, zc = g.at(m, st.u)
        items.append({'m': m, 's': s, 'lo': s - m.w / 2.0, 'hi': s + m.w / 2.0, 'zb': zc - m.h / 2.0, 'zt': zc + m.h / 2.0})
    st.items = items
    st.smin = min(i['lo'] for i in items)
    st.smax = max(i['hi'] for i in items)
    st.sc = (st.smin + st.smax) / 2.0
    st.width_mm = (st.smax - st.smin) * FT
    order = sorted(items, key=lambda i: i['zb'])
    tiers = []
    for it in order:
        if tiers and it['zb'] - tiers[-1][0]['zb'] <= tol:
            tiers[-1].append(it)
        else:
            tiers.append([it])
    st.tiers = tiers                                           # 自下而上
    st.tier_top = [min(i['zb'] for i in t) for t in tiers]     # 每层横担顶面标高（该层最低管底）
    st.tier_kg = [sum(i['m'].wpm for i in t) * st.trib_mm / 1000.0 for t in tiers]
    st.total_kg = sum(st.tier_kg)
    st.max_tier_kg = max(st.tier_kg)
    st.n_max = max(len(t) for t in tiers)
    st.top_z = max(i['zt'] for i in items)
    st.bot_z = min(i['zb'] for i in items)
    st.has_pipe_only = all(i['m'].kind == u"pipe" for i in items)


# ============================================================
# 土建探测：射线（含链接模型）
# ============================================================
class Probe(object):
    def __init__(self):
        self.view = self._pick_view()
        self.note = u""
        self.ok = self.view is not None
        if not self.ok:
            return

        def mk(cats):
            f = DB.ElementMulticategoryFilter(List[DB.BuiltInCategory]([_bic(c) for c in cats]))
            ri = DB.ReferenceIntersector(f, DB.FindReferenceTarget.Element, self.view)
            try:
                ri.FindReferencesInRevitLinks = True
            except Exception:
                pass
            return ri
        self.up = mk(["OST_Floors", "OST_Roofs", "OST_StructuralFraming"])
        self.down = mk(["OST_Floors", "OST_Roofs", "OST_StructuralFoundation"])
        self.side = mk(["OST_Walls", "OST_StructuralColumns", "OST_Columns"])

    def _pick_view(self):
        cands = []
        for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
            if v.IsTemplate:
                continue
            try:
                if v.IsPerspective:
                    continue
            except Exception:
                pass
            score = 0
            try:
                if v.IsSectionBoxActive:
                    score -= 100
            except Exception:
                pass
            for c in ("OST_Floors", "OST_Walls", "OST_StructuralFraming", "OST_Roofs"):
                try:
                    if not v.GetCategoryHidden(thl_make_eid(_bic(c))):
                        score += 1
                except Exception:
                    pass
            if doc.ActiveView is not None and v.Id == doc.ActiveView.Id:
                score += 2
            cands.append((score, v))
        if not cands:
            return None
        cands.sort(key=lambda x: -x[0])
        return cands[0][1]

    @staticmethod
    def _nearest(ri, origin, direction):
        try:
            h = ri.FindNearest(origin, direction)
        except Exception:
            return None
        if h is None:
            return None
        try:
            pt = h.GetReference().GlobalPoint
            return h.Proximity, pt
        except Exception:
            return None

    def cast(self, which, origin, direction):
        return self._nearest(getattr(self, which), origin, direction)


Z = DB.XYZ(0, 0, 1)
NZ = DB.XYZ(0, 0, -1)


def probe_station(st, pr, r, post_half_ft):
    """上 / 下 / 左右墙：返回 dict。post_half_ft = 立杆到中心的横向距离。"""
    g = st.g
    res = {'up': None, 'down': None, 'wl': None, 'wr': None}
    xs = [st.sc - post_half_ft, st.sc + post_half_ft]
    ups, downs = [], []
    for s in xs:
        o_up = g.world(st.u, s, st.top_z + 0.01)
        h = pr.cast('up', o_up, Z)
        if h:
            ups.append(h[1].Z)
        o_dn = g.world(st.u, s, st.bot_z - 0.01)
        h = pr.cast('down', o_dn, NZ)
        if h:
            downs.append(h[1].Z)
    res['up'] = ups
    res['down'] = downs
    zmid = (st.bot_z + st.top_z) / 2.0
    for key, sgn, edge in (('wl', -1.0, st.smin), ('wr', 1.0, st.smax)):
        o = g.world(st.u, edge, zmid)
        h = pr.cast('side', o, g.X * sgn)
        if h:
            res[key] = (h[0], g.us(h[1])[1])          # (到管外壁的距离 ft, 墙面横向坐标 s)
    return res


# ============================================================
# 选型：给站位挑支架族 + 尺寸
# ============================================================
class Plan(object):
    pass


def level_for(z):
    lv = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.Elevation)
    cand = [l for l in lv if l.Elevation <= z + 0.01]
    return cand[-1] if cand else lv[0]


def t_plate(fam):
    return 5.0


def choose(st, ctx, fams, r):
    """返回 Plan 或抛 SizeFail（带原因）。"""
    mode = r["mode"]
    clear_side = r["clear_each_side_mm"]
    need_clear = st.width_mm + 2 * clear_side                        # 立杆内侧净宽
    minc = r["min_clear_mm"] * MM
    ntier = len(st.tiers)
    opts = []                                                        # 候选 (优先级, 说明, 构造函数)
    reasons = []

    # ---- 墙边支架 ----
    wall = None
    for key in ('wl', 'wr'):
        w = ctx[key]
        if w is not None and w[0] * FT <= r["wall_reach_mm"]:
            if wall is None or w[0] < wall[0]:
                wall = (w[0], w[1], -1.0 if key == 'wl' else 1.0)
    # ---- 吊架：楼板 / 梁底（取较低的一侧，保证两侧吊杆都能够到）----
    hang_z = None
    if ctx['up']:
        hang_z = min(ctx['up'])
    stand_z = None
    if ctx['down']:
        stand_z = max(ctx['down']) + r["finish_add_mm"] * MM

    def mk_wall():
        if ntier != 1:
            raise SizeFail(u"墙边支架只能放一层")
        if wall is None:
            raise SizeFail(u"管线旁 %.0f mm 内没有墙" % r["wall_reach_mm"])
        # 悬臂长：从墙面到最远一侧管外壁 + 净空
        arm = (st.smax - wall[1]) * FT if wall[2] > 0 else (wall[1] - st.smin) * FT
        arm = round_up(arm + clear_side, r["round_mm"])
        arm = abs(arm)
        if arm > r["wall_arm_max_mm"]:
            raise SizeFail(u"悬臂 %d mm 超过 %.0f" % (arm, r["wall_arm_max_mm"]))
        if st.total_kg > r["wall_load_max_kg"]:
            raise SizeFail(u"墙边支架承重 %.0f kg 超过 %.0f kg" % (st.total_kg, r["wall_load_max_kg"]))
        bb, bt, over = size_beam(arm, st.total_kg, 1, r)
        use_brace = arm >= r["brace_arm_mm"] or st.total_kg > r["brace_kg"]
        key = u"brace" if use_brace else u"wall"
        if key not in fams:
            key = u"wall" if u"wall" in fams else None
        if key is None:
            raise SizeFail(u"项目里没有水平支架族")
        p = Plan()
        p.fam = fams[key]
        p.b_mm = arm
        p.beam = (bb, bt)
        p.post = None
        p.rod = None
        p.pos_s = wall[1]
        p.rot_flip = wall[2] < 0           # 墙在 -X 侧：臂向 +X 伸出，不用翻；墙在 +X 侧要翻 180°
        p.rot_flip = wall[2] > 0
        p.z0 = st.tier_top[0]
        p.hs = [arm * 0.6 if key == u"brace" else 0.0]
        p.desc = u"墙边%s 悬臂%d" % (u"斜撑支架" if key == u"brace" else u"水平支架", arm)
        p.over = over
        p.raw = {"b_in": arm, "h": arm * 0.6 if key == u"brace" else 0.0, "bw": bb, "bt": bt}
        return p

    def mk_single():
        if not (r["single_stand"] and len(st.items) == 1 and st.items[0]['m'].kind == u"pipe"):
            raise SizeFail(u"不是单根小管")
        m = st.items[0]['m']
        if m.od > r["single_od_max_mm"]:
            raise SizeFail(u"管径 %.0f 超过单根支撑上限" % m.od)
        if stand_z is None:
            raise SizeFail(u"下方没有地面")
        if u"single" not in fams:
            raise SizeFail(u"项目里没有单根支撑族")
        free = (st.bot_z - stand_z) * FT
        if free > r["single_stand_max_mm"]:
            raise SizeFail(u"管底离地 %.0f mm 超过单根支撑上限" % free)
        if free < r["min_clear_mm"] + 20:
            raise SizeFail(u"管底离地只有 %.0f mm" % free)
        p = Plan()
        p.fam = fams[u"single"]
        p.b_mm = None
        p.beam = None
        p.post = None
        p.rod = None
        p.pos_s = st.items[0]['s']
        p.rot_flip = False
        p.z0 = stand_z
        p.hs = [free - 5.0 - 15.0]               # h1 = 管底到地面 - 固件厚 - 管径偏移量
        p.od_mm = m.od
        p.desc = u"单根支撑 管径%.0f 高%.0f" % (m.od, free)
        p.over = False
        p.raw = {"h1": free, "od": m.od}
        return p

    def mk_stand():
        if stand_z is None:
            raise SizeFail(u"下方没有地面（请确认已加载土建链接模型）")
        free = (st.tier_top[0] - stand_z) * FT
        if free > r["stand_max_mm"]:
            raise SizeFail(u"管底离地 %.0f mm 超过落地支架上限 %.0f" % (free, r["stand_max_mm"]))
        if free < r["min_clear_mm"] + 10:
            raise SizeFail(u"管底离地只有 %.0f mm" % free)
        key = {1: (u"gm1r" if (r["round_variant"] and st.has_pipe_only and u"gm1r" in fams) else u"gm1"), 2: u"gm2"}.get(ntier)
        if key is None:
            raise SizeFail(u"%d 层管线，落地龙门架最多 2 层" % ntier)
        if key not in fams:
            raise SizeFail(u"项目里没有族「%s」" % key)
        post_w = 63
        b_clear = round_up(need_clear, r["round_mm"])
        span = b_clear + post_w
        bb, bt, over = size_beam(span, st.max_tier_kg, st.n_max, r)
        # 重新按角钢宽度算 b（龙门架的 b 是外包总宽）
        pb, pt = size_post(st.top_z * 0 + (st.tier_top[-1] - stand_z) * FT, st.total_kg, r)
        b_out = int(max(round_up(b_clear + 2 * pb, r["round_mm"]), r["stand_min_b_mm"]))
        hs = [free - 5.0]
        for k in range(1, ntier):
            hs.append((st.tier_top[k] - st.tier_top[k - 1]) * FT)
        p = Plan()
        p.fam = fams[key]
        p.b_mm = b_out
        p.beam = (bb, bt)
        p.post = (pb, pt)
        p.rod = None
        p.pos_s = st.sc
        p.rot_flip = False
        p.z0 = stand_z
        p.hs = hs
        p.desc = u"落地龙门架%d层 b=%d 高%.0f" % (ntier, b_out, sum(hs) + 5.0)
        p.over = over
        p.raw = {"b_in": b_out - 2 * pb, "b_out": b_out, "bw": bb, "bt": bt, "pw": pb, "pt": pt}
        for k, h in enumerate(hs):
            p.raw["h%d" % (k + 1)] = h + (5.0 if k == 0 else 0.0)
        return p

    def mk_hang():
        if hang_z is None:
            raise SizeFail(u"上方没有楼板 / 梁（请确认已加载土建链接模型）")
        top1 = st.tier_top[-1]                               # 吊架的 tier1 是最高的一层
        drop = (hang_z - top1) * FT
        if drop > r["hang_max_mm"]:
            raise SizeFail(u"楼板离管底 %.0f mm 超过吊杆上限 %.0f" % (drop, r["hang_max_mm"]))
        if hang_z < st.top_z + minc:
            raise SizeFail(u"顶板离管顶不足 %.0f mm" % r["min_clear_mm"])
        key = {1: u"u1", 2: u"u2", 3: u"u3", 4: u"u4"}.get(ntier)
        if key is None:
            raise SizeFail(u"%d 层管线，U 型吊架最多 4 层" % ntier)
        if key not in fams:
            raise SizeFail(u"项目里没有族 U型吊架_%d层" % ntier)
        b_clear = round_up(need_clear, r["round_mm"])
        span = b_clear + 63
        bb, bt, over = size_beam(span, st.max_tier_kg, st.n_max, r)
        pb, pt = size_post(drop, st.total_kg, r, tension=True)
        hs = [drop - 5.0]
        for k in range(1, ntier):
            hs.append((st.tier_top[ntier - k] - st.tier_top[ntier - k - 1]) * FT)
        p = Plan()
        p.fam = fams[key]
        p.b_mm = b_clear
        p.beam = (bb, bt)
        p.post = (pb, pt)
        p.rod = None
        p.pos_s = st.sc
        p.rot_flip = False
        p.z0 = hang_z
        p.hs = hs
        p.desc = u"U型吊架%d层 b=%d 吊高%.0f" % (ntier, b_clear, drop)
        p.over = over
        p.raw = {"b_in": b_clear, "b_out": b_clear + 2 * pb, "bw": bb, "bt": bt, "pw": pb, "pt": pt}
        for k, h in enumerate(hs):
            p.raw["h%d" % (k + 1)] = h + (5.0 if k == 0 else 0.0)
        # 圆钢吊杆版：单层、较轻时用
        if r["rod_on"] and ntier == 1 and u"rod" in fams and st.total_kg <= r["rod_max_kg"] and st.width_mm <= r["rod_max_w_mm"]:
            d = size_rod(st.total_kg, r)
            q = Plan()
            q.__dict__.update(p.__dict__)
            q.fam = fams[u"rod"]
            q.rod = d
            q.post = None
            q.raw = dict(p.raw, rod=d)
            q.desc = u"圆钢吊杆吊架 b=%d Φ%d 吊高%.0f" % (b_clear, d, drop)
            return q
        return p

    builders = []
    if mode == "wall":
        builders = [("墙边", mk_wall)]
    elif mode == "hang":
        builders = [("吊架", mk_hang)]
    elif mode == "stand":
        builders = [("落地", mk_stand)]
    else:
        builders.append(("墙边", mk_wall))
        builders.append(("单根", mk_single))
        free_h = (hang_z - st.tier_top[-1]) * FT if hang_z is not None else None
        free_s = (st.tier_top[0] - stand_z) * FT if stand_z is not None else None
        pref = r["prefer"]
        if free_h is not None and free_s is not None:
            if pref == "hang" or (pref == "short" and free_h < free_s):
                builders += [("吊架", mk_hang), ("落地", mk_stand)]
            else:
                builders += [("落地", mk_stand), ("吊架", mk_hang)]
        else:
            builders += [("吊架", mk_hang), ("落地", mk_stand)]
    last = []
    for name, fn in builders:
        try:
            p = fn()
            return p
        except SizeFail as ex:
            last.append(u"%s：%s" % (name, _u(ex)))
    raise SizeFail(u"；".join(last) if last else u"没有可用的支架形式")


# ============================================================
# 放置
# ============================================================
def _setp(inst, name, mm=None, text=None):
    p = inst.LookupParameter(name)
    if p is None or p.IsReadOnly:
        return False
    try:
        if mm is not None:
            p.Set(mm * MM)
        elif text is not None:
            p.Set(text)
        return True
    except Exception:
        return False


def plan_angle(g, p):
    return math.atan2(g.X.Y, g.X.X) + (math.pi if p.rot_flip else 0.0)


def plan_vals(p, r):
    return dict(p.raw, plate_w=r["plate_w_mm"], plate_t=r["plate_t_mm"])


def place(st, p, r, tag_ids, serial):
    """放一个支架。返回 (构件, 没写成的族参数名)。"""
    g = st.g
    bad = []
    if p.fam.builtin:
        inst = fs_direct(doc, support_parts(p.fam.kind, plan_vals(p, r)), plan_angle(g, p), g.world(st.u, p.pos_s, p.z0), p.desc, APP_ID)
    elif p.fam.cfg is not None:
        pt = g.world(st.u, p.pos_s, p.z0)
        inst, bad = fs_place(doc, p.fam.symbol, pt, plan_angle(g, p), level_for(pt.Z), p.fam.cfg, p.raw)
    else:
        inst = place_hw(st, p)
    mk = inst.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
    if mk is not None and not mk.IsReadOnly:
        mk.Set(u"%s%s" % (r["mark_prefix"], (u"%d" % (serial + int(r["mark_start"]) - 1)).zfill(int(r["mark_digits"]))))
    cm = inst.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
    if cm is not None and not cm.IsReadOnly:
        cm.Set(u"%s|%s|%s" % (TAG, p.desc, u",".join(u"%d" % i for i in tag_ids[:8])))
    return inst, bad


def place_hw(st, p):
    """项目自带的 HW- 族：参数名和换算是固定的。"""
    g = st.g
    if p.fam.symbol is not None and not p.fam.symbol.IsActive:
        p.fam.symbol.Activate()
    pt = g.world(st.u, p.pos_s, p.z0)
    lv = level_for(pt.Z)
    # 基于标高的族：NewFamilyInstance 的 Z 是「相对标高的偏移」，不是绝对标高（实测：直接给绝对值会抬高一个标高）
    inst = doc.Create.NewFamilyInstance(DB.XYZ(pt.X, pt.Y, pt.Z - lv.Elevation), p.fam.symbol, lv, DB.Structure.StructuralType.NonStructural)
    ang = plan_angle(g, p)
    if abs(ang) > 1e-9:
        axis = DB.Line.CreateBound(pt, DB.XYZ(pt.X, pt.Y, pt.Z + 1.0))
        DB.ElementTransformUtils.RotateElement(doc, inst.Id, axis, ang)
    kind = p.fam.kind
    if p.b_mm is not None:
        _setp(inst, u"b", mm=p.b_mm)
        # 族里 a1+a2+a3（加固杆位置）加上约 388 mm 的固定尺寸必须不超过外包宽，否则立杆会被挤到一边（实测）。
        outer = p.b_mm if kind == u"stand" else p.b_mm + 126
        avail = outer - 450.0
        if avail < 800.0:
            a = max(5.0, math.floor(avail / 3.0))
            for n in (u"a1", u"a2", u"a3"):
                _setp(inst, n, mm=a)
    for i, h in enumerate(p.hs):
        if kind == u"brace":
            _setp(inst, u"h", mm=h)
        else:
            _setp(inst, u"h%d" % (i + 1), mm=max(h, 0.0))
    if p.beam:
        bb, bt = p.beam
        _setp(inst, u"横担高h", mm=bb)
        _setp(inst, u"横担宽b", mm=bb)
        _setp(inst, u"横担厚t", mm=bt)
    if p.post:
        pb, pt_ = p.post
        _setp(inst, u"竖杆高h", mm=pb)
        _setp(inst, u"竖杆宽b", mm=pb)
        _setp(inst, u"竖杆厚t", mm=pt_)
    if p.rod:
        _setp(inst, u"竖杆高h", mm=p.rod)
        _setp(inst, u"竖杆宽b", mm=p.rod)
    if kind == u"single":
        _setp(inst, u"管径", mm=p.od_mm)
    # 说明性文字参数
    names = {u"stand": u"落地龙门架", u"hang": u"U型吊架", u"rod": u"圆钢吊杆吊架", u"single": u"单根支撑", u"wall": u"水平支架", u"brace": u"水平斜撑支架"}
    _setp(inst, u"支吊架类型", text=names.get(kind, u""))
    if p.beam:
        _setp(inst, u"横担规格", text=angle_label(*p.beam))
    if p.post:
        _setp(inst, u"竖杆规格", text=angle_label(*p.post))
    if p.rod:
        _setp(inst, u"竖杆规格", text=u"Φ%d圆钢" % p.rod)
    _setp(inst, u"HW-支吊架尺寸", text=p.desc)
    return inst


# ============================================================
# 计划（只读）+ 执行（写）
# ============================================================
class _Fails(DB.IFailuresPreprocessor):
    def PreprocessFailures(self, acc):
        err = False
        for f in acc.GetFailureMessages():
            if f.GetSeverity() == DB.FailureSeverity.Warning:
                acc.DeleteWarning(f)
            else:
                err = True
        return DB.FailureProcessingResult.ProceedWithRollBack if err else DB.FailureProcessingResult.Continue


def _tx(name):
    t = DB.Transaction(doc, name)
    o = t.GetFailureHandlingOptions()
    o.SetFailuresPreprocessor(_Fails())
    o.SetClearAfterRollback(True)
    t.SetFailureHandlingOptions(o)
    return t


def plan_all(elems, r, rep_progress=None):
    """只读：读管线 → 分组 → 站位 → 探测土建 → 选型。返回 dict。"""
    fams = find_families(r)
    ms, skipped = read_members(elems, r)
    groups = [Group(g) for g in group_members(ms, r)] if ms else []
    pr = Probe()
    existing = []
    if r["skip_existing"]:
        for e, mine in all_support_instances():
            if mine:
                continue
            try:
                lp = e.Location.Point
                existing.append((lp.X, lp.Y, lp.Z))
            except Exception:
                pass
    plans, fails, nexist = [], [], 0
    post_half = (63 + 100) * MM
    for g in groups:
        span = plan_stations(g, r)
        for st in make_stations(g, span, r):
            analyse_station(st, r)
            st.span_mm = span
            if existing:
                c = g.world(st.u, st.sc, 0)
                if any(abs(c.X - x) < r["exist_mm"] * MM and abs(c.Y - y) < r["exist_mm"] * MM and st.bot_z - 3.0 < z < st.top_z + 3.0 for x, y, z in existing):
                    nexist += 1
                    continue
            if not pr.ok:
                fails.append((st, u"项目里没有可用的三维视图，无法探测土建"))
                continue
            try:
                ctx = probe_station(st, pr, r, (st.width_mm / 2.0 + r["clear_each_side_mm"]) * MM + post_half)
                p = choose(st, ctx, fams, r)
                plans.append((st, p))
            except SizeFail as ex:
                fails.append((st, _u(ex)))
    return {'members': ms, 'skipped': skipped, 'groups': groups, 'plans': plans, 'fails': fails, 'existing': nexist,
            'probe': pr, 'fams': fams}


def existing_mine_for(ids):
    """已有的、本插件生成且标记里含这些管线 id 的支架。"""
    out = []
    ids = set(ids)
    for e, mine in all_support_instances():
        if not mine:
            continue
        try:
            txt = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString() or u""
            tail = txt.split(u"|")[-1]
            if any(int(x) in ids for x in tail.split(u",") if x.strip().lstrip(u"-").isdigit()):
                out.append(e)
        except Exception:
            pass
    return out


def execute(pl, r, old):
    stats = {'made': 0, 'deleted': 0, 'fail': 0, 'errors': [], 'bad': {}}
    t = _tx(TITLE)
    t.Start()
    try:
        if old:
            doc.Delete(List[DB.ElementId]([e.Id for e in old]))
            stats['deleted'] = len(old)
        for k, (st, p) in enumerate(pl['plans']):
            if k and k % 300 == 0:
                t.Commit()
                t = _tx(TITLE)
                t.Start()
            sub = DB.SubTransaction(doc)
            sub.Start()
            try:
                _e, bad = place(st, p, r, [m.id for m in st.active], k + 1)
                for n in bad:
                    stats['bad'].setdefault((p.fam.name, n), 0)
                    stats['bad'][(p.fam.name, n)] += 1
                sub.Commit()
                stats['made'] += 1
            except Exception as ex:
                try:
                    sub.RollBack()
                except Exception:
                    pass
                stats['fail'] += 1
                if len(stats['errors']) < 10:
                    stats['errors'].append(_u(ex))
        t.Commit()
    except Exception:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        raise
    return stats


# ============================================================
# 汇总文字
# ============================================================
def summarize(pl, r):
    lines = []
    ms = pl['members']
    kinds = {}
    for m in ms:
        kinds[m.kind] = kinds.get(m.kind, 0) + 1
    kn = {u"pipe": u"水管", u"duct": u"风管", u"tray": u"桥架"}
    lines.append(u"可布置的管线 %d 根（%s），分成 %d 组。" % (len(ms), u"、".join(u"%s %d" % (kn[k], v) for k, v in sorted(kinds.items())) or u"无", len(pl['groups'])))
    by = {}
    over = 0
    for st, p in pl['plans']:
        key = p.fam.name.replace(u"HW-", u"")
        key = key.split(u"_m")[0]
        spec = u"横担%s" % angle_label(*p.beam) if p.beam else u""
        by.setdefault(key, []).append((st, p))
        if p.over:
            over += 1
    lines.append(u"将布置支吊架 %d 个：" % len(pl['plans']))
    for k, v in sorted(by.items(), key=lambda kv: -len(kv[1])):
        beams = {}
        for st, p in v:
            if p.beam:
                beams[angle_label(*p.beam)] = beams.get(angle_label(*p.beam), 0) + 1
        bs = u"（横担 %s）" % u"、".join(u"%s×%d" % (a, n) for a, n in sorted(beams.items())) if beams else u""
        lines.append(u"  · %s：%d 个%s" % (k, len(v), bs))
    if over:
        lines.append(u"其中 %d 个横担超过优先规格 %s（荷载大，已选更大角钢；也可以缩短间距）。" % (over, r["beam_pref_max"]))
    if pl['existing']:
        lines.append(u"旁边已有别的支吊架、跳过的站位 %d 个。" % pl['existing'])
    if pl['fails']:
        reasons = {}
        for st, why in pl['fails']:
            reasons.setdefault(why, 0)
            reasons[why] += 1
        lines.append(u"无法布置的站位 %d 个，原因：" % len(pl['fails']))
        for why, n in sorted(reasons.items(), key=lambda kv: -kv[1])[:6]:
            lines.append(u"  · %d 个：%s" % (n, why))
    pr = pl['probe']
    if pr.ok:
        lines.append(u"土建探测使用三维视图「%s」（含链接模型；视图里被隐藏的土建探测不到）。" % _u(pr.view.Name))
    if pl['skipped']:
        by2 = {}
        for e, why in pl['skipped']:
            by2.setdefault(why, 0)
            by2[why] += 1
        lines.append(u"跳过的管线 %d 根：%s" % (len(pl['skipped']), u"；".join(u"%s %d" % (w, n) for w, n in by2.items())))
    return lines


MAX_PREVIEW = 400           # 预览最多画这么多个支架，再多转起来会卡


def layout_scene(pl, r):
    """整片布置的三维示意：管线 + 每个支架（按算出的尺寸画，用自己的族时外形以族为准）。"""
    sc = S3Scene()
    plans = pl['plans'][:MAX_PREVIEW]
    p0 = plans[0][0].g.world(plans[0][0].u, plans[0][0].sc, 0)
    z0 = min(st.bot_z for st, p in plans)

    def mm(x, y, z):
        return ((x - p0.X) * FT, (y - p0.Y) * FT, (z - z0) * FT)
    show = set(m.id for st, p in plans for m in st.active)
    for m in pl['members']:
        if m.id not in show:
            continue
        a, b = mm(m.a.X, m.a.Y, m.a.Z), mm(m.b.X, m.b.Y, m.b.Z)
        if m.kind == u"pipe":
            sc.cyl(a, b, m.w * FT / 2.0, S3_PIPE, 1.0, 12)
        else:
            sc.bar(a, b, m.w * FT, m.h * FT, S3_DUCT if m.kind == u"duct" else S3_TRAY)
    for st, p in plans:
        w = st.g.world(st.u, p.pos_s, p.z0)
        s3_parts(sc, support_parts(p.fam.kind, plan_vals(p, r)), S3_WARN if p.over else S3_STEEL, plan_angle(st.g, p), mm(w.X, w.Y, w.Z), 8)
    if len(pl['plans']) > MAX_PREVIEW:
        sc.note = u"只画了前 %d 个支架" % MAX_PREVIEW
    elif any(p.over for st, p in plans):
        sc.note = u"红色：横担超过优先规格"
    return sc


def write_log(pl):
    try:
        if not os.path.isdir(RULES_DIR):
            os.makedirs(RULES_DIR)
        with open(LOG_PATH, "w", encoding="utf-8") as f:
            f.write(TITLE + u"\n")
            for st, p in pl['plans']:
                f.write(u"%s | 成员 %s | 重 %.0f kg | 宽 %.0f | %s\n" % (
                    p.desc, u",".join(u"%d" % m.id for m in st.active), st.total_kg, st.width_mm, u""))
            for st, why in pl['fails']:
                f.write(u"失败 成员 %s：%s\n" % (u",".join(u"%d" % m.id for m in st.active), why))
    except Exception:
        pass


# ============================================================
# 选择与界面
# ============================================================
CATS = (int(DB.BuiltInCategory.OST_PipeCurves), int(DB.BuiltInCategory.OST_DuctCurves), int(DB.BuiltInCategory.OST_CableTray))


class _MepFilter(ISelectionFilter):
    def AllowElement(self, e):
        try:
            return e.Category is not None and thl_eid(e.Category.Id) in CATS
        except Exception:
            return False

    def AllowReference(self, ref, p):
        return False


def selected_mep():
    out = []
    try:
        for i in uidoc.Selection.GetElementIds():
            e = doc.GetElement(i)
            if e is not None and e.Category is not None and thl_eid(e.Category.Id) in CATS:
                out.append(e)
    except Exception:
        pass
    return out


def pick_mep():
    try:
        return list(uidoc.Selection.PickElementsByRectangle(_MepFilter(), u"框选要布置支吊架的水管 / 风管 / 桥架，拖出框就行（Esc 取消）"))
    except Exception:
        return None


def _cat_text(elems):
    n = {}
    for e in elems:
        k = u"%s" % e.Category.Name
        n[k] = n.get(k, 0) + 1
    return u"、".join(u"%s %d" % kv for kv in sorted(n.items(), key=lambda kv: -kv[1]))


# ---- 操作演示 ----
def _dm_hang(s, x, y, k, c=None):
    """一个 U 型吊架：两根吊杆加横担，k 从 0 到 1 长出来。"""
    if k <= 0:
        return
    c, b = c or s.Blue, 18 + (y - 18) * k
    s.Pipe(c, 3, x, 18, x, b)
    s.Pipe(c, 3, x + 44, 18, x + 44, b)
    if k > 0.9:
        s.Pipe(c, 4, x, y, x + 44, y)


def _dm_slab(s):
    s.Box(s.Gray, 10, 8, 260, 10)


def _dm_auto(s, t):
    _dm_slab(s)
    k = s.Ease(t, 0.06, 0.26)
    for y in (58, 74):
        s.Pipe(s.Mute, 8, 26, y, 254, y)
    if t < 0.5:
        s.Drag(16, 44, 264, 90, k)
    s.Button(u"预览并布置", 100, 98, 80, 0.44 < t < 0.52)
    for i in range(5):
        a = s.Ease(t, 0.54 + i * 0.05, 0.62 + i * 0.05)
        if a > 0:
            s.Pipe(s.Blue, 3, 40 + i * 50, 18, 40 + i * 50, 18 + 64 * a)
    s.Click(t, 0.44, 140, 109)
    if t < 0.28:
        s.Mouse(t, 0.06, 16, 44, 0.26, 264, 90)
    else:
        s.Mouse(t, 0.28, 264, 90, 0.42, 140, 109)
    s.Done(t)


def _dm_form(s, t):
    n = min(2, int(t * 3))
    s.Text((u"上面有楼板：吊架", u"下面有地面：落地架", u"旁边有墙：墙边支架")[n], 140, 112, s.Ink)
    if n == 0:
        _dm_slab(s)
        _dm_hang(s, 118, 74, s.Ease(t, 0.02, 0.2))
    elif n == 1:
        s.Box(s.Gray, 10, 92, 260, 8)
        k = s.Ease(t, 0.35, 0.52)
        s.Pipe(s.Blue, 3, 118, 92, 118, 92 - 42 * k)
        s.Pipe(s.Blue, 3, 162, 92, 162, 92 - 42 * k)
        if k > 0.9:
            s.Pipe(s.Blue, 4, 118, 50, 162, 50)
    else:
        s.Box(s.Gray, 96, 8, 12, 92)
        s.Pipe(s.Blue, 4, 108, 74, 108 + 58 * s.Ease(t, 0.68, 0.84), 74)
    y = 62 if n != 1 else 38
    s.Dot(s.Mute, 130, y, 9)
    s.Dot(s.Mute, 150, y, 9)


def _dm_span(s, t):
    _dm_slab(s)
    s.Pipe(s.Mute, 8, 26, 62, 254, 62)
    dense = t > 0.5
    s.Text(u"间距系数 %s" % (u"50" if dense else u"100"), 140, 100, s.Ink)
    for i in range(3):
        s.Pipe(s.Blue, 3, 50 + i * 90, 18, 50 + i * 90, 68)
    k = s.Ease(t, 0.52, 0.7)
    for i in range(2):
        if k > 0:
            s.Pipe(s.Blue, 3, 95 + i * 90, 18, 95 + i * 90, 18 + 50 * k)
    s.Done(t)


def _dm_family(s, t):
    on = t > 0.42
    s.Row(0, u"吊架：内置角钢", None, not on, 10, 124, 26)
    s.Row(1, u"吊架：我的吊架族", None, on, 10, 124, 26)
    s.Frame(s.Gray, 146, 10, 124, 104)
    c = s.Ink if not on else s.Blue
    s.Pipe(c, 3 if not on else 5, 178, 24, 178, 84)
    s.Pipe(c, 3 if not on else 5, 238, 24, 238, 84)
    s.Pipe(c, 4 if not on else 7, 178, 84, 238, 84)
    s.Click(t, 0.4, 70, 56)
    s.Mouse(t, 0.05, 120, 104, 0.38, 70, 56)
    s.Done(t)


def _dm_delete(s, t):
    _dm_slab(s)
    s.Pipe(s.Mute, 8, 26, 58, 254, 58)
    k = s.Ease(t, 0.5, 0.64)
    for i in range(5):
        if k < 1:
            s.Pipe(s.Orange if t > 0.3 else s.Blue, 3, 40 + i * 50, 18, 40 + i * 50, 18 + 48 * (1 - k))
    s.Button(u"删除已布置的", 96, 92, 88, 0.3 < t < 0.38, False)
    s.Click(t, 0.3, 140, 103)
    s.Mouse(t, 0.04, 230, 76, 0.28, 140, 103)
    s.Done(t)


CLIPS = [
    lk_clip(u"预览并布置", u"框选管线，点「预览并布置」。先看三维效果和数量，确认后才生成。", _dm_auto),
    lk_clip(u"自动判断形式", u"按现场有没有楼板、地面、墙，自己选吊架、落地架还是墙边支架。", _dm_form, 5.4),
    lk_clip(u"改疏密", u"间距系数 100 是按规范表，改小就密一些。", _dm_span),
    lk_clip(u"换成自己的族", u"在「支架族与参数」里载入 .rfa，把宽度、高度对应到族参数。", _dm_family),
    lk_clip(u"删除已布置的", u"只删选中管线上本插件布置的支架，你自己放的不动。", _dm_delete),
]
MODES = [("auto", u"自动：按现场土建判断（推荐）"), ("hang", u"只用 U 型吊架"), ("stand", u"只用落地龙门架"), ("wall", u"只用墙边支架")]
PREFS = [("short", u"取自由长度较短的"), ("hang", u"优先吊架"), ("stand", u"优先落地龙门架")]
WIN_POS = {}               # 框选时窗口要先关掉，回来放在原处


def main_dialog(picked, r, say, delete):
    """主界面：一屏。picked 是选中情况的一句话，say 是窗口底部那句话；delete(问过没有) 删支架，返回 (要写的话, 要不要再点一次)。
    返回 (动作, 规则)；动作 run / re-pick / None。规则设置、支架族、删除都在这个窗口上面做，不用关窗。"""
    import System.Windows.Forms as W
    import System.Drawing as D
    f = W.Form()
    f.Text = TITLE
    f.Font = D.Font(u"Microsoft YaHei UI", 9.0)
    f.StartPosition = W.FormStartPosition.CenterScreen
    f.FormBorderStyle = W.FormBorderStyle.FixedDialog
    f.MaximizeBox = False
    f.MinimizeBox = False
    f.ClientSize = D.Size(804, 336)
    st = {'act': None, 'r': dict(r), 'sure': False}

    def put(c, text, x, y, w, h):
        c.Text = text
        c.Location = D.Point(x, y)
        c.Size = D.Size(w, h)
        f.Controls.Add(c)
        return c

    def combo(items, key, y):
        c = W.ComboBox()
        c.DropDownStyle = W.ComboBoxStyle.DropDownList
        for k, t in items:
            c.Items.Add(t)
        keys = [k for k, t in items]
        c.SelectedIndex = keys.index(r[key]) if r[key] in keys else 0
        c.Location = D.Point(130, y)
        c.Size = D.Size(350, 26)
        f.Controls.Add(c)
        return c
    put(W.Label(), picked or u"还没选管线，点右边「框选管线」", 20, 18, 350, 22).AutoEllipsis = True
    b_re = put(W.Button(), u"重新框选" if picked else u"框选管线", 380, 12, 100, 28)
    put(W.Label(), u"支架形式", 20, 60, 108, 22)
    cb = combo(MODES, "mode", 56)
    put(W.Label(), u"上下都能依托时", 20, 98, 108, 22)
    cp = combo(PREFS, "prefer", 94)
    put(W.Label(), u"完成面补偿 mm", 20, 136, 108, 22)
    tb = put(W.TextBox(), u"%g" % r["finish_add_mm"], 130, 132, 80, 26)
    put(W.Label(), u"楼板没含面层时，填面层厚度", 222, 136, 258, 22)
    put(W.Label(), u"间距系数 %", 20, 174, 108, 22)
    ts = put(W.TextBox(), u"%g" % r["span_scale_pct"], 130, 170, 80, 26)
    put(W.Label(), u"100 = 按规范表，想密一点改小", 222, 174, 258, 22)
    b_set = put(W.Button(), u"规则设置…", 20, 210, 130, 30)
    b_fam = put(W.Button(), u"支架族与参数…", 160, 210, 130, 30)
    b_ok = put(W.Button(), u"预览并布置", 20, 254, 130, 34)
    b_ok.Enabled = bool(picked)
    b_del = put(W.Button(), u"删除已布置的", 160, 254, 130, 34)
    b_del.Enabled = bool(picked)
    b_x = put(W.Button(), u"关闭", 390, 254, 90, 34)
    bar = put(W.Label(), say, 20, 300, 764, 30)
    bar.AutoEllipsis = True
    demo = lk_demo(f, CLIPS, 500, 12, 292, 246)
    demo.follow(b_ok, u"预览并布置")
    demo.follow(cb, u"自动判断形式")
    demo.follow(cp, u"自动判断形式")
    demo.follow(ts, u"改疏密")
    demo.follow(b_fam, u"换成自己的族")
    demo.follow(b_del, u"删除已布置的")
    lk_help(f, TITLE, CLIPS, 720, 262)

    def take(strict):
        """把界面上改过的收进规则。数字不对时 strict 才拦住。"""
        o = st['r']
        o["mode"], o["prefer"] = MODES[cb.SelectedIndex][0], PREFS[cp.SelectedIndex][0]
        good = True
        for key, t, low in (("finish_add_mm", tb, None), ("span_scale_pct", ts, 1.0)):
            try:
                v = float(t.Text)
                if v != v or abs(v) > 1e5 or (low is not None and v < low):
                    raise ValueError()
                o[key] = v
            except ValueError:
                good = False
                if strict:
                    bar.Text = u"「%s」要填数字%s。" % ((u"完成面补偿", u"") if low is None else (u"间距系数", u"，不能小于 1"))
                    t.Focus()
                    return False
        return good or not strict

    def leave(act):
        def go(s, e):
            if take(act == 'run'):
                st['act'] = act
                f.Close()
        return go

    def side(fn, done):
        def go(s, e):
            take(False)
            try:
                st['r'] = fn(st['r'])
                save_rules(st['r'])
                tb.Text, ts.Text = u"%g" % st['r']["finish_add_mm"], u"%g" % st['r']["span_scale_pct"]
                for c, items, key in ((cb, MODES, "mode"), (cp, PREFS, "prefer")):
                    keys = [k for k, t in items]
                    if st['r'][key] in keys:
                        c.SelectedIndex = keys.index(st['r'][key])
                bar.Text = done
            except Exception as ex:
                bar.Text = u"出错了：%s" % _u(ex)
        return go

    def drop(s, e):
        try:
            bar.Text, st['sure'] = delete(st['sure'])
        except Exception as ex:
            bar.Text, st['sure'] = u"出错了，没有删：%s" % _u(ex), False
        b_del.Text = u"确认删除" if st['sure'] else u"删除已布置的"

    def calm(s, e):
        if st['sure']:
            st['sure'] = False
            b_del.Text = u"删除已布置的"
            bar.Text = u"没有删。"
    b_re.Click += leave('re-pick')
    b_ok.Click += leave('run')
    b_x.Click += lambda s, e: f.Close()
    b_set.Click += side(settings_dialog, u"规则存好了，点「预览并布置」生效。")
    b_fam.Click += side(families_dialog, u"支架族存好了，点「预览并布置」生效。")
    b_del.Click += drop
    b_del.Leave += calm
    f.CancelButton = b_x
    f.AcceptButton = b_ok if picked else b_re
    lk_main(b_ok if picked else b_re)
    lk_danger(b_del)
    ff_fit(f)
    if WIN_POS:
        f.StartPosition = W.FormStartPosition.Manual
        f.Location = WIN_POS['at']
    f.FormClosing += lambda s, e: WIN_POS.__setitem__('at', f.Location)
    f.ShowDialog()
    f.Dispose()
    return st['act'], st['r']


def settings_dialog(r):
    while True:
        v = su_fields_dialog(TITLE + u" — 规则", u"这里是选型、间距、荷载的全部规则。改好点「保存」。", FIELDS, r, DEFAULT_RULES,
                             width=720, height=700, preview=demo_scene, preview_fields=DEMO_FIELDS, scheme=u"支吊架布置")
        if v is None:
            return r
        try:
            parse_table(v["pipe_table_ins"])
            parse_table(v["pipe_table_bare"])
        except ValueError as ex:
            forms.alert(_u(ex), title=TITLE)
            r = dict(r)
            r.update(v)
            continue
        out = dict(r)
        out.update(v)
        return out


def families_dialog(r):
    v = fs_dialog(doc, TITLE + u" — 支架族与参数", family_slots(), r["families"],
                  u"左边选一种支架，中间选用哪个族、把算出的尺寸写到族的哪个参数，右边看效果。族要按「X 轴 = 横跨管线、Y 轴 = 沿管线」建，"
                  u"插入点：吊架在板底中心，落地架在地面中心，墙边支架在墙面。方向或位置不同的用转角、偏移调。")
    if v is None:
        return r
    out = dict(r)
    out["families"] = dict((k, c) for k, c in v.items() if c["src"] != "auto")
    return out


def delete_flow(elems, sure):
    """第一次点只数有多少个，第二次点才删。返回 (窗口底部要写的话, 要不要再点一次)。"""
    old = existing_mine_for([thl_eid(e.Id) for e in elems])
    if not old:
        return u"选中的管线上没有本插件布置的支吊架。", False
    ok, blocked = wg_split(doc, old)
    if not ok:
        return u"这 %d 个支吊架被别人占用，删不了。" % len(blocked), False
    if not sure:
        return u"要删掉选中管线上本插件布置的 %d 个支吊架，再点一次「确认删除」。%s" % (len(ok), u"另有 %d 个被别人占用，不删。" % len(blocked) if blocked else u""), True
    t = _tx(u"删除支吊架")
    t.Start()
    doc.Delete(List[DB.ElementId]([e.Id for e in ok]))
    if t.Commit() != DB.TransactionStatus.Committed:
        return u"没有删成，Revit 把这一步退回了。", False
    return u"已删除 %d 个，Ctrl+Z 可以撤销。" % len(ok), False


def layout_flow(elems, r):
    """预览、确认、生成。返回窗口底部要写的话。"""
    pl = plan_all(elems, r)
    lines = summarize(pl, r)
    if not pl['plans']:
        forms.alert(u"没有可布置的支吊架。\n" + u"\n".join(lines), title=TITLE)
        return u"没有可布置的支吊架。"
    old = existing_mine_for([m.id for m in pl['members']])
    old_ok, old_blocked = wg_split(doc, old)
    if old_blocked:
        return u"这些管线上已有的支吊架有 %d 个被别人占用、删不了，为避免重复没有布置。" % len(old_blocked)
    if old:
        lines.append(u"这些管线上本插件以前布置的 %d 个支吊架会先删除再重新生成。" % len(old))
    if v3_confirm(TITLE + u" — 预览（还没改模型）", lines, layout_scene(pl, r)) != u"ok":
        return u"没有布置，改好参数再点「预览并布置」。"
    stats = execute(pl, r, old_ok)
    write_log(pl)
    say = u"完成：布置了 %d 个" % stats['made'] + (u"，换掉旧的 %d 个" % stats['deleted'] if stats['deleted'] else u"")
    rep = []
    if stats['fail']:
        rep.append(u"失败 %d 个：" % stats['fail'])
        rep.extend(u"  · " + x for x in stats['errors'])
    if stats['bad']:
        rep.append(u"族参数没写成（公式控制、只读或名字不对），请在「支架族与参数」里检查：")
        rep.extend(u"  · %s 的「%s」%d 处" % (fn, n, c) for (fn, n), c in sorted(stats['bad'].items()))
    if rep:
        forms.alert(say + u"。\n" + u"\n".join(rep) + u"\n明细：%s" % LOG_PATH, title=TITLE)
        return say + u"，有 %d 个没布置成。" % stats['fail'] if stats['fail'] else say + u"，有的族参数没写成。"
    return say + u"。可以接着框选别的管线，Ctrl+Z 可以撤销。"


def main():
    try:
        r = load_rules()
        elems = selected_mep() or pick_mep() or []
        say = u"先看三维预览和数量，确认后才生成。荷载只做简化估算，不含抗震支吊架，重要部位请复核。"
        while True:
            picked = u"已选 %d 根：%s" % (len(elems), _cat_text(elems)) if elems else u""
            act, r = main_dialog(picked, r, say, lambda sure: delete_flow(elems, sure))
            if act == 're-pick':
                elems = pick_mep() or elems
                elems = [e for e in elems if e.IsValidObject]
                say = u"选好了，点「预览并布置」。" if elems else u"没有选到水管、风管或桥架。"
            elif act == 'run':
                save_rules(r)
                try:
                    say = layout_flow(elems, r)
                except UserStop as ex:
                    say = _u(ex)
            else:
                return
    except Exception as ex:
        forms.alert(u"出错了（已回滚，模型没被改）：\n%s\n\n%s" % (_u(ex), _u(traceback.format_exc())), title=TITLE)


if __name__ == '__main__':
    main()
