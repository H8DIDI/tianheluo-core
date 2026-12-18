# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管网\n纵断面图"
__author__ = "tianheluo"
__doc__ = ("选一路室外管线（雨水、污水、给水管道，或结构框架做的排管）和沿线的井，一键生成纵断面图：\n"
           "新建一张绘图视图，画出地面线、管顶管底线、井，下面带桩号、地面标高、管底标高、埋深、管径、坡度、距离表格；\n"
           "横向、竖向比例分开设（竖向放大），数据同时导出 Excel。只新建视图，不改模型，可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math


def _d2(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


def order_chain(segs, reverse=False):
    """segs: [(id, (x,y,z), (x,y,z))]，平面上大致首尾相接（中间可隔着井留空档）。
    返回按走向排好、方向统一的 [(id, 起点, 终点)]。起点取「离别的段最远」的那个端点（链条的头）。"""
    if not segs:
        return []
    ends = []
    for i, (sid, a, b) in enumerate(segs):
        for k, p in ((0, a), (1, b)):
            others = [_d2(p, q) for j, (_, c, d) in enumerate(segs) if j != i for q in (c, d)]
            ends.append((min(others) if others else 0.0, -p[0], i, k))
    ends.sort(reverse=True)
    # 最孤立的两个端点就是链条两头；默认从 X 小（偏西/左）的那头开始
    cand = ends[:2] if len(ends) >= 2 else ends
    cand.sort(key=lambda t: -t[1])
    start = cand[0] if not reverse else cand[-1]
    _, _, i, k = start
    used = set([i])
    sid, a, b = segs[i]
    out = [(sid, a, b) if k == 0 else (sid, b, a)]
    while len(used) < len(segs):
        tail = out[-1][2]
        best = None
        for j, (sj, c, d) in enumerate(segs):
            if j in used:
                continue
            for flip, p in ((False, c), (True, d)):
                dist = _d2(tail, p)
                if best is None or dist < best[0]:
                    best = (dist, j, flip)
        _, j, flip = best
        used.add(j)
        sj, c, d = segs[j]
        out.append((sj, d, c) if flip else (sj, c, d))
    return out


def chain_stations(chain):
    """每段起止桩号（平面长度累加，段与段之间的空档也算进去）。返回 [(s0, s1)]。"""
    st = []
    s = 0.0
    prev = None
    for _, a, b in chain:
        if prev is not None:
            s += _d2(prev, a)
        s0 = s
        s += _d2(a, b)
        st.append((s0, s))
        prev = b
    return st


def project_station(chain, stations, pt):
    """点投到链条（含段间空档）上，返回 (桩号, 离线距离)。"""
    best = None
    prev_b, prev_s = None, None
    for (sid, a, b), (s0, s1) in zip(chain, stations):
        pieces = [(a, b, s0)]
        if prev_b is not None:
            pieces.append((prev_b, a, prev_s))
        for p, q, sbase in pieces:
            dx, dy = q[0] - p[0], q[1] - p[1]
            l2 = dx * dx + dy * dy
            t = 0.0 if l2 < 1e-12 else max(0.0, min(1.0, ((pt[0] - p[0]) * dx + (pt[1] - p[1]) * dy) / l2))
            fx, fy = p[0] + t * dx, p[1] + t * dy
            off = math.hypot(pt[0] - fx, pt[1] - fy)
            if best is None or off < best[1]:
                best = (sbase + t * math.sqrt(l2), off)
        prev_b, prev_s = b, s1
    return best


def point_at(chain, stations, s):
    """桩号 s 处的平面点和管中心 z（段间空档里按两头线性插值）。"""
    prev = None
    for (sid, a, b), (s0, s1) in zip(chain, stations):
        if prev is not None and prev[1] <= s <= s0 and s0 > prev[1]:
            pb = prev[0]
            t = (s - prev[1]) / (s0 - prev[1])
            return (pb[0] + (a[0] - pb[0]) * t, pb[1] + (a[1] - pb[1]) * t, pb[2] + (a[2] - pb[2]) * t)
        if s0 <= s <= s1:
            t = 0.0 if s1 - s0 < 1e-12 else (s - s0) / (s1 - s0)
            return (a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t)
        prev = (b, s1)
    last = chain[-1][2]
    return last


def slope_permil(z0, z1, length):
    if length <= 1e-9:
        return 0.0
    return (z1 - z0) / length * 1000.0


def fmt_station(m):
    """桩号：K0+012.35。"""
    km = int(math.floor(m / 1000.0 + 1e-9))
    rest = m - km * 1000.0
    return "K%d+%06.2f" % (km, rest)


def merge_stations(values, tol):
    """桩号去重：相距小于 tol 的只留一个（保留先出现的）。返回排好序的列表。"""
    out = []
    for v in sorted(values):
        if not out or v - out[-1] >= tol:
            out.append(v)
    return out


def datum_of(zs, step=1.0, margin=1.0):
    """竖向基准线：比最低点再低 margin，并取到 step 的整数倍。"""
    lo = min(zs) - margin
    return math.floor(lo / step) * step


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
# @include _shared/xlsx_lite.py

TITLE = "管网纵断面图"
FT = 304.8
M = 1000.0 / FT     # 1 米 = 多少英尺
SETTINGS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools", "纵断面图设置.json")
DEFAULTS = {"h_scale": 500, "v_scale": 50, "ground_step": 5.0, "well_tol": 3.0, "reverse": False,
            "links": True, "row_mm": 14.0, "name": "纵断面"}
LINEAR = [DB.BuiltInCategory.OST_PipeCurves, DB.BuiltInCategory.OST_DuctCurves, DB.BuiltInCategory.OST_Conduit,
          DB.BuiltInCategory.OST_CableTray, DB.BuiltInCategory.OST_StructuralFraming]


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


def ask(cur, n_seg, n_well):
    fields = [
        {"key": "h0", "label": "比例", "kind": "header"},
        {"key": "h_scale", "label": "横向比例 1:", "kind": "num", "min": 10, "max": 5000, "int": True, "hint": "桩号方向。视图比例就用它。"},
        {"key": "v_scale", "label": "竖向比例 1:", "kind": "num", "min": 5, "max": 5000, "int": True, "hint": "标高方向，一般比横向放大 10 倍（如 1:500 / 1:50）。"},
        {"key": "h1", "label": "取数", "kind": "header"},
        {"key": "ground_step", "label": "地面线取点间距 (m)", "kind": "num", "min": 0.5, "max": 100},
        {"key": "well_tol", "label": "井离管线多远以内算沿线的井 (m)", "kind": "num", "min": 0.1, "max": 50},
        {"key": "reverse", "label": "反过来，从另一头开始编桩号", "kind": "bool", "hint": "默认从偏西（X 小）的那头开始。"},
        {"key": "links", "label": "地面也找链接模型里的楼板/地形", "kind": "bool"},
        {"key": "h2", "label": "出图", "kind": "header"},
        {"key": "row_mm", "label": "表格行高（图纸上 mm）", "kind": "num", "min": 6, "max": 40},
        {"key": "name", "label": "视图名前缀", "kind": "text"},
    ]
    return su_fields_dialog(TITLE, "已选 %d 段管线、%d 口井。地面标高在每个取点处从管顶往上打射线量到第一层楼板/地形。" % (n_seg, n_well),
                            fields, cur, DEFAULTS, height=560)


def _view3d(doc):
    v = doc.ActiveView
    if isinstance(v, DB.View3D) and not v.IsTemplate and not v.IsPerspective:
        return v
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not v.IsTemplate and not v.IsPerspective:
            return v
    return None


def _ground_filter():
    cats = [DB.BuiltInCategory.OST_Floors]
    for n in ("OST_Toposolid", "OST_Topography", "OST_BuildingPad"):
        b = thl_bic_by_name(n)
        if b is not None:
            cats.append(b)
    return DB.ElementMulticategoryFilter(List[DB.BuiltInCategory](cats))


def _p(e, bip):
    try:
        p = e.get_Parameter(bip)
        if p is not None and p.HasValue and p.AsDouble() > 0:
            return p.AsDouble()
    except Exception:
        pass
    return None


def _size_text(e):
    for bip in (DB.BuiltInParameter.RBS_CALCULATED_SIZE, DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM):
        try:
            p = e.get_Parameter(bip)
            if p is not None and p.HasValue:
                s = p.AsString() or p.AsValueString()
                if s:
                    return s
        except Exception:
            pass
    try:
        t = e.Document.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    except Exception:
        return ""


def _is_cat(e, bics):
    try:
        cid = thl_eid(e.Category.Id)
        return any(cid == int(b) for b in bics)
    except Exception:
        return False


def _self_z(v3, e, x, y, bb, up):
    try:
        ri = DB.ReferenceIntersector(e.Id, DB.FindReferenceTarget.Face, v3)
        if up:
            o = DB.XYZ(x, y, bb.Min.Z - 1.0)
            h = ri.FindNearest(o, DB.XYZ(0, 0, 1))
            return o.Z + h.Proximity if h is not None else None
        o = DB.XYZ(x, y, bb.Max.Z + 1.0)
        h = ri.FindNearest(o, DB.XYZ(0, 0, -1))
        return o.Z - h.Proximity if h is not None else None
    except Exception:
        return None


def seg_info(v3, e):
    """一段管线：中心线端点、两端的 管顶 / 管底（外壁）/ 管内底，单位英尺。"""
    c = e.Location.Curve
    a, b = c.GetEndPoint(0), c.GetEndPoint(1)
    bb = e.get_BoundingBox(None)
    od = _p(e, DB.BuiltInParameter.RBS_PIPE_OUTER_DIAMETER) or _p(e, DB.BuiltInParameter.RBS_CURVE_DIAMETER_PARAM) \
        or _p(e, DB.BuiltInParameter.RBS_CURVE_HEIGHT_PARAM) or _p(e, DB.BuiltInParameter.RBS_CABLETRAY_HEIGHT_PARAM) \
        or _p(e, DB.BuiltInParameter.RBS_CONDUIT_OUTER_DIAM_PARAM)
    idia = _p(e, DB.BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM)
    ends = []
    for t in (0.02, 0.98):
        p = c.Evaluate(t, True)
        if od is not None:
            top, bot = p.Z + od / 2.0, p.Z - od / 2.0
        else:
            top = _self_z(v3, e, p.X, p.Y, bb, False)
            bot = _self_z(v3, e, p.X, p.Y, bb, True)
            if top is None or bot is None:
                h = (bb.Max.Z - bb.Min.Z) / 2.0
                top, bot = p.Z + h, p.Z - h
        inv = ((top + bot) / 2.0 - idia / 2.0) if idia is not None else bot
        ends.append((top, bot, inv))
    return {"id": thl_eid(e.Id), "a": (a.X, a.Y, a.Z), "b": (b.X, b.Y, b.Z), "ends": ends,
            "size": _size_text(e), "pipe": idia is not None}


def well_info(e):
    bb = e.get_BoundingBox(None)
    if bb is None:
        return None
    name = ""
    for bip in (DB.BuiltInParameter.ALL_MODEL_MARK, DB.BuiltInParameter.ALL_MODEL_TYPE_MARK):
        try:
            p = e.get_Parameter(bip)
            if p is not None and p.AsString():
                name = p.AsString()
                break
        except Exception:
            pass
    if not name:
        name = e.Name
    lp = getattr(e.Location, "Point", None)
    cx = lp.X if lp is not None else (bb.Min.X + bb.Max.X) / 2.0
    cy = lp.Y if lp is not None else (bb.Min.Y + bb.Max.Y) / 2.0
    w = min(max(bb.Max.X - bb.Min.X, bb.Max.Y - bb.Min.Y), 3.0 * M)
    return {"id": thl_eid(e.Id), "name": name, "pt": (cx, cy), "top": bb.Max.Z, "bot": bb.Min.Z, "w": w}


def ground_at(ri, x, y, z_from):
    h = ri.FindNearest(DB.XYZ(x, y, z_from), DB.XYZ(0, 0, 1))
    return z_from + h.Proximity if h is not None else None


def build_data(doc, v3, segs_e, wells_e, cfg):
    infos = [seg_info(v3, e) for e in segs_e]
    byid = dict((i["id"], i) for i in infos)
    chain = order_chain([(i["id"], i["a"], i["b"]) for i in infos], reverse=bool(cfg.get("reverse")))
    st = chain_stations(chain)
    # 段方向翻过来时，两端数据也要对调
    segs = []
    for (sid, a, b), (s0, s1) in zip(chain, st):
        inf = byid[sid]
        ends = inf["ends"] if (a == inf["a"]) else list(reversed(inf["ends"]))
        segs.append({"id": sid, "a": a, "b": b, "s0": s0, "s1": s1, "ends": ends, "size": inf["size"], "pipe": inf["pipe"]})
    wells = []
    tol = float(cfg["well_tol"]) * M
    for e in wells_e:
        w = well_info(e)
        if w is None:
            continue
        s, off = project_station(chain, st, w["pt"])
        if off <= tol:
            w["s"] = s
            wells.append(w)
    wells.sort(key=lambda w: w["s"])
    ri = DB.ReferenceIntersector(_ground_filter(), DB.FindReferenceTarget.Face, v3)
    ri.FindReferencesInRevitLinks = bool(cfg.get("links"))
    total = st[-1][1] if st else 0.0
    step = float(cfg["ground_step"]) * M
    marks = [s["s0"] for s in segs] + [s["s1"] for s in segs] + [w["s"] for w in wells]
    n = int(total / step) if step > 0 else 0
    samples = merge_stations([k * step for k in range(n + 1)] + [total] + marks, 0.05 * M)
    ground = []
    for s in samples:
        x, y, z = point_at(chain, st, s)
        top = z
        for sg in segs:
            if sg["s0"] - 1e-6 <= s <= sg["s1"] + 1e-6:
                t = 0.0 if sg["s1"] - sg["s0"] < 1e-9 else (s - sg["s0"]) / (sg["s1"] - sg["s0"])
                top = sg["ends"][0][0] + (sg["ends"][1][0] - sg["ends"][0][0]) * t
                break
        g = ground_at(ri, x, y, top + 0.05)
        if g is None:
            for w in wells:
                if abs(w["s"] - s) < 0.5 * M:
                    g = w["top"]
        ground.append((s, g))
    return segs, wells, ground


def ground_value(ground, s):
    best = None
    for gs, gz in ground:
        if gz is None:
            continue
        if best is None or abs(gs - s) < abs(best[0] - s):
            best = (gs, gz)
    return best[1] if best is not None and abs(best[0] - s) < 0.5 * M else None


def table_points(segs, wells, ground):
    """表格里按桩号列的点：每段两端 + 每口井。返回 [(桩号, 地面, 管底, 名称)]（英尺）。"""
    pts = []
    for sg in segs:
        pts.append((sg["s0"], sg["ends"][0][2], ""))
        pts.append((sg["s1"], sg["ends"][1][2], ""))
    for w in wells:
        inv = None
        for sg in segs:
            if abs(sg["s1"] - w["s"]) < 3 * M:
                inv = sg["ends"][1][2] if inv is None else min(inv, sg["ends"][1][2])
            if abs(sg["s0"] - w["s"]) < 3 * M:
                inv = sg["ends"][0][2] if inv is None else min(inv, sg["ends"][0][2])
        pts.append((w["s"], inv, w["name"]))
    pts.sort(key=lambda t: t[0])
    out = []
    for s, inv, name in pts:
        if out and s - out[-1][0] < 1.0 * M:
            if name and not out[-1][3]:
                out[-1] = (out[-1][0], out[-1][1], out[-1][2], name)
            continue
        out.append((s, ground_value(ground, s), inv, name))
    return out


def _drafting_type(doc):
    for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType):
        if t.ViewFamily == DB.ViewFamily.Drafting:
            return t
    return None


def _unique_name(doc, base):
    names = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    if base not in names:
        return base
    k = 2
    while "%s (%d)" % (base, k) in names:
        k += 1
    return "%s (%d)" % (base, k)


def draw(doc, segs, wells, ground, cfg):
    hs, vs = float(cfg["h_scale"]), float(cfg["v_scale"])
    ex = hs / vs                         # 竖向放大倍数
    vft = _drafting_type(doc)
    if vft is None:
        raise Exception("项目里没有绘图视图类型。")
    view = DB.ViewDrafting.Create(doc, vft.Id)
    view.Name = _unique_name(doc, "%s_%s" % (cfg.get("name") or "纵断面", datetime.datetime.now().strftime("%Y%m%d_%H%M")))
    view.Scale = int(hs)
    tol = doc.Application.ShortCurveTolerance
    zs = [g for _, g in ground if g is not None] + [e[2] for s in segs for e in s["ends"]] + [w["bot"] for w in wells]
    zmax = max([g for _, g in ground if g is not None] + [e[0] for s in segs for e in s["ends"]] + [w["top"] for w in wells])
    zb = datum_of([z / M for z in zs]) * M       # 基准标高（英尺）

    def P(s, z):
        return DB.XYZ(s, (z - zb) * ex, 0)

    def line(p, q):
        if p.DistanceTo(q) > tol:
            doc.Create.NewDetailCurve(view, DB.Line.CreateBound(p, q))

    ttype = DB.FilteredElementCollector(doc).OfClass(DB.TextNoteType).FirstElementId()

    def text(p, s, rot=False, center=False):
        o = DB.TextNoteOptions(ttype)
        if rot:
            o.Rotation = math.pi / 2.0
        if center:
            o.HorizontalAlignment = DB.HorizontalTextAlignment.Center
        try:
            DB.TextNote.Create(doc, view.Id, p, s, o)
        except Exception:
            pass

    total = segs[-1]["s1"]
    paper = hs / FT                      # 图纸上 1 mm = 多少英尺
    # 地面线（断开处不连）
    prev = None
    for s, g in ground:
        if g is None:
            prev = None
            continue
        if prev is not None:
            line(P(prev[0], prev[1]), P(s, g))
        prev = (s, g)
    # 管线：管顶、管底
    for sg in segs:
        (t0, b0, _), (t1, b1, _) = sg["ends"]
        line(P(sg["s0"], t0), P(sg["s1"], t1))
        line(P(sg["s0"], b0), P(sg["s1"], b1))
        line(P(sg["s0"], t0), P(sg["s0"], b0))
        line(P(sg["s1"], t1), P(sg["s1"], b1))
    # 井
    for w in wells:
        hw = w["w"] / 2.0
        a, b = P(w["s"] - hw, w["bot"]), P(w["s"] + hw, w["bot"])
        c, d = P(w["s"] + hw, w["top"]), P(w["s"] - hw, w["top"])
        line(a, b)
        line(b, c)
        line(c, d)
        line(d, a)
        text(P(w["s"], w["top"]) + DB.XYZ(0, 6 * paper, 0), w["name"], center=True)
    # 竖向标尺（每 1 m）
    ztop = math.ceil(zmax / M) * M
    xl = -8 * paper
    line(P(xl, zb), P(xl, ztop))
    z = zb
    while z <= ztop + 1e-6:
        line(P(xl, z), P(xl - 2 * paper, z))
        text(P(xl - 3 * paper, z) + DB.XYZ(-14 * paper, 2 * paper, 0), "%.2f" % (z / M))
        z += M
    # 表格
    rh = float(cfg["row_mm"]) * paper
    rows = ["桩号", "地面标高 (m)", "管底标高 (m)", "埋深 (m)", "管径", "坡度 (‰) / 距离 (m)"]
    y0 = 0.0
    x0, x1 = -40 * paper, total + 10 * paper
    for k in range(len(rows) + 1):
        line(DB.XYZ(x0, y0 - k * rh, 0), DB.XYZ(x1, y0 - k * rh, 0))
    line(DB.XYZ(x0, y0, 0), DB.XYZ(x0, y0 - len(rows) * rh, 0))
    line(DB.XYZ(0, y0, 0), DB.XYZ(0, y0 - len(rows) * rh, 0))
    for k, r in enumerate(rows):
        text(DB.XYZ(x0 + 2 * paper, y0 - k * rh - rh * 0.35, 0), r)
    pts = table_points(segs, wells, ground)
    out_rows = []
    for s, g, inv, name in pts:
        vals = [fmt_station(s / M), "%.3f" % (g / M) if g is not None else "",
                "%.3f" % (inv / M) if inv is not None else "",
                "%.2f" % ((g - inv) / M) if (g is not None and inv is not None) else ""]
        for k, v in enumerate(vals):
            if v:
                text(DB.XYZ(s + 1.5 * paper, y0 - (k + 1) * rh + 1 * paper, 0), v, rot=True)
        line(DB.XYZ(s, y0 - 4 * rh, 0), DB.XYZ(s, y0 - 4 * rh + 2 * paper, 0))
        out_rows.append([fmt_station(s / M), name, round(g / M, 3) if g is not None else "",
                         round(inv / M, 3) if inv is not None else "",
                         round((g - inv) / M, 2) if (g is not None and inv is not None) else ""])
    seg_rows = []
    for sg in segs:
        L = (sg["s1"] - sg["s0"]) / M
        sl = slope_permil(sg["ends"][0][2] / M, sg["ends"][1][2] / M, L)
        mid = (sg["s0"] + sg["s1"]) / 2.0
        text(DB.XYZ(mid, y0 - 4 * rh - rh * 0.35, 0), sg["size"], center=True)
        text(DB.XYZ(mid, y0 - 5 * rh - rh * 0.35, 0), "%.1f / %.2f" % (sl, L), center=True)
        for s in (sg["s0"], sg["s1"]):
            line(DB.XYZ(s, y0 - 4 * rh, 0), DB.XYZ(s, y0 - 6 * rh, 0))
        seg_rows.append([sg["id"], fmt_station(sg["s0"] / M), fmt_station(sg["s1"] / M), sg["size"],
                         round(sg["ends"][0][2] / M, 3), round(sg["ends"][1][2] / M, 3), round(L, 2), round(sl, 2)])
    text(DB.XYZ(x0, y0 + (zmax - zb) * ex + 12 * paper, 0),
         "%s    横向 1:%d  竖向 1:%d    基准标高 %.2f m" % (view.Name, int(hs), int(vs), zb / M))
    return view, out_rows, seg_rows


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    segs = [e for e in sel if e is not None and _is_cat(e, LINEAR) and isinstance(getattr(e.Location, "Curve", None), DB.Line)]
    wells = [e for e in sel if isinstance(e, DB.FamilyInstance) and not _is_cat(e, LINEAR) and hasattr(e.Location, "Point")]
    if not segs:
        forms.alert("请先选中一路管线（水管、风管、线管、桥架或结构框架排管的直段，按走向连成一串），\n沿线的井也一起选上（可选），再运行。", title=TITLE)
        return
    v3 = _view3d(doc)
    if v3 is None:
        forms.alert("模型里没有可用的三维视图（量地面标高要在三维视图里打射线）。请先建一个默认三维视图。", title=TITLE)
        return
    cfg = ask(load_settings(), len(segs), len(wells))
    if not cfg:
        return
    save_settings(cfg)
    segs_d, wells_d, ground = build_data(doc, v3, segs, wells, cfg)
    no_ground = sum(1 for _, g in ground if g is None)
    try:
        with revit.Transaction("生成纵断面图", doc=doc):
            view, pt_rows, seg_rows = draw(doc, segs_d, wells_d, ground, cfg)
    except Exception as ex:
        forms.alert("生成失败：%s" % ex, title=TITLE)
        return
    msg = "已生成绘图视图「%s」：%d 段管线，%d 口井，总长 %.2f m。" % (view.Name, len(segs_d), len(wells_d), segs_d[-1]["s1"] / M)
    if no_ground:
        msg += "\n有 %d 个取点上方没找到楼板/地形，地面线在那里断开。" % no_ground
    path = forms.save_file(file_ext="xlsx", default_name="%s.xlsx" % view.Name, title="纵断面数据另存为 Excel（取消则不导出）")
    if path:
        try:
            xlsx_write(path, [("桩号表", [["桩号", "井", "地面标高(m)", "管底标高(m)", "埋深(m)"]] + pt_rows, {"widths": [14, 14, 14, 14, 10], "header_rows": 1}),
                              ("管段", [["构件 ID", "起点桩号", "终点桩号", "管径/尺寸", "起点管底(m)", "终点管底(m)", "长度(m)", "坡度(‰)"]] + seg_rows,
                               {"widths": [10, 14, 14, 16, 12, 12, 10, 10], "header_rows": 1})])
            msg += "\n数据已导出：%s" % path
        except Exception as ex:
            msg += "\n导出 Excel 失败：%s" % ex
    try:
        uidoc.ActiveView = view
    except Exception:
        pass
    forms.alert(msg + "\n\n只新建了一张绘图视图，不改模型；不要可以直接删掉这张视图或 Ctrl+Z。", title=TITLE)


if __name__ == "__main__":
    main()
