# ---- rv_kit（天河落共用片段，打包时内联进脚本）-----------------------------------
# 出图与管理类插件共用：取名字、读写参数、静默事务、逐条处理并汇总、带搜索的勾选表、简单设置窗。
# 用法：脚本里先 import clr/System，from pyrevit import revit, DB, UI, forms，import System.Windows.Forms as WF、
#       System.Drawing as SD，再按顺序 include compat.py、form_fit.py、ui_kit.py、rv_kit.py。
import io as _rk_io
import os as _rk_os
import json as _rk_json
from System.Collections.Generic import List as _rk_List

RK_FT = 304.8
RK_BAD = '\\:{}[]|;<>?`~'


def rk_name(e):
    """任何图元 / 类型的名字；取不到返回空串。"""
    if e is None:
        return ''
    try:
        return DB.Element.Name.GetValue(e) or ''
    except Exception:
        try:
            return e.Name or ''
        except Exception:
            return ''


def rk_cat(e):
    try:
        return e.Category.Name if e.Category is not None else ''
    except Exception:
        return ''


def rk_type(e):
    t = e.Document.GetElement(e.GetTypeId())
    return t


def rk_type_name(e):
    t = rk_type(e)
    if t is None:
        return rk_name(e)
    fam = ''
    try:
        fam = t.FamilyName or ''
    except Exception:
        pass
    n = rk_name(t)
    return '%s：%s' % (fam, n) if fam and fam != n else n


def rk_ids(items):
    """图元、ElementId 或整数 → List[ElementId]。"""
    out = _rk_List[DB.ElementId]()
    for x in items:
        if isinstance(x, DB.ElementId):
            out.Add(x)
        elif hasattr(x, 'Id'):
            out.Add(x.Id)
        else:
            out.Add(thl_make_eid(x))
    return out


def rk_sel(uidoc):
    doc = uidoc.Document
    out = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    return [e for e in out if e is not None]


def rk_select(uidoc, items):
    uidoc.Selection.SetElementIds(rk_ids(items))


def rk_err(ex):
    return ('%s' % ex).strip().split('\n')[0][:160]


def rk_level(e):
    """构件所在标高（没有返回 None）。"""
    doc = e.Document
    try:
        l = doc.GetElement(e.LevelId)
        if isinstance(l, DB.Level):
            return l
    except Exception:
        pass
    for n in ('FAMILY_LEVEL_PARAM', 'INSTANCE_REFERENCE_LEVEL_PARAM', 'RBS_START_LEVEL_PARAM', 'SCHEDULE_LEVEL_PARAM', 'WALL_BASE_CONSTRAINT',
              'FAMILY_BASE_LEVEL_PARAM', 'STAIRS_BASE_LEVEL_PARAM', 'ROOF_BASE_LEVEL_PARAM'):
        b = getattr(DB.BuiltInParameter, n, None)
        p = e.get_Parameter(b) if b is not None else None
        if p is not None and p.StorageType == DB.StorageType.ElementId:
            l = doc.GetElement(p.AsElementId())
            if isinstance(l, DB.Level):
                return l
    return None


def rk_elems(doc, view=None):
    """模型构件实例（有类别、模型类、有几何包围盒），view 给了就只取这个视图里的。"""
    col = DB.FilteredElementCollector(doc, view.Id) if view is not None else DB.FilteredElementCollector(doc)
    out = []
    for e in col.WhereElementIsNotElementType():
        c = e.Category
        if c is None or c.CategoryType != DB.CategoryType.Model or e.ViewSpecific:
            continue
        if isinstance(e, (DB.RevitLinkInstance, DB.ImportInstance)) or not c.HasMaterialQuantities and thl_eid(c.Id) in _RK_NOISE:
            continue
        if e.get_BoundingBox(None) is None:
            continue
        out.append(e)
    return out


_RK_NOISE = set(thl_eid(thl_make_eid(b)) for b in [getattr(DB.BuiltInCategory, n, None) for n in (
    'OST_Lines', 'OST_Cameras', 'OST_SketchLines', 'OST_CenterLines', 'OST_Materials', 'OST_ProjectBasePoint', 'OST_SharedBasePoint',
    'OST_RoomSeparationLines', 'OST_MEPSpaceSeparationLines', 'OST_AreaSchemeLines', 'OST_SectionBox', 'OST_IOSModelGroups',
    'OST_DetailComponents', 'OST_HVAC_Zones', 'OST_RvtLinks')] if b is not None)


# ---- 参数 ----
def rk_pstr(p):
    """参数的显示文字：数字带单位格式，引用显示名字，空值是空串。"""
    if p is None:
        return ''
    st = p.StorageType
    if st == DB.StorageType.String:
        return p.AsString() or ''
    if st == DB.StorageType.ElementId:
        e = p.Element.Document.GetElement(p.AsElementId())
        return rk_name(e) if e is not None else (p.AsValueString() or '')
    if not p.HasValue:
        return ''
    s = p.AsValueString()
    if s:
        return s
    return '%s' % (p.AsInteger() if st == DB.StorageType.Integer else p.AsDouble())


def rk_pset(p, text):
    """按显示文字写参数。返回空串 = 成功（含本来就相同），否则是原因。"""
    if p is None:
        return '没有这个参数'
    if p.IsReadOnly:
        return '参数只读'
    text = '%s' % ('' if text is None else text)
    if rk_pstr(p) == text:
        return ''
    st = p.StorageType
    try:
        if st == DB.StorageType.String:
            return '' if p.Set(text) else 'Revit 没有接受'
        if st == DB.StorageType.Integer:
            t = text.strip()
            if t in ('是', '否'):
                return '' if p.Set(1 if t == '是' else 0) else 'Revit 没有接受'
            if t.lower() in ('yes', 'no', 'true', 'false'):
                return '' if p.Set(1 if t.lower() in ('yes', 'true') else 0) else 'Revit 没有接受'
            try:
                if p.SetValueString(t):
                    return ''
            except Exception:
                pass
            try:
                return '' if p.Set(int(float(t))) else 'Revit 没有接受'
            except ValueError:
                return '「%s」不是整数' % t
        if st == DB.StorageType.Double:
            return '' if p.SetValueString(text.strip()) else '「%s」不是有效数值' % text
        if st == DB.StorageType.ElementId:
            return '引用类参数不能按文字写'
    except Exception as ex:
        return rk_err(ex)
    return '不支持的参数'


def rk_pcopy(src, dst):
    """把一个参数的值原样搬到另一个；类型相同直接搬，不同按显示文字搬。返回空串 = 成功。"""
    if dst is None:
        return '目标没有这个参数'
    if dst.IsReadOnly:
        return '目标参数只读'
    st = src.StorageType
    try:
        if st == dst.StorageType and st != DB.StorageType.String and thl_spec_name(src.Definition) == thl_spec_name(dst.Definition):
            v = src.AsDouble() if st == DB.StorageType.Double else src.AsInteger() if st == DB.StorageType.Integer else src.AsElementId()
            return '' if dst.Set(v) else 'Revit 没有接受'
    except Exception as ex:
        return rk_err(ex)
    return rk_pset(dst, rk_pstr(src))


def rk_look(e, name, typ=True):
    """按名字取参数：先实例，再类型。"""
    p = e.LookupParameter(name)
    if p is None and typ:
        t = rk_type(e)
        p = t.LookupParameter(name) if t is not None else None
    return p


def rk_pnames(elems, writable=False, kind='both', texts=False, limit=300):
    """一批构件里出现的参数名（自然排序）。kind: inst / type / both；writable 只要可写的；texts 只要文字型。"""
    names, seen = set(), set()
    for e in list(elems)[:limit]:
        hosts = []
        if kind in ('inst', 'both'):
            hosts.append(e)
        if kind in ('type', 'both'):
            t = rk_type(e)
            if t is not None and thl_eid(t.Id) not in seen:
                seen.add(thl_eid(t.Id))
                hosts.append(t)
        for h in hosts:
            for p in h.Parameters:
                if writable and p.IsReadOnly:
                    continue
                if texts and p.StorageType != DB.StorageType.String:
                    continue
                if p.StorageType == getattr(DB.StorageType, 'None'):
                    continue
                names.add(p.Definition.Name)
    return sorted(names, key=natural_key)


# ---- 事务 ----
class _RkQuiet(DB.IFailuresPreprocessor):
    """收掉警告（计数），错误照常弹出。"""
    count = 0

    def PreprocessFailures(self, fa):
        for m in list(fa.GetFailureMessages()):
            if m.GetSeverity() == DB.FailureSeverity.Warning:
                _RkQuiet.count += 1
                fa.DeleteWarning(m)
        return DB.FailureProcessingResult.Continue


class RkTx(object):
    """with RkTx(doc, '名称')：正常提交、出错回滚；Revit 拒绝提交时抛错，不假装成功。"""
    def __init__(self, doc, name, dry=False):
        self.t = DB.Transaction(doc, name)
        self.dry = dry

    def __enter__(self):
        _RkQuiet.count = 0
        self.t.Start()
        o = self.t.GetFailureHandlingOptions()
        o.SetFailuresPreprocessor(_RkQuiet())
        self.t.SetFailureHandlingOptions(o)
        return self

    def __exit__(self, et, ev, tb):
        if et is not None or self.dry:
            if self.t.HasStarted() and not self.t.HasEnded():
                self.t.RollBack()
            return False
        if self.t.Commit() != DB.TransactionStatus.Committed:
            raise Exception('Revit 没有接受这次修改，已回滚。')
        return False


def rk_each(doc, title, items, fn, label, sub=True, bar=True):
    """一个事务里逐条处理：fn(item) 返回空 / None 算成功，返回文字算没成功的原因，抛错只回滚这一条。
    返回 (成功的 items, [失败说明])。取消时整批回滚，返回 ([], ['已取消…'])。"""
    items = list(items)
    done, bad = [], []
    pb = forms.ProgressBar(title='正在处理 {value}/{max_value}…', cancellable=True) if bar and len(items) > 20 else None
    t = RkTx(doc, title)
    t.__enter__()
    try:
        for i, it in enumerate(items):
            if pb is not None:
                if pb.cancelled:
                    t.t.RollBack()
                    return [], ['已取消，没有做任何修改']
                pb.update_progress(i, len(items))
            st = DB.SubTransaction(doc) if sub else None
            if st is not None:
                st.Start()
            try:
                why = fn(it)
                if why:
                    if st is not None:
                        st.RollBack()
                    bad.append('%s：%s' % (label(it), why))
                else:
                    if st is not None:
                        st.Commit()
                    done.append(it)
            except Exception as ex:
                if st is not None and st.HasStarted() and not st.HasEnded():
                    st.RollBack()
                bad.append('%s：%s' % (label(it), rk_err(ex)))
        if done:
            t.__exit__(None, None, None)
        else:
            t.t.RollBack()
    except Exception:
        if t.t.HasStarted() and not t.t.HasEnded():
            t.t.RollBack()
        raise
    finally:
        if pb is not None:
            pb.close()
    return done, bad


def rk_report(title, head, bad=(), tail=''):
    msg = head
    if bad:
        msg += '\n\n没处理 %d 条：\n%s' % (len(bad), '\n'.join(bad[:12]))
        if len(bad) > 12:
            msg += '\n……'
    if tail:
        msg += '\n\n' + tail
    forms.alert(msg, title=title)


# ---- 设置与文件 ----
def rk_cfg_path(name):
    from pyrevit import script as _s
    return _s.get_universal_data_file(name, 'json')


def rk_load(name, default):
    try:
        with _rk_io.open(rk_cfg_path(name), 'r', encoding='utf-8') as f:
            return _rk_json.load(f)
    except Exception:
        return default


def rk_save(name, data):
    try:
        with _rk_io.open(rk_cfg_path(name), 'w', encoding='utf-8') as f:
            f.write(_rk_json.dumps(data, ensure_ascii=False, indent=1))
        return True
    except Exception:
        return False


def rk_safe_file(s):
    for ch in '\\/:*?"<>|\r\n\t':
        s = s.replace(ch, '_')
    return s.strip(' .') or '未命名'


def rk_free(base, used, fmt='%s (%d)'):
    """不和 used 重名的名字，并记进 used。"""
    n, i = base, 2
    while n in used:
        n = fmt % (base, i)
        i += 1
    used.add(n)
    return n


def rk_view_name(base):
    for ch in RK_BAD:
        base = base.replace(ch, '-')
    return base.strip() or '视图'


def rk_view_names(doc):
    return set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))


def rk_sheets(doc):
    s = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet) if not v.IsPlaceholder]
    return sorted(s, key=lambda v: natural_key(v.SheetNumber))


def rk_views(doc, templates=False):
    """普通视图（不含图纸、明细表、系统内部视图）；templates=True 只要视图样板。"""
    skip = (DB.ViewType.ProjectBrowser, DB.ViewType.SystemBrowser, DB.ViewType.Internal, DB.ViewType.Undefined,
            DB.ViewType.DrawingSheet, DB.ViewType.Schedule, DB.ViewType.ColumnSchedule, DB.ViewType.PanelSchedule)
    out = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View) if v.IsTemplate == templates and v.ViewType not in skip]
    return sorted(out, key=lambda v: (RK_VT.get('%s' % v.ViewType, 'zz'), natural_key(v.Name)))


RK_VT = {'FloorPlan': '楼层平面', 'CeilingPlan': '天花板平面', 'EngineeringPlan': '结构平面', 'AreaPlan': '面积平面', 'Elevation': '立面',
         'Section': '剖面', 'Detail': '详图', 'ThreeD': '三维', 'DraftingView': '绘图视图', 'Legend': '图例', 'Schedule': '明细表',
         'DrawingSheet': '图纸', 'Rendering': '渲染', 'Walkthrough': '漫游'}


def rk_vlabel(v):
    if isinstance(v, DB.ViewSheet):
        return '%s  %s' % (v.SheetNumber, v.Name)
    return '%s：%s' % (RK_VT.get('%s' % v.ViewType, '%s' % v.ViewType), v.Name)


def rk_docs(uiapp, skip=None, families=False):
    """已打开的项目文档（不含链接）。"""
    return [d for d in uiapp.Application.Documents
            if not d.IsLinked and (families or not d.IsFamilyDocument) and (skip is None or not d.Equals(skip))]


# ---- 选择窗口 ----
def rk_menu(title, acts):
    """acts: [(文字, 函数)]；点哪个跑哪个。"""
    pick = forms.CommandSwitchWindow.show([a for a, _ in acts], message=title)
    if pick:
        dict(acts)[pick]()


def rk_pick(objs, label, title, button='确定', multi=False):
    """对象列表选择；重名自动区分。返回对象（multi 时是列表），取消返回 None。"""
    m, labels = {}, []
    for o in objs:
        s = '%s' % label(o)
        while s in m:
            s += ' '
        m[s] = o
        labels.append(s)
    if not labels:
        forms.alert('没有可选的内容。', title=title)
        return None
    r = forms.SelectFromList.show(labels, title=title, button_name=button, multiselect=multi)
    if not r:
        return None
    return [m[x] for x in r] if multi else m[r]


def rk_yes(msg, title):
    return forms.alert(msg, title=title, yes=True, no=True, ok=False)


def _rk_plan_path(title):
    from System import Environment
    docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
    name = ''.join('_' if ch in '\\/:*?"<>|· ' else ch for ch in title).strip('_') or 'plugin'
    return _rk_os.path.join(docs, 'KaifaTools', '参数方案', name + '.json')


def _rk_plan_load(path):
    try:
        with _rk_io.open(path, 'r', encoding='utf-8') as fp:
            d = _rk_json.load(fp)
        return dict((k, v) for k, v in d.items() if isinstance(v, dict))
    except Exception:
        return {}


def _rk_plan_save(path, data):
    folder = _rk_os.path.dirname(path)
    if folder and not _rk_os.path.isdir(folder):
        _rk_os.makedirs(folder)
    with _rk_io.open(path, 'w', encoding='utf-8') as fp:
        fp.write('%s' % _rk_json.dumps(data, ensure_ascii=False, indent=1))


def _rk_plans(f, title, ctl, x, y):
    """设置窗左下角的「参数方案」按钮：存、选用、删除、导入、导出，还能还原成打开时的值。"""
    path = _rk_plan_path(title)

    def read():
        return dict((k, bool(c.Checked) if kind == 'check' else c.Text) for k, (kind, c) in ctl.items())

    def fill(d):
        miss = []
        for k, (kind, c) in ctl.items():
            if k not in d:
                continue
            if kind == 'check':
                c.Checked = bool(d[k])
            elif kind == 'combo':
                i = [('%s' % z) for z in c.Items]
                if ('%s' % d[k]) in i:
                    c.SelectedIndex = i.index('%s' % d[k])
                else:
                    miss.append('%s' % d[k])
            else:
                c.Text = '%s' % d[k]
        if miss:
            WF.MessageBox.Show(f, '当前项目里没有这些选项，保持原样：\n' + '\n'.join(miss[:8]), title)

    def store(d):
        try:
            _rk_plan_save(path, d)
        except Exception as ex:
            WF.MessageBox.Show(f, '方案没存成：%s' % ex, title)

    def save(*_a):
        r = rk_form(title, '给这套参数起个名字，同名的会覆盖。', [('n', '方案名称', 'text', '')], '保存')
        n = (r or {}).get('n', '').strip()
        if n:
            d = _rk_plan_load(path)
            d[n] = read()
            store(d)

    def drop(n):
        if WF.MessageBox.Show(f, '删除方案「%s」？窗口里现在的参数不变。' % n, title, WF.MessageBoxButtons.YesNo) == WF.DialogResult.Yes:
            d = _rk_plan_load(path)
            d.pop(n, None)
            store(d)

    def bring(*_a):
        dlg = WF.OpenFileDialog()
        dlg.Title = '导入参数方案'
        dlg.Filter = '参数方案 (*.json)|*.json'
        if dlg.ShowDialog(f) != WF.DialogResult.OK:
            return
        got = dict((n, v) for n, v in _rk_plan_load(dlg.FileName).items() if set(ctl) & set(v))
        if not got:
            WF.MessageBox.Show(f, '这个文件里没有本窗口的参数方案。', title)
            return
        d = _rk_plan_load(path)
        d.update(got)
        store(d)

    def send(*_a):
        dlg = WF.SaveFileDialog()
        dlg.Title = '导出全部参数方案'
        dlg.Filter = '参数方案 (*.json)|*.json'
        dlg.FileName = _rk_os.path.basename(path)
        if dlg.ShowDialog(f) == WF.DialogResult.OK:
            try:
                _rk_plan_save(dlg.FileName, _rk_plan_load(path))
            except Exception as ex:
                WF.MessageBox.Show(f, '没导出成：%s' % ex, title)

    first = read()
    b = ui_btn(f, '参数方案 ▾', x, y, 104, 30)
    m = WF.ContextMenuStrip()

    def item(owner, text, fn, on=True):
        it = WF.ToolStripMenuItem(text)
        it.Enabled = on
        if fn is not None:
            it.Click += lambda *_a: fn()
        owner.Add(it)
        return it

    def pop(*_a):
        m.Items.Clear()
        plans = _rk_plan_load(path)
        names = sorted(n for n in plans if set(ctl) & set(plans[n]))
        for n in names:
            item(m.Items, n, lambda n=n: fill(plans[n]))
        if names:
            m.Items.Add(WF.ToolStripSeparator())
        item(m.Items, '把现在的参数存为方案…', save)
        if names:
            sub = item(m.Items, '删除方案', None)
            for n in names:
                item(sub.DropDownItems, n, lambda n=n: drop(n))
        item(m.Items, '导入…', bring)
        item(m.Items, '导出全部…', send, bool(plans))
        m.Items.Add(WF.ToolStripSeparator())
        item(m.Items, '还原成打开时的值', lambda: fill(first))
        m.Show(b, SD.Point(0, b.Height))
    b.Click += pop
    return m


def rk_form(title, intro, fields, ok='确定'):
    """简单设置窗。fields: [(键, 标签, 类型, 初值, 候选)]，类型 text / combo（只能选）/ edit（可选可填）/ check / memo（多行）。
    返回 {键: 值}（文字或布尔），取消返回 None。"""
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    y = 12
    if intro:
        n = sum(1 + len(x) // 42 for x in intro.split('\n'))
        ui_lbl(f, intro, 14, y - 3, 512, 19 * n + 4)
        y += 19 * n + 12
    labs = [fd[1] for fd in fields if fd[2] != 'check']
    lw = min(250, max([160] + [WF.TextRenderer.MeasureText(x, f.Font).Width + 6 for x in labs]))      # 标签长就多让一点
    ctl = {}
    for fd in fields:
        key, lab, kind, val = fd[:4]
        cho = fd[4] if len(fd) > 4 else []
        if kind == 'check':
            c = WF.CheckBox()
            c.Text = lab
            c.Checked = bool(val)
            c.Location = SD.Point(16, y)
            c.Size = SD.Size(510, 24)
            f.Controls.Add(c)
        else:
            ui_lbl(f, lab, 14, y, lw)
            if kind in ('combo', 'edit'):
                c = ui_combo(f, ['%s' % x for x in cho], 18 + lw, y, 508 - lw)
                if kind == 'edit':
                    c.DropDownStyle = WF.ComboBoxStyle.DropDown
                    c.Text = '%s' % val
                else:
                    i = [('%s' % x) for x in cho].index('%s' % val) if ('%s' % val) in [('%s' % x) for x in cho] else 0
                    if cho:
                        c.SelectedIndex = i
            else:
                c = ui_text(f, val, 18 + lw, y, 508 - lw)
                if kind == 'memo':
                    c.Multiline = True
                    c.AcceptsReturn = True
                    c.ScrollBars = WF.ScrollBars.Vertical
                    c.Size = SD.Size(508 - lw, 110)
                    y += 86
        ctl[key] = (kind, c)
        y += 32
    b = ui_btn(f, ok, 296, y + 8, 110, 30)
    b.DialogResult = WF.DialogResult.OK
    q = ui_btn(f, '取消', 416, y + 8, 110, 30)
    q.DialogResult = WF.DialogResult.Cancel
    f.CancelButton = q
    if len(ctl) >= 3:
        _rk_plans(f, title, ctl, 14, y + 8)
    if not any(k == 'memo' for k, _ in ctl.values()):
        f.AcceptButton = b
    f.ClientSize = SD.Size(540, y + 50)
    ff_fit(f)
    if f.ShowDialog() != WF.DialogResult.OK:
        return None
    return dict((k, c.Checked if kind == 'check' else c.Text) for k, (kind, c) in ctl.items())


def rk_num(s, name, lo=None, hi=None):
    """设置窗里的数字；不合法时弹提示并返回 None。"""
    try:
        v = float(('%s' % s).strip())
    except ValueError:
        v = None
    if v is None or (lo is not None and v < lo) or (hi is not None and v > hi):
        rng = '' if lo is None and hi is None else '（%s ~ %s）' % ('' if lo is None else lo, '' if hi is None else hi)
        forms.alert('「%s」要填数字%s，现在是「%s」。' % (name, rng, s))
        return None
    return v


def rk_ask(name, title, intro, fields, nums=None, ok='确定', fresh=()):
    """rk_form 加上记住上次的值和数字校验。name 是设置文件名；nums {键: (最小, 最大)}，这些键返回数字，
    填错时提示并回到窗口，已填的不丢；fresh 里的键每次都用初值，不沿用上次的。取消返回 None。"""
    nums = nums or {}
    old = rk_load(name, {})
    fields = [list(x) for x in fields]
    for x in fields:
        if x[0] in old and x[0] not in fresh and (x[2] != 'combo' or old[x[0]] in ['%s' % q for q in x[4]]):
            x[3] = old[x[0]]
    while True:
        v = rk_form(title, intro, fields, ok)
        if v is None:
            return None
        out = dict(v)
        for x in fields:
            x[3] = v[x[0]]
            if x[0] in nums and out is not None:
                n = rk_num(v[x[0]], x[1], *nums[x[0]])
                if n is None:
                    out = None
                else:
                    out[x[0]] = n
        if out is not None:
            rk_save(name, v)
            return out


def rk_table(title, intro, headers, rows, actions, checked=False, size=(980, 620)):
    """带搜索的勾选表。rows: [(单元格列表, 对象)]；actions: 按钮文字列表。
    点表头排序；双击一行 = 只对这一行执行第一个按钮。返回 (按钮文字, [勾选的对象])，关窗返回 (None, [])。
    没勾任何行时，用高亮选中的行。"""
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    W, H = size
    f.ClientSize = SD.Size(W, H)
    A = WF.AnchorStyles
    n = max(1, sum(1 + len(x) // 75 for x in intro.split('\n')))
    top = 19 * n + 12
    lb = ui_lbl(f, intro, 12, 5, W - 24, 19 * n + 4)
    lb.Anchor = A.Top | A.Left | A.Right
    ui_lbl(f, '搜索', 12, top, 40)
    tb = ui_text(f, '', 54, top, 260)
    cnt = ui_lbl(f, '', 560, top, W - 575)
    lv = ui_checklist(f, headers, 12, top + 32, W - 24, H - top - 84)
    lv.Anchor = A.Top | A.Bottom | A.Left | A.Right
    lv.HideSelection = False
    state = dict(on=set(range(len(rows))) if checked else set(), order=list(range(len(rows))), sort=None, act=None, one=None, busy=False)
    hay = [' '.join('%s' % c for c in cells).lower() for cells, _ in rows]

    def info():
        cnt.Text = '共 %d 条，显示 %d 条，勾选 %d 条' % (len(rows), lv.Items.Count, len(state['on']))

    def fill():
        state['busy'] = True
        words = tb.Text.lower().split()
        lv.BeginUpdate()
        lv.Items.Clear()
        for i in state['order']:
            if all(w in hay[i] for w in words):
                ui_item(lv, rows[i][0], i, i in state['on'])
                if lv.Items.Count >= 5000:
                    break
        lv.EndUpdate()
        state['busy'] = False
        info()

    def on_check(s, e):
        if state['busy']:
            return
        i = e.Item.Tag
        if e.Item.Checked:
            state['on'].add(i)
        else:
            state['on'].discard(i)
        info()

    def set_all(v):
        for it in lv.Items:
            it.Checked = v if v is not None else not it.Checked

    def on_col(s, e):
        k = e.Column
        rev = state['sort'] == k
        state['order'].sort(key=lambda i: natural_key('%s' % (rows[i][0][k] if k < len(rows[i][0]) else '')), reverse=rev)
        state['sort'] = None if rev else k
        fill()

    def go(act):
        def _go():
            state['act'] = act
            f.DialogResult = WF.DialogResult.OK
            f.Close()
        return _go

    def on_dbl(s, e):
        if lv.SelectedItems.Count and actions:
            state['one'] = lv.SelectedItems[0].Tag
            go(actions[0])()

    ui_btn(f, '全选', 324, top - 2, 70, 26, lambda: set_all(True))
    ui_btn(f, '全不选', 398, top - 2, 70, 26, lambda: set_all(False))
    ui_btn(f, '反选', 472, top - 2, 70, 26, lambda: set_all(None))
    x = W - 12
    for a in reversed(list(actions) + ['关闭']):
        w = max(90, 26 + 14 * len(a))
        x -= w
        b = ui_btn(f, a, x, H - 40, w, 30)
        b.Anchor = A.Bottom | A.Right
        if a == '关闭':
            b.DialogResult = WF.DialogResult.Cancel
            f.CancelButton = b
        else:
            b.Click += (lambda g: lambda s, e: g())(go(a))
        x -= 8
    tb.TextChanged += lambda s, e: fill()
    lv.ItemChecked += on_check
    lv.ColumnClick += on_col
    # 双击会顺带切换勾选，靠 one 记录要处理的那一行
    lv.MouseDoubleClick += on_dbl
    fill()
    ff_fit(f)
    f.ShowDialog()
    if state['act'] is None:
        return None, []
    if state['one'] is not None:
        return state['act'], [rows[state['one']][1]]
    pick = [i for i in range(len(rows)) if i in state['on']]
    if not pick:
        pick = [it.Tag for it in lv.SelectedItems]
    return state['act'], [rows[i][1] for i in pick]


def rk_show(uidoc, items):
    """选中并缩放到构件；在当前视图看不见时 Revit 会自己找合适的视图。"""
    ids = rk_ids(items)
    uidoc.Selection.SetElementIds(ids)
    try:
        uidoc.ShowElements(ids)
    except Exception:
        pass


def rk_box3d(uidoc, items, margin_mm=600, name='天河落 局部三维'):
    """在一个专用三维视图里用剖切框框住构件并选中。返回视图；没有几何返回 None。"""
    doc = uidoc.Document
    lo, hi = None, None
    for e in items:
        bb = e.get_BoundingBox(None)
        if bb is None:
            continue
        a, b = bb.Min, bb.Max
        lo = a if lo is None else DB.XYZ(min(lo.X, a.X), min(lo.Y, a.Y), min(lo.Z, a.Z))
        hi = b if hi is None else DB.XYZ(max(hi.X, b.X), max(hi.Y, b.Y), max(hi.Z, b.Z))
    if lo is None:
        return None
    return rk_box3d_at(uidoc, lo, hi, margin_mm, name, items)


def rk_box3d_at(uidoc, lo, hi, margin_mm=600, name='天河落 局部三维', items=()):
    doc = uidoc.Document
    m = margin_mm / RK_FT
    box = DB.BoundingBoxXYZ()
    box.Min = DB.XYZ(lo.X - m, lo.Y - m, lo.Z - m)
    box.Max = DB.XYZ(hi.X + m, hi.Y + m, hi.Z + m)
    v = None
    for x in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not x.IsTemplate and x.Name == name:
            v = x
    with RkTx(doc, name):
        if v is None:
            vt = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.ThreeDimensional]
            v = DB.View3D.CreateIsometric(doc, vt[0].Id)
            v.Name = rk_free(name, rk_view_names(doc))
        v.SetSectionBox(box)
    uidoc.ActiveView = v
    if items:
        rk_select(uidoc, items)
    for uv in uidoc.GetOpenUIViews():
        if uv.ViewId == v.Id:
            uv.ZoomToFit()
    return v
# ---- rv_kit 结束 ----------------------------------------------------------------
