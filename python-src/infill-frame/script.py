# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "二次结构\n布置"
__author__ = "tianheluo"
__doc__ = ("给砌体填充墙批量布置二次结构：构造柱、过梁、圈梁（水平系梁），并统计混凝土量。\n"
           "构造柱：墙端、转角、丁字交接、大洞口两侧、超长墙中间；过梁：按洞宽查表定高、两侧搁置；圈梁：超高墙在半高处或就近洞顶。间距、尺寸、过梁表都能改。\n"
           "已有结构柱、剪力墙（含链接模型）的位置不重复加柱。先出清单预览再生成，重跑会替换上次的；一个事务，Ctrl+Z 可撤销。\n"
           "规则默认值是常见做法，具体以设计说明和图集为准；不配钢筋。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米；x 沿墙，z 从墙底起
# ============================================================
# @include _shared/arch_geo.py

DEFAULTS = {"柱宽": 200.0, "最大间距": 5000.0, "大洞口宽": 2100.0, "墙端加柱": True, "交接加柱": True,
            "圈梁起设墙高": 4000.0, "圈梁高": 200.0, "过梁最小洞宽": 300.0, "搁置长度": 250.0,
            "过梁表": "1200=120, 2400=180, 4000=300"}


def parse_table(s):
    """「1200=120, 2400=180」→ [(洞宽上限, 过梁高)]，按洞宽从小到大。"""
    out = []
    for part in s.replace("，", ",").split(","):
        if part.strip():
            a, b = part.split("=")
            out.append((float(a), float(b)))
    if not out:
        raise ValueError("过梁表是空的")
    return sorted(out)


def lintel_h(width, table):
    """洞宽超出表时用最后一档的高度，并返回 False 提醒要单独核算。"""
    for w, h in table:
        if width <= w + 0.5:
            return h, True
    return table[-1][1], False


def openings_of(voids, H):
    """从墙立面的缺口里认门窗洞：[(x0, z0, x1, z1, 洞顶上方还有没有墙)]。梁占掉的顶部缺口不算。"""
    out = []
    for x0, z0, x1, z1 in voids:
        if x1 - x0 < 100 or z1 - z0 < 100:
            continue
        top = z1 >= H - 1.0
        if top and z1 - z0 < H * 0.5:
            continue
        out.append((x0, z0, x1, z1, not top))
    return out


def _hit(c, half, o):
    return c + half > o[0] + 1.0 and c - half < o[2] - 1.0


def plan_wall(w, opt):
    """w：x0,x1 墙的净范围；H 墙高；ends 两端（"free" 自由端 / "join" 与别的砌体墙相接 / "col" 靠着结构 / "none"）；
    join_at 两端转角柱中心；tees 丁字交接处；supports 墙中间已有的结构柱、剪力墙位置；voids 缺口。
    返回 (构件 [(类, x0, x1, z0, z1)], 提醒 [文字])。类：GZ 构造柱、QL 圈梁、GL 过梁。"""
    x0, x1, H = w["x0"], w["x1"], w["H"]
    cw = opt["柱宽"]
    half = cw / 2.0
    ops = openings_of(w["voids"], H)
    notes, cols = [], []

    def add(c, why, shift=False):
        c = max(x0 + half, min(x1 - half, c))
        if any(abs(c - s) < cw for s in w["supports"]):
            return
        bad = [o for o in ops if _hit(c, half, o)]
        if bad and shift:
            cand = [q for o in bad for q in (o[0] - half, o[2] + half)
                    if x0 + half <= q <= x1 - half and not any(_hit(q, half, p) for p in ops)]
            if cand:
                c = min(cand, key=lambda q: abs(q - c))
                bad = []
        if bad:
            notes.append("%s处的构造柱和洞口冲突，没布置" % why)
            return
        if any(abs(c - k) < cw + 50.0 for k in cols):
            return
        cols.append(c)

    if x1 - x0 >= cw:
        for i, kind in enumerate(w["ends"]):
            if kind == "free" and opt["墙端加柱"]:
                add((x0 + half) if i == 0 else (x1 - half), "墙端")
            elif kind == "join" and opt["交接加柱"]:
                add(w["join_at"][i], "转角")
        if opt["交接加柱"]:
            for s in w["tees"]:
                add(s, "丁字交接")
        for o in ops:
            if o[2] - o[0] >= opt["大洞口宽"] - 0.5:
                for c in (o[0] - half, o[2] + half):
                    if x0 + half - 1 <= c <= x1 - half + 1:
                        add(c, "大洞口边")
        stops = sorted([x0, x1] + cols + [s for s in w["supports"] if x0 < s < x1])
        for a, b in zip(stops, stops[1:]):
            n = int(_ag_m.ceil((b - a) / opt["最大间距"] - 1e-6)) - 1
            for k in range(n):
                add(a + (b - a) * (k + 1) / (n + 1), "墙中", True)
        stops = sorted([x0, x1] + cols + [s for s in w["supports"] if x0 < s < x1])
        far = max(b - a for a, b in zip(stops, stops[1:]))
        if far > opt["最大间距"] * 1.2:
            notes.append("避开洞口后最大柱距仍有 %.1f m，请人工看一下" % (far / 1000.0))
    cols.sort()
    col_cuts = [(c - half, c + half) for c in cols]
    parts = [("GZ", c - half, c + half, 0.0, H) for c in cols]

    rings = []
    if H > opt["圈梁起设墙高"] + 0.5:
        n = int(_ag_m.ceil(H / opt["圈梁起设墙高"] - 1e-6)) - 1
        for k in range(n):
            zc = H * (k + 1) / (n + 1)
            heads = [o[3] for o in ops if o[4] and abs(o[3] - zc) <= 600.0]
            z = min(heads, key=lambda v: abs(v - zc)) if heads else zc - opt["圈梁高"] / 2.0
            if any(abs(z - r) < opt["圈梁高"] + 100.0 for r in rings) or z + opt["圈梁高"] > H:
                continue
            rings.append(z)
            cuts = col_cuts + [(o[0], o[2]) for o in ops if o[1] < z + opt["圈梁高"] - 1 and o[3] > z + 1]
            for a, b in ag_subtract(x0, x1, cuts):
                if b - a > 50.0:
                    parts.append(("QL", a, b, z, z + opt["圈梁高"]))

    lint = []
    for o in sorted(ops):
        if not o[4] or o[2] - o[0] < opt["过梁最小洞宽"] - 0.5:
            continue
        if any(abs(r - o[3]) < 1.0 for r in rings):
            continue                          # 圈梁兼过梁
        a, b = o[0] - opt["搁置长度"], o[2] + opt["搁置长度"]
        if lint and abs(lint[-1][2] - o[3]) < 1.0 and a <= lint[-1][1]:
            lint[-1] = (lint[-1][0], b, o[3], o[2] - lint[-1][4], lint[-1][4], (lint[-1][5] + (o[0] + o[2]) / 2.0) / 2.0)
        else:
            lint.append((a, b, o[3], o[2] - o[0], o[0], (o[0] + o[2]) / 2.0))
    for a, b, z, span, _, mid in lint:
        h, known = lintel_h(span, opt["_表"])
        if not known:
            notes.append("洞宽 %.0f 超出过梁表，按最后一档 %.0f 高，需单独核算" % (span, h))
        if z + h > H + 1.0:
            notes.append("洞顶离墙顶只有 %.0f，放不下 %.0f 高的过梁" % (H - z, h))
            continue
        if any(r < z + h - 1 and r + opt["圈梁高"] > z + 1 for r in rings):
            notes.append("标高 %.0f 处过梁和圈梁相交，请人工调整" % z)
        for p, q in ag_subtract(max(a, x0), min(b, x1), col_cuts):
            if p <= mid <= q:
                parts.append(("GL", p, q, z, z + h))
    return parts, notes


def volume(parts, t):
    """各类构件的混凝土量 m3。"""
    out = {}
    for k, a, b, z0, z1 in parts:
        out[k] = out.get(k, 0.0) + (b - a) * (z1 - z0) * t / 1e9
    return out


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
# @include _shared/look.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/ui_kit.py
# @include _shared/load_fam.py
# @include _shared/arch_rvt.py

doc = revit.doc
TITLE = "二次结构布置"
CFG = "二次结构设置"
MARK = "THL二次结构:"
NAMES = {"GZ": "构造柱", "QL": "圈梁", "GL": "过梁"}
SIZE_PAIRS = [("b", "h"), ("B", "H"), ("宽度", "深度"), ("宽度", "高度"), ("截面宽度", "截面高度"), ("Width", "Depth"), ("Width", "Height")]


def size_params(sym):
    """族类型里控制截面的两个长度参数名；认不出返回 None。"""
    for a, b in SIZE_PAIRS:
        ps = [sym.LookupParameter(a), sym.LookupParameter(b)]
        if all(p is not None and p.StorageType == DB.StorageType.Double and not p.IsReadOnly for p in ps):
            return a, b
    return None


def families(bic):
    """{族名: 一个类型}，只留截面能用两个参数改的族。"""
    out = {}
    for s in DB.FilteredElementCollector(doc).OfClass(DB.FamilySymbol).OfCategory(bic):
        if s.FamilyName not in out and size_params(s):
            out[s.FamilyName] = s
    return out


def sized(base, prefix, b, h):
    """b×h 的类型，没有就复制一个。"""
    name = "%s-%.0fx%.0f" % (prefix, b, h)
    for i in base.Family.GetFamilySymbolIds():
        s = doc.GetElement(i)
        if ar_name(s) == name:
            break
    else:
        s = base.Duplicate(name)
        pb, ph = size_params(s)
        s.LookupParameter(pb).Set(b / AR_FT)
        s.LookupParameter(ph).Set(h / AR_FT)
    if not s.IsActive:
        s.Activate()
    return s


def is_infill(w):
    """直的、非承重、厚度够砌筑的基本墙（单独建的抹灰、面砖薄墙不算）。"""
    return ar_is_straight(w) and not is_structural(w) and w.Width * AR_FT >= 80.0


def is_structural(w):
    p = w.get_Parameter(DB.BuiltInParameter.WALL_STRUCTURAL_SIGNIFICANT)
    return p is not None and p.AsInteger() == 1


def struct_boxes():
    """结构柱、承重墙的外包框（毫米，含已载入的链接）。墙用中心线 + 厚度，柱用外包框。"""
    out = []

    def scan(d, tf):
        for e in DB.FilteredElementCollector(d).OfCategory(DB.BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType():
            p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            if p is not None and (p.AsString() or "").startswith(MARK):
                continue
            bb = e.get_BoundingBox(None)
            if bb is None:
                continue
            pts = [tf.OfPoint(DB.XYZ(x, y, z)) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
            c = ag_bbox([(q.X * AR_FT, q.Y * AR_FT) for q in pts])
            out.append(("box", c, min(q.Z for q in pts) * AR_FT, max(q.Z for q in pts) * AR_FT))
        for w in DB.FilteredElementCollector(d).OfClass(DB.Wall):
            if ar_is_straight(w) and is_structural(w):
                a, b = w.Location.Curve.GetEndPoint(0), w.Location.Curve.GetEndPoint(1)
                a, b = tf.OfPoint(a), tf.OfPoint(b)
                bb = w.get_BoundingBox(None)
                if bb is not None:
                    dz = tf.Origin.Z
                    out.append(("wall", ((a.X * AR_FT, a.Y * AR_FT), (b.X * AR_FT, b.Y * AR_FT), w.Width * AR_FT / 2.0),
                                (bb.Min.Z + dz) * AR_FT, (bb.Max.Z + dz) * AR_FT))
    scan(doc, DB.Transform.Identity)
    for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
        ld = l.GetLinkDocument()
        if ld is not None:
            scan(ld, l.GetTotalTransform())
    return out


def old_parts(walls):
    """这些墙上次由本插件生成的构件。"""
    pre = ["%s%d:" % (MARK, thl_eid(w.Id)) for w in walls]
    return [e for e in ar_marked(doc, [DB.BuiltInCategory.OST_StructuralColumns, DB.BuiltInCategory.OST_StructuralFraming], MARK)
            if any(e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString().startswith(p) for p in pre)]


def near(b, x, y, z0, z1, tol):
    kind, g, lo, hi = b
    if hi < z0 + 100 or lo > z1 - 100:
        return False
    if kind == "box":
        return g[0] - tol <= x <= g[2] + tol and g[1] - tol <= y <= g[3] + tol
    (ax, ay), (bx, by), half = g
    L = max(1.0, _ag_m.hypot(bx - ax, by - ay))
    s = ((x - ax) * (bx - ax) + (y - ay) * (by - ay)) / L
    d = abs((x - ax) * (by - ay) - (y - ay) * (bx - ax)) / L
    return -tol <= s <= L + tol and d <= half + tol


def read_wall(w, others, boxes):
    """Revit 墙 → plan_wall 要的字典。"""
    loops = ar_wall_loops(w)
    if not loops:
        raise Exception("取不到墙立面")
    bx0, bz0, bx1, bz1 = ag_bbox([p for l in loops for p in l])
    loops = [[(x, z - bz0) for x, z in l] for l in loops]
    base, _ = ar_wall_base(w)
    zb = base + bz0
    H = bz1 - bz0
    o, u = ar_wall_axes(w)
    ox, oy = o.X * AR_FT, o.Y * AR_FT
    L = w.Location.Curve.Length * AR_FT
    t = w.Width * AR_FT
    ends = []
    for i, s in enumerate((0.0, L)):
        x, y = ox + u.X * s, oy + u.Y * s
        joined = [e for e in w.Location.get_ElementsAtJoin(i) if ar_is_straight(e) and e.Id != w.Id and e.Width * AR_FT >= 80.0]
        if any(near(b, x, y, zb, zb + H, 100.0) for b in boxes) or any(is_structural(e) for e in joined):
            ends.append("col")
        elif not joined:
            ends.append("free")
        elif all(abs(ar_wall_axes(e)[1].CrossProduct(u).Z) < 0.02 for e in joined):
            ends.append("none")               # 只是同一直线上接着的墙
        else:
            ends.append("join")
    tees = []
    for e in others:
        if e.Id == w.Id:
            continue
        _, v = ar_wall_axes(e)
        if abs(v.CrossProduct(u).Z) < 0.02:
            continue
        eb, eh = ar_wall_base(e)
        if eb > zb + H - 100 or eb + eh < zb + 100:
            continue
        for k in (0, 1):
            q = e.Location.Curve.GetEndPoint(k)
            dx, dy = q.X * AR_FT - ox, q.Y * AR_FT - oy
            s = dx * u.X + dy * u.Y
            if abs(dx * u.Y - dy * u.X) <= t / 2.0 + e.Width * AR_FT / 2.0 + 20 and 300 < s < L - 300:
                tees.append(s)
    supports = []
    for b in boxes:
        s, run = bx0, []
        while s <= bx1:
            if near(b, ox + u.X * s, oy + u.Y * s, zb, zb + H, 0.0):
                run.append(s)
            s += 50.0
        if run:
            supports.append((run[0] + run[-1]) / 2.0)
    return {"x0": bx0, "x1": bx1, "H": H, "t": t, "zb": zb, "ends": ends, "join_at": (0.0, L), "tees": tees,
            "supports": supports, "voids": ag_voids(loops), "o": o, "u": u, "wall": w}


PART_COLORS = {"GZ": (0.71, 0.33, 0.24), "QL": (0.24, 0.44, 0.71), "GL": (0.88, 0.56, 0.18)}


def jobs_scene(jobs, limit=150):
    """要布置的二次结构：墙半透明，构造柱红、圈梁蓝、过梁橙。墙太多只画前面的。"""
    s = S3Scene()
    o0 = jobs[0][0]["o"]
    z0 = min(d["zb"] for d, _ in jobs[:limit])
    for d, parts in jobs[:limit]:
        def P(x, z):
            return ((d["o"].X - o0.X) * AR_FT + d["u"].X * x, (d["o"].Y - o0.Y) * AR_FT + d["u"].Y * x, d["zb"] - z0 + z)
        t = d["t"]
        s.bar(P(d["x0"], d["H"] / 2.0), P(d["x1"], d["H"] / 2.0), t * 0.9, d["H"], (0.80, 0.80, 0.78), 0.22)
        for k, a, b, za, zb in parts:
            if b - a > 1.0 and zb - za > 1.0:
                s.bar(P(a, (za + zb) / 2.0), P(b, (za + zb) / 2.0), t + 4.0, zb - za, PART_COLORS[k])
    s.note = "红：构造柱，蓝：圈梁，橙：过梁" + ("（只画前 %d 道墙）" % limit if len(jobs) > limit else "")
    return s


class MainForm(WF.Form):
    def __init__(self, walls, picked, cfg, cf, bf):
        self.walls, self.cfg, self.result = walls, cfg, None
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(760, 620)
        ui_lbl(self, "勾选要布置的填充墙类型（承重墙、幕墙不在内）" + ("，只处理选中的墙" if picked else ""), 12, 8, 700)
        self.lv = ui_checklist(self, [("墙类型", 420), ("厚 mm", 80), ("道数", 80)], 12, 34, 736, 210)
        by = {}
        for w in walls:
            by.setdefault(ar_name(w.WallType), []).append(w)
        for n in sorted(by, key=natural_key):
            ui_item(self.lv, [n, "%.0f" % (by[n][0].Width * AR_FT), len(by[n])], by[n],
                    picked or any(k in n for k in ("砌", "填充", "砖", "加气")))
        ui_lbl(self, "柱用的族", 12, 256, 70)
        self.c_col = ui_combo(self, sorted(cf), 86, 256, 200)
        ui_btn(self, "载入族…", 290, 254, 78, 26, cb=lambda: self.more(self.c_col, cf, DB.BuiltInCategory.OST_StructuralColumns, "结构柱"))
        ui_lbl(self, "梁用的族", 384, 256, 70)
        self.c_beam = ui_combo(self, sorted(bf), 458, 256, 208)
        ui_btn(self, "载入族…", 670, 254, 78, 26, cb=lambda: self.more(self.c_beam, bf, DB.BuiltInCategory.OST_StructuralFraming, "结构框架（梁）"))
        for c, k in ((self.c_col, "柱族"), (self.c_beam, "梁族")):
            if c.Items.Count:
                c.SelectedIndex = max(0, c.Items.IndexOf(cfg.get(k) or ""))
        self.t = {}
        items = [("柱宽", "构造柱宽（沿墙）"), ("最大间距", "构造柱最大间距"), ("大洞口宽", "洞宽≥此值两侧加柱"), ("圈梁起设墙高", "墙高超过此值设圈梁"),
                 ("圈梁高", "圈梁高"), ("过梁最小洞宽", "洞宽≥此值设过梁"), ("搁置长度", "过梁每侧搁置")]
        for i, (k, l) in enumerate(items):
            x, y = 12 + (i % 2) * 372, 296 + (i // 2) * 34
            ui_lbl(self, l + " mm", x, y, 220)
            self.t[k] = ui_text(self, "%g" % cfg[k], x + 224, y, 80)
        ui_lbl(self, "过梁高（洞宽上限=梁高）", 12, 436, 170)
        self.t_tab = ui_text(self, cfg["过梁表"], 186, 436, 562)
        self.k = {}
        for i, (k, l) in enumerate((("墙端加柱", "自由墙端加构造柱"), ("交接加柱", "转角和丁字交接处加构造柱"))):
            c = WF.CheckBox()
            c.Text, c.Checked = l, bool(cfg[k])
            c.Location, c.Size = SD.Point(12 + i * 220, 472), SD.Size(210, 24)
            self.Controls.Add(c)
            self.k[k] = c
        ui_lbl(self, "默认值是常见做法，出图前请对照本项目的结构说明和图集。只布置构件，不配钢筋。", 12, 504, 736, 36)
        ui_btn(self, "计算并预览…", 500, 572, 130, 32, cb=self.run)
        lk_help(self, TITLE, _clips(), 12, 574, 78, 28)
        ui_btn(self, "关闭", 640, 572, 108, 32, cb=self.Close)

    def more(self, combo, fams, bic, what):
        """载入一个 .rfa，加进族清单并选中。"""
        why = "请选%s族，截面要能用类型参数 b、h（或宽度、高度）修改，例如「混凝土-矩形-柱」「混凝土-矩形梁」。" % what
        syms = lf_ask(doc, bic, lambda s: size_params(s) is not None, why, TITLE)
        if syms:
            fams[syms[0].FamilyName] = syms[0]
            lf_put(combo, [syms[0].FamilyName])

    def run(self):
        c = self.cfg
        if self.c_col.SelectedIndex < 0 or self.c_beam.SelectedIndex < 0:
            forms.alert("还没有能改截面尺寸的%s族，请点旁边的「载入族…」。" % ("结构柱" if self.c_col.SelectedIndex < 0 else "结构梁"), title=TITLE)
            return
        try:
            for k in self.t:
                c[k] = float(self.t[k].Text)
            c["过梁表"] = self.t_tab.Text
            c["_表"] = parse_table(c["过梁表"])
            if c["柱宽"] <= 0 or c["最大间距"] <= c["柱宽"] or c["圈梁起设墙高"] <= 0 or c["圈梁高"] <= 0:
                raise ValueError()
        except Exception:
            forms.alert("有数字没填对。尺寸要大于 0，柱间距要大于柱宽；过梁表写成「1200=120, 2400=180」。", title=TITLE)
            return
        for k in self.k:
            c[k] = self.k[k].Checked
        c["柱族"], c["梁族"] = "%s" % self.c_col.SelectedItem, "%s" % self.c_beam.SelectedItem
        walls = [w for it in self.lv.Items if it.Checked for w in it.Tag]
        if not walls:
            forms.alert("先勾选墙类型。", title=TITLE)
            return
        jobs, rows, tot, seen = [], [], {}, []
        boxes = struct_boxes()
        reads = {}
        t = DB.Transaction(doc, TITLE + "：读取")     # 上次生成的梁柱会在墙上留缺口，先临时删掉再读，读完回滚
        t.Start()
        try:
            ar_delete(doc, old_parts(walls))
            doc.Regenerate()
            for w in walls:
                try:
                    reads[thl_eid(w.Id)] = read_wall(w, self.walls, boxes)
                except Exception as ex:
                    reads[thl_eid(w.Id)] = ex
        finally:
            t.RollBack()
        for w in walls:
            try:
                d = reads[thl_eid(w.Id)]
                if isinstance(d, Exception):
                    raise d
                parts, notes = plan_wall(d, c)
            except Exception as ex:
                rows.append([thl_eid(w.Id), ar_name(w.WallType), "", "", "", "跳过：%s" % ex])
                continue
            keep = []
            for p in parts:
                if p[0] == "GZ":              # 转角处两道墙会各算一根，留一根
                    m = (p[1] + p[2]) / 2.0
                    q = (d["o"].X * AR_FT + d["u"].X * m, d["o"].Y * AR_FT + d["u"].Y * m, d["zb"])
                    if any(_ag_m.hypot(q[0] - a, q[1] - b) < c["柱宽"] + 20 and abs(q[2] - z) < 500 for a, b, z in seen):
                        continue
                    seen.append(q)
                keep.append(p)
            for k, v in volume(keep, d["t"]).items():
                tot[k] = tot.get(k, 0.0) + v
            cnt = dict((k, len([p for p in keep if p[0] == k])) for k in NAMES)
            rows.append([thl_eid(w.Id), ar_name(w.WallType), cnt["GZ"], cnt["QL"], cnt["GL"], "；".join(notes)])
            if keep:
                jobs.append((d, keep))
        n = sum(len(k) for _, k in jobs)
        if not n:
            forms.alert("按现在的规则，这些墙不需要布置二次结构。", title=TITLE)
            return
        intro = "%d 道墙，共 %d 个构件。混凝土约：%s。\n这些墙上次由本插件生成的二次结构会先删掉。备注列里的情况需要人工处理。" % (
            len(jobs), n, "，".join("%s %.2f m³" % (NAMES[k], tot[k]) for k in ("GZ", "QL", "GL") if k in tot))
        if ui_preview(TITLE + " · 预览", intro, [("墙 ID", 80), ("墙类型", 220), ("构造柱", 60), ("圈梁", 60), ("过梁", 60), ("备注", 340)], rows, "看三维效果") \
                and v3_confirm(TITLE + " · 三维预览（还没改模型）", [intro, ""] + ["墙 %s：%s" % (r[0], r[5]) for r in rows if r[5]][:60], jobs_scene(jobs)) == "ok":
            self.result = (walls, jobs)
            self.Close()


def place(d, part, cbase, bbase):
    kind, a, b, z0, z1 = part
    w, o, u = d["wall"], d["o"], d["u"]
    level = doc.GetElement(w.LevelId)
    zb = d["zb"]

    def at(s, z):
        return DB.XYZ(o.X + u.X * s / AR_FT, o.Y + u.Y * s / AR_FT, (zb + z) / AR_FT)
    if kind == "GZ":
        sym = sized(cbase, "GZ", b - a, d["t"])
        p = at((a + b) / 2.0, z0)
        e = doc.Create.NewFamilyInstance(p, sym, level, DB.Structure.StructuralType.Column)
        off = zb / AR_FT - level.ProjectElevation
        ar_set(e, DB.BuiltInParameter.FAMILY_TOP_LEVEL_PARAM, level.Id)
        ar_set(e, DB.BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM, off + z1 / AR_FT)
        ar_set(e, DB.BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM, off + z0 / AR_FT)
        ang = _ag_m.atan2(u.Y, u.X)
        if abs(ang) > 1e-6:
            DB.ElementTransformUtils.RotateElement(doc, e.Id, DB.Line.CreateBound(p, p + DB.XYZ.BasisZ), ang)
    else:
        sym = sized(bbase, kind, d["t"], z1 - z0)
        e = doc.Create.NewFamilyInstance(DB.Line.CreateBound(at(a, z1), at(b, z1)), sym, level, DB.Structure.StructuralType.Beam)
        for i in (0, 1):
            DB.Structure.StructuralFramingUtils.DisallowJoinAtEnd(e, i)
    ar_mark(e, "%s%d:%s" % (MARK, thl_eid(w.Id), NAMES[kind]))
    return e


def _clip_infill(s, t):
    s.Frame(s.Ink, 20, 24, 170, 84)
    s.Frame(s.Mute, 112, 58, 40, 50)
    k = s.Ease(t, 0.45, 0.8)
    if k > 0:
        for x in (20, 70, 182):
            s.Box(s.Blue, x, 108 - 84 * k, 8, 84 * k)
        s.Box(s.Blue, 20, 66, 90 * k, 5)
        s.Box(s.Blue, 104, 52, 56 * k, 6)
    s.Button(u'计算并预览', 200, 56, 74, 0.3 < t < 0.45)
    s.Mouse(t, 0, 130, 118, 0.3, 236, 66)
    s.Click(t, 0.34, 236, 66)
    s.Done(t)


def _clips():
    return [lk_clip(u'一次布好柱和梁', u'勾墙类型、按本项目说明填间距，预览没问题再生成构造柱、圈梁、过梁。', _clip_infill)]


def main():
    sel = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    picked = [w for w in sel if is_infill(w)]
    lv = doc.ActiveView.GenLevel
    allw = [w for w in DB.FilteredElementCollector(doc).OfClass(DB.Wall) if is_infill(w)]
    walls = picked or [w for w in allw if lv is None or w.LevelId == lv.Id]
    if not walls:
        forms.alert("没有找到直的填充墙。打开楼层平面，或先选中墙再运行。承重墙、弧形墙不处理。", title=TITLE)
        return
    cf, bf = families(DB.BuiltInCategory.OST_StructuralColumns), families(DB.BuiltInCategory.OST_StructuralFraming)
    cfg = ar_load(CFG, DEFAULTS)
    f = MainForm(walls, bool(picked), cfg, cf, bf)
    ff_fit(f)
    f.ShowDialog()
    if not f.result:
        return
    cfg.pop("_表", None)
    ar_save(CFG, cfg)
    todo, jobs = f.result
    made, errs, nj = [], [], 0
    try:
        with ArTx(doc, TITLE):
            ar_delete(doc, old_parts(todo))
            for d, parts in jobs:
                for p in parts:
                    st = DB.SubTransaction(doc)
                    st.Start()
                    try:
                        e = place(d, p, cf[cfg["柱族"]], bf[cfg["梁族"]])
                        st.Commit()
                        made.append((e, d["wall"], p[0]))
                    except Exception as ex:
                        st.RollBack()
                        errs.append("墙 %d 的%s：%s" % (thl_eid(d["wall"].Id), NAMES[p[0]], ex))
            doc.Regenerate()
            for e, w, _ in made:
                try:
                    if not DB.JoinGeometryUtils.AreElementsJoined(doc, e, w):
                        DB.JoinGeometryUtils.JoinGeometry(doc, e, w)
                    if not DB.JoinGeometryUtils.IsCuttingElementInJoin(doc, e, w):
                        DB.JoinGeometryUtils.SwitchJoinOrder(doc, e, w)
                except Exception:
                    nj += 1
    except Exception:
        forms.alert("生成失败，已全部回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = "已布置：" + "，".join("%s %d 个" % (NAMES[k], len([1 for m in made if m[2] == k])) for k in ("GZ", "QL", "GL")) + "。"
    if nj:
        msg += "\n%d 个构件没能自动扣减墙体，墙的工程量会偏大，需手动连接几何图形。" % nj
    if errs:
        msg += "\n\n失败 %d 个：\n%s" % (len(errs), "\n".join(errs[:10]))
    forms.alert(msg + "\n\n可 Ctrl+Z 一次撤销。", title=TITLE)


if __name__ == "__main__":
    main()
