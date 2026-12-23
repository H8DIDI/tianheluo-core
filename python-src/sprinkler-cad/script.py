# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "喷淋 CAD\n翻模"
__author__ = "tianheluo"
__doc__ = ("把链接或导入的喷淋 CAD 平面图翻成模型：认出喷头图例、支管和主管，按图上的 DN 标注或按带几个喷头定管径，放喷头、画管道、接弯头三通。\n"
           "识别容差、管径表、标高、每种图例用哪个喷头族都能调，旁边三维预览跟着变；整套参数能存成方案。\n"
           "只照图翻模，不做水力计算，管径和喷头位置请由设计核对。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_sprinkler_cad.py）。长度单位毫米，平面坐标 (x, y)。
# ============================================================
import math
import re

# @include _shared/dxf_text.py

DEFAULTS = {
    "snap": 80.0, "bridge": 600.0, "cross": True, "on_tol": 40.0, "reach": 300.0, "tail": 100.0,
    "sym_min": 60.0, "sym_max": 1500.0, "use_label": True, "lab_max": 900.0,
    "table": "1=25, 3=32, 4=40, 8=50, 12=65, 32=80, 64=100, 9999=150", "root": "auto",
}
DNS = (15, 20, 25, 32, 40, 50, 65, 70, 80, 100, 125, 150, 200, 250, 300)
HEAD, PIPE, BOTH, SKIP = "喷头", "管线", "喷头和管线", "不用"


def guess_role(name):
    n = name.upper()
    if any(k in n for k in ("标注", "文字", "TEXT", "DIM", "AXIS", "轴", "WALL", "墙", "柱", "消火栓", "HYDT", "图框", "TITLE")):
        return SKIP
    spr = any(k in n for k in ("喷", "SPRI", "SPRINK", "自喷", "ZP"))
    if any(k in n for k in ("喷头", "HEAD", "EQPM")) and (spr or "喷头" in n):
        return HEAD
    if spr and any(k in n for k in ("管", "PIPE", "LINE")):
        return PIPE
    return BOTH if spr else SKIP


def parse_dn(text):
    """「1=25, 3=32」→ [(1, 25), (3, 32)]：带到几个喷头用多大管。格式不对抛 ValueError。"""
    out = []
    for part in re.split(r"[,，;；\s]+", (text or "").strip()):
        if not part:
            continue
        m = re.match(r"^(\d+)=(?:DN)?(\d+)$", part, re.I)
        if not m:
            raise ValueError("管径表里「%s」看不懂，要写成 喷头数=管径，如 3=32" % part)
        out.append((int(m.group(1)), int(m.group(2))))
    if not out:
        raise ValueError("管径表是空的")
    out.sort()
    return out


def dn_for(n, table):
    for k, d in table:
        if n <= k:
            return d
    return table[-1][1]


# ---------------- 网格索引 ----------------
class Grid(object):
    def __init__(self, cell):
        self.c, self.d = float(cell), {}

    def key(self, x, y):
        return int(math.floor((x + 137.31) / self.c)), int(math.floor((y + 137.31) / self.c))      # 错开一点，免得整数坐标正好压在格线上

    def add(self, x, y, v):
        self.d.setdefault(self.key(x, y), []).append(v)

    def add_line(self, a, b, v):
        """线经过的格子都登记。"""
        ts = [0.0, 1.0]
        for i in (0, 1):
            u, w = (a[i] + 137.31) / self.c, (b[i] + 137.31) / self.c
            for k in range(int(math.floor(min(u, w))) + 1, int(math.floor(max(u, w))) + 1):
                ts.append((k - u) / (w - u))
        ts.sort()
        for t0, t1 in zip(ts, ts[1:]):
            t = (t0 + t1) / 2.0
            c = self.d.setdefault(self.key(a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t), [])
            if not c or c[-1] is not v:
                c.append(v)

    def near(self, x, y, ring=1):
        cx, cy = self.key(x, y)
        out = []
        for i in range(cx - ring, cx + ring + 1):
            for j in range(cy - ring, cy + ring + 1):
                out.extend(self.d.get((i, j), ()))
        return out


# ---------------- 喷头图例 ----------------
def shape_box(s):
    """图形 ('L', x0, y0, x1, y1) / ('C', x, y, r) / ('A', x, y, r, 弧中点x, y) 的外包框。"""
    if s[0] == "L":
        return min(s[1], s[3]), min(s[2], s[4]), max(s[1], s[3]), max(s[2], s[4])
    return s[1] - s[3], s[2] - s[3], s[1] + s[3], s[2] + s[3]


def symbol_of(shapes):
    """一个图例：(中心 x, y, 大小, 特征名)。有圆的以最大的圆心为准，没有就取外包框中心。"""
    bs = [shape_box(s) for s in shapes]
    x0, y0 = min(b[0] for b in bs), min(b[1] for b in bs)
    x1, y1 = max(b[2] for b in bs), max(b[3] for b in bs)
    cs = [s for s in shapes if s[0] == "C"]
    nl, na = len([1 for s in shapes if s[0] == "L"]), len([1 for s in shapes if s[0] == "A"])
    if cs:
        c = max(cs, key=lambda s: s[3])
        x, y, big = c[1], c[2], c[3] * 2.0
        name = "圆 φ%d" % (int(round(big / 5.0)) * 5) + (" 套 %d 个小圆" % (len(cs) - 1) if len(cs) > 1 else "")
    else:
        x, y, big = (x0 + x1) / 2.0, (y0 + y1) / 2.0, max(x1 - x0, y1 - y0)
        name = "图形 %d" % (int(round(big / 20.0)) * 20)
    name += (" + %d 条线" % nl if nl else "") + (" + %d 段弧" % na if na else "")
    return x, y, max(x1 - x0, y1 - y0), name


def find_heads(groups, loose, cfg):
    """groups = 每个图块里的图形列表；loose = 没做成块的图形，按挨在一起的归成一个。
    返回 (喷头 [(x, y, 大小, 特征名)], 没用上的零散直线 [(x0, y0, x1, y1)])。"""
    lo, hi = cfg["sym_min"], cfg["sym_max"]
    out, left = [], []
    for g in groups:
        s = symbol_of(g)
        if lo <= s[2] <= hi:
            out.append(s)
    circles = [s for s in loose if s[0] == "C" and lo <= s[3] * 2.0 <= hi]
    grid = Grid(hi)
    packs = []
    for c in sorted(circles, key=lambda s: -s[3]):
        host = None
        for p in grid.near(c[1], c[2]):
            if math.hypot(p[0][1] - c[1], p[0][2] - c[2]) <= p[0][3]:
                host = p
                break
        if host is None:
            host = [c]
            packs.append(host)
            grid.add(c[1], c[2], host)
        else:
            host.append(c)
    for s in loose:
        if s[0] == "C":
            continue
        b = shape_box(s)
        host = None
        for p in grid.near((b[0] + b[2]) / 2.0, (b[1] + b[3]) / 2.0):
            r = p[0][3] * 1.05 + 1.0
            pts = ((s[1], s[2]), (s[3], s[4])) if s[0] == "L" else ((s[4], s[5]),)
            if all(math.hypot(p[0][1] - q[0], p[0][2] - q[1]) <= r for q in pts):
                host = p
                break
        if host is not None:
            host.append(s)
        elif s[0] == "L":
            left.append(s[1:5])
    out += [symbol_of(p) for p in packs]
    keep, g2 = [], Grid(200.0)
    for s in sorted(out, key=lambda q: -q[2]):               # 同一个位置画了两遍的只算一个
        if any(math.hypot(q[0] - s[0], q[1] - s[1]) < 50.0 for q in g2.near(s[0], s[1])):
            continue
        g2.add(s[0], s[1], s)
        keep.append(s)
    return keep, left


def head_kinds(heads):
    """按特征名归类：[(特征名, 个数)]，多的在前。"""
    n = {}
    for h in heads:
        n[h[3]] = n.get(h[3], 0) + 1
    return sorted(n.items(), key=lambda t: (-t[1], t[0]))


# ---------------- 管线 ----------------
class Run(object):
    """合并后的一根直线：单位方向 (dx, dy)、偏移 o、范围 t0~t1；hops 是断线跨过别的管的范围。"""
    def __init__(self, dx, dy, o, t0, t1, hops, main):
        self.dx, self.dy, self.o, self.t0, self.t1, self.hops, self.main = dx, dy, o, t0, t1, hops, main

    def at(self, t):
        return self.dx * t - self.dy * self.o, self.dy * t + self.dx * self.o

    def tn(self, x, y):
        return x * self.dx + y * self.dy, -x * self.dy + y * self.dx


def main_dirs(lines):
    """图上占多数的几个方向（弧度，0~π）。"""
    bins = {}
    for l in lines:
        L = math.hypot(l[2] - l[0], l[3] - l[1])
        a = math.degrees(math.atan2(l[3] - l[1], l[2] - l[0])) % 180.0
        k = int(round(a * 4)) % 720
        e = bins.setdefault(k, [0.0, 0.0, a])
        d = (a - e[2] + 90.0) % 180.0 - 90.0
        e[0] += L
        e[1] += d * L
    tot = sum(e[0] for e in bins.values()) or 1.0
    out = []
    for e in sorted(bins.values(), key=lambda e: -e[0]):
        a = e[2] + e[1] / e[0]
        if e[0] < tot * 0.02 and len(out) >= 2:
            break
        if all(abs((a - b + 90.0) % 180.0 - 90.0) > 0.6 for b in out):
            out.append(a)
    return [math.radians(a % 180.0) for a in out]


def merge_runs(lines, heads, cfg):
    """直线合并：重叠的、首尾相接的、在喷头处断开的、跨别的管断开的，都连成一根。lines: [(x0, y0, x1, y1, 是不是主管图层)]。"""
    lines = [l for l in lines if math.hypot(l[2] - l[0], l[3] - l[1]) >= 5.0]
    dirs = main_dirs(lines)
    buck = {}
    for l in lines:
        L, a = math.hypot(l[2] - l[0], l[3] - l[1]), math.atan2(l[3] - l[1], l[2] - l[0]) % math.pi
        th = a
        for d in dirs:
            dv = abs((a - d + math.pi / 2) % math.pi - math.pi / 2)
            if dv < math.radians(1.5) and math.sin(dv) * L <= 6.0:
                th = d
                break
        k = int(round(math.degrees(th) * 20)) % 3600
        buck.setdefault(k, [th, []])[1].append(l)
    hg = Grid(cfg["bridge"] + 200.0)
    for h in heads:
        hg.add(h[0], h[1], h)
    lg = Grid(cfg["bridge"] + 200.0)
    for l in lines:
        lg.add_line(l[0:2], l[2:4], l)

    def bridged(dx, dy, o, a, b):
        """a~b 之间的缺口能不能连：缺口很小、里面有喷头，或者有别的管横穿。返回 None / 'join' / 'hop'。"""
        if b - a <= 5.0:
            return "join"
        if b - a > cfg["bridge"]:
            return None
        m = (a + b) / 2.0
        x, y = dx * m - dy * o, dy * m + dx * o
        for h in hg.near(x, y):
            t, n = h[0] * dx + h[1] * dy, -h[0] * dy + h[1] * dx
            if a - 20.0 <= t <= b + 20.0 and abs(n - o) <= max(cfg["on_tol"], h[2] * 0.3) and b - a <= h[2] + 60.0:
                return "join"
        for l in lg.near(x, y):
            n0, n1 = -l[0] * dy + l[1] * dx - o, -l[2] * dy + l[3] * dx - o
            if n0 * n1 < 0 and min(abs(n0), abs(n1)) > 20.0:
                t = (l[0] * dx + l[1] * dy) + ((l[2] - l[0]) * dx + (l[3] - l[1]) * dy) * n0 / (n0 - n1)
                if a < t < b:
                    return "hop"
        return None
    runs = []
    for th, ls in buck.values():
        dx, dy = math.cos(th), math.sin(th)
        it = []
        for l in ls:
            o = ((-l[0] * dy + l[1] * dx) + (-l[2] * dy + l[3] * dx)) / 2.0
            t0, t1 = sorted((l[0] * dx + l[1] * dy, l[2] * dx + l[3] * dy))
            it.append((o, t0, t1, l[4]))
        it.sort()
        i = 0
        while i < len(it):
            j = i + 1
            while j < len(it) and it[j][0] - it[j - 1][0] <= 5.0 and it[j][0] - it[i][0] <= 15.0:
                j += 1
            grp = sorted(it[i:j], key=lambda q: q[1])
            w = sum(q[2] - q[1] for q in grp) or 1.0
            o = sum(q[0] * (q[2] - q[1]) for q in grp) / w
            cur = None
            for q in grp:
                how = bridged(dx, dy, o, cur.t1, q[1]) if cur is not None else None
                if how:
                    if how == "hop":
                        cur.hops.append((cur.t1, q[1]))
                    cur.t1 = max(cur.t1, q[2])
                    cur.main = cur.main or q[3]
                else:
                    cur = Run(dx, dy, o, q[1], q[2], [], q[3])
                    runs.append(cur)
            i = j
    return runs


def build_net(runs, heads, cfg):
    """直线和喷头 → 节点和边。返回 (节点坐标列表, 边 [(a, b, 直线号)], 喷头所在节点 {节点号: 喷头号}, 没在管上的喷头号)。"""
    snap = cfg["snap"]
    marks = [[] for _ in runs]           # 每根直线上的 (t, x, y)
    ends = [[None, None] for _ in runs]  # 端点改到哪个 t
    cell = 2000.0
    g = Grid(cell)
    for i, r in enumerate(runs):
        g.add_line(r.at(r.t0 - snap), r.at(r.t1 + snap), i)
    done = set()
    pairs = []
    for ids in g.d.values():
        for a in range(len(ids)):
            for b in range(a + 1, len(ids)):
                k = (ids[a], ids[b]) if ids[a] < ids[b] else (ids[b], ids[a])
                if k[0] != k[1] and k not in done:
                    done.add(k)
                    pairs.append(k)

    def hopped(r, t):
        return any(a - 1.0 <= t <= b + 1.0 for a, b in r.hops)

    def side(r, t):
        """t 在这根线的：-1 起点附近，1 终点附近，0 中间，None 外面。"""
        if t < r.t0 - snap or t > r.t1 + snap:
            return None
        if abs(t - r.t0) <= snap and abs(t - r.t0) <= abs(t - r.t1):
            return -1
        return 1 if abs(t - r.t1) <= snap else 0
    for i, j in pairs:
        p, q = runs[i], runs[j]
        det = p.dx * q.dy - p.dy * q.dx
        if abs(det) < 0.05:
            continue
        # 解 p.at(s) = q.at(t)
        px, py, qx, qy = -p.dy * p.o, p.dx * p.o, -q.dy * q.o, q.dx * q.o
        s = ((qx - px) * q.dy - (qy - py) * q.dx) / det
        t = ((qx - px) * p.dy - (qy - py) * p.dx) / det
        a, b = side(p, s), side(q, t)
        if a is None or b is None or hopped(p, s) or hopped(q, t):
            continue
        if a == 0 and b == 0 and not cfg["cross"]:
            continue
        x, y = p.at(s)
        for k, r, e, v in ((i, p, a, s), (j, q, b, t)):
            marks[k].append((v, x, y))
            if e:
                m = 0 if e < 0 else 1
                old = r.t0 if m == 0 else r.t1
                if ends[k][m] is None or abs(v - old) > abs(ends[k][m] - old):
                    ends[k][m] = v
    where, off = {}, []
    hg = Grid(cell)
    for i, r in enumerate(runs):
        hg.add_line(r.at(r.t0), r.at(r.t1), i)
    for n, h in enumerate(heads):
        best = None
        for i in set(hg.near(h[0], h[1])):
            r = runs[i]
            t, o = r.tn(h[0], h[1])
            d = abs(o - r.o)
            over = max(0.0, r.t0 - t, t - r.t1)
            if d <= max(cfg["on_tol"], h[2] * 0.15) and over <= max(cfg["reach"], h[2]):
                key = (over > 0, d + over)
                if best is None or key < best[0]:
                    best = (key, i, t)
        if best is None:
            off.append(n)
            continue
        i, t = best[1], best[2]
        x, y = runs[i].at(t)
        marks[i].append((t, x, y))
        where[n] = (x, y)
        if t < runs[i].t0 + snap and (ends[i][0] is None or t < ends[i][0]):
            ends[i][0] = t
        if t > runs[i].t1 - snap and (ends[i][1] is None or t > ends[i][1]):
            ends[i][1] = t
    nodes, ng = [], Grid(50.0)

    def node(x, y):
        for k in ng.near(x, y):
            if math.hypot(nodes[k][0] - x, nodes[k][1] - y) <= 12.0:
                return k
        nodes.append((x, y))
        ng.add(x, y, len(nodes) - 1)
        return len(nodes) - 1
    at = {}
    for n in sorted(where):
        at.setdefault(node(*where[n]), n)
    edges, seen = [], set()
    for i, r in enumerate(runs):
        lo = r.t0 if ends[i][0] is None else ends[i][0]
        hi = r.t1 if ends[i][1] is None else ends[i][1]
        ms = [m for m in marks[i] if lo - 0.5 <= m[0] <= hi + 0.5]
        ms += [(t,) + r.at(t) for t in (lo, hi)]
        ms.sort()
        ids = []
        for m in ms:
            k = node(m[1], m[2])
            if not ids or ids[-1] != k:
                ids.append(k)
        for a, b in zip(ids, ids[1:]):
            k = (min(a, b), max(a, b))
            if a != b and k not in seen:
                seen.add(k)
                edges.append((a, b, i))
    # 去掉多画出来的短尾巴
    while True:
        deg = {}
        for a, b, _i in edges:
            deg[a] = deg.get(a, 0) + 1
            deg[b] = deg.get(b, 0) + 1
        cut = [e for e in edges if math.hypot(nodes[e[0]][0] - nodes[e[1]][0], nodes[e[0]][1] - nodes[e[1]][1]) < cfg["tail"]
               and any(deg[k] == 1 and k not in at for k in e[:2]) and (deg[e[0]] > 2 or deg[e[1]] > 2 or e[0] in at or e[1] in at)]
        if not cut:
            break
        edges = [e for e in edges if e not in cut]
    return nodes, edges, at, off


# ---------------- 管径 ----------------
LABEL = re.compile(r"(?:DN|D[eE]|[ΦφØø])\s*(\d{2,3})(?!\d)", re.I)


def dn_labels(texts):
    """从文字里挑管径标注：[(x, y, 角度, DN)]。带 DN 字样的优先；一个都没有时，才认单独写的数字（25、100）。"""
    out = []
    for x, y, a, s in texts:
        m = LABEL.search(s)
        if m and 15 <= int(m.group(1)) <= 300:
            out.append((x, y, a, int(m.group(1))))
    if out:
        return out
    return [(x, y, a, int(s)) for x, y, a, s in texts if s.strip().isdigit() and int(s) in DNS[2:]]


def put_labels(nodes, edges, labels, lab_max):
    """每个标注归到方向一致、离得最近的那段管。返回 {边号: DN}。"""
    g = Grid(1500.0)
    for i, e in enumerate(edges):
        g.add_line(nodes[e[0]], nodes[e[1]], i)
    got = {}
    for x, y, ang, dn in labels:
        best = None
        for i in set(g.near(x, y)):
            a, b = nodes[edges[i][0]], nodes[edges[i][1]]
            L = math.hypot(b[0] - a[0], b[1] - a[1])
            dx, dy = (b[0] - a[0]) / L, (b[1] - a[1]) / L
            if abs((math.degrees(math.atan2(dy, dx)) - ang + 90.0) % 180.0 - 90.0) > 15.0:
                continue
            t, d = (x - a[0]) * dx + (y - a[1]) * dy, abs(-(x - a[0]) * dy + (y - a[1]) * dx)
            out = max(0.0, -t - 100.0, t - L)
            if d <= lab_max and out <= 300.0 and (best is None or d + out < best[0]):
                best = (d + out, i)
        if best and (best[1] not in got or best[0] < got[best[1]][0]):
            got[best[1]] = (best[0], dn)
    return dict((i, v[1]) for i, v in got.items())


def solve(nodes, edges, at, runs, labels, cfg):
    """分成一片片管网，定进水端，数每段带几个喷头，定管径。
    返回 (段 [dict(a, b, n, dn, src, net)]，提示)。src：'标注' / '个数' / '跟上游'。"""
    table = parse_dn(cfg["table"])
    lab = put_labels(nodes, edges, labels, cfg["lab_max"]) if cfg["use_label"] else {}
    adj = {}
    for i, e in enumerate(edges):
        adj.setdefault(e[0], []).append((e[1], i))
        adj.setdefault(e[1], []).append((e[0], i))
    seen, out, tips, clash, loops = set(), [], [], 0, 0
    net = 0
    for s0 in range(len(nodes)):
        if s0 in seen or s0 not in adj:
            continue
        comp, st = [], [s0]
        seen.add(s0)
        while st:
            k = st.pop()
            comp.append(k)
            for m, _i in adj[k]:
                if m not in seen:
                    seen.add(m)
                    st.append(m)
        if not any(k in at for k in comp) and sum(math.hypot(nodes[k][0] - nodes[m][0], nodes[k][1] - nodes[m][1]) for k in comp for m, _i in adj[k]) < 2000.0:
            continue                                         # 图例、箭头之类的碎线
        free = [k for k in comp if len(adj[k]) == 1 and k not in at] or [k for k in comp if k not in at] or comp
        way = {"left": lambda k: nodes[k][0], "right": lambda k: -nodes[k][0], "down": lambda k: nodes[k][1], "up": lambda k: -nodes[k][1]}.get(cfg["root"])
        if way:
            root = min(free, key=way)
        else:                                                # 自动：标注最大的、主管图层上的、直线最长的开口端
            def score(k):
                i = adj[k][0][1]
                r = runs[edges[i][2]]
                return (lab.get(i, 0), len(adj[k]) == 1, r.main, r.t1 - r.t0)
            root = max(free, key=score)
        # 从进水端走一遍，得到每段的下游
        order, par, vis, q = [], {root: None}, set([root]), [root]
        while q:
            k = q.pop(0)
            order.append(k)
            for m, i in adj[k]:
                if m not in vis:
                    vis.add(m)
                    par[m] = (k, i)
                    q.append(m)
        cnt = dict((k, 1 if k in at else 0) for k in order)
        for k in reversed(order):
            if par[k]:
                cnt[par[k][0]] += cnt[k]
        tree = dict((par[k][1], k) for k in order if par[k])
        learn = {}
        for i, k in tree.items():
            if i in lab:
                learn.setdefault(cnt[k], {}).setdefault(lab[i], []).append(1)
        learn = dict((n, max(d.items(), key=lambda t: (len(t[1]), t[0]))[0]) for n, d in learn.items() if n > 0)
        size = {}
        for k in reversed(order):                            # 从末端往上游
            if not par[k]:
                continue
            i = par[k][1]
            below = max([size[j][0] for m, j in adj[k] if j != i and j in size and par.get(m) and par[m][1] == j] or [0])
            if i in lab:
                size[i] = (lab[i], "标注")
                clash += lab[i] < below
            else:
                d = learn.get(cnt[k]) or dn_for(max(1, cnt[k]), table)
                size[i] = (max(d, below), "跟上游" if below > d else "个数")
        big = max([v[0] for v in size.values()] or [25])
        for i in set(j for k in comp for _m, j in adj[k]):
            loop = i not in tree
            loops += loop
            d, src = size.get(i, (lab.get(i, big), "标注" if i in lab else "环管"))
            k = tree.get(i)
            a, b = (par[k][0], k) if k is not None else edges[i][:2]
            out.append({"a": a, "b": b, "n": cnt[k] if k is not None else 0, "dn": d, "src": src, "net": net})
        net += 1
    if lab:
        tips.append("用上 %d 处管径标注" % len(lab))
    if clash:
        tips.append("%d 处标注比下游还细，照标注生成，请核对" % clash)
    if loops:
        tips.append("有 %d 段管成环，成环的按这片里最大的管径" % loops)
    return out, tips


def recognize(data, texts, cfg):
    """data = {"groups": 图块, "loose": 零散图形, "pipes": [(x0, y0, x1, y1, 主管图层?)]}。
    返回 dict(heads, nodes, segs, at, off, tips)。"""
    heads, left = find_heads(data["groups"], data["loose"], cfg)
    pipes = list(data["pipes"]) + [l + (False,) for l in left if data.get("mixed")]
    runs = merge_runs(pipes, heads, cfg)
    nodes, edges, at, off = build_net(runs, heads, cfg)
    segs, tips = solve(nodes, edges, at, runs, dn_labels(texts), cfg)
    used = set()
    for s in segs:
        used.add(s["a"])
        used.add(s["b"])
    lost = [n for k, n in at.items() if k not in used]
    return {"heads": heads, "nodes": nodes, "segs": segs, "at": dict((k, n) for k, n in at.items() if k in used), "off": sorted(off + lost), "tips": tips}


def joints(net, tol=1.0):
    """{节点号: [段号]}，只列要加管件的（两段以上，或有喷头）。"""
    out = {}
    for i, s in enumerate(net["segs"]):
        out.setdefault(s["a"], []).append(i)
        out.setdefault(s["b"], []).append(i)
    return dict((k, v) for k, v in out.items() if len(v) >= 2 or k in net["at"])


def run_and_branch(dirs):
    """几根管在一点汇合，挑出在一条直线上的一对当直通，其余当支路。dirs: 各管离开接头的单位方向。"""
    n = len(dirs)
    for i in range(n):
        for j in range(i + 1, n):
            if sum(a * b for a, b in zip(dirs[i], dirs[j])) < -0.99:
                return (i, j), [k for k in range(n) if k not in (i, j)]
    return None, list(range(n))


def check_net(net):
    """生成前能看出来接不上的地方：[(节点号, 原因)]。"""
    bad = []
    for k, ids in joints(net).items():
        ds = []
        for i in ids:
            s = net["segs"][i]
            a, b = net["nodes"][k], net["nodes"][s["b"] if s["a"] == k else s["a"]]
            L = math.hypot(b[0] - a[0], b[1] - a[1])
            ds.append(((b[0] - a[0]) / L, (b[1] - a[1]) / L))
            if L < 80.0 and s["a"] == k:
                bad.append((k, "有一段只有 %d mm，放不下管件" % L))
        run, rest = run_and_branch(ds)
        n = len(ids) + (1 if k in net["at"] else 0)
        if n > 4 or (n >= 3 and run is None) or (n == 4 and k in net["at"]):
            bad.append((k, "喷头正好在拐角或三通上" if k in net["at"] else "管线汇合的方向不规则"))
        elif rest and run and any(abs(ds[rest[0]][0] * ds[run[0]][0] + ds[rest[0]][1] * ds[run[0]][1]) > 0.02 for _ in (0,)):
            bad.append((k, "三通不是 90°，要看管件族支不支持"))
    return bad


def scene_of(sc, net, o, limit=1500):
    """管网 → 三维场景。o：zp 管中心高（mm，离标高）、drop 短管管径、kind {特征名: 喷头高}（不在里面的不画）。"""
    nd, n = net["nodes"], 0
    if nd:
        cx, cy = sum(p[0] for p in nd) / len(nd), sum(p[1] for p in nd) / len(nd)
    else:
        cx = cy = 0.0
    segs = net["segs"]
    if len(segs) > limit:                                     # 太多就只画靠中间的
        segs = sorted(segs, key=lambda s: abs(nd[s["a"]][0] - cx) + abs(nd[s["a"]][1] - cy))[:limit]
    show = set()
    for s in segs:
        a, b = nd[s["a"]], nd[s["b"]]
        show.add(s["a"])
        show.add(s["b"])
        col = S3_WARN if s["n"] == 0 else COLORS[min(len(COLORS) - 1, len([d for d in (25, 32, 50, 80, 100) if s["dn"] > d]))]
        sc.cyl((a[0] - cx, a[1] - cy, o["zp"]), (b[0] - cx, b[1] - cy, o["zp"]), max(20.0, s["dn"] / 2.0), col, n=8)
    for k, i in net["at"].items():
        h = net["heads"][i]
        z = o["kind"].get(h[3])
        if k not in show or z is None:
            continue
        x, y = nd[k][0] - cx, nd[k][1] - cy
        sc.cyl((x, y, o["zp"]), (x, y, z), max(14.0, o["drop"] / 2.0), COLORS[0], n=6)
        d = 1 if z > o["zp"] else -1
        sc.cyl((x, y, z), (x, y, z - 45.0 * d), 45.0, S3_WARN, n=8)
        n += 1
    return n


COLORS = [(0.93, 0.55, 0.25), (0.90, 0.75, 0.25), (0.35, 0.70, 0.45), (0.30, 0.60, 0.85), (0.45, 0.40, 0.80), (0.75, 0.30, 0.55)]


def summary(net, o):
    """给确认窗看的文字。"""
    dn, src, L = {}, {}, {}
    for s in net["segs"]:
        a, b = net["nodes"][s["a"]], net["nodes"][s["b"]]
        d = math.hypot(b[0] - a[0], b[1] - a[1]) / 1000.0
        L[s["dn"]] = L.get(s["dn"], 0.0) + d
        dn[s["dn"]] = dn.get(s["dn"], 0) + 1
        src[s["src"]] = src.get(s["src"], 0) + 1
    out = ["喷头 %d 个，管 %d 段，分成 %d 片管网。" % (len(net["at"]), len(net["segs"]), len(set(s["net"] for s in net["segs"]))), "", "管径和中心线长度："]
    out += ["  DN%d：%d 段，%.1f m" % (k, dn[k], L[k]) for k in sorted(dn)]
    out += ["", "管径怎么定的："] + ["  %s %d 段" % (dict([("标注", "图上标注"), ("个数", "按带几个喷头查表"), ("跟上游", "不小于下游"), ("环管", "成环的取最大")])[k], src[k]) for k in sorted(src)]
    out += ["", "喷头图例："]
    for name, c in head_kinds([net["heads"][i] for i in net["at"].values()]):
        out.append("  %s：%d 个%s" % (name, c, "" if o["kind"].get(name) is not None else "（设成不生成）"))
    t = list(net["tips"])
    if net["off"]:
        t.append("%d 个喷头不在管线上，只放喷头不接管。可以把「喷头离管线多远算在管上」调大再看" % len(net["off"]))
    bad = {}
    for _k, why in check_net(net):
        bad[why] = bad.get(why, 0) + 1
    t += ["%d 处%s" % (c, w) for w, c in sorted(bad.items(), key=lambda q: -q[1])[:6]]
    if t:
        out += ["", "要留意："] + ["  · " + x for x in t]
    return out


# ============================================================
# Revit
# ============================================================
import traceback
import clr
import System
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
from Autodesk.Revit.UI.Selection import ISelectionFilter, PickBoxStyle
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/arch_geo.py
# @include _shared/arch_rvt.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/settings_ui.py
# @include _shared/family_slot.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = "喷淋 CAD 翻模"
CFG = "喷淋CAD翻模设置"
MARK = "THL喷淋翻模"
FT = 304.8
NO = "（不生成）"
ROLES = [HEAD, PIPE, BOTH, SKIP]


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
    alls = list(DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfClass(DB.ImportInstance))
    if len(alls) == 1:
        return alls[0]
    if not alls:
        forms.alert("当前视图里没有链接或导入的 CAD。先用「链接 CAD」把喷淋平面图放进来，和轴网对好。", title=TITLE)
        return None
    try:
        return doc.GetElement(uidoc.Selection.PickObject(UI.Selection.ObjectType.Element, _ImpFilter(), "点选要翻模的喷淋 CAD 图"))
    except Exception:
        return None                                # 按 Esc 取消


def read_cad(inst):
    """返回 (图块 [[(图层, 图形)…]…], 零散图形 [(图层, 图形)])，项目内部坐标，毫米。整块插入的大图块会拆开看里面。"""
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine
    names, groups = {}, []

    def layer(go):
        k = thl_eid(go.GraphicsStyleId)
        if k not in names:
            st = doc.GetElement(go.GraphicsStyleId)
            names[k] = "%s" % st.GraphicsStyleCategory.Name if st is not None else "（未知图层）"
        return names[k]

    def line(a, b):
        return ("L", a.X * FT, a.Y * FT, b.X * FT, b.Y * FT)

    def walk(ge, depth):
        out = []
        for go in ge:
            if isinstance(go, DB.GeometryInstance):
                sub = walk(go.GetInstanceGeometry(), depth + 1)
                if depth >= 1 and sub:
                    bs = [shape_box(s) for _l, s in sub]
                    w = max(max(b[2] for b in bs) - min(b[0] for b in bs), max(b[3] for b in bs) - min(b[1] for b in bs))
                    if w <= 3000.0:
                        groups.append(sub)
                        continue
                out += sub
            elif isinstance(go, DB.Line):
                if go.IsBound:
                    out.append((layer(go), line(go.GetEndPoint(0), go.GetEndPoint(1))))
            elif isinstance(go, DB.PolyLine):
                pts, ly = list(go.GetCoordinates()), layer(go)
                out += [(ly, line(a, b)) for a, b in zip(pts, pts[1:])]
            elif isinstance(go, DB.Arc):
                c, r = go.Center, go.Radius * FT
                if go.IsBound and go.Length < 2 * math.pi * go.Radius * 0.98:
                    m = go.Evaluate(0.5, True)
                    out.append((layer(go), ("A", c.X * FT, c.Y * FT, r, m.X * FT, m.Y * FT)))
                else:
                    out.append((layer(go), ("C", c.X * FT, c.Y * FT, r)))
        return out
    g = inst.get_Geometry(opt)
    return groups, walk(g, 0) if g is not None else []


def cropper(box, view):
    r, u = view.RightDirection, view.UpDirection

    def uv(x, y):
        return x * r.X + y * r.Y, x * u.X + y * u.Y
    a, b = uv(box.Min.X * FT, box.Min.Y * FT), uv(box.Max.X * FT, box.Max.Y * FT)
    x0, x1, y0, y1 = min(a[0], b[0]), max(a[0], b[0]), min(a[1], b[1]), max(a[1], b[1])

    def ok(s):
        c = shape_box(s)
        p = uv((c[0] + c[2]) / 2.0, (c[1] + c[3]) / 2.0)
        return x0 <= p[0] <= x1 and y0 <= p[1] <= y1
    return ok


def load_dxf(path):
    raw = System.IO.File.ReadAllBytes(path)
    head = System.Text.Encoding.ASCII.GetString(raw, 0, min(len(raw), 4000))
    if head.startswith("AutoCAD Binary DXF"):
        raise ValueError("这是二进制 DXF，请在 CAD 里另存为文本格式的 DXF")
    m = re.search("AC(10\\d\\d)", head)
    enc = System.Text.Encoding.UTF8 if m and int(m.group(1)) >= 1021 else System.Text.Encoding.GetEncoding(28591)
    return read_dxf("%s" % enc.GetString(raw))


# ---------------- 图层窗口 ----------------
def layers_dialog(count, saved, dxf):
    """每个图层选用途。count {图层: (图块数, 线数, 圆弧数)}。返回 (用途 {图层: 用途}, 主管图层集合, DXF 路径) 或 None。"""
    f = WF.Form()
    f.Text = TITLE + "：图层"
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(720, 560)
    ui_lbl(f, "哪个图层画的是喷头、哪个是管线？已按图层名猜了一遍。主管单独一个图层时勾上「主管」，判断进水端更准。", 14, 10, 690, 22)
    ui_lbl(f, "图层", 14, 38, 280)
    ui_lbl(f, "图块 / 线 / 圆弧", 306, 38, 130)
    ui_lbl(f, "用途", 446, 38, 120)
    pn = WF.Panel()
    pn.Location, pn.Size = SD.Point(10, 62), SD.Size(700, 372)
    pn.AutoScroll = True
    pn.BorderStyle = WF.BorderStyle.FixedSingle
    f.Controls.Add(pn)
    rows, y = {}, 6
    rank = dict((n, ROLES.index(saved.get(n, guess_role(n)))) for n in count)
    for n in sorted(count, key=lambda n: (rank[n], -sum(count[n]))):
        ui_lbl(pn, n, 6, y, 286)
        ui_lbl(pn, "%d / %d / %d" % count[n], 296, y, 130)
        c = ui_combo(pn, ROLES, 436, y - 2, 130)
        c.SelectedIndex = rank[n]
        m = WF.CheckBox()
        m.Text = "主管"
        m.Checked = n in saved.get("*main", [])
        m.Location, m.Size = SD.Point(580, y - 2), SD.Size(70, 24)
        pn.Controls.Add(m)
        rows[n] = (c, m)
        y += 30
    ui_lbl(f, "管径标注（可不选）：Revit 读不到 CAD 里的文字。把同一张图在 CAD 里另存为 DXF 选进来，就能用图上写的 DN。", 14, 444, 690, 22)
    t = ui_text(f, dxf, 14, 470, 570)

    def browse(*_a):
        d = WF.OpenFileDialog()
        d.Title = "选同一张图另存的 DXF"
        d.Filter = "DXF 图纸 (*.dxf)|*.dxf"
        if d.ShowDialog(f) == WF.DialogResult.OK:
            t.Text = d.FileName
    ui_btn(f, "选择 DXF…", 594, 468, 112, 28, browse)
    st = {}

    def go(*_a):
        role = dict((n, "%s" % c.SelectedItem) for n, (c, _m) in rows.items())
        v = set(role.values())
        if BOTH not in v and not (HEAD in v and PIPE in v):
            WF.MessageBox.Show(f, "至少要有一个喷头图层和一个管线图层（画在同一图层的选「喷头和管线」）。", TITLE)
            return
        st["r"] = (role, set(n for n, (_c, m) in rows.items() if m.Checked), t.Text.strip().strip('"'))
        f.Close()
    ui_btn(f, "下一步", 484, 516, 108, 30, go)
    ca = ui_btn(f, "取消", 600, 516, 106, 30)
    ca.DialogResult = WF.DialogResult.Cancel
    f.CancelButton = ca
    ff_fit(f)
    f.ShowDialog()
    return st.get("r")


# ---------------- 参数窗口 ----------------
def type_items(cls, first=None):
    ts = sorted(((ar_name(t), t) for t in DB.FilteredElementCollector(doc).OfClass(cls)), key=lambda x: (0 if first and first(x) else 1, natural_key(x[0])))
    return ts


def fire_first(x):
    return ("%s" % x[1].SystemClassification).startswith("FireProtect") or "喷" in x[0]


def head_choices():
    fam = fs_families(doc, [DB.BuiltInCategory.OST_Sprinklers])
    out = [(NO, NO)]
    for f in sorted(fam, key=natural_key):
        out += [(f + "：" + t, f + "：" + t) for t in fam[f]]
    return out


def is_up(text):
    return any(k in text for k in ("上喷", "直立", "Upright", "upright", "UPRIGHT"))


def fields_for(kinds, heads, ptypes, stypes):
    H = lambda t: {"kind": "header", "label": t}
    N = lambda k, l, h="", **kw: dict({"key": k, "label": l, "kind": "num", "hint": h, "min": 0}, **kw)
    out = [H("类型与标高（用哪种管、管多高）"),
           {"key": "ptype", "label": "管道类型", "kind": "choice", "choices": [(n, n) for n, _t in ptypes]},
           {"key": "stype", "label": "管道系统", "kind": "choice", "choices": [(n, n) for n, _t in stypes]},
           N("zp", "管中心高度 mm", "离当前平面标高", min=None),
           N("drop", "接喷头短管管径 mm", "支管末端的短管跟末端那段一样粗", min=15, max=150),
           {"key": "pipes", "label": "生成内容", "kind": "choice", "choices": [("all", "喷头和管道"), ("heads", "只放喷头"), ("pipes", "只画管道")]}]
    out.append(H("喷头图例（每种图例用哪个族）"))
    for i, (name, c) in enumerate(kinds):
        out.append({"key": "h%d" % i, "label": "%s（%d 个）" % (name, c), "kind": "choice", "choices": heads})
        out.append(N("z%d" % i, "　喷头高度 mm", "离当前平面标高；比管高就往上接（直立型），比管低就往下接（下垂型）", min=None))
    out += [H("管径（怎么定每段的大小）"),
            {"key": "use_label", "label": "用图上的管径标注", "kind": "bool", "bool_text": "选了 DXF 时，图上标了 DN 的按标注"},
            N("lab_max", "标注离管线多远以内算 mm"),
            {"key": "table", "label": "没标注的查这张表", "kind": "text", "hint": "带到几个喷头=用多大管。图上有标注时，先学图上同样个数用的管径，再查这张表。只是常见取值，不是水力计算。"},
            {"key": "root", "label": "进水端在哪头", "kind": "choice", "choices": [("auto", "自动判断"), ("left", "左边"), ("right", "右边"), ("down", "下边"), ("up", "上边")]},
            H("识别容差（认得不对时调这里）"),
            N("snap", "支管差多少没碰到主管也算接上 mm", "画过头这么多也算", max=1000),
            N("bridge", "断线最多连多宽的缺口 mm", "管线在喷头处断开、或跨别的管画成断线时，两段连成一根", max=3000),
            {"key": "cross", "label": "十字相交", "kind": "bool", "bool_text": "没有断开的十字当四通接上（不勾就当互相跨过）"},
            N("on_tol", "喷头离管线多远算在管上 mm", "会把喷头挪到管中心线上", max=1000),
            N("reach", "管线离喷头中心多远也延长过去 mm", max=2000),
            N("tail", "短于多少的尾巴不要 mm", max=1000),
            N("sym_min", "喷头图例最小 mm"), N("sym_max", "喷头图例最大 mm")]
    return out


def options(v, kinds):
    kind = {}
    for i, (name, _c) in enumerate(kinds):
        if v["h%d" % i] != NO and v["pipes"] != "pipes":
            kind[name] = v["z%d" % i]
    return {"zp": v["zp"], "drop": v["drop"], "kind": kind}


# ---------------- 生成 ----------------
def conn_near(e, p):
    cs = [c for c in e.ConnectorManager.Connectors if c.ConnectorType == DB.ConnectorType.End]
    return min(cs, key=lambda c: c.Origin.DistanceTo(p))


def head_conn(e):
    m = getattr(e, "MEPModel", None)
    if m is None or m.ConnectorManager is None:
        return None
    for c in m.ConnectorManager.Connectors:
        if c.Domain == DB.Domain.DomainPiping and not c.IsConnected:
            return c
    return None


def old_ones():
    out = []
    for b in (DB.BuiltInCategory.OST_Sprinklers, DB.BuiltInCategory.OST_PipeCurves, DB.BuiltInCategory.OST_PipeFitting):
        for e in DB.FilteredElementCollector(doc).OfCategory(b).WhereElementIsNotElementType():
            p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            if p is not None and (p.AsString() or "").startswith(MARK):
                out.append(e.Id)
    return out


def note(e, tag):
    p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
    if p is not None and not p.IsReadOnly:
        p.Set(tag)


def build(net, v, kinds, org, level, types, tag, pb):
    """在已打开的事务里生成。返回 (喷头数, 管数, 接头数, 没接上的 [原因])。"""
    bad, zp0 = [], level.ProjectElevation
    ptype, stype = types
    zp = zp0 + v["zp"] / FT
    want_h, want_p = v["pipes"] != "pipes", v["pipes"] != "heads"
    syms, zs = {}, {}
    for i, (name, _c) in enumerate(kinds):
        if want_h and v["h%d" % i] != NO:
            fam, ty = v["h%d" % i].split("：", 1)
            s = fs_symbol(doc, fam, ty)
            if s is None:
                raise Exception("项目里找不到喷头族「%s」" % v["h%d" % i])
            if not s.IsActive:
                s.Activate()
            syms[name], zs[name] = s, zp0 + v["z%d" % i] / FT
    doc.Regenerate()

    def W(k):
        p = net["nodes"][k]
        return DB.XYZ((p[0] + org[0]) / FT, (p[1] + org[1]) / FT, zp)
    head_of = {}
    spots = [(net["nodes"][k], i, k) for k, i in net["at"].items()] + [(net["heads"][i][:2], i, None) for i in net["off"]]
    nh = 0
    for p, i, k in spots:
        name = net["heads"][i][3]
        if name not in syms:
            continue
        e = doc.Create.NewFamilyInstance(DB.XYZ((p[0] + org[0]) / FT, (p[1] + org[1]) / FT, zs[name] - zp0), syms[name], level, DB.Structure.StructuralType.NonStructural)
        head_of[(k, i)] = (e, zs[name])
        note(e, tag)
        nh += 1
    doc.Regenerate()
    for e, z in head_of.values():
        dz = z - e.Location.Point.Z
        if abs(dz) * FT > 1.0:
            DB.ElementTransformUtils.MoveElement(doc, e.Id, DB.XYZ(0, 0, dz))
    doc.Regenerate()
    if not want_p:
        return nh, 0, 0, bad

    def pipe(a, b, dn):
        e = DB.Plumbing.Pipe.Create(doc, stype.Id, ptype.Id, level.Id, a, b)
        e.get_Parameter(DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(dn / FT)
        note(e, tag)
        return e
    pipes = {}
    for i, s in enumerate(net["segs"]):
        a, b = W(s["a"]), W(s["b"])
        if a.DistanceTo(b) * FT < 10.0:
            continue
        try:
            pipes[i] = pipe(a, b, s["dn"])
        except Exception as ex:
            bad.append("有一段管没画成：" + ("%s" % ex).split("\n")[0][:80])
    js = joints(net)
    drops = {}
    for (k, i), (e, _z) in head_of.items():
        if k is None:
            continue
        c = head_conn(e)
        if c is None:
            bad.append("喷头族没有水管接口，没接管")
            continue
        w, q = W(k), c.Origin
        if math.hypot(q.X - w.X, q.Y - w.Y) * FT > 5.0:
            bad.append("喷头族的接口不在族中心，没接管")
        elif abs(q.Z - zp) * FT < 100.0:
            bad.append("喷头接口离管中心不到 100 mm，放不下弯头")
        else:
            end = [net["segs"][j]["dn"] for j in js.get(k, ())]
            drops[k] = (pipe(q, w, end[0] if len(end) == 1 else v["drop"]), c)
    doc.Regenerate()
    nf = 0
    for m, (k, ids) in enumerate(sorted(js.items())):
        if m % 25 == 0:
            pb.update_progress(m, len(js))
        w = W(k)
        items = [pipes[i] for i in ids if i in pipes] + ([drops[k][0]] if k in drops else [])
        if len(items) < 2:
            continue
        try:
            cs = [conn_near(x, w) for x in items]
            if any(c.Origin.DistanceTo(w) * FT > 200.0 for c in cs):
                raise Exception("管件太挤，没有位置了")
            ds = []
            for c in cs:                                       # 接口朝外，管子往反方向去
                z = c.CoordinateSystem.BasisZ
                ds.append((-z.X, -z.Y, -z.Z))
            run, rest = run_and_branch(ds)
            if len(items) == 2 and run is None:
                fit = doc.Create.NewElbowFitting(cs[0], cs[1])
            elif len(items) == 2 and abs(cs[0].Radius - cs[1].Radius) > 1e-6:
                fit = doc.Create.NewTransitionFitting(cs[0], cs[1])
            elif len(items) == 2:
                fit = doc.Create.NewUnionFitting(cs[0], cs[1])
            elif len(items) == 3 and run is not None:
                fit = doc.Create.NewTeeFitting(cs[run[0]], cs[run[1]], cs[rest[0]])
            elif len(items) == 4 and run is not None:
                fit = doc.Create.NewCrossFitting(cs[run[0]], cs[run[1]], cs[rest[0]], cs[rest[1]])
            else:
                bad.append("喷头在拐角或三通上、或汇合方向不规则，没加管件")
                continue
            if fit is not None:
                note(fit, tag)
                nf += 1
        except Exception as ex:
            bad.append("%s 接头没加上：%s" % ({2: "弯头或变径", 3: "三通", 4: "四通"}.get(len(items), ""), ("%s" % ex).split("\n")[0][:80]))
    for k, (d, c) in drops.items():
        try:
            e = conn_near(d, c.Origin)
            if abs(e.Radius - c.Radius) > 1e-6:
                note(doc.Create.NewTransitionFitting(e, c), tag)
            else:
                e.ConnectTo(c)
            nf += 1
        except Exception as ex:
            bad.append("短管接喷头没接上：" + ("%s" % ex).split("\n")[0][:80])
    return nh, len(pipes) + len(drops), nf, bad


def main():
    v = doc.ActiveView
    if not isinstance(v, DB.ViewPlan) or v.IsTemplate or v.GenLevel is None:
        forms.alert("请先打开放着喷淋 CAD 图的平面视图，喷头和管道会建在这个平面的标高上。", title=TITLE)
        return
    ptypes, stypes = type_items(DB.Plumbing.PipeType), type_items(DB.Plumbing.PipingSystemType, fire_first)
    if not ptypes or not stypes:
        forms.alert("项目里没有管道类型或管道系统。请用带机电设置的样板。", title=TITLE)
        return
    inst = pick_import()
    if inst is None:
        return
    whole, part = "整张图", "框选一个范围"
    how = forms.CommandSwitchWindow.show([whole, part], message="识别哪些内容？图很大时先框一小片试参数，满意了存成方案再做整张。")
    if not how:
        return
    groups, loose = read_cad(inst)
    full = [s[1:5] for g in groups for _l, s in g if s[0] == "L"] + [s[1:5] for _l, s in loose if s[0] == "L"]
    if how == part:
        try:
            ok = cropper(uidoc.Selection.PickBox(PickBoxStyle.Directional, "拖一个框，框住要翻模的范围"), v)
        except Exception as ex:
            if "OperationCanceled" in ex.__class__.__name__ or "cancel" in ("%s" % ex).lower():
                return
            raise
        groups, loose = [g for g in groups if ok(g[0][1])], [q for q in loose if ok(q[1])]
    if not groups and not loose:
        forms.alert("没有读到线条。CAD 可能没有载入，或者框选范围里是空的。", title=TITLE)
        return
    cfg = ar_load(CFG, {})
    count = {}
    for g in groups:
        for n in set(l for l, _s in g):
            c = count.get(n, (0, 0, 0))
            count[n] = (c[0] + 1, c[1], c[2])
    for n, s in loose:
        c = count.get(n, (0, 0, 0))
        count[n] = (c[0], c[1] + (s[0] == "L"), c[2] + (s[0] != "L"))
    r = layers_dialog(count, cfg.get("layers", {}), cfg.get("dxf", ""))
    if r is None:
        return
    role, mains, dxf = r
    cfg.setdefault("layers", {}).update(role)
    cfg["layers"]["*main"] = sorted(mains)
    cfg["dxf"] = dxf
    use = [s for n, s in loose if role[n] != SKIP] + [s for g in groups for n, s in g if role[n] != SKIP]
    bs = [shape_box(s) for s in use]
    org = ((min(b[0] for b in bs) + max(b[2] for b in bs)) / 2.0, (min(b[1] for b in bs) + max(b[3] for b in bs)) / 2.0)

    def mv(s):
        q = (s[0], s[1] - org[0], s[2] - org[1])
        return q + ((s[3] - org[0], s[4] - org[1]) if s[0] == "L" else (s[3],) if s[0] == "C" else (s[3], s[4] - org[0], s[5] - org[1]))
    data = {"groups": [], "loose": [], "pipes": [], "mixed": BOTH in role.values()}
    for g in groups:
        rs = [role[n] for n, _s in g]
        if HEAD in rs or BOTH in rs:
            data["groups"].append([mv(s) for _n, s in g])
        elif PIPE in rs:
            data["pipes"] += [mv(s)[1:5] + (n in mains,) for n, s in g if s[0] == "L" and role[n] == PIPE]
    for n, s in loose:
        if role[n] in (HEAD, BOTH):
            data["loose"].append(mv(s))
        elif role[n] == PIPE and s[0] == "L":
            data["pipes"].append(mv(s)[1:5] + (n in mains,))
    texts, intro = [], "没有选 DXF，管径按带几个喷头查表。"
    if dxf:
        try:
            tx, dl = load_dxf(dxf)
            tf = align_dxf(dl, [(a - org[0], b - org[1], c - org[0], d - org[1]) for a, b, c, d in full])
            if tf is None:
                intro = "选的 DXF 和这张图对不上，标注没有用。请确认是同一张图另存的。"
            else:
                texts = move_texts(tx, tf)
                intro = "DXF 已对齐（线条吻合 %.0f%%），读到 %d 处管径标注。" % (tf[5] * 100, len(dn_labels(texts)))
        except Exception as ex:
            intro = "DXF 没读成：%s。标注没有用。" % ex
        if not texts:
            forms.alert(intro, title=TITLE)
    val = dict(DEFAULTS)
    val.update({"ptype": ptypes[0][0], "stype": stypes[0][0], "zp": 3300.0, "drop": 25, "pipes": "all"})
    val.update(cfg.get("values", {}))
    memo = {}

    def solve_for(x):
        key = tuple(sorted((k, "%s" % x[k]) for k in DEFAULTS))
        if key not in memo:
            memo.clear()
            memo[key] = recognize(data, texts, x)
        return memo[key]
    hv = cfg.get("heads", {})
    while True:
        heads = head_choices()
        names = [h[0] for h in heads]
        try:
            kinds = head_kinds(solve_for(val)["heads"])[:8]
        except ValueError as ex:
            forms.alert("%s" % ex, title=TITLE)
            val["table"] = DEFAULTS["table"]
            continue
        if not kinds:
            forms.alert("选的图层里没认出喷头图例。检查图层用途，或者把「喷头图例最小、最大」放宽。", title=TITLE)
        for i, (name, c) in enumerate(kinds):
            t, z = hv.get(name, (None, None))
            if t not in names:
                t = names[1] if len(names) > 1 and c >= 3 else NO
            val["h%d" % i] = t
            val["z%d" % i] = z if z is not None else (val["zp"] + 300.0 if is_up(t) else val["zp"] - 500.0)

        def show(x):
            sc = S3Scene()
            net = solve_for(x)
            o = options(x, kinds)
            scene_of(sc, net, o, 400)
            sc.note = "喷头 %d 个（%d 个不在管上），管 %d 段，%d 片%s" % (len(net["at"]) + len(net["off"]), len(net["off"]), len(net["segs"]), len(set(s["net"] for s in net["segs"])),
                                                              "；图大，这里只画中间一部分" if len(net["segs"]) > 400 else "")
            return sc
        st = {}

        def load(*_a):
            d = WF.OpenFileDialog()
            d.Title = "选喷头族"
            d.Filter = "Revit 族 (*.rfa)|*.rfa"
            if d.ShowDialog() != WF.DialogResult.OK:
                return
            try:
                st["new"] = fs_load(doc, d.FileName)
                WF.MessageBox.Show("载入了「%s」。点「保存」后会回到这个窗口，就能在图例里选到它。" % st["new"], TITLE)
            except Exception as ex:
                WF.MessageBox.Show("没载入：%s" % ex, TITLE)
        base = dict(DEFAULTS)
        base.update({"ptype": ptypes[0][0], "stype": stypes[0][0], "zp": 3300.0, "drop": 25, "pipes": "all"})
        for i in range(len(kinds)):
            base["h%d" % i], base["z%d" % i] = val["h%d" % i], val["z%d" % i]
        x = su_fields_dialog(TITLE, intro + " 改参数右边跟着变，颜色按管径分；点「保存」看汇总，确认后才生成。" + ("" if len(names) > 1 else " 项目里还没有能用的喷头族，请先载入。"),
                             fields_for(kinds, heads, ptypes, stypes), val, base, extra_buttons=[("载入喷头族…", load)], width=760, height=720, preview=show, scheme="喷淋CAD翻模")
        if x is None:
            return
        kinds0 = kinds
        val.update(x)
        for i, (name, _c) in enumerate(kinds0):
            hv[name] = (x["h%d" % i], x["z%d" % i])
        cfg["heads"] = hv
        cfg["values"] = dict((k, q) for k, q in val.items() if k in DEFAULTS or k in ("ptype", "stype", "zp", "drop", "pipes"))
        ar_save(CFG, cfg)
        if st.get("new"):
            continue
        try:
            net = solve_for(val)
        except ValueError as ex:
            forms.alert("%s" % ex, title=TITLE)
            continue
        kinds = head_kinds(net["heads"])[:8]
        if [k[0] for k in kinds] != [k[0] for k in kinds0]:      # 改了容差后图例种类变了，回去再选一次族
            continue
        if not net["segs"] and not net["heads"]:
            forms.alert("没有认出喷头和管线，请检查图层用途。", title=TITLE)
            return
        o = options(val, kinds)
        sc = S3Scene()
        scene_of(sc, net, o)
        sc.note = "橙到紫：管径从小到大"
        a = v3_confirm(TITLE + "：预览（还没改模型）", [intro] + summary(net, o) + ["", "只照图翻模，不做水力计算。"], sc)
        if a == "back":
            continue
        if a != "ok":
            return
        break
    old = old_ones()
    drop = False
    if old:
        drop = forms.alert("模型里有本插件以前生成的 %d 个构件（注释是「%s」开头）。先删掉再生成吗？选「否」就保留，新的照样生成。" % (len(old), MARK), title=TITLE, yes=True, no=True)
    level = v.GenLevel
    types = (dict(ptypes)[val["ptype"]], dict(stypes)[val["stype"]])
    try:
        with ArTx(doc, TITLE):
            if drop:
                doc.Delete(List[DB.ElementId](old))
            with forms.ProgressBar("正在接管件 {value} / {max_value}") as pb:
                nh, np, nf, bad = build(net, val, kinds, org, level, types, MARK + " " + ar_name(level), pb)
    except Exception:
        forms.alert("生成失败，已全部回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = ["完成：喷头 %d 个，管 %d 段，接好 %d 处接头。" % (nh, np, nf)]
    if ar_warnings():
        msg.append("Revit 提示了 %d 条警告，可在「管理 → 警告」里看。" % ar_warnings())
    if bad:
        cnt = {}
        for b in bad:
            cnt[b] = cnt.get(b, 0) + 1
        msg += ["", "%d 处没接上：" % len(bad)] + ["· " + k + ("（%d 处）" % n if n > 1 else "") for k, n in sorted(cnt.items(), key=lambda q: -q[1])[:8]]
        msg += ["管件加不上，多半是管道类型的「布管系统配置」里没设弯头、三通、四通、变径族。"]
    forms.alert("\n".join(msg + ["", "不满意按 Ctrl+Z 一次撤销。"]), title=TITLE)


if __name__ == "__main__":
    main()
