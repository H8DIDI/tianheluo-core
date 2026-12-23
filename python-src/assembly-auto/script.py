# -*- coding: utf-8 -*-
__title__ = '部件自动\n生成标注'
__author__ = 'tianheluo'
__doc__ = ('先选中构件，自动合成部件（按相连管线、按参数值分组，或全部合成一个），并一次生成部件三维图、正/顶/侧立面详图、'
           '零件明细表和部件图纸，在详图里自动放标记、拉总尺寸和逐段尺寸。也能给已有部件补出图。\n'
           '适合预制管段、支吊架、预制构件出加工图。全部在一个事务里做，Ctrl+Z 可撤销。')

# ============================================================
# 纯函数（离线测试见 tests/test_ref_ports.py）
# ============================================================


def group_connected(n, edges):
    """n 个点 + 相连边 → 连通分组（每组是下标列表，按最小下标排序）。"""
    parent = list(range(n))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for a, b in edges:
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[max(ra, rb)] = min(ra, rb)
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    return [groups[k] for k in sorted(groups)]


def group_by_value(values, blank=u'（空）'):
    """[值] → [(值, [下标])]，按首次出现排序；空值归到 blank。"""
    order, groups = [], {}
    for i, v in enumerate(values):
        k = (u'%s' % v).strip() if v not in (None, u'') else blank
        if k not in groups:
            groups[k] = []
            order.append(k)
        groups[k].append(i)
    return [(k, groups[k]) for k in order]


def merge_positions(items, tol):
    """[(位置, 引用)] → 去掉相距小于 tol 的重复，按位置排序。"""
    out = []
    for p, r in sorted(items, key=lambda x: x[0]):
        if out and abs(p - out[-1][0]) < tol:
            continue
        out.append((p, r))
    return out


def dim_sets(items, tol, chain_max=25):
    """返回 (总尺寸两端, 逐段尺寸各点)；点数不够返回空。"""
    m = merge_positions(items, tol)
    if len(m) < 2:
        return [], []
    total = [m[0], m[-1]]
    chain = m if 2 < len(m) <= chain_max else []
    return total, chain


def layout_rows(sizes, area_w, area_h, gap):
    """把若干视口（宽, 高）按行排进区域，返回 ([(中心x, 中心y)], 是否放不下)。原点在区域左上角，y 向下为正。"""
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


def unique_names(prefix, keys, existing, width=2):
    """部件类型名：前缀 + 键（键为空用序号），和已有名重复时加 -2、-3。"""
    used = set(existing)
    out = []
    for i, k in enumerate(keys):
        base = (u'%s%s' % (prefix, k)) if k else (u'%s%0*d' % (prefix, width, i + 1))
        name, n = base, 2
        while name in used:
            name = u'%s-%d' % (base, n)
            n += 1
        used.add(name)
        out.append(name)
    return out


def most_common(values):
    best, cnt = None, {}
    for v in values:
        cnt[v] = cnt.get(v, 0) + 1
        if best is None or cnt[v] > cnt[best]:
            best = v
    return best


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'部件自动生成标注'
FT = 304.8
VIEWS = [(u'三维图', None), (u'正立面', u'ElevationFront'), (u'顶视图', u'ElevationTop'), (u'左立面', u'ElevationLeft')]


def ids_list(ids):
    return List[DB.ElementId](list(ids))


def eidv(e):
    return thl_eid(e.Id)


def connectors(e):
    cm = None
    try:
        cm = e.ConnectorManager
    except Exception:
        cm = None
    if cm is None:
        try:
            cm = e.MEPModel.ConnectorManager
        except Exception:
            cm = None
    if cm is None:
        return []
    try:
        return list(cm.Connectors)
    except Exception:
        return []


def connected_groups(elems):
    idx = dict((eidv(e), i) for i, e in enumerate(elems))
    edges = []
    for i, e in enumerate(elems):
        for c in connectors(e):
            try:
                refs = list(c.AllRefs)
            except Exception:
                continue
            for r in refs:
                try:
                    j = idx.get(thl_eid(r.Owner.Id))
                except Exception:
                    j = None
                if j is not None and j != i:
                    edges.append((i, j))
    return [[elems[i] for i in g] for g in group_connected(len(elems), edges)]


def pval(e, name):
    for h in (e, doc.GetElement(e.GetTypeId())):
        if h is None:
            continue
        p = h.LookupParameter(name)
        if p is None and name in (u'标记', u'Mark'):
            p = h.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
        if p is not None and p.HasValue:
            if p.StorageType == DB.StorageType.String:
                return p.AsString()
            return p.AsValueString()
    return None


def naming_cat(elems):
    cid = most_common([thl_eid(e.Category.Id) for e in elems if e.Category is not None])
    for e in elems:
        if e.Category is not None and thl_eid(e.Category.Id) == cid:
            try:
                if DB.AssemblyInstance.IsValidNamingCategory(doc, e.Category.Id, ids_list([x.Id for x in elems])):
                    return e.Category.Id
            except Exception:
                return e.Category.Id
    for e in elems:
        try:
            if e.Category is not None and DB.AssemblyInstance.IsValidNamingCategory(doc, e.Category.Id, ids_list([x.Id for x in elems])):
                return e.Category.Id
        except Exception:
            continue
    return None


def pick_elems():
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if e is not None]
    if sel:
        return sel
    try:
        from Autodesk.Revit.UI.Selection import ObjectType
        refs = uidoc.Selection.PickObjects(ObjectType.Element, u'框选要做成部件的构件，完成后点左上角「完成」')
        return [doc.GetElement(r) for r in refs]
    except Exception:
        return []


# ------------------------------------------------------------------ 标记 / 尺寸
def faces_of(e, view):
    opt = DB.Options()
    opt.ComputeReferences = True
    try:
        opt.View = view
    except Exception:
        opt.DetailLevel = DB.ViewDetailLevel.Fine
    out = []
    try:
        geo = e.get_Geometry(opt)
    except Exception:
        geo = None
    if geo is None:
        return out

    def walk(g, tf):
        for o in g:
            if isinstance(o, DB.GeometryInstance):
                try:
                    walk(o.GetSymbolGeometry(), tf.Multiply(o.Transform) if tf is not None else o.Transform)
                except Exception:
                    pass
            elif isinstance(o, DB.Solid):
                try:
                    if o.Faces.Size == 0:
                        continue
                except Exception:
                    continue
                for f in o.Faces:
                    if isinstance(f, DB.PlanarFace) and f.Reference is not None:
                        n, p = f.FaceNormal, f.Origin
                        if tf is not None:
                            n, p = tf.OfVector(n), tf.OfPoint(p)
                        out.append((n, p, f.Reference))
    walk(geo, None)
    return out


def refs_along(elems, view, axis):
    items = []
    for e in elems:
        for n, p, r in faces_of(e, view):
            if abs(n.DotProduct(axis)) > 0.999:
                items.append((p.DotProduct(axis), r))
    return items


def view_box(elems, view):
    lo, hi = None, None
    for e in elems:
        bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
        if bb is None:
            continue
        for p in (bb.Min, bb.Max):
            if lo is None:
                lo, hi = DB.XYZ(p.X, p.Y, p.Z), DB.XYZ(p.X, p.Y, p.Z)
            else:
                lo = DB.XYZ(min(lo.X, p.X), min(lo.Y, p.Y), min(lo.Z, p.Z))
                hi = DB.XYZ(max(hi.X, p.X), max(hi.Y, p.Y), max(hi.Z, p.Z))
    return lo, hi


def proj_range(lo, hi, axis):
    vals = []
    for x in (lo.X, hi.X):
        for y in (lo.Y, hi.Y):
            for z in (lo.Z, hi.Z):
                vals.append(DB.XYZ(x, y, z).DotProduct(axis))
    return min(vals), max(vals)


def make_dim(view, refs_pos, along, across, at):
    """refs_pos=[(位置, 引用)]；尺寸线沿 along，放在 across 方向坐标 at 处。"""
    ra = DB.ReferenceArray()
    for _p, r in refs_pos:
        ra.Append(r)
    base = view.Origin
    p0 = base + along * (refs_pos[0][0] - base.DotProduct(along)) + across * (at - base.DotProduct(across))
    line = DB.Line.CreateBound(p0, p0 + along * max(1.0, refs_pos[-1][0] - refs_pos[0][0]))
    st = DB.SubTransaction(doc)
    st.Start()
    try:
        d = doc.Create.NewDimension(view, line, ra)
        st.Commit()
        return d
    except Exception:
        st.RollBack()
        return None


def dims_in_view(view, elems, chain):
    n = 0
    lo, hi = view_box(elems, view)
    if lo is None:
        return 0
    R, U = view.RightDirection, view.UpDirection
    tol = 2.0 / FT
    off = max(6.0 / FT * view.Scale, 0.3)
    u0, u1 = proj_range(lo, hi, U)
    r0, r1 = proj_range(lo, hi, R)
    for along, across, at_chain, at_total in ((R, U, u0 - off, u0 - 2 * off), (U, R, r1 + off, r1 + 2 * off)):
        total, ch = dim_sets(refs_along(elems, view, along), tol)
        if total and make_dim(view, total, along, across, at_total) is not None:
            n += 1
        if chain and ch and make_dim(view, ch, along, across, at_chain) is not None:
            n += 1
    return n


def tags_in_view(view, elems):
    n, miss = 0, set()
    U, R = view.UpDirection, view.RightDirection
    step = max(5.0 / FT * view.Scale, 0.2)
    for i, e in enumerate(elems):
        bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
        if bb is None:
            continue
        c = (bb.Min + bb.Max) * 0.5
        pt = c + U * (step * (1 + (i % 3))) + R * (step * 0.5 * ((i % 2) * 2 - 1))
        try:
            DB.IndependentTag.Create(doc, view.Id, DB.Reference(e), True, DB.TagMode.TM_ADDBY_CATEGORY,
                                     DB.TagOrientation.Horizontal, pt)
            n += 1
        except Exception:
            if e.Category is not None:
                miss.add(e.Category.Name)
    return n, miss


# ------------------------------------------------------------------ 出图
def titleblock_id():
    tbs = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType())
    if not tbs:
        return None
    if len(tbs) == 1:
        return tbs[0].Id
    names = [u'%s : %s' % (t.FamilyName, DB.Element.Name.GetValue(t)) for t in tbs]
    pick = forms.SelectFromList.show(names, title=u'选部件图纸用的图框', button_name=u'确定')
    return tbs[names.index(pick)].Id if pick in names else tbs[0].Id


def place_on_sheet(sheet, views, sched):
    vps = []
    for v in views:
        try:
            if DB.Viewport.CanAddViewToSheet(doc, sheet.Id, v.Id):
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
        lo, hi = DB.XYZ(0, 0, 0), DB.XYZ(420 / FT, 297 / FT, 0)
    m = 15 / FT
    left, top = lo.X + m, hi.Y - m
    area_w, area_h = (hi.X - lo.X) - 2 * m - 180 / FT, (hi.Y - lo.Y) - 2 * m - 20 / FT
    sizes = []
    for vp in vps:
        o = vp.GetBoxOutline()
        sizes.append((o.MaximumPoint.X - o.MinimumPoint.X, o.MaximumPoint.Y - o.MinimumPoint.Y))
    pos, over = layout_rows(sizes, area_w, area_h, 10 / FT)
    for vp, (cx, cy) in zip(vps, pos):
        vp.SetBoxCenter(DB.XYZ(left + cx, top - cy, 0))
    if sched is not None:
        try:
            DB.ScheduleSheetInstance.Create(doc, sheet.Id, sched.Id, DB.XYZ(hi.X - m - 170 / FT, top, 0))
        except Exception:
            pass
    return over


def make_outputs(asm, opts, scale, tb_id):
    made, notes = [], []
    views = []
    mids = list(asm.GetMemberIds())
    elems = [doc.GetElement(i) for i in mids]
    elems = [e for e in elems if e is not None]
    for label, orient in VIEWS:
        if label not in opts:
            continue
        try:
            if orient is None:
                v = DB.AssemblyViewUtils.Create3DOrthographic(doc, asm.Id)
            else:
                v = DB.AssemblyViewUtils.CreateDetailSection(doc, asm.Id, getattr(DB.AssemblyDetailViewOrientation, orient))
            try:
                v.Scale = scale
            except Exception:
                pass
            views.append((label, v))
        except Exception as ex:
            notes.append(u'%s 没建成：%s' % (label, ex))
    doc.Regenerate()
    n_tag, n_dim, miss = 0, 0, set()
    for label, v in views:
        if label == u'三维图':
            continue
        if u'自动标记' in opts:
            a, m = tags_in_view(v, elems)
            n_tag += a
            miss |= m
        if u'总尺寸' in opts or u'逐段尺寸' in opts:
            n_dim += dims_in_view(v, elems, u'逐段尺寸' in opts)
    sched = None
    if u'零件明细表' in opts:
        try:
            sched = DB.AssemblyViewUtils.CreatePartList(doc, asm.Id)
        except Exception as ex:
            notes.append(u'零件明细表没建成：%s' % ex)
    over = False
    if u'部件图纸' in opts and tb_id is not None:
        try:
            sheet = DB.AssemblyViewUtils.CreateSheet(doc, asm.Id, tb_id)
            over = place_on_sheet(sheet, [v for _l, v in views], sched)
            made.append(u'图纸 ' + sheet.SheetNumber)
        except Exception as ex:
            notes.append(u'图纸没建成：%s' % ex)
    if miss:
        notes.append(u'这些类别没载入标记族：' + u'、'.join(sorted(miss)))
    if over:
        notes.append(u'视图在图框里放不下，比例可调小')
    return len(views), n_tag, n_dim, made, notes


def main():
    modes = [u'按相连的管线分组（每段连通的管线一个部件）', u'按参数值分组（同值一个部件）', u'选中的全部合成一个部件',
             u'给选中的已有部件出图标注（不新建）']
    elems = pick_elems()
    if not elems:
        return
    outs = [u'三维图', u'正立面', u'顶视图', u'左立面', u'自动标记', u'总尺寸', u'逐段尺寸', u'零件明细表', u'部件图纸']
    has_asm = any(isinstance(e, DB.AssemblyInstance) for e in elems)
    c = rk_ask('assembly-auto', TITLE, u'选中了 %d 个构件。一整套做完是一步撤销。' % len(elems), [
        ('mode', u'怎么生成部件', 'combo', modes[3] if has_asm else modes[0], modes),
        ('pn', u'按哪个参数分组', 'edit', u'标记', [u'标记', u'注释', u'类型标记', u'系统缩写']),
        ('prefix', u'部件类型名前缀', 'text', u'部件-'),
        ('scale', u'详图比例 1:', 'edit', u'20', [u'5', u'10', u'20', u'25', u'50', u'100']),
        ('min', u'少于几个构件的组不做', 'text', u'1')] + [('o%d' % i, u'生成' + x, 'check', True) for i, x in enumerate(outs)],
        {'scale': (1, 1000), 'min': (1, 1000)}, u'开始', fresh=('mode',))
    if c is None:
        return
    mode, prefix, scale = c['mode'], c['prefix'], int(c['scale'])
    opts = set(x for i, x in enumerate(outs) if c['o%d' % i])
    asms = []
    groups, keys = [], []
    if mode.startswith(u'给选中'):
        asms = [e for e in elems if isinstance(e, DB.AssemblyInstance)]
        if not asms:
            ids = set(thl_eid(e.AssemblyInstanceId) for e in elems if e.AssemblyInstanceId is not None and thl_eid(e.AssemblyInstanceId) > 0)
            asms = [doc.GetElement(thl_make_eid(i)) for i in ids]
        if not asms:
            forms.alert(u'选中的东西里没有部件。', title=TITLE)
            return
    else:
        elems = [e for e in elems if e.Category is not None and not isinstance(e, DB.AssemblyInstance)
                 and (e.AssemblyInstanceId is None or thl_eid(e.AssemblyInstanceId) <= 0)]
        if not elems:
            forms.alert(u'选中的构件都已经在部件里了，或者不是模型构件。', title=TITLE)
            return
        if mode.startswith(u'按相连'):
            groups = connected_groups(elems)
            keys = [u''] * len(groups)
        elif mode.startswith(u'按参数'):
            pn = c['pn'].strip()
            if not pn:
                forms.alert(u'请填按哪个参数分组。', title=TITLE)
                return
            gv = group_by_value([pval(e, pn) for e in elems])
            groups = [[elems[i] for i in idx] for _k, idx in gv]
            keys = [k for k, _i in gv]
        else:
            groups, keys = [elems], [u'']
        keep = [i for i, g in enumerate(groups) if len(g) >= c['min']]
        groups, keys = [groups[i] for i in keep], [keys[i] for i in keep]
        if not groups:
            forms.alert(u'没有够 %d 个构件的组。' % c['min'], title=TITLE)
            return
    tb_id = titleblock_id() if u'部件图纸' in opts else None
    if u'部件图纸' in opts and tb_id is None:
        forms.alert(u'项目里没有图框族，图纸这一项跳过。', title=TITLE)
    rep, skipped = [], []
    tg = DB.TransactionGroup(doc, TITLE)
    tg.Start()
    try:
        if not asms:
            # 部件改名要在创建它的事务提交之后（Revit 规定），所以分两个事务，最后合并成一步撤销
            existing = [DB.Element.Name.GetValue(x) for x in DB.FilteredElementCollector(doc).OfClass(DB.AssemblyType)]
            names = unique_names(prefix, keys, existing)
            made_asm = []
            t = DB.Transaction(doc, u'创建部件')
            t.Start()
            for g, nm in zip(groups, names):
                ids = ids_list([e.Id for e in g])
                cat = naming_cat(g)
                if cat is None:
                    skipped.append(u'%s：找不到能命名部件的类别' % nm)
                    continue
                st = DB.SubTransaction(doc)
                st.Start()
                try:
                    a = DB.AssemblyInstance.Create(doc, ids, cat)
                    st.Commit()
                except Exception as ex:
                    st.RollBack()
                    skipped.append(u'%s：这些构件不能做部件（%s）' % (nm, ex))
                    continue
                made_asm.append((a, nm))
            t.Commit()
            t = DB.Transaction(doc, u'部件命名')
            t.Start()
            for a, nm in made_asm:
                try:
                    a.AssemblyTypeName = nm
                except Exception:
                    pass
            t.Commit()
            asms = [a for a, _n in made_asm]
        t = DB.Transaction(doc, u'部件出图标注')
        t.Start()
        for a in asms:
            nv, nt, nd, made, notes = make_outputs(a, opts, scale, tb_id)
            try:
                an = a.AssemblyTypeName
            except Exception:
                an = u'%s' % eidv(a)
            rep.append(u'%s：%d 个构件，视图 %d，标记 %d，尺寸 %d %s%s' % (
                an, len(list(a.GetMemberIds())), nv, nt, nd, u'、'.join(made), (u'（' + u'；'.join(notes) + u'）') if notes else u''))
        t.Commit()
        tg.Assimilate()
    except Exception as ex:
        try:
            if t.HasStarted() and not t.HasEnded():
                t.RollBack()
        except Exception:
            pass
        tg.RollBack()
        forms.alert(u'出错，已全部撤回：%s' % ex, title=TITLE)
        return
    if asms:
        try:
            uidoc.Selection.SetElementIds(ids_list([a.Id for a in asms]))
        except Exception:
            pass
    msg = u'完成 %d 个部件（Ctrl+Z 可整体撤销）：\n' % len(asms) + u'\n'.join(rep[:30])
    if len(rep) > 30:
        msg += u'\n… 共 %d 个' % len(rep)
    if skipped:
        msg += u'\n\n跳过：\n' + u'\n'.join(skipped[:15])
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
