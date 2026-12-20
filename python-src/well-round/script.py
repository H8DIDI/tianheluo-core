# -*- coding: utf-8 -*-
__title__ = '圆井异形井\n大样'
__author__ = 'tianheluo'
__doc__ = ('雨水/污水圆井、多边形或不规则的异形井一键出大样图：自动认井形（圆井/矩形/异形），找出接入的管道。\n'
           '圆井：平面 + 沿每根进出水管方向剖到井中心的剖面；异形井：平面 + 每条外边一张展开立面 + 沿管道的中心剖面。\n'
           '图纸上附井信息和管道表（方位、管径、管内底标高、进/出水），图号、图名沿用井大样配置。全部一步完成，Ctrl+Z 可撤销。')

import math

# ============================================================
# 纯函数（离线测试见 tests/test_ref_ports.py）
# ============================================================


def norm_deg(a):
    a = a % 360.0
    return a + 360.0 if a < 0 else a


def ang_diff(a, b):
    d = abs(norm_deg(a) - norm_deg(b))
    return min(d, 360.0 - d)


def merge_dirs(angles, tol=10.0, axis=False):
    """方向角（度）去重；axis=True 时 a 和 a+180 算同一条剖切线。保留出现顺序。"""
    out = []
    for a in angles:
        a = norm_deg(a)
        if axis:
            a = a % 180.0
        dup = False
        for b in out:
            d = ang_diff(a, b)
            if axis:
                d = min(d, abs(180.0 - d))
            if d <= tol:
                dup = True
                break
        if not dup:
            out.append(a)
    return out


def classify_shape(cyl_r, wall_angles, half_x, half_y, tol=3.0):
    """cyl_r 竖直圆柱面最大半径，wall_angles 外墙面法线方向角，half_x/half_y 包围盒半宽。→ round / rect / poly。"""
    if cyl_r and cyl_r * 2.0 >= 0.8 * min(half_x, half_y) * 2.0:
        return u'round'
    dirs = merge_dirs(wall_angles, tol)
    if len(dirs) == 4:
        s = sorted(dirs)
        if all(abs(ang_diff(s[i], s[(i + 1) % 4]) - 90.0) <= tol for i in range(4)):
            return u'rect'
    return u'poly' if len(dirs) >= 3 else (u'round' if cyl_r else u'poly')


def outer_edges(faces, verts, tol=0.05):
    """faces: [(角度, 法线x, 法线y, 中心x, 中心y, 宽)]；verts: [(x, y)] 井平面所有顶点。
    只留最外面的竖直面（沿法线方向是最外的），同方向多块合并成一条边（取宽度最大的那块的中心）。"""
    out = []
    for f in sorted(faces, key=lambda f: -f[5]):
        a, nx, ny, cx, cy, w = f
        far = max(vx * nx + vy * ny for vx, vy in verts) if verts else cx * nx + cy * ny
        if cx * nx + cy * ny < far - tol:
            continue
        if any(ang_diff(a, o[0]) <= 3.0 for o in out):
            continue
        out.append(f)
    return sorted(out, key=lambda f: norm_deg(f[0]))


AZ_NAMES = [(0, u'东'), (90, u'北'), (180, u'西'), (270, u'南')]


def azimuth_text(a):
    """数学角（x 轴为东，逆时针）→ 「东偏北 30°」这样的方位。"""
    a = norm_deg(a)
    for base, name in AZ_NAMES:
        if ang_diff(a, base) < 0.5:
            return u'正' + name
    q = int(a // 90)
    names = [(u'东', u'北'), (u'北', u'西'), (u'西', u'南'), (u'南', u'东')]
    off = a - q * 90.0
    main, side = names[q]
    if off > 45.0:
        main, side = side, main
        off = 90.0 - off
    return u'%s偏%s %d°' % (main, side, int(round(off)))


def flow_of(z_near, z_far, tol=1e-3):
    if z_far > z_near + tol:
        return u'进水'
    if z_far < z_near - tol:
        return u'出水'
    return u'平接'


def layout_rows(sizes, area_w, area_h, gap):
    pos, x, y, row_h, over = [], 0.0, 0.0, 0.0, False
    for w, h in sizes:
        if x > 0 and x + w > area_w:
            x, y = 0.0, y + row_h + gap
            row_h = 0.0
        pos.append((x + w / 2.0, y + h / 2.0))
        x += w + gap
        row_h = max(row_h, h)
        if y + h > area_h or w > area_w:
            over = True
    return pos, over


def next_sheet_no(prefix, existing, width=3):
    used = set(existing)
    i = 1
    while True:
        s = u'%s%0*d' % (prefix, width, i)
        if s not in used:
            return s
        i += 1


def pipe_table(rows):
    """rows: [(方位文字, 管径mm, 管内底m, 进出)] → 多行文字。"""
    lines = [u'管道表', u'编号  方位          管径     管内底标高   进/出']
    for i, (az, d, inv, fl) in enumerate(rows):
        lines.append(u'P%-3d %-12s DN%-5d %8.3f   %s' % (i + 1, az, int(round(d)), inv, fl))
    if not rows:
        lines.append(u'（没找到接入的管道）')
    return u'\n'.join(lines)


# ============================================================
# Revit
# ============================================================
import os
import io
import json
from pyrevit import revit, DB, forms
import System

# @include _shared/compat.py
# @include _shared/well_config.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'圆井异形井大样'
FT = 304.8
WCFG = wcfg_load()
DOCS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools')
SETTINGS = os.path.join(DOCS, u'圆井异形井设置.json')
SHAPE_NAME = {u'round': u'圆井', u'rect': u'矩形井', u'poly': u'异形井'}


def load_cfg():
    d = {u'scale': 50, u'margin_mm': 500.0, u'face_out_mm': 100.0, u'face_depth_mm': 1100.0, u'titleblock': u'',
         u'rect_too': False}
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


def mark_of(e):
    p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
    return (p.AsString() or u'').strip() if p is not None else u''


def solids(e):
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine
    out = []
    geo = e.get_Geometry(opt)
    if geo is None:
        return out
    for o in geo:
        if isinstance(o, DB.GeometryInstance):
            for s in o.GetInstanceGeometry():
                if isinstance(s, DB.Solid) and s.Faces.Size > 0 and s.Volume > 1e-4:
                    out.append(s)
        elif isinstance(o, DB.Solid) and o.Faces.Size > 0 and o.Volume > 1e-4:
            out.append(o)
    return out


def analyse(e):
    """→ dict(shape, cx, cy, zmin, zmax, hx, hy, radius, edges)，长度英尺。"""
    bb = e.get_BoundingBox(None)
    if bb is None:
        return None
    cx, cy = (bb.Min.X + bb.Max.X) / 2.0, (bb.Min.Y + bb.Max.Y) / 2.0
    hx, hy = (bb.Max.X - bb.Min.X) / 2.0, (bb.Max.Y - bb.Min.Y) / 2.0
    cyl_r, faces, verts = 0.0, [], []
    for s in solids(e):
        for f in s.Faces:
            try:
                if isinstance(f, DB.CylindricalFace):
                    if abs(f.Axis.Z) > 0.99:
                        r = f.get_Radius(0).GetLength()
                        if r > cyl_r:
                            cyl_r = r
                            cx, cy = f.Origin.X, f.Origin.Y
                elif isinstance(f, DB.PlanarFace):
                    n = f.FaceNormal
                    if abs(n.Z) < 0.05 and f.Area > 0.5:
                        bbu = f.GetBoundingBox()
                        mid = f.Evaluate(DB.UV((bbu.Min.U + bbu.Max.U) / 2.0, (bbu.Min.V + bbu.Max.V) / 2.0))
                        hz = abs(bbu.Max.U - bbu.Min.U)
                        hv = abs(bbu.Max.V - bbu.Min.V)
                        w = hz if abs(f.XVector.Z) < 0.5 else hv
                        faces.append((math.degrees(math.atan2(n.Y, n.X)), n.X, n.Y, mid.X, mid.Y, w))
                mesh = f.Triangulate()
                for p in mesh.Vertices:
                    verts.append((p.X, p.Y))
            except Exception:
                continue
    edges = outer_edges(faces, verts)
    shape = classify_shape(cyl_r, [f[0] for f in edges], hx, hy)
    return {u'shape': shape, u'cx': cx, u'cy': cy, u'zmin': bb.Min.Z, u'zmax': bb.Max.Z, u'hx': hx, u'hy': hy,
            u'radius': cyl_r, u'edges': edges, u'bb': bb}


def pipes_at(info, margin):
    bb = info[u'bb']
    out = []
    for bic in (DB.BuiltInCategory.OST_PipeCurves, DB.BuiltInCategory.OST_Conduit):
        for p in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType():
            c = getattr(p.Location, 'Curve', None) if p.Location is not None else None
            if c is None:
                continue
            for k in (0, 1):
                q = c.GetEndPoint(k)
                if (bb.Min.X - margin <= q.X <= bb.Max.X + margin and bb.Min.Y - margin <= q.Y <= bb.Max.Y + margin
                        and bb.Min.Z - margin <= q.Z <= bb.Max.Z + margin):
                    far = c.GetEndPoint(1 - k)
                    ang = math.degrees(math.atan2(far.Y - info[u'cy'], far.X - info[u'cx']))
                    od = 0.0
                    for b in (u'RBS_PIPE_DIAMETER_PARAM', u'RBS_CONDUIT_DIAMETER_PARAM'):
                        try:
                            pp = p.get_Parameter(getattr(DB.BuiltInParameter, b))
                            if pp is not None and pp.AsDouble() > 0:
                                od = pp.AsDouble()
                                break
                        except Exception:
                            continue
                    inner = od
                    try:
                        pp = p.get_Parameter(DB.BuiltInParameter.RBS_PIPE_INNER_DIAM_PARAM)
                        if pp is not None and pp.AsDouble() > 0:
                            inner = pp.AsDouble()
                    except Exception:
                        pass
                    out.append({u'ang': ang, u'dn': od * FT, u'inv': (q.Z - inner / 2.0) * FT / 1000.0,
                                u'flow': flow_of(q.Z, far.Z), u'id': thl_eid(p.Id)})
                    break
    out.sort(key=lambda r: norm_deg(r[u'ang']))
    return out


def vft_id(fam):
    for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType):
        if t.ViewFamily == fam:
            return t.Id
    return None


def level_of(e):
    lv = doc.GetElement(e.LevelId) if e.LevelId is not None and thl_eid(e.LevelId) > 0 else None
    if lv is not None:
        return lv
    z = e.get_BoundingBox(None).Max.Z
    best = None
    for l in DB.FilteredElementCollector(doc).OfClass(DB.Level):
        if best is None or abs(l.Elevation - z) < abs(best.Elevation - z):
            best = l
    return best


def unique_view_name(v, base):
    n = 0
    while True:
        try:
            v.Name = base if n == 0 else u'%s(%d)' % (base, n + 1)
            return
        except Exception:
            n += 1
            if n > 50:
                return


def section(origin, bx, depth_back, half_w, z0, z1, name, scale):
    """剖面：BasisX=bx（水平），向上 Z，看向 -BasisZ；切面过 origin，往后看 depth_back。"""
    bz = bx.CrossProduct(DB.XYZ.BasisZ)
    tf = DB.Transform.Identity
    tf.Origin = DB.XYZ(origin.X, origin.Y, 0)
    tf.BasisX = bx
    tf.BasisY = DB.XYZ.BasisZ
    tf.BasisZ = bz
    box = DB.BoundingBoxXYZ()
    box.Transform = tf
    box.Min = DB.XYZ(-half_w, z0, -depth_back)
    box.Max = DB.XYZ(half_w, z1, 0)
    v = DB.ViewSection.CreateSection(doc, vft_id(DB.ViewFamily.Section), box)
    v.Scale = scale
    unique_view_name(v, name)
    return v


def plan_view(e, info, m, name, scale):
    lv = level_of(e)
    v = DB.ViewPlan.Create(doc, vft_id(DB.ViewFamily.FloorPlan), lv.Id)
    v.Scale = scale
    try:
        vr = v.GetViewRange()
        vr.SetOffset(DB.PlanViewPlane.CutPlane, info[u'zmax'] - lv.Elevation - 0.3)
        vr.SetOffset(DB.PlanViewPlane.TopClipPlane, info[u'zmax'] - lv.Elevation + 1.0)
        vr.SetOffset(DB.PlanViewPlane.BottomClipPlane, info[u'zmin'] - lv.Elevation - 1.0)
        vr.SetOffset(DB.PlanViewPlane.ViewDepthPlane, info[u'zmin'] - lv.Elevation - 1.0)
        v.SetViewRange(vr)
    except Exception:
        pass
    cb = v.CropBox
    cb.Min = DB.XYZ(info[u'cx'] - info[u'hx'] - m, info[u'cy'] - info[u'hy'] - m, cb.Min.Z)
    cb.Max = DB.XYZ(info[u'cx'] + info[u'hx'] + m, info[u'cy'] + info[u'hy'] + m, cb.Max.Z)
    v.CropBox = cb
    v.CropBoxActive = True
    v.CropBoxVisible = False
    unique_view_name(v, name)
    return v


def place(sheet, views, info_text):
    vps = []
    for v in views:
        try:
            vps.append(DB.Viewport.Create(doc, sheet.Id, v.Id, DB.XYZ(0, 0, 0)))
        except Exception:
            continue
    doc.Regenerate()
    lo, hi = None, None
    for tb in DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks):
        bb = tb.get_BoundingBox(sheet)
        if bb is not None:
            lo, hi = bb.Min, bb.Max
    if lo is None:
        lo, hi = DB.XYZ(0, 0, 0), DB.XYZ(841 / FT, 594 / FT, 0)
    mg = 20 / FT
    text_w = 190 / FT
    area_w, area_h = (hi.X - lo.X) - 2 * mg - text_w, (hi.Y - lo.Y) - 2 * mg - 40 / FT
    sizes = []
    for vp in vps:
        o = vp.GetBoxOutline()
        sizes.append((o.MaximumPoint.X - o.MinimumPoint.X, o.MaximumPoint.Y - o.MinimumPoint.Y))
    pos, over = layout_rows(sizes, area_w, area_h, 12 / FT)
    for vp, (cx, cy) in zip(vps, pos):
        vp.SetBoxCenter(DB.XYZ(lo.X + mg + cx, hi.Y - mg - cy, 0))
    try:
        DB.TextNote.Create(doc, sheet.Id, DB.XYZ(hi.X - mg - text_w, hi.Y - mg, 0), info_text,
                           doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType))
    except Exception:
        pass
    return over


def build(e, cfg, tb_id, used_nos):
    info = analyse(e)
    if info is None:
        return None, u'没有几何'
    mk = mark_of(e) or (u'井%d' % thl_eid(e.Id))
    if info[u'shape'] == u'rect' and not cfg.get(u'rect_too'):
        return None, u'矩形井（请用「一键井展开图」）'
    sc = int(cfg[u'scale'])
    m = float(cfg[u'margin_mm']) / FT
    pipes = pipes_at(info, 0.5)
    c = DB.XYZ(info[u'cx'], info[u'cy'], 0)
    z0, z1 = info[u'zmin'] - m, info[u'zmax'] + m
    half = max(info[u'hx'], info[u'hy']) + m
    views = [plan_view(e, info, m, u'平面_' + mk, sc)]
    dirs = merge_dirs([p[u'ang'] for p in pipes], 10.0, axis=True)[:4] or [0.0, 90.0]
    if len(dirs) == 1:
        dirs.append(norm_deg(dirs[0] + 90.0) % 180.0)
    for i, a in enumerate(dirs):
        bx = DB.XYZ(math.cos(math.radians(a)), math.sin(math.radians(a)), 0)
        views.append(section(c, bx, half + m, half + 3 * m, z0, z1, u'%s-%s剖面_%s' % (chr(65 + i), chr(65 + i), mk), sc))
    if info[u'shape'] != u'round':
        fo = float(cfg[u'face_out_mm']) / FT
        fd = float(cfg[u'face_depth_mm']) / FT
        for j, (a, nx, ny, fx, fy, w) in enumerate(info[u'edges']):
            n = DB.XYZ(nx, ny, 0)
            bx = DB.XYZ.BasisZ.CrossProduct(n)
            o = DB.XYZ(fx + nx * fo, fy + ny * fo, 0)
            views.append(section(o, bx, fo + fd, w / 2.0 + m, z0, z1, u'立面%d(%s)_%s' % (j + 1, azimuth_text(a), mk), sc))
    no = next_sheet_no(WCFG.get(u'sheet_number_prefix', u'AG-'), used_nos)
    used_nos.add(no)
    sheet = DB.ViewSheet.Create(doc, tb_id if tb_id is not None else DB.ElementId.InvalidElementId)
    sheet.SheetNumber = no
    try:
        sheet.Name = wcfg_sheet_name(mk, WCFG) or (WCFG.get(u'sheet_name_prefix', u'井大样_') + mk)
    except Exception:
        pass
    sp = u'%s Φ%d' % (SHAPE_NAME[u'round'], round(info[u'radius'] * 2 * FT)) if info[u'shape'] == u'round' else \
        u'%s（%d 条外边）' % (SHAPE_NAME.get(info[u'shape']), len(info[u'edges']))
    txt = u'井号：%s\n井型：%s\n井顶标高：%.3f\n井底标高：%.3f\n井深：%.3f m\n\n%s' % (
        mk, sp, info[u'zmax'] * FT / 1000.0, info[u'zmin'] * FT / 1000.0, (info[u'zmax'] - info[u'zmin']) * FT / 1000.0,
        pipe_table([(azimuth_text(p[u'ang']), p[u'dn'], p[u'inv'], p[u'flow']) for p in pipes]))
    over = place(sheet, views, txt)
    return sheet, (u'%s → %s  %s，%d 个视图，%d 根管%s' % (mk, no, sp, len(views), len(pipes), u'（比例偏大，图框放不下）' if over else u''))


def pick_wells():
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None and e.Category is not None
           and thl_eid(e.Category.Id) == int(DB.BuiltInCategory.OST_GenericModel)]
    if sel:
        return sel
    allw = [e for e in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_GenericModel)
            .WhereElementIsNotElementType() if mark_of(e)]
    if not allw:
        forms.alert(u'没选井，模型里也没有带「标记」的常规模型井。', title=TITLE)
        return []
    labels = []
    for e in allw:
        try:
            fam = e.Symbol.FamilyName
        except Exception:
            fam = u''
        labels.append(u'%s  （%s）' % (mark_of(e), fam))
    pick = forms.SelectFromList.show(sorted(labels, key=wcfg_natural_key), title=u'选要出大样的井（可多选）', multiselect=True,
                                     button_name=u'下一步')
    if not pick:
        return []
    keep = set(pick)
    return [e for e, l in zip(allw, labels) if l in keep]


def main():
    cfg = load_cfg()
    wells = pick_wells()
    if not wells:
        return
    tbs = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType())
    tb_id = None
    if tbs:
        names = [u'%s : %s' % (t.FamilyName, DB.Element.Name.GetValue(t)) for t in tbs]
        if cfg.get(u'titleblock') in names:
            names.remove(cfg[u'titleblock'])
            names.insert(0, cfg[u'titleblock'])
        pick = forms.SelectFromList.show(names, title=u'选图框（会记住）', button_name=u'确定')
        if not pick:
            return
        cfg[u'titleblock'] = pick
        allnames = [u'%s : %s' % (t.FamilyName, DB.Element.Name.GetValue(t)) for t in tbs]
        tb_id = tbs[allnames.index(pick)].Id
    sc = forms.CommandSwitchWindow.show([u'1:20', u'1:25', u'1:30', u'1:50', u'1:100'], message=u'大样比例（上次 1:%d）' % int(cfg[u'scale']))
    if sc:
        cfg[u'scale'] = int(sc.split(u':')[1])
    save_cfg(cfg)
    used = set(s.SheetNumber for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet))
    rep, skip, last = [], [], None
    t = DB.Transaction(doc, TITLE)
    t.Start()
    try:
        for e in wells:
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                sheet, msg = build(e, cfg, tb_id, used)
                st.Commit()
            except Exception as ex:
                st.RollBack()
                skip.append(u'%s：%s' % (mark_of(e), ex))
                continue
            if sheet is None:
                skip.append(u'%s：%s' % (mark_of(e), msg))
            else:
                rep.append(msg)
                last = sheet
        t.Commit()
    except Exception as ex:
        t.RollBack()
        forms.alert(u'出错，已撤回：%s' % ex, title=TITLE)
        return
    if last is not None:
        try:
            uidoc.ActiveView = last
        except Exception:
            pass
    msg = u'出图 %d 张（Ctrl+Z 可撤销）：\n' % len(rep) + u'\n'.join(rep[:30])
    if skip:
        msg += u'\n\n跳过 %d 个：\n' % len(skip) + u'\n'.join(skip[:15])
    msg += u'\n\n尺寸标注可接着用「一键井大样标注」或手动补。'
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
