# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "梁板墙\n批量配筋"
__author__ = "tianheluo"
__doc__ = ("一次选多根梁、多块楼板、多面墙，按平法写法填参数，批量生成实体钢筋。\n"
           "梁：上下通长筋（可分排）、腰筋和拉筋、加密/非加密箍筋；板：底筋和面筋双向；墙：水平筋、竖向筋双排加拉筋。板和墙自动避开洞口。\n"
           "只按你填的参数布置，不做受力计算，也不判断是否满足规范。先看根数和重量再生成，可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米。
# ============================================================
import math
import re

GRADES = {"A": "300", "B": "335", "C": "400", "D": "500", "E": "500"}      # 平法里常用的字母代号 → 牌号数字


def parse_bars(s, name="纵筋"):
    """「4C25」「6C25 4/2」「G4C12」→ dict(n, grade, d, rows)；留空 → None；写错抛 ValueError。rows 按书写顺序（从上到下）。"""
    t = (s or "").strip().upper().replace("Φ", "C").replace("φ", "C")
    if not t:
        return None
    m = re.match(r"^[GN]?\s*(\d+)\s*([A-E])\s*(\d+)(?:\s+(\d+(?:/\d+)+))?$", t)
    if not m:
        raise ValueError("「%s」写成 4C25 或 6C25 4/2 这种格式，现在是：%s" % (name, s))
    n, d = int(m.group(1)), float(m.group(3))
    rows = [int(x) for x in m.group(4).split("/")] if m.group(4) else [n]
    if sum(rows) != n or min(rows) < 1:
        raise ValueError("「%s」各排根数加起来不等于总根数：%s" % (name, s))
    return dict(n=n, grade=m.group(2), d=d, rows=rows)


def parse_dist(s, name="钢筋"):
    """「C10@150」「C8@100/200(4)」→ dict(grade, d, s, s2, legs)；留空 → None；写错抛 ValueError。"""
    t = (s or "").strip().upper().replace("Φ", "C").replace("φ", "C").replace("（", "(").replace("）", ")").replace(" ", "")
    if not t:
        return None
    m = re.match(r"^([A-E])(\d+)@(\d+)(?:/(\d+))?(?:\((\d)\))?$", t)
    if not m:
        raise ValueError("「%s」写成 C10@150 或 C8@100/200(2) 这种格式，现在是：%s" % (name, s))
    a, b = float(m.group(3)), float(m.group(4) or m.group(3))
    if a < 30 or b < 30:
        raise ValueError("「%s」间距太小：%s" % (name, s))
    return dict(grade=m.group(1), d=float(m.group(2)), s=a, s2=b, legs=int(m.group(5) or 2))


def spread(a, b, step):
    """a 到 b 之间按不大于 step 均分 → (根数, 实际间距)。"""
    if b - a < 1.0:
        return 1, 0.0
    k = int(math.ceil((b - a) / step - 1e-6))
    return k + 1, (b - a) / k


def stirrup_zones(L, first, dense, sa, sn):
    """箍筋沿梁长的分区 → [(起点, 根数, 间距)]。两端各 dense 长度按 sa，中间按不大于 sn 均分。"""
    a, b = first, L - first
    if b <= a:
        return [(L / 2.0, 1, 0.0)]
    if sa == sn or dense * 2 >= L - 2 * sa:
        n, s = spread(a, b, sa)
        return [(a, n, s)]
    n1 = int(math.floor((dense - first) / sa + 1e-6)) + 1 if dense > first else 1
    e1 = a + (n1 - 1) * sa
    e2 = b - (n1 - 1) * sa
    out = [(a, n1, sa if n1 > 1 else 0.0)]
    k = int(math.ceil((e2 - e1) / sn - 1e-6))
    if k > 1:
        s = (e2 - e1) / k
        out.append((e1 + s, k - 1, s if k > 2 else 0.0))
    out.append((e2, n1, sa if n1 > 1 else 0.0))
    return out


def beam_layout(L, b, h, p):
    """矩形梁 → 钢筋组 [dict(kind, spec, pts, dir, n, step, tie, closed)]。
    坐标：x 沿梁 0~L，y 横向 0~b，z 向上 0~h。dir 是成组排布方向（'x' / 'y'）。放不下抛 ValueError。"""
    st = p["stirrup"]
    c, ds = p["cover"], st["d"]
    out = []
    iw = b - 2 * c - 2 * ds
    if iw < 40 or h - 2 * c - 2 * ds < 40:
        raise ValueError("截面太小，放不下箍筋")

    def xs(up):
        """纵筋两端：伸入支座、弯折。返回折线 x、z 偏移的函数。"""
        e, bend = p["anchor"], p["bend"]
        x0, x1 = (-e, L + e) if e > 0 else (c, L - c)
        sg = 1 if up else -1

        def line(y, z):
            pts = [(x0, y, z), (x1, y, z)]
            if bend > 0:
                pts = [(x0, y, z + sg * bend)] + pts + [(x1, y, z + sg * bend)]
            return pts
        return line

    def rows(spec, top, label):
        d = spec["d"]
        order = spec["rows"] if top else list(reversed(spec["rows"]))      # 从外排到内排
        zs = []
        for k, n in enumerate(order):
            off = c + ds + d / 2.0 + k * (d + max(25.0, d))
            z = h - off if top else off
            span = iw - d
            if n > 1 and span / (n - 1) - d < 20:
                raise ValueError("%s一排放 %d 根净距不到 20 mm，请分排" % (label, n))
            y0 = c + ds + d / 2.0 if n > 1 else b / 2.0
            out.append(dict(kind=label, spec=spec, pts=xs(not top)(y0, z), dir="y", n=n,
                            step=span / (n - 1) if n > 1 else 0.0, tie=False, closed=False))
            zs.append(z)
        return zs
    zt = rows(p["top"], True, "上部筋") if p["top"] else [h - c - ds]
    zb = rows(p["bot"], False, "下部筋") if p["bot"] else [c + ds]
    if min(zt) - max(zb) < 40:
        raise ValueError("梁高放不下这么多排钢筋")
    zones = stirrup_zones(L, 50.0, p["dense"], st["s"], st["s2"])

    def hoop(y0, y1):
        z0, z1 = c + ds / 2.0, h - c - ds / 2.0
        for x, n, step in zones:
            out.append(dict(kind="箍筋", spec=st, pts=[(x, y0, z0), (x, y1, z0), (x, y1, z1), (x, y0, z1)], dir="x",
                            n=n, step=step, tie=True, closed=True))
    hoop(c + ds / 2.0, b - c - ds / 2.0)
    if st["legs"] == 4:
        ref = p["bot"] or p["top"]
        nb = max(ref["rows"]) if ref else 0
        if nb < 4:
            raise ValueError("四肢箍要求一排至少 4 根纵筋")
        i0 = (nb - 1) // 3
        gap = (iw - ref["d"]) / (nb - 1)
        y0 = c + ds + ref["d"] / 2.0 + i0 * gap - ref["d"] / 2.0 - ds / 2.0
        hoop(y0, b - y0)
    elif st["legs"] != 2:
        raise ValueError("箍筋肢数目前只支持 2 或 4")
    w = p["waist"]
    if w:
        if w["n"] % 2:
            raise ValueError("腰筋是两侧总根数，要填偶数")
        k = w["n"] // 2
        lo, hi = max(zb), min(zt)
        for i in range(k):
            z = lo + (hi - lo) * (i + 1) / (k + 1)
            y0 = c + ds + w["d"] / 2.0
            x0, x1 = (-p["anchor"], L + p["anchor"]) if p["anchor"] > 0 else (c, L - c)
            out.append(dict(kind="腰筋", spec=w, pts=[(x0, y0, z), (x1, y0, z)], dir="y", n=2, step=b - 2 * y0, tie=False, closed=False))
            if p["tie"]:
                t = p["tie"]
                n, step = spread(50.0, L - 50.0, t["s"])
                zz = z + w["d"] / 2.0 + t["d"] / 2.0
                out.append(dict(kind="拉筋", spec=t, pts=[(50.0, c + t["d"] / 2.0, zz), (50.0, b - c - t["d"] / 2.0, zz)], dir="x",
                                n=n, step=step, tie=True, closed=False))
    return out


# ------------------------------------------------------------ 板、墙：按真实轮廓排直线
def rotate(loops, a):
    ca, sa = math.cos(a), math.sin(a)
    return [[(x * ca + y * sa, -x * sa + y * ca) for x, y in lp] for lp in loops]


def longest_angle(loop):
    """最长边方向，归到 (-45°, 45°]，让板筋顺着板边。"""
    best, ang = 0.0, 0.0
    for i in range(len(loop)):
        x0, y0 = loop[i - 1]
        x1, y1 = loop[i]
        L = math.hypot(x1 - x0, y1 - y0)
        if L > best + 1.0:
            best, ang = L, math.atan2(y1 - y0, x1 - x0)
    q = math.pi / 2
    ang = ang - q * round(ang / q)
    return 0.0 if abs(ang) < 1e-6 else ang


def scan(loops, v, cover):
    """水平线 y=v 落在轮廓内（扣掉洞口）的区间，两端各缩 cover（斜边按角度放大）。"""
    xs = []
    v += 1e-4           # 避开正好压在顶点上
    for lp in loops:
        for i in range(len(lp)):
            x0, y0 = lp[i - 1]
            x1, y1 = lp[i]
            if (y0 > v) != (y1 > v):
                sin = abs(y1 - y0) / math.hypot(x1 - x0, y1 - y0)
                xs.append((x0 + (v - y0) * (x1 - x0) / (y1 - y0), cover / max(sin, 0.2)))
    xs.sort()
    out = []
    for i in range(0, len(xs) - 1, 2):
        a, b = xs[i][0] + xs[i][1], xs[i + 1][0] - xs[i + 1][1]
        if b - a >= 100.0:
            out.append((a, b))
    return out


def line_sets(loops, step, cover, first=50.0):
    """轮廓里沿 x 方向的一层钢筋 → [dict(x0, x1, y, n, step)]；长度相同、连着的合成一组。"""
    ys = [q[1] for lp in loops for q in lp]
    lo, hi = min(ys) + first, max(ys) - first
    if hi < lo:
        return []
    n, s = spread(lo, hi, step)
    done, live = [], []
    for i in range(n):
        y = lo + i * s
        nxt = []
        for a, b in scan(loops, y, cover):
            hit = None
            for g in live:
                if abs(g["x0"] - a) < 2.0 and abs(g["x1"] - b) < 2.0:
                    hit = g
                    break
            if hit is not None:
                live.remove(hit)
                hit["n"] += 1
                hit["step"] = s
            else:
                hit = dict(x0=a, x1=b, y=y, n=1, step=0.0)
                done.append(hit)
            nxt.append(hit)
        live = nxt
    return done


def swap_xy(loops):
    return [[(y, x) for x, y in lp] for lp in loops]


def tie_sets(loops, step, edge):
    """拉筋：矩形网格点落在轮廓里（离边 edge 以上）的，按行合成组 → [(x, y, n, step)]。"""
    ys = [q[1] for lp in loops for q in lp]
    xs = [q[0] for lp in loops for q in lp]
    out = []
    n, s = spread(min(ys) + edge, max(ys) - edge, step)
    m, sx = spread(min(xs) + edge, max(xs) - edge, step)
    for i in range(n):
        y = min(ys) + edge + i * s
        run = None
        iv = scan(loops, y, edge - 0.5)
        for k in range(m):
            x = min(xs) + edge + k * sx
            if any(a <= x <= b for a, b in iv):
                if run is None:
                    run = [x, y, 0]
                run[2] += 1
            elif run is not None:
                out.append((run[0], run[1], run[2], sx))
                run = None
        if run is not None:
            out.append((run[0], run[1], run[2], sx))
    return out


def slab_layout(loops, thick, p):
    """板 → 钢筋组。坐标：x、y 平面（已转到板的主方向），z 向上，板底 0、板顶 thick。"""
    out = []
    c = p["cover"]

    def layer(sx, sy, top):
        """外层沿 x、内层沿 y。"""
        z = 0.0
        for k, sp in enumerate((sx, sy)):
            if sp is None:
                continue
            zz = c + z + sp["d"] / 2.0
            z += sp["d"]
            zz = thick - zz if top else zz
            lps = loops if k == 0 else swap_xy(loops)
            bend = p["bend"] if top else 0.0
            for g in line_sets(lps, sp["s"], c):
                f = (lambda u, v, w: (u, v, w)) if k == 0 else (lambda u, v, w: (v, u, w))
                pts = [f(g["x0"], g["y"], zz), f(g["x1"], g["y"], zz)]
                if bend > 0:
                    pts = [f(g["x0"], g["y"], zz - bend)] + pts + [f(g["x1"], g["y"], zz - bend)]
                out.append(dict(kind=("面筋" if top else "底筋") + ("主向" if k == 0 else "次向"), spec=sp, pts=pts,
                                dir="y" if k == 0 else "x", n=g["n"], step=g["step"], tie=False, closed=False))
        return z
    a = layer(p["bx"], p["by"], False)
    b = layer(p["tx"], p["ty"], True)
    if 2 * c + a + b > thick:
        raise ValueError("板厚 %.0f mm 放不下这些钢筋" % thick)
    if p["bend"] > thick - 2 * c:
        raise ValueError("面筋端部下弯长度超过板厚减保护层")
    return out


def wall_layout(loops, thick, p):
    """墙 → 钢筋组。坐标：x 沿墙、y 向上、z 从外侧面往里 0~thick。水平筋在外、竖向筋在内，双排。"""
    c, H, V, T = p["cover"], p["h"], p["v"], p["tie"]
    dh = H["d"] if H else 0.0
    dv = V["d"] if V else 0.0
    if 2 * (c + dh + dv) + 20 > thick:
        raise ValueError("墙厚 %.0f mm 放不下双排钢筋" % thick)
    out = []
    for side in (0, 1):
        lab = "外侧" if side == 0 else "内侧"
        if H:
            z = c + dh / 2.0
            z = z if side == 0 else thick - z
            for g in line_sets(loops, H["s"], c):
                out.append(dict(kind=lab + "水平筋", spec=H, pts=[(g["x0"], g["y"], z), (g["x1"], g["y"], z)], dir="y",
                                n=g["n"], step=g["step"], tie=False, closed=False))
        if V:
            z = c + dh + dv / 2.0
            z = z if side == 0 else thick - z
            top = max(q[1] for lp in loops for q in lp)
            for g in line_sets(swap_xy(loops), V["s"], c):
                y1 = g["x1"] + (p["ext"] + c if p["ext"] > 0 and top - g["x1"] < c + 5 else 0.0)
                out.append(dict(kind=lab + "竖向筋", spec=V, pts=[(g["y"], g["x0"], z), (g["y"], y1, z)], dir="x",
                                n=g["n"], step=g["step"], tie=False, closed=False))
    if T:
        for x, y, n, s in tie_sets(loops, T["s"], 100.0):
            out.append(dict(kind="拉筋", spec=T, pts=[(x, y, c - T["d"] / 2.0), (x, y, thick - c + T["d"] / 2.0)], dir="x",
                            n=n, step=s if n > 1 else 0.0, tie=True, closed=False))
    return out


def bar_len(g):
    q = g["pts"] + ([g["pts"][0]] if g["closed"] else [])
    return sum(math.sqrt(sum((a - b) ** 2 for a, b in zip(q[i], q[i + 1]))) for i in range(len(q) - 1))


def totals(groups):
    """→ (总根数, 组数, 重量 kg，不含弯钩)。"""
    n = sum(g["n"] for g in groups)
    kg = sum(g["n"] * bar_len(g) / 1000.0 * 0.00617 * g["spec"]["d"] ** 2 for g in groups)
    return n, len(groups), kg


BAR_COLORS = {"箍筋": (0.24, 0.44, 0.71), "拉筋": (0.45, 0.45, 0.50), "腰筋": (0.55, 0.35, 0.65)}


def bars_scene(s, kind, size, groups, limit=1200):
    """把钢筋组画进三维场景 s。size：梁 (长, 宽, 高)；板、墙 (轮廓, 厚)。太多时只画前面一部分，返回画了几根。"""
    if kind == "beam":
        L, b, h = size
        s.box((0.0, 0.0, 0.0), (L, b, h), (0.80, 0.80, 0.78), 0.18)
        put = lambda q: q
    else:
        loops, t = size
        xs, ys = [q[0] for q in loops[0]], [q[1] for q in loops[0]]
        put = (lambda q: q) if kind == "slab" else (lambda q: (q[0], q[2], q[1]))       # 墙的 y 是向上
        lo, hi = put((min(xs), min(ys), 0.0)), put((max(xs), max(ys), t))
        s.box(tuple(min(a, b) for a, b in zip(lo, hi)), tuple(max(a, b) for a, b in zip(lo, hi)), (0.80, 0.80, 0.78), 0.15)
    ax = {"x": 0, "y": 1, "z": 2}
    total = sum(g["n"] for g in groups)
    every = max(1, int(math.ceil(total / float(limit))))          # 每组隔几根画一根，各种钢筋都看得到
    done = 0
    for g in groups:
        col = BAR_COLORS.get(g["kind"]) or ((0.71, 0.33, 0.24) if g["kind"][:1] in ("上", "面", "外") else (0.88, 0.56, 0.18))
        ps = g["pts"] + ([g["pts"][0]] if g["closed"] else [])
        i = ax[g["dir"]]
        for k in range(0, g["n"], every):
            q = [put(tuple(v + (k * g["step"] if m == i else 0.0) for m, v in enumerate(p))) for p in ps]
            for a, b in zip(q, q[1:]):
                if a != b:
                    s.cyl(a, b, g["spec"]["d"] / 2.0, col, 1.0, 6)
            done += 1
    n, m, kg = totals(groups)
    s.note = "%d 根，约 %.0f kg（不含弯钩）%s。只按参数布置，不做受力计算。" % (n, kg, "" if every == 1 else "，图上每 %d 根画 1 根" % every)
    return done


# ============================================================
# Revit
# ============================================================
import io
import json
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms, script
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/compat2020.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py

import System.Windows.Forms as WF
import System.Drawing as SD

TITLE = "梁板墙批量配筋"
FT = 304.8
DEF = {
    "beam": {"top": "2C20", "bot": "3C20", "waist": "", "tie": "", "stirrup": "C8@100/200(2)", "dense": 900, "cover": 25, "anchor": 0, "bend": 0},
    "slab": {"bx": "C10@200", "by": "C10@200", "tx": "C10@200", "ty": "C10@200", "bend": 0, "cover": 15, "follow": True},
    "wall": {"h": "C10@200", "v": "C10@200", "tie": "C6@600", "ext": 0, "cover": 15},
}
FIELDS = {
    "beam": [dict(kind="header", label="梁（矩形直梁）"),
             dict(key="top", label="上部通长筋", hint="如 2C20；分两排写 6C25 4/2（从上到下）；留空不布"),
             dict(key="bot", label="下部通长筋", hint="如 3C20；分两排写 6C25 2/4（从上到下）；留空不布"),
             dict(key="waist", label="腰筋（两侧总根数）", hint="如 G4C12；留空不布"),
             dict(key="tie", label="腰筋拉筋", hint="如 C6@400；留空不布"),
             dict(key="stirrup", label="箍筋", required=True, hint="加密/非加密(肢数)，如 C8@100/200(2)；支持 2 肢、4 肢"),
             dict(key="dense", label="加密区长度 mm", kind="num", min=0, hint="梁两端各这么长按加密间距，由你按图纸填"),
             dict(key="anchor", label="纵筋伸入支座 mm", kind="num", min=0, hint="从梁端面往外伸的长度；0 = 只到梁端减保护层"),
             dict(key="bend", label="纵筋端部弯折 mm", kind="num", min=0, hint="上部筋向下弯、下部筋向上弯；0 = 不弯"),
             dict(key="cover", label="保护层 mm", kind="num", min=5, max=200)],
    "slab": [dict(kind="header", label="楼板（水平板）"),
             dict(key="bx", label="底筋 主方向", hint="如 C10@200；留空不布。主方向的筋放外层"), dict(key="by", label="底筋 次方向"),
             dict(key="tx", label="面筋 主方向"), dict(key="ty", label="面筋 次方向"),
             dict(key="bend", label="面筋端部下弯 mm", kind="num", min=0, hint="0 = 不弯"),
             dict(key="follow", label="主方向", kind="bool", bool_text="顺着板的最长边（不勾 = 项目 X 方向）"),
             dict(key="cover", label="保护层 mm", kind="num", min=5, max=200)],
    "wall": [dict(kind="header", label="墙（直墙，双排）"),
             dict(key="h", label="水平分布筋", hint="如 C10@200，放外层；留空不布"), dict(key="v", label="竖向分布筋"),
             dict(key="tie", label="拉筋", hint="如 C6@600（矩形布置）；留空不布"),
             dict(key="ext", label="竖向筋顶部伸出 mm", kind="num", min=0, hint="给上层搭接用；0 = 不伸出"),
             dict(key="cover", label="保护层 mm", kind="num", min=5, max=200)],
}
NAMES = {"beam": "梁", "slab": "楼板", "wall": "墙"}


def _store():
    return script.get_universal_data_file("rebar-bsw", "json")


def load_state():
    d = json.loads(json.dumps(DEF))
    try:
        with io.open(_store(), 'r', encoding='utf-8') as f:
            for k, v in json.load(f).items():
                if k in d:
                    d[k].update(v)
    except Exception:
        pass
    return d


def save_state(d):
    try:
        with io.open(_store(), 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def to_spec(kind, v):
    p = dict(v)
    lab = dict((f["key"], f["label"]) for f in FIELDS[kind] if "key" in f)
    for k in ("top", "bot", "waist"):
        if k in p:
            p[k] = parse_bars(p[k], lab[k])
    for k in ("stirrup", "tie", "bx", "by", "tx", "ty", "h", "v"):
        if k in p:
            p[k] = parse_dist(p[k], lab[k])
    return p


SAMPLE = {"beam": (6000.0, 300.0, 600.0), "slab": ([[(0.0, 0.0), (4000.0, 0.0), (4000.0, 3000.0), (0.0, 3000.0)]], 120.0),
          "wall": ([[(0.0, 0.0), (4000.0, 0.0), (4000.0, 3000.0), (0.0, 3000.0)]], 200.0)}


def layout_of(kind, size, p):
    if kind == "beam":
        return beam_layout(size[0], size[1], size[2], p)
    return (slab_layout if kind == "slab" else wall_layout)(size[0], size[1], p)


def frame_of(kind, e, p):
    """构件的真实尺寸，写法和 SAMPLE 一样。"""
    if kind == "beam":
        return tuple(beam_frame(e)[2:5])
    return tuple((slab_frame(e, p["follow"]) if kind == "slab" else wall_frame(e))[2:4])


def show_of(kind, e):
    def show(v):
        p = to_spec(kind, v)
        if kind == "beam" and p["stirrup"] is None:
            raise ValueError("梁的箍筋不能留空")
        try:
            size, real = frame_of(kind, e, p), True
        except Exception:
            size, real = SAMPLE[kind], False
        gs = layout_of(kind, size, p)
        if not gs:
            raise ValueError("按这些参数没有钢筋可布")
        s = S3Scene()
        bars_scene(s, kind, size, gs)
        s.note = ("选中的第一%s：" % {"beam": "根梁", "slab": "块板", "wall": "道墙"}[kind] if real else "示例构件：") + s.note
        return s
    return show


def ask(kind, st, first=None):
    while True:
        v = su_fields_dialog(TITLE, "填%s的配筋参数，点「保存」进入下一步（会先预览，不会直接生成）。字母 A、B、C、D 对应 HPB300、HRB335、HRB400、HRB500。" % NAMES[kind],
                             FIELDS[kind], st[kind], DEF[kind], width=760, height=640, preview=show_of(kind, first))
        if v is None:
            return None
        st[kind] = v
        try:
            p = to_spec(kind, v)
        except ValueError as ex:
            forms.alert("%s" % ex, title=TITLE)
            continue
        if kind == "beam" and p["stirrup"] is None:
            forms.alert("梁的箍筋不能留空。", title=TITLE)
            continue
        return p


# ------------------------------------------------------------ 几何
def solids_of(geo):
    for g in geo:
        if isinstance(g, DB.Solid):
            if g.Volume > 1e-9:
                yield g
        elif isinstance(g, DB.GeometryInstance):
            for x in solids_of(g.GetInstanceGeometry()):
                yield x


def beam_frame(e):
    """→ (点变换, 向量变换, L, b, h)，毫米局部坐标 x 沿梁、y 横向、z 向上，原点在梁一端的左下角。"""
    lc = e.Location
    if not isinstance(lc, DB.LocationCurve) or not isinstance(lc.Curve, DB.Line):
        raise ValueError("不是直梁")
    tf = e.GetTransform()
    inv = tf.Inverse
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine
    geo = list(solids_of(e.get_Geometry(opt)))
    pts = [inv.OfPoint(q) for s in geo for ed in s.Edges for q in ed.Tessellate()]
    if not pts:
        raise ValueError("取不到梁的实体")
    x0, x1 = min(q.X for q in pts), max(q.X for q in pts)
    y0, y1 = min(q.Y for q in pts), max(q.Y for q in pts)
    z0, z1 = min(q.Z for q in pts), max(q.Z for q in pts)
    vol = sum(s.Volume for s in geo)
    if vol < 0.8 * (x1 - x0) * (y1 - y0) * (z1 - z0):
        raise ValueError("不是矩形截面（或被别的构件切掉太多）")
    # 楼板会把梁顶切掉一截，梁高按没被切之前的算
    if abs(tf.BasisX.Z) < 1e-6:
        try:
            raw = [q.Z for s in solids_of(e.GetOriginalGeometry(opt)) for ed in s.Edges for q in ed.Tessellate()]
            z1 = max(z1, z0 + max(raw) - min(raw))
        except Exception:
            pass

    def P(q):
        return tf.OfPoint(DB.XYZ(x0 + q[0] / FT, y0 + q[1] / FT, z0 + q[2] / FT))
    axes = dict(x=tf.OfVector(DB.XYZ.BasisX), y=tf.OfVector(DB.XYZ.BasisY))
    return P, axes, (x1 - x0) * FT, (y1 - y0) * FT, (z1 - z0) * FT


def face_loops(faces, fn):
    out = []
    for f in faces:
        for loop in f.GetEdgesAsCurveLoops():
            pts = []
            for c in loop:
                pts += [fn(q) for q in list(c.Tessellate())[:-1]]
            if len(pts) >= 3:
                out.append(pts)
    return out


def area(lp):
    return abs(sum(lp[i - 1][0] * lp[i][1] - lp[i][0] * lp[i - 1][1] for i in range(len(lp)))) / 2.0


def slab_frame(e, follow):
    faces = [e.GetGeometryObjectFromReference(r) for r in DB.HostObjectUtils.GetTopFaces(e)]
    faces = [f for f in faces if isinstance(f, DB.PlanarFace)]
    if not faces or any(f.FaceNormal.Z < 0.99999 for f in faces) or max(f.Origin.Z for f in faces) - min(f.Origin.Z for f in faces) > 1e-4:
        raise ValueError("不是水平板（斜板、折板不支持）")
    tp = e.get_Parameter(DB.BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)
    thick = tp.AsDouble() * FT
    loops = face_loops(faces, lambda q: (q.X * FT, q.Y * FT))
    a = longest_angle(max(loops, key=area)) if follow else 0.0
    ca, sa = math.cos(a), math.sin(a)
    zb = faces[0].Origin.Z * FT - thick

    def P(q):
        return DB.XYZ((q[0] * ca - q[1] * sa) / FT, (q[0] * sa + q[1] * ca) / FT, (zb + q[2]) / FT)
    return P, dict(x=DB.XYZ(ca, sa, 0), y=DB.XYZ(-sa, ca, 0)), rotate(loops, a), thick


def wall_frame(e):
    lc = e.Location
    if not isinstance(lc, DB.LocationCurve) or not isinstance(lc.Curve, DB.Line):
        raise ValueError("不是直墙")
    N = e.Orientation
    faces = [e.GetGeometryObjectFromReference(r) for r in DB.HostObjectUtils.GetSideFaces(e, DB.ShellLayerType.Exterior)]
    faces = [f for f in faces if isinstance(f, DB.PlanarFace) and f.FaceNormal.DotProduct(N) > 0.9999]
    if not faces:
        raise ValueError("取不到墙的外侧面（斜墙、幕墙不支持）")
    U = lc.Curve.Direction
    O = faces[0].Origin
    loops = face_loops(faces, lambda q: ((q - O).DotProduct(U) * FT, (q.Z - O.Z) * FT))

    def P(q):
        return O + U * (q[0] / FT) + DB.XYZ.BasisZ * (q[1] / FT) - N * (q[2] / FT)
    return P, dict(x=U, y=DB.XYZ.BasisZ), loops, e.Width * FT


def kind_of(e):
    if isinstance(e, DB.Wall):
        return "wall"
    if isinstance(e, DB.Floor):
        return "slab"
    if e is not None and thl_bic(e.Category) == DB.BuiltInCategory.OST_StructuralFraming and isinstance(e, DB.FamilyInstance):
        return "beam"
    return None


# ------------------------------------------------------------ 钢筋类型
class Types(object):
    def __init__(self, doc):
        self.bars = [(t, thl2_bar_dia(t) * FT, DB.Element.Name.GetValue(t)) for t in
                     DB.FilteredElementCollector(doc).OfClass(DB.Structure.RebarBarType)]
        self.hook = None
        hooks = [(h, DB.Element.Name.GetValue(h)) for h in DB.FilteredElementCollector(doc).OfClass(DB.Structure.RebarHookType)]
        h135 = [x for x in hooks if "135" in x[1]]
        good = [x for x in h135 if "箍" in x[1] or "系" in x[1] or "tirrup" in x[1]]
        if h135:
            self.hook = (good or h135)[0][0]

    def find(self, spec):
        """→ (类型, 提示)；没有这个直径抛 ValueError。"""
        same = [x for x in self.bars if abs(x[1] - spec["d"]) < 0.3]
        if not same:
            ds = sorted(set(int(round(x[1])) for x in self.bars))
            raise ValueError("项目里没有直径 %g 的钢筋类型（现有：%s），请先在「钢筋类型」里加上" % (spec["d"], "、".join("%d" % x for x in ds) or "无"))
        g = GRADES[spec["grade"]]
        hit = [x for x in same if g in x[2]]
        if hit:
            return hit[0][0], ""
        return same[0][0], "没有 %s 级 Φ%g，用了「%s」" % (g, spec["d"], same[0][2])


def create(doc, host, P, axes, g, types):
    pts = [P(q) for q in g["pts"]]
    if g["closed"]:
        pts.append(pts[0])
    curves = List[DB.Curve]([DB.Line.CreateBound(pts[i], pts[i + 1]) for i in range(len(pts) - 1)])
    S = DB.Structure
    hook = types.hook if g["tie"] else None
    left = S.RebarHookOrientation.Left
    r = S.Rebar.CreateFromCurves(doc, S.RebarStyle.StirrupTie if g["tie"] else S.RebarStyle.Standard, types.find(g["spec"])[0],
                                 hook, hook, host, axes[g["dir"]], curves, left, left, True, True)
    if r is None:
        raise Exception("Revit 没有生成钢筋")
    if g["n"] > 1:
        r.GetShapeDrivenAccessor().SetLayoutAsNumberWithSpacing(g["n"], g["step"] / FT, True, True, True)
    return r


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    sel = [(e, kind_of(e)) for e in (doc.GetElement(i) for i in uidoc.Selection.GetElementIds())]
    sel = [(e, k) for e, k in sel if k]
    if not sel:
        forms.alert("请先选中要配筋的梁、楼板或墙（可以一起多选），再运行。\n柱和基础请用「柱基础快速配筋」。", title=TITLE)
        return
    st = load_state()
    specs = {}
    for k in ("beam", "slab", "wall"):
        if any(x[1] == k for x in sel):
            specs[k] = ask(k, st, [x[0] for x in sel if x[1] == k][0])
            if specs[k] is None:
                return
    save_state(st)
    types = Types(doc)
    jobs, rows, notes = [], [], set()
    for e, k in sel:
        name = "%s %s" % (NAMES[k], thl_eid(e.Id))
        typ = DB.Element.Name.GetValue(doc.GetElement(e.GetTypeId()))
        try:
            hd = DB.Structure.RebarHostData.GetRebarHostData(e)
            if hd is None or not hd.IsValidHost():
                raise ValueError("不能放钢筋（材质不是混凝土，或没勾「结构」）")
            if hd.GetRebarsInHost().Count > 0:
                raise ValueError("里面已经有钢筋，跳过，避免重复")
            p = specs[k]
            if k == "beam":
                P, axes, L, b, h = beam_frame(e)
                gs = beam_layout(L, b, h, p)
                size = "%.0f×%.0f，长 %.0f" % (b, h, L)
            elif k == "slab":
                P, axes, loops, t = slab_frame(e, p["follow"])
                gs = slab_layout(loops, t, p)
                size = "厚 %.0f" % t
            else:
                P, axes, loops, t = wall_frame(e)
                gs = wall_layout(loops, t, p)
                size = "厚 %.0f" % t
            if not gs:
                raise ValueError("按这些参数没有钢筋可布")
            for g in gs:
                w = types.find(g["spec"])[1]
                if w:
                    notes.add(w)
            if types.hook is None and any(g["tie"] for g in gs):
                raise ValueError("项目里没有 135° 弯钩类型，生成不了箍筋和拉筋")
            n, m, kg = totals(gs)
            jobs.append((e, name, P, axes, gs))
            rows.append([name, typ, size, "%d" % n, "%.1f" % kg, "生成 %d 组" % m])
        except ValueError as ex:
            rows.append([name, typ, "", "", "", "跳过：%s" % ex])
        except Exception as ex:
            rows.append([name, typ, "", "", "", "跳过：%s" % ("%s" % ex).split("\n")[0][:120]])
    if not jobs:
        forms.alert("选中的构件都布不了：\n" + "\n".join("%s：%s" % (r[0], r[5]) for r in rows[:15]), title=TITLE)
        return
    n, m, kg = totals([g for j in jobs for g in j[4]])
    intro = "将给 %d 个构件生成 %d 根钢筋（%d 组），约 %.0f kg（不含弯钩）。只按填的参数布置，不做受力计算。" % (len(jobs), n, m, kg)
    if notes:
        intro += "\n" + "；".join(sorted(notes)[:4])
    if m > 1500:
        intro += "\n数量较多，生成会比较慢，建议分批做。"
    if not ui_preview(TITLE, intro, [("构件", 110), ("类型", 180), ("尺寸 mm", 150), ("根数", 60), ("重量 kg", 70), ("说明", 250)], rows, ok_text="生成"):
        return
    ok, bad = 0, []
    t = DB.Transaction(doc, TITLE)
    t.Start()
    try:
        with forms.ProgressBar(title="正在布置 {value}/{max_value}…", cancellable=True) as pb:
            for i, (e, name, P, axes, gs) in enumerate(jobs):
                if pb.cancelled:
                    bad.append("已取消，后面 %d 个没有布置" % (len(jobs) - i))
                    break
                pb.update_progress(i, len(jobs))
                sub = DB.SubTransaction(doc)
                sub.Start()
                try:
                    for g in gs:
                        create(doc, e, P, axes, g, types)
                    sub.Commit()
                    ok += 1
                except Exception as ex:
                    sub.RollBack()
                    bad.append("%s：%s（%s）" % (name, ("%s" % ex).split("\n")[0][:120], g["kind"]))
        if t.Commit() != DB.TransactionStatus.Committed:
            forms.alert("Revit 没有接受这次修改，模型没有变化。", title=TITLE)
            return
    finally:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
    msg = "已给 %d 个构件布好钢筋。" % ok
    if bad:
        msg += "\n\n没布成 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
    forms.alert(msg + "\n\n请对照图纸核对，不对可以 Ctrl+Z 整次撤销。看不到钢筋时用「钢筋实体显示」。", title=TITLE)


if __name__ == "__main__":
    main()
