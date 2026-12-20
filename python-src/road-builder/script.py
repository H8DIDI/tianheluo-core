# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "道路\n生成"
__author__ = "tianheluo"
__doc__ = ("画几条模型线当道路中心线，一键生成带路口转角的道路：车行道、路缘石、人行道、垫层和道路标线"
           "（中心黄线、车道线、停止线、人行横道、导向箭头），可选沿路布置路灯/行道树。\n"
           "也能把一圈闭合轮廓线直接生成道路（外侧自动加非机动车道、路缘石、人行道），"
           "或在平面上单独放人行横道、禁停网格、导向箭头。一个事务，Ctrl+Z 可撤销；再次编辑会替换上次生成的道路。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。长度单位：米；点是 (x, y) 元组。
# ============================================================
import math

EPS = 1e-9

# 道路预设：名称 -> (车行道宽, 每侧人行道宽, 常规路口转弯半径)
PRESETS = [
    ("建筑内部道路", 4.0, 0.0, 3.0),
    ("小区道路", 6.0, 1.5, 6.0),
    ("园区道路", 8.0, 2.0, 9.0),
]
# 路口效果：名称 -> 相对预设半径的倍数（None = 用自定义半径）
CORNER_STYLES = [("常规", 1.0), ("紧凑", 0.6), ("舒展", 1.5), ("自定义", None)]
CURB_W = 0.15          # 路缘石宽
LANE_W = 3.5           # 单车道参考宽


def v_sub(a, b):
    return (a[0] - b[0], a[1] - b[1])


def v_add(a, b):
    return (a[0] + b[0], a[1] + b[1])


def v_mul(a, k):
    return (a[0] * k, a[1] * k)


def v_len(a):
    return math.hypot(a[0], a[1])


def v_unit(a):
    n = v_len(a)
    if n < EPS:
        return (0.0, 0.0)
    return (a[0] / n, a[1] / n)


def v_left(d):
    """方向 d 的左法向。"""
    return (-d[1], d[0])


def v_cross(a, b):
    return a[0] * b[1] - a[1] * b[0]


def v_dot(a, b):
    return a[0] * b[0] + a[1] * b[1]


def dist(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def line_intersect(p, d, q, e):
    """直线 p+t·d 与 q+s·e 的交点；平行返回 None。"""
    den = v_cross(d, e)
    if abs(den) < 1e-12:
        return None
    t = v_cross(v_sub(q, p), e) / den
    return v_add(p, v_mul(d, t))


def seg_intersect(a, b, c, d, tol=1e-7):
    """线段 ab 与 cd 的交点参数 (t, s)（都在 [0,1] 内才算）；平行返回 None。"""
    r = v_sub(b, a)
    s = v_sub(d, c)
    den = v_cross(r, s)
    if abs(den) < 1e-12:
        return None
    qp = v_sub(c, a)
    t = v_cross(qp, s) / den
    u = v_cross(qp, r) / den
    if -tol <= t <= 1 + tol and -tol <= u <= 1 + tol:
        return (min(max(t, 0.0), 1.0), min(max(u, 0.0), 1.0))
    return None


def polygon_area(pts):
    """有向面积（逆时针为正）。"""
    s = 0.0
    n = len(pts)
    for i in range(n):
        x0, y0 = pts[i]
        x1, y1 = pts[(i + 1) % n]
        s += x0 * y1 - x1 * y0
    return s / 2.0


def point_in_polygon(p, poly):
    x, y = p
    inside = False
    n = len(poly)
    j = n - 1
    for i in range(n):
        xi, yi = poly[i]
        xj, yj = poly[j]
        if (yi > y) != (yj > y):
            xx = (xj - xi) * (y - yi) / (yj - yi) + xi
            if x < xx:
                inside = not inside
        j = i
    return inside


def arc_points(p0, pm, p1, n=8):
    """三点圆弧离散成点（含两端），用于面积、预览。"""
    ax, ay = p0
    bx, by = pm
    cx, cy = p1
    d = 2.0 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by))
    if abs(d) < 1e-12:
        return [p0, pm, p1]
    ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay) + (cx * cx + cy * cy) * (ay - by)) / d
    uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx) + (cx * cx + cy * cy) * (bx - ax)) / d
    r = math.hypot(ax - ux, ay - uy)
    a0 = math.atan2(ay - uy, ax - ux)
    am = math.atan2(by - uy, bx - ux)
    a1 = math.atan2(cy - uy, cx - ux)

    def norm(a):
        while a < 0:
            a += 2 * math.pi
        while a >= 2 * math.pi:
            a -= 2 * math.pi
        return a
    sm = norm(am - a0)
    s1 = norm(a1 - a0)
    sweep = s1 if sm <= s1 else s1 - 2 * math.pi
    return [(ux + r * math.cos(a0 + sweep * i / float(n)), uy + r * math.sin(a0 + sweep * i / float(n)))
            for i in range(n + 1)]


def tessellate_arc(center, radius, a0, a1, chord=2.0):
    """圆心+半径+起止角（弧度，逆时针从 a0 到 a1）离散成折线，弦长不超过 chord。"""
    sweep = a1 - a0
    n = max(2, int(math.ceil(abs(sweep) * radius / max(chord, 0.1))))
    return [(center[0] + radius * math.cos(a0 + sweep * i / float(n)),
             center[1] + radius * math.sin(a0 + sweep * i / float(n))) for i in range(n + 1)]


# ---------------- 路网：中心线 → 节点 + 边 ----------------
def build_network(polylines, tol=0.05):
    """polylines：中心线折线列表。端点相距 < tol 合并；线段相交（十字、丁字）处自动打断。
    返回 (nodes, edges)：nodes = [(x, y)]，edges = [(i, j, road_index)]（road_index 是原折线序号）。"""
    segs = []
    for ri, pl in enumerate(polylines):
        for k in range(len(pl) - 1):
            if dist(pl[k], pl[k + 1]) > tol:
                segs.append([pl[k], pl[k + 1], ri])
    # 每条线段上的打断参数
    cuts = [set([0.0, 1.0]) for _ in segs]
    for i in range(len(segs)):
        a, b, _ = segs[i]
        la = dist(a, b)
        for j in range(i + 1, len(segs)):
            c, d, _ = segs[j]
            lc = dist(c, d)
            r = seg_intersect(a, b, c, d, tol / max(min(la, lc), tol))
            if r is None:
                continue
            cuts[i].add(r[0])
            cuts[j].add(r[1])
    nodes = []

    def node_of(p):
        for k, q in enumerate(nodes):
            if dist(p, q) < tol:
                return k
        nodes.append(p)
        return len(nodes) - 1
    edges = []
    seen = set()
    for (a, b, ri), cs in zip(segs, cuts):
        ts = sorted(cs)
        pts = [v_add(a, v_mul(v_sub(b, a), t)) for t in ts]
        ids = [node_of(p) for p in pts]
        for k in range(len(ids) - 1):
            i, j = ids[k], ids[k + 1]
            if i == j:
                continue
            key = (min(i, j), max(i, j))
            if key in seen:
                continue
            seen.add(key)
            edges.append((i, j, ri))
    return nodes, edges


def adjacency(nodes, edges):
    """每个节点的邻居，按方向角逆时针排序：{i: [(j, angle, edge_index)]}。"""
    adj = dict((i, []) for i in range(len(nodes)))
    for k, (i, j, _) in enumerate(edges):
        di = v_sub(nodes[j], nodes[i])
        adj[i].append((j, math.atan2(di[1], di[0]), k))
        adj[j].append((i, math.atan2(-di[1], -di[0]), k))
    for i in adj:
        adj[i].sort(key=lambda t: t[1])
    return adj


def road_chains(nodes, edges):
    """把边串成「道路」：遇到度数≠2 的节点（路口/端头）就断开。
    返回 [ [节点序号...] ]。纯环（全是二度节点）也作为一条道路。"""
    adj = adjacency(nodes, edges)
    deg = dict((i, len(adj[i])) for i in adj)
    used = set()
    chains = []

    def walk(start, first_nb, first_ek):
        chain = [start, first_nb]
        used.add(first_ek)
        prev_ek = first_ek
        cur = first_nb
        while True:
            if deg[cur] != 2:
                break
            nxt = [t for t in adj[cur] if t[2] != prev_ek]
            if not nxt:
                break
            j, _, ek = nxt[0]
            if ek in used:
                break
            used.add(ek)
            chain.append(j)
            prev_ek = ek
            cur = j
        return chain
    starts = [i for i in adj if deg[i] != 2]
    for s in starts:
        for j, _, ek in adj[s]:
            if ek not in used:
                chains.append(walk(s, j, ek))
    for k, (i, j, _) in enumerate(edges):
        if k not in used:
            chains.append(walk(i, j, k))
    return chains


# ---------------- 外轮廓：带圆角的路网边界 ----------------
def _corner(v, a_dir, ha, b_dir, hb, radius, max_t, cap):
    """节点 v 处的转角。a_dir：来路方向（指向 v），b_dir：去路方向（离开 v）；ha、hb：两条路左侧偏移。
    返回 [('pt', p)] 或 [('arc', p0, pm, p1)] 片段（沿轮廓走向）。cap=True 表示断头（掉头）。"""
    la = v_add(v, v_mul(v_left(a_dir), ha))
    lb = v_add(v, v_mul(v_left(b_dir), hb))
    if cap:
        return [("pt", la), ("pt", lb)]
    cr = v_cross(a_dir, b_dir)
    dt = v_dot(a_dir, b_dir)
    if abs(cr) < 1e-6 and dt > 0:
        if abs(ha - hb) < 1e-6:
            return [("pt", la)]
        return [("pt", la), ("pt", lb)]
    p = line_intersect(la, a_dir, lb, b_dir)
    if p is None or dist(p, v) > 4.0 * max(ha, hb, 0.01) + radius:
        # 几乎共线但两边宽度不同：直接用台阶连接，避免交点跑到很远
        return [("pt", la), ("pt", lb)]
    if cr > 0:
        # 左转：凹角，倒圆角
        phi = math.atan2(cr, dt)          # 偏转角 0~π
        t = radius * math.tan(phi / 2.0)
        if t > max_t:
            t = max_t
            radius = t / math.tan(phi / 2.0) if phi > 1e-6 else radius
        if t < 0.02 or radius < 0.05:
            return [("pt", p)]
        t1 = v_sub(p, v_mul(a_dir, t))
        t2 = v_add(p, v_mul(b_dir, t))
        c = v_add(t1, v_mul(v_left(a_dir), radius))
        bis = v_unit(v_sub(p, c))
        m = v_add(c, v_mul(bis, radius))
        if dist(t1, t2) < 0.02:
            return [("pt", p)]
        return [("arc", t1, m, t2)]
    # 右转：凸角，尖角太长就切角
    h = max(ha, hb)
    if dist(p, v) > 4.0 * max(h, 0.01):
        return [("pt", la), ("pt", lb)]
    return [("pt", p)]


def outline_loops(nodes, edges, half_of_edge, radius_at, min_seg=0.01):
    """路网按每条边的左右半宽（half_of_edge(k) → 偏移米数）求外轮廓。
    radius_at(node) → 该路口的倒角半径。返回 [(outer, [holes])]，每个环是片段列表：
    ('line', p0, p1) / ('arc', p0, pm, p1)；外环逆时针、洞顺时针。"""
    adj = adjacency(nodes, edges)
    lens = [dist(nodes[i], nodes[j]) for i, j, _ in edges]
    used = set()
    loops = []
    for k0, (i0, j0, _) in enumerate(edges):
        for (u0, v0) in ((i0, j0), (j0, i0)):
            if (u0, v0) in used:
                continue
            pieces = []
            u, v, k = u0, v0, k0
            guard = 0
            while (u, v) not in used and guard < 100000:
                guard += 1
                used.add((u, v))
                nb = adj[v]
                idx = [n for n, t in enumerate(nb) if t[0] == u and t[2] == k][0]
                if len(nb) == 1:
                    w, _, kb = nb[0]
                    cap = True
                else:
                    w, _, kb = nb[(idx - 1) % len(nb)]     # 顺时针方向的下一条
                    cap = False
                a_dir = v_unit(v_sub(nodes[v], nodes[u]))
                b_dir = v_unit(v_sub(nodes[w], nodes[v]))
                max_t = 0.45 * min(lens[k], lens[kb])
                pieces.extend(_corner(nodes[v], a_dir, half_of_edge(k), b_dir, half_of_edge(kb),
                                      radius_at(v), max_t, cap))
                u, v, k = v, w, kb
            loops.append(_pieces_to_segments(pieces, min_seg))
    return _nest_loops([lp for lp in loops if len(lp) >= 2])


def _pieces_to_segments(pieces, min_seg):
    """把转角片段（点/圆弧）串成首尾相接的线段+圆弧。太短的直线段并掉。"""
    segs = []
    if not pieces:
        return segs
    # 起点：第一个片段的出口
    def entry(pc):
        return pc[1]

    def exit_(pc):
        return pc[1] if pc[0] == "pt" else pc[3]
    n = len(pieces)
    cur = exit_(pieces[0])
    order = pieces[1:] + pieces[:1]
    for pc in order:
        e = entry(pc)
        if dist(cur, e) >= min_seg:
            segs.append(("line", cur, e))
            start = e
        else:
            start = cur
        if pc[0] == "arc":
            segs.append(("arc", start, pc[2], pc[3]))
            cur = pc[3]
        else:
            cur = start
    # 闭合：最后一段终点要等于第一段起点
    if segs:
        first = segs[0][1]
        last = segs[-1]
        end = last[-1]
        if dist(end, first) > 1e-9:
            if dist(end, first) >= min_seg:
                segs.append(("line", end, first))
            else:
                segs[-1] = last[:-1] + (first,)
    return [s for s in segs if not (s[0] == "line" and dist(s[1], s[2]) < min_seg)]


def loop_points(loop, arc_n=8):
    pts = []
    for s in loop:
        if s[0] == "line":
            pts.append(s[1])
        else:
            pts.extend(arc_points(s[1], s[2], s[3], arc_n)[:-1])
    return pts


def reverse_loop(loop):
    out = []
    for s in reversed(loop):
        if s[0] == "line":
            out.append(("line", s[2], s[1]))
        else:
            out.append(("arc", s[3], s[2], s[1]))
    return out


def _nest_loops(loops):
    """顺时针环 = 外轮廓（沿左侧走，路面在右手边），逆时针 = 洞。统一成外环逆时针、洞顺时针，并把洞归到外环里。"""
    outers, holes = [], []
    for lp in loops:
        pts = loop_points(lp)
        a = polygon_area(pts)
        if abs(a) < 1e-6:
            continue
        if a < 0:
            outers.append([reverse_loop(lp), pts[::-1], [], -a])
        else:
            holes.append((reverse_loop(lp), pts))
    for h, hp in holes:
        probe = hp[0]
        best = None
        for o in outers:
            if point_in_polygon(probe, o[1]) and (best is None or o[3] < best[3]):
                best = o
        if best is not None:
            best[2].append(h)
    return [(o[0], o[2]) for o in outers]


# ---------------- 折线工具 ----------------
def polyline_length(pts):
    return sum(dist(pts[i], pts[i + 1]) for i in range(len(pts) - 1))


def point_at(pts, s):
    """折线上弧长 s 处的点和切向。"""
    acc = 0.0
    for i in range(len(pts) - 1):
        l = dist(pts[i], pts[i + 1])
        if acc + l >= s or i == len(pts) - 2:
            t = 0.0 if l < EPS else min(max((s - acc) / l, 0.0), 1.0)
            d = v_unit(v_sub(pts[i + 1], pts[i]))
            return v_add(pts[i], v_mul(v_sub(pts[i + 1], pts[i]), t)), d
        acc += l
    return pts[-1], (1.0, 0.0)


def sub_polyline(pts, s0, s1):
    """折线上 [s0, s1] 一段。"""
    if s1 <= s0:
        return []
    out = [point_at(pts, s0)[0]]
    acc = 0.0
    for i in range(len(pts) - 1):
        acc += dist(pts[i], pts[i + 1])
        if s0 < acc < s1:
            out.append(pts[i + 1])
    out.append(point_at(pts, s1)[0])
    return out


def offset_polyline(pts, d):
    """折线向左偏移 d（负数向右），转折处用角平分线（斜接）。"""
    n = len(pts)
    if n < 2:
        return list(pts)
    out = []
    for i in range(n):
        if i == 0:
            dd = v_unit(v_sub(pts[1], pts[0]))
            out.append(v_add(pts[0], v_mul(v_left(dd), d)))
        elif i == n - 1:
            dd = v_unit(v_sub(pts[-1], pts[-2]))
            out.append(v_add(pts[-1], v_mul(v_left(dd), d)))
        else:
            d0 = v_unit(v_sub(pts[i], pts[i - 1]))
            d1 = v_unit(v_sub(pts[i + 1], pts[i]))
            nb = v_unit(v_add(v_left(d0), v_left(d1)))
            c = v_dot(nb, v_left(d0))
            k = d / c if abs(c) > 0.2 else d
            out.append(v_add(pts[i], v_mul(nb, k)))
    return out


def strip_polygon(pts, w, off=0.0):
    """沿折线、中心偏移 off、宽 w 的条带多边形（逆时针）。"""
    left = offset_polyline(pts, off + w / 2.0)
    right = offset_polyline(pts, off - w / 2.0)
    poly = right + left[::-1]
    if polygon_area(poly) < 0:
        poly = poly[::-1]
    return poly


def dash_ranges(length, dash, gap, start=0.0):
    """虚线：[(s0, s1)]。"""
    out = []
    s = start
    while s < length - 1e-6:
        e = min(s + dash, length)
        if e - s > 0.3:
            out.append((s, e))
        s += dash + gap
    return out


def rect(center, d, along, across):
    """以 center 为中心、长边沿方向 d 的矩形（逆时针）。"""
    n = v_left(d)
    a = v_mul(d, along / 2.0)
    b = v_mul(n, across / 2.0)
    c = center
    return [v_sub(v_sub(c, a), b), v_sub(v_add(c, a), b), v_add(v_add(c, a), b), v_add(v_sub(c, a), b)]


def arrow_polygon(tip, d, length=6.0, head_len=1.8, head_w=0.6, shaft_w=0.15):
    """直行箭头（尖端在 tip，指向 d）。"""
    n = v_left(d)
    base = v_sub(tip, v_mul(d, length))
    neck = v_sub(tip, v_mul(d, head_len))
    pts = [tip,
           v_add(neck, v_mul(n, head_w / 2.0)),
           v_add(neck, v_mul(n, shaft_w / 2.0)),
           v_add(base, v_mul(n, shaft_w / 2.0)),
           v_sub(base, v_mul(n, shaft_w / 2.0)),
           v_sub(neck, v_mul(n, shaft_w / 2.0)),
           v_sub(neck, v_mul(n, head_w / 2.0))]
    if polygon_area(pts) < 0:
        pts = pts[::-1]
    return pts


def lanes_per_side(w):
    return max(1, int(round(w / 2.0 / LANE_W)))


def zebra(center, d, road_w, length=5.0, stripe=0.45, gap=0.6, margin=0.3):
    """人行横道：条纹平行于行车方向 d，沿横向排满车行道宽。返回多边形列表。"""
    n = v_left(d)
    usable = road_w - 2 * margin
    k = int((usable + gap) / (stripe + gap))
    if k < 1:
        return []
    total = k * stripe + (k - 1) * gap
    out = []
    for i in range(k):
        off = -total / 2.0 + stripe / 2.0 + i * (stripe + gap)
        out.append(rect(v_add(center, v_mul(n, off)), d, length, stripe))
    return out


def box_junction(p0, p1, line_w=0.15, step=1.5):
    """禁停网格：对角两点给出的矩形框 + 交叉斜线（每条线是细长矩形）。"""
    x0, x1 = min(p0[0], p1[0]), max(p0[0], p1[0])
    y0, y1 = min(p0[1], p1[1]), max(p0[1], p1[1])
    polys = []
    corners = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    for i in range(4):
        a, b = corners[i], corners[(i + 1) % 4]
        d = v_unit(v_sub(b, a))
        polys.append(rect(v_mul(v_add(a, b), 0.5), d, dist(a, b) + line_w, line_w))
    wdt, hgt = x1 - x0, y1 - y0
    for sgn in (1, -1):
        c = -hgt
        while c < wdt:
            # 直线 x - sgn*y = const 与矩形的交线段
            pts = []
            for (xa, ya, xb, yb) in ((x0, y0, x1, y0), (x1, y0, x1, y1), (x1, y1, x0, y1), (x0, y1, x0, y0)):
                r = None
                if sgn > 0:
                    # 线：(x - x0) - (y - y0) = c
                    f = lambda x, y: (x - x0) - (y - y0) - c
                else:
                    f = lambda x, y: (x - x0) + (y - y1) - c
                fa, fb = f(xa, ya), f(xb, yb)
                if (fa <= 0 <= fb) or (fb <= 0 <= fa):
                    if abs(fb - fa) > 1e-12:
                        t = fa / (fa - fb)
                        r = (xa + (xb - xa) * t, ya + (yb - ya) * t)
                if r is not None and all(dist(r, q) > 1e-6 for q in pts):
                    pts.append(r)
            if len(pts) >= 2 and dist(pts[0], pts[1]) > 0.3:
                a, b = pts[0], pts[1]
                polys.append(rect(v_mul(v_add(a, b), 0.5), v_unit(v_sub(b, a)), dist(a, b), line_w))
            c += step
    return polys


# ---------------- 道路方案：参数 → 各图层几何 ----------------
def default_params():
    return {
        "preset": 2, "width": 8.0, "lock": True, "curb": True, "walk": True, "walk_w": 2.0,
        "corner": 0, "radius": 3.0, "base": True, "base_t": 0.25, "pave_t": 0.20, "curb_h": 0.15,
        "marks": True, "m_center": True, "m_edge": True, "m_lane": True, "m_stop": True,
        "m_zebra": True, "m_arrow": True, "arrow_gap": 19.1, "lights": False, "light_gap": 20.0,
        "light_off": 0.75, "light_side": 0, "trees": False, "tree_gap": 6.0, "tree_off": 0.75,
        "tree_side": 0, "delete_lines": False, "elev": 0.0,
    }


def corner_radius(p):
    preset_r = PRESETS[p["preset"]][3] if 0 <= p["preset"] < len(PRESETS) else 6.0
    k = CORNER_STYLES[p["corner"]][1] if 0 <= p["corner"] < len(CORNER_STYLES) else 1.0
    return float(p["radius"]) if k is None else preset_r * k


def total_width(p, w=None):
    w = p["width"] if w is None else w
    curb = CURB_W if p.get("curb") else 0.0
    walk = p["walk_w"] if p.get("walk") else 0.0
    return w + 2 * curb + 2 * walk


def chain_index(edges, chains):
    """每条边属于第几条道路。"""
    key = {}
    for ci, ch in enumerate(chains):
        for a, b in zip(ch, ch[1:]):
            key[(min(a, b), max(a, b))] = ci
    return [key.get((min(i, j), max(i, j)), 0) for i, j, _ in edges]


def road_list(polylines, tol=0.05):
    """对话框里的道路列表：[(路网序号, 道路序号, 长度)]，顺序与 plan_road 的 widths 一致。"""
    nodes, edges = build_network(polylines, tol)
    if not edges:
        return []
    chains = road_chains(nodes, edges)
    parent = list(range(len(nodes)))

    def f(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x
    for i, j, _ in edges:
        parent[f(i)] = f(j)
    net_ids = {}
    out = []
    for ch in chains:
        r = f(ch[0])
        if r not in net_ids:
            net_ids[r] = len(net_ids) + 1
        out.append((net_ids[r], polyline_length([nodes[i] for i in ch])))
    counter = {}
    res = []
    for net, L in out:
        counter[net] = counter.get(net, 0) + 1
        res.append((net, counter[net], L))
    return res


def plan_road(polylines, widths, p, tol=0.05):
    """中心线 + 每条道路（road_list 的顺序）的车行道宽 → 各层轮廓和标线。
    返回 dict：nodes/edges/chains、layers = {'carriage': loops, 'curb': loops, 'walk': loops}、
    marks = [(颜色 'white'/'yellow', 多边形)]、lights/trees = [(点, 朝向)]、stats。"""
    nodes, edges = build_network(polylines, tol)
    if not edges:
        return None
    adj = adjacency(nodes, edges)
    chains = road_chains(nodes, edges)
    chain_of = chain_index(edges, chains)
    road_w = lambda k: float(widths[chain_of[k]]) if chain_of[k] < len(widths) else float(p["width"])
    r0 = corner_radius(p)
    curb = CURB_W if p.get("curb") else 0.0
    walk = float(p["walk_w"]) if p.get("walk") else 0.0
    rad = lambda n: r0 if len(adj[n]) >= 3 else r0
    layers = {"carriage": outline_loops(nodes, edges, lambda k: road_w(k) / 2.0, rad)}
    if curb > 0:
        layers["curb"] = outline_loops(nodes, edges, lambda k: road_w(k) / 2.0 + curb,
                                       lambda n: max(r0 - curb, 0.3))
    if walk > 0:
        layers["walk"] = outline_loops(nodes, edges, lambda k: road_w(k) / 2.0 + curb + walk,
                                       lambda n: max(r0 - curb - walk, 0.3))
    marks = []
    lights, trees = [], []
    junctions = 0
    for n in adj:
        if len(adj[n]) >= 3:
            junctions += 1
    zebra_len = 5.0
    for ch in chains:
        pts = [nodes[i] for i in ch]
        L = polyline_length(pts)
        if L < 1.0:
            continue
        # 这条道路的宽（取第一条边）
        k_first = [t[2] for t in adj[ch[0]] if t[0] == ch[1]][0]
        w = road_w(k_first)
        n_side = lanes_per_side(w)

        def clear_at(node):
            if len(adj[node]) >= 3:
                other = max([road_w(t[2]) for t in adj[node]])
                return other / 2.0 + curb + walk * 0.0 + r0 + 0.5
            if len(adj[node]) == 1:
                return 0.5
            return 0.0
        c0 = clear_at(ch[0])
        c1 = clear_at(ch[-1])
        j0 = len(adj[ch[0]]) >= 3
        j1 = len(adj[ch[-1]]) >= 3
        z0 = zebra_len + 1.0 if (p.get("m_zebra") and j0) else 0.0
        z1 = zebra_len + 1.0 if (p.get("m_zebra") and j1) else 0.0
        s_a, s_b = c0 + z0, L - c1 - z1
        if p.get("marks") and s_b - s_a > 1.0:
            seg = sub_polyline(pts, s_a, s_b)
            sl = polyline_length(seg)
            if p.get("m_center"):
                if n_side == 1:
                    for a, b in dash_ranges(sl, 4.0, 6.0):
                        marks.append(("yellow", strip_polygon(sub_polyline(seg, a, b), 0.15)))
                else:
                    marks.append(("yellow", strip_polygon(seg, 0.15, 0.15)))
                    marks.append(("yellow", strip_polygon(seg, 0.15, -0.15)))
            if p.get("m_edge") and w >= 5.0:
                for sgn in (1, -1):
                    marks.append(("white", strip_polygon(seg, 0.15, sgn * (w / 2.0 - 0.25))))
            if p.get("m_lane") and n_side >= 2:
                lw = w / 2.0 / n_side
                for sgn in (1, -1):
                    for k in range(1, n_side):
                        for a, b in dash_ranges(sl, 4.0, 6.0):
                            marks.append(("white", strip_polygon(sub_polyline(seg, a, b), 0.15, sgn * k * lw)))
        # 路口端：人行横道、停止线、导向箭头（右侧通行：驶向路口的是道路右半幅）
        for at_start, jn, cl in ((True, j0, c0), (False, j1, c1)):
            if not (p.get("marks") and jn):
                continue
            avail = (L - c0 - c1) / 2.0          # 这一端能用的长度（另一半留给对端）
            if avail < zebra_len + 1.5:
                continue
            if at_start:
                pz, dz = point_at(pts, cl + zebra_len / 2.0)
                d_in = v_mul(dz, -1.0)          # 驶向路口的方向
            else:
                pz, dz = point_at(pts, L - cl - zebra_len / 2.0)
                d_in = dz
            if p.get("m_zebra"):
                for poly in zebra(pz, dz, w, zebra_len):
                    marks.append(("white", poly))
            right = v_mul(v_left(d_in), -1.0)
            stop_c = v_sub(pz, v_mul(d_in, zebra_len / 2.0 + 1.0 + 0.15))
            if p.get("m_stop"):
                marks.append(("white", rect(v_add(stop_c, v_mul(right, w / 4.0)), right, w / 2.0 - 0.3, 0.3)))
            if p.get("m_arrow"):
                lw = w / 2.0 / n_side
                gap = max(float(p.get("arrow_gap", 19.1)), 8.0)
                d0 = zebra_len / 2.0 + 1.0 + 3.0
                k = 0
                while zebra_len / 2.0 + d0 + k * gap + 6.0 <= min(100.0, avail):
                    tip_s = d0 + k * gap
                    if at_start:
                        tp, td = point_at(pts, cl + zebra_len / 2.0 + tip_s)
                        din = v_mul(td, -1.0)
                    else:
                        tp, td = point_at(pts, L - cl - zebra_len / 2.0 - tip_s)
                        din = td
                    rr = v_mul(v_left(din), -1.0)
                    for ln in range(n_side):
                        c = v_add(tp, v_mul(rr, lw * (ln + 0.5)))
                        marks.append(("white", arrow_polygon(c, din)))
                    k += 1
        # 路灯 / 行道树：在人行道里，距路缘石外缘 off
        for kind, on, gap_key, off_key, side_key, out in (
                ("light", p.get("lights"), "light_gap", "light_off", "light_side", lights),
                ("tree", p.get("trees"), "tree_gap", "tree_off", "tree_side", trees)):
            if not on:
                continue
            gap = max(float(p[gap_key]), 2.0)
            off = w / 2.0 + curb + float(p[off_key])
            side = int(p.get(side_key, 0))
            s = c0 + gap / 2.0
            while s < L - c1:
                pt, d = point_at(pts, s)
                for sgn in ((1, -1) if side == 0 else ((1,) if side == 1 else (-1,))):
                    q = v_add(pt, v_mul(v_left(d), sgn * off))
                    out.append((q, v_mul(v_left(d), -sgn)))
                s += gap
    stats = {"roads": len(chains), "junctions": junctions, "nodes": len(nodes),
             "networks": _count_components(len(nodes), edges)}
    return {"nodes": nodes, "edges": edges, "chains": chains, "layers": layers, "marks": marks,
            "lights": lights, "trees": trees, "stats": stats}


def _count_components(n, edges):
    parent = list(range(n))

    def f(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]
            x = parent[x]
        return x
    for i, j, _ in edges:
        parent[f(i)] = f(j)
    used = set()
    for i, j, _ in edges:
        used.add(f(i))
    return len(used)


def loops_bbox(loops_list):
    xs, ys = [], []
    for outer, holes in loops_list:
        for p in loop_points(outer, 4):
            xs.append(p[0])
            ys.append(p[1])
    if not xs:
        return None
    return (min(xs), min(ys), max(xs), max(ys))


def order_curves(ends, tol=0.01):
    """闭合轮廓：把若干曲线（起点, 终点）首尾相接排序。
    返回 (closed_groups, open_groups)，每组 [(曲线序号, 是否反向)]。"""
    left = set(range(len(ends)))
    closed, opened = [], []
    while left:
        i = min(left)
        left.discard(i)
        grp = [(i, False)]
        head, tail = ends[i][0], ends[i][1]
        grew = True
        while grew and dist(head, tail) > tol:
            grew = False
            for j in sorted(left):
                a, b = ends[j]
                if dist(tail, a) <= tol:
                    grp.append((j, False))
                    tail = b
                elif dist(tail, b) <= tol:
                    grp.append((j, True))
                    tail = a
                elif dist(head, b) <= tol:
                    grp.insert(0, (j, False))
                    head = a
                elif dist(head, a) <= tol:
                    grp.insert(0, (j, True))
                    head = b
                else:
                    continue
                left.discard(j)
                grew = True
                break
        if dist(head, tail) <= tol and (len(grp) > 1 or dist(ends[i][0], ends[i][1]) <= tol):
            closed.append(grp)
        else:
            opened.append(grp)
    return closed, opened


def thin_polyline(pts, step=1.0):
    """曲线离散点抽稀：相邻点间距至少 step（保留首尾）。"""
    if len(pts) <= 2:
        return list(pts)
    out = [pts[0]]
    for q in pts[1:-1]:
        if dist(out[-1], q) >= step:
            out.append(q)
    if dist(out[-1], pts[-1]) < step * 0.3 and len(out) > 1:
        out[-1] = pts[-1]
    else:
        out.append(pts[-1])
    return out


# ============================================================
# Revit
# ============================================================
import os
import json
import time
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms, script

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py

TITLE = "道路生成"
TAG = "THL_ROAD"
FT = 1.0 / 0.3048            # 米 → 英尺
MODES = ["中心线生成道路（带路口）", "闭合轮廓生成道路", "放置道路标线（人行横道 / 禁停网格 / 箭头）"]
MAT_DEFS = [("pave", "THL道路-沥青路面", (45, 45, 48)), ("curb", "THL道路-路缘石", (205, 205, 200)),
            ("walk", "THL道路-人行道", (150, 150, 145)), ("base", "THL道路-水泥稳定碎石垫层", (175, 160, 130)),
            ("bike", "THL道路-非机动车道", (150, 60, 55)), ("white", "THL道路-白色标线", (245, 245, 245)),
            ("yellow", "THL道路-黄色标线", (240, 190, 0))]


# ---------------- 通用小工具 ----------------
def xyz(p, z):
    return DB.XYZ(p[0] * FT, p[1] * FT, z)


def data_path(doc):
    try:
        return script.get_document_data_file("road-builder", "json")
    except Exception:
        return os.path.join(os.environ.get("APPDATA", "."), "Tianheluo", "data", "road-builder.json")


def load_store(doc):
    try:
        with open(data_path(doc), "rb") as f:
            return json.loads(f.read().decode("utf-8"))
    except Exception:
        return {}


def save_store(doc, data):
    p = data_path(doc)
    try:
        d = os.path.dirname(p)
        if d and not os.path.isdir(d):
            os.makedirs(d)
        with open(p, "wb") as f:
            f.write(json.dumps(data, ensure_ascii=False).encode("utf-8"))
    except Exception as ex:
        print("保存道路参数失败：%s" % ex)


def last_params(doc):
    st = load_store(doc)
    p = default_params()
    p.update(st.get("_last", {}))
    return p


def work_level(doc):
    v = doc.ActiveView
    lv = getattr(v, "GenLevel", None)
    if lv is not None:
        return lv
    levels = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: abs(l.Elevation))
    return levels[0] if levels else None


def get_material(doc, key, cache):
    if key in cache:
        return cache[key]
    name, rgb = None, None
    for k, n, c in MAT_DEFS:
        if k == key:
            name, rgb = n, c
    mid = DB.ElementId.InvalidElementId
    for m in DB.FilteredElementCollector(doc).OfClass(DB.Material):
        if m.Name == name:
            mid = m.Id
            break
    if mid == DB.ElementId.InvalidElementId:
        try:
            mid = DB.Material.Create(doc, name)
            m = doc.GetElement(mid)
            m.Color = DB.Color(rgb[0], rgb[1], rgb[2])
        except Exception:
            mid = DB.ElementId.InvalidElementId
    cache[key] = mid
    return mid


def road_category(doc):
    for nm in ("OST_Roads", "OST_Site", "OST_GenericModel"):
        bic = thl_bic_by_name(nm)
        if bic is None:
            continue
        cid = thl_make_eid(bic)
        try:
            if DB.DirectShape.IsValidCategoryId(cid, doc):
                return cid
        except Exception:
            pass
    return thl_make_eid(DB.BuiltInCategory.OST_GenericModel)


def curve_loop(segs, z):
    cl = DB.CurveLoop()
    for s in segs:
        if s[0] == "line":
            cl.Append(DB.Line.CreateBound(xyz(s[1], z), xyz(s[2], z)))
        else:
            cl.Append(DB.Arc.Create(xyz(s[1], z), xyz(s[3], z), xyz(s[2], z)))
    return cl


def poly_loop(pts, z):
    cl = DB.CurveLoop()
    n = len(pts)
    for i in range(n):
        cl.Append(DB.Line.CreateBound(xyz(pts[i], z), xyz(pts[(i + 1) % n], z)))
    return cl


def extrude(loops, z0, z1, mat):
    opt = DB.SolidOptions(mat, DB.ElementId.InvalidElementId)
    return DB.GeometryCreationUtilities.CreateExtrusionGeometry(List[DB.CurveLoop](loops), DB.XYZ.BasisZ,
                                                                 (z1 - z0), opt)


def layer_solids(loops_list, z0, z1, mat):
    """[(outer, holes)] → 实体列表（z0~z1，英尺）。"""
    out = []
    for outer, holes in loops_list:
        cls = [curve_loop(outer, z0)] + [curve_loop(h, z0) for h in holes]
        out.append(extrude(cls, z0, z1, mat))
    return out


def subtract(solids, cutters):
    out = []
    for s in solids:
        r = s
        for c in cutters:
            try:
                r = DB.BooleanOperationsUtils.ExecuteBooleanOperation(r, c, DB.BooleanOperationsType.Difference)
            except Exception:
                pass
        if r is not None and r.Volume > 1e-9:
            out.append(r)
    return out


def make_shape(doc, cat, solids, name, gid):
    if not solids:
        return None
    ds = DB.DirectShape.CreateElement(doc, cat)
    ds.ApplicationId = "Tianheluo"
    ds.ApplicationDataId = "%s|%s" % (TAG, gid)
    ds.SetShape(List[DB.GeometryObject](solids))
    if hasattr(ds, "SetName"):
        try:
            ds.SetName(name)
        except Exception:
            pass
    cm = ds.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
    if cm is not None and not cm.IsReadOnly:
        cm.Set("天河落道路生成：%s" % name)
    return ds


def delete_group(doc, gid):
    ids = []
    key = "%s|%s" % (TAG, gid)
    for e in DB.FilteredElementCollector(doc).OfClass(DB.DirectShape):
        if (e.ApplicationDataId or "") == key:
            ids.append(e.Id)
    for e in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance):
        cm = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
        if cm is not None and (cm.AsString() or "") == key:
            ids.append(e.Id)
    if ids:
        doc.Delete(List[DB.ElementId](ids))
    return len(ids)


class CurveFilter(UI.Selection.ISelectionFilter):
    def AllowElement(self, e):
        return isinstance(e, DB.CurveElement)

    def AllowReference(self, r, p):
        return False


class RoadFilter(UI.Selection.ISelectionFilter):
    def AllowElement(self, e):
        return isinstance(e, DB.DirectShape) and (e.ApplicationDataId or "").startswith(TAG + "|")

    def AllowReference(self, r, p):
        return False


def pick_curves(uidoc, prompt):
    doc = uidoc.Document
    pre = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    pre = [e for e in pre if isinstance(e, DB.CurveElement)]
    if pre:
        uidoc.Selection.SetElementIds(List[DB.ElementId]())
        return pre
    try:
        refs = uidoc.Selection.PickObjects(UI.Selection.ObjectType.Element, CurveFilter(), prompt)
    except Exception:
        return []
    return [doc.GetElement(r.ElementId) for r in refs]


def curves_to_polylines(elems):
    """模型线/详图线 → 折线（米）。圆弧、样条按约 1 m 离散。"""
    out = []
    for e in elems:
        c = e.GeometryCurve
        if c is None:
            continue
        if isinstance(c, DB.Line):
            pts = [c.GetEndPoint(0), c.GetEndPoint(1)]
        else:
            pts = list(c.Tessellate())
        pl = [(p.X / FT, p.Y / FT) for p in pts]
        out.append(thin_polyline(pl, 1.0))
    return out


# ---------------- 对话框：中心线生成道路 ----------------
class Preview(WF.Panel):
    def __init__(self):
        self.SetStyle(WF.ControlStyles.AllPaintingInWmPaint | WF.ControlStyles.UserPaint |
                      WF.ControlStyles.OptimizedDoubleBuffer, True)
        self.plan = None
        self.zoom = 1.0
        self.BackColor = SD.Color.FromArgb(244, 245, 248)
        self.Paint += self.on_paint
        self.MouseWheel += self.on_wheel
        self.MouseEnter += lambda s, e: self.Focus()

    def on_wheel(self, s, e):
        self.zoom = max(0.3, min(20.0, self.zoom * (1.2 if e.Delta > 0 else 1 / 1.2)))
        self.Invalidate()

    def on_paint(self, s, e):
        g = e.Graphics
        g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias
        g.DrawString("平面预览 · 蓝色箭头显示方向 · 滚轮缩放", self.Font, SD.Brushes.DimGray, 6.0, 4.0)
        pl = self.plan
        if pl is None:
            g.DrawString("先点「选择中心线」，在平面里选几条模型线（直线、圆弧都行）。", self.Font, SD.Brushes.Gray, 20.0, 40.0)
            return
        key = "walk" if "walk" in pl["layers"] else ("curb" if "curb" in pl["layers"] else "carriage")
        bb = loops_bbox(pl["layers"][key])
        if bb is None:
            return
        W, H = float(self.Width - 30), float(self.Height - 40)
        sc = min(W / max(bb[2] - bb[0], 1.0), H / max(bb[3] - bb[1], 1.0)) * self.zoom
        cx, cy = (bb[0] + bb[2]) / 2.0, (bb[1] + bb[3]) / 2.0

        def T(p):
            return SD.PointF(float(self.Width / 2.0 + (p[0] - cx) * sc), float(self.Height / 2.0 + 10 - (p[1] - cy) * sc))

        def fill(loops, color, hole_color):
            br = SD.SolidBrush(color)
            hb = SD.SolidBrush(hole_color)
            for outer, holes in loops:
                pts = [T(q) for q in loop_points(outer, 6)]
                if len(pts) >= 3:
                    g.FillPolygon(br, System.Array[SD.PointF](pts))
                for h in holes:
                    hp = [T(q) for q in loop_points(h, 6)]
                    if len(hp) >= 3:
                        g.FillPolygon(hb, System.Array[SD.PointF](hp))
        bg = self.BackColor
        if "walk" in pl["layers"]:
            fill(pl["layers"]["walk"], SD.Color.FromArgb(160, 160, 155), bg)
        if "curb" in pl["layers"]:
            fill(pl["layers"]["curb"], SD.Color.FromArgb(225, 225, 220), SD.Color.FromArgb(160, 160, 155) if "walk" in pl["layers"] else bg)
        fill(pl["layers"]["carriage"], SD.Color.FromArgb(50, 50, 52), SD.Color.FromArgb(225, 225, 220))
        wb = SD.SolidBrush(SD.Color.White)
        yb = SD.SolidBrush(SD.Color.FromArgb(245, 190, 0))
        for col, poly in pl["marks"]:
            pts = [T(q) for q in poly]
            if len(pts) >= 3:
                g.FillPolygon(yb if col == "yellow" else wb, System.Array[SD.PointF](pts))
        pen = SD.Pen(SD.Color.FromArgb(0, 150, 230), 1.5)
        nodes = pl["nodes"]
        for ch in pl["chains"]:
            pts = [nodes[i] for i in ch]
            L = polyline_length(pts)
            mid, d = point_at(pts, L / 2.0)
            a = T(v_sub(mid, v_mul(d, 2.0 / max(sc, 0.01) * 6)))
            b = T(v_add(mid, v_mul(d, 2.0 / max(sc, 0.01) * 6)))
            g.DrawLine(pen, a, b)
            tip = T(v_add(mid, v_mul(d, 2.0 / max(sc, 0.01) * 6)))
            n = v_left(d)
            h1 = T(v_add(v_add(mid, v_mul(d, 2.0 / max(sc, 0.01) * 3)), v_mul(n, 2.0 / max(sc, 0.01) * 2)))
            h2 = T(v_sub(v_add(mid, v_mul(d, 2.0 / max(sc, 0.01) * 3)), v_mul(n, 2.0 / max(sc, 0.01) * 2)))
            g.DrawLine(pen, tip, h1)
            g.DrawLine(pen, tip, h2)
        for q, _ in pl["lights"]:
            t = T(q)
            g.FillEllipse(SD.Brushes.DeepSkyBlue, t.X - 3, t.Y - 3, 6.0, 6.0)
        for q, _ in pl["trees"]:
            t = T(q)
            g.FillEllipse(SD.Brushes.ForestGreen, t.X - 4, t.Y - 4, 8.0, 8.0)


class Section(WF.Panel):
    def __init__(self):
        self.SetStyle(WF.ControlStyles.AllPaintingInWmPaint | WF.ControlStyles.UserPaint |
                      WF.ControlStyles.OptimizedDoubleBuffer, True)
        self.p = None
        self.BackColor = SD.Color.White
        self.Paint += self.on_paint

    def on_paint(self, s, e):
        p = self.p
        if p is None:
            return
        g = e.Graphics
        w = float(p["width"])
        curb = CURB_W if p["curb"] else 0.0
        walk = float(p["walk_w"]) if p["walk"] else 0.0
        tot = total_width(p)
        g.DrawString("对称断面 · 总占宽 %.1f m" % tot, self.Font, SD.Brushes.Black, 6.0, 4.0)
        W = float(self.Width - 20)
        sc = W / max(tot, 0.1)
        y0 = 60.0
        x = 10.0
        dark = SD.SolidBrush(SD.Color.FromArgb(45, 45, 48))
        light = SD.SolidBrush(SD.Color.FromArgb(170, 170, 165))
        cb = SD.SolidBrush(SD.Color.FromArgb(215, 215, 210))
        base = SD.SolidBrush(SD.Color.FromArgb(205, 190, 160))
        rise = 8.0
        parts = []
        if walk > 0:
            parts.append(("walk", walk))
        if curb > 0:
            parts.append(("curb", curb))
        parts.append(("pave", w))
        if curb > 0:
            parts.append(("curb", curb))
        if walk > 0:
            parts.append(("walk", walk))
        for kind, wd in parts:
            ww = float(wd * sc)
            if kind == "pave":
                g.FillRectangle(dark, x, y0 + rise, ww, 6.0)
                g.DrawString("车行道 %g m" % w, self.Font, SD.Brushes.Black, x + ww / 2 - 30, y0 - 24)
            elif kind == "walk":
                g.FillRectangle(light, x, y0, ww, rise + 6.0)
                g.DrawString("人行道 %g m" % walk, self.Font, SD.Brushes.Black, x + 2, y0 - 24)
            else:
                g.FillRectangle(cb, x, y0 - 2, max(ww, 3.0), rise + 8.0)
                g.DrawString("路缘 %.2f" % curb, self.Font, SD.Brushes.Gray, x - 10, y0 - 40)
            x += ww
        if p["base"]:
            g.FillRectangle(base, 10.0, y0 + rise + 6.0, float(tot * sc), 14.0)
            g.DrawString("水泥稳定碎石垫层 · 底面齐平 · 最小厚 %.2f m" % float(p["base_t"]), self.Font,
                         SD.Brushes.Gray, 30.0, y0 + rise + 28.0)


def num(parent, val, lo, hi, x, y, w=110, dec=3, inc=0.5):
    n = WF.NumericUpDown()
    n.DecimalPlaces = dec
    n.Minimum = System.Decimal(lo)
    n.Maximum = System.Decimal(hi)
    n.Increment = System.Decimal(inc)
    n.Value = System.Decimal(min(max(float(val), lo), hi))
    n.Location = SD.Point(x, y)
    n.Size = SD.Size(w, 24)
    parent.Controls.Add(n)
    return n


def lbl(parent, text, x, y, w=220, bold=False):
    l = WF.Label()
    l.Text = text
    l.Location = SD.Point(x, y + 3)
    l.Size = SD.Size(w, 20)
    if bold:
        l.Font = SD.Font(parent.Font, SD.FontStyle.Bold)
    parent.Controls.Add(l)
    return l


def chk(parent, text, val, x, y, w=200):
    c = WF.CheckBox()
    c.Text = text
    c.Checked = bool(val)
    c.Location = SD.Point(x, y)
    c.Size = SD.Size(w, 22)
    parent.Controls.Add(c)
    return c


class RoadDialog(object):
    def __init__(self, polylines, widths, p, title_extra=""):
        self.polylines = polylines
        self.p = dict(p)
        self.widths = list(widths)
        self.action = None
        self._busy = False
        f = WF.Form()
        self.f = f
        f.Text = "创建道路 - 中心线编辑与预览" + title_extra
        f.Font = SD.Font("Microsoft YaHei UI", 9.0)
        f.StartPosition = WF.FormStartPosition.CenterScreen
        f.ClientSize = SD.Size(1120, 720)
        f.MinimumSize = SD.Size(900, 600)
        left = WF.Panel()
        left.Location = SD.Point(8, 8)
        left.Size = SD.Size(430, 600)
        left.AutoScroll = True
        left.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Bottom | WF.AnchorStyles.Left
        f.Controls.Add(left)
        y = 4
        b = WF.Button()
        b.Text = "选择中心线"
        b.Location = SD.Point(4, y)
        b.Size = SD.Size(180, 30)
        b.Click += lambda s, e: self.close("pick")
        left.Controls.Add(b)
        b = WF.Button()
        b.Text = "选择已有道路"
        b.Location = SD.Point(194, y)
        b.Size = SD.Size(180, 30)
        b.Click += lambda s, e: self.close("existing")
        left.Controls.Add(b)
        y += 40
        lbl(left, "道路预设（单选）", 4, y)
        y += 24
        self.rb = []
        for i, (nm, _, _, _) in enumerate(PRESETS):
            r = WF.RadioButton()
            r.Text = nm
            r.Location = SD.Point(4 + i * 128, y)
            r.Size = SD.Size(124, 22)
            r.Checked = (i == p["preset"])
            r.CheckedChanged += self.on_preset
            left.Controls.Add(r)
            self.rb.append(r)
        y += 32
        lbl(left, "车行道宽度（m）", 4, y)
        self.n_w = num(left, p["width"], 2.0, 60.0, 250, y, 120, 3, 0.5)
        self.n_w.ValueChanged += self.on_width
        y += 30
        self.l_tot = lbl(left, "", 4, y, 380, True)
        y += 26
        self.c_lock = chk(left, "锁定同宽（所有道路一起改）", p["lock"], 4, y, 300)
        y += 26
        g = WF.DataGridView()
        g.Location = SD.Point(4, y)
        g.Size = SD.Size(380, 120)
        g.AllowUserToAddRows = False
        g.AllowUserToDeleteRows = False
        g.RowHeadersVisible = False
        g.SelectionMode = WF.DataGridViewSelectionMode.FullRowSelect
        g.AutoSizeColumnsMode = WF.DataGridViewAutoSizeColumnsMode.Fill
        g.Columns.Add("road", "关联道路")
        g.Columns.Add("w", "车行道宽度（m）")
        g.Columns.Add("len", "长度（m）")
        g.Columns[0].ReadOnly = True
        g.Columns[2].ReadOnly = True
        g.CellEndEdit += self.on_cell
        left.Controls.Add(g)
        self.grid = g
        y += 128
        self.c_curb = chk(left, "生成两侧路缘石", p["curb"], 4, y)
        y += 24
        self.c_walk = chk(left, "生成两侧人行道", p["walk"], 4, y)
        y += 28
        lbl(left, "每侧人行道（m）", 4, y)
        self.n_walk = num(left, p["walk_w"], 0.5, 10.0, 250, y, 120, 3, 0.25)
        y += 30
        lbl(left, "全局路口效果", 4, y)
        self.cb_corner = WF.ComboBox()
        self.cb_corner.DropDownStyle = WF.ComboBoxStyle.DropDownList
        for nm, _ in CORNER_STYLES:
            self.cb_corner.Items.Add(nm)
        self.cb_corner.SelectedIndex = p["corner"]
        self.cb_corner.Location = SD.Point(250, y)
        self.cb_corner.Size = SD.Size(120, 24)
        left.Controls.Add(self.cb_corner)
        y += 30
        lbl(left, "自定义路缘半径（m）", 4, y)
        self.n_r = num(left, p["radius"], 0.5, 50.0, 250, y, 120, 3, 0.5)
        y += 30
        self.c_base = chk(left, "生成节点垫层（底面齐平）", p["base"], 4, y, 300)
        y += 28
        lbl(left, "垫层最小厚度（m）", 4, y)
        self.n_base = num(left, p["base_t"], 0.05, 2.0, 250, y, 120, 3, 0.05)
        y += 30
        lbl(left, "路面结构厚（m）", 4, y)
        self.n_pave = num(left, p["pave_t"], 0.05, 1.0, 250, y, 120, 3, 0.05)
        y += 30
        lbl(left, "路面相对标高（m）", 4, y)
        self.n_elev = num(left, p["elev"], -50.0, 50.0, 250, y, 120, 3, 0.1)
        y += 32
        self.c_marks = chk(left, "生成道路标线", p["marks"], 4, y)
        y += 26
        self.mk = {}
        items = [("m_center", "中心黄线"), ("m_edge", "白色边缘线"), ("m_lane", "同向分道虚线"),
                 ("m_stop", "停止线"), ("m_zebra", "人行横道"), ("m_arrow", "导向箭头")]
        for i, (k, nm) in enumerate(items):
            self.mk[k] = chk(left, nm, p[k], 4 + (i % 3) * 128, y + (i // 3) * 24, 124)
        y += 52
        lbl(left, "箭头间距（m）", 4, y)
        self.n_arrow = num(left, p["arrow_gap"], 8.0, 100.0, 250, y, 120, 3, 1.0)
        y += 26
        lbl(left, "导向箭头只布置在距路口 100 米内。", 4, y, 380).ForeColor = SD.Color.Gray
        y += 26
        b = WF.Button()
        b.Text = "路灯 / 行道树…"
        b.Location = SD.Point(4, y)
        b.Size = SD.Size(380, 28)
        b.Click += self.on_lights
        left.Controls.Add(b)
        y += 32
        self.l_lights = lbl(left, "", 4, y, 380)
        y += 26
        self.c_del = chk(left, "删除原始辅助线（选中的中心线）", p["delete_lines"], 4, y, 380)
        y += 30
        pad = WF.Label()
        pad.Location = SD.Point(4, y)
        pad.Size = SD.Size(10, 10)
        left.Controls.Add(pad)

        self.status = WF.Label()
        self.status.Location = SD.Point(8, 614)
        self.status.Size = SD.Size(430, 60)
        self.status.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Left
        f.Controls.Add(self.status)

        self.pv = Preview()
        self.pv.Location = SD.Point(448, 8)
        self.pv.Size = SD.Size(664, 480)
        self.pv.BorderStyle = WF.BorderStyle.FixedSingle
        self.pv.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Bottom | WF.AnchorStyles.Left | WF.AnchorStyles.Right
        f.Controls.Add(self.pv)
        self.sec = Section()
        self.sec.Location = SD.Point(448, 496)
        self.sec.Size = SD.Size(664, 170)
        self.sec.BorderStyle = WF.BorderStyle.FixedSingle
        self.sec.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Left | WF.AnchorStyles.Right
        f.Controls.Add(self.sec)
        ok = WF.Button()
        ok.Text = "生成"
        ok.Size = SD.Size(110, 32)
        ok.Location = SD.Point(882, 678)
        ok.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
        ok.Click += lambda s, e: self.close("ok")
        f.Controls.Add(ok)
        ca = WF.Button()
        ca.Text = "取消"
        ca.Size = SD.Size(110, 32)
        ca.Location = SD.Point(1002, 678)
        ca.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
        ca.Click += lambda s, e: self.close(None)
        f.Controls.Add(ca)
        f.CancelButton = ca
        for c in [self.c_curb, self.c_walk, self.c_base, self.c_marks, self.c_lock] + list(self.mk.values()):
            c.CheckedChanged += self.refresh
        for n in (self.n_walk, self.n_r, self.n_base, self.n_arrow, self.n_pave, self.n_elev):
            n.ValueChanged += self.refresh
        self.cb_corner.SelectedIndexChanged += self.refresh
        self.fill_grid()
        self.refresh(None, None)

    # ---- 事件 ----
    def close(self, action):
        self.read()
        self.action = action
        self.f.Close()

    def on_preset(self, s, e):
        if not s.Checked or self._busy:
            return
        i = self.rb.index(s)
        _, w, walk, _ = PRESETS[i]
        self._busy = True
        self.n_w.Value = System.Decimal(w)
        if walk > 0:
            self.c_walk.Checked = True
            self.n_walk.Value = System.Decimal(walk)
        else:
            self.c_walk.Checked = False
        self._busy = False
        if self.c_lock.Checked:
            self.widths = [w] * len(self.widths)
            self.fill_grid()
        self.refresh(None, None)

    def on_width(self, s, e):
        if self.c_lock.Checked:
            w = float(self.n_w.Value)
            self.widths = [w] * len(self.widths)
            self.fill_grid()
        self.refresh(None, None)

    def on_cell(self, s, e):
        try:
            v = float(str(self.grid.Rows[e.RowIndex].Cells[1].Value))
            if v < 2.0 or v > 60.0:
                raise ValueError()
        except Exception:
            self.fill_grid()
            return
        if self.c_lock.Checked:
            self.widths = [v] * len(self.widths)
            self._busy = True
            self.n_w.Value = System.Decimal(v)
            self._busy = False
            self.fill_grid()
        else:
            self.widths[e.RowIndex] = v
        self.refresh(None, None)

    def on_lights(self, s, e):
        self.read()
        p = self.p
        side = [(0, "双侧"), (1, "左侧"), (2, "右侧")]
        fields = [
            {"key": "lights", "label": "放置路灯", "kind": "bool"},
            {"key": "light_gap", "label": "间距（m）", "kind": "num", "min": 2, "max": 200},
            {"key": "light_off", "label": "距路缘石外缘（m）", "kind": "num", "min": 0, "max": 20},
            {"key": "light_side", "label": "布置侧", "kind": "choice", "choices": side},
            {"key": "trees", "label": "放置行道树", "kind": "bool"},
            {"key": "tree_gap", "label": "间距（m）", "kind": "num", "min": 2, "max": 200},
            {"key": "tree_off", "label": "距路缘石外缘（m）", "kind": "num", "min": 0, "max": 20},
            {"key": "tree_side", "label": "布置侧", "kind": "choice", "choices": side},
        ]
        intro = ("建议：灯距 20 米，树距 6 米；灯放在人行道带内，离路缘石至少 0.3 米。\n"
                 "生成时会让你挑一个已载入的族类型（照明设备/植物/场地/常规模型），只支持不需要主体的族。")
        vals = dict((k["key"], p[k["key"]]) for k in fields)
        res = su_fields_dialog("路灯 / 行道树", intro, fields, vals, None, None, 560, 420)
        if res:
            for k, v in res.items():
                p[k] = v
            self.refresh(None, None)

    # ---- 状态 ----
    def fill_grid(self):
        rows = road_list(self.polylines)
        while len(self.widths) < len(rows):
            self.widths.append(float(self.n_w.Value))
        self.widths = self.widths[:len(rows)]
        self.grid.Rows.Clear()
        for (net, k, L), w in zip(rows, self.widths):
            self.grid.Rows.Add("路网%d - 道路%d" % (net, k), "%g" % w, "%.1f" % L)
        self.rows = rows

    def read(self):
        p = self.p
        p["preset"] = [i for i, r in enumerate(self.rb) if r.Checked][0] if any(r.Checked for r in self.rb) else 2
        p["width"] = float(self.n_w.Value)
        p["lock"] = self.c_lock.Checked
        p["curb"] = self.c_curb.Checked
        p["walk"] = self.c_walk.Checked
        p["walk_w"] = float(self.n_walk.Value)
        p["corner"] = self.cb_corner.SelectedIndex
        p["radius"] = float(self.n_r.Value)
        p["base"] = self.c_base.Checked
        p["base_t"] = float(self.n_base.Value)
        p["pave_t"] = float(self.n_pave.Value)
        p["elev"] = float(self.n_elev.Value)
        p["marks"] = self.c_marks.Checked
        for k, c in self.mk.items():
            p[k] = c.Checked
        p["arrow_gap"] = float(self.n_arrow.Value)
        p["delete_lines"] = self.c_del.Checked
        return p

    def refresh(self, s, e):
        if self._busy:
            return
        p = self.read()
        self.n_r.Enabled = CORNER_STYLES[p["corner"]][1] is None
        self.n_walk.Enabled = p["walk"]
        for c in self.mk.values():
            c.Enabled = p["marks"]
        self.l_tot.Text = "道路总占宽：%.1f m　　转角半径：%.1f m" % (total_width(p), corner_radius(p))
        self.l_lights.Text = "路灯：%s　　行道树：%s" % (
            ("%g m" % p["light_gap"]) if p["lights"] else "关闭", ("%g m" % p["tree_gap"]) if p["trees"] else "关闭")
        plan = None
        msg = ""
        if self.polylines:
            try:
                plan = plan_road(self.polylines, self.widths, p)
            except Exception as ex:
                msg = "预览计算失败：%s" % ex
        self.plan = plan
        self.pv.plan = plan
        self.sec.p = dict(p)
        if plan:
            st = plan["stats"]
            msg = ("%d 组路网，%d 条道路，%d 个路口\n预览已校验，按「生成」写入模型（一个事务，可撤销）\n"
                   "标线 %d 块%s" % (st["networks"], st["roads"], st["junctions"], len(plan["marks"]),
                                   "，路灯 %d 处" % len(plan["lights"]) if plan["lights"] else ""))
        elif not msg:
            msg = "还没有中心线。"
        self.status.Text = msg
        self.pv.Invalidate()
        self.sec.Invalidate()

    def show(self):
        ff_fit(self.f)
        self.f.ShowDialog()
        return self.action


# ---------------- 生成：中心线道路 ----------------
def pick_symbol(doc, what):
    cats = [DB.BuiltInCategory.OST_LightingFixtures, DB.BuiltInCategory.OST_Planting, DB.BuiltInCategory.OST_Site,
            DB.BuiltInCategory.OST_Entourage, DB.BuiltInCategory.OST_GenericModel]
    syms = []
    for c in cats:
        for s in DB.FilteredElementCollector(doc).OfCategory(c).OfClass(DB.FamilySymbol):
            try:
                pt = s.Family.FamilyPlacementType
                if pt not in (DB.FamilyPlacementType.OneLevelBased, DB.FamilyPlacementType.TwoLevelsBased):
                    continue
            except Exception:
                pass
            syms.append(s)
    if not syms:
        forms.alert("项目里没有可用于%s的族（照明设备/植物/场地/常规模型，且不需要主体）。\n先载入族再试；这次跳过%s。" % (what, what),
                    title=TITLE)
        return None

    class Item(forms.TemplateListItem):
        @property
        def name(self):
            s = self.item
            return "%s ： %s" % (s.Category.Name + " · " + s.Family.Name, revit.query.get_name(s))
    pick = forms.SelectFromList.show([Item(s) for s in syms], title="选择%s族类型" % what, button_name="确定")
    if pick is None:
        return None
    return pick.item if hasattr(pick, "item") else pick


def place_family(doc, sym, level, pts, z, gid):
    ok = 0
    if not sym.IsActive:
        sym.Activate()
        doc.Regenerate()
    key = "%s|%s" % (TAG, gid)
    for q, face in pts:
        try:
            fi = doc.Create.NewFamilyInstance(DB.XYZ(q[0] * FT, q[1] * FT, z), sym, level,
                                              DB.Structure.StructuralType.NonStructural)
            off = fi.get_Parameter(DB.BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM) or \
                fi.get_Parameter(DB.BuiltInParameter.INSTANCE_ELEVATION_PARAM)
            if off is not None and not off.IsReadOnly:
                off.Set(z - level.Elevation)
            ang = math.atan2(face[1], face[0]) - math.pi / 2.0
            if abs(ang) > 1e-6:
                axis = DB.Line.CreateBound(DB.XYZ(q[0] * FT, q[1] * FT, z), DB.XYZ(q[0] * FT, q[1] * FT, z + 1))
                DB.ElementTransformUtils.RotateElement(doc, fi.Id, axis, ang)
            cm = fi.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            if cm is not None and not cm.IsReadOnly:
                cm.Set(key)
            ok += 1
        except Exception as ex:
            print("放族失败：%s" % ex)
    return ok


def build_road(doc, plan, p, level, gid):
    """写模型（调用方开事务）。返回 (生成构件数, 问题列表)。"""
    z = level.Elevation + float(p["elev"]) * FT
    pave_t = float(p["pave_t"]) * FT
    curb_h = float(p.get("curb_h", 0.15)) * FT
    base_t = float(p["base_t"]) * FT
    cat = road_category(doc)
    mats = {}
    made = 0
    probs = []
    lay = plan["layers"]

    def safe(fn, what):
        try:
            return fn()
        except Exception as ex:
            probs.append("%s：%s" % (what, ex))
            return []
    car = safe(lambda: layer_solids(lay["carriage"], z - pave_t, z, get_material(doc, "pave", mats)), "车行道")
    if make_shape(doc, cat, car, "车行道", gid):
        made += 1
    inner = lay["carriage"]
    if "curb" in lay:
        cut = safe(lambda: layer_solids(inner, z - pave_t - 0.01, z + curb_h + 0.01, get_material(doc, "curb", mats)), "路缘石")
        cs = safe(lambda: subtract(layer_solids(lay["curb"], z - pave_t, z + curb_h, get_material(doc, "curb", mats)), cut), "路缘石")
        if make_shape(doc, cat, cs, "路缘石", gid):
            made += 1
        inner = lay["curb"]
    if "walk" in lay:
        cut = safe(lambda: layer_solids(inner, z - pave_t - 0.01, z + curb_h + 0.01, get_material(doc, "walk", mats)), "人行道")
        ws = safe(lambda: subtract(layer_solids(lay["walk"], z - pave_t, z + curb_h, get_material(doc, "walk", mats)), cut), "人行道")
        if make_shape(doc, cat, ws, "人行道", gid):
            made += 1
    if p.get("base"):
        outer = lay.get("walk") or lay.get("curb") or lay["carriage"]
        bs = safe(lambda: layer_solids(outer, z - pave_t - base_t, z - pave_t, get_material(doc, "base", mats)), "垫层")
        if make_shape(doc, cat, bs, "垫层", gid):
            made += 1
    for col in ("white", "yellow"):
        sol = []
        mid = get_material(doc, col, mats)
        for c, poly in plan["marks"]:
            if c != col or len(poly) < 3:
                continue
            try:
                sol.append(extrude([poly_loop(poly, z)], z, z + 0.004 * FT, mid))
            except Exception:
                pass
        if make_shape(doc, cat, sol, "白色标线" if col == "white" else "黄色标线", gid):
            made += 1
    return made, probs


def run_centerline(doc, uidoc):
    st = load_store(doc)
    p = last_params(doc)
    polylines, widths, gid, src_ids = [], [], None, []
    while True:
        dlg = RoadDialog(polylines, widths or [p["width"]], p,
                         "（编辑已有道路）" if gid else "")
        act = dlg.show()
        p, widths = dlg.p, dlg.widths
        if act == "pick":
            els = pick_curves(uidoc, "选择道路中心线（模型线/详图线，可多选），完成后点左上角「完成」")
            if els:
                polylines = curves_to_polylines(els)
                src_ids = [e.Id for e in els]
                widths = []
                gid = None
            continue
        if act == "existing":
            try:
                r = uidoc.Selection.PickObject(UI.Selection.ObjectType.Element, RoadFilter(), "点一下之前生成的道路")
            except Exception:
                continue
            e = doc.GetElement(r.ElementId)
            g = (e.ApplicationDataId or "").split("|", 1)[1]
            rec = st.get(g)
            if not rec:
                forms.alert("找不到这条道路的生成参数（可能是在别的电脑上生成的）。请重新选择中心线。", title=TITLE)
                continue
            polylines = [[tuple(q) for q in pl] for pl in rec["polylines"]]
            widths = rec["widths"]
            p.update(rec["params"])
            gid = g
            src_ids = []
            continue
        if act != "ok":
            return
        if not polylines:
            forms.alert("还没有选择中心线。", title=TITLE)
            continue
        plan = plan_road(polylines, widths, p)
        if plan is None:
            forms.alert("中心线太短或重合，生成不了道路。", title=TITLE)
            continue
        break
    level = work_level(doc)
    if level is None:
        forms.alert("项目里没有标高。", title=TITLE)
        return
    light_sym = pick_symbol(doc, "路灯") if (p.get("lights") and plan["lights"]) else None
    tree_sym = pick_symbol(doc, "行道树") if (p.get("trees") and plan["trees"]) else None
    new_gid = gid or ("%d" % int(time.time() * 1000))
    replaced = 0
    with revit.Transaction(TITLE):
        if gid:
            replaced = delete_group(doc, gid)
        made, probs = build_road(doc, plan, p, level, new_gid)
        z = level.Elevation + float(p["elev"]) * FT + float(p.get("curb_h", 0.15)) * FT
        nl = place_family(doc, light_sym, level, plan["lights"], z, new_gid) if light_sym else 0
        nt = place_family(doc, tree_sym, level, plan["trees"], z, new_gid) if tree_sym else 0
        deleted = 0
        if p.get("delete_lines") and src_ids:
            ok_ids = [i for i in src_ids if doc.GetElement(i) is not None]
            if ok_ids:
                doc.Delete(List[DB.ElementId](ok_ids))
                deleted = len(ok_ids)
    st[new_gid] = {"polylines": [[list(q) for q in pl] for pl in polylines], "widths": widths,
                   "params": p, "level": level.Name}
    st["_last"] = p
    save_store(doc, st)
    s = plan["stats"]
    msg = "已生成道路：%d 条道路、%d 个路口，写入 %d 个构件。" % (s["roads"], s["junctions"], made)
    if replaced:
        msg += "\n替换了上次生成的 %d 个构件。" % replaced
    if nl or nt:
        msg += "\n路灯 %d 盏、行道树 %d 棵。" % (nl, nt)
    if deleted:
        msg += "\n已删除 %d 条原始中心线。" % deleted
    msg += "\n以后点「选择已有道路」可以改参数重新生成；Ctrl+Z 可整体撤销。"
    if probs:
        msg += "\n\n有 %d 处没生成成功：\n%s" % (len(probs), "\n".join(probs[:8]))
    forms.alert(msg, title=TITLE)


# ---------------- 闭合轮廓生成道路 ----------------
def offset_loop(loop, d):
    """CurveLoop 向外偏移 d 英尺（自动判断方向：外偏后周长变长）。"""
    a = DB.CurveLoop.CreateViaOffset(loop, d, DB.XYZ.BasisZ)
    b = DB.CurveLoop.CreateViaOffset(loop, -d, DB.XYZ.BasisZ)
    return a if a.GetExactLength() >= b.GetExactLength() else b


def ring(inner, outer_d, inner_d, z0, z1, mat):
    """inner 外偏 inner_d~outer_d 之间的环带实体。"""
    o = inner if outer_d <= 0 else offset_loop(inner, outer_d)
    so = extrude([o], z0, z1, mat)
    ci = inner if inner_d <= 0 else offset_loop(inner, inner_d)
    si = extrude([ci], z0 - 0.01, z1 + 0.01, mat)
    return DB.BooleanOperationsUtils.ExecuteBooleanOperation(so, si, DB.BooleanOperationsType.Difference)


def run_outline(doc, uidoc):
    els = pick_curves(uidoc, "选择围成车行道边界的模型线（可以是几圈），完成后点「完成」")
    if not els:
        return
    curves = []
    for e in els:
        c = e.GeometryCurve
        if c is not None and c.IsBound:
            curves.append(c)
    ends = [((c.GetEndPoint(0).X / FT, c.GetEndPoint(0).Y / FT), (c.GetEndPoint(1).X / FT, c.GetEndPoint(1).Y / FT))
            for c in curves]
    closed, opened = order_curves(ends, 0.01)
    if not closed:
        forms.alert("选中的线没有围成闭合轮廓（首尾要接上）。开放线组 %d 组。" % len(opened), title=TITLE)
        return
    st = load_store(doc)
    o = {"t": 0.30, "bike": True, "bike_w": 2.0, "bike_t": 0.30, "base": True, "base_t": 0.30,
         "curb": True, "curb_w": 0.15, "curb_h": 0.45, "curb_up": 0.15,
         "walk": True, "walk_w": 1.5, "walk_t": 0.30, "walk_up": 0.15,
         "sep": True, "sep_h": 0.20, "del": True}
    o.update(st.get("_outline", {}))
    fields = [
        {"key": "h1", "label": "道路主体", "kind": "header"},
        {"key": "t", "label": "厚度", "kind": "num", "min": 0.05, "max": 3},
        {"key": "h2", "label": "非机动车道（在轮廓外侧）", "kind": "header"},
        {"key": "bike", "label": "生成非机动车道", "kind": "bool"},
        {"key": "bike_w", "label": "宽度", "kind": "num", "min": 0.5, "max": 10},
        {"key": "bike_t", "label": "厚度", "kind": "num", "min": 0.05, "max": 3},
        {"key": "sep", "label": "生成分界薄片（宽 5 mm，贴非机动车道一侧）", "kind": "bool"},
        {"key": "sep_h", "label": "薄片高度", "kind": "num", "min": 0.01, "max": 2},
        {"key": "h3", "label": "路缘石", "kind": "header"},
        {"key": "curb", "label": "生成路缘石", "kind": "bool"},
        {"key": "curb_w", "label": "宽度", "kind": "num", "min": 0.05, "max": 1},
        {"key": "curb_h", "label": "总高", "kind": "num", "min": 0.1, "max": 2},
        {"key": "curb_up", "label": "露出路面", "kind": "num", "min": 0, "max": 1},
        {"key": "h4", "label": "人行道", "kind": "header"},
        {"key": "walk", "label": "生成人行道", "kind": "bool"},
        {"key": "walk_w", "label": "宽度", "kind": "num", "min": 0.5, "max": 20},
        {"key": "walk_t", "label": "厚度", "kind": "num", "min": 0.05, "max": 3},
        {"key": "walk_up", "label": "高出路面", "kind": "num", "min": 0, "max": 1},
        {"key": "h5", "label": "道路垫层", "kind": "header"},
        {"key": "base", "label": "生成道路垫层", "kind": "bool"},
        {"key": "base_t", "label": "主体底面以下厚", "kind": "num", "min": 0.05, "max": 3},
        {"key": "del", "label": "删除成功生成道路的原始模型线", "kind": "bool"},
    ]
    intro = ("封闭轮廓 %d 组；开放线组保留 %d 组。单位：米。\n以闭合轮廓作为车行道边界：非机动车道、路缘石和人行道向外生成。"
             % (len(closed), len(opened)))
    res = su_fields_dialog("轮廓线生路 - 构造参数（单位：米）", intro, fields, o, None, None, 600, 640)
    if not res:
        return
    o.update(res)
    level = work_level(doc)
    z = (level.Elevation if level else 0.0)
    cat = road_category(doc)
    mats = {}
    ok, bad = 0, []
    gid = "%d" % int(time.time() * 1000)
    with revit.Transaction("轮廓线生路"):
        used_ids = []
        for gi, grp in enumerate(closed):
            try:
                cl = DB.CurveLoop()
                for idx, rev in grp:
                    c = curves[idx]
                    c = c.CreateReversed() if rev else c
                    zc = c.GetEndPoint(0).Z
                    c = c.CreateTransformed(DB.Transform.CreateTranslation(DB.XYZ(0, 0, z - zc)))
                    cl.Append(c)
                t = o["t"] * FT
                parts = []
                part_bad = []

                def add(nm, fn):
                    try:
                        parts.append((nm, [fn()]))
                    except Exception as ex2:
                        part_bad.append("%s（%s）" % (nm, ex2))
                add("车行道", lambda: extrude([cl], z - t, z, get_material(doc, "pave", mats)))
                d = 0.0
                if o["bike"]:
                    bw = o["bike_w"] * FT
                    add("非机动车道", lambda: ring(cl, bw, 0.0, z - o["bike_t"] * FT, z, get_material(doc, "bike", mats)))
                    if o["sep"]:
                        add("分界薄片", lambda: ring(cl, 0.005 * FT, 0.0, z, z + o["sep_h"] * FT, get_material(doc, "white", mats)))
                    d = bw
                if o["curb"]:
                    cw = o["curb_w"] * FT
                    d0 = d
                    add("路缘石", lambda: ring(cl, d0 + cw, d0, z + o["curb_up"] * FT - o["curb_h"] * FT,
                                             z + o["curb_up"] * FT, get_material(doc, "curb", mats)))
                    d += cw
                if o["walk"]:
                    ww = o["walk_w"] * FT
                    d1 = d
                    add("人行道", lambda: ring(cl, d1 + ww, d1, z + o["walk_up"] * FT - o["walk_t"] * FT,
                                             z + o["walk_up"] * FT, get_material(doc, "walk", mats)))
                    d += ww
                if o["base"]:
                    d2 = d
                    add("垫层", lambda: extrude([offset_loop(cl, d2) if d2 > 0 else cl], z - t - o["base_t"] * FT, z - t,
                                              get_material(doc, "base", mats)))
                if not parts:
                    raise Exception("；".join(part_bad))
                if part_bad:
                    bad.append("第 %d 组部分没生成：%s" % (gi + 1, "、".join(part_bad)))
                for nm, sol in parts:
                    make_shape(doc, cat, sol, nm, gid)
                ok += 1
                used_ids.extend([els[idx].Id for idx, _ in grp])
            except Exception as ex:
                bad.append("第 %d 组：%s" % (gi + 1, ex))
        if o["del"] and used_ids:
            doc.Delete(List[DB.ElementId](used_ids))
    st["_outline"] = dict((k, v) for k, v in o.items() if not k.startswith("h"))
    save_store(doc, st)
    msg = "成功生成 %d 组道路；失败 %d 组。\n开放线组保留 %d 组。" % (ok, len(closed) - ok, len(opened))
    if bad:
        msg += "\n\n" + "\n".join(bad[:8])
    forms.alert(msg, title="轮廓线生路")


# ---------------- 道路标线 ----------------
def run_marks(doc, uidoc):
    view = doc.ActiveView
    if not isinstance(view, DB.ViewPlan):
        forms.alert("请在平面视图里放标线（要在平面上点两个点）。", title=TITLE)
        return
    st = load_store(doc)
    s = forms.ask_for_string(default="%g" % st.get("_mark_elev", 0.0), prompt="标线所在路面的相对标高（m，相对当前视图标高）：",
                             title="道路标线")
    if s is None:
        return
    try:
        elev = float(s)
    except Exception:
        elev = 0.0
    st["_mark_elev"] = elev
    save_store(doc, st)
    z = view.GenLevel.Elevation + elev * FT + 0.002 * FT
    cat = road_category(doc)
    mats = {}
    opts = ["人行横道（点两点：横穿方向）", "禁停网格（点对角两点）", "直行箭头（点尾部、再点箭头方向）", "停止线（点两点）", "完成"]
    tg = DB.TransactionGroup(doc, "道路标线")
    tg.Start()
    n = 0
    try:
        while True:
            op = forms.CommandSwitchWindow.show(opts, message="道路标线：选一种，然后在平面上点两个点（已放 %d 个）" % n)
            if not op or op == "完成":
                break
            try:
                a = uidoc.Selection.PickPoint("第一点")
                b = uidoc.Selection.PickPoint("第二点")
            except Exception:
                continue
            pa, pb = (a.X / FT, a.Y / FT), (b.X / FT, b.Y / FT)
            if dist(pa, pb) < 0.5:
                continue
            col = "white"
            if op.startswith("人行横道"):
                across = v_unit(v_sub(pb, pa))
                polys = zebra(v_mul(v_add(pa, pb), 0.5), v_left(across), dist(pa, pb) + 0.6, 5.0)
            elif op.startswith("禁停"):
                polys = box_junction(pa, pb)
                col = "yellow"
            elif op.startswith("直行"):
                d = v_unit(v_sub(pb, pa))
                polys = [arrow_polygon(v_add(pa, v_mul(d, 6.0)), d)]
            else:
                d = v_unit(v_sub(pb, pa))
                polys = [rect(v_mul(v_add(pa, pb), 0.5), d, dist(pa, pb), 0.3)]
            t = DB.Transaction(doc, "道路标线")
            t.Start()
            try:
                mid = get_material(doc, col, mats)
                sol = [extrude([poly_loop(pl, z)], z, z + 0.004 * FT, mid) for pl in polys if len(pl) >= 3]
                make_shape(doc, cat, sol, op.split("（")[0], "mark")
                t.Commit()
                n += 1
            except Exception as ex:
                t.RollBack()
                forms.alert("放置失败：%s" % ex, title=TITLE)
        if n:
            tg.Assimilate()
        else:
            tg.RollBack()
    except Exception:
        if tg.HasStarted() and not tg.HasEnded():
            tg.RollBack()
        raise
    if n:
        forms.alert("已放置 %d 个标线（合成一步，Ctrl+Z 可撤销）。" % n, title=TITLE)


def main():
    doc = revit.doc
    uidoc = revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里使用。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(MODES, message=TITLE)
    if not mode:
        return
    if mode == MODES[0]:
        run_centerline(doc, uidoc)
    elif mode == MODES[1]:
        run_outline(doc, uidoc)
    else:
        run_marks(doc, uidoc)


if __name__ == "__main__":
    main()
