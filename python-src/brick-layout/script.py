# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "砌体\n排砖"
__author__ = "tianheluo"
__doc__ = ("给选中的砌体墙自动排砖：按砌块规格、灰缝、导墙和顶部斜砌高度逐皮排布，避开门窗洞、构造柱、过梁和圈梁，出排砖立面图和用砖量。\n"
           "上下皮自动错缝，搭接不够的地方会数出来；碎块太短时自动和相邻砌块匀一匀；切下来的余料按能再用估算整块数。\n"
           "排砖图画在新的绘图视图里（切砖带编号和规格表），砌块同时建到三维模型里（常规模型，重跑自动替换），用量可导出 Excel。墙体本身不改；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米；x 沿墙，z 从墙底起
# ============================================================
# @include _shared/arch_geo.py

PRESETS = [("加气块 600×240", 600, 240, 15, 200), ("加气块 600×200", 600, 200, 15, 200), ("加气块 600×300", 600, 300, 15, 200),
           ("空心砌块 390×190", 390, 190, 10, 200), ("标准砖 240×53", 240, 53, 10, 0)]
DEFAULTS = {"块长": 600.0, "块高": 240.0, "灰缝": 15.0, "导墙高": 200.0, "斜砌最小": 120.0, "斜砌最大": 200.0, "比例": 30}


def courses(H, bh, j, base, tmin, tmax):
    """从下到上分皮：[(z0, z1, 类)]。类：base 导墙、full 整皮、cut 切高的一皮、top 顶部斜砌。灰缝在每皮下面。"""
    out = []
    z = 0.0
    if base > 0:
        z = min(base, H)
        out.append((0.0, z, "base"))
    n = max(0, int(_ag_m.floor((H - z - tmin + 1e-6) / (bh + j))))
    for _ in range(n):
        out.append((z + j, z + j + bh, "full"))
        z += j + bh
    r = H - z
    if tmax > 0 and r > tmax + 0.5:
        h = r - tmin - j
        if h < bh / 3.0 and n > 0:                # 这一皮太薄：和下面一皮匀成两皮一样高的
            z0 = out.pop()[0]
            h = (bh + h) / 2.0
            out.append((z0, z0 + h, "cut"))
            z = z0 + h
        if h >= 50.0:
            out.append((z + j, z + j + h, "cut"))
            z += j + h
    elif tmax <= 0 and r - j >= 30.0:
        out.append((z + j, H, "cut"))
        z = H
    if H - z > 1.0 and tmax > 0:
        out.append((z, H, "top"))
    return out


def lay(w, bl, j, first, short):
    """长 w 的一段，第一块长 first，其余整块，返回各块长度。末块短于 short 时和前一块匀开。"""
    if w <= bl + 0.5:
        return [w]
    out = [min(first, w)]
    rem = w - out[0]
    while rem >= bl + j - 0.5:
        out.append(bl)
        rem -= bl + j
    if rem <= 0.5:
        return out
    if rem - j >= short:
        return out + [rem - j]
    tot = out.pop() + rem
    return out + ([tot] if tot <= bl + 0.5 else [(tot - j) / 2.0, (tot - j) / 2.0])


def layout(loops, opt):
    """整面墙排砖。返回 dict(bricks=[(x0,x1,z0,z1,整块?)], base/top=[(x0,x1,z0,z1)], short_lap=搭接不足处数)。"""
    bl, bh, j = opt["块长"], opt["块高"], opt["灰缝"]
    lap = bl / 3.0
    pts = [p for l in loops for p in l]
    H = max(p[1] for p in pts)
    out = {"bricks": [], "base": [], "top": [], "short_lap": 0, "rows": 0}
    prev = []                                     # 下面一皮的竖缝位置
    for z0, z1, kind in courses(H, bh, j, opt["导墙高"], opt["斜砌最小"], opt["斜砌最大"]):
        cells = ag_free(loops, z0, z1)
        if kind in ("base", "top"):
            out[kind] += cells
            prev = []
            continue
        out["rows"] += 1
        joints = []
        for x0, x1, za, zb in cells:
            if x1 - x0 < 20 or zb - za < 20:
                continue
            best = None
            for k, first in enumerate((bl, bl / 2.0, bl * 2.0 / 3.0, bl / 3.0)):
                ps = lay(x1 - x0, bl, j, first, lap)
                js, x = [], x0
                for L in ps[:-1]:
                    js.append(x + L + j / 2.0)
                    x += L + j
                bad = len([q for q in js for p in prev if abs(p - q) < lap - 0.5 and x0 < p < x1])
                cuts = len([L for L in ps if L < bl - 0.5])
                score = (bad, cuts, k)
                if best is None or score < best[0]:
                    best = (score, ps, js, bad)
            _, ps, js, bad = best
            out["short_lap"] += bad
            joints += js
            x = x0
            for L in ps:
                out["bricks"].append((x, x + L, za, zb, L > bl - 0.5 and zb - za > bh - 0.5))
                x += L + j
        prev = joints
    return out


def r5(v):
    return int(round(v / 5.0)) * 5


def specs(bricks):
    """切砖按 长×高（取整到 5 mm）编号，多的在前：{(长, 高): (编号, 块数)}。"""
    c = {}
    for x0, x1, z0, z1, full in bricks:
        if not full:
            k = (r5(x1 - x0), r5(z1 - z0))
            c[k] = c.get(k, 0) + 1
    return dict((k, (i + 1, c[k])) for i, k in enumerate(sorted(c, key=lambda k: (-c[k], -k[0], -k[1]))))


def need_full(bricks, bl, bh):
    """总共要买几整块：整砖 + 切砖按余料再用估算（只切长度的才再用，切了高度的每块算一整块）。"""
    full = len([1 for b in bricks if b[4]])
    only_len = [b[1] - b[0] for b in bricks if not b[4] and b[3] - b[2] > bh - 0.5]
    other = len([1 for b in bricks if not b[4] and b[3] - b[2] <= bh - 0.5])
    return full + ag_pack(only_len, bl, 5.0) + other


def bricks_scene(s, res, limit=2500):
    """各道墙一字排开画进三维场景 s：整砖灰、切砖橙、导墙深灰、顶部斜砌蓝。"""
    X, left = 0.0, limit
    for r in res:
        t, ly = r["t"], r["lay"]
        for key, col in (("base", (0.55, 0.55, 0.53)), ("top", (0.45, 0.60, 0.78))):
            for x0, x1, z0, z1 in ly[key]:
                s.box((X + x0, 0.0, z0), (X + x1, t, z1), col)
        for x0, x1, z0, z1, full in ly["bricks"][:max(0, left)]:
            s.box((X + x0, 0.0, z0), (X + x1, t, z1), (0.80, 0.78, 0.72) if full else (0.90, 0.60, 0.25))
            s.box((X + x0 - 8.0, 8.0, z0 - 8.0), (X + x1 + 8.0, t - 8.0, z1 + 8.0), (0.42, 0.42, 0.40))     # 灰缝，往里收一点
        left -= len(ly["bricks"])
        X += r["L"] + 1000.0
        if left <= 0:
            break
    s.view = "front"
    s.note = "灰：整砖，橙：切砖，蓝：顶部斜砌" + ("（砖太多，只画前 %d 块）" % limit if left < 0 else "")


def cell_area(cells):
    return sum((b - a) * (d - c) for a, b, c, d in cells) / 1e6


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
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/ui_kit.py
# @include _shared/xlsx_lite.py
# @include _shared/arch_rvt.py

doc = revit.doc
TITLE = "砌体排砖"
CFG = "砌体排砖设置"


def wall_label(w):
    p = w.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
    m = (p.AsString() or "").strip() if p is not None else ""
    return m or "墙 %d" % thl_eid(w.Id)


def read(w):
    loops = ar_wall_loops(w)
    if not loops:
        raise Exception("取不到墙立面")
    x0, z0, x1, z1 = ag_bbox([p for l in loops for p in l])
    return [[(x - x0, z - z0) for x, z in l] for l in loops], x1 - x0, z1 - z0


class MainForm(WF.Form):
    def __init__(self, n, cfg):
        self.cfg, self.ok = cfg, False
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(560, 330)
        ui_lbl(self, "已选 %d 道直墙。常用规格" % n, 12, 12, 180)
        self.c = ui_combo(self, ["（自己填）"] + [p[0] for p in PRESETS], 200, 12, 220)
        self.c.SelectedIndex = 0
        self.t = {}
        for i, (k, l) in enumerate((("块长", "砌块长 mm"), ("块高", "砌块高 mm"), ("灰缝", "灰缝 mm"), ("导墙高", "底部导墙高 mm（0=不做）"),
                                    ("斜砌最小", "顶部斜砌最小高 mm"), ("斜砌最大", "顶部斜砌最大高 mm（0=不斜砌）"), ("比例", "图纸比例 1:"))):
            x, y = 12 + (i % 2) * 272, 52 + (i // 2) * 36
            ui_lbl(self, l, x, y, 190)
            self.t[k] = ui_text(self, "%g" % cfg[k], x + 192, y, 64)
        self.c.SelectedIndexChanged += lambda s, e: self.use()
        ui_lbl(self, "上下皮搭接按不小于块长的 1/3 检查。先做好二次结构再排砖：构造柱、过梁扣减了墙体，排砖才会避开它们。", 12, 204, 536, 44)
        self.k_xlsx = WF.CheckBox()
        self.k_xlsx.Text = "画完顺便导出用量 Excel"
        self.k_xlsx.Checked = bool(cfg.get("导出Excel", False))
        self.k_xlsx.Location, self.k_xlsx.Size = SD.Point(12, 252), SD.Size(230, 24)
        self.Controls.Add(self.k_xlsx)
        self.k_model = WF.CheckBox()
        self.k_model.Text = "同时把砌块建到模型里（三维可见）"
        self.k_model.Checked = bool(cfg.get("建模型", True))
        self.k_model.Location, self.k_model.Size = SD.Point(248, 252), SD.Size(300, 24)
        self.Controls.Add(self.k_model)
        ui_btn(self, "计算并预览", 316, 282, 120, 32, cb=self.run)
        lk_help(self, TITLE, _clips(), 12, 284, 78, 28)
        ui_btn(self, "关闭", 446, 282, 100, 32, cb=self.Close)

    def use(self):
        i = self.c.SelectedIndex - 1
        if i >= 0:
            for k, v in zip(("块长", "块高", "灰缝", "导墙高"), PRESETS[i][1:]):
                self.t[k].Text = "%g" % v

    def run(self):
        try:
            v = dict((k, float(t.Text)) for k, t in self.t.items())
            if v["块长"] < 50 or v["块高"] < 20 or min(v.values()) < 0 or v["比例"] < 1 or v["斜砌最大"] < v["斜砌最小"] and v["斜砌最大"] > 0:
                raise ValueError()
        except ValueError:
            forms.alert("有数字没填对：砌块长不小于 50、高不小于 20，斜砌最大高不能小于最小高。", title=TITLE)
            return
        if v["斜砌最大"] <= 0:
            v["斜砌最小"] = 0.0
        self.cfg.update(v)
        self.cfg["比例"] = int(v["比例"])
        self.cfg["导出Excel"] = bool(self.k_xlsx.Checked)
        self.cfg["建模型"] = bool(self.k_model.Checked)
        self.ok = True
        self.Close()


MODEL_MARK = u"砌体排砖:"
COLORS = {"full": (u"排砖-整砖", 196, 190, 178), "cut": (u"排砖-切砖", 217, 101, 10),
          "base": (u"排砖-导墙", 95, 107, 122), "top": (u"排砖-顶部斜砌", 0, 110, 220)}


def brick_material(key):
    name, r, g, b = COLORS[key]
    for m in DB.FilteredElementCollector(doc).OfClass(DB.Material):
        if ar_name(m) == name:
            return m.Id
    i = DB.Material.Create(doc, name)
    doc.GetElement(i).Color = DB.Color(r, g, b)
    return i


def build(res, walls):
    """按排砖结果在每道墙上建砌块实体（每面比墙凸出 3 mm，灰缝处露出墙面），不改墙体；重跑时换掉上次建的。"""
    mats = dict((k, brick_material(k)) for k in COLORS)
    cat = thl_make_eid(DB.BuiltInCategory.OST_GenericModel)
    old = ar_marked(doc, [DB.BuiltInCategory.OST_GenericModel], MODEL_MARK)
    done = set(MODEL_MARK + str(r["id"]) for r in res)
    ar_delete(doc, [e for e in old if e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString() in done])
    count = 0
    for r in res:
        w = walls[r["id"]]
        o, u = ar_wall_axes(w)
        face = w.GetGeometryObjectFromReference(list(DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Exterior))[0])
        n = face.FaceNormal
        half = (r["t"] / 2.0 + 3.0) / AR_FT
        back = (face.Origin - o).DotProduct(n) - w.Width / 2.0 - half        # 墙中心面再退半个厚度
        z0, _ = ar_wall_base(w)
        x0, zz = wall_zero(w)
        start = DB.XYZ(o.X, o.Y, z0 / AR_FT) + n * back
        lay_ = r["lay"]
        shapes = List[DB.GeometryObject]()
        cells = [(a, b, c, d, "full" if full else "cut") for a, b, c, d, full in lay_["bricks"]]
        cells += [(a, b, c, d, "base") for a, b, c, d in lay_["base"]] + [(a, b, c, d, "top") for a, b, c, d in lay_["top"]]
        for xa, xb, za, zb, key in cells:
            if xb - xa < 2 or zb - za < 2:
                continue
            pts = [start + u * ((x + x0) / AR_FT) + DB.XYZ.BasisZ * ((z + zz) / AR_FT) for x, z in ((xa, za), (xb, za), (xb, zb), (xa, zb))]
            loop = DB.CurveLoop()
            for i in range(4):
                loop.Append(DB.Line.CreateBound(pts[i], pts[(i + 1) % 4]))
            loops = List[DB.CurveLoop]()
            loops.Add(loop)
            shapes.Add(DB.GeometryCreationUtilities.CreateExtrusionGeometry(
                loops, n, half * 2, DB.SolidOptions(mats[key], DB.ElementId.InvalidElementId)))
            count += 1
        if not shapes.Count:
            continue
        ds = DB.DirectShape.CreateElement(doc, cat)
        ds.SetShape(shapes)
        ds.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).Set(MODEL_MARK + str(r["id"]))
    return count


def wall_zero(w):
    """立面轮廓左下角（排砖坐标的原点）相对墙起点、墙底的毫米偏移。"""
    pts = [p for l in ar_wall_loops(w) for p in l]
    x0, z0, _, _ = ag_bbox(pts)
    return x0, z0


def draw(view, res, cfg):
    """各道墙从左到右画在一张绘图视图里。"""
    pen = ArPen(doc, view)
    k = float(cfg["比例"])
    j = cfg["灰缝"]
    X = 0.0
    for r in res:
        for l in r["loops"]:
            pen.poly([(X + x, z) for x, z in l], True)
        lay_ = r["lay"]
        for x0, x1, za, zb in lay_["base"]:
            pen.line(X + x0, zb, X + x1, zb)
        for x0, x1, za, zb in lay_["top"]:
            pen.line(X + x0, za, X + x1, za)
            x = x0
            while x + (zb - za) * 0.58 < x1:                 # 斜砌示意：约 60° 斜线
                pen.line(X + x, za, X + x + (zb - za) * 0.58, zb)
                x += 120.0
        bs = lay_["bricks"]
        for a, b in zip(bs, bs[1:] + [None]):
            if b is not None and b[2:4] == a[2:4] and abs(b[0] - a[1] - j) < 0.5:
                pen.line(X + a[1] + j / 2.0, a[2] - j / 2.0, X + a[1] + j / 2.0, a[3] + j / 2.0)
        runs = []
        for b in bs:                                          # 同一皮连着的砖只画一条水平缝
            if runs and runs[-1][2:] == b[2:4] and abs(b[0] - runs[-1][1] - j) < 0.5:
                runs[-1] = (runs[-1][0], b[1], b[2], b[3])
            else:
                runs.append((b[0], b[1], b[2], b[3]))
        for x0, x1, za, zb in runs:
            pen.line(X + x0, zb + j / 2.0, X + x1, zb + j / 2.0)
        for x0, x1, za, zb, full in bs:
            if not full:
                pen.text(X + (x0 + x1) / 2.0, (za + zb) / 2.0 + 1.2 * k, "%d" % r["specs"][(r5(x1 - x0), r5(zb - za))][0], True)
        pen.dims([X, X + r["L"]], -8 * k, False, 1.5 * k)
        pen.dims([0.0, r["H"]], X - 8 * k, True, 1.5 * k)
        note = ["%s  %.0f×%.0f×%.0f" % (r["name"], r["L"], r["H"], r["t"]),
                "整砖 %.0f×%.0f：%d 块；切砖 %d 块；折合整块 %d" % (cfg["块长"], cfg["块高"], r["full"], r["cut"], r["need"])]
        note += ["%d 号  %d×%d：%d 块" % (n, s[0], s[1], c) for s, (n, c) in sorted(r["specs"].items(), key=lambda q: q[1][0])]
        pen.text(X, -14 * k, "\n".join(note))
        X += r["L"] + 60 * k
    return pen.lines


def _clip_brick(s, t):
    s.Frame(s.Ink, 24, 18, 160, 96)
    n = int(s.Ease(t, 0.45, 0.85) * 20)
    for i in range(n):
        row, col = i // 4, i % 4
        off = 16 if row % 2 else 0
        x = 26 + col * 40 - off
        s.Box(s.Blue, max(26, x), 94 - row * 18, 38 - max(0, 26 - x), 16)
    s.Button(u'计算并预览', 196, 56, 76, 0.3 < t < 0.45)
    s.Mouse(t, 0, 130, 118, 0.3, 234, 66)
    s.Click(t, 0.34, 234, 66)
    s.Done(t)


def _clips():
    return [lk_clip(u'选墙就排', u'先选中直墙再点插件，看过预览才画；勾上建模型，三维里能看到每块砖。', _clip_brick)]


def main():
    walls = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    walls = [w for w in walls if ar_is_straight(w)]
    if not walls:
        forms.alert("请先选中要排砖的直墙（可多选），再运行。弧形墙、幕墙不处理。", title=TITLE)
        return
    cfg = ar_load(CFG, DEFAULTS)
    f = MainForm(len(walls), cfg)
    ff_fit(f)
    f.ShowDialog()
    if not f.ok:
        return
    ar_save(CFG, cfg)
    res, errs = [], []
    for w in walls:
        try:
            loops, L, H = read(w)
            ly = layout(loops, cfg)
            bs = ly["bricks"]
            nf = len([1 for b in bs if b[4]])
            res.append({"name": wall_label(w), "id": thl_eid(w.Id), "t": w.Width * AR_FT, "loops": loops, "L": L, "H": H, "lay": ly,
                        "specs": specs(bs), "full": nf, "cut": len(bs) - nf, "need": need_full(bs, cfg["块长"], cfg["块高"])})
        except Exception as ex:
            errs.append("%s：%s" % (wall_label(w), ex))
    if not res:
        forms.alert("没有排出来的墙。\n" + "\n".join(errs[:10]), title=TITLE)
        return
    rows = [[r["name"], "%.0f×%.0f×%.0f" % (r["L"], r["H"], r["t"]), r["lay"]["rows"], r["full"], r["cut"], len(r["specs"]), r["need"],
             r["lay"]["short_lap"] or ""] for r in res]
    intro = "共 %d 道墙，折合整块 %d 块（不含运输和施工损耗）。确认后新建一张绘图视图画排砖图%s。墙体本身不改。\n搭接不足 = 上下皮竖缝错开小于块长 1/3 的处数，多见于洞口和柱边。" % (
        len(res), sum(r["need"] for r in res), u"，并把砌块建到三维模型里（常规模型，重新排砖会自动替换）" if cfg.get("建模型", True) else u"")
    if errs:
        intro += "\n跳过：" + "；".join(errs[:3])
    if not ui_preview(TITLE + " · 预览", intro, [("墙", 130), ("长×高×厚", 150), ("皮数", 60), ("整砖", 70), ("切砖", 70), ("切砖规格", 80), ("折合整块", 80), ("搭接不足", 80)],
                      rows, "看三维效果"):
        return
    sc = S3Scene()
    bricks_scene(sc, res)
    a = v3_confirm(TITLE + " · 三维预览", [intro, ""] + ["%s：整砖 %d，切砖 %d，折合 %d 块" % (r["name"], r["full"], r["cut"], r["need"]) for r in res], sc, "画排砖图")
    if a == "back":
        return main()
    if a != "ok":
        return
    try:
        with ArTx(doc, TITLE):
            v = ar_drafting(doc, "排砖图-%s%s" % (res[0]["name"], " 等%d道" % len(res) if len(res) > 1 else ""), cfg["比例"])
            draw(v, res, cfg)
            if cfg.get("建模型", True):
                build(res, dict((thl_eid(w.Id), w) for w in walls))
    except Exception:
        forms.alert("画图失败，已回滚：\n%s" % traceback.format_exc()[-1500:], title=TITLE)
        return
    if cfg.get("导出Excel"):
        path = forms.save_file(file_ext='xlsx', default_name="砌体用砖量.xlsx", title=TITLE)
        if path:
            a = [["墙", "构件 ID", "长 mm", "高 mm", "厚 mm", "整砖", "切砖", "折合整块", "砌块体积 m³", "导墙 m³", "顶部斜砌 m³", "搭接不足处"]]
            b = [["墙", "编号", "长 mm", "高 mm", "厚 mm", "块数"]]
            for r in res:
                vol = sum((q[1] - q[0]) * (q[3] - q[2]) for q in r["lay"]["bricks"]) * r["t"] / 1e9
                a.append([r["name"], r["id"], round(r["L"]), round(r["H"]), round(r["t"]), r["full"], r["cut"], r["need"], round(vol, 3),
                          round(cell_area(r["lay"]["base"]) * r["t"] / 1000.0, 3), round(cell_area(r["lay"]["top"]) * r["t"] / 1000.0, 3), r["lay"]["short_lap"]])
                b.append([r["name"], "整砖", cfg["块长"], cfg["块高"], round(r["t"]), r["full"]])
                for s, (n, c) in sorted(r["specs"].items(), key=lambda q: q[1][0]):
                    b.append([r["name"], n, s[0], s[1], round(r["t"]), c])
            xlsx_write(path, [("各墙用量", a, {"widths": [16] + [11] * 11}), ("切砖规格", b, {"widths": [16] + [10] * 5})])
    try:
        revit.uidoc.ActiveView = v
    except Exception:
        pass


if __name__ == "__main__":
    main()
