# ---- arch_geo（天河落共用片段，打包时内联进脚本）---------------------------------
# 土建 / 装修类插件共用的平面几何，纯计算，不碰 Revit。长度单位由调用方统一（一般用毫米）。
import math as _ag_m

AG_EPS = 1e-6


def ag_area(poly):
    """有符号面积，逆时针为正。"""
    s = 0.0
    for i in range(len(poly)):
        x1, y1 = poly[i - 1]
        x2, y2 = poly[i]
        s += x1 * y2 - x2 * y1
    return s / 2.0


def ag_line_hit(p, d, q, e):
    """直线 p+t·d 与 q+s·e 的交点；近似平行返回 None。"""
    k = d[0] * e[1] - d[1] * e[0]
    if abs(k) < 1e-6 * max(1e-12, _ag_m.hypot(d[0], d[1]) * _ag_m.hypot(e[0], e[1])):
        return None
    t = ((q[0] - p[0]) * e[1] - (q[1] - p[1]) * e[0]) / k
    return (p[0] + t * d[0], p[1] + t * d[1])


def ag_offset_loop(segs, dists, fixed=()):
    """segs：首尾相接的边 [((x0,y0),(x1,y1))]，内侧在行进方向左边；dists：每条边往左偏移多少。
    返回偏移后的边（相邻边按斜接角相交；共线但偏移不同时各自保留端点）。长度变成 0 或反向的边返回 None。
    fixed：弧线边的序号，这里不处理（返回 None），和它相邻的直边在接头处不延长也不缩短。"""
    n = len(segs)
    lines = []
    for (a, b), t in zip(segs, dists):
        dx, dy = b[0] - a[0], b[1] - a[1]
        L = _ag_m.hypot(dx, dy)
        if L < AG_EPS:
            lines.append(None)
            continue
        nx, ny = -dy / L * t, dx / L * t
        lines.append(((a[0] + nx, a[1] + ny), (b[0] + nx, b[1] + ny), (dx / L, dy / L)))
    def near(i, step):
        for k in range(1, n):
            j = (i + step * k) % n
            if j in fixed:
                return None
            if lines[j] is not None:
                return lines[j]
        return None

    out = []
    for i in range(n):
        cur = lines[i]
        if cur is None or i in fixed:
            out.append(None)
            continue
        a, b, d = cur
        pr, nx_ = near(i, -1), near(i, 1)
        h = ag_line_hit(a, d, pr[0], pr[2]) if pr else None
        a2 = h if h else a
        h = ag_line_hit(a, d, nx_[0], nx_[2]) if nx_ else None
        b2 = h if h else b
        if (b2[0] - a2[0]) * d[0] + (b2[1] - a2[1]) * d[1] < 1.0e-3:
            out.append(None)
        else:
            out.append((a2, b2))
    return out


def ag_subtract(lo, hi, cuts):
    """区间 [lo, hi] 扣掉若干 (a, b)，返回剩下的区间。"""
    out = [(lo, hi)]
    for a, b in sorted((min(c), max(c)) for c in cuts):
        nxt = []
        for x, y in out:
            if b <= x + AG_EPS or a >= y - AG_EPS:
                nxt.append((x, y))
                continue
            if a > x + AG_EPS:
                nxt.append((x, a))
            if b < y - AG_EPS:
                nxt.append((b, y))
        out = nxt
    return out


def ag_clip_rect(poly, x0, y0, x1, y1):
    """多边形和矩形求交（Sutherland–Hodgman；矩形是凸的，凹多边形的面积也对）。"""
    def cut(pts, inside, cross):
        res = []
        for i in range(len(pts)):
            a, b = pts[i - 1], pts[i]
            ia, ib = inside(a), inside(b)
            if ib:
                if not ia:
                    res.append(cross(a, b))
                res.append(b)
            elif ia:
                res.append(cross(a, b))
        return res

    def at_x(v):
        return lambda a, b: (v, a[1] + (b[1] - a[1]) * (v - a[0]) / (b[0] - a[0]))

    def at_y(v):
        return lambda a, b: (a[0] + (b[0] - a[0]) * (v - a[1]) / (b[1] - a[1]), v)

    p = list(poly)
    for ins, cr in ((lambda q: q[0] >= x0, at_x(x0)), (lambda q: q[0] <= x1, at_x(x1)),
                    (lambda q: q[1] >= y0, at_y(y0)), (lambda q: q[1] <= y1, at_y(y1))):
        if not p:
            return []
        p = cut(p, ins, cr)
    return p


def ag_bbox(pts):
    xs = [p[0] for p in pts]
    ys = [p[1] for p in pts]
    return min(xs), min(ys), max(xs), max(ys)


def ag_inside(x, y, loops):
    """奇偶规则：点在一组环（外环、洞口、并排的多块面都行）围成的区域里吗。"""
    c = False
    for poly in loops:
        j = len(poly) - 1
        for i in range(len(poly)):
            xi, yi = poly[i]
            xj, yj = poly[j]
            if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi:
                c = not c
            j = i
    return c


def _ag_marks(vals, lo, hi, tol):
    out = []
    for v in sorted([lo, hi] + [v for v in vals if lo < v < hi]):
        if not out or v - out[-1] > tol:
            out.append(v)
    if out[-1] < hi:
        out[-1] = hi
    return out


def ag_free(loops, z0, z1, tol=1.0):
    """一皮砖的高度范围 [z0, z1] 里哪些地方有墙：返回 [(x0, x1, za, zb)]，相邻且高度范围相同的已合并。
    loops 是墙立面（沿墙方向, 高度）坐标里的环；斜边按每格中点近似。"""
    pts = [p for l in loops for p in l]
    if not pts or z1 - z0 < tol:
        return []
    x0, _, x1, _ = ag_bbox(pts)
    xs = _ag_marks([p[0] for p in pts], x0, x1, tol)
    zs = _ag_marks([p[1] for p in pts], z0, z1, tol)
    open_, done = {}, []
    for i in range(len(xs) - 1):
        xm = (xs[i] + xs[i + 1]) / 2.0
        spans = []
        for k in range(len(zs) - 1):
            if ag_inside(xm, (zs[k] + zs[k + 1]) / 2.0, loops):
                if spans and abs(spans[-1][1] - zs[k]) < AG_EPS:
                    spans[-1] = (spans[-1][0], zs[k + 1])
                else:
                    spans.append((zs[k], zs[k + 1]))
        nxt = {}
        for s in spans:
            nxt[s] = open_.pop(s, xs[i])
        for s, sx in open_.items():
            done.append((sx, xs[i], s[0], s[1]))
        open_ = nxt
    for s, sx in open_.items():
        done.append((sx, xs[-1], s[0], s[1]))
    return sorted(done)


def ag_voids(loops, tol=1.0):
    """立面外包矩形里没有墙的块（门窗洞、梁柱占的缺口）：返回每个连通块的外包框 [(x0, z0, x1, z1)]。"""
    pts = [p for l in loops for p in l]
    if not pts:
        return []
    bx0, bz0, bx1, bz1 = ag_bbox(pts)
    xs = _ag_marks([p[0] for p in pts], bx0, bx1, tol)
    zs = _ag_marks([p[1] for p in pts], bz0, bz1, tol)
    empty = set()
    for i in range(len(xs) - 1):
        for k in range(len(zs) - 1):
            if not ag_inside((xs[i] + xs[i + 1]) / 2.0, (zs[k] + zs[k + 1]) / 2.0, loops):
                empty.add((i, k))
    out = []
    while empty:
        todo, seen = [empty.pop()], []
        while todo:
            i, k = todo.pop()
            seen.append((i, k))
            for q in ((i + 1, k), (i - 1, k), (i, k + 1), (i, k - 1)):
                if q in empty:
                    empty.remove(q)
                    todo.append(q)
        out.append((xs[min(a for a, _ in seen)], zs[min(b for _, b in seen)],
                    xs[max(a for a, _ in seen) + 1], zs[max(b for _, b in seen) + 1]))
    return sorted(out)


def ag_chord(loops, c, lo, hi, vertical=True):
    """直线 x=c（vertical）或 y=c 落在区域里的部分，限制在 [lo, hi] 内：[(a, b)]。"""
    hits = []
    k = 0 if vertical else 1
    for poly in loops:
        for i in range(len(poly)):
            p, q = poly[i - 1], poly[i]
            if (p[k] > c) != (q[k] > c):
                hits.append(p[1 - k] + (q[1 - k] - p[1 - k]) * (c - p[k]) / (q[k] - p[k]))
    hits.sort()
    out = []
    for a, b in zip(hits[::2], hits[1::2]):
        a, b = max(a, lo), min(b, hi)
        if b - a > AG_EPS:
            out.append((a, b))
    return out


def ag_pack(lengths, full, kerf):
    """切下来的余料接着用：把各段长度装进整块里，返回要用几整块（先长后短、放得下就放）。"""
    bins = []
    for L in sorted(lengths, reverse=True):
        for i, left in enumerate(bins):
            if left >= L - 0.5:
                bins[i] = left - L - kerf
                break
        else:
            bins.append(full - L - kerf)
    return len(bins)
# ---- arch_geo 结束 --------------------------------------------------------------
