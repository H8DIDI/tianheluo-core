# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "CAD 图纸\n翻模"
__author__ = "tianheluo"
__doc__ = ("从链接或导入的 DWG 按图层识别轴网、柱、墙、梁、门窗，核对清单后生成 Revit 构件。\n"
           "能认的：直线轴网，矩形柱和圆柱，双线直墙，双线直梁，平开门和平面窗。拿不准的单独标成橙色，默认不勾、不生成。\n"
           "Revit 读不到 CAD 里的文字；另选一份同图另存的 DXF，才能读出轴号、梁截面和门窗编号，不选也能用。\n"
           "生成是一个事务，Ctrl+Z 一次撤销；再次运行会跳过已经生成过的位置。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米；坐标已挪到图纸中心附近
# ============================================================
import math
import re

KINDS = ["轴网", "柱", "墙", "梁", "门窗"]
DEFAULTS = {"墙厚最小": 80.0, "墙厚最大": 420.0, "梁宽最小": 150.0, "梁宽最大": 800.0, "默认梁高": 0.0,
            "默认门高": 2100.0, "默认窗高": 1500.0, "窗台高": 900.0, "最大洞宽": 6000.0, "自动编轴号": True}
# 只看图层名猜用途，猜错了在窗口里改。文字、标注、填充类图层不参与
SKIP_LAYER = ("TEXT", "DIM", "HATCH", "NUM", "PUB_", "文字", "标注", "编号", "填充", "尺寸", "说明", "图框", "详图")
LAYER_WORDS = [("门窗", ("WINDOW", "DOOR", "门", "窗", "A-GLAZ")), ("轴网", ("DOTE", "AXIS", "GRID", "轴")),
               ("柱", ("COLU", "柱", "S-COL")), ("梁", ("BEAM", "梁")), ("墙", ("WALL", "墙"))]


def guess_layer(name):
    n = name.upper()
    if any(k in n for k in SKIP_LAYER):
        return ""
    if n in ("WIN", "A-WIN"):
        return "门窗"
    for kind, words in LAYER_WORDS:
        if any(w in n for w in words):
            return kind
    return ""


def hyp(x, y):
    return math.sqrt(x * x + y * y)


def ang_diff(a, b):
    """两条直线方向的夹角（弧度，0~π/2）。"""
    d = abs(a - b) % math.pi
    return min(d, math.pi - d)


def directions(segs):
    """按方向把线段分组：[(角度, [线段])]。长线定方向，短线按 3 mm 端点误差放宽。"""
    info = []
    for s in segs:
        L = hyp(s[2] - s[0], s[3] - s[1])
        if L >= 1.0:
            info.append((L, math.atan2(s[3] - s[1], s[2] - s[0]) % math.pi, s))
    info.sort(key=lambda t: -t[0])
    groups = []
    for L, a, s in info:
        tol = min(0.05, max(0.0035, 3.0 / L))
        best = None
        for g in groups:
            d = ang_diff(a, g[0])
            if d <= tol and (best is None or d < best[0]):
                best = (d, g)
        if best is None:
            groups.append([a, [s], L, L, 0.0])
        else:
            g = best[1]
            g[1].append(s)
            if L >= g[2] * 0.5:               # 长线一起取平均，方向更准
                d = (a - g[0] + math.pi / 2) % math.pi - math.pi / 2
                g[4] += d * L
                g[3] += L
    return [(g[0] + g[4] / g[3], g[1]) for g in groups]


class Axis(object):
    """一个方向上的局部坐标：s 沿线，o 是垂直偏移。"""
    def __init__(self, a):
        self.a = a
        self.ux, self.uy = math.cos(a), math.sin(a)

    def so(self, x, y):
        return x * self.ux + y * self.uy, y * self.ux - x * self.uy

    def xy(self, s, o):
        return s * self.ux - o * self.uy, s * self.uy + o * self.ux


def merge_lines(ax, segs, off_tol=3.0, gap=2.0):
    """同一方向的线段：共线且重叠、相接（间隔不超过 gap）的并成一条。返回 [(o, s0, s1)]，按 o 排序。"""
    rows = []
    for x0, y0, x1, y1 in segs:
        a, oa = ax.so(x0, y0)
        b, ob = ax.so(x1, y1)
        rows.append(((oa + ob) / 2.0, min(a, b), max(a, b)))
    rows.sort()
    out, i = [], 0
    while i < len(rows):
        j = i + 1
        while j < len(rows) and rows[j][0] - rows[i][0] <= off_tol:
            j += 1
        for r in sorted(rows[i:j], key=lambda t: t[1]):
            if out and out[-1][3] == i and r[1] <= out[-1][2] + gap:
                p = out[-1]
                lp, lr = p[2] - p[1], r[2] - r[1]
                p[0] = (p[0] * lp + r[0] * lr) / max(1e-9, lp + lr)
                p[2] = max(p[2], r[2])
            else:
                out.append([r[0], r[1], r[2], i])
        i = j
    return sorted((p[0], p[1], p[2]) for p in out)


def cut_spans(lo, hi, cuts, least):
    """区间 [lo, hi] 扣掉 cuts 后，长度不小于 least 的部分。"""
    out, x = [], lo
    for a, b in sorted(cuts):
        if b <= x or a >= hi:
            continue
        if a - x >= least:
            out.append((x, a))
        x = max(x, b)
    if hi - x >= least:
        out.append((x, hi))
    return out


# ---------------- 平行线配对（墙、梁共用）----------------
def pair_lines(faces, wmin, wmax):
    """faces 是 merge_lines 的结果。找出间距在 [wmin, wmax] 的平行线对。
    一条边线的同一段只能属于一对；常见的间距优先。返回 (条带 [中心偏移, s0, s1, 间距, 是否可靠, 中间是否还夹着线], 没配上的边线 [(o, s0, s1)])。"""
    n = len(faces)
    cand, hist = [], {}
    for i in range(n):
        oi, a0, a1 = faces[i]
        for j in range(i + 1, n):
            oj, b0, b1 = faces[j]
            d = oj - oi
            if d > wmax + 1.0:
                break
            if d < wmin - 1.0:
                continue
            lo, hi = max(a0, b0), min(a1, b1)
            if hi - lo < 80.0:
                continue
            mids, inner = [], []
            for k in range(i + 1, j):              # 中间还夹着线（两道墙隔得近）时，夹着的那段不算一对
                ok, k0, k1 = faces[k]
                if min(ok - oi, oj - ok) > 6.0:
                    inner.append((k0, k1))
                if ok - oi >= wmin * 0.5 and oj - ok >= wmin * 0.5 or min(ok - oi, oj - ok) >= wmin - 1.0:
                    mids.append((k0, k1))
            for p, q in cut_spans(lo, hi, mids, 80.0):
                key = int(round(d / 10.0))
                hist[key] = hist.get(key, 0.0) + (q - p)
                inn = (q - p) - sum(v - u for u, v in cut_spans(p, q, inner, 1.0))
                cand.append((key, p, q, i, j, d, inn > (q - p) * 0.5))
    cand.sort(key=lambda c: (-hist[c[0]], c[1] - c[2]))
    used = dict((i, []) for i in range(n))
    strips = []
    for key, p, q, i, j, d, inn in cand:
        for a, b in cut_spans(p, q, used[i] + used[j], 80.0):
            used[i].append((a, b))
            used[j].append((a, b))
            strips.append([(faces[i][0] + faces[j][0]) / 2.0, a, b, d, b - a >= 1.5 * d, inn])
    left = []
    for i in range(n):
        o, a, b = faces[i]
        for p, q in cut_spans(a, b, used[i], 500.0):
            left.append((o, p, q))
    return strips, left


def snap_mm(d):
    """量出来的尺寸取整：离 50 的倍数 4 mm 以内、离 10 的倍数 2 mm 以内就靠过去，否则取整数。"""
    r = round(d / 50.0) * 50.0
    if abs(d - r) <= 4.0 and r > 0:
        return float(r)
    r = round(d / 10.0) * 10.0
    return float(r if abs(d - r) <= 2.0 else round(d))


def group_strips(strips):
    """把中心线对得上、厚度一样的条带排成一串：[[条带…]]，串内按 s 排序。"""
    out = []
    for st in sorted(strips, key=lambda t: (t[0], t[1])):
        home = None
        for g in reversed(out):
            if st[0] - g[0][0] > 5.0:
                break
            if abs(st[3] - g[0][3]) <= 5.0:
                home = g
                break
        if home is None:
            out.append([st])
        else:
            home.append(st)
    for g in out:
        g.sort(key=lambda t: t[1])
    return out


def covered(faces, o, a, b, tol=5.0):
    """偏移 o 处有没有一条边线盖住 [a, b]。"""
    return any(abs(f[0] - o) <= tol and f[1] <= a + 2.0 and f[2] >= b - 2.0 for f in faces)


def snap_ends(bars):
    """墙端、梁端接到相交构件的中心线。bars：{p, q, t}，就地改 p、q；用改之前的位置算。"""
    old = [(b["p"], b["q"], b["t"]) for b in bars]
    for i, b in enumerate(bars):
        p, q, t = old[i]
        L = hyp(q[0] - p[0], q[1] - p[1])
        if L < 1.0:
            continue
        ux, uy = (q[0] - p[0]) / L, (q[1] - p[1]) / L
        best = [None, None]
        for j, (r, s, w) in enumerate(old):
            if j == i:
                continue
            M = hyp(s[0] - r[0], s[1] - r[1])
            if M < 1.0:
                continue
            vx, vy = (s[0] - r[0]) / M, (s[1] - r[1]) / M
            k = ux * vy - uy * vx
            if abs(k) < 0.17:                    # 夹角小于 10° 不接
                continue
            dx, dy = r[0] - p[0], r[1] - p[1]
            along = (dx * vy - dy * vx) / k      # 交点沿本构件的位置
            other = (dx * uy - dy * ux) / k      # 交点沿对方的位置
            reach = (w / 2.0) / abs(k) + 30.0
            if other < -(t / 2.0 / abs(k) + 30.0) or other > M + t / 2.0 / abs(k) + 30.0:
                continue
            for e, at in ((0, 0.0), (1, L)):
                d = along - at
                if abs(d) <= reach and (best[e] is None or abs(d) < abs(best[e] - at)):
                    best[e] = along
        a = best[0] if best[0] is not None else 0.0
        c = best[1] if best[1] is not None else L
        if c - a > 50.0:
            b["p"] = (p[0] + ux * a, p[1] + uy * a)
            b["q"] = (p[0] + ux * c, p[1] + uy * c)


# ---------------- 柱 ----------------
def find_columns(segs, circles):
    """返回 [{x, y, b, h, a, round, ok, can, note}]。b 沿 a 方向。"""
    lines = []
    for a, g in directions(segs):
        ax = Axis(a)
        for o, s0, s1 in merge_lines(ax, g):
            if s1 - s0 >= 30.0:
                lines.append(ax.xy(s0, o) + ax.xy(s1, o) + (a,))
    cell, tol = {}, 10.0                          # 端点相距 10 mm 以内算接上
    parent = list(range(len(lines)))

    def root(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for i, l in enumerate(lines):
        for x, y in ((l[0], l[1]), (l[2], l[3])):
            cx, cy = int(math.floor(x / tol)), int(math.floor(y / tol))
            for gx in (cx - 1, cx, cx + 1):
                for gy in (cy - 1, cy, cy + 1):
                    for j, u, v in cell.get((gx, gy), ()):
                        if j != i and hyp(u - x, v - y) <= tol:
                            parent[root(i)] = root(j)
            cell.setdefault((cx, cy), []).append((i, x, y))
    comps = {}
    for i in range(len(lines)):
        comps.setdefault(root(i), []).append(lines[i])
    out = []
    for c in comps.values():
        long_ = max(c, key=lambda l: hyp(l[2] - l[0], l[3] - l[1]))
        # 有对角线（柱内画叉）时最长的是对角线：用出现次数最多的方向
        cnt = {}
        for l in c:
            k = round((l[4] % (math.pi / 2)) / 0.02) % 79
            cnt.setdefault(k, []).append(l)
        base = max(cnt.values(), key=lambda v: (len(v), long_ in v))[0][4]
        a = (base + math.pi / 4) % (math.pi / 2) - math.pi / 4
        ax = Axis(a)
        pts = [ax.so(l[0], l[1]) + ax.so(l[2], l[3]) for l in c]
        x0 = min(min(p[0], p[2]) for p in pts)
        x1 = max(max(p[0], p[2]) for p in pts)
        y0 = min(min(p[1], p[3]) for p in pts)
        y1 = max(max(p[1], p[3]) for p in pts)
        w, h = x1 - x0, y1 - y0
        if max(w, h) < 100.0:
            continue

        def side(k, v, lo, hi):
            return any(abs(p[k] - v) <= 6 and abs(p[k + 2] - v) <= 6 and
                       min(p[1 - k], p[3 - k]) <= lo + 10 and max(p[1 - k], p[3 - k]) >= hi - 10 for p in pts)
        sides = [side(1, y0, x0, x1), side(1, y1, x0, x1), side(0, x0, y0, y1), side(0, x1, y0, y1)]
        inner = 0
        for p in pts:
            flat = abs(p[1] - p[3]) <= 6 or abs(p[0] - p[2]) <= 6
            edge = (abs(p[1] - p[3]) <= 6 and min(abs(p[1] - y0), abs(p[1] - y1)) <= 6) or \
                   (abs(p[0] - p[2]) <= 6 and min(abs(p[0] - x0), abs(p[0] - x1)) <= 6)
            if flat and not edge:
                inner += 1
        x, y = ax.xy((x0 + x1) / 2.0, (y0 + y1) / 2.0)
        r = {"kind": "柱", "x": x, "y": y, "b": snap_mm(w), "h": snap_mm(h), "a": a, "round": False, "ok": True, "can": True, "note": ""}
        if sum(sides) == 4 and not inner:
            if min(w, h) < 150 or max(w, h) > 2500:
                r["ok"], r["note"] = False, "尺寸不像柱"
            elif max(w, h) / min(w, h) > 4.0:
                r["ok"], r["note"] = False, "很扁，可能是墙"
        elif sum(sides) >= 3 and not inner and min(w, h) >= 150:
            r["ok"], r["note"] = False, "轮廓缺一边，按外包矩形估的"
        elif sum(sides) == 4:
            r["ok"], r["can"], r["note"] = False, False, "几个轮廓搭在一起，请手动处理"
        else:
            r["ok"], r["can"], r["note"] = False, False, "异形柱或轮廓不闭合，请手动处理"
        out.append(r)
    for x, y, rad in circles:
        d = snap_mm(rad * 2)
        ok = 150 <= d <= 2500
        out.append({"kind": "柱", "x": x, "y": y, "b": d, "h": d, "a": 0.0, "round": True, "ok": ok, "can": True,
                    "note": "" if ok else "尺寸不像柱"})
    keep = []
    for r in sorted(out, key=lambda r: (not r["can"], -r["b"] * r["h"])):      # 同心的几圈轮廓留最外圈
        if not any(hyp(r["x"] - k["x"], r["y"] - k["y"]) <= 20 and k["b"] >= r["b"] and k["h"] >= r["h"] for k in keep):
            keep.append(r)
    return keep


def in_column(cols, x, y, grow=0.0):
    for c in cols:
        if not c["can"]:
            continue
        dx, dy = x - c["x"], y - c["y"]
        ca, sa = math.cos(c["a"]), math.sin(c["a"])
        if abs(dx * ca + dy * sa) <= c["b"] / 2.0 + grow and abs(dy * ca - dx * sa) <= c["h"] / 2.0 + grow:
            return c
    return None


# ---------------- 门窗 ----------------
def read_opening(ax, o, t, a, b, lines, arcs):
    """看墙洞 [a, b] 里画的是什么。返回 None 或 {type 门/窗, leaf 1/2, hinge s, side ±1, ok, note}。"""
    w = b - a
    lim = t / 2.0 + 80.0
    tol = max(60.0, w * 0.08)
    hit = []
    for cx, cy, r, mx, my in arcs:
        s, v = ax.so(cx, cy)
        if abs(v - o) > lim:
            continue
        e = 0 if abs(s - a) <= tol else (1 if abs(s - b) <= tol else None)
        if e is None or r > w * 1.12 or r < 250:
            continue
        ms, mv = ax.so(mx, my)
        if not a - tol <= ms <= b + tol:
            continue
        hit.append((e, r, 1 if mv > o else -1))
    hit = sorted(set((e, round(r), sd) for e, r, sd in hit))
    if len(hit) == 1 and abs(hit[0][1] - w) <= max(60.0, w * 0.12):
        return {"type": "门", "leaf": 1, "hinge": hit[0][0], "side": hit[0][2], "ok": True, "note": ""}
    if len(hit) == 2 and hit[0][0] != hit[1][0] and hit[0][2] == hit[1][2] and abs(hit[0][1] + hit[1][1] - w) <= max(80.0, w * 0.12):
        return {"type": "门", "leaf": 2, "hinge": 0, "side": hit[0][2], "ok": True, "note": ""}
    if hit:
        return {"type": "门", "leaf": 2 if len(hit) > 1 else 1, "hinge": hit[0][0], "side": hit[0][2], "ok": False, "note": "门扇和洞宽对不上"}
    offs, touch = set(), False
    for x0, y0, x1, y1 in lines:
        s0, v0 = ax.so(x0, y0)
        s1, v1 = ax.so(x1, y1)
        lo, hi = min(s0, s1), max(s0, s1)
        if max(abs(v0 - o), abs(v1 - o)) > t / 2.0 + 15 or hi < a + 20 or lo > b - 20:
            continue
        touch = True
        if abs(v0 - v1) <= 5 and lo <= a + tol and hi >= b - tol and lo >= a - 200 and hi <= b + 200:
            offs.add(int(round((v0 + v1) / 2.0 / 8.0)))
    if len(offs) >= 2:
        return {"type": "窗", "leaf": 1, "hinge": 0, "side": 1, "ok": True, "note": ""}
    if touch:
        return {"type": "窗" if offs else "门", "leaf": 1, "hinge": 0, "side": 1, "ok": False, "note": "图形认不准是门还是窗"}
    return None


def loose_openings(walls, lines, arcs, taken):
    """墙线没断开、直接把门窗画在墙上的情况：按图形在墙上的范围估宽度，一律标成拿不准。"""
    out = []
    for w in walls:
        ax, o, t = w["ax"], w["o"], w["t"]
        spans = []
        for cx, cy, r, mx, my in arcs:
            s, v = ax.so(cx, cy)
            ms, mv = ax.so(mx, my)
            if abs(v - o) <= t / 2.0 + 60 and w["s0"] < s < w["s1"] and 500 <= r <= 1500:
                e = s + r if ms > s else s - r
                spans.append((min(s, e), max(s, e), "门", 0 if ms > s else 1, 1 if mv > o else -1))
        by = {}
        for x0, y0, x1, y1 in lines:
            s0, v0 = ax.so(x0, y0)
            s1, v1 = ax.so(x1, y1)
            if max(abs(v0 - o), abs(v1 - o)) <= t / 2.0 + 10 and abs(v0 - v1) <= 5 and 400 <= abs(s1 - s0) <= 6000:
                k = (int(round(min(s0, s1) / 50.0)), int(round(max(s0, s1) / 50.0)))
                by.setdefault(k, []).append((min(s0, s1), max(s0, s1)))
        for v in by.values():
            if len(v) >= 2:
                spans.append((v[0][0], v[0][1], "窗", 0, 1))
        for a, b, tp, hinge, side in sorted(spans):
            if a < w["s0"] - 5 or b > w["s1"] + 5:
                continue
            m = ax.xy((a + b) / 2.0, o)
            if any(hyp(m[0] - q[0], m[1] - q[1]) < (b - a) / 2.0 + q[2] / 2.0 - 20 for q in taken):
                continue
            taken.append((m[0], m[1], b - a))
            out.append(opening_item(w, a, b, {"type": tp, "leaf": 1, "hinge": hinge, "side": side, "ok": False, "note": "墙线没断开，洞宽按图形估的"}))
    return out


def opening_item(w, a, b, r):
    ax = w["ax"]
    x, y = ax.xy((a + b) / 2.0, w["o"])
    hx, hy = ax.xy(a if r["hinge"] == 0 else b, w["o"])
    return {"kind": "门窗", "x": x, "y": y, "w": snap_mm(b - a), "type": r["type"], "leaf": r["leaf"], "a": ax.a, "t": w["t"],
            "hinge": (hx, hy), "dir": (-ax.uy * r["side"], ax.ux * r["side"]), "ok": r["ok"], "can": True, "note": r["note"],
            "code": "", "height": None, "p": ax.xy(a, w["o"]), "q": ax.xy(b, w["o"])}


# ---------------- 墙 ----------------
def find_walls(segs, cols, op_lines, op_arcs, cfg):
    """返回 (墙, 门窗, 提示 [文字, x, y])。"""
    walls, ops, tips = [], [], []
    taken, stubs = [], 0
    for a, g in directions(segs):
        ax = Axis(a)
        faces = merge_lines(ax, g)
        strips, left = pair_lines(faces, cfg["墙厚最小"], cfg["墙厚最大"])
        for o, p, q in left:
            tips.append(("墙线没配上对，长 %.0f" % (q - p),) + ax.xy((p + q) / 2.0, o))
        for grp in group_strips(strips):
            t = snap_mm(sum(s[3] * (s[2] - s[1]) for s in grp) / sum(s[2] - s[1] for s in grp))
            o = sum(s[0] * (s[2] - s[1]) for s in grp) / sum(s[2] - s[1] for s in grp)
            strong = [s for s in grp if s[4]]
            mixed = sum(s[2] - s[1] for s in grp if s[5]) > 0.5 * sum(s[2] - s[1] for s in grp)
            cur = None
            run = []
            for s in grp:
                if cur is not None:
                    lo, hi = cur["s1"], s[1]
                    mid = ax.xy((lo + hi) / 2.0, o)
                    r = None
                    if hi - lo <= cfg["最大洞宽"]:
                        col = in_column(cols, mid[0], mid[1])
                        if col is None:
                            r = read_opening(ax, o, t, lo, hi, op_lines, op_arcs) if hi - lo >= 350 else None
                            if r is None and hi - lo <= cfg["墙厚最大"] + 20:
                                cur["s1"] = s[2]
                                cur["strong"] = cur["strong"] or s[4]
                                continue
                    if r is not None:
                        cur["ops"].append((lo, hi, r))
                        cur["s1"] = s[2]
                        cur["strong"] = cur["strong"] or s[4]
                        continue
                    if hi - lo <= 3000 and in_column(cols, mid[0], mid[1]) is None:
                        tips.append(("墙在这里断开 %.0f，没有门窗图形；是洞口的话请手动开" % (hi - lo),) + mid)
                cur = {"kind": "墙", "ax": ax, "o": o, "t": t, "s0": s[1], "s1": s[2], "strong": s[4], "ops": [], "can": True}
                run.append(cur)
            for w in run:
                if not strong and w["s1"] - w["s0"] < t:      # 比厚度还短、又没有同一直线上的墙：多半是墙垛端头
                    stubs += 1
                    continue
                w["p"], w["q"] = ax.xy(w["s0"], o), ax.xy(w["s1"], o)
                w["ok"], w["note"] = not mixed, "两条线中间还夹着线，墙厚可能算进了面层" if mixed else ""
                if not w["strong"]:
                    if not strong:
                        w["ok"], w["note"] = False, "很短，可能不是墙"
                    elif w["s1"] - w["s0"] < 200:
                        w["ok"], w["note"] = False, "短墙垛"
                walls.append(w)
    for w in walls:
        for lo, hi, r in w["ops"]:
            it = opening_item(w, lo, hi, r)
            it["wall"] = w
            if not w["ok"]:
                it["ok"], it["note"] = False, "所在的墙拿不准"
            ops.append(it)
            taken.append((it["x"], it["y"], it["w"]))
    for w in walls:
        for it in loose_openings([w], op_lines, op_arcs, taken):
            it["wall"] = w
            ops.append(it)
    snap_ends(walls)
    if stubs:
        tips.append(("%d 处比墙厚还短的平行线没当成墙" % stubs, None, None))
    return walls, ops, tips


# ---------------- 梁 ----------------
SIZE_RE = re.compile("(\\d{3,4})\\s*[xX×*]\\s*(\\d{3,4})")
BEAM_RE = re.compile("^\\s*([A-Z]{0,4}L[A-Z]{0,3}\\d+[a-zA-Z]?)")


def find_beams(segs, cols, cfg, texts=()):
    beams, tips = [], []
    for a, g in directions(segs):
        ax = Axis(a)
        faces = merge_lines(ax, g)
        strips, left = pair_lines(faces, cfg["梁宽最小"], cfg["梁宽最大"])
        for o, p, q in left:
            tips.append(("梁线没配上对，长 %.0f" % (q - p),) + ax.xy((p + q) / 2.0, o))
        for grp in group_strips(strips):
            if not any(s[4] for s in grp):
                for s in grp:
                    beams.append(beam_item(ax, s[0], s[1], s[2], s[3], False, "很短，可能不是梁"))
                continue
            tot = sum(s[2] - s[1] for s in grp)
            t = snap_mm(sum(s[3] * (s[2] - s[1]) for s in grp) / tot)
            o = sum(s[0] * (s[2] - s[1]) for s in grp) / tot
            mixed = sum(s[2] - s[1] for s in grp if s[5]) > 0.5 * tot
            runs = []
            for s in grp:
                if runs:
                    lo, hi = runs[-1][1], s[1]
                    mid = ax.xy((lo + hi) / 2.0, o)
                    one = covered(faces, o - t / 2.0, lo, hi) or covered(faces, o + t / 2.0, lo, hi)
                    # 只有一侧边线断开，是别的梁搭过来；两侧都断，是被柱或主梁截断，分成两跨
                    if in_column(cols, mid[0], mid[1]) is None and hi - lo <= cfg["梁宽最大"] + 20 and one:
                        runs[-1][1] = s[2]
                        continue
                runs.append([s[1], s[2]])
            for lo, hi in runs:
                cuts = []
                for c in cols:                    # 梁线从柱上穿过去的，在柱中心断开
                    if c["can"]:
                        cs, co = ax.so(c["x"], c["y"])
                        if abs(co - o) <= max(c["b"], c["h"]) / 2.0 and lo + 300 < cs < hi - 300:
                            cuts.append(cs)
                xs = [lo] + sorted(cuts) + [hi]
                for u, v in zip(xs, xs[1:]):
                    beams.append(beam_item(ax, o, u, v, t, not mixed, "两条线中间还夹着线" if mixed else ""))
    snap_ends(beams)
    for b in beams:
        ax, o = b["ax"], b["o"]
        for k in ("p", "q"):                      # 梁端到柱中心
            c = in_column(cols, b[k][0], b[k][1], 60.0)
            if c is not None:
                s, _ = ax.so(c["x"], c["y"])
                b[k] = ax.xy(s, o)
        if hyp(b["q"][0] - b["p"][0], b["q"][1] - b["p"][1]) < 300:
            b["ok"], b["note"] = False, "很短，可能不是梁"
    beam_sizes(beams, texts, cfg, cols)
    return beams, tips


def beam_item(ax, o, lo, hi, t, ok, note):
    return {"kind": "梁", "ax": ax, "o": o, "t": snap_mm(t), "p": ax.xy(lo, o), "q": ax.xy(hi, o), "ok": ok, "can": True,
            "note": note, "code": "", "height": None}


def beam_sizes(beams, texts, cfg, cols=()):
    """用 DXF 里的文字给梁配高度：文字与梁平行、离得近、截面宽和量出来的一致；只写了编号的，沿用同编号梁的截面。"""
    found, names = {}, {}
    for tx, ty, tr, s in texts:
        m = SIZE_RE.search(s)
        n = BEAM_RE.search(s.upper())
        if not m and not n:
            continue
        best = None
        for i, b in enumerate(beams):
            if ang_diff(math.radians(tr) % math.pi, b["ax"].a % math.pi) > 0.09:
                continue
            u, v = b["ax"].so(tx, ty)
            s0, s1 = sorted((b["ax"].so(*b["p"])[0], b["ax"].so(*b["q"])[0]))
            d = max(0.0, abs(v - b["o"]) - b["t"] / 2.0)
            if u < s0 - 300 or u > s1 + 300 or d > 1200:
                continue
            if m and abs(float(m.group(1)) - b["t"]) > 10:
                continue
            if best is None or d < best[0]:
                best = (d, i)
        if best is None:
            continue
        if m:
            found.setdefault(best[1], []).append((best[0], float(m.group(2))))
        if n:
            names.setdefault(best[1], []).append((best[0], n.group(1)))
    by_name = {}
    for i, b in enumerate(beams):
        if i in names:
            b["code"] = min(names[i])[1]
        if i in found:
            b["height"] = min(found[i])[1]
            if len(set(h for d, h in found[i])) > 1:
                b["ok"], b["note"] = False, "附近有几个不同的截面标注"
            elif b["code"]:
                by_name.setdefault((b["code"], b["t"]), set()).add(b["height"])
    for b in beams:
        if b["height"] is None and len(by_name.get((b["code"], b["t"]), ())) == 1:
            b["height"] = list(by_name[(b["code"], b["t"])])[0]
    more = True
    while more:                                   # 被交叉梁截断的一段（接头处没有柱）：沿用同一直线上相接那段的截面
        more = False
        for b in beams:
            if b["height"] is not None:
                continue
            for c in beams:
                if c is b or c["height"] is None or c["ax"] is not b["ax"] or abs(c["o"] - b["o"]) > 5 or abs(c["t"] - b["t"]) > 5:
                    continue
                for u, v in ((b["p"], c["q"]), (b["q"], c["p"])):
                    if hyp(u[0] - v[0], u[1] - v[1]) <= 50 and in_column(cols, u[0], u[1]) is None:
                        b["height"], b["code"], more = c["height"], b["code"] or c["code"], True
                        b["note"] = b["note"] or "截面沿用同一根梁相接的一段"
                if b["height"] is not None:
                    break
    for b in beams:
        if b["height"] is None:
            if cfg["默认梁高"] > 0:
                b["height"] = cfg["默认梁高"]
                b["note"] = b["note"] or "没读到截面，用默认梁高"
            else:
                b["ok"], b["can"], b["note"] = False, False, b["note"] or "没有梁高：选 DXF 读标注，或在上一步填默认梁高"


# ---------------- 轴网 ----------------
LABEL_RE = re.compile("^(\\d{1,3}|[A-Z]{1,2}\\d?|\\d{1,2}[-/][0-9A-Z]{1,3}|[A-Z]{1,2}[-/][0-9A-Z]{1,3})$")


def letters():
    base = "ABCDEFGHJKLMNPQRSTUVWXY"              # 按制图标准不用 I、O、Z
    for c in base:
        yield c
    for c in base:
        for d in base:
            yield c + d


def find_grids(segs, texts, cfg, arcs=0):
    """返回 (轴线, 提示)。"""
    out, tips = [], []
    for a, g in directions(segs):
        ax = Axis(a)
        rows = [r for r in merge_lines(ax, g, 5.0, 3000.0) if r[2] - r[1] >= 2500.0]
        last = None
        for o, s0, s1 in rows:
            it = {"kind": "轴网", "ax": ax, "o": o, "p": ax.xy(s0, o), "q": ax.xy(s1, o), "name": "", "ok": True, "can": True, "note": ""}
            if last is not None and o - last["o"] < 100 and min(s1, last["s"][1]) - max(s0, last["s"][0]) > 0:
                it["ok"], it["note"] = False, "离旁边的轴线不到 100，可能是重线"
            it["s"] = (s0, s1)
            out.append(it)
            last = it
    if arcs:
        tips.append(("轴网图层里有 %d 段弧线，弧形轴线不生成" % arcs, None, None))
    labels = []
    for tx, ty, tr, s in texts:
        s = s.strip().upper()
        if LABEL_RE.match(s):
            labels.append((tx, ty, s))
    got = {}
    for k, (tx, ty, s) in enumerate(labels):       # 每个轴号归给它正对着的那一根
        best = None
        for i, it in enumerate(out):
            u, v = it["ax"].so(tx, ty)
            d = abs(v - it["o"])
            gap = max(it["s"][0] - u, u - it["s"][1])
            if d <= 300 and -900 <= gap <= 3000 and (best is None or d < best[0]):
                best = (d, i)
        if best is not None:
            got.setdefault(best[1], set()).add(s)
    used = {}
    for i, it in enumerate(out):
        if i in got:
            if len(got[i]) == 1:
                it["name"] = list(got[i])[0]
                used.setdefault(it["name"], []).append(it)
            else:
                it["ok"], it["note"] = False, "两头的轴号不一样：" + "、".join(sorted(got[i]))
    for n, v in used.items():
        if len(v) > 1:
            for it in v:
                it["ok"], it["note"] = False, "轴号 %s 出现了 %d 次" % (n, len(v))
    if cfg["自动编轴号"]:
        def steep(it):
            return abs(it["ax"].uy) > abs(it["ax"].ux) + 1e-9
        num = iter(range(1, 100000))
        let = letters()
        ups = sorted([i for i in out if steep(i)], key=lambda i: (i["p"][0] + i["q"][0]))
        flats = sorted([i for i in out if not steep(i)], key=lambda i: (i["p"][1] + i["q"][1]))
        for it in ups + flats:
            if it["name"] or not it["ok"]:
                continue
            src = num if steep(it) else let
            n = "%s" % next(src)
            while n in used:
                n = "%s" % next(src)
            used[n] = [it]
            it["name"] = n
            it["note"] = "轴号是按顺序编的"
            if labels:                             # 有文字却没对上，说明这根不寻常
                it["ok"], it["note"] = False, "没找到轴号，先按顺序编了 %s" % n
    return out, tips


# ---------------- 门窗编号 ----------------
CODE_RE = re.compile("([A-Z]*[MC][A-Z]*)[-_]?(\\d{2})(\\d{2})(?!\\d)")


def opening_sizes(ops, texts, cfg):
    """编号如 M0921、C1515、FM甲1021：后四位是宽、高（分米）。宽和量出来的对不上就标成拿不准。"""
    codes = []
    for tx, ty, tr, s in texts:
        m = CODE_RE.search(re.sub("[甲乙丙]", "", s.upper()))
        if m:
            codes.append((tx, ty, s.strip(), int(m.group(2)) * 100.0, int(m.group(3)) * 100.0, "C" in m.group(1) and "M" not in m.group(1)))
    pairs = []
    for i, it in enumerate(ops):
        for k, c in enumerate(codes):
            d = hyp(c[0] - it["x"], c[1] - it["y"])
            if d <= max(1200.0, it["w"] * 0.8):
                pairs.append((abs(c[3] - it["w"]) > 60, d, i, k))
    seen_i, seen_k = set(), set()
    for bad, d, i, k in sorted(pairs):
        if i in seen_i or k in seen_k:
            continue
        seen_i.add(i)
        seen_k.add(k)
        it, c = ops[i], codes[k]
        it["code"], it["height"] = c[2], c[4]
        if bad:
            it["ok"], it["height"], it["note"] = False, None, "编号 %s 的宽和图上 %.0f 对不上" % (c[2], it["w"])
        elif c[5] != (it["type"] == "窗"):
            it["ok"], it["note"] = False, "编号 %s 和图形不一致" % c[2]
    for it in ops:
        if it["height"] is None or it["height"] < 300:
            it["height"] = cfg["默认门高"] if it["type"] == "门" else cfg["默认窗高"]
            it["note"] = it["note"] or "高度用默认值"


def recognize(data, cfg, texts=()):
    """data：{用途: {lines, arcs [(cx,cy,r,弧中点x,y)], circles [(x,y,r)]}}。返回 (识别项, 提示)。"""
    def part(k):
        d = data.get(k) or {}
        return d.get("lines", []), d.get("arcs", []), d.get("circles", [])
    items, tips = [], []
    gl, ga, _ = part("轴网")
    g, t = find_grids(gl, texts, cfg, len([1 for x in ga if x[2] > 1500]))
    items += g
    tips += t
    cl, ca, cc = part("柱")
    cols = find_columns(cl, cc)
    items += cols
    wl, wa, _ = part("墙")
    ol, oa, _ = part("门窗")
    walls, ops, t = find_walls(wl, cols, ol, oa, cfg)
    items += walls
    tips += t
    if wa:
        tips.append(("墙图层里有 %d 段弧线，弧形墙不生成" % len(wa), None, None))
    bl, ba, _ = part("梁")
    beams, t = find_beams(bl, cols, cfg, texts)
    items += beams
    tips += t
    if ba:
        tips.append(("梁图层里有 %d 段弧线，弧形梁不生成" % len(ba), None, None))
    opening_sizes(ops, texts, cfg)
    items += ops
    for x in items:
        x["on"] = x["ok"]
    return items, tips


def describe(it):
    k = it["kind"]
    if k == "柱":
        return ("圆柱 直径 %g" % it["b"]) if it["round"] else "%g×%g" % (it["b"], it["h"])
    if k == "门窗":
        return "%s 宽 %g 高 %g%s" % ({"门1": "单扇门", "门2": "双扇门"}.get("%s%d" % (it["type"], it["leaf"]), "窗"), it["w"], it["height"],
                                    ("（%s）" % it["code"]) if it["code"] else "")
    L = hyp(it["q"][0] - it["p"][0], it["q"][1] - it["p"][1])
    if k == "轴网":
        return "轴 %s，长 %.0f" % (it["name"] or "（无轴号）", L)
    if k == "墙":
        return "厚 %g，长 %.0f" % (it["t"], L)
    return "%s%g×%s，长 %.0f" % ((it["code"] + " ") if it["code"] else "", it["t"], ("%g" % it["height"]) if it["height"] else "?", L)


# ---------------- DXF 文字 ----------------
def dxf_pairs(text):
    ls = text.replace("\r\n", "\n").replace("\r", "\n").split("\n")
    out = []
    for i in range(0, len(ls) - 1, 2):
        try:
            out.append((int(ls[i]), ls[i + 1].strip("\r")))
        except ValueError:
            raise ValueError("不是文本格式的 DXF（第 %d 行）" % (i + 1))
    return out


def clean_text(s):
    """去掉 MTEXT 的格式代码，只留文字。"""
    s = re.sub("\\\\U\\+([0-9A-Fa-f]{4})", lambda m: chr(int(m.group(1), 16)), s)
    s = s.replace("\\P", " ").replace("\\~", " ").replace("¡Á", "×")
    s = re.sub("\\\\[ACcFfHQTWp][^;\\\\{}]*;", "", s)
    s = re.sub("\\\\[LlOoKk]", "", s)
    return s.replace("{", "").replace("}", "").replace("%%c", "").replace("%%C", "").strip()


def read_dxf(text):
    """返回 (文字 [(x, y, 角度, 内容)], 直线 [(x0,y0,x1,y1)])，都是 DXF 里的模型空间坐标；图块里的文字已展开。"""
    ents, blocks = [], {}
    sec, block, cur = None, None, None
    pairs = dxf_pairs(text)
    i = 0
    while i < len(pairs):
        c, v = pairs[i]
        if c == 0:
            v = v.strip()
            cur = None
            if v == "SECTION":
                sec = pairs[i + 1][1].strip() if i + 1 < len(pairs) else None
            elif v == "ENDSEC":
                sec = None
            elif sec == "BLOCKS" and v == "BLOCK":
                block = {"ents": [], "10": 0.0, "20": 0.0}
                cur = ("BLOCK", [])
                head = {}
                j = i + 1
                while j < len(pairs) and pairs[j][0] != 0:
                    head.setdefault(pairs[j][0], pairs[j][1])
                    j += 1
                block["10"], block["20"] = float(head.get(10, 0)), float(head.get(20, 0))
                blocks[head.get(2, "").strip()] = block
            elif sec == "BLOCKS" and v == "ENDBLK":
                block = None
            elif sec in ("ENTITIES", "BLOCKS"):
                cur = (v, [])
                if sec == "ENTITIES":
                    ents.append(cur)
                elif block is not None:
                    block["ents"].append(cur)
        elif cur is not None:
            cur[1].append((c, v))
        i += 1
    texts, lines = [], []

    def walk(es, f, rot, depth, top):
        for tp, ps in es:
            if tp not in ("TEXT", "MTEXT", "ATTRIB", "LINE", "LWPOLYLINE", "INSERT"):
                continue
            d = {}
            for c, v in ps:
                d.setdefault(c, v)
            if d.get(67, "0").strip() == "1":       # 布局里的东西
                continue

            def num(c, z=0.0):
                return float(d[c]) if c in d else z
            if tp in ("TEXT", "ATTRIB", "MTEXT"):
                if tp == "MTEXT":
                    s = "".join(v for c, v in ps if c in (3, 1))
                    if 11 in d:
                        r = math.degrees(math.atan2(num(21), num(11)))
                    else:
                        r = num(50)
                    p = f(num(10), num(20))
                else:
                    s, r = d.get(1, ""), num(50)
                    al = 11 in d and (int(num(72)) or int(num(74 if tp == "ATTRIB" else 73)))
                    p = f(num(11), num(21)) if al else f(num(10), num(20))
                s = clean_text(s)
                if s:
                    texts.append((p[0], p[1], (r + rot) % 360.0, s))
            elif tp == "LINE" and top:
                lines.append((num(10), num(20), num(11), num(21)))
            elif tp == "LWPOLYLINE" and top:
                xs = [float(v) for c, v in ps if c == 10]
                ys = [float(v) for c, v in ps if c == 20]
                pts = list(zip(xs, ys))
                if int(num(70)) & 1 and len(pts) > 2:
                    pts.append(pts[0])
                lines.extend(a + b for a, b in zip(pts, pts[1:]))
            elif tp == "INSERT" and depth < 6:
                b = blocks.get(d.get(2, "").strip())
                if b is None:
                    continue
                an, sx, sy = math.radians(num(50)), num(41, 1.0), num(42, 1.0)
                ca, sa, ix, iy, bx, by = math.cos(an), math.sin(an), num(10), num(20), b["10"], b["20"]

                def g(x, y, f=f, ca=ca, sa=sa, ix=ix, iy=iy, bx=bx, by=by, sx=sx, sy=sy):
                    u, v = (x - bx) * sx, (y - by) * sy
                    return f(ix + u * ca - v * sa, iy + u * sa + v * ca)
                walk(b["ents"], g, rot + num(50), depth + 1, False)
    walk(ents, lambda x, y: (x, y), 0.0, 0, True)
    return texts, lines


def align_dxf(dxf, rvt):
    """求 DXF 坐标 → 图纸坐标（毫米）的变换：拿长度一样的长线试配，再看其它线端点能不能落上。
    返回 (比例, cos, sin, dx, dy, 吻合率)；吻合不到一半返回 None，宁可不用文字也不张冠李戴。"""
    def ln(s):
        return hyp(s[2] - s[0], s[3] - s[1])
    if len(dxf) < 4 or len(rvt) < 4:
        return None
    D = sorted(dxf, key=ln, reverse=True)
    R = sorted(rvt, key=ln, reverse=True)[:60]
    cell = 25.0
    ends = set()
    for s in rvt:
        for x, y in ((s[0], s[1]), (s[2], s[3])):
            cx, cy = int(math.floor(x / cell)), int(math.floor(y / cell))
            ends.add((cx, cy))

    def near_end(x, y):
        cx, cy = int(math.floor(x / cell)), int(math.floor(y / cell))
        return any((cx + gx, cy + gy) in ends for gx in (0, -1, 1) for gy in (0, -1, 1))
    step = max(1, len(D) // 120)
    sample = D[::step][:120]
    best = None
    for k in (1.0, 25.4, 10.0, 1000.0, 304.8):
        for d in D[:12]:
            L = ln(d) * k
            for r in R:
                if abs(ln(r) - L) > max(2.0, L * 1e-4) or L < 100:
                    continue
                for flip in (0, 1):
                    q = (r[2], r[3], r[0], r[1]) if flip else r
                    an = math.atan2(q[3] - q[1], q[2] - q[0]) - math.atan2(d[3] - d[1], d[2] - d[0])
                    ca, sa = math.cos(an), math.sin(an)
                    dx = q[0] - k * (d[0] * ca - d[1] * sa)
                    dy = q[1] - k * (d[0] * sa + d[1] * ca)
                    hit = miss = 0
                    for s in sample:
                        if all(near_end(k * (x * ca - y * sa) + dx, k * (x * sa + y * ca) + dy) for x, y in ((s[0], s[1]), (s[2], s[3]))):
                            hit += 1
                        else:
                            miss += 1
                            if miss * 2 > len(sample):
                                break
                    rate = hit / float(len(sample))
                    if best is None or rate > best[5] + 1e-9:
                        best = (k, ca, sa, dx, dy, rate)
                    if rate > 0.97:
                        return best
    return best if best and best[5] >= 0.5 else None


def move_texts(texts, tf):
    k, ca, sa, dx, dy, _ = tf
    r = math.degrees(math.atan2(sa, ca))
    return [(k * (x * ca - y * sa) + dx, k * (x * sa + y * ca) + dy, (a + r) % 360.0, s) for x, y, a, s in texts]


# ============================================================
# Revit
# ============================================================
import traceback
import clr
import System
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
from Autodesk.Revit.UI.Selection import ISelectionFilter, PickBoxStyle
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/arch_geo.py
# @include _shared/arch_rvt.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = "CAD 图纸翻模"
CFG = "CAD图纸翻模设置"
MARK = "THL翻模"
NONE = "（不生成）"
BY_HEIGHT = "（不到标高，用固定高度）"
SIZE_PAIRS = [("b", "h"), ("B", "H"), ("宽度", "深度"), ("宽度", "高度"), ("截面宽度", "截面高度"), ("Width", "Depth"), ("Width", "Height")]
ROUND_NAMES = ("直径", "D", "d", "Diameter", "b")


# ---------------- 读 CAD ----------------
class _ImpFilter(ISelectionFilter):
    def AllowElement(self, e):
        return isinstance(e, DB.ImportInstance)

    def AllowReference(self, ref, p):
        return False


def pick_import():
    for i in uidoc.Selection.GetElementIds():
        e = doc.GetElement(i)
        if isinstance(e, DB.ImportInstance):
            return e
    alls = [e for e in DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(DB.ImportInstance)]
    if len(alls) == 1:
        return alls[0]
    if not alls:
        forms.alert("当前视图里没有链接或导入的 CAD。", title=TITLE)
        return None
    try:
        return doc.GetElement(uidoc.Selection.PickObject(UI.Selection.ObjectType.Element, _ImpFilter(), "点选要翻模的 CAD 图纸"))
    except Exception:
        return None                                # 按 Esc 取消


def read_cad(inst):
    """{图层: {lines, arcs, circles}}，项目内部坐标，毫米。"""
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine
    out, names = {}, {}

    def layer(go):
        k = thl_eid(go.GraphicsStyleId)
        if k not in names:
            st = doc.GetElement(go.GraphicsStyleId)
            names[k] = "%s" % st.GraphicsStyleCategory.Name if st is not None else "（未知图层）"
        return out.setdefault(names[k], {"lines": [], "arcs": [], "circles": []})

    def add(d, a, b):
        t = (a.X * AR_FT, a.Y * AR_FT, b.X * AR_FT, b.Y * AR_FT)
        if hyp(t[2] - t[0], t[3] - t[1]) >= 1.0:
            d["lines"].append(t)

    def walk(ge):
        for go in ge:
            if isinstance(go, DB.GeometryInstance):
                walk(go.GetInstanceGeometry())
            elif isinstance(go, DB.Line):
                if go.IsBound:
                    add(layer(go), go.GetEndPoint(0), go.GetEndPoint(1))
            elif isinstance(go, DB.PolyLine):
                pts = list(go.GetCoordinates())
                d = layer(go)
                for a, b in zip(pts, pts[1:]):
                    add(d, a, b)
            elif isinstance(go, DB.Arc):
                c, rad = go.Center, go.Radius * AR_FT
                if go.IsBound:
                    m = go.Evaluate(0.5, True)
                    layer(go)["arcs"].append((c.X * AR_FT, c.Y * AR_FT, rad, m.X * AR_FT, m.Y * AR_FT))
                else:
                    layer(go)["circles"].append((c.X * AR_FT, c.Y * AR_FT, rad))
    g = inst.get_Geometry(opt)
    if g is not None:
        walk(g)
    return out


def crop_cad(layers, box, view):
    """只留框选范围里的图形：轴网等长线碰到就留，其它要中点在范围里。"""
    r, u = view.RightDirection, view.UpDirection

    def uv(x, y):
        return x * r.X + y * r.Y, x * u.X + y * u.Y
    a, b = uv(box.Min.X * AR_FT, box.Min.Y * AR_FT), uv(box.Max.X * AR_FT, box.Max.Y * AR_FT)
    x0, x1, y0, y1 = min(a[0], b[0]), max(a[0], b[0]), min(a[1], b[1]), max(a[1], b[1])

    def inside(x, y):
        p = uv(x, y)
        return x0 <= p[0] <= x1 and y0 <= p[1] <= y1

    def keep(l, grid):
        if inside((l[0] + l[2]) / 2.0, (l[1] + l[3]) / 2.0):
            return True
        return grid and any(inside(l[0] + (l[2] - l[0]) * k / 40.0, l[1] + (l[3] - l[1]) * k / 40.0) for k in range(41))
    out = {}
    for n, d in layers.items():
        g = guess_layer(n) == "轴网"
        e = {"lines": [l for l in d["lines"] if keep(l, g)], "arcs": [q for q in d["arcs"] if inside(q[3], q[4])],
             "circles": [q for q in d["circles"] if inside(q[0], q[1])]}
        if e["lines"] or e["arcs"] or e["circles"]:
            out[n] = e
    return out


def load_dxf(path):
    raw = System.IO.File.ReadAllBytes(path)
    head = System.Text.Encoding.ASCII.GetString(raw, 0, min(len(raw), 4000))
    if head.startswith("AutoCAD Binary DXF"):
        raise ValueError("这是二进制 DXF，请在 CAD 里另存为文本格式的 DXF")
    m = re.search("AC(10\\d\\d)", head)
    enc = System.Text.Encoding.UTF8 if m and int(m.group(1)) >= 1021 else System.Text.Encoding.GetEncoding(28591)
    return read_dxf("%s" % enc.GetString(raw))    # 老版本按单字节读：汉字会乱，但轴号、截面、门窗编号都是字母数字


# ---------------- 族和类型 ----------------
def dbl(e, n):
    p = e.LookupParameter(n)
    return p if p is not None and p.StorageType == DB.StorageType.Double and not p.IsReadOnly else None


def size_params(sym):
    for a, b in SIZE_PAIRS:
        if dbl(sym, a) is not None and dbl(sym, b) is not None:
            return a, b
    return None


def round_param(sym):
    if size_params(sym):
        return None
    for n in ROUND_NAMES:
        if dbl(sym, n) is not None:
            return n
    return None


def open_params(sym):
    """门窗族类型的宽、高参数（要能改）。"""
    got = []
    for bips, names in (((DB.BuiltInParameter.DOOR_WIDTH, DB.BuiltInParameter.WINDOW_WIDTH, DB.BuiltInParameter.FAMILY_WIDTH_PARAM), ("宽度", "Width")),
                        ((DB.BuiltInParameter.DOOR_HEIGHT, DB.BuiltInParameter.WINDOW_HEIGHT, DB.BuiltInParameter.FAMILY_HEIGHT_PARAM), ("高度", "Height"))):
        p = None
        for b in bips:
            q = sym.get_Parameter(b)
            if q is not None and q.StorageType == DB.StorageType.Double and not q.IsReadOnly:
                p = q
                break
        if p is None:
            for n in names:
                p = p or dbl(sym, n)
        if p is None:
            return None
        got.append(p)
    return got


def families(bic, test):
    """{族名: 一个类型}，只留截面 / 宽高能改的族。"""
    out = {}
    for s in DB.FilteredElementCollector(doc).OfClass(DB.FamilySymbol).OfCategory(bic):
        if s.FamilyName not in out and test(s):
            out[s.FamilyName] = s
    return out


def hosted(sym):
    return sym.Family.FamilyPlacementType == DB.FamilyPlacementType.OneLevelBasedHosted and open_params(sym) is not None


def sized(base, name, setter, same):
    """族里尺寸一样的类型直接用，没有就复制一个改尺寸。"""
    syms = [doc.GetElement(i) for i in base.Family.GetFamilySymbolIds()]
    hit = [s for s in syms if same(s)]
    if hit:
        s = hit[0]
    else:
        used, n, k = set(ar_name(x) for x in syms), name, 2
        while n in used:
            n, k = "%s (%d)" % (name, k), k + 1
        s = base.Duplicate(n)
        setter(s)
    if not s.IsActive:
        s.Activate()
        doc.Regenerate()
    return s


def eq(p, mm):
    return p is not None and abs(p.AsDouble() * AR_FT - mm) < 0.5


def rect_type(base, b, h):
    pb, ph = size_params(base)

    def put(s):
        s.LookupParameter(pb).Set(b / AR_FT)
        s.LookupParameter(ph).Set(h / AR_FT)
    return sized(base, "%gx%g" % (b, h), put, lambda s: eq(s.LookupParameter(pb), b) and eq(s.LookupParameter(ph), h))


def round_type(base, d):
    n = round_param(base)
    return sized(base, "D%g" % d, lambda s: s.LookupParameter(n).Set(d / AR_FT), lambda s: eq(s.LookupParameter(n), d))


def open_type(base, w, h):
    def put(s):
        p = open_params(s)
        p[0].Set(w / AR_FT)
        p[1].Set(h / AR_FT)

    def same(s):
        p = open_params(s)
        return p is not None and eq(p[0], w) and eq(p[1], h)
    return sized(base, "%gx%g" % (w, h), put, same)


# ---------------- 已有构件 ----------------
def existing(level, blevel):
    """本层已有的构件：点类 [(x, y)]，线类 [(x0, y0, x1, y1, 构件)]，毫米。"""
    r = {"柱": [], "墙": [], "梁": [], "门窗": [], "轴网": [], "names": set()}

    def line(k, c, e):
        if isinstance(c, DB.Line) and c.IsBound:
            a, b = c.GetEndPoint(0), c.GetEndPoint(1)
            r[k].append((a.X * AR_FT, a.Y * AR_FT, b.X * AR_FT, b.Y * AR_FT, e))
    for g in DB.FilteredElementCollector(doc).OfClass(DB.Grid):
        r["names"].add(g.Name.upper())
        line("轴网", g.Curve, g)
    for w in DB.FilteredElementCollector(doc).OfClass(DB.Wall):
        if w.LevelId == level.Id and isinstance(w.Location, DB.LocationCurve):
            line("墙", w.Location.Curve, w)
    for bic, k in ((DB.BuiltInCategory.OST_StructuralColumns, "柱"), (DB.BuiltInCategory.OST_Columns, "柱"),
                   (DB.BuiltInCategory.OST_Doors, "门窗"), (DB.BuiltInCategory.OST_Windows, "门窗")):
        for e in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType():
            if e.LevelId == level.Id and isinstance(e.Location, DB.LocationPoint):
                p = e.Location.Point
                r[k].append((p.X * AR_FT, p.Y * AR_FT))
    for e in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType():
        p = e.get_Parameter(DB.BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)
        if p is not None and p.AsElementId() == blevel.Id and isinstance(e.Location, DB.LocationCurve):
            line("梁", e.Location.Curve, e)
    return r


def on_line(l, x, y, a, tol, inf=False):
    L = hyp(l[2] - l[0], l[3] - l[1])
    if L < 1 or ang_diff(math.atan2(l[3] - l[1], l[2] - l[0]) % math.pi, a % math.pi) > 0.01:
        return False
    ux, uy = (l[2] - l[0]) / L, (l[3] - l[1]) / L
    s = (x - l[0]) * ux + (y - l[1]) * uy
    return abs((y - l[1]) * ux - (x - l[0]) * uy) <= tol and (inf or -1 <= s <= L + 1)


def mark_existing(items, ex, org):
    for it in items:
        if it["kind"] in ("柱", "门窗"):
            x, y = it["x"] + org[0], it["y"] + org[1]
            dup = any(hyp(x - p[0], y - p[1]) < 50 for p in ex[it["kind"]])
        else:
            x, y = (it["p"][0] + it["q"][0]) / 2.0 + org[0], (it["p"][1] + it["q"][1]) / 2.0 + org[1]
            dup = any(on_line(l, x, y, it["ax"].a, 20.0, it["kind"] == "轴网") for l in ex[it["kind"]])
        if dup:
            it["ok"] = it["on"] = False
            it["note"] = "这个位置已经有%s" % it["kind"]
        elif it["kind"] == "轴网" and it["name"].upper() in ex["names"]:
            it["ok"] = it["on"] = False
            it["note"] = "项目里已经有轴号 %s" % it["name"]


# ---------------- 设置窗口 ----------------
class SetupForm(WF.Form):
    def __init__(self, layers, cfg, level, uppers, fams):
        self.layers, self.cfg, self.result = layers, cfg, None
        self.Text = TITLE + " · 1 选图层"
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(860, 640)
        ui_lbl(self, "每个图层当什么用（按图层名猜的，不对就选中行再点右边的按钮；可多选）", 12, 8, 700)
        lv = self.lv = WF.ListView()
        lv.View, lv.FullRowSelect, lv.GridLines, lv.HideSelection = WF.View.Details, True, True, False
        lv.Location, lv.Size = SD.Point(12, 34), SD.Size(700, 230)
        for t, w in (("图层", 330), ("当作", 100), ("直线", 80), ("弧线", 80), ("圆", 70)):
            lv.Columns.Add(t, w)
        saved = cfg.get("图层用途") or {}
        roles = dict((n, saved.get(n, guess_layer(n))) for n in layers)
        for n in sorted(layers, key=lambda n: (KINDS.index(roles[n]) if roles[n] in KINDS else 9, natural_key(n))):
            d = layers[n]
            it = WF.ListViewItem(n)
            for c in (roles[n], len(d["lines"]), len(d["arcs"]), len(d["circles"])):
                it.SubItems.Add("%s" % c)
            lv.Items.Add(it)
        self.Controls.Add(lv)
        for i, k in enumerate(KINDS + ["不用"]):
            ui_btn(self, k, 724, 34 + i * 34, 124, 28, cb=lambda k=k: self.role(k))
        self.c = {}

        def combo(key, label, names, x, y, w=260):
            ui_lbl(self, label, x, y, 120)
            c = ui_combo(self, names, x + 124, y, w)
            c.SelectedIndex = max(0, c.Items.IndexOf(cfg.get(key) or ""))
            self.c[key] = c
        ui_lbl(self, "底部标高：%s（当前视图）" % ar_name(level), 12, 276, 400)
        combo("顶部标高", "墙柱顶到", uppers, 436, 276)
        combo("梁标高", "梁顶在", ["顶部标高", "底部标高"], 12, 308)
        combo("柱族", "矩形柱族", sorted(fams["柱"]) + [NONE], 436, 308)
        combo("圆柱族", "圆柱族", sorted(fams["圆柱"]) + [NONE], 12, 340)
        combo("梁族", "梁族", sorted(fams["梁"]) + [NONE], 436, 340)
        combo("单扇门族", "单扇门族", sorted(fams["门"]) + [NONE], 12, 372)
        combo("双扇门族", "双扇门族", [NONE] + sorted(fams["门"]), 436, 372)
        combo("窗族", "窗族", sorted(fams["窗"]) + [NONE], 12, 404)
        self.t = {}
        rows = [("墙厚最小", "墙厚 最小"), ("墙厚最大", "墙厚 最大"), ("梁宽最小", "梁宽 最小"), ("梁宽最大", "梁宽 最大"),
                ("固定高度", "固定高度"), ("梁顶偏移", "梁顶偏移"), ("默认梁高", "默认梁高（0=不猜）"), ("最大洞宽", "门窗洞最宽"),
                ("默认门高", "默认门高"), ("默认窗高", "默认窗高"), ("窗台高", "窗台高")]
        for i, (k, l) in enumerate(rows):
            x, y = 12 + (i % 4) * 212, 442 + (i // 4) * 32
            ui_lbl(self, l, x, y, 126)
            self.t[k] = ui_text(self, "%g" % cfg[k], x + 128, y, 66)
        self.auto = WF.CheckBox()
        self.auto.Text, self.auto.Checked = "没有轴号就按顺序编", bool(cfg["自动编轴号"])
        self.auto.Location, self.auto.Size = SD.Point(648, 506), SD.Size(200, 24)
        self.Controls.Add(self.auto)
        ui_lbl(self, "同图 DXF", 12, 542, 70)
        self.dxf = ui_text(self, "", 86, 542, 560)
        ui_btn(self, "选择…", 654, 540, 80, 28, cb=self.pick)
        ui_btn(self, "清空", 740, 540, 60, 28, cb=lambda: setattr(self.dxf, "Text", ""))
        ui_lbl(self, "可不选。Revit 读不到 CAD 文字，在 CAD 里把同一张图另存为 DXF 选进来，才能读出轴号、梁截面、门窗编号。单位都是毫米。", 12, 570, 836, 22)
        ui_btn(self, "识别并核对…", 592, 600, 130, 30, cb=self.run)
        ui_btn(self, "关闭", 736, 600, 112, 30, cb=self.Close)

    def role(self, k):
        for it in self.lv.SelectedItems:
            it.SubItems[1].Text = "" if k == "不用" else k

    def pick(self):
        p = forms.pick_file("dxf", title="选择同一张图另存的 DXF")
        if p:
            self.dxf.Text = "%s" % p

    def run(self):
        c = self.cfg
        try:
            for k in self.t:
                c[k] = float(self.t[k].Text)
            if not (0 < c["墙厚最小"] < c["墙厚最大"] and 0 < c["梁宽最小"] < c["梁宽最大"]) or \
                    min(c["固定高度"], c["默认门高"], c["默认窗高"], c["最大洞宽"]) <= 0 or c["默认梁高"] < 0:
                raise ValueError()
        except Exception:
            forms.alert("有数字没填对：最小要小于最大，高度要大于 0。", title=TITLE)
            return
        roles = dict((it.Text, "%s" % it.SubItems[1].Text) for it in self.lv.Items)
        if not any(roles.values()):
            forms.alert("还没指定图层。选中图层，再点右边的「轴网」「柱」「墙」「梁」或「门窗」。", title=TITLE)
            return
        c["图层用途"] = dict(c.get("图层用途") or {})
        c["图层用途"].update(roles)
        for k in self.c:
            c[k] = "%s" % self.c[k].SelectedItem
        c["自动编轴号"] = self.auto.Checked
        self.result = (roles, ("%s" % self.dxf.Text).strip())
        self.Close()


# ---------------- 核对窗口 ----------------
class ReviewForm(WF.Form):
    def __init__(self, items, tips, back, types, intro):
        self.items = items
        self.rows = items + [{"kind": "提示", "ok": False, "can": False, "on": False, "note": t[0], "x": t[1], "y": t[2]} for t in tips]
        self.back, self.types, self.result = back, types, False
        self.sel, self.busy, self.zoom = None, False, None
        self.Text = TITLE + " · 2 核对识别结果"
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(1120, 680)
        ui_lbl(self, intro, 12, 6, 1096, 40)
        ui_lbl(self, "显示", 12, 50, 36)
        self.c_show = ui_combo(self, ["全部", "拿不准的"] + KINDS + ["提示"], 50, 50, 110)
        self.c_show.SelectedIndex = 0
        ui_btn(self, "勾选列表里能生成的", 170, 48, 140, 28, cb=lambda: self.tick(True))
        ui_btn(self, "全不勾", 316, 48, 76, 28, cb=lambda: self.tick(False))
        ui_btn(self, "看全图", 398, 48, 76, 28, cb=self.whole)
        self.lv = ui_checklist(self, [("类别", 60), ("识别结果", 200), ("备注", 240)], 12, 82, 530, 510)
        self.lv.HideSelection = False
        self.pb = WF.PictureBox()
        self.pb.Location, self.pb.Size = SD.Point(552, 82), SD.Size(556, 510)
        self.pb.BorderStyle = WF.BorderStyle.FixedSingle
        self.pb.BackColor = SD.Color.White
        self.Controls.Add(self.pb)
        ui_lbl(self, "灰：图纸线   蓝：要生成   橙：拿不准   红：列表里选中的", 552, 50, 540)
        ui_lbl(self, "墙厚", 12, 604, 40)
        ts = sorted(set(i["t"] for i in items if i["kind"] == "墙"))
        self.thick = ts
        self.c_t = ui_combo(self, ["%g（%d 道）" % (t, len([1 for i in items if i["kind"] == "墙" and i["t"] == t])) for t in ts], 54, 604, 120)
        ui_lbl(self, "用类型", 184, 604, 50)
        self.tnames = ["自动（找同厚度的，没有就新建）"] + [ar_name(t) + "  %g" % ar_type_mm(t) for t in types]
        self.c_w = ui_combo(self, self.tnames, 238, 604, 304)
        self.wmap = {}
        self.lab = ui_lbl(self, "", 552, 604, 540)
        ui_btn(self, "生成勾选的", 860, 640, 130, 30, cb=self.go)
        ui_btn(self, "取消", 1000, 640, 108, 30, cb=self.Close)
        self.c_t.SelectedIndexChanged += self.on_t
        self.c_w.SelectedIndexChanged += self.on_w
        if ts:
            self.c_t.SelectedIndex = 0
        self.c_show.SelectedIndexChanged += self.fill
        self.lv.ItemChecked += self.on_check
        self.lv.SelectedIndexChanged += self.on_sel
        self.pb.SizeChanged += self.draw
        self.fill()

    def on_t(self, s, e):
        self.busy = True
        self.c_w.SelectedIndex = self.wmap.get(self.thick[self.c_t.SelectedIndex], 0)
        self.busy = False

    def on_w(self, s, e):
        if not self.busy and self.c_t.SelectedIndex >= 0:
            self.wmap[self.thick[self.c_t.SelectedIndex]] = self.c_w.SelectedIndex

    def fill(self, *a):
        k = "%s" % self.c_show.SelectedItem
        self.busy = True
        self.sel = None
        self.lv.BeginUpdate()
        self.lv.Items.Clear()
        for it in self.rows:
            if k == "全部" or it["kind"] == k or (k == "拿不准的" and not it["ok"] and it["kind"] != "提示"):
                r = ui_item(self.lv, [it["kind"], "" if it["kind"] == "提示" else describe(it), it["note"]], it, it["on"])
                if not it["ok"]:
                    r.ForeColor = SD.Color.FromArgb(190, 95, 0)
        self.lv.EndUpdate()
        self.busy = False
        self.count()
        self.draw()

    def count(self):
        n = {}
        for i in self.items:
            if i["on"]:
                n[i["kind"]] = n.get(i["kind"], 0) + 1
        self.lab.Text = "将生成：" + ("，".join("%s %d" % (k, n[k]) for k in KINDS if k in n) or "无")

    def on_check(self, s, e):
        if self.busy:
            return
        it = e.Item.Tag
        if e.Item.Checked and not it["can"]:
            self.busy = True
            e.Item.Checked = False
            self.busy = False
            return
        it["on"] = e.Item.Checked
        self.count()
        self.draw()

    def tick(self, v):
        self.busy = True
        for r in self.lv.Items:
            r.Tag["on"] = bool(v and r.Tag["can"])
            r.Checked = r.Tag["on"]
        self.busy = False
        self.count()
        self.draw()

    def on_sel(self, s, e):
        if self.lv.SelectedItems.Count != 1:
            return
        it = self.sel = self.lv.SelectedItems[0].Tag
        if it["kind"] in ("柱", "门窗", "提示"):
            if it["x"] is None:
                return
            self.zoom = (it["x"], it["y"], 4000.0)
        else:
            self.zoom = ((it["p"][0] + it["q"][0]) / 2.0, (it["p"][1] + it["q"][1]) / 2.0,
                         max(4000.0, 0.7 * hyp(it["q"][0] - it["p"][0], it["q"][1] - it["p"][1])))
        self.draw()

    def whole(self):
        self.zoom = None
        self.draw()

    def draw(self, *a):
        W, H = self.pb.ClientSize.Width, self.pb.ClientSize.Height
        if W < 10 or H < 10:
            return
        if self.zoom:
            cx, cy, half = self.zoom
            k = min(W, H) / (2.0 * half)
        else:
            xs = [v for l in self.back for v in (l[0], l[2])] or [0.0]
            ys = [v for l in self.back for v in (l[1], l[3])] or [0.0]
            cx, cy = (min(xs) + max(xs)) / 2.0, (min(ys) + max(ys)) / 2.0
            k = 0.96 * min(W / max(1.0, max(xs) - min(xs)), H / max(1.0, max(ys) - min(ys)))
        rx, ry = W / 2.0 / k, H / 2.0 / k
        bmp = SD.Bitmap(W, H)
        g = SD.Graphics.FromImage(bmp)
        grey = SD.Pen(SD.Color.FromArgb(185, 185, 185), 1.0)
        blue = SD.Pen(SD.Color.FromArgb(30, 100, 220), 2.0)
        orange = SD.Pen(SD.Color.FromArgb(235, 130, 0), 2.0)
        red = SD.Pen(SD.Color.FromArgb(220, 20, 30), 3.0)

        def ln(pen, x0, y0, x1, y1):
            if max(x0, x1) < cx - rx or min(x0, x1) > cx + rx or max(y0, y1) < cy - ry or min(y0, y1) > cy + ry:
                return
            g.DrawLine(pen, System.Single(W / 2.0 + (x0 - cx) * k), System.Single(H / 2.0 - (y0 - cy) * k),
                       System.Single(W / 2.0 + (x1 - cx) * k), System.Single(H / 2.0 - (y1 - cy) * k))
        try:
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias
            g.Clear(SD.Color.White)
            for l in self.back:
                ln(grey, *l)
            for it in [i for i in self.rows if i is not self.sel] + ([self.sel] if self.sel else []):
                pen = red if it is self.sel else (blue if it["on"] else (orange if not it["ok"] else None))
                if pen is None:
                    continue
                for l in shape(it):
                    ln(pen, *l)
        finally:
            for o in (g, grey, blue, orange, red):
                o.Dispose()
        old, self.pb.Image = self.pb.Image, bmp
        if old is not None:
            old.Dispose()

    def go(self):
        if not any(i["on"] for i in self.items):
            forms.alert("没有勾选要生成的内容。", title=TITLE)
            return
        self.result = True
        self.Close()


def shape(it):
    """识别项在预览图里的线。"""
    k = it["kind"]
    if k == "提示":
        if it["x"] is None:
            return []
        x, y, d = it["x"], it["y"], 200.0
        return [(x - d, y - d, x + d, y + d), (x - d, y + d, x + d, y - d)]
    if k == "柱":
        n = 16 if it["round"] else 4
        ca, sa = math.cos(it["a"]), math.sin(it["a"])
        if it["round"]:
            ps = [(it["b"] / 2.0 * math.cos(2 * math.pi * i / n), it["b"] / 2.0 * math.sin(2 * math.pi * i / n)) for i in range(n)]
        else:
            b, h = it["b"] / 2.0, it["h"] / 2.0
            ps = [(-b, -h), (b, -h), (b, h), (-b, h)]
        ps = [(it["x"] + u * ca - v * sa, it["y"] + u * sa + v * ca) for u, v in ps]
        return [ps[i - 1] + ps[i] for i in range(n)]
    p, q = it["p"], it["q"]
    out = [p + q]
    if k in ("墙", "梁"):
        L = max(1.0, hyp(q[0] - p[0], q[1] - p[1]))
        nx, ny = -(q[1] - p[1]) / L * it["t"] / 2.0, (q[0] - p[0]) / L * it["t"] / 2.0
        out = [(p[0] + nx, p[1] + ny, q[0] + nx, q[1] + ny), (p[0] - nx, p[1] - ny, q[0] - nx, q[1] - ny)]
    elif k == "门窗" and it["type"] == "门":
        h, d = it["hinge"], it["dir"]
        out.append((h[0], h[1], h[0] + d[0] * it["w"] / it["leaf"], h[1] + d[1] * it["w"] / it["leaf"]))
    return out


# ---------------- 生成 ----------------
class Maker(object):
    def __init__(self, cfg, org, level, top, fams, types, wmap, ex):
        self.cfg, self.org, self.level, self.top = cfg, org, level, top
        self.fams, self.types, self.wmap, self.ex = fams, types, wmap, ex
        self.z = level.ProjectElevation
        self.walls, self.cols, self.doors = {}, [], []
        self.auto = {}

    def pt(self, p, z=None):
        return DB.XYZ((p[0] + self.org[0]) / AR_FT, (p[1] + self.org[1]) / AR_FT, self.z if z is None else z)

    def line(self, it, z=None):
        return DB.Line.CreateBound(self.pt(it["p"], z), self.pt(it["q"], z))

    def fam(self, group, key, what):
        s = self.fams[group].get(self.cfg.get(key) or "")
        if s is None:
            raise Exception("没有选%s的族" % what)
        return s

    def grid(self, it):
        g = DB.Grid.Create(doc, self.line(it))
        if it["name"]:
            g.Name = it["name"]
        return g

    def column(self, it):
        if it["round"]:
            sym = round_type(self.fam("圆柱", "圆柱族", "圆柱"), it["b"])
        else:
            sym = rect_type(self.fam("柱", "柱族", "矩形柱"), it["b"], it["h"])
        p = self.pt((it["x"], it["y"]))
        e = doc.Create.NewFamilyInstance(p, sym, self.level, DB.Structure.StructuralType.Column)
        lv = self.top or self.level
        ar_set(e, DB.BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, lv.Id)
        ar_set(e, DB.BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, 0.0 if self.top else self.cfg["固定高度"] / AR_FT)
        ar_set(e, DB.BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, 0.0)
        self.cols.append((e, it, p))
        return e

    def turn_columns(self):
        """放好后量一下：族的宽沿哪个方向放和图上不一致的，多转 90 度；再按图纸角度转。"""
        doc.Regenerate()
        for e, it, p in self.cols:
            if it["round"]:
                continue
            a = it["a"]
            if it["b"] != it["h"]:
                bb = e.get_BoundingBox(None)
                if bb is not None:
                    w, d = (bb.Max.X - bb.Min.X) * AR_FT, (bb.Max.Y - bb.Min.Y) * AR_FT
                    if (w > d) != (it["b"] > it["h"]):
                        a += math.pi / 2
            if abs(a) > 1e-6:
                DB.ElementTransformUtils.RotateElement(doc, e.Id, DB.Line.CreateBound(p, p + DB.XYZ.BasisZ), a)

    def wall_type(self, t):
        i = self.wmap.get(t, 0)
        if i > 0:
            return self.types[i - 1]
        if t not in self.auto:
            same = [x for x in self.types if abs(ar_type_mm(x) - t) <= 1.0]
            self.auto[t] = same[0] if same else ar_ensure_type(doc, DB.WallType, "THL 墙 %gmm" % t, t)
        return self.auto[t]

    def wall(self, it):
        h = (self.top.ProjectElevation - self.z) if self.top else self.cfg["固定高度"] / AR_FT
        w = DB.Wall.Create(doc, self.line(it), self.wall_type(it["t"]).Id, self.level.Id, h, 0.0, False, False)
        if self.top:
            ar_set(w, DB.BuiltInParameter.WALL_HEIGHT_TYPE, self.top.Id)
            ar_set(w, DB.BuiltInParameter.WALL_TOP_OFFSET, 0.0)
        self.walls[id(it)] = w
        return w

    def beam(self, it):
        lv = (self.top or self.level) if self.cfg["梁标高"] == "顶部标高" else self.level
        z = lv.ProjectElevation + self.cfg["梁顶偏移"] / AR_FT
        if self.cfg["梁标高"] == "顶部标高" and not self.top:
            z += self.cfg["固定高度"] / AR_FT
        sym = rect_type(self.fam("梁", "梁族", "梁"), it["t"], it["height"])
        return doc.Create.NewFamilyInstance(self.line(it, z), sym, lv, DB.Structure.StructuralType.Beam)

    def opening(self, it):
        host = self.walls.get(id(it["wall"]))
        if host is None:                           # 墙是以前生成的：按位置找
            x, y = it["x"] + self.org[0], it["y"] + self.org[1]
            hit = [l[4] for l in self.ex["墙"] if on_line(l, x, y, it["a"], 20.0)]
            if not hit:
                raise Exception("所在的墙没有生成")
            host = hit[0]
        door = it["type"] == "门"
        if not door:
            base = self.fam("窗", "窗族", "窗")
        elif it["leaf"] == 2:
            base = self.fam("门", "双扇门族", "双扇门")
        else:
            base = self.fam("门", "单扇门族", "单扇门")
        sym = open_type(base, it["w"], it["height"])
        e = doc.Create.NewFamilyInstance(self.pt((it["x"], it["y"])), sym, host, self.level, DB.Structure.StructuralType.NonStructural)
        if door:
            self.doors.append((e, it))
        elif not ar_set(e, DB.BuiltInParameter.INSTANCE_SILL_HEIGHT_PARAM, self.cfg["窗台高"] / AR_FT):
            raise Exception("窗族不能设窗台高")
        return e

    def swing(self, e, it):
        """量放好的门的门扇弧线，返回 (开的一侧对不对, 门轴对不对)；族里没画弧线返回 None。"""
        o = DB.Options()
        o.View = doc.ActiveView
        arcs = []

        def walk(ge):
            for g in ge:
                if isinstance(g, DB.GeometryInstance):
                    walk(g.GetInstanceGeometry())
                elif isinstance(g, DB.Arc) and g.IsBound and g.Radius * AR_FT >= 250 and abs(g.Normal.Z) > 0.99:
                    arcs.append(g)
        ge = e.get_Geometry(o)
        if ge is not None:
            walk(ge)
        if not arcs:
            return None
        g = max(arcs, key=lambda q: q.Radius)
        m, c, p = g.Evaluate(0.5, True), g.Center, self.pt((it["x"], it["y"]))
        side = (m.X - p.X) * it["dir"][0] + (m.Y - p.Y) * it["dir"][1] > 0
        h = self.pt(it["hinge"])
        # 门轴在洞口中点的哪一头
        hand = (c.X - p.X) * (h.X - p.X) + (c.Y - p.Y) * (h.Y - p.Y) > 0
        return side, hand or it["leaf"] == 2

    def turn_doors(self):
        if not self.doors:
            return 0
        doc.Regenerate()
        for e, it in self.doors:
            r = self.swing(e, it)
            if r is None:
                continue
            if not r[0] and e.CanFlipFacing:
                e.flipFacing()
            if not r[1] and e.CanFlipHand:
                e.flipHand()
        doc.Regenerate()
        return len([1 for e, it in self.doors if self.swing(e, it) != (True, True)])


def generate(mk, items):
    made, errs = {}, []
    todo = [(k, f) for k, f in (("轴网", mk.grid), ("柱", mk.column), ("墙", mk.wall), ("门窗", mk.opening), ("梁", mk.beam))]
    total, n = len([1 for i in items if i["on"]]), 0
    with forms.ProgressBar(title="正在生成 {value} / {max_value}") as pb:
        with ArTx(doc, TITLE):
            for k, f in todo:
                for it in items:
                    if it["kind"] != k or not it["on"]:
                        continue
                    n += 1
                    if n % 10 == 0:
                        pb.update_progress(n, total)
                    st = DB.SubTransaction(doc)
                    st.Start()
                    try:
                        e = f(it)
                        if k != "轴网":
                            ar_mark(e, MARK + ((" " + it["code"]) if it.get("code") else ""))
                        st.Commit()
                        made[k] = made.get(k, 0) + 1
                    except Exception as ex:
                        st.RollBack()
                        mk.walls.pop(id(it), None)
                        mk.cols = [c for c in mk.cols if c[1] is not it]
                        mk.doors = [c for c in mk.doors if c[1] is not it]
                        mk.auto = {}                # 这次新建的墙类型可能一起回滚了
                        errs.append("%s %s：%s" % (k, describe(it), ex))
                if k == "柱":
                    mk.turn_columns()
                elif k == "墙":
                    doc.Regenerate()
            bad = mk.turn_doors()
    return made, errs, bad


def main():
    v = doc.ActiveView
    if not isinstance(v, DB.ViewPlan) or v.IsTemplate or v.GenLevel is None:
        forms.alert("请先打开放着 CAD 图纸的楼层平面或结构平面，构件会建在这个平面的标高上。", title=TITLE)
        return
    inst = pick_import()
    if inst is None:
        return
    whole, part = "整张图", "框选一个范围"
    how = forms.CommandSwitchWindow.show([whole, part], message="识别哪些内容？一个 DWG 里有好几张平面时，请框选其中一张。")
    if not how:
        return
    layers = full = read_cad(inst)
    if how == part:
        try:
            layers = crop_cad(full, uidoc.Selection.PickBox(PickBoxStyle.Directional, "拖一个框，框住要翻模的平面"), v)
        except Exception as ex:
            if "OperationCanceled" in ex.__class__.__name__ or "cancel" in ("%s" % ex).lower():
                return
            raise
    if not layers:
        forms.alert("没有读到线条。CAD 可能没有载入，或者框选范围里是空的。", title=TITLE)
        return
    level = v.GenLevel
    lvs = sorted([l for l in DB.FilteredElementCollector(doc).OfClass(DB.Level) if l.ProjectElevation > level.ProjectElevation + 0.1],
                 key=lambda l: l.ProjectElevation)
    BC = DB.BuiltInCategory
    fams = {"柱": families(BC.OST_StructuralColumns, size_params), "圆柱": families(BC.OST_StructuralColumns, round_param),
            "梁": families(BC.OST_StructuralFraming, size_params), "门": families(BC.OST_Doors, hosted), "窗": families(BC.OST_Windows, hosted)}
    base = dict(DEFAULTS)
    base.update({"固定高度": 3000.0, "梁顶偏移": 0.0})
    cfg = ar_load(CFG, base)
    f = SetupForm(layers, cfg, level, [ar_name(l) for l in lvs] + [BY_HEIGHT], fams)
    ff_fit(f)
    f.ShowDialog()
    if not f.result:
        return
    roles, dxf = f.result
    ar_save(CFG, cfg)
    top = next((l for l in lvs if ar_name(l) == cfg["顶部标高"]), None)
    use = [l for n, d in layers.items() if roles.get(n) for l in d["lines"]]
    pts = use or [(q[0], q[1], q[0], q[1]) for d in layers.values() for q in d["circles"] + d["arcs"]]
    org = ((min(l[0] for l in pts) + max(l[0] for l in pts)) / 2.0, (min(l[1] for l in pts) + max(l[1] for l in pts)) / 2.0)

    def mv(l):
        return (l[0] - org[0], l[1] - org[1], l[2] - org[0], l[3] - org[1])
    data, back = {}, []
    for n, d in layers.items():
        k = roles.get(n)
        if not k:
            continue
        t = data.setdefault(k, {"lines": [], "arcs": [], "circles": []})
        t["lines"] += [mv(l) for l in d["lines"]]
        t["arcs"] += [(a[0] - org[0], a[1] - org[1], a[2], a[3] - org[0], a[4] - org[1]) for a in d["arcs"]]
        t["circles"] += [(a[0] - org[0], a[1] - org[1], a[2]) for a in d["circles"]]
    for t in data.values():
        back += t["lines"]
    texts, intro = [], "没有选 DXF：轴号按顺序编，梁高、门窗高用填的默认值。"
    if dxf:
        try:
            tx, dl = load_dxf(dxf)
            tf = align_dxf(dl, [mv(l) for d in full.values() for l in d["lines"]])
            if tf is None:
                intro = "选的 DXF 和这张图对不上，文字没有使用。请确认是同一张图另存的。"
            else:
                texts = move_texts(tx, tf)
                intro = "DXF 已对齐（线条吻合 %.0f%%），读到 %d 处文字。" % (tf[5] * 100, len(texts))
        except Exception as ex:
            intro = "DXF 没读成：%s。文字没有使用。" % ex
        if not texts:
            forms.alert(intro, title=TITLE)
    items, tips = recognize(data, cfg, texts)
    if not items:
        forms.alert("选的图层里没有识别到构件。检查图层指定和墙厚、梁宽范围。", title=TITLE)
        return
    ex = existing(level, (top or level) if cfg["梁标高"] == "顶部标高" else level)
    mark_existing(items, ex, org)
    unsure = len([1 for i in items if not i["ok"]])
    types = ar_layer_types(doc, DB.WallType)
    g = ReviewForm(items, tips, back, types, "%s\n识别到 %d 项，其中 %d 项拿不准（橙色，没勾选）。点一行会在右边放大显示，核对后再生成。" % (intro, len(items), unsure))
    ff_fit(g)
    g.ShowDialog()
    if not g.result:
        return
    mk = Maker(cfg, org, level, top, fams, types, g.wmap, ex)
    try:
        made, errs, bad = generate(mk, items)
    except Exception:
        forms.alert("生成失败，已全部回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = "已生成：" + ("，".join("%s %d" % (k, made[k]) for k in KINDS if k in made) or "无") + "。"
    if bad:
        msg += "\n%d 樘门的开启方向没能和图纸核对上，请看一下。" % bad
    if ar_warnings():
        msg += "\nRevit 提示了 %d 条警告（如墙重叠），可在「管理 → 警告」里看。" % ar_warnings()
    if errs:
        msg += "\n\n没生成 %d 项：\n%s" % (len(errs), "\n".join(errs[:10]))
    forms.alert(msg + "\n\n可 Ctrl+Z 一次撤销。", title=TITLE)


if __name__ == "__main__":
    main()
