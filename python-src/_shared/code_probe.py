# ---- code_probe（天河落共用片段，打包时内联进脚本）------------------------------
# 规范校核 / 模型体检共用的 Revit 部分：按内置规则量构件、按 IDS 查参数、取 IFC GUID、结果窗口（点一行定位）、
# 导出 Excel / BCF / HTML / JSON。依赖 compat.py、code_rules.py、form_fit.py、xlsx_lite.py，
# 以及脚本里的 doc、uidoc、DB、WF、SD、System。
import os as _cp_os
import io as _cp_io
import time as _cp_time

CP_FT = 0.3048


def cp_name(e):
    try:
        t = doc.GetElement(e.GetTypeId())
    except Exception:
        t = None
    fam = u''
    try:
        fam = t.FamilyName if t is not None else u''
    except Exception:
        fam = u''
    tn = u''
    try:
        tn = DB.Element.Name.GetValue(t) if t is not None else u''
    except Exception:
        tn = u''
    if not tn:
        try:
            tn = e.Name
        except Exception:
            tn = u''
    return (u'%s %s' % (fam, tn)).strip()


def cp_mark(e):
    try:
        p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
        return p.AsString() or u'' if p is not None else u''
    except Exception:
        return u''


def cp_label(e, kind=u''):
    m = cp_mark(e)
    n = cp_name(e)
    return (u'%s %s%s' % (kind, m + u' ' if m else u'', n)).strip()


def _cp_pval(p):
    if p is None or not p.HasValue:
        return None
    st = p.StorageType
    if st == DB.StorageType.String:
        return p.AsString()
    if st == DB.StorageType.Integer:
        vs = p.AsValueString()
        return vs if vs else p.AsInteger()
    if st == DB.StorageType.Double:
        return p.AsValueString() or p.AsDouble()
    if st == DB.StorageType.ElementId:
        return p.AsValueString()
    return None


def cp_param(e, names, bips=()):
    """按名字（实例 → 类型）或内置参数找参数；返回 (找到没有, 值)。"""
    holders = [e]
    try:
        t = doc.GetElement(e.GetTypeId())
        if t is not None:
            holders.append(t)
    except Exception:
        pass
    for h in holders:
        for b in bips:
            bp = getattr(DB.BuiltInParameter, b, None)
            if bp is None:
                continue
            try:
                p = h.get_Parameter(bp)
            except Exception:
                p = None
            if p is not None:
                v = _cp_pval(p)
                if v not in (None, u''):
                    return True, v
        for n in names:
            try:
                p = h.LookupParameter(n)
            except Exception:
                p = None
            if p is not None:
                return True, _cp_pval(p)
    return False, None


def cp_dbl(e, bips=(), names=()):
    """长度类参数 → 米；实例找不到再找类型。"""
    for h in [e, doc.GetElement(e.GetTypeId())]:
        if h is None:
            continue
        for b in bips:
            bp = getattr(DB.BuiltInParameter, b, None)
            p = h.get_Parameter(bp) if bp is not None else None
            if p is not None and p.HasValue and p.StorageType == DB.StorageType.Double:
                return p.AsDouble() * CP_FT
        for n in names:
            p = h.LookupParameter(n)
            if p is not None and p.HasValue and p.StorageType == DB.StorageType.Double:
                return p.AsDouble() * CP_FT
    return None


def cp_ifc_guid(e):
    try:
        p = e.get_Parameter(DB.BuiltInParameter.IFC_GUID)
        if p is not None and p.AsString():
            return p.AsString()
    except Exception:
        pass
    try:
        g = DB.ExportUtils.GetExportId(doc, e.Id)
        return cr_ifc_guid(g.ToString('N'))
    except Exception:
        return u''


def cp_camera(e):
    try:
        bb = e.get_BoundingBox(None)
        if bb is None:
            return None
        lo = (bb.Min.X * CP_FT, bb.Min.Y * CP_FT, bb.Min.Z * CP_FT)
        hi = (bb.Max.X * CP_FT, bb.Max.Y * CP_FT, bb.Max.Z * CP_FT)
        return cr_bcf_camera(lo, hi)
    except Exception:
        return None


def _cp_inst(bic):
    b = getattr(DB.BuiltInCategory, bic, None)
    if b is None:
        return []
    return list(DB.FilteredElementCollector(doc).OfCategory(b).WhereElementIsNotElementType().ToElements())


def _cp_view3d():
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D).ToElements():
        if not v.IsTemplate and not v.IsPerspective:
            return v
    return None


# ------------------------------------------------------------------ 内置规则
def cp_fire_door(cfg, out):
    grades = {u'a': float(cfg[u'a']), u'b': float(cfg[u'b']), u'c': float(cfg[u'c'])}
    for d in _cp_inst(u'OST_Doors'):
        txt = cp_name(d) + u' ' + cp_mark(d)
        g = cr_fire_grade(txt)
        if g is None and not cr_has_kw(txt, cfg[u'keywords']):
            continue
        lab = cp_label(d, u'防火门')
        if g is None:
            out.append(cr_row(cfg[u'name'], thl_eid(d.Id), lab, level=u'data', clause=cfg[u'clause'], cat=u'门',
                              note=u'名称里看不出甲/乙/丙级，无法确定要求，请人工确认'))
            continue
        need = grades[g]
        found, v = cp_param(d, [u'耐火极限', u'耐火时间', u'Fire Rating', u'防火等级', u'耐火等级'], (u'DOOR_FIRE_RATING', u'FIRE_RATING'))
        h = cr_parse_hours(v, grades) if found else None
        if h is None:
            out.append(cr_row(cfg[u'name'], thl_eid(d.Id), lab, level=u'data', clause=cfg[u'clause'], cat=u'门',
                              note=u'没有耐火极限参数或填的不是时间（要求 ≥%s）' % cr_fmt(need, u'h'),
                              required_text=u'≥' + cr_fmt(need, u'h')))
        elif cr_fails(u'>=', h, need):
            out.append(cr_row(cfg[u'name'], thl_eid(d.Id), lab, h, u'>=', need, u'h', cfg[u'clause'], cat=u'门'))


def cp_evac_door(cfg, out):
    need = float(cfg[u'min_m'])
    ded = float(cfg.get(u'deduct_m') or 0)
    for d in _cp_inst(u'OST_Doors'):
        txt = cp_name(d) + u' ' + cp_mark(d)
        if not cr_has_kw(txt, cfg[u'keywords']):
            continue
        w = cp_dbl(d, (u'DOOR_WIDTH', u'FAMILY_WIDTH_PARAM'), (u'宽度', u'Width'))
        if w is None:
            continue
        net = w - ded
        if cr_fails(u'>=', net, need):
            out.append(cr_row(cfg[u'name'], thl_eid(d.Id), cp_label(d, u'门'), net, u'>=', need, u'm', cfg[u'clause'], cat=u'门',
                              note=u'按门宽%s估算净宽' % (u'减 %.2fm' % ded if ded else u'')))


def cp_room_height(cfg, out):
    v3 = _cp_view3d()
    if v3 is None:
        out.append(cr_row(cfg[u'name'], -1, u'（整个模型）', level=u'data', clause=cfg[u'clause'],
                          note=u'模型里没有可用的三维视图，量不了净高；新建一个默认三维视图后再跑'))
        return
    cats = [DB.BuiltInCategory.OST_Ceilings, DB.BuiltInCategory.OST_Floors, DB.BuiltInCategory.OST_Roofs]
    from System.Collections.Generic import List as _L
    flt = DB.ElementMulticategoryFilter(_L[DB.BuiltInCategory](cats))
    ri = DB.ReferenceIntersector(flt, DB.FindReferenceTarget.Face, v3)
    ri.FindReferencesInRevitLinks = False
    lift = 0.1
    for r in _cp_inst(u'OST_Rooms'):
        try:
            if r.Location is None or r.Area <= 0:
                continue
            p = r.Location.Point
        except Exception:
            continue
        name = u''
        try:
            name = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or u''
        except Exception:
            pass
        cls = cr_room_class(name, cfg)
        need = float(cfg[{u'living': u'living_m', u'wet': u'wet_m', u'other': u'other_m'}[cls]])
        clause = cfg[u'clause'] if cfg[u'clause'] != cr_rule(u'room-height')[u'clause'] else CR_ROOM_CLAUSES[cls]
        try:
            hit = ri.FindNearest(DB.XYZ(p.X, p.Y, p.Z + lift), DB.XYZ.BasisZ)
        except Exception:
            hit = None
        if hit is None:
            continue
        h = (hit.Proximity + lift) * CP_FT
        if h > 20:
            continue
        num = u''
        try:
            num = r.Number or u''
        except Exception:
            pass
        lab = (u'房间 %s %s' % (num, name)).strip()
        if cr_fails(u'>=', h, need):
            out.append(cr_row(cfg[u'name'], thl_eid(r.Id), lab, h, u'>=', need, u'm', clause, cat=u'房间',
                              note=u'测点在房间中心（到吊顶/楼板/屋面底），梁下等局部净高需另查'))


def cp_stairs(step_cfg, width_cfg, out):
    prof = cr_stair_profile(step_cfg[u'profile']) if step_cfg else None
    for s in _cp_inst(u'OST_Stairs'):
        if not hasattr(s, 'ActualRiserHeight'):
            continue
        lab = cp_label(s, u'楼梯')
        if step_cfg:
            try:
                rise, tread = s.ActualRiserHeight * CP_FT, s.ActualTreadDepth * CP_FT
            except Exception:
                rise = tread = None
            cl = step_cfg[u'clause'] + u'（%s）' % prof[1]
            if cr_fails(u'<=', rise, prof[3]):
                out.append(cr_row(u'楼梯踏步高度', thl_eid(s.Id), lab, rise, u'<=', prof[3], u'm', cl, cat=u'楼梯'))
            if cr_fails(u'>=', tread, prof[2]):
                out.append(cr_row(u'楼梯踏步宽度', thl_eid(s.Id), lab, tread, u'>=', prof[2], u'm', cl, cat=u'楼梯'))
        if width_cfg:
            ws = []
            try:
                for rid in s.GetStairsRuns():
                    ws.append(doc.GetElement(rid).ActualRunWidth * CP_FT)
            except Exception:
                pass
            if ws and cr_fails(u'>=', min(ws), float(width_cfg[u'min_m'])):
                out.append(cr_row(width_cfg[u'name'], thl_eid(s.Id), lab, min(ws), u'>=', float(width_cfg[u'min_m']), u'm',
                                  width_cfg[u'clause'], cat=u'楼梯', note=u'量的是梯段宽度，扶手侵占需另扣'))


def cp_railing(cfg, out):
    need = float(cfg[u'min_m'])
    stair_ids = set(thl_eid(s.Id) for s in _cp_inst(u'OST_Stairs'))
    for r in _cp_inst(u'OST_StairsRailing'):
        try:
            if thl_eid(r.HostId) in stair_ids:
                continue          # 楼梯扶手另有要求（0.9m），不按临空栏杆查
        except Exception:
            pass
        h = cp_dbl(r, (u'RAILING_SYSTEM_HEIGHT_PARAM', u'STAIRS_RAILING_HEIGHT'), (u'栏杆扶手高度', u'Railing Height'))
        if h is not None and cr_fails(u'>=', h, need):
            out.append(cr_row(cfg[u'name'], thl_eid(r.Id), cp_label(r, u'栏杆'), h, u'>=', need, u'm', cfg[u'clause'], cat=u'栏杆',
                              note=u'临空高度 24m 及以上要求 1.10m；非临空栏杆可忽略'))


def cp_window_sill(cfg, out):
    need = float(cfg[u'min_m'])
    lv = [l.Elevation for l in DB.FilteredElementCollector(doc).OfClass(DB.Level).ToElements()]
    low = min(lv) if lv else 0.0
    for w in _cp_inst(u'OST_Windows'):
        try:
            lvl = doc.GetElement(w.LevelId)
            if lvl is not None and abs(lvl.Elevation - low) < 0.01:
                continue          # 最低一层不查
        except Exception:
            pass
        h = cp_dbl(w, (u'INSTANCE_SILL_HEIGHT_PARAM',), (u'底高度', u'Sill Height'))
        if h is not None and cr_fails(u'>=', h, need):
            out.append(cr_row(cfg[u'name'], thl_eid(w.Id), cp_label(w, u'窗'), h, u'>=', need, u'm', cfg[u'clause'], level=u'hint',
                              cat=u'窗', note=u'窗台 %.2fm 低于 %.2fm，若临空需设防护（居住建筑 0.9m）' % (h, need)))


def cp_run_rules(flat, pb=None):
    """按设置跑内置规则，返回结果行。"""
    out = []
    jobs = []
    if flat.get(u'on_fire-door'):
        jobs.append(lambda: cp_fire_door(cr_cfg(flat, u'fire-door'), out))
    if flat.get(u'on_evac-door'):
        jobs.append(lambda: cp_evac_door(cr_cfg(flat, u'evac-door'), out))
    if flat.get(u'on_room-height'):
        jobs.append(lambda: cp_room_height(cr_cfg(flat, u'room-height'), out))
    if flat.get(u'on_stair-step') or flat.get(u'on_stair-width'):
        jobs.append(lambda: cp_stairs(cr_cfg(flat, u'stair-step') if flat.get(u'on_stair-step') else None,
                                      cr_cfg(flat, u'stair-width') if flat.get(u'on_stair-width') else None, out))
    if flat.get(u'on_railing'):
        jobs.append(lambda: cp_railing(cr_cfg(flat, u'railing'), out))
    if flat.get(u'on_window-sill'):
        jobs.append(lambda: cp_window_sill(cr_cfg(flat, u'window-sill'), out))
    for i, j in enumerate(jobs):
        if pb is not None:
            if pb.cancelled:
                break
            pb.update_progress(i, len(jobs))
        j()
    return out


# ------------------------------------------------------------------ IDS
class _CpNode(object):
    """把 System.Xml 节点包成 ElementTree 风格，给 cr_ids_parse 用。"""
    def __init__(self, x):
        self.tag = u'{%s}%s' % (x.NamespaceURI, x.LocalName) if x.NamespaceURI else x.LocalName
        self.attrib = dict((a.LocalName, a.Value) for a in (x.Attributes or []))
        self.text = x.InnerText if not any(c.NodeType == System.Xml.XmlNodeType.Element for c in x.ChildNodes) else u''
        self._x = x

    def __iter__(self):
        return iter([_CpNode(c) for c in self._x.ChildNodes if c.NodeType == System.Xml.XmlNodeType.Element])


def cp_ids_load(path):
    import clr as _clr
    _clr.AddReference('System.Xml')
    import System.Xml
    globals()['System'] = __import__('System')
    xd = System.Xml.XmlDocument()
    xd.Load(path)
    return cr_ids_parse(_CpNode(xd.DocumentElement))


def _cp_facet_value(e, f):
    if f[u'kind'] == u'attribute':
        n = f[u'name'].lower()
        if n == u'name':
            return True, cp_name(e)
        if n == u'tag':
            return True, u'%s' % thl_eid(e.Id)
        if n == u'globalid':
            return True, cp_ifc_guid(e)
        if n == u'description':
            return cp_param(e, [u'说明', u'Description'], (u'ALL_MODEL_DESCRIPTION',))
        if n == u'objecttype':
            return True, cp_name(e)
        return cp_param(e, [f[u'name']])
    names = [f[u'name']]
    if f[u'pset']:
        names += [f[u'pset'] + u'.' + f[u'name'], f[u'pset'] + u'_' + f[u'name']]
    bips = {u'firerating': (u'DOOR_FIRE_RATING', u'FIRE_RATING'), u'isexternal': (u'FUNCTION_PARAM',),
            u'reference': (u'ALL_MODEL_TYPE_NAME',)}.get(f[u'name'].lower(), ())
    return cp_param(e, names, bips)


def cp_ids_check(specs, pb=None):
    out, skipped = [], []
    for i, s in enumerate(specs):
        if pb is not None:
            if pb.cancelled:
                break
            pb.update_progress(i, len(specs))
        cats = []
        for ent in s[u'entities']:
            cats += CR_IFC_MAP.get(ent, [])
        if not cats:
            skipped.append(u'%s：适用对象 %s 不认识' % (s[u'name'], u'/'.join(s[u'entities']) or u'（无）'))
            continue
        if s[u'unsupported']:
            skipped.append(u'%s：部分条件不支持（%s），只查了参数/属性' % (s[u'name'], u'、'.join(s[u'unsupported'])))
        clause = u'IDS：' + s[u'name'] + (u'（%s）' % s[u'desc'][:60] if s[u'desc'] else u'')
        for c in sorted(set(cats)):
            for e in _cp_inst(c):
                ok = True
                for flt in s[u'filters']:
                    found, v = _cp_facet_value(e, flt)
                    if not found or not cr_ids_ok(v, flt[u'value']):
                        ok = False
                        break
                if not ok:
                    continue
                for f in s[u'reqs']:
                    found, v = _cp_facet_value(e, f)
                    bad = cr_ids_eval(f, found, v)
                    if bad:
                        out.append(cr_row(s[u'name'], thl_eid(e.Id), cp_label(e), level=u'error' if found else u'data',
                                          clause=clause, measured_text=bad[0], required_text=bad[1], note=bad[2], cat=c[4:]))
    return out, skipped


# ------------------------------------------------------------------ 结果：补 GUID、窗口、导出
def cp_enrich(rows):
    for r in rows:
        if r[u'eid'] is None or r[u'eid'] < 0:
            continue
        e = doc.GetElement(thl_make_eid(r[u'eid']))
        if e is not None:
            r[u'guid'] = cp_ifc_guid(e)
            r[u'camera'] = cp_camera(e)
    return rows


def cp_locate(ids):
    from System.Collections.Generic import List as _L
    eids = [thl_make_eid(i) for i in ids if i is not None and i >= 0 and doc.GetElement(thl_make_eid(i)) is not None]
    if not eids:
        return 0
    lst = _L[DB.ElementId](eids)
    uidoc.Selection.SetElementIds(lst)
    try:
        uidoc.ShowElements(lst)
    except Exception:
        pass
    return len(eids)


def _cp_out_dir():
    d = _cp_os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools', u'规范校核')
    if not _cp_os.path.isdir(d):
        _cp_os.makedirs(d)
    return d


def _cp_save(title, filt, name):
    sd = WF.SaveFileDialog()
    sd.Title = title
    sd.Filter = filt
    sd.InitialDirectory = _cp_out_dir()
    sd.FileName = name
    return sd.FileName if sd.ShowDialog() == WF.DialogResult.OK else None


def _cp_reveal(path):
    try:
        System.Diagnostics.Process.Start(u'explorer.exe', u'/select,"%s"' % path)
    except Exception:
        pass


def cp_doc_title():
    try:
        return doc.Title
    except Exception:
        return u'模型'


def cp_export_xlsx(rows, title):
    p = _cp_save(title, u'Excel 表格 (*.xlsx)|*.xlsx', u'%s_%s.xlsx' % (title, _cp_time.strftime(u'%Y%m%d_%H%M')))
    if not p:
        return
    data = [[u'级别', u'规则', u'Revit 构件ID', u'IFC GUID', u'构件', u'实测值', u'规范阈值', u'条文号', u'说明']]
    for r in rows:
        data.append([CR_LEVELS.get(r[u'level'], r[u'level']), r[u'rule'], r[u'eid'], r.get(u'guid', u''), r[u'label'],
                     r[u'measured'], r[u'required'], r[u'clause'], r[u'note']])
    xlsx_write(p, [(u'问题清单', [[CR_DISCLAIMER]] + data, {'widths': [8, 16, 12, 26, 34, 14, 14, 40, 40], 'title_rows': 1, 'header_rows': 1})])
    _cp_reveal(p)


def cp_export_bcf(rows, title):
    topics = cr_rows_to_topics(rows)
    if not topics:
        forms.alert(u'没有可导出的问题（提示类不导出 BCF）。', title=title)
        return
    p = _cp_save(title, u'BCF 问题包 (*.bcfzip)|*.bcfzip', u'%s_%s.bcfzip' % (title, _cp_time.strftime(u'%Y%m%d_%H%M')))
    if not p:
        return
    n = cr_bcf_write(p, topics, author=u'天河落 · ' + title, date_iso=_cp_time.strftime(u'%Y-%m-%dT%H:%M:%SZ', _cp_time.gmtime()),
                     project=cp_doc_title())
    forms.alert(u'已导出 %d 条问题到 BCF。\n在 Navisworks（BCF 插件）、BIMcollab、Solibri、BIMvision、Revizto 等软件里导入，'
                u'按 IFC GUID 定位到构件（需要用同一个模型导出的 IFC）。' % n, title=title)
    _cp_reveal(p)


def cp_export_html(rows, title, html=None):
    p = _cp_save(title, u'网页报告 (*.html)|*.html', u'%s_%s.html' % (title, _cp_time.strftime(u'%Y%m%d_%H%M')))
    if not p:
        return
    if html is None:
        _bl, br = cr_summary(rows)
        sc, ded = cr_health_score({u'code_error': sum(1 for r in rows if r[u'level'] == u'error'),
                                   u'code_data': sum(1 for r in rows if r[u'level'] == u'data')})
        html = cr_html_report(title, [(u'模型', cp_doc_title()), (u'时间', _cp_time.strftime(u'%Y-%m-%d %H:%M'))], sc, ded[:2], [],
                              rows, [(u'%s·%s' % (k[0], CR_LEVELS.get(k[1], k[1])), v) for k, v in br])
    with _cp_io.open(p, 'w', encoding='utf-8') as f:
        f.write(html)
    with _cp_io.open(_cp_os.path.splitext(p)[0] + u'.json', 'w', encoding='utf-8') as f:
        f.write(cr_json_dump(rows, [(u'model', cp_doc_title()), (u'tool', title)]))
    try:
        System.Diagnostics.Process.Start(p)
    except Exception:
        _cp_reveal(p)


def cp_results_window(title, rows, head, extra=None):
    """结果窗口：双击一行或点「定位」→ 在模型里选中并缩放到构件。extra=[(按钮文字, 回调)]。"""
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font(u'Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(1100, 640)
    f.TopMost = True
    lb = WF.Label()
    lb.Text = head + u'\n' + CR_DISCLAIMER
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(1076, 64)
    lb.ForeColor = SD.Color.FromArgb(146, 64, 14)
    lb.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    f.Controls.Add(lb)
    flt = WF.ComboBox()
    flt.DropDownStyle = WF.ComboBoxStyle.DropDownList
    flt.Location = SD.Point(12, 76)
    flt.Size = SD.Size(300, 24)
    rules = [u'全部（%d）' % len(rows)]
    _bl, br = cr_summary(rows)
    for (rn, lv), n in br:
        rules.append(u'%s · %s（%d）' % (rn, CR_LEVELS.get(lv, lv), n))
    for x in rules:
        flt.Items.Add(x)
    f.Controls.Add(flt)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.FullRowSelect = True
    lv.GridLines = True
    lv.HideSelection = False
    lv.Location = SD.Point(12, 106)
    lv.Size = SD.Size(1076, 480)
    lv.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Bottom | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    for h, w in ((u'级别', 60), (u'规则', 120), (u'构件ID', 80), (u'构件', 240), (u'实测值', 110), (u'规范阈值', 110),
                 (u'条文号', 220), (u'说明', 300)):
        lv.Columns.Add(h, w)
    f.Controls.Add(lv)
    colors = {u'error': SD.Color.FromArgb(185, 28, 28), u'data': SD.Color.FromArgb(180, 83, 9), u'hint': SD.Color.FromArgb(37, 99, 235)}

    def fill():
        lv.BeginUpdate()
        lv.Items.Clear()
        k = flt.SelectedIndex
        key = br[k - 1][0] if k > 0 else None
        for r in rows:
            if key is not None and (r[u'rule'], r[u'level']) != key:
                continue
            it = WF.ListViewItem(CR_LEVELS.get(r[u'level'], r[u'level']))
            for c in (r[u'rule'], r[u'eid'] if r[u'eid'] >= 0 else u'', r[u'label'], r[u'measured'], r[u'required'], r[u'clause'], r[u'note']):
                it.SubItems.Add(u'%s' % c)
            it.ForeColor = colors.get(r[u'level'], SD.Color.Black)
            it.Tag = r[u'eid']
            lv.Items.Add(it)
        lv.EndUpdate()
    flt.SelectedIndexChanged += lambda s, e: fill()
    flt.SelectedIndex = 0

    def locate(sel_only=True):
        its = lv.SelectedItems if sel_only else lv.Items
        ids = [it.Tag for it in its]
        n = cp_locate(ids)
        if n == 0:
            WF.MessageBox.Show(u'先在列表里选一行（整模型级的提示没有构件可定位）。', title)
    lv.DoubleClick += lambda s, e: locate()
    x = 12
    for text, cb in [(u'定位选中行', lambda: locate()), (u'选中当前列表全部', lambda: locate(False))] + list(extra or []) + [
            (u'导出 Excel', lambda: cp_export_xlsx(rows, title)), (u'导出 BCF', lambda: cp_export_bcf(rows, title)),
            (u'导出 HTML+JSON', lambda: cp_export_html(rows, title))]:
        b = WF.Button()
        b.Text = text
        b.Location = SD.Point(x, 596)
        b.Size = SD.Size(128, 32)
        b.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Left
        b.Click += (lambda s, e, cb=cb: cb())
        f.Controls.Add(b)
        x += 136
    cl = WF.Button()
    cl.Text = u'关闭'
    cl.Size = SD.Size(100, 32)
    cl.Location = SD.Point(988, 596)
    cl.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    cl.DialogResult = WF.DialogResult.Cancel
    f.Controls.Add(cl)
    f.CancelButton = cl
    ff_fit(f)
    f.ShowDialog()
