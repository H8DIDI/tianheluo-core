# -*- coding: utf-8 -*-
__title__ = '管综断面\n排布出图'
__author__ = 'tianheluo'
__doc__ = ('在平面上点两点画一条断面线，自动找出穿过的风管、水管、桥架、线管，按「桥架在上、风管居中、有压水管在下、重力管不动」'
           '和梁底/吊顶限高、间距排出竖向方案，列出每根管现状标高→建议标高和净空是否够。\n'
           '可一键生成：现状/方案对比断面图（绘图视图，带尺寸文字）、真实剖面视图、方案表 Excel；确认后可把建议标高写回模型（Ctrl+Z 可撤销）。')

# ============================================================
# 纯函数（离线测试见 tests/test_ref_ports.py）
# ============================================================
GROUPS = [(u'tray', u'桥架'), (u'duct', u'风管'), (u'press', u'有压水管'), (u'gravity', u'重力管')]
GROUP_NAME = dict(GROUPS)
GRAVITY_KW = u'排水,污水,废水,雨水,重力,通气,冷凝,Sanitary,Storm,Drain,Waste,Vent'


def seg_cross(p0, p1, q0, q1):
    """平面两线段求交：返回 (t, u)（各自 0~1 的位置）或 None。"""
    rx, ry = p1[0] - p0[0], p1[1] - p0[1]
    sx, sy = q1[0] - q0[0], q1[1] - q0[1]
    den = rx * sy - ry * sx
    if abs(den) < 1e-12:
        return None
    qx, qy = q0[0] - p0[0], q0[1] - p0[1]
    t = (qx * sy - qy * sx) / den
    u = (qx * ry - qy * rx) / den
    if -1e-9 <= t <= 1 + 1e-9 and -1e-9 <= u <= 1 + 1e-9:
        return t, u
    return None


def classify(cat, sysname=u'', sysclass=u'', gravity_kw=GRAVITY_KW):
    """类别 + 系统名/分类 → 分组键。"""
    c = (cat or u'').lower()
    if u'tray' in c or u'conduit' in c or u'桥架' in c or u'线管' in c:
        return u'tray'
    if u'duct' in c or u'风管' in c:
        return u'duct'
    text = u'%s %s' % (sysname or u'', sysclass or u'')
    for k in [x.strip() for x in (gravity_kw or u'').replace(u'，', u',').split(u',') if x.strip()]:
        if k.lower() in text.lower():
            return u'gravity'
    return u'press'


def arrange(items, top, bottom, gap, order=(u'tray', u'duct', u'press'), strict=True, fixed=(u'gravity',)):
    """竖向排布（单位 mm）。items: [{id, group, x 横向中心, w 宽, h 高, z 现状底标高}]。
    固定组（重力管）保持现状；其余按 order 自上而下，每根尽量往上贴：不超过 top（梁底），横向和已放的管重叠时放在它下面留 gap。
    strict=True 时后一组整体在前一组最低管下面。返回 {id: {bottom, top, delta, ok, note}}。"""
    placed, res = [], {}
    for it in items:
        if it[u'group'] in fixed:
            placed.append((it[u'x'] - it[u'w'] / 2.0, it[u'x'] + it[u'w'] / 2.0, it[u'z'], it[u'z'] + it[u'h']))
            res[it[u'id']] = {u'bottom': it[u'z'], u'top': it[u'z'] + it[u'h'], u'delta': 0.0,
                              u'ok': it[u'z'] >= bottom - 1e-6, u'note': u'重力管不动'}
    floor = top
    for g in order:
        grp = sorted([i for i in items if i[u'group'] == g], key=lambda i: (-i[u'h'], -i[u'w'], i[u'x']))
        low = None
        for it in grp:
            x0, x1 = it[u'x'] - it[u'w'] / 2.0, it[u'x'] + it[u'w'] / 2.0
            t = min(top, floor) if strict else top
            moved = True
            while moved:
                moved = False
                for a0, a1, b, tp in placed:
                    if a0 < x1 + gap - 1e-6 and a1 > x0 - gap + 1e-6 and b < t + gap - 1e-6 and tp > t - it[u'h'] - gap + 1e-6:
                        t = b - gap
                        moved = True
            b = t - it[u'h']
            placed.append((x0, x1, b, t))
            ok = b >= bottom - 1e-6
            res[it[u'id']] = {u'bottom': b, u'top': t, u'delta': b - it[u'z'], u'ok': ok,
                              u'note': u'' if ok else u'低于吊顶 %d mm' % round(bottom - b)}
            low = b if low is None else min(low, b)
        if low is not None:
            floor = low - gap
    return res


def fmt_size(w, h, round_=False):
    if round_:
        return u'Φ%d' % round(w)
    return u'%d×%d' % (round(w), round(h))


# ============================================================
# Revit
# ============================================================
import os
import io
import json
import math
import time
import clr
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from pyrevit import revit, DB, forms

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'管综断面排布'
FT = 304.8
DOCS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools')
SETTINGS = os.path.join(DOCS, u'管综排布设置.json')
DEFAULTS = {u'top_mm': 3300.0, u'bottom_mm': 2700.0, u'gap_mm': 100.0, u'beam_gap_mm': 50.0, u'auto_beam': True,
            u'order': u'tray', u'strict': True, u'gravity_kw': GRAVITY_KW, u'ins': True,
            u'draw': True, u'section': True, u'excel': False, u'apply': False}
ORDERS = [(u'tray', u'桥架 → 风管 → 有压水管（常用）'), (u'duct', u'风管 → 桥架 → 有压水管'), (u'press', u'有压水管 → 风管 → 桥架')]
ORDER_SEQ = {u'tray': (u'tray', u'duct', u'press'), u'duct': (u'duct', u'tray', u'press'), u'press': (u'press', u'duct', u'tray')}

CATS = [DB.BuiltInCategory.OST_PipeCurves, DB.BuiltInCategory.OST_DuctCurves,
        DB.BuiltInCategory.OST_CableTray, DB.BuiltInCategory.OST_Conduit]


def load_cfg():
    d = dict(DEFAULTS)
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_cfg(d):
    try:
        if not os.path.isdir(DOCS):
            os.makedirs(DOCS)
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def dbl(e, *bips):
    for b in bips:
        try:
            p = e.get_Parameter(getattr(DB.BuiltInParameter, b))
        except Exception:
            p = None
        if p is not None and p.HasValue and p.AsDouble() > 0:
            return p.AsDouble()
    return 0.0


def sys_text(e):
    out = []
    for b in (u'RBS_SYSTEM_NAME_PARAM', u'RBS_PIPING_SYSTEM_TYPE_PARAM', u'RBS_DUCT_SYSTEM_TYPE_PARAM', u'RBS_SYSTEM_CLASSIFICATION_PARAM'):
        try:
            p = e.get_Parameter(getattr(DB.BuiltInParameter, b))
            if p is not None and p.HasValue:
                out.append(p.AsValueString() or p.AsString() or u'')
        except Exception:
            continue
    return u' '.join([x for x in out if x])


def size_of(e, ins):
    """(宽, 高, 是否圆形) 单位英尺；含保温层。"""
    bic = thl_eid(e.Category.Id)
    t = dbl(e, u'RBS_REFERENCE_INSULATION_THICKNESS') if ins else 0.0
    if bic == int(DB.BuiltInCategory.OST_PipeCurves):
        d = dbl(e, u'RBS_PIPE_OUTER_DIAMETER', u'RBS_PIPE_DIAMETER_PARAM')
        return d + 2 * t, d + 2 * t, True
    if bic == int(DB.BuiltInCategory.OST_Conduit):
        d = dbl(e, u'RBS_CONDUIT_OUTER_DIAM_PARAM', u'RBS_CONDUIT_DIAMETER_PARAM')
        return d, d, True
    if bic == int(DB.BuiltInCategory.OST_CableTray):
        return dbl(e, u'RBS_CABLETRAY_WIDTH_PARAM'), dbl(e, u'RBS_CABLETRAY_HEIGHT_PARAM'), False
    d = dbl(e, u'RBS_CURVE_DIAMETER_PARAM')
    if d > 0:
        return d + 2 * t, d + 2 * t, True
    return dbl(e, u'RBS_CURVE_WIDTH_PARAM') + 2 * t, dbl(e, u'RBS_CURVE_HEIGHT_PARAM') + 2 * t, False


def cat_key(e):
    bic = thl_eid(e.Category.Id)
    return {int(DB.BuiltInCategory.OST_PipeCurves): u'Pipe', int(DB.BuiltInCategory.OST_DuctCurves): u'Duct',
            int(DB.BuiltInCategory.OST_CableTray): u'CableTray', int(DB.BuiltInCategory.OST_Conduit): u'Conduit'}.get(bic, u'')


def pick_line():
    try:
        a = uidoc.Selection.PickPoint(u'点断面线起点（Esc 取消）')
        b = uidoc.Selection.PickPoint(u'点断面线终点')
    except Exception:
        return None, None
    return a, b


def collect(a, b, cfg):
    view = doc.ActiveView
    items, elems = [], {}
    L = math.hypot(b.X - a.X, b.Y - a.Y)
    for bic in CATS:
        for e in DB.FilteredElementCollector(doc, view.Id).OfCategory(bic).WhereElementIsNotElementType():
            lc = getattr(e, 'Location', None)
            c = getattr(lc, 'Curve', None) if lc is not None else None
            if c is None or not isinstance(c, DB.Line):
                continue
            p, q = c.GetEndPoint(0), c.GetEndPoint(1)
            r = seg_cross((a.X, a.Y), (b.X, b.Y), (p.X, p.Y), (q.X, q.Y))
            if r is None:
                continue
            if abs(q.Z - p.Z) > 0.9 * c.Length:
                continue  # 立管不算
            t, u = r
            zc = p.Z + (q.Z - p.Z) * u
            w, h, rnd = size_of(e, cfg.get(u'ins'))
            if w <= 0 or h <= 0:
                continue
            g = classify(cat_key(e), sys_text(e), u'', cfg.get(u'gravity_kw') or GRAVITY_KW)
            eid = thl_eid(e.Id)
            elems[eid] = e
            items.append({u'id': eid, u'group': g, u'x': t * L * FT, u'w': w * FT, u'h': h * FT,
                          u'z': (zc - h / 2.0) * FT, u'round': rnd, u'sys': sys_text(e), u'cat': e.Category.Name})
    return items, elems, L


def beam_bottom(a, b):
    """断面线穿过的梁里最低的梁底（英尺），找不到返回 None。"""
    low = None
    for e in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType():
        lc = getattr(e, 'Location', None)
        c = getattr(lc, 'Curve', None) if lc is not None else None
        bb = e.get_BoundingBox(None)
        if c is None or bb is None:
            continue
        p, q = c.GetEndPoint(0), c.GetEndPoint(1)
        if seg_cross((a.X, a.Y), (b.X, b.Y), (p.X, p.Y), (q.X, q.Y)) is None:
            continue
        low = bb.Min.Z if low is None else min(low, bb.Min.Z)
    return low


def level_z():
    v = doc.ActiveView
    try:
        if v.GenLevel is not None:
            return v.GenLevel.Elevation
    except Exception:
        pass
    return 0.0


def fields():
    return [
        {'key': u'top_mm', 'label': u'排布上限（距本层标高 mm）', 'kind': 'num', 'hint': u'一般是梁底或板底。勾了下面自动找梁会用找到的最低梁底。'},
        {'key': u'auto_beam', 'label': u'自动找断面线穿过的梁', 'kind': 'bool', 'hint': u'找到就用最低梁底减「离梁间距」当上限。'},
        {'key': u'beam_gap_mm', 'label': u'离梁间距（mm）', 'kind': 'num', 'min': 0},
        {'key': u'bottom_mm', 'label': u'排布下限（距本层标高 mm）', 'kind': 'num', 'hint': u'吊顶标高 + 检修空间，低于它算净空不足。'},
        {'key': u'gap_mm', 'label': u'管间净距（mm）', 'kind': 'num', 'min': 0, 'hint': u'外壁到外壁（含保温）。'},
        {'key': u'ins', 'label': u'尺寸含保温层', 'kind': 'bool'},
        {'key': u'order', 'label': u'从上到下顺序', 'kind': 'choice', 'choices': ORDERS},
        {'key': u'strict', 'label': u'严格分层', 'kind': 'bool', 'hint': u'勾选：后一类整体排在前一类最低管下面。不勾：横向不重叠的管可以往上贴。'},
        {'key': u'gravity_kw', 'label': u'认作重力管（不动）的系统关键字', 'kind': 'text', 'hint': u'有压让无压：这些管保持现状标高，其它管绕开它们排。'},
        {'key': u'h_out', 'label': u'输出', 'kind': 'header'},
        {'key': u'draw', 'label': u'生成现状/方案对比断面图（绘图视图）', 'kind': 'bool'},
        {'key': u'section', 'label': u'在断面线处建剖面视图', 'kind': 'bool'},
        {'key': u'excel', 'label': u'导出方案表 Excel', 'kind': 'bool'},
        {'key': u'apply', 'label': u'把建议标高写回模型', 'kind': 'bool', 'hint': u'只上下平移穿过断面线的那几段管（坡度不变），和它们相连的管件会跟着调整，个别连不上会列出来。'},
    ]


# ------------------------------------------------------------------ 出图
def text_type():
    return doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType)


def line(view, x0, y0, x1, y1):
    if abs(x1 - x0) + abs(y1 - y0) < 1e-4:
        return
    doc.Create.NewDetailCurve(view, DB.Line.CreateBound(DB.XYZ(x0, y0, 0), DB.XYZ(x1, y1, 0)))


def rect(view, x0, y0, x1, y1):
    line(view, x0, y0, x1, y0)
    line(view, x1, y0, x1, y1)
    line(view, x1, y1, x0, y1)
    line(view, x0, y1, x0, y0)


def circle(view, cx, cy, r):
    c = DB.XYZ(cx, cy, 0)
    doc.Create.NewDetailCurve(view, DB.Arc.Create(c, r, 0.0, math.pi, DB.XYZ.BasisX, DB.XYZ.BasisY))
    doc.Create.NewDetailCurve(view, DB.Arc.Create(c, r, math.pi, 2 * math.pi, DB.XYZ.BasisX, DB.XYZ.BasisY))


def note(view, x, y, s):
    try:
        DB.TextNote.Create(doc, view.Id, DB.XYZ(x, y, 0), s, text_type())
    except Exception:
        pass


def draw_panel(view, items, bottoms, x_off, title, top_mm, bot_mm, width_mm, lvl_mm):
    """一块断面（mm 转英尺画）：上限线、下限线、每根管、标注文字。y 以本层标高为 0。"""
    s = 1.0 / FT
    ox = x_off
    note(view, ox, (top_mm + 600) * s, title)
    line(view, ox - 300 * s, top_mm * s, ox + (width_mm + 300) * s, top_mm * s)
    note(view, ox + (width_mm + 350) * s, (top_mm + 80) * s, u'上限 %d' % round(top_mm))
    line(view, ox - 300 * s, bot_mm * s, ox + (width_mm + 300) * s, bot_mm * s)
    note(view, ox + (width_mm + 350) * s, (bot_mm + 80) * s, u'下限（吊顶）%d' % round(bot_mm))
    for i, it in enumerate(sorted(items, key=lambda k: k[u'x'])):
        b = bottoms[it[u'id']] - lvl_mm
        x = ox + it[u'x'] * s
        if it[u'round']:
            circle(view, x, (b + it[u'h'] / 2.0) * s, it[u'h'] / 2.0 * s)
        else:
            rect(view, x - it[u'w'] / 2.0 * s, b * s, x + it[u'w'] / 2.0 * s, (b + it[u'h']) * s)
        lab = u'%s %s 底%d' % (GROUP_NAME.get(it[u'group'], u''), fmt_size(it[u'w'], it[u'h'], it[u'round']), round(b))
        note(view, x - it[u'w'] / 2.0 * s, (b - 120 - 160 * (i % 2)) * s, lab)


def make_drafting(items, plan, top_abs, bot_abs, lvl_mm, width_mm):
    vft = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Drafting]
    if not vft:
        return None
    v = DB.ViewDrafting.Create(doc, vft[0].Id)
    try:
        v.Scale = 50
    except Exception:
        pass
    try:
        v.Name = u'管综断面方案 %s' % time.strftime(u'%m%d-%H%M%S')
    except Exception:
        pass
    cur = dict((it[u'id'], it[u'z']) for it in items)
    new = dict((k, r[u'bottom']) for k, r in plan.items())
    draw_panel(v, items, cur, 0.0, u'现状断面', top_abs - lvl_mm, bot_abs - lvl_mm, width_mm, lvl_mm)
    draw_panel(v, items, new, (width_mm + 2500) / FT, u'排布方案', top_abs - lvl_mm, bot_abs - lvl_mm, width_mm, lvl_mm)
    return v


def make_section(a, b, zlo, zhi):
    vft = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Section]
    if not vft:
        return None
    d = DB.XYZ(b.X - a.X, b.Y - a.Y, 0).Normalize()
    up = DB.XYZ.BasisZ
    vd = d.CrossProduct(up)
    mid = DB.XYZ((a.X + b.X) / 2.0, (a.Y + b.Y) / 2.0, 0)
    half = math.hypot(b.X - a.X, b.Y - a.Y) / 2.0
    tf = DB.Transform.Identity
    tf.Origin = mid
    tf.BasisX = d
    tf.BasisY = up
    tf.BasisZ = vd
    box = DB.BoundingBoxXYZ()
    box.Transform = tf
    box.Min = DB.XYZ(-half - 1.0, zlo - 1.0, -2.0)
    box.Max = DB.XYZ(half + 1.0, zhi + 1.0, 0.0)
    v = DB.ViewSection.CreateSection(doc, vft[0].Id, box)
    try:
        v.Scale = 50
        v.Name = u'管综断面 %s' % time.strftime(u'%m%d-%H%M%S')
    except Exception:
        pass
    return v


def export_xlsx(items, plan, lvl_mm):
    p = forms.save_file(file_ext='xlsx', default_name=u'管综排布方案_%s.xlsx' % time.strftime(u'%Y%m%d_%H%M'))
    if not p:
        return None
    rows = [[u'构件ID', u'分组', u'类别', u'系统', u'尺寸(mm)', u'横向位置(mm)', u'现状底标高(mm)', u'建议底标高(mm)', u'调整(mm)', u'净空', u'说明']]
    for it in sorted(items, key=lambda k: k[u'x']):
        r = plan[it[u'id']]
        rows.append([it[u'id'], GROUP_NAME.get(it[u'group'], u''), it[u'cat'], it[u'sys'], fmt_size(it[u'w'], it[u'h'], it[u'round']),
                     round(it[u'x']), round(it[u'z'] - lvl_mm), round(r[u'bottom'] - lvl_mm), round(r[u'delta']),
                     u'够' if r[u'ok'] else u'不足', r[u'note']])
    xlsx_write(p, [(u'排布方案', rows, {u'widths': [10, 10, 10, 24, 12, 12, 14, 14, 10, 8, 20], u'header_rows': 1})])
    return p


def apply_plan(items, plan, elems):
    bad = []
    for it in items:
        dz = plan[it[u'id']][u'delta']
        if abs(dz) < 0.5:
            continue
        st = DB.SubTransaction(doc)
        st.Start()
        try:
            DB.ElementTransformUtils.MoveElement(doc, elems[it[u'id']].Id, DB.XYZ(0, 0, dz / FT))
            st.Commit()
        except Exception as ex:
            st.RollBack()
            bad.append(u'%d：%s' % (it[u'id'], ex))
    return bad


def main():
    v = doc.ActiveView
    if v.ViewType not in (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan):
        forms.alert(u'请在平面视图里运行（要在平面上点断面线）。', title=TITLE)
        return
    cfg = load_cfg()
    res = su_fields_dialog(TITLE + u' · 设置', u'先设限高和间距，点保存后在平面上点两点画断面线。标高都按「距本层标高」填。',
                           fields(), cfg, DEFAULTS, width=720, height=640)
    if res is None:
        return
    cfg.update(res)
    save_cfg(cfg)
    a, b = pick_line()
    if a is None:
        return
    items, elems, L = collect(a, b, cfg)
    if not items:
        forms.alert(u'断面线没有穿过本视图里可见的水平风管、水管、桥架或线管。', title=TITLE)
        return
    lvl = level_z() * FT
    top = lvl + float(cfg[u'top_mm'])
    src = u'设置值'
    if cfg.get(u'auto_beam'):
        bb = beam_bottom(a, b)
        if bb is not None:
            top = min(top, bb * FT - float(cfg[u'beam_gap_mm']))
            src = u'梁底 %d − %d' % (round(bb * FT - lvl), round(cfg[u'beam_gap_mm']))
    bot = lvl + float(cfg[u'bottom_mm'])
    plan = arrange(items, top, bot, float(cfg[u'gap_mm']), ORDER_SEQ.get(cfg[u'order'], ORDER_SEQ[u'tray']), bool(cfg[u'strict']))
    n_bad = len([1 for r in plan.values() if not r[u'ok']])
    lines = []
    for it in sorted(items, key=lambda k: k[u'x']):
        r = plan[it[u'id']]
        lines.append(u'%s %s  底 %d → %d（%+d）%s' % (GROUP_NAME.get(it[u'group']), fmt_size(it[u'w'], it[u'h'], it[u'round']),
                                                   round(it[u'z'] - lvl), round(r[u'bottom'] - lvl), round(r[u'delta']),
                                                   u'' if r[u'ok'] else u'  ✗' + r[u'note']))
    head = u'断面穿过 %d 根管线。上限 %d（%s），下限 %d，净距 %d。%s\n\n' % (
        len(items), round(top - lvl), src, round(bot - lvl), round(cfg[u'gap_mm']),
        (u'%d 根排不下（净空不足）。' % n_bad) if n_bad else u'全部排得下。')
    outs = [k for k, n in ((u'draw', u'对比断面图'), (u'section', u'剖面视图'), (u'excel', u'Excel'), (u'apply', u'写回模型')) if cfg.get(k)]
    if not forms.alert(head + u'\n'.join(lines[:25]) + (u'\n…' if len(lines) > 25 else u'') +
                       u'\n\n接下来：%s。继续？' % (u'、'.join([dict(((u'draw', u'对比断面图'), (u'section', u'剖面视图'), (u'excel', u'导出 Excel'), (u'apply', u'写回模型')))[k] for k in outs]) or u'只看方案'),
                       title=TITLE, yes=True, no=True):
        return
    msg = []
    if cfg.get(u'excel'):
        p = export_xlsx(items, plan, lvl)
        if p:
            msg.append(u'方案表：' + p)
    if cfg.get(u'draw') or cfg.get(u'section') or cfg.get(u'apply'):
        t = DB.Transaction(doc, TITLE)
        t.Start()
        try:
            new_view = None
            if cfg.get(u'apply'):
                bad = apply_plan(items, plan, elems)
                msg.append(u'已调整 %d 根管标高' % len([1 for r in plan.values() if abs(r[u'delta']) >= 0.5]) +
                           (u'，%d 根没挪成：\n' % len(bad) + u'\n'.join(bad[:10]) if bad else u''))
            if cfg.get(u'draw'):
                dv = make_drafting(items, plan, top, bot, lvl, L * FT)
                if dv is not None:
                    new_view = dv
                    msg.append(u'对比断面图：' + dv.Name)
            if cfg.get(u'section'):
                zs = [it[u'z'] for it in items] + [r[u'bottom'] for r in plan.values()]
                sv = make_section(a, b, min(zs + [bot]) / FT, max([top] + [it[u'z'] + it[u'h'] for it in items]) / FT)
                if sv is not None:
                    msg.append(u'剖面视图：' + sv.Name)
                    if new_view is None:
                        new_view = sv
            t.Commit()
        except Exception as ex:
            t.RollBack()
            forms.alert(u'出错，已撤回：%s' % ex, title=TITLE)
            return
        if new_view is not None:
            try:
                uidoc.ActiveView = new_view
            except Exception:
                pass
    forms.alert(u'完成（Ctrl+Z 可撤销）。\n' + u'\n'.join(msg), title=TITLE)


if __name__ == '__main__':
    main()
