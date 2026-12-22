# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "电缆占孔\n与长度"
__author__ = "tianheluo"
__doc__ = ("读一张电缆清单（起点井、终点井、外径、根数），沿模型里的排管、线管和桥架找最短路径，算出每段排管占了几孔、还剩几孔，桥架填充率，以及每根电缆的长度。\n"
           "不给清单也能用：列出每段排管的孔数、长度和孔·米。结果可导出 Excel、在视图里按占用率着色、定位构件。\n"
           "占孔和长度只按几何路径统计，不做载流量、牵引力计算，敷设方案请由设计确认。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）。坐标、长度单位都是毫米。
# ============================================================
import math
import re
import heapq

HEADERS = [("no", ("电缆编号", "编号", "回路编号", "回路", "电缆号")), ("spec", ("型号规格", "规格型号", "规格", "型号", "电缆规格")),
           ("od", ("外径(mm)", "外径", "电缆外径")), ("n", ("根数", "数量", "条数")), ("a", ("起点", "起点井", "起始井", "从")),
           ("b", ("终点", "终点井", "到")), ("via", ("途经", "途经井", "经过")), ("per", ("每孔根数", "每孔穿几根"))]
TEMPLATE_HEAD = ["电缆编号", "型号规格", "外径(mm)", "根数", "起点", "终点", "途经", "每孔根数"]


def holes_of(text):
    """从族名/类型名认孔数：「2层6孔排管」→6，「3x4排管」「3×4」→12；认不出返回 None。"""
    m = re.search(r"(\d+)\s*孔", text or "")
    if m:
        return int(m.group(1))
    m = re.search(r"(?<![\d.])(\d{1,2})\s*[x×X*]\s*(\d{1,2})(?![\d.])", text or "")
    return int(m.group(1)) * int(m.group(2)) if m else None


def bore_of(text):
    """从名字认孔径（mm）：Φ150、φ175、DN150、D150 → 150。只认 50~300。"""
    for m in re.finditer(r"(?:[ΦφØ∅⌀]|DN|dn|D|d)\s*(\d{2,3})(?!\d)", text or ""):
        v = int(m.group(1))
        if 50 <= v <= 300:
            return float(v)
    return None


def num(s, default=None):
    m = re.search(r"-?\d+(?:\.\d+)?", ("%s" % (s if s is not None else "")).replace(",", ""))
    return float(m.group(0)) if m else default


def norm_name(s):
    """井号比对用：去空格、统一大小写和横杠。"""
    return re.sub(r"\s+", "", "%s" % (s or "")).upper().replace("－", "-").replace("—", "-").replace("–", "-")


def parse_cables(rows):
    """Excel 的行 → ([电缆], [问题说明])。表头可以不在第一行，列顺序随意。"""
    head, hi = None, -1
    for i, r in enumerate(rows[:15]):
        cells = [re.sub(r"\s+", "", "%s" % c).replace("（", "(").replace("）", ")") for c in r]
        col = {}
        for key, names in HEADERS:
            for j, c in enumerate(cells):
                if c in names and j not in col.values():
                    col[key] = j
                    break
        if "a" in col and "b" in col:
            head, hi = col, i
            break
    if head is None:
        return [], ["没找到表头：至少要有「起点」「终点」两列"]
    out, bad = [], []
    for i, r in enumerate(rows[hi + 1:]):
        def cell(k):
            j = head.get(k)
            return ("%s" % r[j]).strip() if j is not None and j < len(r) else ""
        if not any(("%s" % c).strip() for c in r):
            continue
        line = hi + 2 + i
        a, b = cell("a"), cell("b")
        no = cell("no") or "第%d行" % line
        if not a or not b:
            bad.append("第 %d 行（%s）缺起点或终点，已跳过" % (line, no))
            continue
        n = num(cell("n"), 1)
        if n < 1:
            bad.append("第 %d 行（%s）根数写的是「%s」，已跳过" % (line, no, cell("n")))
            continue
        out.append({"no": no, "spec": cell("spec"), "od": num(cell("od"), 0.0), "n": int(n), "a": a, "b": b,
                    "via": [x for x in re.split(r"[>,，、;；→]+", cell("via")) if x.strip()],
                    "per": max(1, int(num(cell("per"), 1)))})
    return out, bad


def holes_need(c):
    return int(math.ceil(c["n"] / float(c["per"])))


# ---------- 路网 ----------
def _d3(a, b):
    return math.sqrt((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2)


def _on_seg(p, a, b):
    """点到线段最近点的参数 t（0~1）、距离、最近点。"""
    d = (b[0] - a[0], b[1] - a[1], b[2] - a[2])
    dd = d[0] ** 2 + d[1] ** 2 + d[2] ** 2
    t = 0.0 if dd < 1e-9 else max(0.0, min(1.0, ((p[0] - a[0]) * d[0] + (p[1] - a[1]) * d[1] + (p[2] - a[2]) * d[2]) / dd))
    q = (a[0] + d[0] * t, a[1] + d[1] * t, a[2] + d[2] * t)
    return t, _d3(p, q), q


def _in_box(p, box, grow, zgrow):
    return (box[0] - grow <= p[0] <= box[3] + grow and box[1] - grow <= p[1] <= box[4] + grow
            and box[2] - zgrow <= p[2] <= box[5] + zgrow)


def _box_gap(p, box):
    """点到平面矩形的距离；在里面时用到中心的距离换成很小的数，仍能比出谁更近。"""
    dx = max(box[0] - p[0], 0.0, p[0] - box[3])
    dy = max(box[1] - p[1], 0.0, p[1] - box[4])
    if dx or dy:
        return math.hypot(dx, dy)
    return math.hypot(p[0] - (box[0] + box[3]) / 2.0, p[1] - (box[1] + box[4]) / 2.0) * 1e-6


def _seg_box(a, b, box):
    """线段穿过平面矩形时返回中间那点的参数 t，不穿过返回 None（Liang–Barsky 裁剪，只看平面）。"""
    t0, t1 = 0.0, 1.0
    for k in (0, 1):
        d = b[k] - a[k]
        lo, hi = box[k], box[k + 3]
        if abs(d) < 1e-9:
            if a[k] < lo or a[k] > hi:
                return None
            continue
        u, v = (lo - a[k]) / d, (hi - a[k]) / d
        if u > v:
            u, v = v, u
        t0, t1 = max(t0, u), min(t1, v)
        if t0 > t1:
            return None
    return (t0 + t1) / 2.0


class Net(object):
    """路网：管段切成小边，端点并成节点。
    segs: [dict(id, a, b, extra=(起点附加长, 终点附加长), kind='hole'/'tray')]；wells: [dict(name, box, id)]；joins: [((段,端),(段,端))]"""

    def __init__(self, segs, wells, joins, well_tol=300.0, end_tol=100.0, equips=(), equip_tol=3000.0):
        self.segs = segs
        self.wells = wells
        self.parent = {}
        cuts = [[] for _ in segs]         # 每段中间的断点 [(t, 节点键)]
        for i in range(len(segs)):
            self._find((i, 0))
            self._find((i, 1))
        for x, y in joins:
            self._union(x, y)
        ends = [((i, e), s["a"] if e == 0 else s["b"]) for i, s in enumerate(segs) for e in (0, 1)]
        in_well = set()
        for k, p in ends:                 # 端头只归最近的一口井，免得把挨着的两口井连成一口
            best = None
            for wi, w in enumerate(wells):
                if _in_box(p, w["box"], well_tol, 1000.0):
                    d = _box_gap(p, w["box"])
                    if best is None or d < best[0]:
                        best = (d, wi)
            if best is not None:
                self._union(("w", best[1]), k)
                in_well.add(k)
        for wi, w in enumerate(wells):
            wk = ("w", wi)
            self._find(wk)
            box = w["box"]
            for i, s in enumerate(segs):
                if self._find((i, 0)) == self._find(wk) or self._find((i, 1)) == self._find(wk):
                    continue
                if max(s["a"][0], s["b"][0]) < box[0] or min(s["a"][0], s["b"][0]) > box[3] or \
                        max(s["a"][1], s["b"][1]) < box[1] or min(s["a"][1], s["b"][1]) > box[4]:
                    continue
                t = _seg_box(s["a"], s["b"], box)
                if t is not None:
                    z = s["a"][2] + (s["b"][2] - s["a"][2]) * t
                    if box[2] - 1000.0 <= z <= box[5] + 1000.0:
                        cuts[i].append((t, wk))
        # 端头对端头、端头对着别的管段中间（没有井的分支）
        grid = {}
        cell = 1000.0
        for k, p in ends:
            if k not in in_well:
                grid.setdefault((int(p[0] // cell), int(p[1] // cell)), []).append((k, p))
        for (gx, gy), lst in list(grid.items()):
            near = [q for dx in (-1, 0, 1) for dy in (-1, 0, 1) for q in grid.get((gx + dx, gy + dy), ())]
            for k, p in lst:
                for k2, p2 in near:
                    if k < k2 and _d3(p, p2) <= end_tol:
                        self._union(k, k2)
        for k, p in ends:
            if k in in_well:
                continue
            for i, s in enumerate(segs):
                if i == k[0] or min(s["a"][0], s["b"][0]) - end_tol > p[0] or max(s["a"][0], s["b"][0]) + end_tol < p[0] \
                        or min(s["a"][1], s["b"][1]) - end_tol > p[1] or max(s["a"][1], s["b"][1]) + end_tol < p[1]:
                    continue
                t, d, _q = _on_seg(p, s["a"], s["b"])
                if d <= end_tol and 1e-6 < t < 1 - 1e-6 and self._find((i, 0)) != self._find(k) and self._find((i, 1)) != self._find(k):
                    cuts[i].append((t, k))
        # 设备（配电箱等）接到最近的管段上，差的距离按横平竖直算
        links = []
        self.names = {}
        for wi, w in enumerate(wells):
            self.names.setdefault(norm_name(w["name"]), []).append(("w", wi))
        self.lonely = []
        for ei, q in enumerate(equips):
            ek = ("e", ei)
            self._find(ek)
            best = None
            for i, s in enumerate(segs):
                t, d, pt = _on_seg(q["p"], s["a"], s["b"])
                if best is None or d < best[0]:
                    best = (d, i, t, pt)
            if best is None or best[0] > equip_tol:
                self.lonely.append(q["name"])
                continue
            _d, i, t, pt = best
            if t <= 1e-6 or t >= 1 - 1e-6:
                at = (i, 0 if t < 0.5 else 1)
            else:
                at = ("c", ei)
                self._find(at)
                cuts[i].append((t, at))
            links.append((ek, at, sum(abs(q["p"][k] - pt[k]) for k in range(3))))
            self.names.setdefault(norm_name(q["name"]), []).append(ek)
        # 小边
        self.adj = {}
        self.edges = []       # (段序号或 None, 节点u, 节点v, 长度)
        for i, s in enumerate(segs):
            length = _d3(s["a"], s["b"])
            pts = [(0.0, (i, 0))] + sorted(cuts[i], key=lambda c: c[0]) + [(1.0, (i, 1))]
            ex = s.get("extra") or (0.0, 0.0)
            for j in range(len(pts) - 1):
                add = (ex[0] if j == 0 else 0.0) + (ex[1] if j == len(pts) - 2 else 0.0)
                self._edge(i, pts[j][1], pts[j + 1][1], (pts[j + 1][0] - pts[j][0]) * length + add)
        for u, v, d in links:
            self._edge(None, u, v, d)
        self.well_nodes = {}
        for wi in range(len(wells)):
            self.well_nodes.setdefault(self._find(("w", wi)), wi)

    def _find(self, k):
        p = self.parent
        if k not in p:
            p[k] = k
            return k
        r = k
        while p[r] != r:
            r = p[r]
        while p[k] != r:
            p[k], k = r, p[k]
        return r

    def _union(self, a, b):
        a, b = self._find(a), self._find(b)
        if a != b:
            self.parent[b] = a

    def _edge(self, i, u, v, length):
        u, v = self._find(u), self._find(v)
        if u == v:
            return
        n = len(self.edges)
        self.edges.append((i, u, v, length))
        self.adj.setdefault(u, []).append((v, n))
        self.adj.setdefault(v, []).append((u, n))

    def nodes_of(self, name):
        return [self._find(k) for k in self.names.get(norm_name(name), [])]

    def end_name(self, i, e):
        """第 i 段某一端接的井名；没接井返回空串。"""
        wi = self.well_nodes.get(self._find((i, e)))
        return self.wells[wi]["name"] if wi is not None else ""

    def path(self, a, b, allow=None, well_len=0.0):
        """a、b 是节点列表（重名的井取最近的）。allow(段序号) 为假的边不走。返回 (小边序号, 几何长度, 中途经过几口井)，不通返回 None。"""
        goal = set(b)
        dist = dict((n, 0.0) for n in a)
        prev = {}
        hq = [(0.0, i, n) for i, n in enumerate(a)]
        heapq.heapify(hq)
        cnt = len(hq)
        done = set()
        while hq:
            d, _c, u = heapq.heappop(hq)
            if u in done:
                continue
            done.add(u)
            if u in goal:
                out, x = [], u
                while x in prev:
                    x, e = prev[x]
                    out.append(e)
                out.reverse()
                mids, y = 0, u
                while y in prev:
                    y = prev[y][0]
                    if y in prev and y in self.well_nodes:
                        mids += 1
                return out, sum(self.edges[e][3] for e in out), mids
            step = well_len if (u in self.well_nodes and u in prev) else 0.0
            for v, e in self.adj.get(u, ()):
                if v in done:
                    continue
                si = self.edges[e][0]
                if allow is not None and si is not None and not allow(si):
                    continue
                nd = d + self.edges[e][3] + step
                if nd < dist.get(v, 1e30):
                    dist[v] = nd
                    prev[v] = (u, e)
                    cnt += 1
                    heapq.heappush(hq, (nd, cnt, v))
        return None


def area(od):
    return math.pi * od * od / 4.0


def route_all(net, cables, well_len=0.0, end_len=0.0, factor=1.0, avoid_full=False):
    """给每条电缆找路，累计每段占用。返回 (电缆结果, {段序号: dict(holes, area, cables)})。"""
    use = {}
    res = []

    def fits(c):
        need = holes_need(c)

        def ok(i):
            s = net.segs[i]
            if s["kind"] != "hole" or not s.get("holes"):
                return True
            return use.get(i, {}).get("holes", 0) + need <= s["holes"]
        return ok

    for c in cables:
        r = dict(c)
        r.update({"ok": False, "why": "", "len": None, "total": None, "route": "", "detour": False})
        res.append(r)
        stops = [c["a"]] + list(c["via"]) + [c["b"]]
        nodes = [net.nodes_of(x) for x in stops]
        miss = [stops[i] for i, n in enumerate(nodes) if not n]
        if miss:
            r["why"] = "模型里没找到（或附近没有排管/桥架）：" + "、".join(miss)
            continue
        legs, why, cur = [], "", nodes[0]
        detour = False
        for i in range(1, len(nodes)):
            leg = net.path(cur, nodes[i], fits(c) if avoid_full else None, well_len)
            if avoid_full:
                plain = net.path(cur, nodes[i], None, well_len)
                if leg is None and plain is not None:
                    leg, why = plain, "没有孔够用的路，按最短路算"
                elif leg is not None and plain is not None and leg[1] > plain[1] + 1:
                    detour = True
            if leg is None:
                why = "%s 到 %s 之间不连通" % (stops[i - 1], stops[i])
                legs = None
                break
            legs.append(leg)
            cur = nodes[i]
        r["why"] = why
        if legs is None:
            continue
        eds = [e for l in legs for e in l[0]]
        geo = sum(l[1] for l in legs)
        mids = sum(l[2] for l in legs) + len([n for n in nodes[1:-1] if any(x in net.well_nodes for x in n)])
        r["ok"], r["detour"] = True, detour
        r["len"] = geo
        r["wells"] = mids
        r["total"] = (geo + mids * well_len + 2 * end_len) * factor
        segs = []
        for e in eds:
            i = net.edges[e][0]
            if i is not None and (not segs or segs[-1] != i):
                segs.append(i)
        r["segs"] = segs
        first = [net.well_nodes[n] for n in nodes[0] if n in net.well_nodes]
        names = [net.wells[first[0]]["name"] if first else stops[0]]
        for e, u in walk_nodes(net, eds, nodes[0]):
            wi = net.well_nodes.get(u)
            if wi is not None and norm_name(net.wells[wi]["name"]) != norm_name(names[-1]):
                names.append(net.wells[wi]["name"])
        if norm_name(names[-1]) != norm_name(stops[-1]):
            names.append(stops[-1])
        r["route"] = " → ".join(names)
        for i in set(segs):
            u = use.setdefault(i, {"holes": 0, "area": 0.0, "cables": [], "maxod": 0.0, "nood": 0})
            u["holes"] += holes_need(c)
            u["area"] += c["n"] * area(c["od"])
            u["maxod"] = max(u["maxod"], c["od"])
            u["nood"] += 0 if c["od"] > 0 else 1
            u["cables"].append(c["no"] + ("×%d" % c["n"] if c["n"] > 1 else ""))
    return res, use


def walk_nodes(net, eds, starts):
    """沿小边走，依次给出 (小边, 走到的节点)。"""
    if not eds:
        return
    _i, u, v, _l = net.edges[eds[0]]
    cur = u if u in starts else v
    for e in eds:
        _i, u, v, _l = net.edges[e]
        cur = v if cur == u else u
        yield e, cur


def seg_state(s, u, spare=0.0, tray_max=40.0, bore_ratio=1.5):
    """一段的占用情况：(占用率% 或 None, 状态文字, 级别 0 正常 / 1 提醒 / 2 超了)。spare = 要留的备用孔比例（%）。"""
    u = u or {"holes": 0, "area": 0.0, "maxod": 0.0, "nood": 0}
    if s["kind"] == "hole":
        n = s.get("holes") or 0
        if not n:
            return None, "认不出孔数", 1
        pct = 100.0 * u["holes"] / n
        if u["holes"] > n:
            return pct, "孔不够，差 %d 孔" % (u["holes"] - n), 2
        bore = s.get("bore") or 0
        if u["maxod"] and bore and bore < bore_ratio * u["maxod"]:
            return pct, "孔径偏小：孔 %.0f，最粗电缆 %.0f" % (bore, u["maxod"]), 2
        if n - u["holes"] < n * spare / 100.0 - 1e-9:
            return pct, "备用孔不足 %.0f%%" % spare, 1
        return pct, "", 0
    a = (s.get("w") or 0) * (s.get("h") or 0)
    if a <= 0:
        return None, "读不到桥架宽高", 1
    pct = 100.0 * u["area"] / a
    if pct > tray_max + 1e-9:
        return pct, "填充率超过 %.0f%%" % tray_max, 2
    if u["nood"]:
        return pct, "有 %d 条电缆没填外径，填充率偏小" % u["nood"], 1
    return pct, "", 0


def bundle_conduits(segs, ends, gap=2000.0):
    """两口井之间并排的一束线管合成一段排管，孔数 = 根数。segs 里 conduit=True 的才合；
    ends[i] = (起点井, 终点井)，两头都在井里才合。返回 [段序号列表]，每组一段。"""
    groups = []
    for i, s in enumerate(segs):
        a, b = ends[i]
        if not s.get("conduit") or a is None or b is None or a == b:
            groups.append([i])
            continue
        key = tuple(sorted((a, b)))
        mid = tuple((s["a"][k] + s["b"][k]) / 2.0 for k in range(3))
        for g in groups:
            if isinstance(g, dict) and g["key"] == key and any(_d3(mid, m) <= gap for m in g["mids"]):
                g["ids"].append(i)
                g["mids"].append(mid)
                break
        else:
            groups.append({"key": key, "ids": [i], "mids": [mid]})
    return [g["ids"] if isinstance(g, dict) else g for g in groups]


# ============================================================
# Revit
# ============================================================
import traceback
import clr
clr.AddReference("System.Windows.Forms")
clr.AddReference("System.Drawing")
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from System.Collections.Generic import List
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/well_config.py
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

TITLE = "电缆占孔与长度"
FT = 304.8
BANK_PREFIXES = ("TELCO", "ELV", "LV-", "ELE-")      # 和「框选提量」认排管的规则一致（雨水沟不走电缆，不算）
WCFG = wcfg_load()


def mm(p):
    return (p.X * FT, p.Y * FT, p.Z * FT)


def mark_of(e):
    p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
    return (p.AsString() or "").strip() if p is not None else ""


def names_of(doc, e):
    t = doc.GetElement(e.GetTypeId())
    if t is None:
        return "", ""
    p = t.get_Parameter(DB.BuiltInParameter.SYMBOL_NAME_PARAM)
    return (t.FamilyName or ""), ((p.AsString() if p is not None else "") or "")


def param_num(doc, e, names, length):
    """按名字找实例或类型参数的数值；length=True 时换算成毫米。"""
    for o in (e, doc.GetElement(e.GetTypeId())):
        if o is None:
            continue
        for n in names:
            p = o.LookupParameter(n)
            if p is None or not p.HasValue:
                continue
            if p.StorageType == DB.StorageType.Integer:
                v = float(p.AsInteger())
            elif p.StorageType == DB.StorageType.Double:
                v = p.AsDouble() * (FT if length and thl_is_spec(p.Definition, "Length") else 1.0)
            else:
                v = num(p.AsString(), 0.0)
            if v > 0:
                return v
    return None


def bip_mm(e, bip):
    p = e.get_Parameter(bip)
    return p.AsDouble() * FT if p is not None and p.HasValue else 0.0


def is_bank(f, t):
    if f.startswith("雨水沟"):
        return False
    return any(f.upper().startswith(k) for k in BANK_PREFIXES) or "排管" in f + t or re.search(r"\d+\s*孔", f + " " + t) is not None


def seg_ends(e):
    loc = getattr(e, "Location", None)
    if not isinstance(loc, DB.LocationCurve):
        return None
    c = loc.Curve
    if not c.IsBound:
        return None
    return c.GetEndPoint(0), c.GetEndPoint(1)


def collect_segs(doc, default_bore):
    """排管（结构框架）、线管、桥架 → 段。"""
    out = []
    for e in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType():
        f, t = names_of(doc, e)
        if not is_bank(f, t):
            continue
        en = seg_ends(e)
        if en is None:
            continue
        n = param_num(doc, e, ("孔数", "管孔数", "总孔数"), False)
        out.append({"id": e.Id, "a": mm(en[0]), "b": mm(en[1]), "kind": "hole", "cls": "排管", "type": f + "：" + t,
                    "holes": int(n) if n else holes_of(f + " " + t),
                    "bore": param_num(doc, e, ("管内径", "孔径", "导管内径", "内径"), True) or bore_of(f + " " + t) or default_bore})
    for e in DB.FilteredElementCollector(doc).OfClass(DB.Electrical.Conduit):
        en = seg_ends(e)
        if en is not None:
            f, t = names_of(doc, e)
            out.append({"id": e.Id, "a": mm(en[0]), "b": mm(en[1]), "kind": "hole", "cls": "线管", "type": t, "holes": 1, "conduit": True,
                        "bore": bip_mm(e, DB.BuiltInParameter.RBS_CONDUIT_INNER_DIAM_PARAM) or default_bore})
    for e in DB.FilteredElementCollector(doc).OfClass(DB.Electrical.CableTray):
        en = seg_ends(e)
        if en is not None:
            f, t = names_of(doc, e)
            out.append({"id": e.Id, "a": mm(en[0]), "b": mm(en[1]), "kind": "tray", "cls": "桥架", "type": t,
                        "w": bip_mm(e, DB.BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM),
                        "h": bip_mm(e, DB.BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM)})
    return out


def mep_joins(doc, segs):
    """桥架、线管通过管件的连接关系：返回段端头之间的并联，并把端头到管件中心的长度补到段上。"""
    byid = {}
    for i, s in enumerate(segs):
        if s["cls"] in ("桥架", "线管"):
            byid[thl_eid(s["id"])] = i
    hub, joins = {}, []
    for eid, i in byid.items():
        s = segs[i]
        extra = [0.0, 0.0]
        e = doc.GetElement(s["id"])
        for c in e.ConnectorManager.Connectors:
            if c.ConnectorType != DB.ConnectorType.End:
                continue
            p = mm(c.Origin)
            k = 0 if _d3(p, s["a"]) <= _d3(p, s["b"]) else 1
            for r in c.AllRefs:
                o = r.Owner
                if o is None or thl_eid(o.Id) == eid or r.ConnectorType == DB.ConnectorType.Logical:
                    continue
                oid = thl_eid(o.Id)
                if oid in byid:
                    j = byid[oid]
                    q = mm(r.Origin)
                    joins.append(((i, k), (j, 0 if _d3(q, segs[j]["a"]) <= _d3(q, segs[j]["b"]) else 1)))
                elif isinstance(o, DB.FamilyInstance) and isinstance(o.Location, DB.LocationPoint) and o.MEPModel is not None:
                    extra[k] = _d3(p, mm(o.Location.Point))
                    if oid in hub:
                        joins.append((hub[oid], (i, k)))
                    else:
                        hub[oid] = (i, k)
                        # 管件直接接管件（弯头连弯头）：顺着再找，最多走 6 个
                        chain, seen = [o], set([oid])
                        while chain and len(seen) < 7:
                            x = chain.pop()
                            for xc in x.MEPModel.ConnectorManager.Connectors:
                                for xr in xc.AllRefs:
                                    y = xr.Owner
                                    if isinstance(y, DB.FamilyInstance) and y.MEPModel is not None and \
                                            y.MEPModel.ConnectorManager is not None and thl_eid(y.Id) not in seen:
                                        yid = thl_eid(y.Id)
                                        seen.add(yid)
                                        chain.append(y)
                                        if yid in hub:
                                            joins.append((hub[yid], (i, k)))
                                        else:
                                            hub[yid] = (i, k)
        s["extra"] = tuple(extra)
    return joins


EQUIP_CATS = ("OST_ElectricalEquipment", "OST_ElectricalFixtures", "OST_MechanicalEquipment", "OST_SpecialityEquipment")


def collect_nodes(doc, wanted):
    """井（按井号系列、族名含「井」，或清单里写到的标记）和设备（只要清单里写到的）。"""
    wells, equips = [], []
    for name in ("OST_GenericModel", "OST_StructuralFoundation", "OST_Site"):
        for e in DB.FilteredElementCollector(doc).OfCategory(getattr(DB.BuiltInCategory, name)).OfClass(DB.FamilyInstance):
            if e.SuperComponent is not None:
                continue
            m = mark_of(e)
            if not m:
                continue
            f, t = names_of(doc, e)
            if not (norm_name(m) in wanted or "井" in f or wcfg_series_of(m, WCFG, True) is not None):
                continue
            bb = e.get_BoundingBox(None)
            if bb is not None:
                wells.append({"name": m, "id": e.Id, "box": mm(bb.Min) + mm(bb.Max)})
    for name in EQUIP_CATS:
        for e in DB.FilteredElementCollector(doc).OfCategory(getattr(DB.BuiltInCategory, name)).OfClass(DB.FamilyInstance):
            m = mark_of(e)
            if m and norm_name(m) in wanted and isinstance(e.Location, DB.LocationPoint):
                bb = e.get_BoundingBox(None)
                p = mm(e.Location.Point) if bb is None else tuple((x + y) / 2.0 for x, y in zip(mm(bb.Min), mm(bb.Max)))
                equips.append({"name": m, "id": e.Id, "p": p})
    return wells, equips


def ask_options(saved):
    """设置窗口。返回 dict 或 None。"""
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.ClientSize = SD.Size(640, 400)
    ui_lbl(f, "电缆清单（xlsx，可不填，只统计孔数和长度）：", 14, 10, 500)
    path = ui_text(f, saved.get("path", ""), 14, 36, 430)
    out = {}

    def pick():
        p = forms.pick_file(file_ext="xlsx", title="选择电缆清单")
        if p:
            path.Text = p

    def tpl():
        out["template"] = True
        f.DialogResult = WF.DialogResult.OK
    ui_btn(f, "浏览…", 450, 34, 80, 28, pick)
    ui_btn(f, "生成模板", 536, 34, 90, 28, tpl)
    boxes = {}
    rows = [("bore", "认不出孔径时按多少算（mm）", "150", "排管族名里带 Φ150、DN150 的自动认"),
            ("spare", "备用孔至少留（%）", "20", "剩余孔少于这个比例就提醒"),
            ("tray", "桥架填充率上限（%）", "40", "按电缆截面积之和 ÷ 桥架宽×高"),
            ("ratio", "孔径至少是电缆外径的几倍", "1.5", "外径没填的不检查"),
            ("well", "每经过一口井加长（m）", "2", "电缆在井里绕行的长度"),
            ("end", "两端各预留（m）", "3", "接头、终端用"),
            ("extra", "总长再加裕量（%）", "0", "")]
    y = 76
    for key, lab, dft, note in rows:
        ui_lbl(f, lab, 14, y, 210)
        boxes[key] = ui_text(f, saved.get(key, dft), 228, y, 70)
        ui_lbl(f, note, 308, y, 320)
        y += 32
    ck = WF.CheckBox()
    ck.Text = "排管孔不够时，自动改走还有空孔的路（按清单从上到下排）"
    ck.Location = SD.Point(14, y + 2)
    ck.Size = SD.Size(600, 24)
    ck.Checked = bool(saved.get("avoid"))
    f.Controls.Add(ck)
    ok = ui_btn(f, "开始统计", 420, 358, 100, 30)
    ok.DialogResult = WF.DialogResult.OK
    ca = ui_btn(f, "取消", 526, 358, 100, 30)
    ca.DialogResult = WF.DialogResult.Cancel
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    if f.ShowDialog() != WF.DialogResult.OK:
        return None
    for k in boxes:
        out[k] = boxes[k].Text
    out["path"] = path.Text.strip().strip('"')
    out["avoid"] = bool(ck.Checked)
    return out


def save_template(wells):
    p = forms.save_file(file_ext="xlsx", default_name="电缆清单.xlsx", title="保存电缆清单模板")
    if not p:
        return
    names = sorted(set(w["name"] for w in wells), key=wcfg_natural_key)
    a, b = (names + ["A-01", "A-02"])[:2] if len(names) >= 2 else ("A-01", "A-02")
    rows = [TEMPLATE_HEAD, ["1W1", "YJV22-8.7/15kV-3x300", 90, 1, a, b, "", 1]]
    note = [["列", "怎么填"], ["外径(mm)", "电缆整体外径，用来算桥架填充率和检查孔径，可不填"], ["根数", "同一路径、同一规格的根数，不填按 1"],
            ["起点 / 终点", "井或配电箱的「标记」，和模型里一致"], ["途经", "要指定路线时填，多口井用 > 隔开，如 A-03>A-07；不填走最短路"],
            ["每孔根数", "一个孔穿几根，不填按 1；单芯三根穿一孔就填 3"]]
    xlsx_write(p, [("电缆清单", rows, {"widths": [12, 28, 10, 8, 12, 12, 20, 10]}), ("填写说明", note, {"widths": [16, 70]}),
                   ("模型里的井号", [["井号"]] + [[n] for n in names], {"widths": [16]})])
    forms.alert("模板已保存：\n" + p + "\n\n第一行是示例，删掉或改掉。填好后再运行一次本插件。", title=TITLE)


COLORS = {0: (92, 184, 92), 1: (240, 173, 78), 2: (217, 83, 79)}


def paint(doc, view, levels):
    """按状态给当前视图里的构件上色。levels: [(ElementId, 级别)]。"""
    solid = None
    for fp in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        if fp.GetFillPattern().IsSolidFill:
            solid = fp.Id
            break
    n = 0
    with revit.Transaction(TITLE + "：着色"):
        for eid, lv in levels:
            c = DB.Color(*[System.Byte(x) for x in COLORS[lv]])
            o = DB.OverrideGraphicSettings()
            o.SetProjectionLineColor(c)
            if solid is not None:
                if hasattr(o, "SetSurfaceForegroundPatternId"):
                    o.SetSurfaceForegroundPatternId(solid)
                    o.SetSurfaceForegroundPatternColor(c)
                else:
                    o.SetProjectionFillPatternId(solid)
                    o.SetProjectionFillColor(c)
            try:
                view.SetElementOverrides(eid, o)
                n += 1
            except Exception:
                print("着色失败 %s：%s" % (thl_eid(eid), traceback.format_exc()))
    return n


def show_result(tables, intro):
    """结果窗口：每张表一页。返回 (动作, 选中行的 Tag)；动作 = 'color' / 'select' / None。"""
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(1080, 640)
    A = WF.AnchorStyles
    lb = WF.Label()
    lb.Text = intro
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(1056, 62)
    lb.Anchor = A.Top | A.Left | A.Right
    f.Controls.Add(lb)
    tabs = WF.TabControl()
    tabs.Location = SD.Point(12, 74)
    tabs.Size = SD.Size(1056, 516)
    tabs.Anchor = A.Top | A.Bottom | A.Left | A.Right
    f.Controls.Add(tabs)
    views = []
    for name, heads, widths, rows, tags, lvls in tables:
        tp = WF.TabPage("%s（%d）" % (name, len(rows)))
        lv = WF.ListView()
        lv.View = WF.View.Details
        lv.FullRowSelect = True
        lv.GridLines = True
        lv.HideSelection = False
        lv.Dock = WF.DockStyle.Fill
        for h, w in zip(heads, widths):
            lv.Columns.Add(h, w)
        lv.BeginUpdate()
        for r, tag, lvl in list(zip(rows, tags, lvls))[:5000]:
            it = WF.ListViewItem("%s" % r[0])
            for c in r[1:]:
                it.SubItems.Add("%s" % ("" if c is None else c))
            it.Tag = tag
            if lvl:
                it.ForeColor = SD.Color.FromArgb(*COLORS[lvl])
            lv.Items.Add(it)
        lv.EndUpdate()
        tp.Controls.Add(lv)
        tabs.TabPages.Add(tp)
        views.append(lv)
    act = {"do": None, "tags": []}

    def export():
        p = forms.save_file(file_ext="xlsx", default_name="电缆占孔与长度.xlsx", title="导出 Excel")
        if not p:
            return
        try:
            xlsx_write(p, [(t[0], [t[1]] + t[3], {"widths": [max(8, w / 8) for w in t[2]]}) for t in tables])
            WF.MessageBox.Show("已导出：\n" + p, TITLE)
        except Exception as ex:
            WF.MessageBox.Show("导出失败（文件是不是正开着？）：%s" % ex, TITLE)

    def finish(what):
        lv = views[tabs.SelectedIndex]
        act["tags"] = [it.Tag for it in lv.SelectedItems]
        if what == "select" and not act["tags"]:
            WF.MessageBox.Show("先在表里点选一行或几行（可按 Ctrl 多选）。", TITLE)
            return
        act["do"] = what
        f.Close()
    for text, x, cb in (("导出 Excel", 12, export), ("在当前视图着色", 130, lambda: finish("color")), ("选中所选行的构件", 264, lambda: finish("select"))):
        b = ui_btn(f, text, x, 600, 110 if x == 12 else 126, 30, cb)
        b.Anchor = A.Bottom | A.Left
    cl = ui_btn(f, "关闭", 968, 600, 100, 30, f.Close)
    cl.Anchor = A.Bottom | A.Right
    ff_fit(f)
    f.ShowDialog()
    return act["do"], act["tags"]


def main():
    doc, uidoc = revit.doc, revit.uidoc
    saved = {}
    import io
    import json
    cfg = script.get_universal_data_file("bank-cable", "json")
    try:
        with io.open(cfg, "r", encoding="utf-8") as fh:
            saved = json.load(fh)
    except Exception:
        pass
    opt = ask_options(saved)
    if opt is None:
        return
    if opt.pop("template", False):
        save_template(collect_nodes(doc, set())[0])
        return
    v = {}
    for k, name in (("bore", "孔径"), ("spare", "备用孔比例"), ("tray", "填充率上限"), ("ratio", "孔径倍数"), ("well", "井内加长"), ("end", "两端预留"), ("extra", "裕量")):
        v[k] = num(opt[k])
        if v[k] is None or v[k] < 0:
            forms.alert("「{}」要填数字，现在是「{}」。".format(name, opt[k]), title=TITLE)
            return
    try:
        with io.open(cfg, "w", encoding="utf-8") as fh:
            fh.write(json.dumps(opt, ensure_ascii=False))
    except Exception:
        print("设置没存上：" + traceback.format_exc())

    cables, notes = [], []
    if opt["path"]:
        try:
            sheets = xlsx_read(opt["path"])
        except Exception as ex:
            forms.alert("读不了清单：{}\n\n请确认是 .xlsx 文件，并且没有被加密。".format(ex), title=TITLE)
            return
        for _n, rows in sheets:
            cables, notes = parse_cables(rows)
            if cables:
                break
        if not cables:
            forms.alert("清单里没有读到电缆。\n" + "\n".join(notes[:8]) + "\n\n可以先点「生成模板」照着填。", title=TITLE)
            return
    wanted = set(norm_name(x) for c in cables for x in [c["a"], c["b"]] + c["via"])
    segs = collect_segs(doc, v["bore"])
    if not segs:
        forms.alert("模型里没有找到排管（结构框架里名字带「排管」「N孔」的）、线管或桥架。\n只统计当前模型，不含链接模型。", title=TITLE)
        return
    wells, equips = collect_nodes(doc, wanted)
    joins = mep_joins(doc, segs)
    net = Net(segs, wells, joins)
    ends = [tuple(net.well_nodes.get(net._find((i, e))) for e in (0, 1)) for i in range(len(segs))]
    groups = bundle_conduits(segs, ends)
    if any(len(g) > 1 for g in groups):      # 并排线管合成一段后重建路网
        merged = []
        for g in groups:
            s = dict(segs[g[0]])
            s["ids"] = [segs[i]["id"] for i in g]
            if len(g) > 1:
                s["holes"], s["cls"] = len(g), "线管束"
                s["bore"] = min(segs[i]["bore"] for i in g)
            merged.append(s)
        new = {}
        for gi, g in enumerate(groups):
            for i in g:
                same = _d3(segs[i]["a"], segs[g[0]]["a"]) <= _d3(segs[i]["a"], segs[g[0]]["b"])
                new[i] = (gi, 0 if same else 1)
        joins = [((new[a[0]][0], a[1] ^ new[a[0]][1]), (new[b[0]][0], b[1] ^ new[b[0]][1])) for a, b in joins]
        segs = merged
    net = Net(segs, wells, joins, equips=equips)
    res, use = route_all(net, cables, v["well"] * 1000.0, v["end"] * 1000.0, 1.0 + v["extra"] / 100.0, opt["avoid"])

    rows, tags, lvls, levels = [], [], [], []
    for i, s in enumerate(segs):
        u = use.get(i)
        pct, why, lv = seg_state(s, u, v["spare"] if cables else 0.0, v["tray"], v["ratio"])
        ln = _d3(s["a"], s["b"]) / 1000.0
        ids = s.get("ids") or [s["id"]]
        hole = s["kind"] == "hole"
        size = ("孔径 %.0f" % s["bore"]) if hole else "%.0f×%.0f" % (s["w"], s["h"])
        n = s.get("holes")
        rows.append([net.end_name(i, 0) or "—", net.end_name(i, 1) or "—", s["cls"], s["type"], size, round(ln, 2), n if hole else "",
                     u["holes"] if (u and hole) else (0 if hole and cables else ""), (n - (u["holes"] if u else 0)) if (hole and n and cables) else "",
                     round(pct, 1) if (pct is not None and cables) else "", round(ln * n, 1) if (hole and n) else "", why,
                     "、".join(u["cables"]) if u else "", ",".join("%d" % thl_eid(x) for x in ids)])
        tags.append(ids)
        lvls.append(lv)
        for x in ids:
            levels.append((x, lv))
    order = sorted(range(len(rows)), key=lambda i: (-lvls[i], wcfg_natural_key(rows[i][0]), wcfg_natural_key(rows[i][1])))
    rows, tags, lvls = [rows[i] for i in order], [tags[i] for i in order], [lvls[i] for i in order]
    tables = []
    if cables:
        cr, ct, cl = [], [], []
        for r in res:
            why = r["why"] or ("最短路孔不够，已绕行" if r["detour"] else "")
            cr.append([r["no"], r["spec"], r["od"] or "", r["n"], holes_need(r), r["a"], r["b"], round(r["len"] / 1000.0, 1) if r["ok"] else "",
                       round(r["total"] / 1000.0, 1) if r["ok"] else "", round(r["total"] * r["n"] / 1000.0, 1) if r["ok"] else "", r["route"], why])
            ct.append([x for i in r.get("segs", []) for x in (segs[i].get("ids") or [segs[i]["id"]])])
            cl.append(2 if not r["ok"] else (1 if why else 0))
        tables.append(("电缆长度", ["电缆编号", "型号规格", "外径(mm)", "根数", "占孔", "起点", "终点", "路径长(m)", "单根长(m)", "合计长(m)", "路径", "问题"],
                       [80, 150, 64, 46, 46, 70, 70, 76, 76, 76, 220, 200], cr, ct, cl))
    tables.append(("排管与桥架", ["起点井", "终点井", "类别", "类型", "规格(mm)", "长度(m)", "总孔数", "已占孔", "剩余孔", "占用率(%)", "孔·米", "问题", "电缆", "构件ID"],
                   [70, 70, 56, 170, 80, 64, 56, 56, 56, 70, 64, 160, 160, 90], rows, tags, lvls))
    hm = sum(r[10] for r in rows if r[10] != "")
    intro = "排管/线管/桥架 {} 段，孔·米合计 {:.0f}。".format(len(segs), hm)
    if cables:
        okc = [r for r in res if r["ok"]]
        intro += "电缆 {} 条，算出 {} 条，电缆总长 {:.0f} m；没走通 {} 条。超限 {} 段，提醒 {} 段（红色 / 橙色）。".format(
            len(res), len(okc), sum(r["total"] * r["n"] for r in okc) / 1000.0, len(res) - len(okc), lvls.count(2), lvls.count(1))
    if notes:
        intro += "\n清单：" + "；".join(notes[:4]) + ("…" if len(notes) > 4 else "")
    if net.lonely:
        intro += "\n3 米内没有桥架或排管的设备：" + "、".join(net.lonely[:8])
    do, picked = show_result(tables, intro)
    if do == "select":
        ids = List[DB.ElementId]()
        for t in picked:
            for x in t:
                ids.Add(x)
        if ids.Count == 0:
            forms.alert("所选的行没有对应的构件（没走通的电缆没有路径）。", title=TITLE)
            return
        uidoc.Selection.SetElementIds(ids)
        uidoc.ShowElements(ids)
    elif do == "color":
        view = doc.ActiveView
        try:
            allowed = view.AreGraphicsOverridesAllowed()
        except Exception:
            allowed = False
        if not allowed:
            forms.alert("当前视图不能着色，请切到平面、剖面或三维视图再运行。", title=TITLE)
            return
        n = paint(doc, view, levels)
        forms.alert("已给 {} 个构件着色：绿 = 正常，橙 = 提醒，红 = 超限。\n\nCtrl+Z 可撤销，也可以用「清除视图图形替换」恢复。".format(n), title=TITLE)


if __name__ == "__main__":
    main()
