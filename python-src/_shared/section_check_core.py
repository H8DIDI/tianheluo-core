# -*- coding: utf-8 -*-
# 剖面校核核心（只读）：漏标 / 没剖到位 / 剖偏一点 / 被裁剪线截断 / 坏标记。
# 约定：调用前全局有 doc（Revit 文档）和 DB（Autodesk.Revit.DB）。不改模型。
import math
from System.Collections.Generic import List

SC_FT = 304.8
SC_DEFAULT_CATS = [u'OST_PipeCurves', u'OST_StructuralFraming', u'OST_GenericModel']
SC_DEFAULT_SKIP = [u'雨水沟', u'路缘石']
SC_PADS_MM = [50.0, 150.0, 300.0]


def sc_cat_ids(names):
    out = []
    for n in names:
        try:
            out.append(getattr(DB.BuiltInCategory, n))
        except Exception:
            pass
    return out


def sc_type_info(e):
    t = doc.GetElement(e.GetTypeId())
    fam = u''
    tn = u''
    try:
        if t is not None:
            fam = t.FamilyName or u''
            tn = t.Name or u''
    except Exception:
        pass
    return fam, tn


def sc_sys_name(e):
    try:
        p = e.get_Parameter(DB.BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM)
        if p is not None:
            return p.AsValueString() or u''
    except Exception:
        pass
    return u''


def sc_group_key(e):
    fam, tn = sc_type_info(e)
    cat = e.Category.Name if e.Category is not None else u'?'
    key = u'%s / %s / %s' % (cat, fam, tn)
    s = sc_sys_name(e)
    if s and e.Category is not None and thl_eid(e.Category.Id) == int(DB.BuiltInCategory.OST_PipeCurves):
        key += u' / ' + s
    return key, fam


def sc_slab(view, pad_ft=0.0):
    """剖面裁剪盒（局部 X 宽、Y 高、Z 深，切面在 Z=0，向深处为负）做成实体；pad 沿深度前后各加宽。"""
    cb = view.CropBox
    tr = cb.Transform
    z0 = cb.Min.Z - pad_ft
    z1 = cb.Max.Z + pad_ft
    pts = [tr.OfPoint(DB.XYZ(x, y, z0)) for (x, y) in ((cb.Min.X, cb.Min.Y), (cb.Max.X, cb.Min.Y), (cb.Max.X, cb.Max.Y), (cb.Min.X, cb.Max.Y))]
    loop = DB.CurveLoop()
    for i in range(4):
        loop.Append(DB.Line.CreateBound(pts[i], pts[(i + 1) % 4]))
    loops = List[DB.CurveLoop]()
    loops.Add(loop)
    return DB.GeometryCreationUtilities.CreateExtrusionGeometry(loops, tr.BasisZ, z1 - z0)


def sc_outline(view, pad_ft=0.0):
    """剖切体积的世界坐标外包盒（先用它快速筛，再做精确相交，快几十倍）。"""
    cb = view.CropBox
    tr = cb.Transform
    xs, ys, zs = [], [], []
    for x in (cb.Min.X, cb.Max.X):
        for y in (cb.Min.Y, cb.Max.Y):
            for z in (cb.Min.Z - pad_ft, cb.Max.Z + pad_ft):
                p = tr.OfPoint(DB.XYZ(x, y, z))
                xs.append(p.X); ys.append(p.Y); zs.append(p.Z)
    return DB.Outline(DB.XYZ(min(xs), min(ys), min(zs)), DB.XYZ(max(xs), max(ys), max(zs)))


def sc_in_slab(view, pad_ft, catfilter):
    ids = {}
    solid = sc_slab(view, pad_ft)
    col = (DB.FilteredElementCollector(doc).WherePasses(catfilter).WhereElementIsNotElementType()
           .WherePasses(DB.BoundingBoxIntersectsFilter(sc_outline(view, pad_ft)))
           .WherePasses(DB.ElementIntersectsSolidFilter(solid)))
    for e in col:
        ids[thl_eid(e.Id)] = e
    return ids


def sc_hidden_reason(view, e):
    rs = []
    try:
        if e.Category is not None and view.GetCategoryHidden(e.Category.Id):
            rs.append(u'类别被隐藏')
    except Exception:
        pass
    try:
        if e.IsHidden(view):
            rs.append(u'构件被单独隐藏')
    except Exception:
        pass
    try:
        if str(view.GetWorksetVisibility(e.WorksetId)) == 'Hidden':
            rs.append(u'工作集不可见')
    except Exception:
        pass
    try:
        for fid in view.GetFilters():
            if not view.GetFilterVisibility(fid):
                f = doc.GetElement(fid)
                try:
                    if f.PassesFilter(doc, e.Id):
                        rs.append(u'过滤器「%s」隐藏' % f.Name)
                except Exception:
                    pass
    except Exception:
        pass
    return rs


def sc_tagged_ids(view):
    tagged = set()
    tags = []
    for t in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.IndependentTag):
        tags.append(t)
        for i in sc_tag_targets(t):
            tagged.add(thl_eid(i))
    return tagged, tags


def sc_tag_targets(t):
    """标记标的构件 ElementId 列表。2022 起是 GetTaggedLocalElementIds()，2020/2021 只有 TaggedLocalElementId。"""
    try:
        return list(t.GetTaggedLocalElementIds())
    except AttributeError:
        pass
    try:
        i = t.TaggedLocalElementId
        return [i] if i is not None and thl_eid(i) >= 0 else []
    except Exception:
        return []


def sc_local_y_range(e, inv):
    bb = e.get_BoundingBox(None)
    if bb is None:
        return None
    ys = []
    for x in (bb.Min.X, bb.Max.X):
        for y in (bb.Min.Y, bb.Max.Y):
            for z in (bb.Min.Z, bb.Max.Z):
                ys.append(inv.OfPoint(DB.XYZ(x, y, z)).Y)
    return min(ys), max(ys)


def sc_check_view(view, cfg):
    """校核一张剖面。返回 {'view','id','issues':[{kind,text,ids}], 'stats':{...}}。"""
    cats = sc_cat_ids(cfg.get('cats', SC_DEFAULT_CATS))
    skip = cfg.get('skip', SC_DEFAULT_SKIP)
    pads = cfg.get('pads_mm', SC_PADS_MM)
    catlist = List[DB.BuiltInCategory]()
    for c in cats:
        catlist.Add(c)
    catfilter = DB.ElementMulticategoryFilter(catlist)
    cb = view.CropBox
    inv = cb.Transform.Inverse
    issues = []
    res = {'view': view.Name, 'id': thl_eid(view.Id), 'issues': issues}

    def skipped(e):
        fam, tn = sc_type_info(e)
        return any(s in fam or s in tn for s in skip)

    # 剖面里实际看到的
    seen = {}
    for e in DB.FilteredElementCollector(doc, view.Id).WherePasses(catfilter).WhereElementIsNotElementType():
        seen[thl_eid(e.Id)] = e
    geom = bool(cfg.get('geom'))   # 精确几何相交很慢，默认关闭（MVP 只做快检查）
    exact = {}
    if geom:
        exact = sc_in_slab(view, 0.0, catfilter)
        exact = dict((k, e) for k, e in exact.items() if not skipped(e))
    res['stats'] = {'seen': len(seen), 'in_slab': len(exact)}
    if len(seen) == 0 and (not geom or len(exact) == 0):
        issues.append({'kind': u'空剖面', 'text': u'这张剖面里看不到任何被检查类别的构件（剖偏了？）', 'ids': []})
    if geom:
        miss = [e for k, e in exact.items() if k not in seen]
        groups = {}
        for e in miss:
            rs = sc_hidden_reason(view, e) or [u'没显示（原因不明：可能阶段、设计选项或视图范围）']
            groups.setdefault(u'；'.join(rs), []).append(e)
        for reason, es in groups.items():
            issues.append({'kind': u'没剖到位', 'text': u'%d 个构件在剖切范围内但没显示：%s' % (len(es), reason), 'ids': [e.Id for e in es]})
        prev = dict(exact)
        for pad in pads:
            wide = sc_in_slab(view, pad / SC_FT, catfilter)
            add = [e for k, e in wide.items() if k not in prev and not skipped(e)]
            for k, e in wide.items():
                prev[k] = e
            if add:
                issues.append({'kind': u'差一点没剖到', 'text': u'%d 个构件离剖切范围不到 %d mm，没剖进来' % (len(add), int(pad)), 'ids': [e.Id for e in add]})

    # 3 被上下裁剪线截断
    cut = []
    for k, e in seen.items():
        r = sc_local_y_range(e, inv)
        if r is None:
            continue
        if r[0] < cb.Min.Y - 0.003 or r[1] > cb.Max.Y + 0.003:
            cut.append(e)
    if cut:
        issues.append({'kind': u'被裁剪线截断', 'text': u'%d 个构件上下超出剖面裁剪框（标高没框全）' % len(cut), 'ids': [e.Id for e in cut]})

    # 4 漏标：同一种类型（含管道系统）在这张剖面里一个标记都没有
    tagged, tags = sc_tagged_ids(view)
    gtag = {}
    for k, e in seen.items():
        if skipped(e):
            continue
        key = sc_group_key(e)[0]
        g = gtag.setdefault(key, [[], False])
        g[0].append(e)
        if k in tagged:
            g[1] = True
    for key, (es, ok) in sorted(gtag.items()):
        if not ok:
            issues.append({'kind': u'漏标', 'text': u'%s（%d 个）整种都没标记' % (key, len(es)), 'ids': [e.Id for e in es], 'rep': sc_pick_rep(es, view), 'viewid': view.Id})

    # 5 标记本身的问题
    bad = []
    outside = []
    for t in tags:
        try:
            txt = t.TagText
        except Exception:
            txt = None
        if txt is None or txt.strip() == u'' or u'?' in txt:
            bad.append(t.Id)
        try:
            hp = inv.OfPoint(t.TagHeadPosition)
            if hp.X < cb.Min.X or hp.X > cb.Max.X or hp.Y < cb.Min.Y or hp.Y > cb.Max.Y:
                outside.append(t.Id)
        except Exception:
            pass
    if bad:
        issues.append({'kind': u'空标记', 'text': u'%d 个标记文字为空或带问号（构件缺参数）' % len(bad), 'ids': bad})
    if outside:
        issues.append({'kind': u'标记在框外', 'text': u'%d 个标记头落在剖面裁剪框外（图上看不到）' % len(outside), 'ids': outside})
    return res


def sc_pick_rep(es, view):
    """挑一个最适合挂标记的代表构件：在剖面里投影最长的那个。"""
    best, bl = None, -1.0
    inv = view.CropBox.Transform.Inverse
    for e in es:
        bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
        if bb is None:
            continue
        a, b = inv.OfPoint(bb.Min), inv.OfPoint(bb.Max)
        ln = abs(a.X - b.X) + abs(a.Y - b.Y)
        if ln > bl:
            best, bl = e, ln
    return best


def sc_tag_type_map(views):
    """工程里已有标记：被标构件类别 -> 用得最多的标记类型 id。先看这批剖面，再看全工程。"""
    def scan(col):
        cnt = {}
        for t in col:
            try:
                ids = sc_tag_targets(t)
                el = doc.GetElement(ids[0]) if ids else None
                if el is None or el.Category is None:
                    continue
                c = thl_eid(el.Category.Id)
                m = cnt.setdefault(c, {})
                tid = thl_eid(t.GetTypeId())
                m[tid] = m.get(tid, 0) + 1
            except Exception:
                pass
        return cnt
    res = {}
    allc = scan(DB.FilteredElementCollector(doc).OfClass(DB.IndependentTag))
    for c, m in allc.items():
        res[c] = max(m.items(), key=lambda kv: kv[1])[0]
    for v in views:
        for c, m in scan(DB.FilteredElementCollector(doc, v.Id).OfClass(DB.IndependentTag)).items():
            res[c] = max(m.items(), key=lambda kv: kv[1])[0]
    return res


def sc_add_tags(issues_by_view, tmap):
    """给每条漏标补一个带引线的标记（要在事务里调用）。
    标记头在剖面裁剪框内上沿排成一行（按构件从左到右，放不下就分多行），引线连回各自的构件。返回 (成功数, [失败原因])。"""
    n, fails = 0, []
    for view, iss in issues_by_view:
        reps = [x['rep'] for x in iss if x['kind'] == u'漏标' and x.get('rep') is not None]
        if not reps:
            continue
        cb = view.CropBox
        tr = cb.Transform
        inv = tr.Inverse
        scale = float(view.Scale) if getattr(view, 'Scale', None) else 100.0
        tag_w = 32.0 * scale / SC_FT      # 一个标记头约 32 mm（图纸）宽
        row_h = 7.0 * scale / SC_FT
        width = cb.Max.X - cb.Min.X
        items = []
        for e in reps:
            bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
            if bb is None:
                continue
            c = inv.OfPoint(DB.XYZ((bb.Min.X + bb.Max.X) / 2.0, (bb.Min.Y + bb.Max.Y) / 2.0, (bb.Min.Z + bb.Max.Z) / 2.0))
            items.append((c.X, e))
        items.sort(key=lambda t: t[0])
        per_row = max(1, int(width / tag_w))
        rows = (len(items) + per_row - 1) // per_row
        for i, (lx, e) in enumerate(items):
            ttid = tmap.get(thl_eid(e.Category.Id)) if e.Category is not None else None
            if ttid is None:
                fails.append(u'%s：%s 工程里没有这一类的标记可参照，没补' % (view.Name, e.Category.Name if e.Category else u'?'))
                continue
            r, k = i // per_row, i % per_row
            cnt_row = min(per_row, len(items) - r * per_row)
            hx = cb.Min.X + width * (k + 0.5) / cnt_row
            hy = cb.Max.Y - (r + 0.7) * row_h      # 行放在裁剪框内上沿（框外会被裁掉）
            head = tr.OfPoint(DB.XYZ(hx, hy, 0.0))
            try:
                DB.IndependentTag.Create(doc, thl_make_eid(ttid), view.Id, DB.Reference(e), True, DB.TagOrientation.Horizontal, head)
                n += 1
            except Exception as ex:
                fails.append(u'%s：%s' % (view.Name, (u'%s' % ex).splitlines()[0][:60]))
    return n, fails


def sc_uncovered(views, cfg):
    """漏剖：这批剖面所围范围内，没有被任何一张剖面（宽×高×深）碰到的构件，按类型归并。纯数学判断，很快。"""
    cats = sc_cat_ids(cfg.get('cats', SC_DEFAULT_CATS))
    skip = cfg.get('skip', SC_DEFAULT_SKIP)
    catlist = List[DB.BuiltInCategory]()
    for c in cats:
        catlist.Add(c)
    boxes = []
    xs, ys = [], []
    for v in views:
        cb = v.CropBox
        tr = cb.Transform
        boxes.append((tr.Inverse, cb.Min, cb.Max))
        for x in (cb.Min.X, cb.Max.X):
            for y in (cb.Min.Y, cb.Max.Y):
                for z in (cb.Min.Z, cb.Max.Z):
                    p = tr.OfPoint(DB.XYZ(x, y, z))
                    xs.append(p.X); ys.append(p.Y)
    if not boxes:
        return []
    area = (min(xs), min(ys), max(xs), max(ys))
    groups = {}
    for e in DB.FilteredElementCollector(doc).WherePasses(DB.ElementMulticategoryFilter(catlist)).WhereElementIsNotElementType():
        fam, tn = sc_type_info(e)
        if any(k in fam or k in tn for k in skip):
            continue
        bb = e.get_BoundingBox(None)
        if bb is None:
            continue
        cx, cy = (bb.Min.X + bb.Max.X) / 2.0, (bb.Min.Y + bb.Max.Y) / 2.0
        if cx < area[0] or cx > area[2] or cy < area[1] or cy > area[3]:
            continue
        covered = False
        for inv, mn, mx in boxes:
            lx, ly, lz = [], [], []
            for x in (bb.Min.X, bb.Max.X):
                for y in (bb.Min.Y, bb.Max.Y):
                    for z in (bb.Min.Z, bb.Max.Z):
                        q = inv.OfPoint(DB.XYZ(x, y, z))
                        lx.append(q.X); ly.append(q.Y); lz.append(q.Z)
            if max(lx) >= mn.X and min(lx) <= mx.X and max(ly) >= mn.Y and min(ly) <= mx.Y and max(lz) >= mn.Z and min(lz) <= mx.Z:
                covered = True
                break
        if not covered:
            groups.setdefault(sc_group_key(e)[0], []).append(e.Id)
    return [{'kind': u'漏剖', 'text': u'%s：%d 个构件不在任何一张剖面的剖切范围内' % (k, len(v)), 'ids': v} for k, v in sorted(groups.items())]
