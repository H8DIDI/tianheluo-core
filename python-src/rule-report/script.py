# -*- coding: utf-8 -*-
__title__ = '细则检查\n报告'
__author__ = 'tianheluo'
__doc__ = ('把本单位的《模型检查细则》做成一张 Excel 表导进来，一键查命名、参数填写和模图一致，出带构件ID的问题报告。\n'
           '细则表一行一条：检查类型（命名/参数/模图一致）、对象（族、视图、图纸、管道…）、参数、条件（非空/等于/包含/正则/大于/介于…）、值、级别、条文。\n'
           '没有细则表可先导出模板照着改。结果双击定位，可导出 Excel、BCF、HTML。只读，不改模型。')

import re

# ============================================================
# 纯函数（离线测试见 tests/test_ref_ports.py）
# ============================================================
RR_COLS = [
    (u'id', (u'编号', u'序号', u'id')),
    (u'name', (u'检查项', u'检查内容', u'名称', u'规则')),
    (u'kind', (u'检查类型', u'类型', u'类别')),
    (u'obj', (u'对象', u'检查对象', u'类别/对象', u'构件类别')),
    (u'filter', (u'筛选', u'范围', u'族/类型名包含')),
    (u'param', (u'参数', u'参数名', u'属性')),
    (u'cond', (u'条件', u'判定', u'要求')),
    (u'value', (u'值', u'要求值', u'标准值')),
    (u'level', (u'级别', u'严重程度', u'等级')),
    (u'clause', (u'条文', u'条文/说明', u'说明', u'依据')),
]

RR_KINDS = {u'命名': u'name', u'名称': u'name', u'命名规则': u'name', u'name': u'name',
            u'参数': u'param', u'参数填写': u'param', u'属性': u'param', u'param': u'param',
            u'模图一致': u'draw', u'模图一致性': u'draw', u'图面': u'draw', u'draw': u'draw'}

RR_LEVELS = {u'违规': u'error', u'错误': u'error', u'严重': u'error', u'强制': u'error', u'error': u'error',
             u'缺数据': u'data', u'数据': u'data', u'data': u'data',
             u'提示': u'hint', u'建议': u'hint', u'一般': u'hint', u'hint': u'hint'}

RR_CONDS = (u'非空', u'为空', u'等于', u'不等于', u'包含', u'不包含', u'开头是', u'结尾是', u'正则', u'不匹配',
            u'大于', u'小于', u'大于等于', u'小于等于', u'介于', u'属于', u'不属于')

RR_COND_ALIAS = {u'不为空': u'非空', u'必填': u'非空', u'=': u'等于', u'==': u'等于', u'!=': u'不等于', u'<>': u'不等于',
                 u'含': u'包含', u'不含': u'不包含', u'以…开头': u'开头是', u'开头': u'开头是', u'结尾': u'结尾是',
                 u'匹配': u'正则', u'符合正则': u'正则', u'>': u'大于', u'<': u'小于', u'>=': u'大于等于', u'≥': u'大于等于',
                 u'<=': u'小于等于', u'≤': u'小于等于', u'范围': u'介于', u'在…之间': u'介于', u'在列表中': u'属于'}

# 模图一致内置检查项（检查项一栏写这些名字之一）
RR_DRAW = [
    (u'dim_override', u'尺寸文字被改写', u'尺寸标注的数值被手工替换，图上数字和模型不一致。'),
    (u'tag_blank', u'标记空值或问号', u'标记显示「?」或空白，说明构件对应参数没填。'),
    (u'text_number', u'手写数值文字', u'图上用文字手写管径/标高/坡度，模型改了文字不会跟着变。'),
    (u'view_unplaced', u'视图未上图纸', u'平面/剖面/详图视图没有放到任何图纸上。'),
    (u'sheet_empty', u'空图纸', u'图纸上一个视图、明细表都没有。'),
]
RR_TEXT_NUMBER = u'(DN\\s?\\d+|De\\s?\\d+|Φ\\s?\\d+|φ\\s?\\d+|[iI]\\s?=\\s?[0-9.]+|[±+-]\\d+\\.\\d{2,3}|[hH]\\s?=\\s?-?\\d)'

# 命名对象（对象一栏）
RR_NAME_OBJS = [u'族', u'类型', u'视图', u'视图样板', u'图纸', u'标高', u'轴网', u'材质', u'工作集', u'房间', u'系统', u'明细表', u'链接']

RR_SAMPLE = [
    [u'编号', u'检查项', u'检查类型', u'对象', u'筛选', u'参数', u'条件', u'值', u'级别', u'条文/说明'],
    [u'N-01', u'族名不得带副本/数字尾巴', u'命名', u'族', u'', u'', u'不匹配', u'副本|Copy|复制|\\s\\d+$', u'违规', u'单位细则 2.1 族命名'],
    [u'N-02', u'视图名不得带副本', u'命名', u'视图', u'', u'', u'不匹配', u'副本|Copy|复制', u'违规', u'单位细则 3.2 视图命名'],
    [u'N-03', u'图号格式', u'命名', u'图纸', u'', u'图号', u'正则', u'^[A-Z]{1,4}-?\\d{2,3}', u'提示', u'单位细则 4.1 图号「专业代号-序号」'],
    [u'N-04', u'图名不能为空或默认值', u'命名', u'图纸', u'', u'图名', u'不匹配', u'^(未命名|Unnamed|)$', u'违规', u'单位细则 4.2'],
    [u'N-05', u'工作集不能用默认名', u'命名', u'工作集', u'', u'', u'不属于', u'工作集1/Workset1', u'提示', u'单位细则 1.3'],
    [u'N-06', u'材质名不得带副本', u'命名', u'材质', u'', u'', u'不包含', u'副本', u'提示', u'单位细则 2.5'],
    [u'P-01', u'项目名称必填', u'参数', u'项目信息', u'', u'项目名称', u'非空', u'', u'缺数据', u'单位细则 1.1'],
    [u'P-02', u'管道系统类型必填', u'参数', u'管道', u'', u'RBS_PIPING_SYSTEM_TYPE_PARAM', u'非空', u'', u'缺数据', u'单位细则 5.1'],
    [u'P-03', u'风管系统类型必填', u'参数', u'风管', u'', u'RBS_DUCT_SYSTEM_TYPE_PARAM', u'非空', u'', u'缺数据', u'单位细则 5.1'],
    [u'P-04', u'管道坡度（排水管）', u'参数', u'管道', u'排水', u'坡度', u'大于等于', u'0.3%', u'提示', u'GB 50015 排水横管坡度'],
    [u'P-05', u'房间名称必填', u'参数', u'房间', u'', u'ROOM_NAME', u'非空', u'', u'缺数据', u'单位细则 6.1'],
    [u'D-01', u'尺寸文字被改写', u'模图一致', u'', u'', u'', u'', u'', u'违规', u'单位细则 7.1 模图一致'],
    [u'D-02', u'标记空值或问号', u'模图一致', u'', u'', u'', u'', u'', u'违规', u'单位细则 7.2'],
    [u'D-03', u'手写数值文字', u'模图一致', u'', u'', u'', u'', u'', u'提示', u'单位细则 7.3 数值用标记不用文字'],
    [u'D-04', u'视图未上图纸', u'模图一致', u'', u'', u'', u'', u'', u'提示', u'单位细则 7.4'],
    [u'D-05', u'空图纸', u'模图一致', u'', u'', u'', u'', u'', u'提示', u'单位细则 7.5'],
]

RR_HELP = [
    [u'栏目', u'怎么填'],
    [u'检查类型', u'命名 / 参数 / 模图一致'],
    [u'对象', u'命名：' + u'、'.join(RR_NAME_OBJS) + u'。参数：Revit 类别名（管道、风管、门、墙、房间、项目信息…）或 OST_ 开头的内置类别名，「全部构件」= 所有类别。模图一致：留空。'],
    [u'筛选', u'可选。只查族名/类型名里含这段字的构件，多个用逗号分隔（任一即可）。'],
    [u'参数', u'参数名（实例找不到会找类型），也可写内置参数名如 ALL_MODEL_MARK。命名检查时：图纸可填「图号」或「图名」，其他对象留空 = 名称。'],
    [u'条件', u'、'.join(RR_CONDS) + u'。介于写「a~b」；属于写「甲/乙/丙」。'],
    [u'值', u'和条件配合。数值比较会取文字里的第一个数（150 mm → 150；0.3% → 0.3）。正则按 Python 语法，部分匹配。'],
    [u'级别', u'违规 / 缺数据 / 提示'],
    [u'模图一致', u'检查项写：' + u'、'.join(d[1] for d in RR_DRAW) + u'。手写数值文字的「值」可填自己的正则。'],
]


def rr_cell(v):
    if v is None:
        return u''
    if isinstance(v, float) and v == int(v):
        v = int(v)
    return (u'%s' % v).strip()


def rr_header_map(row):
    """表头行 → {键: 列号}；认不出检查类型/对象两栏返回 None。"""
    m = {}
    cells = [rr_cell(c).replace(u' ', u'') for c in row]
    for key, names in RR_COLS:
        for i, c in enumerate(cells):
            if c in names or c.lower() in names:
                m[key] = i
                break
    if u'kind' not in m or (u'obj' not in m and u'name' not in m):
        return None
    return m


def rr_norm_cond(c):
    c = rr_cell(c)
    c = RR_COND_ALIAS.get(c, c)
    return c if c in RR_CONDS else (u'' if not c else None)


def rr_parse_rules(table):
    """二维表 → (规则列表, 问题列表)。规则：{id,name,kind,obj,filter,param,cond,value,level,clause,row}。"""
    rules, errs = [], []
    hm, start = None, 0
    for i, row in enumerate(table[:15]):
        hm = rr_header_map(row)
        if hm:
            start = i + 1
            break
    if not hm:
        return [], [u'没找到表头（至少要有「检查类型」和「对象」两栏）。']

    def g(row, k):
        i = hm.get(k)
        return rr_cell(row[i]) if i is not None and i < len(row) else u''
    for n, row in enumerate(table[start:]):
        rn = start + n + 1
        kind_t = g(row, u'kind')
        if not kind_t and not g(row, u'name'):
            continue
        kind = RR_KINDS.get(kind_t)
        if kind is None:
            errs.append(u'第 %d 行：检查类型「%s」不认识（命名/参数/模图一致）。' % (rn, kind_t))
            continue
        r = {u'id': g(row, u'id') or (u'R%d' % rn), u'name': g(row, u'name'), u'kind': kind, u'obj': g(row, u'obj'),
             u'filter': g(row, u'filter'), u'param': g(row, u'param'), u'value': g(row, u'value'),
             u'level': RR_LEVELS.get(g(row, u'level'), u'error'), u'clause': g(row, u'clause'), u'row': rn}
        if kind == u'draw':
            key = rr_draw_key(r[u'name'] or r[u'obj'])
            if key is None:
                errs.append(u'第 %d 行：模图一致检查项「%s」不认识，可选：%s。' % (rn, r[u'name'], u'、'.join(d[1] for d in RR_DRAW)))
                continue
            r[u'draw'] = key
            r[u'cond'] = u''
        else:
            cond = rr_norm_cond(g(row, u'cond'))
            if cond is None:
                errs.append(u'第 %d 行：条件「%s」不认识。' % (rn, g(row, u'cond')))
                continue
            r[u'cond'] = cond or u'非空'
            if not r[u'obj']:
                errs.append(u'第 %d 行：没填对象。' % rn)
                continue
            if kind == u'name' and r[u'obj'] not in RR_NAME_OBJS:
                errs.append(u'第 %d 行：命名对象「%s」不认识，可选：%s。' % (rn, r[u'obj'], u'、'.join(RR_NAME_OBJS)))
                continue
            if r[u'cond'] in (u'正则', u'不匹配'):
                try:
                    re.compile(r[u'value'])
                except Exception as ex:
                    errs.append(u'第 %d 行：正则写错了（%s）。' % (rn, ex))
                    continue
        if not r[u'name']:
            r[u'name'] = r[u'id']
        rules.append(r)
    return rules, errs


def rr_draw_key(text):
    t = rr_cell(text)
    for k, name, _d in RR_DRAW:
        if t == name or t == k or (t and (t in name or name in t)):
            return k
    return None


def rr_num(s):
    m = re.search(u'-?\\d+(?:\\.\\d+)?', u'%s' % (s if s is not None else u''))
    return float(m.group(0)) if m else None


def rr_split(v):
    return [x.strip() for x in re.split(u'[/、,，;；|]', v or u'') if x.strip()]


def rr_range(v):
    p = [x for x in re.split(u'\\s*(?:~|～|至|到|—|,|，)\\s*', v or u'') if x.strip()]
    if len(p) != 2:
        return None, None
    return rr_num(p[0]), rr_num(p[1])


def rr_cond_text(cond, value):
    if cond in (u'非空', u'为空'):
        return cond
    return u'%s %s' % (cond, value)


def rr_eval(cond, value, text):
    """判定一条：返回 True=合格，False=不合格，None=没法比（比如要数值却不是数）。"""
    t = rr_cell(text)
    v = value or u''
    if cond == u'非空':
        return bool(t) and t not in (u'?', u'？')
    if cond == u'为空':
        return not t
    if cond == u'等于':
        a, b = rr_num(t), rr_num(v)
        if a is not None and b is not None and (re.match(u'^\\s*-?\\d+(?:\\.\\d+)?\\s*$', v) or
                                                re.sub(u'[-\\d.\\s]', u'', t) == re.sub(u'[-\\d.\\s]', u'', v)):
            return abs(a - b) < 1e-9
        return t == v
    if cond == u'不等于':
        return not rr_eval(u'等于', v, t)
    if cond == u'包含':
        return any(x in t for x in rr_split(v) or [v])
    if cond == u'不包含':
        return not any(x in t for x in rr_split(v) or [v])
    if cond == u'开头是':
        return any(t.startswith(x) for x in rr_split(v) or [v])
    if cond == u'结尾是':
        return any(t.endswith(x) for x in rr_split(v) or [v])
    if cond == u'正则':
        return re.search(v, t) is not None
    if cond == u'不匹配':
        return re.search(v, t) is None
    if cond == u'属于':
        return t in rr_split(v)
    if cond == u'不属于':
        return t not in rr_split(v)
    a = rr_num(t)
    if a is None:
        return None
    if cond == u'介于':
        lo, hi = rr_range(v)
        if lo is None or hi is None:
            return None
        return min(lo, hi) - 1e-9 <= a <= max(lo, hi) + 1e-9
    b = rr_num(v)
    if b is None:
        return None
    if cond == u'大于':
        return a > b + 1e-9
    if cond == u'小于':
        return a < b - 1e-9
    if cond == u'大于等于':
        return a >= b - 1e-9
    if cond == u'小于等于':
        return a <= b + 1e-9
    return None


def rr_filter_ok(flt, name):
    ks = rr_split(flt)
    return not ks or any(k in (name or u'') for k in ks)


def rr_text_numbers(text, pattern=None):
    try:
        return [m.group(0) for m in re.finditer(pattern or RR_TEXT_NUMBER, text or u'')]
    except Exception:
        return []


def rr_read_csv_text(text):
    import csv
    import io as _io
    return [row for row in csv.reader(_io.StringIO(text))]


# ============================================================
# Revit
# ============================================================
import os
import io
import json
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
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py
# @include _shared/code_rules.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = u'细则检查报告'
DOCS = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), u'KaifaTools')
SETTINGS = os.path.join(DOCS, u'细则检查设置.json')

# @include _shared/code_probe.py


def load_cfg():
    try:
        with io.open(SETTINGS, 'r', encoding='utf-8-sig') as f:
            return json.load(f)
    except Exception:
        return {}


def save_cfg(d):
    try:
        if not os.path.isdir(DOCS):
            os.makedirs(DOCS)
        with io.open(SETTINGS, 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def read_table(path):
    low = path.lower()
    if low.endswith(u'.xlsx') or low.endswith(u'.xlsm'):
        sheets = xlsx_read(path)
        for _name, rows in sheets:
            for row in rows[:15]:
                if rr_header_map(row):
                    return rows
        return sheets[0][1] if sheets else []
    raw = io.open(path, 'rb').read()
    for enc in ('utf-8-sig', 'gbk'):
        try:
            return rr_read_csv_text(raw.decode(enc))
        except Exception:
            continue
    return []


def export_template():
    p = forms.save_file(file_ext='xlsx', default_name=u'模型检查细则模板.xlsx')
    if not p:
        return
    xlsx_write(p, [(u'细则', RR_SAMPLE, {u'widths': [8, 26, 10, 10, 10, 30, 10, 30, 8, 30], u'header_rows': 1}),
                   (u'填写说明', RR_HELP, {u'widths': [12, 110], u'header_rows': 1})])
    forms.alert(u'模板已保存：\n%s\n\n照着改成本单位的细则，再用「导入细则表检查」。' % p, title=TITLE)


# ------------------------------------------------------------------ 取对象
def eid_int(e):
    try:
        return thl_eid(e.Id)
    except Exception:
        return -1


def name_items(obj, param):
    """命名检查对象 → [(eid, 标签, 文字)]。"""
    out = []
    col = DB.FilteredElementCollector
    if obj == u'族':
        for f in col(doc).OfClass(DB.Family):
            out.append((eid_int(f), u'族 ' + f.Name, f.Name))
    elif obj == u'类型':
        for t in col(doc).WhereElementIsElementType():
            try:
                if t.Category is None:
                    continue
                n = DB.Element.Name.GetValue(t)
                fam = getattr(t, 'FamilyName', u'') or u''
            except Exception:
                continue
            out.append((eid_int(t), u'类型 %s : %s' % (fam, n), n))
    elif obj in (u'视图', u'视图样板'):
        want_tpl = obj == u'视图样板'
        for v in col(doc).OfClass(DB.View):
            try:
                if v.IsTemplate != want_tpl or isinstance(v, DB.ViewSheet) or isinstance(v, DB.ViewSchedule):
                    continue
                if v.ViewType in (DB.ViewType.ProjectBrowser, DB.ViewType.SystemBrowser, DB.ViewType.Internal, DB.ViewType.Undefined):
                    continue
            except Exception:
                continue
            out.append((eid_int(v), obj + u' ' + v.Name, v.Name))
    elif obj == u'明细表':
        for v in col(doc).OfClass(DB.ViewSchedule):
            try:
                if v.IsTemplate or v.IsTitleblockRevisionSchedule:
                    continue
            except Exception:
                pass
            out.append((eid_int(v), u'明细表 ' + v.Name, v.Name))
    elif obj == u'图纸':
        for s in col(doc).OfClass(DB.ViewSheet):
            try:
                if s.IsPlaceholder:
                    continue
            except Exception:
                pass
            txt = s.SheetNumber if param in (u'图号', u'编号', u'SheetNumber') else s.Name
            out.append((eid_int(s), u'图纸 %s %s' % (s.SheetNumber, s.Name), txt))
    elif obj == u'标高':
        for e in col(doc).OfClass(DB.Level):
            out.append((eid_int(e), u'标高 ' + e.Name, e.Name))
    elif obj == u'轴网':
        for e in col(doc).OfClass(DB.Grid):
            out.append((eid_int(e), u'轴网 ' + e.Name, e.Name))
    elif obj == u'材质':
        for e in col(doc).OfClass(DB.Material):
            out.append((eid_int(e), u'材质 ' + e.Name, e.Name))
    elif obj == u'工作集':
        try:
            if doc.IsWorkshared:
                for w in DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset):
                    out.append((-1, u'工作集 ' + w.Name, w.Name))
        except Exception:
            pass
    elif obj == u'房间':
        for e in col(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
            p = e.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
            n = p.AsString() if p is not None else u''
            out.append((eid_int(e), u'房间 %s %s' % (getattr(e, 'Number', u''), n or u''), n or u''))
    elif obj == u'系统':
        try:
            for e in col(doc).OfClass(DB.MEPSystem):
                out.append((eid_int(e), u'系统 ' + e.Name, e.Name))
        except Exception:
            pass
    elif obj == u'链接':
        for e in col(doc).OfClass(DB.RevitLinkType):
            out.append((eid_int(e), u'链接 ' + e.Name, e.Name))
    if param and obj not in (u'图纸',) and param not in (u'名称', u'名字', u'Name'):
        # 命名对象按参数取文字（比如 标高 的「立面」）
        res = []
        for eid, lab, _t in out:
            e = doc.GetElement(thl_make_eid(eid)) if eid >= 0 else None
            if e is None:
                continue
            found, val = param_value(e, param)
            res.append((eid, lab, rr_cell(val) if found else u''))
        return res
    return out


_CAT_CACHE = {}


def find_cats(obj):
    """对象文字 → 类别列表；「全部构件」返回 None。"""
    if obj in (u'全部构件', u'全部', u'所有构件'):
        return None
    if obj in _CAT_CACHE:
        return _CAT_CACHE[obj]
    found = []
    names = rr_split(obj) or [obj]
    for n in names:
        if n == u'项目信息':
            n = u'OST_ProjectInformation'
        bic = getattr(DB.BuiltInCategory, n, None) if n.startswith(u'OST_') else None
        for c in doc.Settings.Categories:
            try:
                if (bic is not None and thl_eid(c.Id) == int(bic)) or c.Name == n:
                    found.append(c)
                    break
            except Exception:
                continue
        else:
            if bic is not None:
                try:
                    c = DB.Category.GetCategory(doc, bic)
                    if c is not None:
                        found.append(c)
                except Exception:
                    pass
    _CAT_CACHE[obj] = found
    return found


def param_value(e, pname):
    bips = (pname,) if re.match(u'^[A-Z][A-Z0-9_]+$', pname or u'') else ()
    if pname in (u'名称', u'名字', u'Name'):
        try:
            return True, e.Name
        except Exception:
            return False, None
    return cp_param(e, [pname], bips)


def elems_of(obj):
    cats = find_cats(obj)
    if cats is None:
        for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
            try:
                if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model and not isinstance(e, DB.ElementType):
                    yield e
            except Exception:
                continue
        return
    for c in cats:
        for e in DB.FilteredElementCollector(doc).OfCategoryId(c.Id).WhereElementIsNotElementType():
            yield e


# ------------------------------------------------------------------ 检查
def run_name(r, out):
    for eid, lab, txt in name_items(r[u'obj'], r[u'param']):
        if not rr_filter_ok(r[u'filter'], lab):
            continue
        ok = rr_eval(r[u'cond'], r[u'value'], txt)
        if ok:
            continue
        out.append(cr_row(r[u'name'], eid, lab, level=r[u'level'], clause=r[u'clause'], cat=r[u'obj'],
                          measured_text=txt or u'（空）', required_text=rr_cond_text(r[u'cond'], r[u'value']),
                          note=u'%s：%s' % (r[u'id'], u'没法比较' if ok is None else u'不符合')))


def run_param(r, out, miss):
    cats = find_cats(r[u'obj'])
    if cats is not None and not cats:
        miss.append(u'%s：对象「%s」在本模型里找不到这个类别。' % (r[u'id'], r[u'obj']))
        return
    n_found = 0
    for e in elems_of(r[u'obj']):
        lab = cp_label(e, e.Category.Name if e.Category is not None else u'')
        if r[u'filter'] and not rr_filter_ok(r[u'filter'], cp_name(e)):
            continue
        found, val = param_value(e, r[u'param'])
        if not found:
            out.append(cr_row(r[u'name'], eid_int(e), lab, level=u'data', clause=r[u'clause'], cat=r[u'obj'],
                              measured_text=u'（没有此参数）', required_text=rr_cond_text(r[u'cond'], r[u'value']),
                              note=u'%s：构件上找不到参数「%s」' % (r[u'id'], r[u'param'])))
            continue
        n_found += 1
        txt = rr_cell(val)
        ok = rr_eval(r[u'cond'], r[u'value'], txt)
        if ok:
            continue
        out.append(cr_row(r[u'name'], eid_int(e), lab, level=r[u'level'], clause=r[u'clause'], cat=r[u'obj'],
                          measured_text=txt or u'（空）', required_text=rr_cond_text(r[u'cond'], r[u'value']),
                          note=u'%s：%s' % (r[u'id'], u'不是数值，没法比较' if ok is None else u'不符合')))


def owner_view_name(e):
    try:
        v = doc.GetElement(e.OwnerViewId)
        return v.Name if v is not None else u''
    except Exception:
        return u''


def run_draw(r, out):
    k = r[u'draw']
    lv, cl = r[u'level'], r[u'clause']
    col = DB.FilteredElementCollector
    if k == u'dim_override':
        for d in col(doc).OfClass(DB.Dimension):
            vals = []
            try:
                if d.NumberOfSegments > 0:
                    for s in d.Segments:
                        if s.ValueOverride:
                            vals.append((s.ValueString, s.ValueOverride))
                elif d.ValueOverride:
                    vals.append((d.ValueString, d.ValueOverride))
            except Exception:
                continue
            for real, shown in vals:
                out.append(cr_row(r[u'name'], eid_int(d), u'尺寸标注（%s）' % owner_view_name(d), level=lv, clause=cl, cat=u'尺寸标注',
                                  measured_text=u'图上写 %s' % shown, required_text=u'模型实际 %s' % (real or u''),
                                  note=u'%s：尺寸文字被手工替换' % r[u'id']))
    elif k == u'tag_blank':
        for t in col(doc).OfClass(DB.IndependentTag):
            try:
                txt = t.TagText
            except Exception:
                continue
            if txt is None or txt.strip() in (u'', u'?', u'？'):
                out.append(cr_row(r[u'name'], eid_int(t), u'标记（%s）' % owner_view_name(t), level=lv, clause=cl, cat=u'标记',
                                  measured_text=txt.strip() if txt else u'（空）', required_text=u'显示参数值',
                                  note=u'%s：被标记构件对应参数没填' % r[u'id']))
    elif k == u'text_number':
        pat = r[u'value'] or None
        for t in col(doc).OfClass(DB.TextNote):
            try:
                hits = rr_text_numbers(t.Text, pat)
            except Exception:
                continue
            if hits:
                out.append(cr_row(r[u'name'], eid_int(t), u'文字（%s）' % owner_view_name(t), level=lv, clause=cl, cat=u'文字',
                                  measured_text=u'、'.join(hits[:5]), required_text=u'用标记/标注',
                                  note=u'%s：%s' % (r[u'id'], (t.Text or u'').strip()[:60])))
    elif k == u'view_unplaced':
        placed = set()
        for vp in col(doc).OfClass(DB.Viewport):
            placed.add(thl_eid(vp.ViewId))
        kinds = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.Section, DB.ViewType.Elevation,
                 DB.ViewType.Detail, DB.ViewType.DraftingView, DB.ViewType.AreaPlan, DB.ViewType.EngineeringPlan)
        for v in col(doc).OfClass(DB.View):
            try:
                if v.IsTemplate or v.ViewType not in kinds or thl_eid(v.Id) in placed:
                    continue
                dep = v.GetPrimaryViewId()
            except Exception:
                continue
            out.append(cr_row(r[u'name'], eid_int(v), u'视图 ' + v.Name, level=lv, clause=cl, cat=u'视图',
                              measured_text=u'未上图纸', required_text=u'放到图纸上或删掉',
                              note=u'%s：%s' % (r[u'id'], u'从属视图' if dep is not None and thl_eid(dep) > 0 else u'')))
    elif k == u'sheet_empty':
        sched = set()
        for si in col(doc).OfClass(DB.ScheduleSheetInstance):
            try:
                if not si.IsTitleblockRevisionSchedule:
                    sched.add(thl_eid(si.OwnerViewId))
            except Exception:
                sched.add(thl_eid(si.OwnerViewId))
        for s in col(doc).OfClass(DB.ViewSheet):
            try:
                if s.IsPlaceholder or s.GetAllPlacedViews().Count > 0 or thl_eid(s.Id) in sched:
                    continue
            except Exception:
                continue
            out.append(cr_row(r[u'name'], eid_int(s), u'图纸 %s %s' % (s.SheetNumber, s.Name), level=lv, clause=cl, cat=u'图纸',
                              measured_text=u'0 个视图', required_text=u'至少 1 个视图', note=r[u'id']))


def run_all(rules):
    rows, miss = [], []
    with forms.ProgressBar(title=TITLE + u'  {value}/{max_value}', cancellable=True) as pb:
        for i, r in enumerate(rules):
            if pb.cancelled:
                break
            try:
                if r[u'kind'] == u'name':
                    run_name(r, rows)
                elif r[u'kind'] == u'param':
                    run_param(r, rows, miss)
                else:
                    run_draw(r, rows)
            except Exception as ex:
                miss.append(u'%s：检查出错（%s）' % (r[u'id'], ex))
            pb.update_progress(i + 1, len(rules))
    return rows, miss


def main():
    cfg = load_cfg()
    last = cfg.get(u'path', u'')
    ops = [u'导入细则表检查（Excel / CSV）', u'用内置示例细则检查', u'导出细则模板（Excel）']
    if last and os.path.isfile(last):
        ops.insert(0, u'用上次的细则：%s' % os.path.basename(last))
    op = forms.CommandSwitchWindow.show(ops, message=u'选择操作（只读，不改模型）')
    if not op:
        return
    if op.startswith(u'导出'):
        export_template()
        return
    if op.startswith(u'用内置'):
        table, src = RR_SAMPLE, u'内置示例细则'
    else:
        path = last if op.startswith(u'用上次') else forms.pick_file(file_ext='xlsx', title=u'选择细则表（.xlsx；CSV 也可）')
        if not path:
            return
        try:
            table = read_table(path)
        except Exception as ex:
            forms.alert(u'细则表读不了：%s\n（.xls 老格式请在 Excel 里另存为 .xlsx）' % ex, title=TITLE)
            return
        cfg[u'path'] = path
        save_cfg(cfg)
        src = os.path.basename(path)
    rules, errs = rr_parse_rules(table)
    if not rules:
        forms.alert(u'细则表里没读到可用的规则。\n' + u'\n'.join(errs[:15]), title=TITLE)
        return
    if errs:
        if not forms.alert(u'有 %d 行没法用，先跳过：\n%s\n\n继续检查其余 %d 条？' % (len(errs), u'\n'.join(errs[:12]), len(rules)),
                           title=TITLE, yes=True, no=True):
            return
    t0 = time.time()
    rows, miss = run_all(rules)
    cp_enrich(rows)
    order = {u'error': 0, u'data': 1, u'hint': 2}
    rows.sort(key=lambda r: (order.get(r[u'level'], 3), r[u'rule'], r[u'eid']))
    bl, _br = cr_summary(rows)
    head = u'细则：%s，共 %d 条。用时 %d 秒。违规 %d 条，缺数据 %d 条，提示 %d 条。' % (
        src, len(rules), time.time() - t0, bl.get(u'error', 0), bl.get(u'data', 0), bl.get(u'hint', 0))
    for m in miss:
        print(m)
    if miss:
        head += u'  另有 %d 条没查成（见输出窗口）。' % len(miss)
    if not rows:
        forms.alert(head + u'\n\n全部符合。', title=TITLE)
        return
    cp_results_window(TITLE, rows, head)


if __name__ == '__main__':
    main()
