# ---- code_rules（天河落共用片段，打包时内联进脚本）-------------------------------
# 规范校核 / 模型体检共用的纯计算部分（不碰 Revit，可离线测试，见 tests/test_ref_ports.py）：
#   内置规范规则表、数值解析与判定、违规记录格式、IDS（buildingSMART 交付要求）解析与取值判定、
#   IFC GUID 压缩、BCF 2.1 问题包、HTML 体检仪表盘、体检打分。
# 思路参考 buildingSMART/IDS、opensourceBIM/IfcValidator、bim-compliance-checker 等（见各插件 SOURCE.md），代码独立编写。
import re as _cr_re
import json as _cr_json
import zipfile as _cr_zip
import uuid as _cr_uuid

CR_DISCLAIMER = (u'自动校验只作定位辅助：模糊条文（“宜”“适当”、要结合使用功能/临空情况判断的）机器判不了，'
                 u'内置条文号和阈值是常用默认值，请按项目适用的标准版本核对；所有结论人工复核后才能用于报审。')

CR_LEVELS = {u'error': u'违规', u'hint': u'提示', u'data': u'缺数据'}

# 楼梯踏步：GB 50352-2019 表 6.8.10（最小宽度 m，最大高度 m）
CR_STAIR_PROFILES = [
    (u'other', u'其他建筑楼梯', 0.26, 0.175),
    (u'res_public', u'住宅公共楼梯', 0.26, 0.175),
    (u'res_inner', u'住宅套内楼梯', 0.22, 0.20),
    (u'busy', u'人员密集且竖向交通繁忙的建筑、大中学校', 0.28, 0.165),
    (u'dorm', u'宿舍（小学宿舍除外）', 0.27, 0.165),
    (u'school', u'小学校', 0.26, 0.15),
    (u'kinder', u'托儿所、幼儿园', 0.26, 0.13),
    (u'elder_res', u'老年人住宅建筑', 0.30, 0.15),
    (u'elder_pub', u'老年人公共建筑', 0.32, 0.13),
    (u'core', u'超高层建筑核心筒内楼梯', 0.25, 0.18),
    (u'service', u'检修及内部服务楼梯', 0.22, 0.20),
]

# 内置规则（阈值、条文号可在插件设置窗口里改）
CR_RULES = [
    {u'id': u'fire-door', u'name': u'防火门耐火极限', u'clause': u'GB 50016-2014(2018年版) 第6.5.1条；GB 12955',
     u'params': {u'keywords': u'防火门,FM', u'a': 1.5, u'b': 1.0, u'c': 0.5}},
    {u'id': u'evac-door', u'name': u'疏散门净宽', u'clause': u'GB 50016-2014(2018年版) 第5.5.18条',
     u'params': {u'keywords': u'防火门,疏散,安全出口,FM', u'min_m': 0.90, u'deduct_m': 0.0}},
    {u'id': u'room-height', u'name': u'房间净高', u'clause': u'GB 50096-2011 第5.5.2/5.5.4条；GB 50352-2019 第6.3.2条',
     u'params': {u'living_kw': u'卧室,起居,客厅', u'living_m': 2.40, u'wet_kw': u'厨房,卫生间,卫,浴',
                 u'wet_m': 2.20, u'other_m': 2.00}},
    {u'id': u'stair-step', u'name': u'楼梯踏步宽高', u'clause': u'GB 50352-2019 第6.8.10条',
     u'params': {u'profile': u'other'}},
    {u'id': u'stair-width', u'name': u'梯段净宽', u'clause': u'GB 50016-2014(2018年版) 第5.5.18条',
     u'params': {u'min_m': 1.10}},
    {u'id': u'railing', u'name': u'临空栏杆高度', u'clause': u'GB 50352-2019 第6.7.3条',
     u'params': {u'min_m': 1.05}},
    {u'id': u'window-sill', u'name': u'低窗台防护', u'clause': u'GB 50352-2019 第6.11.6条',
     u'params': {u'min_m': 0.80}},
]
CR_ROOM_CLAUSES = {u'living': u'GB 50096-2011 第5.5.2条', u'wet': u'GB 50096-2011 第5.5.4条',
                   u'other': u'GB 50352-2019 第6.3.2条'}
CR_FIRE_GRADES = ((u'甲', u'a'), (u'乙', u'b'), (u'丙', u'c'))


def cr_rule(rid):
    for r in CR_RULES:
        if r[u'id'] == rid:
            return r
    return None


def cr_defaults():
    """设置窗口用的扁平默认值：on_<id>、clause_<id>、<id>.<参数>。"""
    d = {}
    for r in CR_RULES:
        d[u'on_' + r[u'id']] = True
        d[u'clause_' + r[u'id']] = r[u'clause']
        for k, v in r[u'params'].items():
            d[r[u'id'] + u'.' + k] = v
    return d


def cr_cfg(flat, rid):
    """从扁平设置取一条规则的参数（缺的用默认）。"""
    r = cr_rule(rid)
    out = dict(r[u'params'])
    for k in list(out.keys()):
        v = flat.get(rid + u'.' + k)
        if v is not None and v != u'':
            out[k] = v
    out[u'clause'] = flat.get(u'clause_' + rid) or r[u'clause']
    out[u'name'] = r[u'name']
    return out


def cr_split(text):
    if isinstance(text, (list, tuple)):
        return [u'%s' % x for x in text if u'%s' % x]
    return [x.strip() for x in _cr_re.split(u'[,，、;；\\s]+', u'%s' % (text or u'')) if x.strip()]


def cr_has_kw(text, kws):
    t = (text or u'').upper()
    return any(k.upper() in t for k in cr_split(kws))


def cr_fire_grade(text):
    """从族名/类型名/标记里认防火等级：甲/乙/丙（也认 FMA/FM-A 这类写法里的 A/B/C 不可靠，不认）。"""
    t = text or u''
    for zh, key in CR_FIRE_GRADES:
        if zh + u'级' in t or u'FM' + zh in t.upper().replace(u' ', u'') or (u'防火门' in t and zh in t):
            return key
    return None


def cr_parse_hours(val, grades=None):
    """耐火极限文字 → 小时：'1.5h' '1.50 小时' '90min' '90 分钟' '1.5'；'甲级' 按 grades 换算。认不出返回 None。"""
    if val is None:
        return None
    if isinstance(val, (int, float)) and not isinstance(val, bool):
        return float(val)
    s = (u'%s' % val).strip()
    if not s:
        return None
    if grades:
        g = cr_fire_grade(s if u'级' in s else s + u'级')
        if g and not _cr_re.search(u'\\d', s):
            return float(grades.get(g, 0)) or None
    m = _cr_re.search(u'(\\d+(?:\\.\\d+)?)\\s*(min|分钟|分|h|H|小时|hr)?', s)
    if not m:
        return None
    n = float(m.group(1))
    unit = (m.group(2) or u'').lower()
    if unit in (u'min', u'分钟', u'分'):
        return n / 60.0
    return n


def cr_room_class(name, cfg):
    if cr_has_kw(name, cfg.get(u'living_kw', u'')):
        return u'living'
    if cr_has_kw(name, cfg.get(u'wet_kw', u'')):
        return u'wet'
    return u'other'


def cr_stair_profile(key):
    for p in CR_STAIR_PROFILES:
        if p[0] == key:
            return p
    return CR_STAIR_PROFILES[0]


def cr_fails(op, measured, threshold, tol=1e-6):
    """True = 不满足。op 是要求的关系：'>=' 实测不应小于阈值，'<=' 实测不应大于阈值。"""
    if measured is None or threshold is None:
        return False
    if op == u'>=':
        return measured < threshold - tol
    if op == u'<=':
        return measured > threshold + tol
    raise ValueError(op)


def cr_fmt(v, unit):
    if v is None:
        return u'—'
    if unit == u'm':
        return u'%.2fm' % v
    if unit == u'h':
        s = (u'%.2f' % v).rstrip(u'0')
        return (s + u'0' if s.endswith(u'.') else s) + u'h'
    return u'%s%s' % (v, unit or u'')


def cr_row(rule, eid, label, measured=None, op=None, threshold=None, unit=u'', clause=u'', level=u'error',
           note=u'', cat=u'', measured_text=None, required_text=None):
    """一条结果：构件 ID + 实测值 + 规范阈值 + 条文号（+ 说明）。"""
    mt = measured_text if measured_text is not None else cr_fmt(measured, unit)
    if required_text is not None:
        rt = required_text
    elif threshold is None:
        rt = u'—'
    else:
        rt = (u'≥' if op == u'>=' else u'≤') + cr_fmt(threshold, unit)
    if level == u'error':
        text = u'%s，%s %s，规范要求 %s（%s）' % (label, rule, mt, rt, clause)
    else:
        text = u'%s，%s：%s（%s）' % (label, rule, note or mt, clause)
    return {u'rule': rule, u'level': level, u'eid': eid, u'label': label, u'cat': cat, u'measured': mt,
            u'required': rt, u'clause': clause, u'note': note, u'text': text, u'guid': u''}


def cr_summary(rows):
    """按级别、规则统计。"""
    by_level, by_rule = {}, {}
    for r in rows:
        by_level[r[u'level']] = by_level.get(r[u'level'], 0) + 1
        k = (r[u'rule'], r[u'level'])
        by_rule[k] = by_rule.get(k, 0) + 1
    return by_level, sorted(by_rule.items(), key=lambda kv: (-kv[1], kv[0]))


# ------------------------------------------------------------------ IDS
CR_IFC_MAP = {
    u'IFCDOOR': [u'OST_Doors'], u'IFCWINDOW': [u'OST_Windows'],
    u'IFCWALL': [u'OST_Walls'], u'IFCWALLSTANDARDCASE': [u'OST_Walls'], u'IFCCURTAINWALL': [u'OST_Walls'],
    u'IFCSLAB': [u'OST_Floors'], u'IFCROOF': [u'OST_Roofs'], u'IFCCOVERING': [u'OST_Ceilings'],
    u'IFCCOLUMN': [u'OST_Columns', u'OST_StructuralColumns'], u'IFCBEAM': [u'OST_StructuralFraming'],
    u'IFCMEMBER': [u'OST_StructuralFraming'], u'IFCFOOTING': [u'OST_StructuralFoundation'],
    u'IFCPILE': [u'OST_StructuralFoundation'], u'IFCSTAIR': [u'OST_Stairs'], u'IFCSTAIRFLIGHT': [u'OST_StairsRuns'],
    u'IFCRAILING': [u'OST_StairsRailing'], u'IFCRAMP': [u'OST_Ramps'], u'IFCSPACE': [u'OST_Rooms'],
    u'IFCFURNISHINGELEMENT': [u'OST_Furniture'], u'IFCFURNITURE': [u'OST_Furniture'],
    u'IFCBUILDINGELEMENTPROXY': [u'OST_GenericModel'], u'IFCPLATE': [u'OST_CurtainWallPanels'],
    u'IFCPIPESEGMENT': [u'OST_PipeCurves'], u'IFCPIPEFITTING': [u'OST_PipeFitting'],
    u'IFCDUCTSEGMENT': [u'OST_DuctCurves'], u'IFCDUCTFITTING': [u'OST_DuctFitting'],
    u'IFCCABLECARRIERSEGMENT': [u'OST_CableTray', u'OST_Conduit'], u'IFCFLOWTERMINAL': [u'OST_PlumbingFixtures', u'OST_DuctTerminal'],
    u'IFCSANITARYTERMINAL': [u'OST_PlumbingFixtures'], u'IFCAIRTERMINAL': [u'OST_DuctTerminal'],
    u'IFCLIGHTFIXTURE': [u'OST_LightingFixtures'], u'IFCFIRESUPPRESSIONTERMINAL': [u'OST_Sprinklers'],
    u'IFCELECTRICDISTRIBUTIONBOARD': [u'OST_ElectricalEquipment'], u'IFCVALVE': [u'OST_PipeAccessory'],
    u'IFCPUMP': [u'OST_MechanicalEquipment'], u'IFCUNITARYEQUIPMENT': [u'OST_MechanicalEquipment'],
}


def _cr_local(tag):
    return tag.split(u'}', 1)[-1] if u'}' in tag else tag


def _cr_kids(node, name):
    return [c for c in list(node) if _cr_local(c.tag) == name]


def _cr_kid(node, name):
    k = _cr_kids(node, name)
    return k[0] if k else None


def _cr_value(node):
    """IDS 的取值节点（ids:simpleValue 或 xs:restriction）→ 判定条件 dict；None = 任意值。"""
    if node is None:
        return None
    sv = _cr_kid(node, u'simpleValue')
    if sv is not None:
        return {u'eq': [(sv.text or u'').strip()]}
    rs = _cr_kid(node, u'restriction')
    if rs is None:
        return None
    out = {}
    for c in list(rs):
        n, v = _cr_local(c.tag), c.attrib.get(u'value', u'')
        if n == u'enumeration':
            out.setdefault(u'eq', []).append(v)
        elif n in (u'minInclusive', u'minExclusive', u'maxInclusive', u'maxExclusive'):
            out[n] = float(v)
        elif n == u'pattern':
            out[u'pattern'] = v
        elif n in (u'length', u'minLength', u'maxLength'):
            out[n] = int(v)
    return out or None


def cr_ids_parse(root):
    """解析 IDS 1.0 / 0.9 文档（ElementTree 风格的节点：.tag .attrib .text 可迭代子节点）。
    返回 [ {name, desc, entities[], filters[], reqs[], unsupported[]} ]。
    facet 支持：entity（适用）、property、attribute；其余（classification/material/partOf）记入 unsupported。"""
    specs = []
    holder = _cr_kid(root, u'specifications')
    for sp in (_cr_kids(holder, u'specification') if holder is not None else []):
        s = {u'name': sp.attrib.get(u'name', u''), u'desc': sp.attrib.get(u'instructions', u'') or sp.attrib.get(u'description', u''),
             u'entities': [], u'filters': [], u'reqs': [], u'unsupported': []}
        app = _cr_kid(sp, u'applicability')
        for f in (list(app) if app is not None else []):
            n = _cr_local(f.tag)
            if n == u'entity':
                v = _cr_value(_cr_kid(f, u'name')) or {}
                s[u'entities'] += [x.upper() for x in v.get(u'eq', [])]
            elif n in (u'property', u'attribute'):
                s[u'filters'].append(_cr_facet(f, n))
            else:
                s[u'unsupported'].append(u'适用条件 ' + n)
        req = _cr_kid(sp, u'requirements')
        for f in (list(req) if req is not None else []):
            n = _cr_local(f.tag)
            if n in (u'property', u'attribute'):
                s[u'reqs'].append(_cr_facet(f, n))
            else:
                s[u'unsupported'].append(u'要求 ' + n)
        specs.append(s)
    return specs


def _cr_facet(f, kind):
    name_node = _cr_kid(f, u'baseName') if kind == u'property' else None
    if name_node is None:
        name_node = _cr_kid(f, u'name')
    nm = (_cr_value(name_node) or {}).get(u'eq', [u''])[0]
    pset = (_cr_value(_cr_kid(f, u'propertySet')) or {}).get(u'eq', [u''])[0] if kind == u'property' else u''
    card = f.attrib.get(u'cardinality') or (u'optional' if f.attrib.get(u'minOccurs') == u'0' else u'required')
    if f.attrib.get(u'maxOccurs') == u'0':
        card = u'prohibited'
    return {u'kind': kind, u'pset': pset, u'name': nm, u'value': _cr_value(_cr_kid(f, u'value')), u'card': card}


def cr_ids_ok(text, cond):
    """参数值文字是否满足 IDS 取值条件。"""
    if cond is None:
        return True
    s = u'' if text is None else (u'%s' % text).strip()
    if u'eq' in cond:
        low = s.lower()
        if not any(low == (u'%s' % e).strip().lower() or _cr_num_eq(s, e) for e in cond[u'eq']):
            return False
    if u'pattern' in cond and not _cr_re.match(u'^(?:' + cond[u'pattern'] + u')$', s):
        return False
    for k in (u'length', u'minLength', u'maxLength'):
        if k in cond:
            n = len(s)
            if (k == u'length' and n != cond[k]) or (k == u'minLength' and n < cond[k]) or (k == u'maxLength' and n > cond[k]):
                return False
    bounds = [k for k in (u'minInclusive', u'minExclusive', u'maxInclusive', u'maxExclusive') if k in cond]
    if bounds:
        x = cr_num(s)
        if x is None:
            return False
        if u'minInclusive' in cond and x < cond[u'minInclusive'] - 1e-9:
            return False
        if u'minExclusive' in cond and x <= cond[u'minExclusive']:
            return False
        if u'maxInclusive' in cond and x > cond[u'maxInclusive'] + 1e-9:
            return False
        if u'maxExclusive' in cond and x >= cond[u'maxExclusive']:
            return False
    return True


def cr_num(s):
    m = _cr_re.search(u'-?\\d+(?:\\.\\d+)?', u'%s' % (s or u''))
    return float(m.group(0)) if m else None


def _cr_num_eq(a, b):
    x, y = cr_num(a), cr_num(b)
    if x is None or y is None:
        return False
    sa = _cr_re.sub(u'-?\\d+(?:\\.\\d+)?', u'', u'%s' % a).strip().lower()
    sb = _cr_re.sub(u'-?\\d+(?:\\.\\d+)?', u'', u'%s' % b).strip().lower()
    return abs(x - y) < 1e-9 and sa == sb


def cr_cond_text(cond):
    if cond is None:
        return u'有值'
    parts = []
    if u'eq' in cond:
        parts.append(u'= ' + u' 或 '.join(cond[u'eq']))
    for k, sym in ((u'minInclusive', u'≥'), (u'minExclusive', u'>'), (u'maxInclusive', u'≤'), (u'maxExclusive', u'<')):
        if k in cond:
            parts.append(sym + (u'%g' % cond[k]))
    if u'pattern' in cond:
        parts.append(u'格式 ' + cond[u'pattern'])
    for k, t in ((u'length', u'长度='), (u'minLength', u'长度≥'), (u'maxLength', u'长度≤')):
        if k in cond:
            parts.append(t + u'%d' % cond[k])
    return u'，'.join(parts)


def cr_ids_eval(facet, found, value):
    """单个构件对单条要求：返回 None（通过）或 (实测文字, 要求文字, 说明)。found=参数是否存在。"""
    nm = facet[u'name'] + (u'（%s）' % facet[u'pset'] if facet[u'pset'] else u'')
    if facet[u'card'] == u'prohibited':
        if found and cr_ids_ok(value, facet[u'value']):
            return (u'%s' % value, u'不应有 ' + nm, u'不允许出现的参数/取值')
        return None
    if not found or value in (None, u''):
        if facet[u'card'] == u'optional':
            return None
        return (u'缺 ' + nm, nm + u' ' + cr_cond_text(facet[u'value']), u'缺参数或为空')
    if not cr_ids_ok(value, facet[u'value']):
        return (u'%s' % value, nm + u' ' + cr_cond_text(facet[u'value']), u'取值不符合')
    return None


# ------------------------------------------------------------------ IFC GUID / BCF
_CR_B64 = u'0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$'


def cr_ifc_guid(hex32):
    """32 位十六进制 GUID（不带横线，Guid.ToString('N')）→ 22 位 IFC GlobalId（和 Revit IFC 导出一致）。"""
    n = int((u'%s' % hex32).replace(u'-', u''), 16)
    out = []
    for i in range(22):
        bits = 2 if i == 0 else 6
        shift = 6 * (21 - i)
        out.append(_CR_B64[(n >> shift) & ((1 << bits) - 1)])
    return u''.join(out)


def cr_ifc_guid_expand(g):
    n = 0
    for ch in g:
        n = n * 64 + _CR_B64.index(ch)
    return u'%032x' % n


def _cr_x(s):
    return (u'%s' % s).replace(u'&', u'&amp;').replace(u'<', u'&lt;').replace(u'>', u'&gt;').replace(u'"', u'&quot;')


def _cr_xyz(tag, p):
    return u'<%s><X>%.4f</X><Y>%.4f</Y><Z>%.4f</Z></%s>' % (tag, p[0], p[1], p[2], tag)


def cr_bcf_topic_xml(t, author, date_iso):
    labels = u''.join(u'<Labels>%s</Labels>' % _cr_x(l) for l in t.get(u'labels', []))
    return (u'<?xml version="1.0" encoding="UTF-8"?>\n<Markup>'
            u'<Topic Guid="%s" TopicType="Issue" TopicStatus="Open">%s<Title>%s</Title><Priority>%s</Priority>'
            u'<CreationDate>%s</CreationDate><CreationAuthor>%s</CreationAuthor><Description>%s</Description></Topic>'
            u'<Viewpoints Guid="%s"><Viewpoint>viewpoint.bcfv</Viewpoint></Viewpoints></Markup>') % (
        t[u'guid'], labels, _cr_x(t[u'title']), _cr_x(t.get(u'priority', u'Normal')), date_iso, _cr_x(author),
        _cr_x(t.get(u'desc', u'')), t[u'vp_guid'])


def cr_bcf_viewpoint_xml(t):
    comps = u''.join(u'<Component IfcGuid="%s" OriginatingSystem="Revit" AuthoringToolId="%s"/>' % (g, _cr_x(rid))
                     for g, rid in t.get(u'components', []))
    cam = u''
    if t.get(u'camera'):
        eye, d, up = t[u'camera']
        cam = (u'<PerspectiveCamera>%s%s%s<FieldOfView>60</FieldOfView></PerspectiveCamera>' % (
            _cr_xyz(u'CameraViewPoint', eye), _cr_xyz(u'CameraDirection', d), _cr_xyz(u'CameraUpVector', up)))
    return (u'<?xml version="1.0" encoding="UTF-8"?>\n<VisualizationInfo Guid="%s"><Components>'
            u'<Selection>%s</Selection><Visibility DefaultVisibility="true"/></Components>%s</VisualizationInfo>') % (
        t[u'vp_guid'], comps, cam)


def cr_bcf_camera(lo, hi):
    """按构件包围盒（米）给一个斜上方 45° 看过去的透视相机：(视点, 方向, 上向量)。"""
    c = [(lo[i] + hi[i]) / 2.0 for i in range(3)]
    r = max(1.5, max(hi[i] - lo[i] for i in range(3)) * 1.5)
    eye = (c[0] - r, c[1] - r, c[2] + r)
    d = (1.0, 1.0, -1.0)
    n = (3.0) ** 0.5
    d = (d[0] / n, d[1] / n, d[2] / n)
    up = (0.408248, 0.408248, 0.816497)
    return eye, d, up


def cr_bcf_write(path, topics, author=u'天河落', date_iso=u'2026-01-01T00:00:00Z', project=u''):
    """写 BCF 2.1（.bcfzip）。topics: [{title, desc, labels[], priority, components[(IfcGuid, RevitId)], camera}]。
    每个 topic 自动补 guid / vp_guid。返回写入的问题数。"""
    z = _cr_zip.ZipFile(path, 'w', _cr_zip.ZIP_DEFLATED)
    try:
        z.writestr(u'bcf.version', (u'<?xml version="1.0" encoding="UTF-8"?>\n<Version VersionId="2.1">'
                                    u'<DetailedVersion>2.1</DetailedVersion></Version>').encode('utf-8'))
        pg = u'%s' % _cr_uuid.uuid4()
        z.writestr(u'project.bcfp', (u'<?xml version="1.0" encoding="UTF-8"?>\n<ProjectExtension><Project ProjectId="%s">'
                                     u'<Name>%s</Name></Project><ExtensionSchema></ExtensionSchema></ProjectExtension>' % (
                                         pg, _cr_x(project))).encode('utf-8'))
        for t in topics:
            t.setdefault(u'guid', u'%s' % _cr_uuid.uuid4())
            t.setdefault(u'vp_guid', u'%s' % _cr_uuid.uuid4())
            z.writestr(t[u'guid'] + u'/markup.bcf', cr_bcf_topic_xml(t, author, date_iso).encode('utf-8'))
            z.writestr(t[u'guid'] + u'/viewpoint.bcfv', cr_bcf_viewpoint_xml(t).encode('utf-8'))
    finally:
        z.close()
    return len(topics)


def cr_rows_to_topics(rows, max_topics=500):
    """校核结果 → BCF 问题：同一规则同一构件一条；只导违规和缺数据（提示类不导）。"""
    topics = []
    for r in rows:
        if r[u'level'] == u'hint':
            continue
        comps = [(r[u'guid'], u'%s' % r[u'eid'])] if r.get(u'guid') else []
        topics.append({u'title': (u'[%s] %s' % (r[u'rule'], r[u'label']))[:120],
                       u'desc': u'%s\n实测：%s\n要求：%s\n条文：%s\nRevit 构件 ID：%s\n%s' % (
                           r[u'text'], r[u'measured'], r[u'required'], r[u'clause'], r[u'eid'], CR_DISCLAIMER),
                       u'labels': [r[u'rule'], CR_LEVELS.get(r[u'level'], r[u'level'])],
                       u'priority': u'High' if r[u'level'] == u'error' else u'Normal',
                       u'components': comps, u'camera': r.get(u'camera')})
        if len(topics) >= max_topics:
            break
    return topics


# ------------------------------------------------------------------ 体检打分 / HTML
# (指标键, 中文名, 每个扣几分, 本项最多扣几分)
CR_HEALTH_WEIGHTS = [
    (u'code_error', u'规范校核违规', 1.0, 25),
    (u'code_data', u'规范校核缺数据', 0.2, 5),
    (u'warnings', u'Revit 警告', 0.05, 15),
    (u'unplaced_rooms', u'未放置的房间', 0.5, 5),
    (u'unenclosed_rooms', u'未闭合的房间', 1.0, 10),
    (u'inplace_families', u'内建族', 0.5, 8),
    (u'cad_imports', u'导入（非链接）的 CAD', 2.0, 10),
    (u'unused_views_pct', u'未上图纸的视图占比 %', 0.1, 5),
    (u'file_mb_over', u'文件超过 300MB 的部分（MB）', 0.02, 7),
    (u'unloaded_links', u'未加载的链接', 2.0, 10),
]


def cr_health_score(metrics):
    """返回 (分数 0–100, [(中文名, 数值, 扣分)])。"""
    total, ded = 100.0, []
    for key, label, per, cap in CR_HEALTH_WEIGHTS:
        v = metrics.get(key) or 0
        d = min(cap, v * per)
        ded.append((label, v, round(d, 1)))
        total -= d
    return max(0, int(round(total))), ded


def cr_grade(score):
    if score >= 90:
        return u'优', u'#10B981'
    if score >= 75:
        return u'良', u'#06B6D4'
    if score >= 60:
        return u'中', u'#F59E0B'
    return u'差', u'#EF4444'


def _cr_h(s):
    return (u'%s' % s).replace(u'&', u'&amp;').replace(u'<', u'&lt;').replace(u'>', u'&gt;').replace(u'"', u'&quot;').replace(u"'", u'&#39;')


def _cr_bars(items, color):
    """[(名, 数)] → 横条 SVG。"""
    if not items:
        return u'<p class="muted">无</p>'
    mx = max(v for _n, v in items) or 1
    h = 26 * len(items) + 6
    out = [u'<svg viewBox="0 0 640 %d" width="100%%" role="img">' % h]
    for i, (n, v) in enumerate(items):
        y = 6 + i * 26
        w = 380.0 * v / mx
        out.append(u'<text x="170" y="%d" text-anchor="end" class="lab">%s</text>' % (y + 15, _cr_h(n)[:22]))
        out.append(u'<rect x="180" y="%d" width="%.1f" height="18" rx="3" fill="%s"/>' % (y, max(w, 1.5), color))
        out.append(u'<text x="%.1f" y="%d" class="num">%s</text>' % (186 + w, y + 14, _cr_h(v)))
    out.append(u'</svg>')
    return u''.join(out)


def cr_html_report(title, meta, score, deductions, cat_stats, rows, rule_counts=None):
    """自包含 HTML 体检仪表盘（无外部依赖，离线可开）。meta: [(名, 值)]；cat_stats: [(类别, 数量)]。"""
    grade, color = cr_grade(score)
    css = (u'body{font-family:"Microsoft YaHei UI",system-ui,sans-serif;margin:0;background:#f6f7f9;color:#1f2937}'
           u'header{background:#111827;color:#fff;padding:20px 28px}h1{margin:0;font-size:22px}'
           u'.wrap{padding:20px 28px;display:grid;gap:18px;grid-template-columns:repeat(auto-fit,minmax(320px,1fr))}'
           u'.card{background:#fff;border-radius:10px;padding:16px 18px;box-shadow:0 1px 3px rgba(0,0,0,.08)}'
           u'.card h2{font-size:15px;margin:0 0 10px}.wide{grid-column:1/-1}.muted{color:#6b7280;font-size:13px}'
           u'.score{font-size:56px;font-weight:700}.lab{font-size:12px;fill:#374151}.num{font-size:12px;fill:#111827}'
           u'table{border-collapse:collapse;width:100%;font-size:13px}th,td{border-bottom:1px solid #e5e7eb;padding:6px 8px;text-align:left;vertical-align:top}'
           u'th{background:#f3f4f6}.lv-error{color:#b91c1c;font-weight:600}.lv-data{color:#b45309}.lv-hint{color:#2563eb}'
           u'.warn{background:#fffbeb;border:1px solid #fcd34d;border-radius:8px;padding:10px 14px;font-size:13px}')
    p = [u'<!DOCTYPE html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">',
         u'<title>%s</title><style>%s</style></head><body>' % (_cr_h(title), css),
         u'<header><h1>%s</h1><div class="muted" style="color:#9ca3af">%s</div></header><div class="wrap">' % (
             _cr_h(title), u' · '.join(u'%s：%s' % (_cr_h(a), _cr_h(b)) for a, b in meta))]
    p.append(u'<div class="card"><h2>模型体检分</h2><div class="score" style="color:%s">%d <span style="font-size:24px">%s</span></div>'
             u'<div class="muted">100 分起扣，每项有上限；分数只反映模型整洁度和自动可查的问题，不代表设计合规。</div></div>' % (color, score, grade))
    p.append(u'<div class="card"><h2>扣分明细</h2><table><tr><th>项目</th><th>数量</th><th>扣分</th></tr>%s</table></div>' % u''.join(
        u'<tr><td>%s</td><td>%s</td><td>%s</td></tr>' % (_cr_h(n), _cr_h(v), _cr_h(d)) for n, v, d in deductions))
    p.append(u'<div class="card"><h2>构件统计（前 15 类）</h2>%s</div>' % _cr_bars(cat_stats[:15], u'#06B6D4'))
    if rule_counts:
        p.append(u'<div class="card"><h2>问题按规则</h2>%s</div>' % _cr_bars(rule_counts[:15], u'#EF4444'))
    p.append(u'<div class="card wide"><div class="warn">%s</div></div>' % _cr_h(CR_DISCLAIMER))
    trs = u''.join(u'<tr><td class="lv-%s">%s</td><td>%s</td><td>%s</td><td>%s</td><td>%s</td><td>%s</td><td>%s</td><td>%s</td></tr>' % (
        r[u'level'], _cr_h(CR_LEVELS.get(r[u'level'], r[u'level'])), _cr_h(r[u'rule']), _cr_h(r[u'eid']), _cr_h(r.get(u'guid', u'')),
        _cr_h(r[u'label']), _cr_h(r[u'measured']), _cr_h(r[u'required']), _cr_h(r[u'clause'])) for r in rows[:3000])
    p.append(u'<div class="card wide"><h2>问题清单（%d 条）</h2><p class="muted">Revit 里用「规范条文校核」点一行即可定位；'
             u'其他软件按 IFC GUID 定位，或导入同批导出的 BCF 文件。</p><table><tr><th>级别</th><th>规则</th><th>Revit ID</th><th>IFC GUID</th>'
             u'<th>构件</th><th>实测值</th><th>规范阈值</th><th>条文</th></tr>%s</table></div>' % (len(rows), trs))
    p.append(u'</div></body></html>')
    return u''.join(p)


def cr_json_dump(rows, meta):
    """给外部系统（看板、数据库、AI 问答）用的机器可读结果。"""
    return _cr_json.dumps({u'meta': dict(meta), u'disclaimer': CR_DISCLAIMER,
                           u'issues': [dict((k, v) for k, v in r.items() if k != u'camera') for r in rows]},
                          ensure_ascii=False, indent=2)
