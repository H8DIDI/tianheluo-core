# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "汽车坡道\n生成"
__author__ = "tianheluo"
__doc__ = ("选中一条坡道中心线（直线、圆弧首尾相接），填起止标高和宽度，自动生成带缓坡的汽车坡道楼板，可加两侧侧墙。\n"
           "坡度超过 10% 时两端自动做缓坡（坡度减半）；弯道可单独加宽、设超高；也可以自己填变坡点。\n"
           "生成前列出每段坡度、宽度，提醒坡度和净宽超限，并检查坡道上方净高。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米；路径段 = ("L", 起点, 终点) 或 ("A", 圆心, 半径, 起角, 转角)，转角逆时针为正
# ============================================================
import math

# @include _shared/arch_geo.py

DEFAULTS = {"直段宽": 4000.0, "弯道宽": 5000.0, "缓坡直": 3600.0, "缓坡弯": 2400.0, "超高": 0.0, "侧墙高": 0.0, "净高": 2200.0,
            "直坡限": 15.0, "弯坡限": 12.0, "弧线步长": 800.0}
WIDEN = 3000.0            # 弯道加宽在直段上的过渡长度


def order_chain(ends, tol=5.0):
    """ends：每条线的 (端点a, 端点b)。返回首尾相接的 [(序号, 是否反向)]；接不成一条链就抛 ValueError。"""
    def same(p, q):
        return math.hypot(p[0] - q[0], p[1] - q[1]) <= tol
    n = len(ends)
    if n == 1:
        return [(0, False)]
    starts = []
    for i in range(n):
        for k in (0, 1):
            c = len([1 for j in range(n) for m in (0, 1) if j != i and same(ends[i][k], ends[j][m])])
            if c == 0:
                starts.append((i, k))
            elif c > 1:
                raise ValueError("中心线有分叉")
    if len(starts) != 2:
        raise ValueError("中心线没有接成一条（有断开或首尾闭合）")
    i, k = min(starts)
    out = [(i, k == 1)]
    p = ends[i][1 - k]
    left = set(range(n)) - set([i])
    while left:
        for j in sorted(left):
            if same(ends[j][0], p) or same(ends[j][1], p):
                rev = not same(ends[j][0], p)
                out.append((j, rev))
                p = ends[j][0] if rev else ends[j][1]
                left.remove(j)
                break
        else:
            raise ValueError("中心线有断开")
    return out


def reverse_path(path):
    out = []
    for g in reversed(path):
        out.append(("L", g[2], g[1]) if g[0] == "L" else ("A", g[1], g[2], g[3] + g[4], -g[4]))
    return out


def seg_len(g):
    return math.hypot(g[2][0] - g[1][0], g[2][1] - g[1][1]) if g[0] == "L" else abs(g[4]) * g[2]


def spans(path):
    """[(起里程, 止里程, 段)]"""
    out, s = [], 0.0
    for g in path:
        out.append((s, s + seg_len(g), g))
        s = out[-1][1]
    return out


def at(sp, s):
    """里程 s 处的 (点, 左法向)。"""
    for a, b, g in sp:
        if s <= b + 1e-6:
            break
    t = max(0.0, min(1.0, (s - a) / (b - a)))
    if g[0] == "L":
        (x0, y0), (x1, y1) = g[1], g[2]
        L = b - a
        return (x0 + (x1 - x0) * t, y0 + (y1 - y0) * t), (-(y1 - y0) / L, (x1 - x0) / L)
    ang = g[3] + g[4] * t
    c, sn = math.cos(ang), math.sin(ang)
    k = -1.0 if g[4] > 0 else 1.0                 # 逆时针走时左手边指向圆心
    return (g[1][0] + g[2] * c, g[1][1] + g[2] * sn), (k * c, k * sn)


def profile(L, z0, z1, ease0, ease1):
    """纵断面变坡点 [(里程, 标高)]。平均坡度算出来超过 10% 就在两端加缓坡（坡度减半）。"""
    dz = z1 - z0
    if abs(dz) / L <= 0.10 + 1e-9:
        return [(0.0, z0), (L, z1)]
    run = L - (ease0 + ease1) / 2.0
    if L - ease0 - ease1 < 1.0:
        raise ValueError("中心线太短，放不下两端缓坡")
    k = dz / run
    return [(0.0, z0), (ease0, z0 + k * ease0 / 2.0), (L - ease1, z1 - k * ease1 / 2.0), (L, z1)]


def parse_points(text, L):
    """「0=0, 3.6=-0.27, 30=-3.6」（里程 m = 标高 m）→ 毫米变坡点。"""
    out = []
    for part in text.replace("，", ",").replace("；", ",").split(","):
        if part.strip():
            a, b = part.split("=")
            out.append((float(a) * 1000.0, float(b) * 1000.0))
    if len(out) < 2 or any(b[0] <= a[0] for a, b in zip(out, out[1:])):
        raise ValueError("变坡点至少两个，里程要从小到大")
    if abs(out[0][0]) > 1.0 or abs(out[-1][0] - L) > 50.0:
        raise ValueError("变坡点要从 0 到坡道全长 %.2f m" % (L / 1000.0))
    out[0], out[-1] = (0.0, out[0][1]), (L, out[-1][1])
    return out


def z_at(prof, s):
    for (a, za), (b, zb) in zip(prof, prof[1:]):
        if s <= b + 1e-6:
            return za + (zb - za) * (s - a) / (b - a)
    return prof[-1][1]


def bend(sp, s):
    """离最近弯道的影响系数 0~1 和弯向（+1 左转、-1 右转、0 直）。"""
    best, sign = 0.0, 0
    for a, b, g in sp:
        if g[0] == "A":
            d = max(a - s, s - b, 0.0)
            f = max(0.0, 1.0 - d / WIDEN)
            if f > best:
                best, sign = f, (1 if g[4] > 0 else -1)
    return best, sign


def stations(sp, prof, step, varying):
    """要放板顶点的里程。varying：弯道宽和直段不同或有超高时，加宽段起点也要放点。"""
    L = sp[-1][1]
    ss = [0.0, L] + [p[0] for p in prof]
    for a, b, g in sp:
        ss += [a, b]
        if g[0] == "A":
            n = int(math.ceil((b - a) / step))
            ss += [a + (b - a) * k / n for k in range(n)]
            if varying:
                ss += [a - WIDEN, b + WIDEN]
    out = []
    for s in sorted(ss):
        if -1e-6 <= s <= L + 1e-6 and (not out or s - out[-1] > 30.0):
            out.append(s)
    if L - out[-1] > 1e-6:
        if L - out[-1] <= 30.0:
            out[-1] = L
        else:
            out.append(L)
    return out


def sections(path, prof, opt):
    """每个里程的断面：dict(s, w, left=(x,y,z), right=(x,y,z), z)。"""
    sp = spans(path)
    ws, wa, e = opt["直段宽"], opt["弯道宽"], opt["超高"] / 100.0
    out = []
    for s in stations(sp, prof, opt["弧线步长"], abs(ws - wa) > 1.0 or e > 0):
        p, n = at(sp, s)
        f, sign = bend(sp, s)
        w = ws + (wa - ws) * f
        z = z_at(prof, s)
        dz = e * f * sign * w / 2.0               # 外侧高、内侧低；左转时外侧在右
        out.append({"s": s, "w": w, "z": z, "left": (p[0] + n[0] * w / 2.0, p[1] + n[1] * w / 2.0, z - dz),
                    "right": (p[0] - n[0] * w / 2.0, p[1] - n[1] * w / 2.0, z + dz)})
    return out


def chunks(path, ss, limit=math.radians(170)):
    """累计转角太大的坡道（螺旋）分成几块板，免得一块板的轮廓和自己相交。返回断面序号区间。"""
    sp = spans(path)

    def turned(s):
        t = 0.0
        for a, b, g in sp:
            if g[0] == "A" and s > a:
                t += abs(g[4]) * min(1.0, (s - a) / (b - a))
        return t
    out, i0 = [], 0
    for i in range(1, len(ss)):
        if turned(ss[i]) - turned(ss[i0]) > limit and i - 1 > i0:
            out.append((i0, i - 1))
            i0 = i - 1
    out.append((i0, len(ss) - 1))
    return out


def report(path, prof, opt):
    """逐段坡度表和提醒。"""
    sp = spans(path)
    rows, warn = [], []
    for (a, za), (b, zb) in zip(prof, prof[1:]):
        k = abs(zb - za) / (b - a) * 100.0
        curved = any(g[0] == "A" and min(b, q) - max(a, p) > 10.0 for p, q, g in sp)
        lim = opt["弯坡限"] if curved else opt["直坡限"]
        rows.append((a, b, za, zb, k, curved, k <= lim + 0.005))
        if k > lim + 0.005:
            warn.append("里程 %.1f–%.1f m 坡度 %.1f%% 超过%s限值 %g%%" % (a / 1000.0, b / 1000.0, k, "弯道" if curved else "直线", lim))
    for (a, za), (b, zb), (c, zc) in zip(prof, prof[1:], prof[2:]):
        k1, k2 = (zb - za) / (b - a), (zc - zb) / (c - b)
        if abs(k2 - k1) > 0.10 + 1e-6:
            warn.append("里程 %.1f m 处坡度突变 %.1f%%，容易刮底盘" % (b / 1000.0, abs(k2 - k1) * 100.0))
    for a, b, g in sp:
        if g[0] == "A" and g[2] - opt["弯道宽"] / 2.0 < 500.0:
            raise ValueError("弯道半径 %.1f m 太小，减掉半个路宽后内侧没有转弯半径" % (g[2] / 1000.0))
    return rows, warn


def ramp_scene(s, secs, rows, wall_h, thick=250.0):
    """坡道板和侧墙画进三维场景 s；超过坡度限值的坡段标红。平面坐标移到坡道附近。"""
    ox, oy, oz = secs[0]["left"][0], secs[0]["left"][1], min(min(q["left"][2], q["right"][2]) for q in secs)
    mv = lambda p, dz=0.0: (p[0] - ox, p[1] - oy, p[2] - oz + dz)
    for a, b in zip(secs, secs[1:]):
        m = (a["s"] + b["s"]) / 2.0
        ok = all(r[6] for r in rows if r[0] - 1e-6 <= m <= r[1] + 1e-6)
        col = (0.80, 0.80, 0.78) if ok else (0.88, 0.32, 0.28)
        t = [mv(a["left"]), mv(a["right"]), mv(b["right"]), mv(b["left"])]
        d = [(p[0], p[1], p[2] - thick) for p in t]
        for q in ((t[0], t[1], t[2]), (t[0], t[2], t[3]), (d[0], d[2], d[1]), (d[0], d[3], d[2])):      # 有超高时四点不共面，分成三角形
            s.poly(list(q), col)
        for i in (1, 3):
            j = (i + 1) % 4
            s.poly([t[i], t[j], d[j], d[i]], col)
        if wall_h > 0:
            for k in ("left", "right"):
                p, q = mv(a[k]), mv(b[k])
                if math.hypot(q[0] - p[0], q[1] - p[1]) > 1.0:
                    n = (0.0, 0.0, 1.0)
                    s.prism([(-100.0, 0.0), (100.0, 0.0), (100.0, wall_h), (-100.0, wall_h)], p, q, (0.61, 0.76, 0.86), 0.55, n)
    bad = len([r for r in rows if not r[6]])
    s.note = "红色坡段超过坡度限值" if bad else "坡度没有超限"


# ============================================================
# Revit
# ============================================================
import traceback
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/ui_kit.py
# @include _shared/arch_rvt.py

doc = revit.doc
TITLE = "汽车坡道生成"
CFG = "汽车坡道设置"
NEW_FLOOR = "新建：THL 坡道板 250mm"
NEW_WALL = "新建：THL 坡道侧墙 200mm"


def read_path():
    """选中的模型线 / 详图线 → 路径。"""
    cs = []
    for i in revit.uidoc.Selection.GetElementIds():
        e = doc.GetElement(i)
        if isinstance(e, DB.CurveElement):
            c = e.GeometryCurve
            if not c.IsBound or not isinstance(c, (DB.Line, DB.Arc)):
                raise ValueError("中心线只能由直线和圆弧组成（样条、整圆不行）")
            cs.append(c)
    if not cs:
        return None
    xy = lambda p: (p.X * AR_FT, p.Y * AR_FT)
    path = []
    for i, rev in order_chain([(xy(c.GetEndPoint(0)), xy(c.GetEndPoint(1))) for c in cs]):
        c = cs[i]
        a, b = xy(c.GetEndPoint(0)), xy(c.GetEndPoint(1))
        if isinstance(c, DB.Line):
            g = ("L", a, b)
        else:
            o = xy(c.Center)
            a0 = math.atan2(a[1] - o[1], a[0] - o[0])
            sweep = c.Length / c.Radius * (1.0 if c.Normal.Z > 0 else -1.0)
            g = ("A", o, c.Radius * AR_FT, a0, sweep)
        path += reverse_path([g]) if rev else [g]
    return path


def headroom(path, prof, need):
    """沿中心线和两侧每米往上量一次净高。返回 (最小净高, [(里程, 净高)] 不够的地方)；没有可用三维视图返回 None。"""
    vs = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate and not v.IsPerspective and not v.IsSectionBoxActive]
    if not vs:
        return None
    vs.sort(key=lambda v: 0 if v.Name.startswith("{") else 1)
    cats = _ar_List[DB.BuiltInCategory]()
    for n in ("OST_Floors", "OST_StructuralFraming", "OST_Ceilings", "OST_Roofs", "OST_DuctCurves", "OST_PipeCurves", "OST_CableTray", "OST_Stairs"):
        cats.Add(getattr(DB.BuiltInCategory, n))
    ri = DB.ReferenceIntersector(DB.ElementMulticategoryFilter(cats), DB.FindReferenceTarget.Face, vs[0])
    ri.FindReferencesInRevitLinks = True
    sp = spans(path)
    L = sp[-1][1]
    low, bad = None, []
    n = max(1, int(L / 1000.0))
    for k in range(n + 1):
        s = L * k / n
        (x, y), nv = at(sp, s)
        z = z_at(prof, s)
        hs = []
        for d in (-1200.0, 0.0, 1200.0):
            r = ri.FindNearest(DB.XYZ((x + nv[0] * d) / AR_FT, (y + nv[1] * d) / AR_FT, (z + 50.0) / AR_FT), DB.XYZ.BasisZ)
            if r is not None:
                hs.append(r.Proximity * AR_FT + 50.0)
        if hs:
            h = min(hs)
            low = h if low is None else min(low, h)
            if h < need - 1.0:
                bad.append((s, h))
    return low, bad


def level_below(z_mm):
    ls = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)
    under = [l for l in ls if l.ProjectElevation * AR_FT <= z_mm + 1.0]
    return under[-1] if under else ls[0]


def make_slab(secs, ftype, level):
    """一块板：先建平板，再加分割线、逐点改标高。"""
    pts = [s["left"] for s in secs] + [s["right"] for s in reversed(secs)]
    if ag_area([(p[0], p[1]) for p in pts]) < 0:
        pts.reverse()
    z0 = level.ProjectElevation
    ps = [DB.XYZ(p[0] / AR_FT, p[1] / AR_FT, z0) for p in pts]
    f = ar_floor(doc, [[DB.Line.CreateBound(ps[i], ps[(i + 1) % len(ps)]) for i in range(len(ps))]], ftype, level)
    ar_set(f, DB.BuiltInParameter.FLOOR_HEIGHTABOVELEVEL_PARAM, 0.0)
    doc.Regenerate()
    ed = f.GetSlabShapeEditor() if hasattr(f, 'GetSlabShapeEditor') else f.SlabShapeEditor
    ed.Enable()
    doc.Regenerate()

    def vert(p):
        best = min(ed.SlabShapeVertices, key=lambda v: _ag_m.hypot(v.Position.X * AR_FT - p[0], v.Position.Y * AR_FT - p[1]))
        if _ag_m.hypot(best.Position.X * AR_FT - p[0], best.Position.Y * AR_FT - p[1]) > 10.0:
            raise Exception("板边顶点对不上")
        return best
    for s in secs[1:-1]:
        a, b = vert(s["left"]), vert(s["right"])
        if hasattr(ed, 'AddSplitLine'):
            ed.AddSplitLine(a, b)
        else:
            ed.DrawSplitLine(a, b)
    doc.Regenerate()
    for p in pts:
        ed.ModifySubElement(vert(p), p[2] / AR_FT - z0)
    return f


def make_walls(secs, h, wtype, level):
    """两侧侧墙：沿板边逐段建，底贴坡面，顶随坡走。"""
    out = []
    t = ar_type_mm(wtype)
    for side, other in (("left", "right"), ("right", "left")):
        edge = []
        for s in secs:
            p, q = s[side], s[other]
            k = t / 2.0 / s["w"]
            edge.append(tuple(p[i] + (q[i] - p[i]) * k for i in range(3)))
        for a, b in zip(edge, edge[1:]):
            if _ag_m.hypot(b[0] - a[0], b[1] - a[1]) < 10.0:
                continue
            c = [DB.XYZ(p[0] / AR_FT, p[1] / AR_FT, (p[2] + d) / AR_FT) for p, d in ((a, 0.0), (b, 0.0), (b, h), (a, h))]
            ls = _ar_List[DB.Curve]()
            for i in range(4):
                ls.Add(DB.Line.CreateBound(c[i], c[(i + 1) % 4]))
            out.append(DB.Wall.Create(doc, ls, wtype.Id, level.Id, False))
    return out


class MainForm(WF.Form):
    def __init__(self, path, cfg):
        self.path, self.cfg, self.result = path, cfg, None
        L = spans(path)[-1][1]
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(680, 500)
        ui_lbl(self, "中心线全长 %.2f m，%d 段，其中弯道 %d 段。标高都从项目基准（±0.000）算起。" % (L / 1000.0, len(path), len([g for g in path if g[0] == "A"])), 12, 10, 650)
        lv = doc.ActiveView.GenLevel
        z = lv.ProjectElevation * AR_FT / 1000.0 if lv is not None else 0.0
        below = [l.ProjectElevation * AR_FT / 1000.0 for l in DB.FilteredElementCollector(doc).OfClass(DB.Level) if l.ProjectElevation * AR_FT / 1000.0 < z - 1.0]
        ui_lbl(self, "起点标高 m", 12, 44, 90)
        self.z0 = ui_text(self, "%.3f" % z, 104, 44, 90)
        ui_lbl(self, "终点标高 m", 214, 44, 90)
        self.z1 = ui_text(self, "%.3f" % (max(below) if below else z - 3.6), 306, 44, 90)
        self.rev = WF.CheckBox()
        p = path[0][1] if path[0][0] == "L" else at(spans(path), 0.0)[0]
        q = at(spans(path), L)[0]
        side = ("东" if q[0] < p[0] else "西") if abs(q[0] - p[0]) > abs(q[1] - p[1]) else ("北" if q[1] < p[1] else "南")
        self.rev.Text = "起点换到另一头（现在在%s侧）" % side
        self.rev.Location, self.rev.Size = SD.Point(414, 44), SD.Size(256, 24)
        self.Controls.Add(self.rev)
        self.t = {}
        items = [("直段宽", "直段净宽 mm"), ("弯道宽", "弯道净宽 mm"), ("缓坡直", "缓坡长（直线）mm"), ("缓坡弯", "缓坡长（弯道）mm"), ("超高", "弯道超高 %"),
                 ("侧墙高", "两侧侧墙高 mm（0=不做）"), ("净高", "要求净高 mm"), ("直坡限", "直线坡度限值 %"), ("弯坡限", "弯道坡度限值 %"), ("弧线步长", "弧线分段长 mm")]
        for i, (k, l) in enumerate(items):
            x, y = 12 + (i % 2) * 334, 82 + (i // 2) * 34
            ui_lbl(self, l, x, y, 190)
            self.t[k] = ui_text(self, "%g" % cfg[k], x + 194, y, 90)
        ui_lbl(self, "变坡点（可不填）", 12, 260, 120)
        self.tp = ui_text(self, "", 136, 260, 530)
        ui_lbl(self, "自己定纵断面时填「里程 m=标高 m」，如 0=0, 3.6=-0.27, 26.4=-3.33, 30=-3.6。填了就不用上面的起止标高和缓坡。", 136, 288, 530, 40)
        ui_lbl(self, "坡道板类型", 12, 338, 90)
        self.cf = ui_combo(self, [NEW_FLOOR] + [ar_name(t) for t in ar_layer_types(doc, DB.FloorType)], 104, 338, 230)
        ui_lbl(self, "侧墙类型", 346, 338, 70)
        self.cw = ui_combo(self, [NEW_WALL] + [ar_name(t) for t in ar_layer_types(doc, DB.WallType)], 420, 338, 246)
        self.cf.SelectedIndex = max(0, self.cf.Items.IndexOf(cfg.get("板类型") or ""))
        self.cw.SelectedIndex = max(0, self.cw.Items.IndexOf(cfg.get("墙类型") or ""))
        ui_lbl(self, "坡度限值默认按小型车（直线 15%、弯道 12%）。宽度、坡度、缓坡长度和净高请对照《车库建筑设计规范》JGJ 100 和当地要求核对。", 12, 380, 656, 40)
        ui_btn(self, "计算并预览…", 424, 448, 130, 32, cb=self.run)
        ui_btn(self, "关闭", 566, 448, 100, 32, cb=self.Close)

    def run(self):
        c = self.cfg
        try:
            for k in self.t:
                c[k] = float(self.t[k].Text)
            z0, z1 = float(self.z0.Text) * 1000.0, float(self.z1.Text) * 1000.0
            if min(c["直段宽"], c["弯道宽"]) < 1000 or c["弧线步长"] < 100 or min(c["缓坡直"], c["缓坡弯"], c["侧墙高"], c["超高"]) < 0 or c["超高"] > 10:
                raise ValueError()
        except ValueError:
            forms.alert("有数字没填对：宽度不小于 1000，弧线分段不小于 100，超高 0–10。", title=TITLE)
            return
        c["板类型"], c["墙类型"] = "%s" % self.cf.SelectedItem, "%s" % self.cw.SelectedItem
        path = reverse_path(self.path) if self.rev.Checked else self.path
        L = spans(path)[-1][1]
        try:
            if self.tp.Text.strip():
                prof = parse_points(self.tp.Text, L)
            else:
                prof = profile(L, z0, z1, c["缓坡弯"] if path[0][0] == "A" else c["缓坡直"], c["缓坡弯"] if path[-1][0] == "A" else c["缓坡直"])
            rows, warn = report(path, prof, c)
            secs = sections(path, prof, c)
        except ValueError as ex:
            forms.alert("%s" % ex, title=TITLE)
            return
        try:
            hr = headroom(path, prof, c["净高"])
        except Exception as ex:
            hr = None
            warn.append("净高没检查成：%s" % ex)
        if hr is None:
            warn.append("没有可用的三维视图（不带剖面框），净高没检查")
        elif hr[1]:
            s, h = min(hr[1], key=lambda q: q[1])
            warn.append("净高不足 %g 的有 %d 处，最低在里程 %.1f m，只有 %.0f（上层楼板没开洞也会算进来）" % (c["净高"], len(hr[1]), s / 1000.0, h))
        intro = "全长 %.2f m，高差 %.2f m，%d 块板。%s" % (L / 1000.0, abs(prof[-1][1] - prof[0][1]) / 1000.0, len(chunks(path, [s["s"] for s in secs])),
                                                 ("需要留意：" + "；".join(warn)) if warn else "坡度没有超限" + ("，最低净高 %.0f。" % hr[0] if hr and hr[0] else "，上方没有量到构件。"))
        data = [["%.2f – %.2f" % (a / 1000.0, b / 1000.0), "%.2f" % ((b - a) / 1000.0), "%.3f → %.3f" % (za / 1000.0, zb / 1000.0), "%.2f%%" % k,
                 "弯道" if cv else "直线", "" if ok else "超限"] for a, b, za, zb, k, cv, ok in rows]
        if not ui_preview(TITLE + " · 预览", intro, [("里程 m", 160), ("长 m", 90), ("标高 m", 200), ("坡度", 90), ("线形", 80), ("", 80)], data, "看三维效果"):
            return
        sc = S3Scene()
        ramp_scene(sc, secs, rows, c["侧墙高"])
        if v3_confirm(TITLE + " · 三维预览（还没改模型）", [intro, ""] + ["  ".join(d) for d in data], sc) == "ok":
            self.result = (path, secs)
            self.Close()


def pick_type(cls, text):
    if text == NEW_FLOOR:
        return ar_ensure_type(doc, cls, "THL 坡道板 250mm", 250.0)
    if text == NEW_WALL:
        return ar_ensure_type(doc, cls, "THL 坡道侧墙 200mm", 200.0)
    return [t for t in ar_layer_types(doc, cls) if ar_name(t) == text][0]


def main():
    try:
        path = read_path()
    except ValueError as ex:
        forms.alert("%s。" % ex, title=TITLE)
        return
    if not path:
        forms.alert("先用模型线或详图线画出坡道中心线（直线和圆弧首尾相接），选中它们再运行。", title=TITLE)
        return
    cfg = ar_load(CFG, DEFAULTS)
    f = MainForm(path, cfg)
    ff_fit(f)
    f.ShowDialog()
    if not f.result:
        return
    ar_save(CFG, cfg)
    path, secs = f.result
    nw = 0
    try:
        with ArTx(doc, TITLE):
            level = level_below(min(min(s["left"][2], s["right"][2]) for s in secs))
            ft = pick_type(DB.FloorType, cfg["板类型"])
            slabs = []
            for a, b in chunks(path, [s["s"] for s in secs]):
                e = make_slab(secs[a:b + 1], ft, level)
                ar_mark(e, "THL坡道")
                slabs.append(e)
            if cfg["侧墙高"] > 0:
                for w in make_walls(secs, cfg["侧墙高"], pick_type(DB.WallType, cfg["墙类型"]), level):
                    ar_mark(w, "THL坡道侧墙")
                    nw += 1
    except Exception:
        forms.alert("生成失败，已全部回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    area = sum(e.get_Parameter(DB.BuiltInParameter.HOST_AREA_COMPUTED).AsDouble() for e in slabs) * 0.09290304
    forms.alert("已生成坡道板 %d 块，面积 %.1f m²%s。\n上层楼板的洞口需要自己开。可 Ctrl+Z 一次撤销。" % (len(slabs), area, "，侧墙 %d 段" % nw if nw else ""), title=TITLE)


if __name__ == "__main__":
    main()
