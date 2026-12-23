# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "楼板马凳筋\n布置"
__author__ = "tianheluo"
__doc__ = ("选中楼板，按间距自动算马凳筋（支撑上层钢筋的铁马）的位置、根数、高度、下料长度和重量。\n"
           "按板的真实轮廓排点（梅花形或矩形网格），离板边、洞口留出边距；板厚、保护层、上下层钢筋直径可改。\n"
           "可在当前平面视图里画出马凳位置（小圆圈详图线，出图用），可把明细导出 CSV。画图是一个事务，Ctrl+Z 可撤销；不修改楼板本身。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。单位：毫米。思路参考 velican78/revit-automation（MIT）的 FrogChairs 模块，代码独立重写。
# ============================================================
import math


def point_in_poly(x, y, poly):
    inside = False
    n = len(poly)
    j = n - 1
    for i in range(n):
        xi, yi = poly[i]
        xj, yj = poly[j]
        if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi:
            inside = not inside
        j = i
    return inside


def dist_to_poly(x, y, poly):
    best = float('inf')
    n = len(poly)
    for i in range(n):
        ax, ay = poly[i - 1]
        bx, by = poly[i]
        dx, dy = bx - ax, by - ay
        L = dx * dx + dy * dy
        t = 0.0 if L < 1e-12 else max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / L))
        cx, cy = ax + t * dx, ay + t * dy
        best = min(best, math.hypot(x - cx, y - cy))
    return best


def poly_area(poly):
    s = 0.0
    for i in range(len(poly)):
        x1, y1 = poly[i - 1]
        x2, y2 = poly[i]
        s += x1 * y2 - x2 * y1
    return abs(s) / 2.0


def chair_points(outer, holes, step_x, step_y, edge, hole_edge, stagger=True):
    """outer: 外轮廓 [(x,y)]；holes: 洞口轮廓列表。返回 [(x, y, 旋转角度)]。"""
    xs = [p[0] for p in outer]
    ys = [p[1] for p in outer]
    pts = []
    row = 0
    y = min(ys) + edge
    while y <= max(ys) - edge + 1e-9:
        off = step_x * 0.5 if (stagger and row % 2 == 1) else 0.0
        x = min(xs) + edge + off
        while x <= max(xs) - edge + 1e-9:
            ok = point_in_poly(x, y, outer) and dist_to_poly(x, y, outer) >= edge - 1e-9
            if ok:
                for h in holes:
                    if point_in_poly(x, y, h) or dist_to_poly(x, y, h) < hole_edge:
                        ok = False
                        break
            if ok:
                pts.append((x, y, 90.0 if off else 0.0))
            x += step_x
        row += 1
        y += step_y
    return pts


def chair_size(thick, cover_top, cover_bot, top_d1, top_d2, bot_d1, bot_d2, bar_d, on_bottom_bars=True, shelf=0.0, foot=0.0):
    """返回 dict(height, shelf, foot, cut, kg)；高度不足时抛 ValueError。shelf、foot 填 0 按直径算。"""
    h = thick - cover_top - top_d1 - top_d2 - cover_bot
    if on_bottom_bars:
        h -= bot_d1 + bot_d2
    if h < 35.0:
        raise ValueError("马凳高度只有 {:.0f} mm，板太薄或钢筋太粗".format(h))
    shelf = shelf or max(200.0, bar_d * 20.0)
    foot = foot or max(180.0, bar_d * 15.0)
    cut = shelf + 2.0 * h + 2.0 * foot
    kg = cut / 1000.0 * 0.00617 * bar_d * bar_d
    return dict(height=round(h, 1), shelf=round(shelf, 1), foot=round(foot, 1), cut=round(cut, 1), kg=round(kg, 3))


def chairs_scene(s, outer, holes, thick, cfg, limit=400):
    """一块板的马凳画进三维场景 s，坐标平移到板角。返回 (尺寸, 点数)。"""
    size = size_of(thick, cfg)
    pts = chair_points(outer, holes, cfg['sx'], cfg['sy'], cfg['edge'], cfg['hole'], cfg['stagger'])
    if not pts:
        raise ValueError("按这些间距和边距，这块板里一个马凳也放不下")
    ox, oy = min(p[0] for p in outer), min(p[1] for p in outer)
    flat = [(x - ox, y - oy) for x, y in outer]
    for lp, col in [(flat, (0.55, 0.60, 0.68))] + [([(x - ox, y - oy) for x, y in h], (0.88, 0.32, 0.28)) for h in holes]:
        for i in range(len(lp)):                        # 板边和洞边画一圈细框
            a, b = lp[i - 1], lp[i]
            if a != b:
                for z in (0.0, thick):
                    s.bar((a[0], a[1], z), (b[0], b[1], z), 12.0, 12.0, col)
    z0 = cfg['cb'] + (cfg['bot'][0] + cfg['bot'][1] if cfg.get('onbars', True) else 0.0) + cfg['bar'] / 2.0
    z1, r = z0 + size['height'] - cfg['bar'], cfg['bar'] / 2.0
    col, h, ft = (0.88, 0.56, 0.18), size['shelf'] / 2.0, size['foot'] / 2.0
    for x, y, a in pts[:limit]:
        u, v = ((0.0, 1.0), (1.0, 0.0)) if a else ((1.0, 0.0), (0.0, 1.0))
        P = lambda p, q, z: (x - ox + u[0] * p + v[0] * q, y - oy + u[1] * p + v[1] * q, z)
        s.cyl(P(-h, 0, z1), P(h, 0, z1), r, col, 1.0, 6)
        for e in (-h, h):
            s.cyl(P(e, 0, z0), P(e, 0, z1), r, col, 1.0, 6)
            s.cyl(P(e, -ft, z0), P(e, ft, z0), r, col, 1.0, 6)
    s.note = "这块板 %d 个，高 %.0f mm，单个下料 %.0f mm、%.3f kg%s" % (len(pts), size['height'], size['cut'], size['kg'], "，只画了前 %d 个" % limit if len(pts) > limit else "")
    return size, len(pts)


def size_of(thick, cfg):
    return chair_size(thick, cfg['ct'], cfg['cb'], cfg['top'][0], cfg['top'][1], cfg['bot'][0], cfg['bot'][1], cfg['bar'],
                      cfg.get('onbars', True), cfg.get('shelf', 0.0), cfg.get('foot', 0.0))


# ============================================================
# Revit
# ============================================================
import io
import csv
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/scene3d.py
# @include _shared/view3d.py
# @include _shared/settings_ui.py
# @include _shared/arch_geo.py
# @include _shared/arch_rvt.py

TITLE = "楼板马凳筋布置"
FT = 304.8
CFG = "马凳筋布置设置"
DEFAULTS = {"sx": 1000.0, "sy": 1000.0, "edge": 250.0, "hole": 250.0, "stagger": True, "ct": 15.0, "cb": 15.0, "t1": 12.0, "t2": 12.0,
            "b1": 12.0, "b2": 12.0, "bar": 12.0, "onbars": True, "shelf": 0.0, "foot": 0.0}
FIELDS = [
    {"kind": "header", "label": "布置（mm）"},
    {"key": "sx", "label": "X 方向间距", "kind": "num", "min": 100, "max": 5000},
    {"key": "sy", "label": "Y 方向间距", "kind": "num", "min": 100, "max": 5000},
    {"key": "edge", "label": "离板边", "kind": "num", "min": 0, "max": 5000},
    {"key": "hole", "label": "离洞口边", "kind": "num", "min": 0, "max": 5000},
    {"key": "stagger", "label": "梅花形", "kind": "bool", "bool_text": "隔行错开半个间距"},
    {"kind": "header", "label": "板的保护层和钢筋（mm）"},
    {"key": "ct", "label": "上保护层", "kind": "num", "min": 0, "max": 200},
    {"key": "cb", "label": "下保护层", "kind": "num", "min": 0, "max": 200},
    {"key": "t1", "label": "上层主筋直径", "kind": "num", "min": 0, "max": 50},
    {"key": "t2", "label": "上层分布筋直径", "kind": "num", "min": 0, "max": 50},
    {"key": "b1", "label": "下层主筋直径", "kind": "num", "min": 0, "max": 50},
    {"key": "b2", "label": "下层分布筋直径", "kind": "num", "min": 0, "max": 50},
    {"kind": "header", "label": "马凳（mm）"},
    {"key": "bar", "label": "马凳筋直径", "kind": "num", "min": 4, "max": 50},
    {"key": "onbars", "label": "放在哪", "kind": "bool", "bool_text": "放在下层钢筋上（不勾 = 直接放在垫块高度上）"},
    {"key": "shelf", "label": "上横筋长", "kind": "num", "min": 0, "max": 2000, "hint": "0 = 自动：20 倍直径，不小于 200"},
    {"key": "foot", "label": "底脚长", "kind": "num", "min": 0, "max": 2000, "hint": "0 = 自动：15 倍直径，不小于 180"},
]


def to_cfg(v):
    d = dict(v)
    d["top"], d["bot"] = (v["t1"], v["t2"]), (v["b1"], v["b2"])
    return d


def thick_of(f):
    tp = f.get_Parameter(DB.BuiltInParameter.FLOOR_ATTR_THICKNESS_PARAM)
    return tp.AsDouble() * FT if tp else 0.0


def show_of(floor):
    outer, holes, thick = [(0.0, 0.0), (5000.0, 0.0), (5000.0, 4000.0), (0.0, 4000.0)], [], 150.0
    try:
        o, h, _z = loops_mm(floor)
        if o:
            outer, holes, thick = o, h, thick_of(floor)
    except Exception:
        pass

    def show(v):
        s = S3Scene()
        chairs_scene(s, outer, holes, thick, to_cfg(v))
        return s
    return show


def loops_mm(floor):
    """楼板顶面的轮廓（毫米，平面投影）。返回 (外轮廓, [洞口], 顶面标高英尺)。"""
    refs = DB.HostObjectUtils.GetTopFaces(floor)
    best = None
    for r in refs:
        face = floor.GetGeometryObjectFromReference(r)
        if isinstance(face, DB.PlanarFace) and (best is None or face.Area > best.Area):
            best = face
    if best is None:
        return None, [], 0.0
    polys = []
    for loop in best.GetEdgesAsCurveLoops():
        pts = []
        for c in loop:
            tess = list(c.Tessellate())
            for p in tess[:-1]:
                pts.append((p.X * FT, p.Y * FT))
        if len(pts) >= 3:
            polys.append(pts)
    polys.sort(key=poly_area, reverse=True)
    return (polys[0] if polys else None), polys[1:], best.Origin.Z


def main():
    doc, uidoc = revit.doc, revit.uidoc
    floors = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    floors = [f for f in floors if isinstance(f, DB.Floor)]
    if not floors:
        forms.alert("请先选中一块或多块楼板。", title=TITLE)
        return
    val = ar_load(CFG, DEFAULTS)
    val = su_fields_dialog(TITLE, "选了 %d 块楼板，预览的是第一块。点「保存」计算全部楼板。" % len(floors), FIELDS, val, DEFAULTS, width=760, height=700,
                           preview=show_of(floors[0]))
    if val is None:
        return
    ar_save(CFG, val)
    cfg = to_cfg(val)
    results, errs = [], []
    for f in floors:
        thick = thick_of(f)
        try:
            size = size_of(thick, cfg)
        except ValueError as ex:
            errs.append("楼板 {}：{}".format(thl_eid(f.Id), ex))
            continue
        outer, holes, ztop = loops_mm(f)
        if outer is None:
            errs.append("楼板 {}：取不到顶面轮廓".format(thl_eid(f.Id)))
            continue
        pts = chair_points(outer, holes, cfg['sx'], cfg['sy'], cfg['edge'], cfg['hole'], cfg['stagger'])
        results.append(dict(f=f, thick=thick, size=size, pts=pts, z=ztop))
    if not results:
        forms.alert("没有可计算的楼板。\n" + "\n".join(errs), title=TITLE)
        return
    total = sum(len(r['pts']) for r in results)
    kg = sum(len(r['pts']) * r['size']['kg'] for r in results)
    lines = ["楼板 {}：板厚 {:.0f}，{} 个，高 {:.0f}，下料 {:.0f} mm".format(
        thl_eid(r['f'].Id), r['thick'], len(r['pts']), r['size']['height'], r['size']['cut']) for r in results]
    head = "共 {} 块楼板，马凳 {} 个，约 {:.1f} kg。".format(len(results), total, kg)
    if errs:
        head += "\n跳过 {} 块：\n".format(len(errs)) + "\n".join(errs[:5])
    view = doc.ActiveView
    can_draw = isinstance(view, DB.ViewPlan)
    opts = ["导出明细 CSV"] + (["在当前平面视图里画出马凳位置"] if can_draw else []) + ["只看结果"]
    pick = forms.CommandSwitchWindow.show(opts, message=head + "\n" + "\n".join(lines[:8]))
    if pick == "导出明细 CSV":
        path = forms.save_file(file_ext='csv', default_name="马凳筋明细.csv", title=TITLE)
        if path:
            with io.open(path, 'w', encoding='utf-8-sig', newline='') as fp:
                w = csv.writer(fp)
                w.writerow(["楼板ID", "板厚mm", "序号", "X mm", "Y mm", "转角°", "高度mm", "下料mm", "单重kg"])
                for r in results:
                    for i, (x, y, a) in enumerate(r['pts']):
                        w.writerow([thl_eid(r['f'].Id), round(r['thick']), i + 1, round(x), round(y), a,
                                    r['size']['height'], r['size']['cut'], r['size']['kg']])
            forms.alert("已导出：\n" + path, title=TITLE)
    elif pick == "在当前平面视图里画出马凳位置":
        if total > 3000 and not forms.alert("要画 {} 个圆圈，可能较慢。继续吗？".format(total), title=TITLE, yes=True, no=True):
            return
        rad = 50.0 / FT
        made = 0
        with revit.Transaction(TITLE + "：画位置"):
            for r in results:
                for x, y, a in r['pts']:
                    c = DB.Arc.Create(DB.Plane.CreateByNormalAndOrigin(DB.XYZ.BasisZ, DB.XYZ(x / FT, y / FT, view.GenLevel.Elevation if view.GenLevel else 0.0)),
                                      rad, 0.0, 2 * math.pi)
                    doc.Create.NewDetailCurve(view, c)
                    made += 1
        forms.alert("已在视图「{}」画出 {} 个马凳位置（直径 100 mm 的详图圆）。".format(view.Name, made), title=TITLE)


if __name__ == "__main__":
    main()
