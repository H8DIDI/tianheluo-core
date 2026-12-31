# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "墙地砖\n铺贴排版"
__author__ = "tianheluo"
__doc__ = ("点选墙面、地面或顶面，按砖规格和缝宽自动排版：起铺位置可自动优化（避免窄条），支持通缝和错缝，出排版图和用砖量。\n"
           "门窗洞、柱边等不规则轮廓按真实形状扣除；切砖自动编号，列出规格、块数、折合整砖和损耗率。\n"
           "地面可直接画在当前平面里，墙面画在新的绘图视图里，用量可导出 Excel。不修改模型构件；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米，面内坐标
# ============================================================
# @include _shared/arch_geo.py

MODES = ("自动（避免窄条）", "起边整砖", "末边整砖", "居中")
BONDS = (("通缝", 1), ("错缝 1/2", 2), ("错缝 1/3", 3))
DEFAULTS = {"砖宽": 600.0, "砖高": 600.0, "缝宽": 2.0, "横向": MODES[0], "竖向": MODES[1], "铺法": "通缝", "比例": 30}


def edge_pieces(W, w, j, off):
    """第一块左边缘在 off（≤0）时，两边那块砖的可见宽度。"""
    left = w + off
    n = int(_ag_m.floor((W - off) / (w + j) + 1e-9))
    x = off + n * (w + j)
    right = min(W - x, w)
    if right <= 0.5:                 # 正好收在缝上
        right = w
    return min(left, W), min(right, W)


def axis_start(W, w, j, mode, bond=1):
    """沿一个方向的起铺位置：第一块的左边缘（-(w+j) < off ≤ 0）。错缝时（bond>1）每种错开的皮都算进去。"""
    p = w + j

    def norm(v):
        v = v % p
        v = v - p if v > 1e-6 else 0.0
        return 0.0 if v <= -w + 1e-6 else v
    cands = {"起边整砖": 0.0, "末边整砖": norm(W - w)}
    mids = [norm(W / 2.0 - w / 2.0), norm(W / 2.0 + j / 2.0)]        # 中线对砖心 / 对砖缝
    shifts = [p * k / float(bond) for k in range(bond)]
    edges = lambda o: [e for d in shifts for e in edge_pieces(W, w, j, norm(o - d))]
    good = lambda o: min(edges(o))
    cands["居中"] = max(mids, key=good)
    if mode in cands:
        return cands[mode]
    full = lambda o: len([1 for e in edges(o) if e >= w - 0.5])
    opts = [cands["起边整砖"], cands["末边整砖"], cands["居中"]]
    if bond > 1:
        opts += [norm(-p * k / 12.0) for k in range(1, 12)]
    wide = [o for o in opts if good(o) >= w / 3.0]
    if wide:                           # 都不出窄条时，切得最少的优先
        return max(wide, key=lambda o: (full(o), good(o)))
    return max(opts, key=good)


def layout(loops, opt, bond=1):
    """loops：第一条是外轮廓，其余是洞。返回 (砖 [(x0,y0,x1,y1, 宽, 高, 面积, 整砖?)], 竖缝, 横缝)。
    宽高是切完后的外包尺寸；缝 = [(固定坐标, 起, 止)]，已裁到轮廓内。"""
    w, h, j = opt["砖宽"], opt["砖高"], opt["缝宽"]
    x0, y0, x1, y1 = ag_bbox(loops[0])
    if (x1 - x0) / (w + j) * (y1 - y0) / (h + j) > 20000:
        raise ValueError("砖数超过 2 万块，请分块选面")
    ox = x0 + axis_start(x1 - x0, w, j, opt["横向"], bond)
    oy = y0 + axis_start(y1 - y0, h, j, opt["竖向"])
    tiles, vs, hs = [], [], []
    row, y = 0, oy
    while y < y1 - 0.5:
        x = ox - (row % bond) * (w + j) / float(bond)
        if y > y0 + 0.5:
            hs += [(y - j / 2.0, a, b) for a, b in ag_chord(loops, y - j / 2.0, x0, x1, False)]
        while x < x1 - 0.5:
            if x > x0 + 0.5:
                vs += [(x - j / 2.0, a, b) for a, b in ag_chord(loops, x - j / 2.0, y - j / 2.0, y + h + j / 2.0)]
            out = ag_clip_rect(loops[0], x, y, x + w, y + h)
            area = abs(ag_area(out)) if len(out) > 2 else 0.0
            cut = []
            for l in loops[1:]:
                c = ag_clip_rect(l, x, y, x + w, y + h)
                a = abs(ag_area(c)) if len(c) > 2 else 0.0
                if a > 1.0:
                    cut.append(c)
                    area -= a
            if area > 100.0:
                bb = ag_bbox(out)
                if cut:
                    cells = ag_free([out] + cut, y, y + h)
                    if cells:
                        bb = (min(c[0] for c in cells), min(c[2] for c in cells), max(c[1] for c in cells), max(c[3] for c in cells))
                tiles.append((bb[0], bb[1], bb[2], bb[3], bb[2] - bb[0], bb[3] - bb[1], area, area > w * h - 1.0))
            x += w + j
        row += 1
        y += h + j
    return tiles, vs, hs


def specs(tiles):
    """切砖按 宽×高（取整到 1 mm）和是不是矩形归类编号：{(宽, 高, 异形?): (编号, 块数)}。"""
    c = {}
    for t in tiles:
        if not t[7]:
            c[key(t)] = c.get(key(t), 0) + 1
    return dict((k, (i + 1, c[k])) for i, k in enumerate(sorted(c, key=lambda k: (-c[k], -k[0], -k[1], k[2]))))


def key(t):
    return (int(round(t[4])), int(round(t[5])), t[4] * t[5] - t[6] > 100.0)


def tiles_scene(s, res, w, h, limit=3000):
    """各个面一字排开画进三维场景 s：整砖浅灰、切砖橙、窄条（不到三分之一块）红。墙面竖着画，地面平着画。"""
    X, left = 0.0, limit
    for r in res:
        x0, y0, x1, y1 = ag_bbox(r["loops"][0])
        for t in r["tiles"][:max(0, left)]:
            col = (0.84, 0.85, 0.86) if t[7] else ((0.88, 0.32, 0.28) if min(t[4] / w, t[5] / h) < 1.0 / 3.0 - 1e-6 else (0.90, 0.62, 0.25))
            g = min(min(w, h) * 0.01, (t[2] - t[0]) * 0.2, (t[3] - t[1]) * 0.2)          # 每边缩一点，看得出一块一块
            a, b = (X + t[0] - x0 + g, t[1] - y0 + g), (X + t[2] - x0 - g, t[3] - y0 - g)
            if r["flat"]:
                s.box((a[0], a[1], 0.0), (b[0], b[1], 10.0), col)
                s.box((a[0] - g, a[1] - g, -4.0), (b[0] + g, b[1] + g, -2.0), (0.35, 0.36, 0.38))     # 垫一层深色，缝才看得见
            else:
                s.box((a[0], 0.0, a[1]), (b[0], 10.0, b[1]), col)
                s.box((a[0] - g, 12.0, a[1] - g), (b[0] + g, 14.0, b[1] + g), (0.35, 0.36, 0.38))
        left -= len(r["tiles"])
        X += x1 - x0 + 600.0
        if left <= 0:
            break
    s.view = "iso" if res[0]["flat"] else "front"
    s.note = "橙：切砖，红：窄条（不到三分之一块）；异形砖按外框画，砖缝画宽了" + ("（砖太多，只画前 %d 块）" % limit if left < 0 else "")


def need_full(tiles, w, h):
    """折合整砖：只切一个方向的矩形砖按余料再用估算，两个方向都切或异形的每块算一整砖。"""
    n, by_w, by_h = 0, [], []
    for t in tiles:
        rect = not key(t)[2]
        if t[7]:
            n += 1
        elif rect and t[5] > h - 0.5:
            by_w.append(t[4])
        elif rect and t[4] > w - 0.5:
            by_h.append(t[5])
        else:
            n += 1
    return n + ag_pack(by_w, w, 3.0) + ag_pack(by_h, h, 3.0)


# ============================================================
# Revit
# ============================================================
import traceback
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/ui_kit.py
# @include _shared/xlsx_lite.py
# @include _shared/arch_rvt.py

doc = revit.doc
TITLE = "墙地砖铺贴排版"
CFG = "墙地砖铺贴设置"


def face_plane(f):
    """面内坐标轴 (原点, u, v, 是不是水平面)。竖直面从外往里看：u 向右、v 向上；水平面 u 沿最长边。"""
    n = f.FaceNormal
    if abs(n.Z) > 0.999:
        best = None
        for l in f.GetEdgesAsCurveLoops():
            for c in l:
                if isinstance(c, DB.Line) and (best is None or c.Length > best.Length):
                    best = c
        u = best.Direction if best is not None else DB.XYZ.BasisX
        if abs(u.X) >= abs(u.Y):
            u = u if u.X > 0 else u.Negate()
            return f.Origin, u, DB.XYZ.BasisZ.CrossProduct(u), True
        v = u if u.Y > 0 else u.Negate()
        return f.Origin, v.CrossProduct(DB.XYZ.BasisZ), v, True
    u = DB.XYZ.BasisZ.CrossProduct(n).Normalize()
    return f.Origin, u, n.CrossProduct(u), False


def pick_faces():
    try:
        refs = revit.uidoc.Selection.PickObjects(UI.Selection.ObjectType.Face, "点选要铺砖的墙面、地面或顶面（可多选），完成后点选项栏「完成」")
    except Exception:
        return [], 0                   # 用户按 Esc
    out, bad = [], 0
    for r in refs:
        e = doc.GetElement(r)
        f = e.GetGeometryObjectFromReference(r) if isinstance(e, DB.HostObject) else None
        if isinstance(f, DB.PlanarFace):
            o, u, v, flat = face_plane(f)
            loops = ar_face_loops(f, o, u, v)
            loops.sort(key=lambda l: -abs(ag_area(l)))
            out.append({"e": e, "o": o, "u": u, "v": v, "flat": flat, "loops": loops})
        else:
            bad += 1
    return out, bad


class MainForm(WF.Form):
    def __init__(self, n, cfg, can_plan):
        self.cfg, self.ok = cfg, False
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(560, 330)
        ui_lbl(self, "已选 %d 个面" % n, 12, 12, 300)
        self.t = {}
        for i, (k, l) in enumerate((("砖宽", "砖宽 mm"), ("砖高", "砖高 mm"), ("缝宽", "缝宽 mm"), ("比例", "图纸比例 1:"))):
            x, y = 12 + (i % 2) * 272, 48 + (i // 2) * 36
            ui_lbl(self, l, x, y, 120)
            self.t[k] = ui_text(self, "%g" % cfg[k], x + 124, y, 90)
        self.cb = {}
        for i, (k, l, items) in enumerate((("横向", "横向起铺", MODES), ("竖向", "竖向起铺", MODES), ("铺法", "铺法", [b[0] for b in BONDS]))):
            y = 126 + i * 36
            ui_lbl(self, l, 12, y, 120)
            self.cb[k] = ui_combo(self, items, 136, y, 220)
            self.cb[k].SelectedIndex = max(0, self.cb[k].Items.IndexOf(cfg[k]))
        self.k = WF.CheckBox()
        self.k.Text = "地面、顶面的排版直接画在当前平面里"
        self.k.Checked = self.k.Enabled = can_plan
        self.k.Location, self.k.Size = SD.Point(12, 238), SD.Size(500, 24)
        self.Controls.Add(self.k)
        self.k_xlsx = WF.CheckBox()
        self.k_xlsx.Text = "画完顺便导出用量 Excel"
        self.k_xlsx.Checked = bool(cfg.get("导出Excel", False))
        self.k_xlsx.Location, self.k_xlsx.Size = SD.Point(12, 260), SD.Size(290, 24)
        self.Controls.Add(self.k_xlsx)
        ui_btn(self, "计算并预览", 316, 282, 120, 32, cb=self.run)
        lk_help(self, TITLE, _clips(), 12, 286, 78, 28)
        ui_btn(self, "关闭", 446, 282, 100, 32, cb=self.Close)

    def run(self):
        try:
            v = dict((k, float(t.Text)) for k, t in self.t.items())
            if v["砖宽"] < 20 or v["砖高"] < 20 or v["缝宽"] < 0 or v["比例"] < 1:
                raise ValueError()
        except ValueError:
            forms.alert("有数字没填对：砖宽、砖高不小于 20，缝宽不小于 0。", title=TITLE)
            return
        self.cfg.update(v)
        self.cfg["比例"] = int(v["比例"])
        self.cfg["导出Excel"] = bool(self.k_xlsx.Checked)
        for k in self.cb:
            self.cfg[k] = "%s" % self.cb[k].SelectedItem
        self.ok = True
        self.Close()


def draw_one(pen, r, dx, dy, k):
    def mv(p):
        return (p[0] + dx, p[1] + dy)
    for l in r["loops"]:
        pen.poly([mv(p) for p in l], True)
    for c, a, b in r["vs"]:
        pen.line(c + dx, a + dy, c + dx, b + dy)
    for c, a, b in r["hs"]:
        pen.line(a + dx, c + dy, b + dx, c + dy)
    for t in r["tiles"]:
        if not t[7]:
            pen.text((t[0] + t[2]) / 2.0 + dx, (t[1] + t[3]) / 2.0 + dy + 1.2 * k, "%d" % r["specs"][key(t)][0], True)


def note(r, cfg):
    s = ["%s  净面积 %.2f m²" % (r["name"], r["area"]),
         "砖 %g×%g，缝 %g，%s" % (cfg["砖宽"], cfg["砖高"], cfg["缝宽"], cfg["铺法"]),
         "整砖 %d 块，切砖 %d 块，折合整砖 %d 块，损耗 %.1f%%" % (r["full"], r["cut"], r["need"], r["loss"])]
    s += ["%d 号  %d×%d%s：%d 块" % (n, q[0], q[1], " 异形" if q[2] else "", c) for q, (n, c) in sorted(r["specs"].items(), key=lambda z: z[1][0])]
    return "\n".join(s)


def _clip_tile(s, t):
    s.Frame(s.Ink, 24, 18, 160, 96)
    n = int(s.Ease(t, 0.45, 0.85) * 15)
    for i in range(n):
        s.Box(s.Blue, 27 + (i % 5) * 31, 21 + (i // 5) * 31, 29, 29)
    s.Button(u'计算并预览', 196, 56, 76, 0.3 < t < 0.45)
    s.Mouse(t, 0, 130, 118, 0.3, 234, 66)
    s.Click(t, 0.34, 234, 66)
    s.Done(t)


def _clips():
    return [lk_clip(u'选面就排', u'先选墙面或楼板面，填砖的大小和起铺方式，看过预览再画。', _clip_tile)]


def main(picked=None):
    faces, bad = picked or pick_faces()
    if not faces:
        if bad:
            forms.alert("选中的不是墙、楼板、天花板或屋顶上的平面，没法排版。", title=TITLE)
        return
    av = doc.ActiveView
    cfg = ar_load(CFG, DEFAULTS)
    f = MainForm(len(faces), cfg, isinstance(av, DB.ViewPlan) and av.GenLevel is not None and any(x["flat"] for x in faces))
    ff_fit(f)
    f.ShowDialog()
    if not f.ok:
        return
    ar_save(CFG, cfg)
    w, h = cfg["砖宽"], cfg["砖高"]
    errs = []
    res = []
    for i, r in enumerate(faces):
        r["name"] = "面 %d（%s %d）" % (i + 1, r["e"].Category.Name, thl_eid(r["e"].Id))
        try:
            r["tiles"], r["vs"], r["hs"] = layout(r["loops"], cfg, dict(BONDS)[cfg["铺法"]])
        except ValueError as ex:
            errs.append("%s：%s" % (r["name"], ex))
            continue
        if not r["tiles"]:
            errs.append("%s：面太小" % r["name"])
            continue
        r["specs"] = specs(r["tiles"])
        r["full"] = len([1 for t in r["tiles"] if t[7]])
        r["cut"] = len(r["tiles"]) - r["full"]
        r["need"] = need_full(r["tiles"], w, h)
        net = sum(t[6] for t in r["tiles"])
        r["area"] = (abs(ag_area(r["loops"][0])) - sum(abs(ag_area(l)) for l in r["loops"][1:])) / 1e6
        r["loss"] = (r["need"] * w * h / net - 1.0) * 100.0
        r["min"] = min([min(t[4], t[5]) for t in r["tiles"]])
        res.append(r)
    if not res:
        forms.alert("没有排出来的面。\n" + "\n".join(errs), title=TITLE)
        return
    rows = [[r["name"], "%.2f" % r["area"], r["full"], r["cut"], len(r["specs"]), "%.0f" % r["min"], r["need"], "%.1f%%" % r["loss"]] for r in res]
    intro = "共 %d 个面，折合整砖 %d 块（切下的余料按能再用估算，不含破损）。确认后画排版图，不改模型构件。" % (len(res), sum(r["need"] for r in res))
    if errs or bad:
        intro += "\n跳过：" + "；".join(errs[:3] + (["%d 个不是平面" % bad] if bad else []))
    if not ui_preview(TITLE + " · 预览", intro, [("面", 200), ("净面积 m²", 90), ("整砖", 70), ("切砖", 70), ("切砖规格", 80), ("最窄处 mm", 90), ("折合整砖", 80), ("损耗", 70)],
                      rows, "看三维效果"):
        return
    sc = S3Scene()
    tiles_scene(sc, res, w, h)
    a = v3_confirm(TITLE + " · 三维预览", [intro, ""] + [note(r, cfg) + "\n" for r in res], sc, "画排版图")
    if a == "back":
        return main((faces, bad))
    if a != "ok":
        return
    k = float(cfg["比例"])
    v = None
    try:
        with ArTx(doc, TITLE):
            in_plan = [r for r in res if r["flat"] and f.k.Checked]
            for r in in_plan:
                pk = float(av.Scale)
                o = DB.XYZ(r["o"].X, r["o"].Y, av.GenLevel.ProjectElevation)
                pen = ArPen(doc, av, (o, r["u"], r["v"]))
                draw_one(pen, r, 0.0, 0.0, pk)
                bb = ag_bbox(r["loops"][0])
                pen.text(bb[0], bb[1] - 6 * pk, note(r, cfg))
            rest = [r for r in res if r not in in_plan]
            if rest:
                v = ar_drafting(doc, "铺贴排版图-%s" % rest[0]["name"].replace("（", " ").replace("）", ""), cfg["比例"])
                pen = ArPen(doc, v)
                X = 0.0
                for r in rest:
                    x0, y0, x1, y1 = ag_bbox(r["loops"][0])
                    draw_one(pen, r, X - x0, -y0, k)
                    pen.dims([X, X + x1 - x0], -8 * k, False, 1.5 * k)
                    pen.dims([0.0, y1 - y0], X - 8 * k, True, 1.5 * k)
                    pen.text(X, -14 * k, note(r, cfg))
                    X += x1 - x0 + 60 * k
    except Exception:
        forms.alert("画图失败，已回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    if cfg.get("导出Excel"):
        path = forms.save_file(file_ext='xlsx', default_name="墙地砖用量.xlsx", title=TITLE)
        if path:
            a = [["面", "净面积 m²", "整砖", "切砖", "折合整砖", "损耗 %"]] + [[r["name"], round(r["area"], 3), r["full"], r["cut"], r["need"], round(r["loss"], 1)] for r in res]
            b = [["面", "编号", "宽 mm", "高 mm", "异形", "块数"]]
            for r in res:
                b.append([r["name"], "整砖", w, h, "", r["full"]])
                b += [[r["name"], n, q[0], q[1], "是" if q[2] else "", c] for q, (n, c) in sorted(r["specs"].items(), key=lambda z: z[1][0])]
            xlsx_write(path, [("各面用量", a, {"widths": [30] + [12] * 5}), ("切砖规格", b, {"widths": [30] + [10] * 5})])
    if v is not None:
        try:
            revit.uidoc.ActiveView = v
        except Exception:
            pass


if __name__ == "__main__":
    main()
