# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "一键框选\n提量表格"
__author__ = "KAIFA"
__doc__ = ("打开就统计当前视图、整个项目或选中的构件，按标签页给出表格，双击一行在模型里选中，看完可导出 Excel（xlsx）：\n"
           "结构：混凝土体积（m³）、钢材重量（t，按材料密度算）、钢筋按直径汇总（根数、总长、重量）；\n"
           "小市政：井按系列、族类型、深度档汇总并附逐口明细（含每口井的体积），另有井深统计和深井清单，排管和导管按族类型汇总根数、长度、孔数、孔·米，松木桩根数和垫层块数、体积。\n"
           "「设置」里可以自选统计范围（哪些类别算、哪些不算，还能加管道、风管等其他类别）、添加自定义统计字段（按参数分组或求和），并列出本项目还有哪些构件没统计。\n"
           "也可以在 Revit 里生成明细表（之后模型改了自动更新）。只读，不改模型（生成明细表除外）。")

import re
import json
import math
import io
import os
import time
import traceback
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from Autodesk.Revit import DB
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System.Windows.Forms as WF
import System.Drawing as SD
from Autodesk.Revit.UI.Selection import ISelectionFilter

doc = revit.doc
uidoc = revit.uidoc

TITLE = u"一键框选提量表格"
FT3_TO_M3 = 0.3048 ** 3
FT_TO_M = 0.3048
FT_TO_MM = 304.8
STEEL_DENSITY = 7850.0      # kg/m³，钢筋统一用这个密度
STEEL_MIN_DENSITY = 6000.0  # 材料密度达到这个值，按钢材算
OUT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools")

QTO_BICS = [
    DB.BuiltInCategory.OST_StructuralColumns,
    DB.BuiltInCategory.OST_StructuralFraming,
    DB.BuiltInCategory.OST_Walls,
    DB.BuiltInCategory.OST_StructuralFoundation,
    DB.BuiltInCategory.OST_Floors,
    DB.BuiltInCategory.OST_Rebar,
    DB.BuiltInCategory.OST_GenericModel,      # 只认井（有井号的）
    DB.BuiltInCategory.OST_Conduit,
]
QTO_CAT_IDS = set(int(b) for b in QTO_BICS)

# 明细表：(表名, 类别, 字段候选名)。字段名按 Revit 里显示的名字匹配，中英文都试。
LEVEL_FIELD = [u'标高', u'基准标高', u'基准约束', u'Level', u'Base Level', u'Base Constraint']
SCHEDULE_SPECS = [
    (u'KAIFA-钢筋明细表', DB.BuiltInCategory.OST_Rebar, [
        [u'钢筋直径', u'Bar Diameter'],
        [u'总钢筋长度', u'Total Bar Length', u'Total Length'],
        [u'数量', u'数量(按钢筋集)', u'Quantity'],
    ]),
    (u'KAIFA-结构柱明细表', DB.BuiltInCategory.OST_StructuralColumns, [
        [u'底部标高', u'Base Level'], [u'类型', u'Type Name'], [u'体积', u'Volume'],
    ]),
    (u'KAIFA-结构框架明细表', DB.BuiltInCategory.OST_StructuralFraming, [
        LEVEL_FIELD, [u'类型', u'Type Name'], [u'体积', u'Volume'],
    ]),
    (u'KAIFA-墙体混凝土明细表', DB.BuiltInCategory.OST_Walls, [
        [u'类型', u'Type Name'], [u'体积', u'Volume'],
    ]),
    (u'KAIFA-结构基础明细表', DB.BuiltInCategory.OST_StructuralFoundation, [
        LEVEL_FIELD, [u'类型', u'Type Name'], [u'体积', u'Volume'],
    ]),
    (u'KAIFA-楼板明细表', DB.BuiltInCategory.OST_Floors, [
        LEVEL_FIELD, [u'类型', u'Type Name'], [u'体积', u'Volume'],
    ]),
]


# @include _shared/form_fit.py
# @include _shared/look.py
# @include _shared/well_config.py
# @include _shared/xlsx_lite.py
# @include _shared/compat.py
# @include _shared/compat2020.py
WCFG = wcfg_load()
DEPTH_SET = os.path.join(OUT_DIR, u'井深统计设置.json')
DEPTH_DEFAULTS = {
    u'说明': u'params：井深参数名，按顺序找第一个有值的（第一项没有时先用 偏移−井底标高）；deep_m：深井阈值（米）。',
    u'params': [u'井内深度', u'井底深度', u'井深', u'总深度', u'主体净深度', u'深度', u'井整体高度', u'井底深'],
    u'deep_m': 4.0,
}


def _depth_cfg():
    s = dict(DEPTH_DEFAULTS)
    try:
        if os.path.exists(DEPTH_SET):
            with io.open(DEPTH_SET, 'r', encoding='utf-8-sig') as f:
                s.update(json.load(f))
    except Exception:
        pass
    return s


DEPTH_CFG = _depth_cfg()

# ---- 统计范围与自定义字段（在「设置」窗口里改，存在 提量设置.json）
QTO_SET = os.path.join(OUT_DIR, u'提量设置.json')
# (键, 显示名, 所在类别)。排管/雨水沟在结构框架里、松木桩/垫层在结构基础里，各自单独开关。
GROUPS = [
    ('col', u'结构柱', 'OST_StructuralColumns'),
    ('frame', u'结构框架（梁）', 'OST_StructuralFraming'),
    ('wall', u'墙', 'OST_Walls'),
    ('found', u'结构基础', 'OST_StructuralFoundation'),
    ('floor', u'楼板', 'OST_Floors'),
    ('rebar', u'钢筋', 'OST_Rebar'),
    ('well', u'井', 'OST_GenericModel'),
    ('bank', u'排管 / 雨水沟', 'OST_StructuralFraming'),
    ('conduit', u'导管', 'OST_Conduit'),
    ('pile', u'松木桩', 'OST_StructuralFoundation'),
    ('pad', u'垫层', 'OST_StructuralFoundation'),
]
GROUP_LABEL = dict((k, l) for k, l, b in GROUPS)
FIELD_MODES = [(u'group', u'分组'), (u'sum', u'求和')]
QTO_DEFAULTS = {
    u'说明': (u'scope：各统计范围开关（true 统计）；extra_cats：另外要统计的类别（BuiltInCategory 名，进「其他构件」表）；'
            u'fields：自定义字段 [{"name": 参数名, "mode": "group" 分组 / "sum" 求和}]；'
            u'well_vol_params：井体积参数名，按顺序找第一个有值的，都没有就按模型实体体积算；'
            u'well_off：不统计的井系列（如「Y- 雨水井」「污水井」）；tables_hidden：结果窗口里不显示的表。'),
    u'scope': dict((k, True) for k, l, b in GROUPS),
    u'extra_cats': ['OST_PipeCurves'],
    u'fields': [],
    u'well_vol_params': [u'井体积', u'体积'],
    u'well_off': [],
    u'tables_hidden': [u'钢材', u'井汇总', u'井深统计', u'深井', u'桩与垫层', u'已排除'],
}
# 表的排列顺序；常用的五张（井明细、排管导管、管道、钢筋、混凝土）默认显示，其余在设置里勾选显示
TABLE_ORDER = [u'井明细', u'排管导管', u'管道', u'钢筋', u'混凝土', u'钢材', u'井汇总', u'井深统计', u'深井', u'桩与垫层', u'已排除']
DEFAULT_OTHER_TABLES = [u'管道']
QCFG = {}
SCOPE_VIEW, SCOPE_ALL, SCOPE_SEL = u'当前视图', u'整个项目', u'选中的构件'
# 这些类别不是实体构件（线、组、链接、系统、基点等），不列进「未统计」
_NOISE_CATS = set(['OST_Lines', 'OST_SketchLines', 'OST_IOSModelGroups', 'OST_RvtLinks', 'OST_Cameras',
                   'OST_ProjectBasePoint', 'OST_SharedBasePoint', 'OST_IOSSketchGrid', 'OST_Viewers', 'OST_Matchline',
                   'OST_PointClouds', 'OST_Coordination_Model', 'OST_VolumeOfInterest', 'OST_DuctSystem', 'OST_PipingSystem',
                   'OST_ElectricalCircuit', 'OST_SwitchSystem', 'OST_ElectricalInternalCircuits', 'OST_CenterLines',
                   'OST_AnalyticalNodes', 'OST_LinksAnalytical', 'OST_GbXMLFaces', 'OST_MassFloor', 'OST_DSR_CenterlineTickMarkStyleId',
                   'OST_RoomSeparationLines', 'OST_AreaSchemeLines', 'OST_MEPSpaceSeparationLines', 'OST_SiteProperty',
                   'OST_SitePropertyLineSegment', 'OST_AnalysisDisplayStyle', 'OST_ReferencePoints', 'OST_Assemblies',
                   'OST_Sheets', 'OST_SheetCollections', 'OST_Materials', 'OST_DetailComponents', 'OST_ConduitRun',
                   'OST_PipeSegments', 'OST_HVAC_Zones', 'OST_MEPSpaces', 'OST_Rooms', 'OST_Areas', 'OST_PipeSchedules',
                   'OST_DuctSchedules', 'OST_PipeMaterials', 'OST_ElectricalLoadClassifications', 'OST_Zones',
                   'OST_ProjectInformation', 'OST_StructuralFramingSystem'])


def _qcfg_load():
    """读 提量设置.json（缺的项用默认），结果放进 QCFG。"""
    s, d = json.loads(json.dumps(QTO_DEFAULTS)), {}
    try:
        if os.path.exists(QTO_SET):
            with io.open(QTO_SET, 'r', encoding='utf-8-sig') as f:
                d = json.load(f)
            s[u'scope'].update(d.get(u'scope') or {})
            for k in (u'extra_cats', u'fields', u'well_vol_params', u'well_off', u'tables_hidden'):
                if isinstance(d.get(k), list):
                    s[k] = d[k]
    except Exception:
        pass
    s[u'last_scope'] = d.get(u'last_scope') if d.get(u'last_scope') in (SCOPE_VIEW, SCOPE_ALL) else SCOPE_VIEW
    s[u'fields'] = [x for x in s[u'fields'] if isinstance(x, dict) and _u(x.get(u'name')).strip()]
    QCFG.clear()
    QCFG.update(s)
    return QCFG


def _qcfg_save(cfg):
    if not os.path.isdir(OUT_DIR):
        os.makedirs(OUT_DIR)
    out = dict(QTO_DEFAULTS)
    out[u'last_scope'] = QCFG.get(u'last_scope', SCOPE_VIEW)
    out.update(cfg)
    with io.open(QTO_SET, 'w', encoding='utf-8') as f:
        f.write(json.dumps(out, ensure_ascii=False, indent=2))
    _qcfg_load()


def _field_names(mode):
    """自定义字段里某种方式（group 分组 / sum 求和）的参数名，按设置里的顺序。"""
    return [_u(x[u'name']).strip() for x in QCFG.get(u'fields', []) if (x.get(u'mode') or u'group') == mode]
DEPTH_STEP = 500.0         # 井深度按 500 mm 一档汇总（预制井按档订货）
_HOLES = re.compile(u'(\\d+)\\s*孔')
PILE_KEYS = (u'松木桩', u'Φ75')
PAD_KEYS = (u'垫层',)
# 排管（含雨水沟）：族名以这些前缀开头，或名字里有「排管」「N孔」
BANK_PREFIXES = (u'TELCO', u'ELV', u'LV-', u'ELE-', u'雨水沟')


def _u(x):
    if x is None:
        return u''
    return x if isinstance(x, type(u'')) else u'%s' % x


_qcfg_load()


def _eid(x):
    """ElementId 的整数值；取不到返回 -1。"""
    if x is None:
        return -1
    try:
        return int(x.Value)
    except Exception:
        try:
            return int(x.IntegerValue)
        except Exception:
            return -1


def _mark(e):
    try:
        p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
        return (p.AsString() or u'').strip() if p is not None else u''
    except Exception:
        return u''


def _rain_label():
    """雨水井统一归到配置里的 Y 系列名（默认「Y- 雨水井」），没有 Y 系列就叫「雨水井」。"""
    for s in WCFG.get(u'series') or []:
        if s.get(u'prefix') == u'Y':
            return s.get(u'label') or u'雨水井'
    return u'雨水井'


def _well_label(e):
    """井的系列名；不是井返回 None。
    先看族名：族名含「雨水」的一律算雨水井（雨水井的编号五花八门：A1、BB24、QBJ-2、59、CF1-BB74，
    不能靠井号认，否则 A1/BB24 这类会被丢掉）；再看井号是否属于某个井系列（A-01、T-068…）；
    都不是但族名含「井」的（排水井、阀门井…）按族名归类，井号空的也算。"""
    try:
        if not isinstance(e, DB.FamilyInstance) or _eid(e.Category.Id) != int(DB.BuiltInCategory.OST_GenericModel):
            return None
        f = _ftname(e)[0]
        if u'雨水' in f:
            return _rain_label()
        sr = wcfg_series_of(_mark(e), WCFG, True)
        if sr is not None:
            return sr[u'label']
        if u'井' in f and u'图框' not in f:
            for k in (u'排水', u'阀门', u'检查', u'污水', u'化粪', u'消防', u'给水'):
                if k in f:
                    return k + u'井'
            return f
    except Exception:
        pass
    return None


def _is_well(e):
    return _well_label(e) is not None


def _ftname(e):
    try:
        s = e.Symbol
        return _u(s.FamilyName), _u(s.Name)
    except Exception:
        try:
            t = doc.GetElement(e.GetTypeId())
            return (_u(t.FamilyName) if t is not None else u''), (_u(t.Name) if t is not None else u'')
        except Exception:
            return u'', u''


def _is_bank(e):
    """排管（含雨水沟）：结构框架里族名像排管的；真正的梁仍按混凝土/钢材算。"""
    f, t = _ftname(e)
    fu = f.upper()
    if any(fu.startswith(k) for k in BANK_PREFIXES):
        return True
    return u'排管' in f or u'排管' in t or bool(_HOLES.search(f + u' ' + t))


def _pile_or_pad(e):
    """结构基础里的松木桩 / 垫层；其他返回 None。"""
    f, t = _ftname(e)
    txt = f + u' ' + t + u' ' + _u(e.Name)
    if any(k in txt for k in PILE_KEYS):
        return u'松木桩'
    if any(k in txt for k in PAD_KEYS):
        return u'垫层'
    return None


_CAT_CACHE = {}


def _cat_info(cat):
    """(是不是实体模型类别, BuiltInCategory 名)。"""
    cid = _eid(cat.Id)
    r = _CAT_CACHE.get(cid)
    if r is None:
        ok, name = False, u''
        try:
            b = thl_bic(cat)
            name = u'%s' % b if b is not None else u''
            ok = (cat.CategoryType == DB.CategoryType.Model and cat.Parent is None and name.startswith(u'OST_')
                  and name not in _NOISE_CATS)
        except Exception:
            pass
        r = (ok, name)
        _CAT_CACHE[cid] = r
    return r


def _is_solid_elem(e):
    """实体模型构件：有类别、类别是实体类别、不是只在某个视图里的（详图、注释）。"""
    try:
        return e is not None and e.Category is not None and not e.ViewSpecific and _cat_info(e.Category)[0]
    except Exception:
        return False


_SIMPLE_GROUPS = {'OST_StructuralColumns': 'col', 'OST_Walls': 'wall', 'OST_Floors': 'floor',
                  'OST_Rebar': 'rebar', 'OST_Conduit': 'conduit'}


def _group_of(e):
    """构件属于哪个统计范围：GROUPS 里的键；其他实体类别返回 'x:类别名'（不是井的常规模型是 'x:OST_GenericModel'）；
    不是实体构件返回 None。"""
    try:
        cat = e.Category
        if cat is None:
            return None
        ok, name = _cat_info(cat)
        if not ok:
            return None
        g = _SIMPLE_GROUPS.get(name)
        if g:
            return g
        if name == 'OST_GenericModel':
            lab = _well_label(e)
            return (u'well:' + lab) if lab else 'x:OST_GenericModel'
        if name == 'OST_StructuralFraming':
            return 'bank' if _is_bank(e) else 'frame'
        if name == 'OST_StructuralFoundation':
            k = _pile_or_pad(e)
            return 'pile' if k == u'松木桩' else ('pad' if k == u'垫层' else 'found')
        return 'x:' + name
    except Exception:
        return None


def _counted(g):
    """这个统计范围在设置里开着没有。"""
    if not g:
        return False
    if g.startswith('x:'):
        return g[2:] in (QCFG.get(u'extra_cats') or [])
    if g.startswith(u'well:'):                  # 井按系列单独开关（如不统计雨水井、污水井）
        return bool((QCFG.get(u'scope') or {}).get('well', True)) and g[5:] not in (QCFG.get(u'well_off') or [])
    return bool((QCFG.get(u'scope') or {}).get(g, True))


def _group_label(g, cat_name=u''):
    if g in GROUP_LABEL:
        return GROUP_LABEL[g]
    if g == 'x:OST_GenericModel':
        return u'常规模型（不是井的）'
    if g == 'x:OST_PipeCurves':
        return u'管道'
    if g.startswith(u'well:'):
        return u'井 · ' + g[5:]
    return cat_name or g[2:]


def _is_qto(e):
    return _counted(_group_of(e))


def _census(elems):
    """按统计范围数构件：{范围键: [数量, 显示名]}（统计的和没统计的都数）。"""
    out = {}
    for e in elems:
        g = _group_of(e)
        if g is None:
            continue
        a = out.get(g)
        if a is None:
            try:
                cn = _u(e.Category.Name)
            except Exception:
                cn = u''
            a = out[g] = [0, _group_label(g, cn)]
        a[0] += 1
    return out


def _uncounted(census):
    """没统计的范围：[(显示名, 数量, 键)]，数量多的在前。"""
    return sorted([(v[1], v[0], g) for g, v in census.items() if not _counted(g)], key=lambda x: (-x[1], x[0]))


class _ModelFilter(ISelectionFilter):
    """框选时实体构件都能选上（不统计的也选上，好在结果里告诉用户哪些没统计）。"""
    def AllowElement(self, e):
        return _is_solid_elem(e)

    def AllowReference(self, r, p):
        return False


def _param(e, name):
    """按名字找参数：实例参数优先，没有值再找类型参数。"""
    p = e.LookupParameter(name)
    if p is not None and p.HasValue:
        return p
    try:
        t = doc.GetElement(e.GetTypeId())
        q = t.LookupParameter(name) if t is not None else None
        if q is not None and (q.HasValue or p is None):
            return q
    except Exception:
        pass
    return p


_SPEC_K = (('length', FT_TO_M), ('area', FT_TO_M * FT_TO_M), ('volume', FT3_TO_M3))


def _fv_num(e, name):
    """自定义求和字段的数值：长度换成 m、面积 m²、体积 m³，其他数字原样；文字里取第一个数。取不到返回 None。"""
    p = _param(e, name)
    if p is None or not p.HasValue:
        return None
    try:
        st = p.StorageType
        if st == DB.StorageType.Double:
            v = p.AsDouble()
            sp = thl_spec_name(p.Definition).lower()
            for k, f in _SPEC_K:
                if k in sp:
                    return v * f
            return v
        if st == DB.StorageType.Integer:
            return float(p.AsInteger())
        if st == DB.StorageType.String:
            m = re.search(u'-?\\d+(\\.\\d+)?', p.AsString() or u'')
            return float(m.group(0)) if m else None
    except Exception:
        return None
    return None


def _fv_text(e, name):
    """自定义分组字段的文字（和 Revit 属性栏里显示的一样）。"""
    p = _param(e, name)
    if p is None:
        return u'(无此参数)'
    if not p.HasValue:
        return u'(空)'
    try:
        s = p.AsValueString()
        if not s:
            st = p.StorageType
            if st == DB.StorageType.String:
                s = p.AsString()
            elif st == DB.StorageType.ElementId:
                x = doc.GetElement(p.AsElementId())
                s = _u(x.Name) if x is not None else u''
            elif st == DB.StorageType.Integer:
                s = u'%d' % p.AsInteger()
            elif st == DB.StorageType.Double:
                s = u'%g' % p.AsDouble()
        return _u(s).strip() or u'(空)'
    except Exception:
        return u'(空)'


def _custom(e):
    """(分组字段的值元组, 求和字段的值列表)。"""
    return (tuple(_fv_text(e, n) for n in _field_names(u'group')),
            [_fv_num(e, n) for n in _field_names(u'sum')])


def _add_sums(row, i, sums):
    """把求和字段累加到 row[i:]。"""
    for j, v in enumerate(sums):
        if v is not None:
            row[i + j] += v


def _num_mm(p):
    """参数值换成 mm（长度）或原数；取不到返回 None。"""
    if p is None or not p.HasValue:
        return None
    try:
        if p.StorageType == DB.StorageType.Double:
            v = p.AsDouble()
            try:
                if thl2_is_length(p):
                    return v * FT_TO_MM
            except Exception:
                pass
            return v
        if p.StorageType == DB.StorageType.Integer:
            return float(p.AsInteger())
    except Exception:
        return None
    return None


def _depth_mm(e):
    """井深（mm）：按设置里的参数名顺序找（实例参数优先，其次类型参数）；第一个名字（默认「井内深度」）没有时，
    先用 偏移 − 井底标高，再试后面的名字。"""
    names = [n for n in DEPTH_CFG.get(u'params', []) if n]
    t = doc.GetElement(e.GetTypeId())

    def _by(n):
        v = _num_mm(e.LookupParameter(n))
        if v is None and t is not None:
            v = _num_mm(t.LookupParameter(n))
        return v if (v is not None and v > 0) else None
    if names:
        v = _by(names[0])
        if v is not None:
            return v
    b = e.LookupParameter(u'井底标高')
    o = e.get_Parameter(DB.BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)
    if b is not None and b.HasValue and o is not None and o.HasValue:
        return (o.AsDouble() - b.AsDouble()) * FT_TO_MM
    for n in names[1:]:
        v = _by(n)
        if v is not None:
            return v
    return None


def _length_m(e):
    try:
        loc = e.Location
        if isinstance(loc, DB.LocationCurve):
            return loc.Curve.Length * FT_TO_M
    except Exception:
        pass
    try:
        p = e.get_Parameter(DB.BuiltInParameter.CURVE_ELEM_LENGTH)
        if p is not None and p.HasValue:
            return p.AsDouble() * FT_TO_M
    except Exception:
        pass
    return 0.0


def _level_name(e):
    """楼层（标高）名。钢筋取所在主体的标高；没有标高的记为「(无标高)」。"""
    try:
        if e.Category is not None and _eid(e.Category.Id) == int(DB.BuiltInCategory.OST_Rebar):
            host = doc.GetElement(e.GetHostId())
            if host is not None:
                e = host
        lid = e.LevelId
        if _eid(lid) > 0:
            lvl = doc.GetElement(lid)
            if lvl is not None:
                return _u(lvl.Name)
    except Exception:
        pass
    return u'(无标高)'


def _type_name(e):
    try:
        t = doc.GetElement(e.GetTypeId())
        if t is not None:
            return _u(t.Name)
    except Exception:
        pass
    return _u(e.Name)


def _solid_ft3(geom, depth=0):
    """几何里所有实体的体积（ft³），嵌套族的几何也算进去。"""
    tot = 0.0
    if geom is None or depth > 6:
        return tot
    for g in geom:
        try:
            if isinstance(g, DB.Solid):
                if g.Volume > 0:
                    tot += g.Volume
            elif isinstance(g, DB.GeometryInstance):
                tot += _solid_ft3(g.GetInstanceGeometry(), depth + 1)
        except Exception:
            continue
    return tot


def _geom_m3(e):
    try:
        return _solid_ft3(e.get_Geometry(DB.Options())) * FT3_TO_M3
    except Exception:
        return 0.0


def _volume_m3(e):
    """构件体积（m³）。取不到返回 0。"""
    p = e.get_Parameter(DB.BuiltInParameter.HOST_VOLUME_COMPUTED)
    if p is None or not p.HasValue:
        p = e.LookupParameter(u'Volume')
    if p is not None and p.HasValue and p.AsDouble() > 0:
        return p.AsDouble() * FT3_TO_M3
    return _geom_m3(e)                          # 体积参数取不到（嵌套族等）：累加几何实体


# 管道、风管这类：体积只取参数，不读几何（几千根读几何太慢，管道的实体体积也没什么用）
_NO_GEOM_VOL = set(['x:OST_PipeCurves', 'x:OST_DuctCurves', 'x:OST_FlexPipeCurves', 'x:OST_FlexDuctCurves',
                    'x:OST_PipeFitting', 'x:OST_DuctFitting', 'x:OST_ConduitFitting', 'x:OST_CableTray', 'x:OST_CableTrayFitting'])


def _param_volume_m3(e):
    p = e.get_Parameter(DB.BuiltInParameter.HOST_VOLUME_COMPUTED)
    return p.AsDouble() * FT3_TO_M3 if (p is not None and p.HasValue) else 0.0


def _well_volume_m3(e):
    """井的体积（m³）：先按设置里的参数名找（实例优先，其次类型；体积类型的参数换算成 m³，纯数字按 m³），
    都没有就按模型实体算（井壁、底板等实心部分，不含井内空腔）。返回 (体积, 来源)。"""
    for n in (QCFG.get(u'well_vol_params') or []):
        n = _u(n).strip()
        if not n:
            continue
        p = _param(e, n)
        if p is None or not p.HasValue:
            continue
        try:
            if p.StorageType == DB.StorageType.Double:
                v = p.AsDouble()
                if u'volume' in thl_spec_name(p.Definition).lower():
                    v *= FT3_TO_M3
            else:
                v = _fv_num(e, n)
            if v is not None and v > 0:
                return v, u'参数「%s」' % n
        except Exception:
            continue
    v = _geom_m3(e)
    return (v, u'模型实体') if v > 0 else (None, u'')


def _density(e):
    """材料的密度（kg/m³）；取不到返回 None。"""
    try:
        mid = e.StructuralMaterialId
        if _eid(mid) < 0:
            return None
        mat = doc.GetElement(mid)
        if mat is None:
            return None
        pse = doc.GetElement(mat.StructuralAssetId)
        if pse is None:
            return None
        # Revit 返回的密度单位是 kg/ft³（混凝土约 68），这里统一换算成 kg/m³（约 2400）
        return float(pse.GetStructuralAsset().Density) / FT3_TO_M3
    except Exception:
        return None


def _material_name(e):
    try:
        mid = e.StructuralMaterialId
        if _eid(mid) >= 0:
            mat = doc.GetElement(mid)
            if mat is not None:
                return _u(mat.Name)
    except Exception:
        pass
    return u''


def _model_elems(col):
    """收集器里的全部实体构件（统计的、不统计的都要，用来列出哪些没统计）。"""
    bics = List[DB.BuiltInCategory]()
    for c in doc.Settings.Categories:
        try:
            ok, name = _cat_info(c)
            b = thl_bic_by_name(name) if ok else None
            if b is not None:
                bics.Add(b)
        except Exception:
            continue
    if bics.Count == 0:
        return []
    return [e for e in col.WherePasses(DB.ElementMulticategoryFilter(bics)).WhereElementIsNotElementType().ToElements()
            if _is_solid_elem(e)]


def _scope_elems(scope):
    """当前视图或整个项目里的全部实体构件。哪些算、哪些不算由设置决定（_is_qto）。"""
    return _model_elems(DB.FilteredElementCollector(doc, uidoc.ActiveView.Id) if scope == SCOPE_VIEW else DB.FilteredElementCollector(doc))


def _pick_elements():
    """去图上框选；按 Esc 返回 None。"""
    try:
        return list(uidoc.Selection.PickElementsByRectangle(_ModelFilter(), u'框选要统计的构件'))
    except Exception:
        return None


# ---- 要排除的楼板（场地里的道路、绿化、开挖范围、遮罩这类面层，不是结构混凝土）
EXCLUDE_FILE = os.path.join(OUT_DIR, u'提量排除规则.json')
EXCLUDE_DEFAULT = {
    u'说明': (u'floor_keywords：楼板类型名里含这些字就不算提量（道路、绿化、开挖范围、遮罩这类场地面层）；'
            u'skip_nonstructural：楼板的「结构」没勾选也不算（这个项目的场地面层都没勾结构）。'
            u'被排除的在窗口「已排除」标签页里列出来，并写明原因，不会悄悄消失。'),
    u'floor_keywords': [u'道路', u'绿化', u'开挖', u'挖掘', u'遮罩', u'临时', u'场地', u'回填', u'土方', u'草坪', u'路面'],
    u'skip_nonstructural': True,
}
_EXCL = {}


def _exclude_rules():
    if _EXCL:
        return _EXCL
    rules = dict(EXCLUDE_DEFAULT)
    try:
        if os.path.exists(EXCLUDE_FILE):
            with io.open(EXCLUDE_FILE, 'r', encoding='utf-8-sig') as f:
                d = json.load(f)
            rules[u'floor_keywords'] = d.get(u'floor_keywords', rules[u'floor_keywords'])
            rules[u'skip_nonstructural'] = bool(d.get(u'skip_nonstructural', True))
        else:
            if not os.path.isdir(OUT_DIR):
                os.makedirs(OUT_DIR)
            with io.open(EXCLUDE_FILE, 'w', encoding='utf-8') as f:
                f.write(json.dumps(EXCLUDE_DEFAULT, ensure_ascii=False, indent=2))
    except Exception:
        pass
    _EXCL.update(rules)
    return _EXCL


def _exclude_reason(e):
    """楼板是不是场地面层：是返回原因文字，否返回 None。只看楼板。"""
    try:
        if _eid(e.Category.Id) != int(DB.BuiltInCategory.OST_Floors):
            return None
        r = _exclude_rules()
        tn = _type_name(e)
        for k in r[u'floor_keywords']:
            if k and k in tn:
                return u'类型名含「%s」' % k
        if r[u'skip_nonstructural']:
            p = e.get_Parameter(DB.BuiltInParameter.FLOOR_PARAM_IS_STRUCTURAL)
            if p is not None and p.AsInteger() == 0:
                return u'非结构楼板（「结构」没勾选）'
    except Exception:
        pass
    return None


def _zrange_m(e):
    """构件的最低、最高标高（m，项目坐标）。取不到返回 (None, None)。"""
    bb = e.get_BoundingBox(None)
    if bb is None:
        return None, None
    return bb.Min.Z * FT_TO_M, bb.Max.Z * FT_TO_M


def _surface_m2(e):
    """构件表面积（m²，几何实体的全部面，可当模板面积的参考）。取不到返回 0。"""
    try:
        tot = 0.0
        for g in e.get_Geometry(DB.Options()):
            if isinstance(g, DB.Solid):
                tot += g.SurfaceArea
            elif isinstance(g, DB.GeometryInstance):
                for x in g.GetInstanceGeometry():
                    if isinstance(x, DB.Solid):
                        tot += x.SurfaceArea
        return tot * FT_TO_M * FT_TO_M
    except Exception:
        return 0.0


def _span_m(e):
    """线状构件（梁、墙）的长度；柱取高度；板返回 0。"""
    c = _eid(e.Category.Id)
    if c == int(DB.BuiltInCategory.OST_StructuralColumns):
        lo, hi = _zrange_m(e)
        return (hi - lo) if lo is not None else 0.0
    if c in (int(DB.BuiltInCategory.OST_StructuralFraming), int(DB.BuiltInCategory.OST_Walls)):
        return _length_m(e)
    return 0.0


def _merge_z(row, i, lo, hi):
    """row[i]、row[i+1] 存最低/最高标高。"""
    if lo is not None:
        row[i] = lo if row[i] is None else min(row[i], lo)
    if hi is not None:
        row[i + 1] = hi if row[i + 1] is None else max(row[i + 1], hi)


_WELL_LW = re.compile(u'(\\d+)\\s*\\(L\\)\\s*x\\s*(\\d+)\\s*\\(W\\)')
_WELL_LW2 = re.compile(u'(\\d{3,5})\\s*[xX×]\\s*(\\d{3,5})')      # 类型名「2300x2300」「2300x2300-4500」
_THICK = re.compile(u'(\\d+)\\s*mm\\s*厚')


def _well_elev_m(e):
    """井底标高、井盖面标高（m，项目坐标）。取不到的是 None。"""
    try:
        lv = doc.GetElement(e.LevelId)
        base = lv.Elevation if lv is not None else 0.0
    except Exception:
        base = 0.0
    b = e.LookupParameter(u'井底标高')
    o = e.get_Parameter(DB.BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM)
    bot = (base + b.AsDouble()) * FT_TO_M if (b is not None and b.HasValue and b.StorageType == DB.StorageType.Double) else None
    top = (base + o.AsDouble()) * FT_TO_M if (o is not None and o.HasValue) else None
    return bot, top


class _Rec(dict):
    """汇总表：顺便记下每一行是哪些构件，好双击选中。"""
    def __init__(self):
        dict.__init__(self)
        self.hit, self.ids = None, {}

    def setdefault(self, k, d=None):
        self.hit = k
        return dict.setdefault(self, k, d)


_PARTS = ('conc', 'steel', 'rebar', 'banks', 'piles', 'excluded', 'other')


def _new_res():
    res = dict((k, _Rec()) for k in _PARTS)
    res.update({'wells': [], 'skipped': 0, 'gf': _field_names(u'group'), 'sf': _field_names(u'sum')})
    return res


def _quantities_it(elems, res, census):
    """一边统计一边往 res 里加；每个构件 yield 一次，好让窗口不卡。census 同时数各范围有多少构件。"""
    for e in elems:
        g = _group_of(e)
        if g is not None:
            a = census.get(g)
            if a is None:
                a = census[g] = _census([e])[g]
            else:
                a[0] += 1
            if _counted(g):
                try:
                    _add_one(e, res, g)
                    for k in _PARTS:
                        t = res[k]
                        if t.hit is not None:
                            t.ids.setdefault(t.hit, []).append(thl_eid(e.Id))
                except Exception:
                    res['skipped'] += 1
                for k in _PARTS:
                    res[k].hit = None
        yield 1


def _quantities(elems):
    """汇总：混凝土（楼层、类别、类型、材质）、钢材（同上，含重量）、钢筋（楼层、直径），以及井、排管导管、桩垫层、
    被排除的楼板、设置里另加的类别（其他构件）。设置里关掉的范围跳过。"""
    res = _new_res()
    for _ in _quantities_it(elems, res, {}):
        pass
    return res


def _row_ids(res, title, i, row):
    """某张表第 i 行（没排序前）对应的构件编号；没有就是空的。"""
    k = _tkey(title)
    if k in (u'井明细', u'深井'):
        return [int(row[-1])]
    part = {u'混凝土': 'conc', u'钢材': 'steel', u'钢筋': 'rebar', u'排管导管': 'banks', u'桩与垫层': 'piles', u'已排除': 'excluded'}.get(k)
    if part:
        return res[part].ids.get(sorted(res[part])[i], [])
    if k == u'井汇总':
        return [w[5] for w in res['wells'] if (w[1], w[2], w[3], w[6] or u'', w[7] or u'') == tuple(row[:5])
                and (int(math.ceil((w[4] - 1e-6) / DEPTH_STEP) * DEPTH_STEP) if w[4] else u'未取到深度') == row[5]]
    if k == u'井深统计':
        return [w[5] for w in res['wells'] if w[1] == row[0] and (row[1] == u'（该系列全部）' or (w[2], w[3]) == (row[1], row[2]))]
    return res['other'].ids.get([x for x in sorted(res['other']) if x[0] == k][i], [])


def _add_one(e, res, g=None):
    """把一个构件的量累加进汇总表。g 是 _group_of(e)，不给就现算。"""
    if g is None:
        g = _group_of(e)
    if g == 'rebar':
        lvl = _level_name(e)
        t = doc.GetElement(e.GetTypeId())
        d_ft = thl2_bar_dia(t)
        dia = round(d_ft * FT_TO_MM, 1)
        bars = int(e.NumberOfBarPositions) if int(e.NumberOfBarPositions) > 0 else 1
        length_m = e.TotalLength * FT_TO_M
        r_m = d_ft * FT_TO_M / 2.0
        kg = length_m * math.pi * r_m * r_m * STEEL_DENSITY
        row = res['rebar'].setdefault((lvl, dia), [0, 0.0, 0.0])
        row[0] += bars
        row[1] += length_m
        row[2] += kg
        return
    if g and g.startswith(u'well:'):
        mk = _mark(e)
        f, t = _ftname(e)
        m = _WELL_LW.search(t) or _WELL_LW.search(f) or _WELL_LW2.search(t)
        bot, top = _well_elev_m(e)
        vol, vsrc = _well_volume_m3(e)
        gv, sv = _custom(e)
        # 0 井号 1 系列 2 族 3 类型 4 深度mm 5 ID 6 长 7 宽 8 井底 9 井盖面 10 体积m³ 11 体积来源 12 自定义分组值 13 自定义求和值
        res['wells'].append((mk, _well_label(e) or u'其他', f, t, _depth_mm(e), thl_eid(e.Id),
                             int(m.group(1)) if m else None, int(m.group(2)) if m else None, bot, top, vol, vsrc, gv, sv))
        return
    if g in ('conduit', 'bank'):
        f, t = _ftname(e)
        is_conduit = (g == 'conduit')
        cat = u'导管' if is_conduit else (u'雨水沟' if f.startswith(u'雨水沟') else u'排管')
        a = res['banks'].setdefault((cat, f, t), [0, 0.0, 0, 0.0, None, None])      # 根数 长度 孔数 体积 最低 最高
        a[0] += 1
        a[1] += _length_m(e)
        m = _HOLES.search(f + u' ' + t)
        if m:
            a[2] = int(m.group(1))
        if not is_conduit:
            a[3] += _volume_m3(e)
        lo, hi = _zrange_m(e)
        _merge_z(a, 4, lo, hi)
        return
    if g in ('pile', 'pad'):
        kind = u'松木桩' if g == 'pile' else u'垫层'
        f, t = _ftname(e)
        key = (f + u' / ' + t) if (f or t) else _u(e.Name)
        a = res['piles'].setdefault((kind, key), [0, 0.0, 0.0, None, None])          # 数量 体积 总长(桩) 最低 最高
        a[0] += 1
        lo, hi = _zrange_m(e)
        if kind == u'垫层':
            a[1] += _volume_m3(e)
        elif lo is not None:
            a[2] += hi - lo
        _merge_z(a, 3, lo, hi)
        return
    gv, sv = _custom(e)
    if g and g.startswith('x:'):                                # 设置里另加的类别
        f, t = _ftname(e)
        typ = (f + u' / ' + t) if (f and t) else (t or f or _type_name(e))
        if g == 'x:OST_PipeCurves':                         # 管道按管径分行
            dp = e.get_Parameter(DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM)
            if dp is not None and dp.HasValue:
                typ += u' / Φ%g' % round(dp.AsDouble() * FT_TO_MM, 1)
        a = res['other'].setdefault((_group_label(g, _u(e.Category.Name)), typ) + gv, [0, 0.0, 0.0, 0.0] + [0.0] * len(sv))
        a[0] += 1                                               # 数量 体积 长度 面积 求和字段…
        a[1] += _param_volume_m3(e) if g in _NO_GEOM_VOL else _volume_m3(e)
        a[2] += _length_m(e)
        ap = e.get_Parameter(DB.BuiltInParameter.HOST_AREA_COMPUTED)
        if ap is not None and ap.HasValue:
            a[3] += ap.AsDouble() * FT_TO_M * FT_TO_M
        _add_sums(a, 4, sv)
        return
    why = _exclude_reason(e)
    if why:
        cat = _u(e.Category.Name)
        a = res['excluded'].setdefault((cat, _type_name(e), why), [0, 0.0, 0.0])
        a[0] += 1
        a[1] += _volume_m3(e)
        ap = e.get_Parameter(DB.BuiltInParameter.HOST_AREA_COMPUTED)
        if ap is not None and ap.HasValue:
            a[2] += ap.AsDouble() * FT_TO_M * FT_TO_M
        return
    lvl = _level_name(e)
    cat = _u(e.Category.Name)
    typ = _type_name(e)
    vol = _volume_m3(e)
    dens = _density(e)
    mname = _material_name(e)
    area = _surface_m2(e)
    span = _span_m(e)
    lo, hi = _zrange_m(e)
    is_steel = (dens is not None and dens >= STEEL_MIN_DENSITY) or (
        dens is None and (u'钢' in mname or u'steel' in mname.lower()))
    if is_steel:
        d = dens if (dens is not None and dens >= STEEL_MIN_DENSITY) else STEEL_DENSITY
        row = res['steel'].setdefault((lvl, cat, typ, mname) + gv, [0, 0.0, 0.0, 0.0, 0.0, None, None] + [0.0] * len(sv))
        row[0] += 1
        row[1] += vol
        row[2] += vol * d  # kg，导出时再换算成 t
        row[3] += area
        row[4] += span
        _merge_z(row, 5, lo, hi)
        _add_sums(row, 7, sv)
    else:
        row = res['conc'].setdefault((lvl, cat, typ, mname) + gv, [0, 0.0, 0.0, 0.0, None, None] + [0.0] * len(sv))
        row[0] += 1
        row[1] += vol
        row[2] += area
        row[3] += span
        _merge_z(row, 4, lo, hi)
        _add_sums(row, 6, sv)


# ============================================================
# 表格数据（窗口和 Excel 共用）
# ============================================================
def _r(v, nd=3):
    return u'' if v is None else round(v, nd)


def _sum_col(rows, i):
    return round(sum(r[i] for r in rows if isinstance(r[i], (int, float))), 3)


def _table_rows(res):
    """返回若干张表：[(标题, 表头, 行, 合计行)]。行和合计行的数字都已经是最终显示的单位。
    设置里的自定义字段：分组字段插在「材质」后面（按值分行），求和字段加在最后。"""
    gf = list(res.get('gf') or [])
    sf = list(res.get('sf') or [])
    ng = len(gf)
    sfh = [n + u'（合计）' for n in sf]

    def _sums(v, i):
        return [round(x, 3) for x in v[i:i + len(sf)]]
    conc_rows = []
    conc_sum = 0.0
    ca = cl = 0.0
    for k, v in sorted(res['conc'].items()):
        n, vol, area, span, lo, hi = v[:6]
        conc_rows.append(list(k[:4]) + list(k[4:4 + ng]) + [n, round(vol, 3), round(area, 2), round(span, 2), _r(lo), _r(hi)] + _sums(v, 6))
        conc_sum += vol
        ca += area
        cl += span
    steel_rows = []
    steel_sum = 0.0
    sa = sl = 0.0
    for k, v in sorted(res['steel'].items()):
        n, vol, kg, area, span, lo, hi = v[:7]
        steel_rows.append(list(k[:4]) + list(k[4:4 + ng]) + [n, round(kg / 1000.0, 3), round(vol, 3), round(area, 2), round(span, 2), _r(lo), _r(hi)] + _sums(v, 7))
        steel_sum += kg / 1000.0
        sa += area
        sl += span
    rebar_rows = []
    rebar_sum = [0, 0.0, 0.0]
    for (lvl, dia), (bars, length_m, kg) in sorted(res['rebar'].items()):
        rebar_rows.append([lvl, dia, bars, round(length_m, 3), round(kg, 3)])
        rebar_sum[0] += bars
        rebar_sum[1] += length_m
        rebar_sum[2] += kg
    blank = [u''] * (3 + ng)
    nc = 4 + ng
    tables = []
    # 混凝土、钢材、钢筋三张表一直显示（没有数据也显示表头）
    tables.append((u'混凝土', [u'楼层', u'构件类别', u'类型', u'材质'] + gf + [u'数量', u'体积(m³)', u'表面积(m²)', u'长/高(m)', u'最低标高(m)', u'最高标高(m)'] + sfh, conc_rows,
                   [u'合计'] + blank + [sum(r[nc] for r in conc_rows), round(conc_sum, 3), round(ca, 2), round(cl, 2), u'', u'']
                   + [_sum_col(conc_rows, nc + 6 + j) for j in range(len(sf))]))
    tables.append((u'钢材', [u'楼层', u'构件类别', u'类型', u'材质'] + gf + [u'数量', u'重量(t)', u'体积(m³)', u'表面积(m²)', u'长/高(m)', u'最低标高(m)', u'最高标高(m)'] + sfh, steel_rows,
                   [u'合计'] + blank + [sum(r[nc] for r in steel_rows), round(steel_sum, 3), round(sum(v[1] for v in res['steel'].values()), 3), round(sa, 2), round(sl, 2), u'', u'']
                   + [_sum_col(steel_rows, nc + 7 + j) for j in range(len(sf))]))
    tables.append((u'钢筋', [u'楼层', u'直径(mm)', u'根数', u'总长(m)', u'重量(kg)'], rebar_rows,
                   [u'合计', u'', rebar_sum[0], round(rebar_sum[1], 3), round(rebar_sum[2], 3)]))
    # ---- 小市政：井、排管导管、桩与垫层（没有的不出标签页）
    by, detail = {}, []
    wvol = 0.0
    wells = sorted(res['wells'], key=lambda w: wcfg_well_sort_key(w[0], WCFG))
    for w in wells:
        mk, lab, f, t, d, eid, L, W, bot, top = w[:10]
        vol = w[10] if len(w) > 10 else None
        vsrc = w[11] if len(w) > 11 else u''
        gv = w[12] if len(w) > 12 else ()
        sv = w[13] if len(w) > 13 else []
        step = (math.ceil((d - 1e-6) / DEPTH_STEP) * DEPTH_STEP) if d else None
        a = by.setdefault((lab, f, t, L, W, step), [0, None, None, None, 0.0])      # 口数 最小深 最大深 最低井底 体积
        a[0] += 1
        if d:
            a[1] = d if a[1] is None else min(a[1], d)
            a[2] = d if a[2] is None else max(a[2], d)
        if bot is not None:
            a[3] = bot if a[3] is None else min(a[3], bot)
        if vol:
            a[4] += vol
            wvol += vol
        detail.append([mk, lab, f, t, L if L else u'', W if W else u'', round(d) if d else u'', int(step) if step else u'',
                       _r(vol), vsrc, _r(bot), _r(top)] + list(gv) + [(round(x, 3) if x is not None else u'') for x in sv] + [eid])
    def _k(k):
        return (k[0], k[1], k[2], k[3] or 0, k[4] or 0, k[5] or 0)
    wrows = []
    for k in sorted(by, key=_k):
        n, dmin, dmax, bmin, vs = by[k]
        wrows.append([k[0], k[1], k[2], k[3] or u'', k[4] or u'', int(k[5]) if k[5] else u'未取到深度', n,
                      round(dmin) if dmin else u'', round(dmax) if dmax else u'', _r(bmin), round(vs, 3) if vs else u''])
    tables.append((u'井汇总', [u'系列', u'族', u'类型', u'长(mm)', u'宽(mm)', u'深度档(mm)', u'数量', u'最小井深(mm)', u'最大井深(mm)', u'最低井底标高(m)', u'体积合计(m³)'], wrows,
                   [u'合计', u'', u'', u'', u'', u'', len(res['wells']), u'', u'', u'', round(wvol, 3)]))
    tables.append((u'井明细', [u'井号', u'系列', u'族', u'类型', u'长(mm)', u'宽(mm)', u'井内深度(mm)', u'深度档(mm)', u'体积(m³)', u'体积来源',
                             u'井底标高(m)', u'井盖面标高(m)'] + gf + sf + [u'构件ID'], detail,
                   [u'合计', u'', u'', u'', u'', u'', u'', u'', round(wvol, 3), u'', u'', u''] + [u''] * ng
                   + [_sum_col(detail, 12 + ng + j) for j in range(len(sf))] + [u'']))
    def _stat(vs):
        v = [x for x in vs if x]
        if not v:
            return [len(vs), 0, u'', u'', u'', 0, len(vs)]
        return [len(vs), len(v), round(min(v)), round(max(v)), round(sum(v) / len(v)), len(set(round(x) for x in v)), len(vs) - len(v)]
    sg = {}
    sord = []
    for w in wells:
        lab, f, t, d = w[1], w[2], w[3], w[4]
        for key in ((lab, u'（该系列全部）', u''), (lab, f, t)):
            if key not in sg:
                sg[key] = []
                sord.append(key)
            sg[key].append(d)
    srows = [[k[0], k[1], k[2]] + _stat(sg[k]) for k in sorted(sord, key=lambda k: (k[0], k[1] != u'（该系列全部）', k[1], k[2]))]
    tables.append((u'井深统计', [u'系列', u'族', u'类型', u'口数', u'有深度', u'最小(mm)', u'最大(mm)', u'平均(mm)', u'不同取值数', u'缺深度'], srows, None))
    deep_mm = float(DEPTH_CFG.get(u'deep_m', 4.0)) * 1000.0
    drows = [[w[0], w[1], w[2], w[3], round(w[4]), _r(w[8]), w[5]] for w in
             sorted(res['wells'], key=lambda w: -(w[4] or 0)) if w[4] and w[4] >= deep_mm - 1e-6]
    tables.append((u'深井≥%gm' % (deep_mm / 1000.0), [u'井号', u'系列', u'族', u'类型', u'井深(mm)', u'井底标高(m)', u'构件ID'], drows, None))
    brows, tl, th, tv = [], 0.0, 0.0, 0.0
    for k in sorted(res['banks']):
        n, L, h, vol, lo, hi = res['banks'][k]
        brows.append([k[0], k[1], k[2], n, round(L, 2), round(L / n, 2) if n else u'', h if h else u'', round(L * h, 1) if h else u'',
                      round(vol, 3) if vol else u'', _r(lo), _r(hi)])
        tl += L
        th += L * h
        tv += vol
    tables.append((u'排管导管', [u'类别', u'族', u'类型', u'根数', u'总长度(m)', u'平均单根长(m)', u'孔数', u'孔·米', u'混凝土体积(m³)', u'最低底标高(m)', u'最高顶标高(m)'], brows,
                   [u'合计', u'', u'', sum(a[0] for a in res['banks'].values()), round(tl, 2), u'', u'', round(th, 1), round(tv, 3), u'', u'']))
    prows = []
    for k, v in sorted(res['piles'].items()):
        m = _THICK.search(k[1])
        area = (v[1] / (int(m.group(1)) / 1000.0)) if (k[0] == u'垫层' and m and v[1]) else None
        prows.append([k[0], k[1], v[0], round(v[1], 3) if k[0] == u'垫层' else u'', _r(area, 1), round(v[2], 2) if k[0] == u'松木桩' else u'',
                      _r(v[3]), _r(v[4])])
    tables.append((u'桩与垫层', [u'项目', u'族 / 类型', u'数量', u'体积(m³)', u'面积(m²，体积÷厚度)', u'桩总长(m)', u'最低标高(m)', u'最高标高(m)'], prows, None))
    other_by = {}                                # 设置里另加的类别：每个类别一张表（管道、风管……）
    for k, v in sorted(res['other'].items()):
        other_by.setdefault(k[0], []).append((k, v))
    cats = list(other_by)
    for cat in DEFAULT_OTHER_TABLES:
        if cat not in other_by and cat not in cats:
            cats.append(cat)                         # 常用的（管道）没数据也出表头
    for cat in cats:
        items = other_by.get(cat, [])
        orows = []
        for k, v in items:
            orows.append([k[1]] + list(k[2:2 + ng]) + [v[0], round(v[2], 2) if v[2] else u'', round(v[1], 3) if v[1] else u'',
                                                       round(v[3], 2) if v[3] else u''] + _sums(v, 4))
        no = 1 + ng
        tables.append((cat, [u'族 / 类型'] + gf + [u'数量', u'长度(m)', u'体积(m³)', u'面积(m²)'] + sfh, orows,
                       [u'合计'] + [u''] * ng + [sum(v[0] for k, v in items), _sum_col(orows, no + 1), _sum_col(orows, no + 2),
                                                 _sum_col(orows, no + 3)] + [_sum_col(orows, no + 4 + j) for j in range(len(sf))]))
    erows = [[k[0], k[1], k[2], v[0], round(v[1], 1), round(v[2], 1)] for k, v in sorted(res['excluded'].items())]
    tables.append((u'已排除', [u'类别', u'类型', u'排除原因', u'数量', u'体积(m³)', u'面积(m²)'], erows,
                   [u'合计', u'', u'', sum(v[0] for v in res['excluded'].values()), round(sum(v[1] for v in res['excluded'].values()), 1),
                    round(sum(v[2] for v in res['excluded'].values()), 1)]))
    summary = {'conc': conc_sum, 'steel': steel_sum, 'rebar': rebar_sum,
               'wells': len(res['wells']), 'banks': sum(a[0] for a in res['banks'].values()),
               'piles': sum(v[0] for k, v in res['piles'].items() if k[0] == u'松木桩'),
               'pads': sum(v[0] for k, v in res['piles'].items() if k[0] == u'垫层'),
               'excluded': sum(v[0] for v in res['excluded'].values()),
               'well_vol': wvol, 'other': sum(v[0] for v in res['other'].values())}
    tables.sort(key=lambda tb: _tkey_rank(_tkey(tb[0])))
    return tables, summary


def _tkey(title):
    """表的固定名字（「深井≥4m」这种带阈值的统一叫「深井」），用于设置里选显示哪些表。"""
    return u'深井' if title.startswith(u'深井') else title


def _tkey_rank(k):
    return TABLE_ORDER.index(k) if k in TABLE_ORDER else TABLE_ORDER.index(u'管道') + 0.5


def _visible(tables):
    """按设置去掉不显示的表；全被去掉时还是给出全部，免得窗口空着。"""
    hid = set(QCFG.get(u'tables_hidden') or [])
    out = [tb for tb in tables if _tkey(tb[0]) not in hid]
    return out or tables


# ============================================================
# Excel（真 xlsx，标准库直接写，不需要装 Excel）
# ============================================================
def _write_xlsx(tables, path):
    """把所有标签页写成一个 xlsx，每页一个工作表。"""
    sheets = []
    for name, header, rows, total in tables:
        data = [list(header)] + [list(r) for r in rows] + ([list(total)] if total else [])
        widths = []
        for i in range(len(header)):
            w = max(len(_u(r[i])) if i < len(r) else 0 for r in data)
            widths.append(min(max(w * 1.6 + 2, 8), 50))
        sheets.append((name, data, {'widths': widths, 'header_rows': 1}))
    xlsx_write(path, sheets)
    return path


def _ask_save_path():
    """弹出「另存为」对话框让用户选路径。取消返回 None。"""
    dlg = WF.SaveFileDialog()
    dlg.Title = u'导出提量表格'
    dlg.Filter = u'Excel 表格 (*.xlsx)|*.xlsx'
    dlg.DefaultExt = u'xlsx'
    dlg.AddExtension = True
    dlg.FileName = u'提量_%s.xlsx' % time.strftime('%Y%m%d_%H%M')
    dlg.InitialDirectory = System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments)
    if dlg.ShowDialog() == WF.DialogResult.OK:
        return dlg.FileName
    return None


# ============================================================
# 明细表（Revit 里的明细表，随模型自动更新）
# ============================================================
def _existing_schedule_names():
    names = set()
    for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule).ToElements():
        try:
            names.add(_u(s.Name))
        except Exception:
            pass
    return names


def _has_elements(bic):
    try:
        return DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().GetElementCount() > 0
    except Exception:
        return False


def _find_field(defn, names):
    """按候选名的先后顺序找字段（前面的优先）。"""
    by_name = {}
    for sf in defn.GetSchedulableFields():
        try:
            by_name.setdefault(_u(sf.GetName(doc)), sf)
        except Exception:
            continue
    for n in names:
        if n in by_name:
            return by_name[n]
    return None


def _make_schedules():
    """按 SCHEDULE_SPECS 建明细表（已经有同名的跳过）。返回 (新建的表名, 跳过的表名, 缺的字段说明)。"""
    existing = _existing_schedule_names()
    created = []
    skipped = []
    missing = []
    t = DB.Transaction(doc, u'生成提量明细表')
    t.Start()
    try:
        for name, bic, field_names in SCHEDULE_SPECS:
            if name in existing:
                skipped.append(name)
                continue
            if not _has_elements(bic):
                continue
            sch = DB.ViewSchedule.CreateSchedule(doc, thl_make_eid(bic))
            sch.Name = name
            defn = sch.Definition
            for names in field_names:
                sf = _find_field(defn, names)
                if sf is None:
                    missing.append(u'%s：找不到字段 %s' % (name, u'/'.join(names)))
                    continue
                defn.AddField(sf)
            created.append(name)
        t.Commit()
    except Exception as ex:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        raise ex
    return created, skipped, missing


# ============================================================
# 表格窗口
# ============================================================
UI_FONT = u'Microsoft YaHei UI'
C_MUTED, C_WARN, C_ACCENT = LK_MUTE, LK_ORANGE, LK_BLUE


def _dock(parent, ctrl, dock):
    """按添加顺序从上往下（或从下往上）停靠：Top/Bottom 依次排，Fill 最后调用。"""
    ctrl.Dock = dock
    parent.Controls.Add(ctrl)
    ctrl.BringToFront()
    return ctrl


def _num_or(v):
    return (0, v, u'') if isinstance(v, (int, float)) else (2, 0, u'') if v in (None, u'') else (1, 0, _u(v))


def _grid(headers, rows, total, on_open):
    """一张表。点表头排序（合计行一直在最下面，空的排最后），双击一行调用 on_open(原来的行号)。"""
    g = WF.DataGridView()
    g.ReadOnly = True
    g.AllowUserToAddRows = False
    g.AllowUserToResizeRows = False
    g.RowHeadersVisible = False
    g.BackgroundColor = LK_WHITE
    g.SelectionMode = WF.DataGridViewSelectionMode.FullRowSelect
    g.ColumnHeadersHeightSizeMode = WF.DataGridViewColumnHeadersHeightSizeMode.DisableResizing
    g.ColumnHeadersHeight = 30
    f = SD.Font(UI_FONT, 9.0)
    full = rows + ([total] if total else [])
    for i, h in enumerate(headers):
        c = g.Columns[g.Columns.Add(u'c%d' % i, _u(h))]
        c.SortMode = WF.DataGridViewColumnSortMode.Programmatic
        texts = sorted(set([_u(r[i]) if not isinstance(r[i], float) else u'%.3f' % r[i] for r in full[:400] + full[-1:] if i < len(r)]), key=len)[-3:] + [_u(h) + u'　']
        c.Width = max(60, min(300, max(WF.TextRenderer.MeasureText(t, f).Width for t in texts) + 14))
        if any(isinstance(r[i], (int, float)) for r in rows[:50] if i < len(r)):
            c.DefaultCellStyle.Alignment = c.HeaderCell.Style.Alignment = WF.DataGridViewContentAlignment.MiddleRight
    bold, by = SD.Font(UI_FONT, 9.0, SD.FontStyle.Bold), [None, False]

    def _put(order):
        g.Rows.Clear()
        new = []
        for n in list(order) + ([-1] if total else []):
            row = WF.DataGridViewRow()
            row.CreateCells(g, System.Array[System.Object]([_u(v) if isinstance(v, str) else v for v in (rows[n] if n >= 0 else total)]))
            row.Tag = n
            if n < 0:
                row.DefaultCellStyle.Font = bold
                row.DefaultCellStyle.BackColor = LK_SOFT
            new.append(row)
        g.Rows.AddRange(System.Array[WF.DataGridViewRow](new))          # 一起加比一行行加快得多

    def _sort(s, a):
        i = a.ColumnIndex
        if i < 0:
            return
        by[1] = by[0] == i and not by[1]
        by[0] = i
        key = [_num_or(r[i] if i < len(r) else u'') for r in rows]
        some = sorted([n for n in range(len(rows)) if key[n][0] < 2], key=lambda n: key[n], reverse=by[1])
        _put(some + [n for n in range(len(rows)) if key[n][0] == 2])
        for c in g.Columns:
            c.HeaderCell.SortGlyphDirection = getattr(WF.SortOrder, 'None')
        g.Columns[i].HeaderCell.SortGlyphDirection = WF.SortOrder.Descending if by[1] else WF.SortOrder.Ascending

    def _open(s, a):
        if a.RowIndex >= 0 and g.Rows[a.RowIndex].Tag != -1:
            on_open(g.Rows[a.RowIndex].Tag)
    _put(range(len(rows)))
    g.ColumnHeaderMouseClick += _sort
    g.CellDoubleClick += _open
    return g


def _uncounted_text(unc):
    if not unc:
        return u'范围内的构件都已统计。', False
    n = sum(x[1] for x in unc)
    head = u'、'.join(u'%s %d' % (x[0], x[1]) for x in unc[:4])
    more = (u' 等 %d 类' % len(unc)) if len(unc) > 4 else u''
    return u'还有 %d 个构件没统计：%s%s。点这里到「设置」里勾选 ›' % (n, head, more), True


# ---- 参数方案：统计范围、字段、井、楼板排除、显示哪些表，整套存成一个文件
PLAN_DIR = os.path.join(OUT_DIR, u'参数方案', u'quantity-export')


def _write_json(path, d):
    if not os.path.isdir(os.path.dirname(path)):
        os.makedirs(os.path.dirname(path))
    with io.open(path, 'w', encoding='utf-8') as fp:
        fp.write(json.dumps(d, ensure_ascii=False, indent=2))


def _plan_now():
    return {u'plan': u'quantity-export', u'qto': dict(QCFG), u'depth': dict(DEPTH_CFG), u'exclude': dict(_exclude_rules())}


def _plan_use(path):
    with io.open(path, 'r', encoding='utf-8-sig') as fp:
        d = json.load(fp)
    if not isinstance(d, dict) or d.get(u'plan') != u'quantity-export':
        raise ValueError(u'这不是「框选提量」的方案文件')
    _qcfg_save(d.get(u'qto') or {})
    _write_json(DEPTH_SET, d.get(u'depth') or DEPTH_DEFAULTS)
    _write_json(EXCLUDE_FILE, d.get(u'exclude') or EXCLUDE_DEFAULT)
    DEPTH_CFG.clear()
    DEPTH_CFG.update(_depth_cfg())
    _EXCL.clear()


def _clip_scope(s, t):
    s.Text(u'统计范围', 20, 21, s.Mute, 11, -1)
    s.Frame(s.Blue if t > 0.2 else s.Gray, 76, 10, 90, 22)
    s.Text(u'整个项目' if t > 0.35 else u'当前视图', 84, 21, s.Ink, 11, -1)
    k = s.Ease(t, 0.45, 0.8)
    for i, (a, b) in enumerate(((u'结构柱', 36.2), (u'结构框架', 58.4), (u'楼板', 120.9))):
        s.Row(i, a, None, False, 20, 240, 44)
        s.Text(u'%.1f m³' % (b * (0.3 + 0.7 * k)), 250, 54 + i * 20, s.Ink, 11, 1)
    s.Click(t, 0.2, 120, 21)
    s.Mouse(t, 0.03, 200, 100, 0.18, 120, 21)


def _clip_open(s, t):
    on = t > 0.45
    for i, a in enumerate((u'C30 柱 500×500　12 根', u'C30 柱 600×600　4 根')):
        s.Row(i, a, None, on and i == 1)
    for i in range(4):
        s.Box(s.Blue if on else s.Gray, 60 + i * 46, 74, 16, 36)
    s.Click(t, 0.38, 140, 40)
    s.Click(t, 0.44, 140, 40)
    s.Mouse(t, 0.05, 230, 110, 0.33, 140, 40)
    s.Done(t)


def _clip_set(s, t):
    for i, a in enumerate((u'管道', u'风管', u'门')):
        s.Row(i, a, i == 0 or (i == 1 and t > 0.3), i == 1 and t > 0.3)
    s.Button(u'保存', 170, 92, 90, 0.6 < t < 0.68)
    s.Click(t, 0.3, 32, 40)
    s.Click(t, 0.6, 215, 103)
    s.Mouse(t, 0.05, 200, 60, 0.27, 32, 40, 0.57, 215, 103)
    s.Done(t)


def _clip_out(s, t):
    s.Row(0, u'混凝土　钢筋　管道　井明细', None, True)
    s.Button(u'导出 Excel', 90, 48, 100, 0.35 < t < 0.43)
    k = s.Ease(t, 0.5, 0.75)
    if k > 0:
        s.Frame(s.Blue, 110, 84, 60, 32)
        s.Text(u'提量.xlsx', 140, 100, s.Ink, 11)
    s.Click(t, 0.35, 140, 59)
    s.Mouse(t, 0.05, 230, 110, 0.32, 140, 59)
    s.Done(t)


QTO_CLIPS = [
    lk_clip(u'选范围，自动统计', u'打开就在统计当前视图；换成整个项目，或点「去图上框选…」只算一部分。', _clip_scope),
    lk_clip(u'双击一行，看是哪些构件', u'对不上数时双击那一行，模型里就选中对应的构件。', _clip_open),
    lk_clip(u'哪些算、哪些不算，自己定', u'点「设置」勾选类别；底部橙字会告诉你还有什么没统计。', _clip_set),
    lk_clip(u'导出 Excel', u'显示出来的每张表各占一个工作表，数字都是真数字，能直接求和。', _clip_out),
]


def _show_window(state):
    """主窗口：先出窗口再统计。state：scope 范围、cands 构件（None 表示按范围去找）。
    返回 'pick' 表示要去图上框选，其它为关闭。"""
    form = WF.Form()
    form.Text = TITLE
    form.Font = SD.Font(UI_FONT, 9.0)
    form.ClientSize = SD.Size(1060, 640)
    form.MinimumSize = SD.Size(860, 420)
    form.StartPosition = WF.FormStartPosition.CenterScreen
    form.MinimizeBox = form.ShowInTaskbar = False
    form.KeyPreview = True
    A = WF.AnchorStyles

    # ---- 上面一行：范围、合计、怎么用
    top = WF.Panel()
    top.Size = SD.Size(1060, 46)
    lab = WF.Label()
    lab.Text = u'统计范围'
    lab.SetBounds(14, 14, 60, 20)
    cb = WF.ComboBox()
    cb.DropDownStyle = WF.ComboBoxStyle.DropDownList
    cb.SetBounds(76, 10, 120, 26)
    for x in ([SCOPE_SEL] if state['scope'] == SCOPE_SEL else []) + [SCOPE_VIEW, SCOPE_ALL]:
        cb.Items.Add(x)
    cb.SelectedItem = state['scope']
    bp = WF.Button()
    bp.Text = u'去图上框选…'
    bp.SetBounds(204, 8, 108, 30)
    head = WF.Label()
    head.AutoEllipsis = True
    head.SetBounds(326, 14, 640, 20)
    head.Anchor = A.Left | A.Top | A.Right
    for c in (lab, cb, bp, head):
        top.Controls.Add(c)
    lk_help(top, TITLE, QTO_CLIPS, 982, 9).Anchor = A.Top | A.Right

    tabs = WF.TabControl()
    tabs.Padding = SD.Point(14, 5)
    foot = WF.Panel()
    foot.Size = SD.Size(1060, 54)
    say = WF.Label()                    # 能点的时候打开设置
    say.TextAlign = SD.ContentAlignment.MiddleLeft
    say.AutoEllipsis = True
    out, need, left = [None], [], [1060 - 14]

    def _button(text, w, fn, main=False, needs=True):
        b = WF.Button()
        b.Text = text
        left[0] -= w
        b.SetBounds(left[0], 9 if main else 11, w, 36 if main else 32)
        left[0] -= 8
        b.Anchor = A.Top | A.Right

        def go(s, a):
            try:
                fn(b)
            except Exception as ex:
                _tell(u'没做成：%s' % ex, True)
        b.Click += go
        foot.Controls.Add(b)
        if needs:
            need.append(b)
        return b

    def _tell(text, warn=False, link=False):
        say.Text = text
        say.Tag = u'link' if link else u''
        say.Cursor = WF.Cursors.Hand if link else WF.Cursors.Default
        say.ForeColor = C_WARN if warn else LK_INK

    # ---- 统计：分成小段做，窗口一直能动
    pump, job = WF.Timer(), [None]
    pump.Interval = 1

    def _work():
        yield u'正在找构件…'
        if state['cands'] is None:
            state['cands'] = _scope_elems(state['scope'])
        cands, res, cen = state['cands'], _new_res(), {}
        for i, _ in enumerate(_quantities_it(cands, res, cen)):
            if i % 10 == 0:
                yield u'正在统计 %d / %d…' % (i, len(cands))
        state['res'] = res
        state['tables'], _s = _table_rows(res)
        state['unc'] = _uncounted(cen)
        state['n'] = sum(v[0] for k, v in cen.items() if _counted(k))

    def _start():
        pump.Stop()
        for b in need:
            b.Enabled = False
        head.Text = u''
        tabs.TabPages.Clear()
        _tell(u'正在找构件…')
        job[0] = _work()
        pump.Start()

    def _step(s, a):
        pump.Stop()
        w, it = System.Diagnostics.Stopwatch.StartNew(), job[0]
        try:
            while it is not None:
                text = next(it)
                if w.ElapsedMilliseconds > 40:
                    _tell(text)
                    pump.Start()
                    return
        except StopIteration:
            _fill()
        except Exception as ex:
            _tell(u'没统计完：%s' % ex, True)
    pump.Tick += _step

    def _page(i):
        """切到哪一页才搭哪一页的表格。"""
        if i < 0 or i >= tabs.TabPages.Count or tabs.TabPages[i].Controls.Count:
            return
        title, headers, rows, total = state['shown'][i]

        def _open(n):
            ids = _row_ids(state['res'], title, n, rows[n])
            uidoc.Selection.SetElementIds(List[DB.ElementId]([thl_make_eid(x) for x in ids]))
            _tell(u'选中了 %d 个构件，关掉窗口就能在模型里看到。' % len(ids))
        g = _grid(headers, rows, total, _open)
        lk_grid_style = globals().get('_lk_grid')
        if lk_grid_style:
            lk_grid_style(g)
        _dock(tabs.TabPages[i], g, WF.DockStyle.Fill)

    def _fill():
        state['shown'] = _visible(state['tables'])
        tabs.SuspendLayout()
        tabs.TabPages.Clear()
        for title, headers, rows, total in state['shown']:
            page = WF.TabPage(u'%s %d' % (title, len(rows)) if rows else title)
            page.BackColor = LK_WHITE
            tabs.TabPages.Add(page)
        full = [i for i, x in enumerate(state['shown']) if x[2]]
        tabs.SelectedIndex = full[0] if full else 0             # 先看有数据的那张
        tabs.ResumeLayout()
        _page(tabs.SelectedIndex)
        head.Text = u'统计了 %d 个构件　　双击一行在模型里选中，点表头排序' % state['n']
        for b in need:
            b.Enabled = state['n'] > 0
        b_deep.Visible = bool(state['res']['wells'])
        txt, warn = _uncounted_text(state['unc'])
        if not state['cands']:
            txt, warn = u'%s里没有模型构件，换个范围试试。' % state['scope'], False
        if state['res']['skipped']:
            txt, warn = u'有 %d 个构件读不出来，已跳过。%s' % (state['res']['skipped'], txt), True
        _tell(txt, warn, warn and bool(state['unc']))

    # ---- 按钮
    def _export(b):
        path = _ask_save_path()
        if path:
            _write_xlsx(state['shown'], path)
            _tell(u'已导出：' + path)

    def _schedule(b):
        created, skipped, missing = _make_schedules()
        t = (u'建了 %d 张明细表，在项目浏览器里：%s。Ctrl+Z 可以撤销。' % (len(created), u'、'.join(created))) if created else u'没有新建明细表。'
        if skipped:
            t += u'%d 张已经有了，会自动更新。' % len(skipped)
        if missing:
            t += u'没找到的字段：' + u'；'.join(missing)
        _tell(t, bool(missing))

    def _deep(b):
        deep = float(DEPTH_CFG.get(u'deep_m', 4.0))
        ids = [w[5] for w in state['res']['wells'] if w[4] and w[4] >= deep * 1000.0 - 1e-6]
        if ids:
            uidoc.Selection.SetElementIds(List[DB.ElementId]([thl_make_eid(i) for i in ids]))
        _tell(u'选中了 %d 口井（深度 ≥ %g m），关掉窗口就能在模型里看到。' % (len(ids), deep) if ids else u'没有深度 ≥ %g m 的井。' % deep)

    def _settings(b=None):
        form.Cursor = WF.Cursors.WaitCursor
        try:
            ok = _open_settings(state['cands'])
        finally:
            form.Cursor = WF.Cursors.Default
        if ok:
            _start()

    def _plans(b):
        m = WF.ContextMenuStrip()
        files = sorted(x for x in os.listdir(PLAN_DIR) if x.endswith(u'.json')) if os.path.isdir(PLAN_DIR) else []

        def use(path):
            _plan_use(path)
            _start()

        def save():
            if not os.path.isdir(PLAN_DIR):
                os.makedirs(PLAN_DIR)
            d = WF.SaveFileDialog()
            d.Title, d.Filter, d.InitialDirectory, d.FileName = u'给方案起个名字', u'参数方案|*.json', PLAN_DIR, u'我的方案.json'
            if d.ShowDialog(form) == WF.DialogResult.OK:
                _write_json(d.FileName, _plan_now())
                _tell(u'方案存好了，下次点「方案」就能选，发给同事也能用。')

        def load():
            d = WF.OpenFileDialog()
            d.Title, d.Filter = u'选同事发来的方案', u'参数方案|*.json'
            if d.ShowDialog(form) == WF.DialogResult.OK:
                use(d.FileName)
                _write_json(os.path.join(PLAN_DIR, os.path.basename(d.FileName)), _plan_now())

        def item(text, fn):
            def go(s, a):
                try:
                    fn()
                except Exception as ex:
                    _tell(u'没做成：%s' % ex, True)
            m.Items.Add(text).Click += go
        for x in files:
            item(x[:-5].replace(u'&', u'&&'), lambda x=x: use(os.path.join(PLAN_DIR, x)))
        if files:
            m.Items.Add(WF.ToolStripSeparator())
        item(u'把现在的设置存为方案…', save)
        item(u'导入方案…', load)
        m.Show(b, SD.Point(0, 0), WF.ToolStripDropDownDirection.AboveRight)

    lk_main(_button(u'导出 Excel', 130, _export, True))
    _button(u'生成明细表', 96, _schedule)
    b_deep = _button(u'选中深井', 84, _deep)
    _button(u'设置', 64, _settings, False, False)
    _button(u'方案 ▾', 76, _plans, False, False)
    b_deep.Visible = False
    say.SetBounds(14, 8, left[0] - 20, 40)
    say.Anchor = A.Left | A.Top | A.Right
    foot.Controls.Add(say)
    say.Click += lambda s, a: _settings() if say.Tag == u'link' else None

    def _scope(s, a):
        state['scope'], state['cands'] = _u(cb.SelectedItem), state.get('picked') if cb.SelectedItem == SCOPE_SEL else None
        if state['scope'] != SCOPE_SEL:
            QCFG[u'last_scope'] = state['scope']
            _qcfg_save(dict(QCFG))
        _start()

    def _pick(s, a):
        out[0] = 'pick'
        form.Close()

    def _key(s, a):
        if a.KeyCode == WF.Keys.Escape:
            form.Close()
    cb.SelectedIndexChanged += _scope
    bp.Click += _pick
    tabs.SelectedIndexChanged += lambda s, a: _page(tabs.SelectedIndex)
    form.KeyDown += _key
    form.Shown += lambda s, a: _start()

    def _closing(s, a):
        pump.Stop()
        job[0] = None
    form.FormClosing += _closing
    _dock(form, top, WF.DockStyle.Top)
    _dock(form, foot, WF.DockStyle.Bottom)
    _dock(form, tabs, WF.DockStyle.Fill)
    ff_fit(form).ShowDialog()
    pump.Dispose()
    form.Dispose()
    return out[0]


# ============================================================
# 设置窗口（统计范围、自定义字段、井、楼板排除）
# ============================================================
def _param_names(elems, limit=40):
    """从构件（每个统计范围取前 limit 个）上收集参数名，给「添加字段」的下拉框用。"""
    names = set()
    seen = {}
    types = set()
    for e in elems:
        g = _group_of(e)
        if seen.get(g, 0) >= limit:
            continue
        seen[g] = seen.get(g, 0) + 1
        try:
            for p in e.Parameters:
                names.add(_u(p.Definition.Name))
            tid = _eid(e.GetTypeId())
            if tid > 0 and tid not in types:
                types.add(tid)
                t = doc.GetElement(e.GetTypeId())
                for p in t.Parameters:
                    names.add(_u(p.Definition.Name))
        except Exception:
            continue
    return sorted([n for n in names if n], key=lambda s: s.lower())


def _labeled(parent, label, ctrl, hint=None, height=None):
    """设置页里的一行：左边名字，右边输入框，下面灰字说明。从上往下排。"""
    row = WF.Panel()
    row.Width = 800                     # 先给设计宽度，右锚定的输入框才不会被拉得过宽
    row.Height = height or (64 if hint else 40)
    row.Padding = WF.Padding(0, 4, 0, 0)
    l = WF.Label()
    l.Text = label
    l.Location = SD.Point(0, 8)
    l.Size = SD.Size(190, 22)
    row.Controls.Add(l)
    ctrl.Location = SD.Point(196, 4)
    ctrl.Width = 520
    ctrl.Anchor = WF.AnchorStyles.Left | WF.AnchorStyles.Top | WF.AnchorStyles.Right
    row.Controls.Add(ctrl)
    if hint:
        h = WF.Label()
        h.Text = hint
        h.ForeColor = C_MUTED
        h.Location = SD.Point(196, 32)
        h.Size = SD.Size(520, 30)
        h.Anchor = WF.AnchorStyles.Left | WF.AnchorStyles.Top | WF.AnchorStyles.Right
        row.Controls.Add(h)
    _dock(parent, row, WF.DockStyle.Top)
    return ctrl


def _intro(parent, text, height=46):
    l = WF.Label()
    l.Text = text
    l.ForeColor = C_MUTED
    l.Height = height
    _dock(parent, l, WF.DockStyle.Top)
    return l


def _split_list(text):
    return [x.strip() for x in re.split(u'[,，;；\\n\\r]+', text or u'') if x.strip()]


def _open_settings(cands=None):
    """统计设置窗口。cands：本次范围里的构件（多一列「本次」数量）；保存返回 True。"""
    _qcfg_load()
    allp = _model_elems(DB.FilteredElementCollector(doc))
    cen_all = _census(allp)
    cen_now = _census(cands) if cands is not None else None
    extra = set(QCFG.get(u'extra_cats') or [])
    woff = set(QCFG.get(u'well_off') or [])
    wells = sorted(set([g for g in cen_all if g.startswith(u'well:')] + [u'well:' + x for x in woff]))
    rows = []
    for k, l, b in GROUPS:                  # 井不作为一行，按系列拆开（雨水井、污水井……可以单独不统计）
        if k == 'well':
            rows += [(g, _group_label(g)) for g in wells]
        else:
            rows.append((k, l))
    others = [(g, v[1]) for g, v in cen_all.items() if g.startswith('x:')]
    for n in extra:
        if ('x:' + n) not in cen_all:
            others.append(('x:' + n, _group_label('x:' + n, n)))
    others.sort(key=lambda x: (-(cen_all.get(x[0]) or [0])[0], x[1]))
    rows += others
    on = {}
    for k, l in rows:
        if k.startswith('x:'):
            on[k] = k[2:] in extra
        elif k.startswith(u'well:'):
            on[k] = bool(QCFG[u'scope'].get('well', True)) and k[5:] not in woff
        else:
            on[k] = bool(QCFG[u'scope'].get(k, True))
    fields = [{u'name': _u(x[u'name']).strip(), u'mode': x.get(u'mode') or u'group'} for x in QCFG.get(u'fields', [])]

    f = WF.Form()
    f.Text = TITLE + u' · 设置'
    f.Font = SD.Font(UI_FONT, 9.0)
    f.Width = 860
    f.Height = 640
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.BackColor = SD.Color.White
    tabs = WF.TabControl()
    tabs.Padding = SD.Point(14, 5)

    def _page(title):
        p = WF.TabPage(title)
        p.Padding = WF.Padding(14, 12, 14, 10)
        p.BackColor = SD.Color.White
        tabs.TabPages.Add(p)
        return p

    # ---- ① 统计范围
    p1 = _page(u'统计范围')
    summ = _intro(p1, u'', 44)
    summ.ForeColor = LK_INK
    bar1 = WF.Panel()
    bar1.Height = 36
    only = WF.CheckBox()
    only.Text = u'只看没统计的'
    only.AutoSize = True
    only.Location = SD.Point(0, 8)
    bar1.Controls.Add(only)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.CheckBoxes = True
    lv.FullRowSelect = True
    lv.HeaderStyle = WF.ColumnHeaderStyle.Nonclickable
    lv.BorderStyle = WF.BorderStyle.FixedSingle
    lv.Columns.Add(u'统计范围', 300)
    lv.Columns.Add(u'本项目', 90, WF.HorizontalAlignment.Right)
    if cen_now is not None:
        lv.Columns.Add(u'本次范围', 90, WF.HorizontalAlignment.Right)
    lv.Columns.Add(u'状态', 200)
    busy = [False]

    def _cnt(cen, k):
        return (cen.get(k) or [0])[0] if cen is not None else 0

    def _status(k):
        n = _cnt(cen_all, k)
        if on[k]:
            return u'统计', LK_INK
        if n:
            return u'没统计', C_WARN
        return u'不统计（本项目没有）', C_MUTED

    def _paint(it):
        k = it.Tag
        txt, col = _status(k)
        it.SubItems[it.SubItems.Count - 1].Text = txt
        it.ForeColor = col

    def _summary():
        unc = [(l, _cnt(cen_all, k)) for k, l in rows if not on[k] and _cnt(cen_all, k)]
        if unc:
            summ.Text = (u'勾选的才统计。本项目还有 %d 类、共 %d 个构件没统计（橙色），勾上就会统计；'
                         u'不在内置范围的类别（管道、风管、门窗等）会进「其他构件」表。') % (len(unc), sum(x[1] for x in unc))
        else:
            summ.Text = u'勾选的才统计。本项目的实体构件都在统计范围里。'

    def _rebuild():
        busy[0] = True
        lv.BeginUpdate()
        lv.Items.Clear()
        for k, l in rows:
            if only.Checked and (on[k] or not _cnt(cen_all, k)):
                continue
            cells = [l, u'%d' % _cnt(cen_all, k)]
            if cen_now is not None:
                cells.append(u'%d' % _cnt(cen_now, k))
            cells.append(u'')
            it = WF.ListViewItem(System.Array[System.String](cells))
            it.Tag = k
            it.Checked = on[k]
            _paint(it)
            lv.Items.Add(it)
        lv.EndUpdate()
        busy[0] = False
        _summary()

    def _on_check(s, a):
        if busy[0]:
            return
        it = a.Item
        on[it.Tag] = bool(it.Checked)
        _paint(it)
        _summary()
    lv.ItemChecked += WF.ItemCheckedEventHandler(_on_check)
    only.CheckedChanged += System.EventHandler(lambda s, a: _rebuild())
    _dock(p1, bar1, WF.DockStyle.Bottom)
    _dock(p1, lv, WF.DockStyle.Fill)

    # ---- ② 统计字段
    p2 = _page(u'统计字段')
    _intro(p2, u'加进来的参数会出现在混凝土、钢材、其他构件表和井明细里。\n'
               u'分组：按参数值分行（如 混凝土强度、分区、施工段）；求和：把数字加起来（长度换成 m、面积 m²、体积 m³）。', 50)
    addbar = WF.Panel()
    addbar.Height = 40
    cb_name = WF.ComboBox()
    cb_name.DropDownStyle = WF.ComboBoxStyle.DropDown
    cb_name.AutoCompleteMode = WF.AutoCompleteMode.SuggestAppend
    cb_name.AutoCompleteSource = WF.AutoCompleteSource.ListItems
    cb_name.Location = SD.Point(0, 6)
    cb_name.Width = 340
    for n in _param_names([e for e in allp if _counted(_group_of(e))] or allp):
        cb_name.Items.Add(n)
    cb_mode = WF.ComboBox()
    cb_mode.DropDownStyle = WF.ComboBoxStyle.DropDownList
    for v, t in FIELD_MODES:
        cb_mode.Items.Add(t)
    cb_mode.SelectedIndex = 0
    cb_mode.Location = SD.Point(350, 6)
    cb_mode.Width = 100
    b_add = WF.Button()
    b_add.Text = u'添加'
    b_add.Location = SD.Point(460, 4)
    b_add.Size = SD.Size(90, 30)
    for c in (cb_name, cb_mode, b_add):
        addbar.Controls.Add(c)
    side = WF.FlowLayoutPanel()
    side.Width = 110
    side.FlowDirection = WF.FlowDirection.TopDown
    side.Padding = WF.Padding(10, 0, 0, 0)
    flv = WF.ListView()
    flv.View = WF.View.Details
    flv.FullRowSelect = True
    flv.HideSelection = False
    flv.BorderStyle = WF.BorderStyle.FixedSingle
    flv.HeaderStyle = WF.ColumnHeaderStyle.Nonclickable
    flv.Columns.Add(u'参数名', 320)
    flv.Columns.Add(u'方式', 120)
    empty = WF.Label()
    empty.Text = u'还没有自定义字段。在上面输入或挑一个参数名，选好方式点「添加」。'
    empty.ForeColor = C_MUTED
    empty.Height = 28

    def _mode_text(m):
        return dict(FIELD_MODES).get(m, m)

    def _refill(sel=-1):
        flv.Items.Clear()
        for x in fields:
            flv.Items.Add(WF.ListViewItem(System.Array[System.String]([x[u'name'], _mode_text(x[u'mode'])])))
        if 0 <= sel < flv.Items.Count:
            flv.Items[sel].Selected = True
        empty.Visible = not fields

    def _sel():
        return flv.SelectedIndices[0] if flv.SelectedIndices.Count else -1

    def _on_add(s, a):
        n = (cb_name.Text or u'').strip()
        if not n:
            return
        m = FIELD_MODES[max(cb_mode.SelectedIndex, 0)][0]
        for x in fields:
            if x[u'name'] == n and x[u'mode'] == m:
                return
        fields.append({u'name': n, u'mode': m})
        cb_name.Text = u''
        _refill(len(fields) - 1)

    def _move(d):
        i = _sel()
        j = i + d
        if i < 0 or j < 0 or j >= len(fields):
            return
        fields[i], fields[j] = fields[j], fields[i]
        _refill(j)

    def _del():
        i = _sel()
        if i >= 0:
            del fields[i]
            _refill(min(i, len(fields) - 1))

    def _toggle():
        i = _sel()
        if i >= 0:
            fields[i][u'mode'] = u'sum' if fields[i][u'mode'] == u'group' else u'group'
            _refill(i)
    b_add.Click += System.EventHandler(_on_add)
    for t, cb in ((u'上移', lambda: _move(-1)), (u'下移', lambda: _move(1)), (u'切换方式', _toggle), (u'删除', _del)):
        b = WF.Button()
        b.Text = t
        b.Size = SD.Size(96, 30)
        b.Margin = WF.Padding(0, 0, 0, 6)
        b.Click += (lambda s, a, cb=cb: cb())
        side.Controls.Add(b)
    _dock(p2, addbar, WF.DockStyle.Top)
    _dock(p2, empty, WF.DockStyle.Top)
    _dock(p2, side, WF.DockStyle.Right)
    _dock(p2, flv, WF.DockStyle.Fill)
    _refill()

    # ---- ③ 井
    p3 = _page(u'井')
    _intro(p3, u'井深、深井和井体积怎么取。', 30)
    t_dp = _labeled(p3, u'井深参数名（按顺序找）', WF.TextBox(),
                    u'逗号分隔。每口井按顺序找第一个有值的参数（实例优先，其次类型）作为井深。')
    t_dp.Text = u', '.join(_u(x) for x in DEPTH_CFG.get(u'params', []))
    t_deep = _labeled(p3, u'深井阈值 (m)', WF.TextBox(), u'井深达到这个值的列进「深井」标签页，可在模型里一键选中。')
    t_deep.Text = u'%g' % float(DEPTH_CFG.get(u'deep_m', 4.0))
    t_vol = _labeled(p3, u'井体积参数名（按顺序找）', WF.TextBox(),
                     u'逗号分隔。族里有这些参数就直接用；都没有就按模型实体算（井壁、底板等实心部分，不含井内空腔）。')
    t_vol.Text = u', '.join(_u(x) for x in QCFG.get(u'well_vol_params', []))

    # ---- ③ 显示的表格
    p5 = _page(u'显示的表格')
    _intro(p5, u'勾上的表在结果窗口里显示（导出 Excel 也只导这些）。默认显示井明细、排管导管、管道、钢筋、混凝土；'
               u'在「统计范围」里另加的类别（风管等）各有一张表，也在这里选。', 46)
    hid = set(QCFG.get(u'tables_hidden') or [])
    tnames = list(TABLE_ORDER)
    for k, l in rows:
        if k.startswith('x:') and on[k] and l not in tnames:
            tnames.insert(tnames.index(u'管道') + 1, l)
    clb = WF.CheckedListBox()
    clb.CheckOnClick = True
    clb.BorderStyle = WF.BorderStyle.FixedSingle
    clb.IntegralHeight = False
    for x in tnames:
        clb.Items.Add(x, x not in hid)
    _dock(p5, clb, WF.DockStyle.Fill)
    tabs.TabPages.Remove(p5)
    tabs.TabPages.Insert(1, p5)               # 放在「统计范围」后面

    # ---- ④ 楼板排除
    p4 = _page(u'楼板排除')
    _intro(p4, u'场地里的道路、绿化、开挖范围这类楼板不是结构混凝土，按下面的规则排除，结果里「已排除」标签页会列出来。', 44)
    ex = _exclude_rules()
    t_kw = _labeled(p4, u'类型名含这些字就排除', WF.TextBox(), u'逗号分隔。')
    t_kw.Text = u', '.join(_u(x) for x in ex.get(u'floor_keywords', []))
    c_ns = WF.CheckBox()
    c_ns.Text = u'「结构」没勾选的楼板也排除'
    c_ns.AutoSize = True
    _labeled(p4, u'非结构楼板', c_ns)
    c_ns.Checked = bool(ex.get(u'skip_nonstructural', True))

    # ---- 底部按钮
    foot = WF.Panel()
    foot.Height = 52
    foot.Padding = WF.Padding(12, 10, 12, 10)
    rb = WF.FlowLayoutPanel()
    rb.FlowDirection = WF.FlowDirection.RightToLeft
    rb.WrapContents = False
    rb.AutoSize = True
    rb.AutoSizeMode = WF.AutoSizeMode.GrowAndShrink
    result = [False]

    def _btn(parent, text, cb, primary=False):
        b = WF.Button()
        b.Text = text
        b.AutoSize = True
        b.MinimumSize = SD.Size(92, 32)
        b.Margin = WF.Padding(6, 0, 0, 0)
        b.FlatStyle = WF.FlatStyle.Flat
        b.FlatAppearance.BorderColor = SD.Color.FromArgb(210, 214, 220)
        if primary:
            b.BackColor = C_ACCENT
            b.ForeColor = SD.Color.White
            b.FlatAppearance.BorderColor = C_ACCENT
        b.Click += (lambda s, a: cb())
        parent.Controls.Add(b)
        return b

    def _save():
        try:
            deep = float((t_deep.Text or u'').strip())
            if deep < 0 or deep > 100:
                raise ValueError()
        except Exception:
            WF.MessageBox.Show(u'「深井阈值」要填 0–100 之间的数字（米）。', TITLE)
            tabs.SelectedTab = p3
            return
        sc = dict((k, bool(on[k])) for k, l, b in GROUPS if k != 'well')
        sc['well'] = True
        cfg = {u'scope': sc,
               u'well_off': [k[5:] for k, l in rows if k.startswith(u'well:') and not on[k]],
               u'extra_cats': [k[2:] for k, l in rows if k.startswith('x:') and on[k]],
               u'fields': fields,
               u'tables_hidden': [x for i, x in enumerate(tnames) if not clb.GetItemChecked(i)],
               u'well_vol_params': _split_list(t_vol.Text)}
        _qcfg_save(cfg)
        d = dict(DEPTH_DEFAULTS)
        d.update(DEPTH_CFG)
        d[u'params'] = _split_list(t_dp.Text) or list(DEPTH_DEFAULTS[u'params'])
        d[u'deep_m'] = deep
        with io.open(DEPTH_SET, 'w', encoding='utf-8') as fp:
            fp.write(json.dumps(d, ensure_ascii=False, indent=2))
        DEPTH_CFG.clear()
        DEPTH_CFG.update(d)
        e = dict(EXCLUDE_DEFAULT)
        e[u'floor_keywords'] = _split_list(t_kw.Text)
        e[u'skip_nonstructural'] = bool(c_ns.Checked)
        with io.open(EXCLUDE_FILE, 'w', encoding='utf-8') as fp:
            fp.write(json.dumps(e, ensure_ascii=False, indent=2))
        _EXCL.clear()
        result[0] = True
        f.Close()

    def _defaults():
        if WF.MessageBox.Show(u'把统计范围、自定义字段、井和楼板排除的设置都恢复成默认？（点保存后才生效）', TITLE,
                              WF.MessageBoxButtons.YesNo) != WF.DialogResult.Yes:
            return
        for k, l in rows:
            on[k] = (k[2:] in QTO_DEFAULTS[u'extra_cats']) if k.startswith('x:') else True
        del fields[:]
        _refill()
        t_dp.Text = u', '.join(DEPTH_DEFAULTS[u'params'])
        t_deep.Text = u'%g' % DEPTH_DEFAULTS[u'deep_m']
        t_vol.Text = u', '.join(QTO_DEFAULTS[u'well_vol_params'])
        t_kw.Text = u', '.join(EXCLUDE_DEFAULT[u'floor_keywords'])
        c_ns.Checked = bool(EXCLUDE_DEFAULT[u'skip_nonstructural'])
        for i, x in enumerate(tnames):
            clb.SetItemChecked(i, x not in QTO_DEFAULTS[u'tables_hidden'])
        _rebuild()

    _btn(rb, u'取消', f.Close)
    _btn(rb, u'保存', _save, primary=True)
    lb = WF.FlowLayoutPanel()
    lb.WrapContents = False
    lb.AutoSize = True
    lb.AutoSizeMode = WF.AutoSizeMode.GrowAndShrink
    _btn(lb, u'恢复默认', _defaults)
    _dock(foot, rb, WF.DockStyle.Right)
    _dock(foot, lb, WF.DockStyle.Left)
    _dock(f, foot, WF.DockStyle.Bottom)
    _dock(f, tabs, WF.DockStyle.Fill)
    _rebuild()
    ff_fit(f).ShowDialog()
    return result[0]


def main():
    try:
        _qcfg_load()
        got = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
        got = [e for e in got if _is_solid_elem(e)]
        state = {'scope': SCOPE_SEL if got else QCFG[u'last_scope'], 'cands': got or None, 'picked': got}
        while _show_window(state) == 'pick':
            got = _pick_elements()
            if got:                             # 按 Esc 或没框到，回到原来的范围
                state = {'scope': SCOPE_SEL, 'cands': got, 'picked': got}
    except Exception as e:
        forms.alert(u'提量过程发生异常：\n%s\n\n%s' % (e, traceback.format_exc()), title=TITLE)


if __name__ == '__main__':
    main()
