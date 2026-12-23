# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "喷淋\n布点连管"
__author__ = "tianheluo"
__doc__ = ("选房间，按你填的最大间距和离墙距离自动排喷头，L 形等不规则房间会分块排；再按排好的行自动生成支管、主管、立管短管和弯头三通。\n"
           "也可以先选中已有喷头，只连管。先出平面预览再写入，一次 Ctrl+Z 撤销。\n"
           "只做几何布置：不做水力计算，也不代表符合某条消防规范，间距、管径请由给排水/消防设计确认。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）。长度单位毫米，平面坐标 (x, y)。
# ============================================================
import math
import re


def rot(p, ang):
    c, s = math.cos(ang), math.sin(ang)
    return (p[0] * c - p[1] * s, p[0] * s + p[1] * c)


def main_angle(loop):
    """房间的主方向：各边按长度加权，取合计最长的那个方向（-45°~45°，弧度）。"""
    acc = {}
    n = len(loop)
    for i in range(n):
        a, b = loop[i], loop[(i + 1) % n]
        ln = math.hypot(b[0] - a[0], b[1] - a[1])
        if ln < 1.0:
            continue
        d = math.degrees(math.atan2(b[1] - a[1], b[0] - a[0])) % 90.0
        k = int(round(d * 2)) % 180          # 0.5° 一档
        w = acc.setdefault(k, [0.0, 0.0])
        w[0] += ln
        w[1] += ln * (d - 90.0 if (k == 0 and d > 45.0) else d)
    if not acc:
        return 0.0
    w = max(acc.values(), key=lambda v: v[0])
    d = w[1] / w[0]
    return math.radians(d - 90.0 if d > 45.0 else d)


def signed_area(loop):
    return sum(loop[i][0] * loop[(i + 1) % len(loop)][1] - loop[(i + 1) % len(loop)][0] * loop[i][1] for i in range(len(loop))) / 2.0


def clean_loop(loop):
    """去掉重合点和共线的中间点，外圈统一成逆时针。"""
    pts = []
    for p in loop:
        if not pts or math.hypot(p[0] - pts[-1][0], p[1] - pts[-1][1]) > 1.0:
            pts.append(p)
    if len(pts) > 1 and math.hypot(pts[0][0] - pts[-1][0], pts[0][1] - pts[-1][1]) <= 1.0:
        pts.pop()
    out = []
    n = len(pts)
    for i in range(n):
        a, b, c = pts[i - 1], pts[i], pts[(i + 1) % n]
        cr = (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])
        if abs(cr) > 1e-3 * math.hypot(b[0] - a[0], b[1] - a[1]) * math.hypot(c[0] - b[0], c[1] - b[1]):
            out.append(b)
    if len(out) >= 3 and signed_area(out) < 0:
        out.reverse()
    return out


def spread(length, smax, wmax):
    """一条长 length 的线上均匀摆点：点间距 ≤ smax，两头离墙 ≤ wmax。返回离起点的距离列表。"""
    if length <= 0:
        return []
    n = 1 if length <= 2 * wmax else int(math.ceil((length - 2 * wmax) / float(smax) - 1e-9)) + 1
    wall = length / (2.0 * n)
    if wall > wmax:
        wall = wmax
    if n == 1:
        return [length / 2.0]
    step = (length - 2 * wall) / (n - 1)
    return [wall + i * step for i in range(n)]


def scan(loops, y):
    """水平线 y 在多边形（含洞）内部的 x 区间。"""
    xs = []
    for lp in loops:
        n = len(lp)
        for i in range(n):
            a, b = lp[i], lp[(i + 1) % n]
            if (a[1] <= y < b[1]) or (b[1] <= y < a[1]):
                xs.append(a[0] + (y - a[1]) * (b[0] - a[0]) / (b[1] - a[1]))
    xs.sort()
    return [(xs[i], xs[i + 1]) for i in range(0, len(xs) - 1, 2) if xs[i + 1] - xs[i] > 1.0]


def edge_dist(loops, p):
    best = 1e30
    for lp in loops:
        n = len(lp)
        for i in range(n):
            a, b = lp[i], lp[(i + 1) % n]
            dx, dy = b[0] - a[0], b[1] - a[1]
            dd = dx * dx + dy * dy
            t = 0.0 if dd < 1e-9 else max(0.0, min(1.0, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / dd))
            best = min(best, math.hypot(p[0] - a[0] - dx * t, p[1] - a[1] - dy * t))
    return best


def inside(loops, p):
    return any(a < p[0] < b for a, b in scan(loops, p[1]))


def split_cells(outer, holes, min_h=1200.0):
    """按阴角把房间切成上下几块，每块 (y0, y1, x0, x1)；高度不到 min_h 的薄条（柱子凸角造成的）并进旁边。"""
    ys = [p[1] for p in outer]
    lo, hi = min(ys), max(ys)
    br = [lo, hi]
    n = len(outer)
    for i in range(n):
        a, b, c = outer[i - 1], outer[i], outer[(i + 1) % n]
        if (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]) < 0:      # 阴角
            br.append(b[1])
    for h in holes:
        br += [min(p[1] for p in h), max(p[1] for p in h)]
    br.sort()
    cuts = [lo]
    for y in br[1:]:
        if y - cuts[-1] >= min_h:
            cuts.append(y)
    if hi - cuts[-1] > 1e-6:
        if len(cuts) > 1:
            cuts[-1] = hi         # 最后剩的薄条并进上一块
        else:
            cuts.append(hi)
    loops = [outer] + holes
    cells = []
    for i in range(len(cuts) - 1):
        y0, y1 = cuts[i], cuts[i + 1]
        now = [[y0, y1, a, b] for a, b in scan(loops, (y0 + y1) / 2.0)]
        for c in now:
            for old in cells:
                if abs(old[1] - y0) < 1e-6 and abs(old[2] - c[2]) < 300 and abs(old[3] - c[3]) < 300:
                    old[1] = y1
                    break
            else:
                cells.append(c)
    return [tuple(c) for c in cells]


def layout(loops, ang, sx, sy, wmax, wmin, big_hole=1500.0):
    """排喷头。loops[0] 是外圈，其余是洞（柱子、井道）。sx = 同一支管上的最大间距，sy = 支管之间的最大间距。
    返回（旋转 -ang 后坐标系里的）行列表：[[(x, y), ...], ...]，每行 y 相同、x 从小到大。"""
    fr = [clean_loop([rot(p, -ang) for p in lp]) for lp in loops]
    fr = [lp for lp in fr if len(lp) >= 3]
    if not fr:
        return [], []
    outer = fr[0]
    big, small = [], []
    for h in fr[1:]:
        w = max(p[0] for p in h) - min(p[0] for p in h)
        t = max(p[1] for p in h) - min(p[1] for p in h)
        (big if max(w, t) >= big_hole else small).append(h)
    rows = []
    for y0, y1, x0, x1 in split_cells(outer, big):
        for dy in spread(y1 - y0, sy, wmax):
            y = y0 + dy
            row = []
            for a, b in scan([outer] + big, y):
                if min(b, x1) - max(a, x0) <= 0.5 * min(b - a, x1 - x0):
                    continue
                for dx in spread(b - a, sx, wmax):
                    row.append((dodge(a + dx, y, small, wmin, a, b), y))
            if row:
                rows.append(sorted(row))
    rows.sort(key=lambda r: (r[0][1], r[0][0]))
    out = []
    for r in rows:                      # 同一高度的几段（中间隔着洞）合成一行
        if out and abs(out[-1][0][1] - r[0][1]) < 1.0:
            out[-1] = sorted(out[-1] + r)
        else:
            out.append(r)
    return out, fr


def dodge(x, y, small, wmin, a, b):
    """点落在小柱子里或离它太近时，沿支管方向挪到最近的外侧。"""
    for h in small:
        x0, x1 = min(p[0] for p in h) - wmin, max(p[0] for p in h) + wmin
        if x0 < x < x1 and min(p[1] for p in h) - wmin < y < max(p[1] for p in h) + wmin:
            c = [v for v in (x0, x1) if a + wmin <= v <= b - wmin]
            if c:
                x = min(c, key=lambda v: abs(v - x))
    return x


def check_layout(rows, loops, sx, sy, wmin, smin, step=400.0):
    """自查：没覆盖到的面积（m²，离最近喷头超过布置间距对角线一半的地方）、离墙太近、彼此太近的喷头数。"""
    heads = [p for r in rows for p in r]
    if not heads:
        return {"gap": 0.0, "wall": 0, "close": 0}
    rad = math.hypot(sx, sy) / 2.0 + 1.0
    grid = {}
    for p in heads:
        grid.setdefault((int(p[0] // rad), int(p[1] // rad)), []).append(p)
    ys = [p[1] for p in loops[0]]
    n = 0
    y = min(ys) + step / 2.0
    while y < max(ys):
        for a, b in scan(loops, y):
            x = a + step / 2.0
            while x < b:
                gx, gy = int(x // rad), int(y // rad)
                if not any((x - p[0]) ** 2 + (y - p[1]) ** 2 <= rad * rad for i in (-1, 0, 1) for j in (-1, 0, 1) for p in grid.get((gx + i, gy + j), ())):
                    n += 1
                x += step
        y += step
    close = set()
    for i, p in enumerate(heads):
        for j in range(i + 1, len(heads)):
            q = heads[j]
            if abs(q[0] - p[0]) < smin and abs(q[1] - p[1]) < smin and math.hypot(q[0] - p[0], q[1] - p[1]) < smin - 1.0:
                close.add(i)
                close.add(j)
    return {"gap": n * step * step / 1e6, "wall": sum(1 for p in heads if edge_dist(loops, p) < wmin - 1.0), "close": len(close)}


def group_rows(pts, tol=5.0):
    """已有喷头按 y 归行（同一行偏差不超过 tol）。pts: [(x, y, 任意标识)]，返回 [[(x, y, 标识)...]...]。"""
    rows = []
    for p in sorted(pts, key=lambda q: (q[1], q[0])):
        if rows and abs(rows[-1][0][1] - p[1]) <= tol:
            rows[-1].append(p)
        else:
            rows.append([p])
    return [sorted(r, key=lambda q: q[0]) for r in rows]


def heads_angle(pts):
    """已有喷头的排列方向：取每个喷头到最近一个的方向，按 90° 归并后占多数的那个。"""
    votes = {}
    for i, p in enumerate(pts):
        best = None
        for j, q in enumerate(pts):
            d = math.hypot(q[0] - p[0], q[1] - p[1])
            if i != j and d > 10.0 and (best is None or d < best[0]):
                best = (d, math.degrees(math.atan2(q[1] - p[1], q[0] - p[0])) % 90.0)
        if best:
            k = int(round(best[1] * 2)) % 180
            votes.setdefault(k, []).append(best[1] - 90.0 if (k == 0 and best[1] > 45.0) else best[1])
    if not votes:
        return 0.0
    v = sorted(max(votes.values(), key=len))
    d = v[len(v) // 2]
    a = math.radians(d - 90.0 if d > 45.0 else d)
    # 横着、竖着各归一次行，取行数少的那个方向当支管（喷头是一行行排的）
    return min((a, a + math.pi / 2.0), key=lambda t: len(group_rows([rot(p, -t) for p in pts])))


def pick_main(rows, where="mid", clear=300.0, spans=None):
    """主管放在哪个 x。尽量在每一行的范围内，并离所有喷头至少 clear。where: mid / left / right。
    spans[i] = 第 i 行允许的 x 范围（房间边界），没有就用首尾喷头之间。返回 (x, 能接上的行号)；一个喷头都没有返回 (None, [])。"""
    if not rows:
        return None, []
    sp = spans or [(r[0][0], r[-1][0]) for r in rows]
    lo, hi = min(s[0] for s in sp), max(s[1] for s in sp)
    if where == "mid":
        big = max(range(len(rows)), key=lambda i: sp[i][1] - sp[i][0])
        aim = (sp[big][0] + sp[big][1]) / 2.0
    else:
        aim = lo if where == "left" else hi
    best = None
    n = max(1, int((hi - lo) / 50.0))
    for k in range(n + 1):
        x = lo + (hi - lo) * k / float(n)
        ok = [i for i in range(len(rows)) if sp[i][0] + 100.0 <= x <= sp[i][1] - 100.0]
        if not ok:
            continue
        near = min(abs(p[0] - x) for i in ok for p in rows[i])
        key = (-len(ok), 0 if near >= clear else 1, abs(x - aim) if near >= clear else -near)
        if best is None or key < best[0]:
            best = (key, x, ok)
    if best is None:                    # 每行只有一个喷头、范围又是零：主管从旁边走
        x = rows[0][0][0] + clear
        return x, [i for i in range(len(rows)) if abs(rows[i][0][0] - rows[0][0][0]) < 1.0]
    return best[1], best[2]


def parse_dn(text):
    """「1=25, 3=32, 4=40」→ [(1, 25), (3, 32), (4, 40)]：带到几个喷头用多大管。格式不对抛 ValueError。"""
    out = []
    for part in re.split(r"[,，;；\s]+", (text or "").strip()):
        if not part:
            continue
        m = re.match(r"^(\d+)=(?:DN)?(\d+)$", part, re.I)
        if not m:
            raise ValueError("「%s」看不懂，要写成 喷头数=管径，如 3=32" % part)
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


def plan_pipes(rows, xm, linked, table, feed="low", stub=500.0):
    """管网：返回 dict(segs=[(点a, 点b, 管径, 下游喷头数, 'branch'/'main')], nodes={点: 'head'/'cross'})。点是 (x, y)。
    linked = 接到主管上的行号；其余行自己成一根支管（不接主管）。feed = 进水端在 y 小的一头还是大的一头。"""
    segs, heads = [], []
    for i, r in enumerate(rows):
        y = r[0][1]
        xs = [p[0] for p in r]
        heads += [(x, y) for x in xs]
        joined = i in linked
        if joined:
            left = sorted([x for x in xs if x < xm], reverse=True)
            right = sorted(x for x in xs if x >= xm)
            for side in (left, right):
                cur = xm
                for k, x in enumerate(side):
                    if abs(x - cur) > 1.0:
                        segs.append(((cur, y), (x, y), dn_for(len(side) - k, table), len(side) - k, "branch"))
                    cur = x
        else:
            for k in range(len(xs) - 1):
                segs.append(((xs[k], y), (xs[k + 1], y), dn_for(len(xs) - 1 - k, table), len(xs) - 1 - k, "branch"))
    js = sorted((rows[i][0][1], len(rows[i])) for i in linked)
    if js:
        if feed == "low":
            js.reverse()
        n = 0
        for k, (y, c) in enumerate(js):
            n += c
            y2 = js[k + 1][0] if k + 1 < len(js) else y + (-stub if feed == "low" else stub)
            segs.append(((xm, y), (xm, y2), dn_for(n, table), n, "main"))
    return {"segs": segs, "heads": heads}


def joints(plan, tol=1.0):
    """每个接头处有哪几根管：返回 [(点, [段序号], 是不是喷头位置)]，只列需要管件的（两根以上，或喷头处）。"""
    at = []

    def slot(p):
        for s in at:
            if abs(s[0][0] - p[0]) <= tol and abs(s[0][1] - p[1]) <= tol:
                return s
        s = [p, [], False]
        at.append(s)
        return s
    for h in plan["heads"]:
        slot(h)[2] = True
    for i, sg in enumerate(plan["segs"]):
        slot(sg[0])[1].append(i)
        slot(sg[1])[1].append(i)
    return [tuple(s) for s in at if s[2] or len(s[1]) >= 2]


def run_and_branch(dirs):
    """几根管在一点汇合，挑出在一条直线上的一对当直通，其余当支路。dirs: 各管离开接头的单位方向。
    返回 (直通对 (i, j) 或 None, 其余序号)。"""
    n = len(dirs)
    for i in range(n):
        for j in range(i + 1, n):
            if sum(a * b for a, b in zip(dirs[i], dirs[j])) < -0.99:
                return (i, j), [k for k in range(n) if k not in (i, j)]
    return None, list(range(n))


# ============================================================
# Revit
# ============================================================
import io
import json
import traceback
import clr
clr.AddReference("System.Windows.Forms")
clr.AddReference("System.Drawing")
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/load_fam.py

TITLE = "喷淋布点与连管"
FT = 304.8
MODES = ["布喷头并连管", "只布喷头"]
WHERE = [("居中", "mid"), ("靠左/下", "left"), ("靠右/上", "right")]


def type_name(t):
    p = t.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM)
    if p is None or not p.AsString():
        p = t.get_Parameter(DB.BuiltInParameter.ALL_MODEL_TYPE_NAME)
    return (p.AsString() if p is not None else "") or ""


HEAD_WHY = "请选「基于标高」放置的喷头族，基于面或天花板的放不了。"


def head_ok(s):
    return s.Family.FamilyPlacementType == DB.FamilyPlacementType.OneLevelBased


def head_name(s):
    return s.FamilyName + "：" + type_name(s)


def head_types(doc):
    """能直接按标高放的喷头类型；基于面、天花板的放不了，数出来告诉用户。"""
    ok, other = [], 0
    for s in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Sprinklers).OfClass(DB.FamilySymbol):
        if head_ok(s):
            ok.append((head_name(s), s))
        else:
            other += 1
    return sorted(ok, key=lambda x: natural_key(x[0])), other


def room_items(doc, view):
    """当前模型和链接模型里的房间：[(显示名, 房间, 变换)]。平面视图里只列本层的。"""
    out = []
    lv = getattr(view, "GenLevel", None)
    src = [(doc, DB.Transform.Identity, "")]
    for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
        d = l.GetLinkDocument()
        if d is not None:
            src.append((d, l.GetTotalTransform(), d.Title))
    for d, tr, name in src:
        for r in DB.FilteredElementCollector(d).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
            if r.Area <= 0 or r.Level is None:
                continue
            z = room_z(r, tr)
            if lv is not None and abs(z - lv.ProjectElevation) > 1.0:
                continue
            out.append(("%s %s（%s，%.0f m²）%s" % (r.Number, room_name(r), r.Level.Name, r.Area * 0.09290304, " · 链接 " + name if name else ""), r, tr))
    return sorted(out, key=lambda x: natural_key(x[0]))


def room_name(r):
    p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    return (p.AsString() if p is not None else "") or ""


def room_z(r, tr):
    return tr.OfPoint(DB.XYZ(0, 0, r.Level.ProjectElevation)).Z


def room_loops(r, tr):
    """房间边界（毫米，当前项目坐标），外圈在前。"""
    loops = []
    for segs in r.GetBoundarySegments(DB.SpatialElementBoundaryOptions()) or []:
        pts = []
        for s in segs:
            ps = list(s.GetCurve().Tessellate())
            for p in ps[:-1]:
                q = tr.OfPoint(p)
                pts.append((q.X * FT, q.Y * FT))
        if len(pts) >= 3:
            loops.append(pts)
    loops.sort(key=lambda l: -abs(signed_area(l)))
    return loops


def level_at(doc, z):
    """当前项目里高度最接近、且不高于 z 太多的标高。"""
    lvs = list(DB.FilteredElementCollector(doc).OfClass(DB.Level))
    if not lvs:
        return None
    return min(lvs, key=lambda l: abs(l.ProjectElevation - z))


def free_conn(e):
    """喷头上没接东西的水管接口。"""
    m = getattr(e, "MEPModel", None)
    if m is None or m.ConnectorManager is None:
        return None
    for c in m.ConnectorManager.Connectors:
        if c.Domain == DB.Domain.DomainPiping and not c.IsConnected:
            return c
    return None


def ask(doc, heads, ptypes, stypes, saved, only_pipe, note=""):
    """设置窗口。only_pipe=True 时只有连管那半。heads 是 [(名称, 类型)]，当场载入的会加进去。返回 dict 或 None。"""
    f = WF.Form()
    f.Text = TITLE + ("：给选中的喷头连管" if only_pipe else "")
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    box = {}
    y = [12]

    def combo(key, lab, names, w=420):
        ui_lbl(f, lab, 14, y[0], 180)
        c = ui_combo(f, names, 200, y[0], w)
        if names:
            c.SelectedIndex = names.index(saved[key]) if saved.get(key) in names else 0
        box[key] = c
        y[0] += 32

    def text(key, lab, dft, note="", w=80):
        ui_lbl(f, lab, 14, y[0], 180)
        box[key] = ui_text(f, saved.get(key, dft), 200, y[0], w)
        if note:
            ui_lbl(f, note, 210 + w, y[0], 410 - w)
        y[0] += 30
    if not only_pipe:
        combo("mode", "做什么", MODES if ptypes and stypes else MODES[1:])
        combo("head", "喷头类型", [h[0] for h in heads], 330)

        def more():
            new = sorted(((head_name(s), s) for s in lf_ask(doc, DB.BuiltInCategory.OST_Sprinklers, head_ok, HEAD_WHY, TITLE)), key=lambda x: natural_key(x[0]))
            have = set(h[0] for h in heads)
            heads.extend(n for n in new if n[0] not in have)
            lf_put(box["head"], [n[0] for n in new])
        ui_btn(f, "载入族…", 538, y[0] - 33, 82, 26, cb=more)
        if note:
            ui_lbl(f, note, 200, y[0] - 2, 420)
            y[0] += 26
        text("sx", "支管上喷头最大间距（mm）", "3600", "间距、离墙默认值只是常见取值，请按设计填")
        text("sy", "支管之间最大间距（mm）", "3600")
        text("wmax", "离墙最大（mm）", "1800")
        text("wmin", "离墙、离柱最小（mm）", "100")
        text("smin", "喷头之间最小（mm）", "1800", "比这近的会在预览里提醒")
        text("zh", "喷头高度（离本层标高，mm）", "2700")
        combo("dir", "支管方向", ["沿房间长边", "沿房间短边"])
    if ptypes and stypes:
        combo("ptype", "管道类型", ptypes)
        combo("stype", "管道系统", stypes)
        text("zp", "支管主管中心高度（mm）", "3100", "离本层标高")
        text("dn", "管径（带几个喷头=DN）", "1=25,3=32,4=40,8=50,12=65,32=80,64=100", "", 420)
        ui_lbl(f, "只按带的喷头个数选管径，不是水力计算，请按设计核对。", 200, y[0] - 2, 420)
        y[0] += 26
        text("drop", "接喷头的短管管径", "25")
        combo("where", "主管位置", [w[0] for w in WHERE])
        combo("feed", "主管进水端", ["左/下端", "右/上端"])
    f.ClientSize = SD.Size(640, y[0] + 52)
    ok = ui_btn(f, "预览", 420, y[0] + 10, 100, 30)
    ok.DialogResult = WF.DialogResult.OK
    ca = ui_btn(f, "取消", 526, y[0] + 10, 100, 30)
    ca.DialogResult = WF.DialogResult.Cancel
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    while True:
        if f.ShowDialog() != WF.DialogResult.OK:
            return None
        if only_pipe or box["head"].SelectedIndex >= 0:
            break
        forms.alert("还没有喷头族，请点「载入族…」选一个 .rfa 文件。", title=TITLE)
    return dict((k, ("%s" % c.SelectedItem) if isinstance(c, WF.ComboBox) else c.Text.strip()) for k, c in box.items())


def preview(jobs, intro, ok_text):
    """平面预览：左边房间列表，右边画边界、喷头、管线。返回是否确认。"""
    f = WF.Form()
    f.Text = TITLE + "：预览"
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(1000, 640)
    A = WF.AnchorStyles
    lb = WF.Label()
    lb.Text = intro
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(976, 60)
    lb.Anchor = A.Top | A.Left | A.Right
    f.Controls.Add(lb)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.FullRowSelect = True
    lv.HideSelection = False
    lv.MultiSelect = False
    lv.Location = SD.Point(12, 74)
    lv.Size = SD.Size(400, 512)
    lv.Anchor = A.Top | A.Bottom | A.Left
    for h, w in (("房间", 170), ("喷头", 46), ("提醒", 170)):
        lv.Columns.Add(h, w)
    for j in jobs:
        it = WF.ListViewItem(j["name"])
        it.SubItems.Add("%d" % sum(len(r) for r in j["rows"]))
        it.SubItems.Add(j["warn"])
        if j["warn"]:
            it.ForeColor = SD.Color.FromArgb(200, 90, 0)
        lv.Items.Add(it)
    f.Controls.Add(lv)
    pn = WF.PictureBox()
    pn.Location = SD.Point(420, 74)
    pn.Size = SD.Size(568, 512)
    pn.Anchor = A.Top | A.Bottom | A.Left | A.Right
    pn.BackColor = SD.Color.White
    pn.BorderStyle = WF.BorderStyle.FixedSingle
    f.Controls.Add(pn)

    def draw(s, e):
        try:
            i = lv.SelectedIndices[0] if lv.SelectedIndices.Count else 0
            j = jobs[i]
            pts = [p for l in j["loops"] for p in l] + [p for r in j["rows"] for p in r]
            x0, x1 = min(p[0] for p in pts) - 600, max(p[0] for p in pts) + 600
            y0, y1 = min(p[1] for p in pts) - 600, max(p[1] for p in pts) + 600
            k = min(pn.ClientSize.Width / float(x1 - x0), pn.ClientSize.Height / float(y1 - y0))
            ox = (pn.ClientSize.Width - (x1 - x0) * k) / 2.0
            oy = (pn.ClientSize.Height - (y1 - y0) * k) / 2.0

            def P(p):
                return SD.PointF(System.Single(ox + (p[0] - x0) * k), System.Single(oy + (y1 - p[1]) * k))
            g = e.Graphics
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias
            wall = SD.Pen(SD.Color.FromArgb(90, 90, 90), System.Single(2))
            for l in j["loops"]:
                for a in range(len(l)):
                    g.DrawLine(wall, P(l[a]), P(l[(a + 1) % len(l)]))
            if j["plan"]:
                for a, b, dn, n, kind in j["plan"]["segs"]:
                    pen = SD.Pen(SD.Color.FromArgb(217, 60, 60) if kind == "main" else SD.Color.FromArgb(40, 130, 220), System.Single(3 if kind == "main" else 2))
                    g.DrawLine(pen, P(a), P(b))
            br = SD.SolidBrush(SD.Color.FromArgb(220, 120, 0))
            for r in j["rows"]:
                for p in r:
                    c = P(p)
                    g.FillEllipse(br, System.Single(c.X - 4), System.Single(c.Y - 4), System.Single(8), System.Single(8))
        except Exception:
            print("预览画图出错：" + traceback.format_exc())
    pn.Paint += draw
    pn.Resize += lambda s, e: pn.Invalidate()
    lv.SelectedIndexChanged += lambda s, e: pn.Invalidate()
    nt = ui_lbl(f, "橙点 = 喷头，蓝线 = 支管，红线 = 主管。画面已按房间方向摆正。", 12, 598, 560)
    nt.Anchor = A.Bottom | A.Left
    ok = ui_btn(f, ok_text, 780, 598, 100, 30)
    ok.DialogResult = WF.DialogResult.OK
    ok.Anchor = A.Bottom | A.Right
    ca = ui_btn(f, "取消", 888, 598, 100, 30)
    ca.DialogResult = WF.DialogResult.Cancel
    ca.Anchor = A.Bottom | A.Right
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    return f.ShowDialog() == WF.DialogResult.OK


def put_head(doc, sym, level, x, y, z):
    """x y z 是项目坐标（英尺）。按标高放的族，NewFamilyInstance 的 Z 是离标高的高度。"""
    e = doc.Create.NewFamilyInstance(DB.XYZ(x, y, z - level.ProjectElevation), sym, level, DB.Structure.StructuralType.NonStructural)
    return e


def fix_z(doc, e, z):
    """放完核对高度，差了就挪到位（个别族的基准不在标高上）。"""
    dz = z - e.Location.Point.Z
    if abs(dz) > 1.0 / FT:
        DB.ElementTransformUtils.MoveElement(doc, e.Id, DB.XYZ(0, 0, dz))


def conn_near(pipe, p):
    best = None
    for c in pipe.ConnectorManager.Connectors:
        if c.ConnectorType != DB.ConnectorType.End:
            continue
        d = c.Origin.DistanceTo(p)
        if best is None or d < best[0]:
            best = (d, c)
    return best[1]


def make_pipes(doc, job, o, bad):
    """按 job['plan'] 生成管道和管件。job['head_at'][(x, y)] = 喷头。返回 (管数, 管件数)。"""
    ang, zp, level = job["ang"], job["zp"], job["level"]

    def W(p):
        q = rot(p, ang)
        return DB.XYZ(q[0] / FT, q[1] / FT, zp)

    def pipe(a, b, dn):
        e = DB.Plumbing.Pipe.Create(doc, o["stype"].Id, o["ptype"].Id, level.Id, a, b)
        e.get_Parameter(DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(dn / FT)
        return e
    plan = job["plan"]
    pipes = [pipe(W(a), W(b), dn) for a, b, dn, _n, _k in plan["segs"]]
    drops = {}
    for h in plan["heads"]:
        e = job["head_at"].get(h)
        c = free_conn(e) if e is not None else None
        if c is None:
            bad.append("喷头没有空着的水管接口，没接：ID %s" % (thl_eid(e.Id) if e is not None else "?"))
            continue
        q = c.Origin
        w = W(h)
        if math.hypot(q.X - w.X, q.Y - w.Y) * FT > 5.0:
            bad.append("喷头接口不在喷头中心上方，没接：ID %s" % thl_eid(e.Id))
            continue
        if abs(q.Z - zp) * FT < 100.0:
            bad.append("喷头接口离支管不到 100 mm，放不下弯头，没接：ID %s" % thl_eid(e.Id))
            continue
        drops[h] = (pipe(q, w, o["drop"]), c, e)
    doc.Regenerate()
    nfit = 0

    def tried(fn, what):
        st = DB.SubTransaction(doc)
        st.Start()
        try:
            fn()
            st.Commit()
            return True
        except Exception as ex:
            if st.HasStarted() and not st.HasEnded():
                st.RollBack()
            bad.append("%s：%s" % (what, ("%s" % ex).split("\n")[0][:90]))
            return False
    for p, ids, is_head in joints(plan):
        w = W(p)
        items = [pipes[i] for i in ids]
        if p in drops:
            items.append(drops[p][0])
        if len(items) < 2:
            continue
        cs = [conn_near(x, w) for x in items]
        dirs = []
        for x in items:
            c = x.Location.Curve
            a, b = c.GetEndPoint(0), c.GetEndPoint(1)
            if a.DistanceTo(w) > b.DistanceTo(w):
                a, b = b, a
            n = a.DistanceTo(b)
            dirs.append(((b.X - a.X) / n, (b.Y - a.Y) / n, (b.Z - a.Z) / n))
        run, rest = run_and_branch(dirs)
        if len(items) == 2:
            if run is None:
                fn, what = (lambda: doc.Create.NewElbowFitting(cs[0], cs[1])), "弯头"
            elif abs(cs[0].Radius - cs[1].Radius) > 1e-6:
                fn, what = (lambda: doc.Create.NewTransitionFitting(cs[0], cs[1])), "变径"
            else:
                fn, what = (lambda: doc.Create.NewUnionFitting(cs[0], cs[1])), "直通"
        elif len(items) == 3 and run is not None:
            fn, what = (lambda: doc.Create.NewTeeFitting(cs[run[0]], cs[run[1]], cs[rest[0]])), "三通"
        elif len(items) == 4 and run is not None:
            fn, what = (lambda: doc.Create.NewCrossFitting(cs[run[0]], cs[run[1]], cs[rest[0]], cs[rest[1]])), "四通"
        else:
            bad.append("这个接头的管线方向不规则，没加管件")
            continue
        nfit += 1 if tried(fn, "加%s失败" % what) else 0
    for h, (d, c, e) in drops.items():
        k = conn_near(d, c.Origin)

        def link():
            if abs(k.Radius - c.Radius) > 1e-6:
                doc.Create.NewTransitionFitting(k, c)
            else:
                k.ConnectTo(c)
        nfit += 1 if tried(link, "短管接喷头失败（ID %s）" % thl_eid(e.Id)) else 0
    return len(pipes) + len(drops), nfit


def set_plan(job, o):
    """给一个 job 算管网，返回提醒文字列表。"""
    xm, linked = pick_main([[(p[0], p[1]) for p in r] for r in job["rows"]], o["where"], 400.0, job.get("spans"))
    job["plan"] = plan_pipes(job["rows"], xm, linked, o["dn"], o["feed"])
    w = []
    if len(linked) < len(job["rows"]):
        w.append("%d 根支管够不到主管" % (len(job["rows"]) - len(linked)))
    if job["loops"]:
        out = 0
        for a, b, _dn, _n, kind in job["plan"]["segs"]:
            n = max(2, int(math.hypot(b[0] - a[0], b[1] - a[1]) / 200.0))
            # 主管进水端伸出去的那截不查
            if kind == "main" and abs(b[1] - a[1]) <= 501.0:
                continue
            if any(not inside(job["loops"], (a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n)) for k in range(1, n)):
                out += 1
        if out:
            w.append("%d 段管穿过柱子或墙" % out)
    return w


def number(o, key, name, low=0.0):
    try:
        v = float(o[key])
    except Exception:
        raise ValueError("「%s」要填数字，现在是「%s」" % (name, o[key]))
    if v <= low:
        raise ValueError("「%s」要大于 %g" % (name, low))
    return v


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    cat = int(DB.BuiltInCategory.OST_Sprinklers)
    old = [e for e in sel if e is not None and e.Category is not None and thl_eid(e.Category.Id) == cat and isinstance(e, DB.FamilyInstance)]
    only = bool(old)
    ptypes = sorted([(type_name(t), t) for t in DB.FilteredElementCollector(doc).OfClass(DB.Plumbing.PipeType)], key=lambda x: natural_key(x[0]))
    fire = ("FireProtect",)
    stypes = [(type_name(t), t) for t in DB.FilteredElementCollector(doc).OfClass(DB.Plumbing.PipingSystemType)]
    stypes.sort(key=lambda x: (0 if ("%s" % x[1].SystemClassification).startswith(fire) or "喷" in x[0] else 1, natural_key(x[0])))
    heads, other = ([], 0) if only else head_types(doc)
    if only and not (ptypes and stypes):
        forms.alert("项目里没有管道类型或管道系统，连不了管。请用带机电设置的样板。", title=TITLE)
        return
    note = ""
    if not only and not heads:
        note = "项目里有 {} 个喷头类型，但都基于面或天花板，放不了。".format(other) if other else "项目里还没有喷头族，点右边的按钮载入。"
    rooms = []
    if not only:
        rc = int(DB.BuiltInCategory.OST_Rooms)
        rooms = [(e.Number + " " + room_name(e), e, DB.Transform.Identity) for e in sel
                 if e is not None and e.Category is not None and thl_eid(e.Category.Id) == rc and e.Area > 0]
        if not rooms:
            items = room_items(doc, view)
            if not items:
                forms.alert("没有找到已放置的房间（当前模型和已载入的链接都找过了，平面视图里只找本层的）。", title=TITLE)
                return
            names = forms.SelectFromList.show([i[0] for i in items], title="给哪些房间布喷头（可按 Ctrl / Shift 多选）", button_name="下一步", multiselect=True)
            if not names:
                return
            pick = set(names)
            rooms = [i for i in items if i[0] in pick]
    cfg = script.get_universal_data_file("sprinkler-layout", "json")
    saved = {}
    try:
        with io.open(cfg, "r", encoding="utf-8") as fh:
            saved = json.load(fh)
    except Exception:
        pass
    raw = ask(doc, heads, [p[0] for p in ptypes], [s[0] for s in stypes], saved, only, note)
    if raw is None:
        return
    pipes_on = only or raw.get("mode") == MODES[0]
    o = {}
    try:
        if not only:
            for k, n, low in (("sx", "支管上喷头最大间距", 500), ("sy", "支管之间最大间距", 500), ("wmax", "离墙最大", 0), ("wmin", "离墙最小", 0),
                              ("smin", "喷头之间最小", 0), ("zh", "喷头高度", 0)):
                o[k] = number(raw, k, n, low)
            if o["wmin"] >= o["wmax"]:
                raise ValueError("「离墙最小」要小于「离墙最大」")
            o["sym"] = dict(heads)[raw["head"]]
        if pipes_on:
            o["zp"] = number(raw, "zp", "支管主管中心高度")
            o["drop"] = number(raw, "drop", "短管管径")
            o["dn"] = parse_dn(raw["dn"])
            o["ptype"], o["stype"] = dict(ptypes)[raw["ptype"]], dict(stypes)[raw["stype"]]
            o["where"] = dict(WHERE)[raw["where"]]
            o["feed"] = "low" if raw["feed"].startswith("左") else "high"
            if not only and abs(o["zp"] - o["zh"]) < 150:
                raise ValueError("支管高度和喷头高度至少差 150 mm，才放得下短管和弯头")
    except ValueError as ex:
        forms.alert("%s。" % ex, title=TITLE)
        return
    saved.update(raw)
    try:
        with io.open(cfg, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(saved, ensure_ascii=False))
    except Exception:
        print("设置没存上：" + traceback.format_exc())

    jobs, skipped = [], []
    if only:
        byz = {}
        for e in old:
            c = free_conn(e)
            if c is None or not isinstance(e.Location, DB.LocationPoint):
                skipped.append("%s" % thl_eid(e.Id))
                continue
            lv = doc.GetElement(e.LevelId) or level_at(doc, e.Location.Point.Z - 1500 / FT)
            byz.setdefault(thl_eid(lv.Id), []).append((c.Origin.X * FT, c.Origin.Y * FT, e))
        for lid, pts in byz.items():
            level = doc.GetElement(thl_make_eid(lid))
            ang = heads_angle(pts)
            loc = [rot(p, -ang) + (p[2],) for p in pts]
            grouped = group_rows(loc)
            rows, at = [], {}
            for r in grouped:
                y = r[0][1]
                rows.append([(p[0], y) for p in r])
                for p in r:
                    at[(p[0], y)] = p[2]
            jobs.append({"name": "已选喷头 · " + level.Name, "loops": [], "rows": rows, "ang": ang, "level": level, "head_at": at, "check": {}})
    else:
        for name, r, tr in rooms:
            loops = room_loops(r, tr)
            level = level_at(doc, room_z(r, tr))
            if not loops or level is None:
                skipped.append(name)
                continue
            ang = main_angle(loops[0])
            fr = [rot(p, -ang) for p in loops[0]]
            w = max(p[0] for p in fr) - min(p[0] for p in fr)
            h = max(p[1] for p in fr) - min(p[1] for p in fr)
            if (h > w) == (raw["dir"] == "沿房间长边"):
                ang += math.pi / 2.0
            rows, fl = layout(loops, ang, o["sx"], o["sy"], o["wmax"], o["wmin"])
            if not rows:
                skipped.append(name)
                continue
            spans = []
            for row in rows:
                iv = scan(fl, row[0][1])
                spans.append((min(a for a, _b in iv), max(b for _a, b in iv)) if iv else (row[0][0], row[-1][0]))
            jobs.append({"name": name, "loops": fl, "rows": rows, "ang": ang, "level": level, "spans": spans,
                         "z0": room_z(r, tr), "check": check_layout(rows, fl, o["sx"], o["sy"], o["wmin"], o["smin"])})
    if not jobs:
        forms.alert("没有可以布置的内容：" + "、".join(skipped[:10]), title=TITLE)
        return
    for j in jobs:
        w = []
        c = j["check"]
        if c.get("gap", 0) >= 0.3:
            w.append("约 %.1f m² 离喷头偏远" % c["gap"])
        if c.get("wall"):
            w.append("%d 个离墙太近" % c["wall"])
        if c.get("close"):
            w.append("%d 个靠得太近" % c["close"])
        j["plan"] = None
        if pipes_on:
            w += set_plan(j, o)
            j["zp"] = (j["z0"] if "z0" in j else j["level"].ProjectElevation) + o["zp"] / FT
        j["warn"] = "；".join(w)
    total = sum(len(r) for j in jobs for r in j["rows"])
    npipe = sum(len(j["plan"]["segs"]) for j in jobs if j["plan"])
    intro = "{} 处，喷头 {} 个".format(len(jobs), total) + ("，支管主管 {} 段（管径只按喷头个数选）".format(npipe) if pipes_on else "") + \
        "。有提醒的 {} 处，点左边的房间看图。".format(len([j for j in jobs if j["warn"]])) + \
        ("\n跳过：" + "、".join(skipped[:8]) if skipped else "") + "\n没有避让梁、风管、灯具；没有做水力计算，间距和管径请由设计确认。"
    if not preview(jobs, intro, "生成"):
        return
    bad, np, nf, nh = [], 0, 0, 0
    with revit.Transaction(TITLE):
        if not only:
            if not o["sym"].IsActive:
                o["sym"].Activate()
                doc.Regenerate()
            made = []
            for j in jobs:
                j["head_at"] = {}
                z = j["z0"] + o["zh"] / FT
                for r in j["rows"]:
                    for p in r:
                        q = rot(p, j["ang"])
                        e = put_head(doc, o["sym"], j["level"], q[0] / FT, q[1] / FT, z)
                        j["head_at"][p] = e
                        made.append((e, z))
                        nh += 1
            doc.Regenerate()
            for e, z in made:
                fix_z(doc, e, z)
            doc.Regenerate()
        if pipes_on:
            with forms.ProgressBar("正在连管 {value} / {max_value}") as pb:
                for i, j in enumerate(jobs):
                    pb.update_progress(i, len(jobs))
                    a, b = make_pipes(doc, j, o, bad)
                    np += a
                    nf += b
    msg = ["完成：" + ("放了 {} 个喷头".format(nh) if nh else "给 {} 个喷头连管".format(total)) + ("，生成 {} 根管、接好 {} 处接头。".format(np, nf) if pipes_on else "。")]
    if bad:
        cnt = {}
        for b in bad:
            cnt[b] = cnt.get(b, 0) + 1
        msg += ["", "{} 处没接上：".format(len(bad))] + ["· " + k + ("（{} 处）".format(n) if n > 1 else "") for k, n in sorted(cnt.items(), key=lambda x: -x[1])[:10]]
        msg += ["", "加管件失败多半是管道类型的「布管系统配置」里没设对应的弯头、三通、变径族，可用「管件选择设置」插件设好再来。"]
    msg += ["", "主管留了 500 mm 的端头，请接到立管或干管上。不满意按 Ctrl+Z 一次撤销。" if pipes_on else "不满意按 Ctrl+Z 一次撤销。"]
    forms.alert("\n".join(msg), title=TITLE)


if __name__ == "__main__":
    main()
