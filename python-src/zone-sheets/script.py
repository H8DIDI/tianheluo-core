# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '分区出图\n与图纸信息'
__author__ = 'didi'
__doc__ = ('一张平面范围太大时，按楼栋/区域分块出报审图：每个分区自动建一个视图（从属视图或独立复制）、一张图纸，'
           '套上指定图框，视口按图框可用区居中放好；比例可保持原视图，或自动取放得下的标准比例。'
           '分区来自项目里的「范围框」（按楼栋画好、起好名字即可），也可以在当前平面里直接框选新增。\n'
           '选一张「样板图纸」后，它上面的图例、明细表、说明文字、指北针等会按同样位置复制到每张新图纸上——各专业图例说明位置固定。\n'
           '另有「Excel 图纸信息」：把全部图纸的图号、图名和图纸/图框参数导出成 Excel，改完再导入，先预览「旧 → 新」再批量替换。'
           '两项操作都可整次 Ctrl+Z 撤销。')

import io
import os
import re
import json
import time
import traceback
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from Autodesk.Revit import DB
from Autodesk.Revit.UI.Selection import PickBoxStyle
from pyrevit import revit, forms
import System.Windows.Forms as WF
import System.Drawing as SD
from System.Collections.Generic import List

# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py
# @include _shared/compat.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = '分区出图与图纸信息'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '分区出图设置.json')
STD_SCALES = [20, 25, 50, 75, 100, 150, 200, 250, 300, 400, 500, 600, 750, 800, 1000, 1200, 1500, 2000, 2500, 3000, 5000]

DEFAULTS = {
    '说明': ('分区出图的设置（长度 mm，图纸坐标）。area_w_mm/area_h_mm = 图框里放主视图的可用宽高（自动比例按它算，A1 横向默认 700×500）；'
            'center_dx_mm/center_dy_mm = 主视图中心相对图框中心的偏移（右侧有图签栏时往左偏，填负数）。'
            '选了样板图纸且样板上有平面视口时，主视图中心改用样板视口的中心。'
            'margin_pct = 自动比例时留的余量（%）。zones = 框选新增的分区（按项目名保存）。'),
    'area_w_mm': 700.0, 'area_h_mm': 500.0,
    'center_dx_mm': -40.0, 'center_dy_mm': 0.0,
    'margin_pct': 5.0,
    'number_prefix': 'ZS-', 'number_start': 1, 'number_digits': 3,
    'sheet_name_tpl': '{分区}{视图}',
    'view_name_tpl': '{视图}-{分区}',
    'zones': {},
}


# ============================================================
# 设置
# ============================================================

def load_cfg():
    c = json.loads(json.dumps(DEFAULTS))
    try:
        if os.path.exists(CFG_FILE):
            with io.open(CFG_FILE, 'r', encoding='utf-8-sig') as f:
                u = json.load(f)
            for k, v in u.items():
                if k != '说明':
                    c[k] = v
    except Exception:
        pass
    return c


def save_cfg(c):
    try:
        if not os.path.isdir(KT_DIR):
            os.makedirs(KT_DIR)
        c = dict(c)
        c['说明'] = DEFAULTS['说明']
        with io.open(CFG_FILE, 'w', encoding='utf-8') as f:
            f.write(json.dumps(c, ensure_ascii=False, indent=2))
    except Exception:
        pass


CFG = load_cfg()


def _doc_key():
    try:
        return doc.Title or 'doc'
    except Exception:
        return 'doc'


# ============================================================
# 基础查询
# ============================================================

def plan_views():
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan).ToElements():
        try:
            if v.IsTemplate or v.GetPrimaryViewId() != DB.ElementId.InvalidElementId:
                continue
            if v.ViewType not in (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan):
                continue
            out.append(v)
        except Exception:
            pass
    out.sort(key=lambda x: x.Name)
    return out


def scope_boxes():
    return sorted(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest)
                  .WhereElementIsNotElementType().ToElements(), key=lambda e: e.Name)


def title_block_types():
    out = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks)
               .OfClass(DB.FamilySymbol).ToElements())
    out.sort(key=lambda s: (s.FamilyName, DB.Element.Name.GetValue(s)))
    return out


def all_sheets():
    out = [s for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet).ToElements() if not s.IsTemplate]
    out.sort(key=lambda s: _natural_key(s.SheetNumber))
    return out


def _natural_key(s):
    return [int(t) if t.isdigit() else t.lower() for t in re.split('(\\d+)', s or '')]


def _tb_name(s):
    return '%s : %s' % (s.FamilyName, DB.Element.Name.GetValue(s))


def _uniq_view_name(base, used):
    n = base
    i = 2
    while n in used:
        n = '%s (%d)' % (base, i)
        i += 1
    used.add(n)
    return n


def _fmt(tpl, zone, view):
    return tpl.replace('{分区}', zone).replace('{视图}', view)


# ============================================================
# 分区：范围框 + 框选
# ============================================================

class Zone(object):
    def __init__(self, name, kind, box=None, xy=None):
        self.name = name
        self.kind = kind          # 'scope' | 'pick'
        self.box = box            # 范围框元素
        self.xy = xy              # 框选：(x0, y0, x1, y1) 模型坐标（英尺）

    def size_m(self):
        try:
            if self.kind == 'scope':
                bb = self.box.get_BoundingBox(None)
                return (bb.Max.X - bb.Min.X) * FT / 1000.0, (bb.Max.Y - bb.Min.Y) * FT / 1000.0
            x0, y0, x1, y1 = self.xy
            return abs(x1 - x0) * FT / 1000.0, abs(y1 - y0) * FT / 1000.0
        except Exception:
            return 0.0, 0.0

    def size_in_view(self, view):
        """分区在视图方向上的宽、高（mm，模型尺寸）。范围框旋转时取它在视图里的外包。"""
        pts = []
        if self.kind == 'scope':
            bb = self.box.get_BoundingBox(None)
            pts = [DB.XYZ(x, y, 0) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y)]
            try:
                # 范围框的真实四个角（旋转时 get_BoundingBox 是世界外包，偏大）
                lines = [g for g in self.box.get_Geometry(DB.Options()) if isinstance(g, DB.Line)]
                if lines:
                    pts = [l.GetEndPoint(0) for l in lines] + [l.GetEndPoint(1) for l in lines]
            except Exception:
                pass
        else:
            x0, y0, x1, y1 = self.xy
            pts = [DB.XYZ(x, y, 0) for x in (x0, x1) for y in (y0, y1)]
        r, u = view.RightDirection, view.UpDirection
        xs = [p.DotProduct(r) for p in pts]
        ys = [p.DotProduct(u) for p in pts]
        return (max(xs) - min(xs)) * FT, (max(ys) - min(ys)) * FT


def load_zones():
    zs = []
    for b in scope_boxes():
        zs.append(Zone(b.Name, 'scope', box=b))
    for z in CFG.get('zones', {}).get(_doc_key(), []):
        try:
            zs.append(Zone(z['name'], 'pick', xy=tuple(z['xy'])))
        except Exception:
            pass
    return zs


def save_picked(zones):
    allz = CFG.get('zones') or {}
    allz[_doc_key()] = [{'name': z.name, 'xy': list(z.xy)} for z in zones if z.kind == 'pick']
    CFG['zones'] = allz
    save_cfg(CFG)


# ============================================================
# 样板图纸：要复制的内容
# ============================================================

def template_parts(tpl):
    """样板图纸上要复制到新图纸的东西：图例视口、明细表、注释元素；以及主视口（平面）的中心和视口类型。"""
    legends, schedules, annos = [], [], []
    main_center, main_type = None, None
    if tpl is None:
        return legends, schedules, annos, main_center, main_type
    for vid in tpl.GetAllViewports():
        vp = doc.GetElement(vid)
        v = doc.GetElement(vp.ViewId)
        if v is None:
            continue
        if v.ViewType == DB.ViewType.Legend:
            legends.append((v.Id, vp.GetBoxCenter(), vp.GetTypeId()))
        elif isinstance(v, DB.ViewPlan) and main_center is None:
            main_center = vp.GetBoxCenter()
            main_type = vp.GetTypeId()
    for e in DB.FilteredElementCollector(doc, tpl.Id).ToElements():
        try:
            if isinstance(e, DB.ScheduleSheetInstance):
                if not e.IsTitleblockRevisionSchedule:
                    schedules.append((e.ScheduleId, e.Point))
                continue
            if isinstance(e, (DB.TextNote, DB.FilledRegion)) or \
                    (isinstance(e, DB.CurveElement) and e.ViewSpecific):
                annos.append(e.Id)
                continue
            if isinstance(e, DB.FamilyInstance) and e.Category is not None and \
                    thl_bic(e.Category) == DB.BuiltInCategory.OST_GenericAnnotation:
                annos.append(e.Id)
                continue
            if hasattr(DB, 'ImageInstance') and isinstance(e, DB.ImageInstance):
                annos.append(e.Id)
        except Exception:
            pass
    return legends, schedules, annos, main_center, main_type


# ============================================================
# 规划与执行
# ============================================================

def pick_scale(zone, view, area_w, area_h, margin):
    w, h = zone.size_in_view(view)
    k = 1.0 + margin / 100.0
    need = max(w * k / max(area_w, 1.0), h * k / max(area_h, 1.0))
    for s in STD_SCALES:
        if s >= need:
            return s, need
    return STD_SCALES[-1], need


def build_plan(src, zones, opt):
    """返回 [{'zone','view_name','sheet_no','sheet_name','scale','need'}] 和提示列表。"""
    used_nums = set(s.SheetNumber for s in all_sheets())
    used_views = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements())
    rows, notes = [], []
    n = int(opt['number_start'])
    digits = int(opt['number_digits'])
    for z in zones:
        s_auto, need = pick_scale(z, src, opt['area_w_mm'], opt['area_h_mm'], opt['margin_pct'])
        if opt['scale_mode'] == 'keep':
            sc = src.Scale
        elif opt['scale_mode'] == 'auto':
            sc = s_auto
        else:
            sc = int(opt['scale_mode'])
        while True:
            no = '%s%s' % (opt['number_prefix'], str(n).zfill(digits))
            n += 1
            if no not in used_nums:
                used_nums.add(no)
                break
        rows.append({'zone': z, 'view_name': _uniq_view_name(_fmt(opt['view_name_tpl'], z.name, src.Name), used_views),
                     'sheet_no': no, 'sheet_name': _fmt(opt['sheet_name_tpl'], z.name, src.Name),
                     'scale': sc, 'need': need})
    if opt['dependent'] and rows:
        scs = set(r['scale'] for r in rows)
        if len(scs) > 1 or rows[0]['scale'] != src.Scale:
            m = max(scs)
            for r in rows:
                r['scale'] = m
            notes.append('从属视图和主视图共用比例：统一用 1:%d，主视图「%s」的比例会从 1:%d 改成 1:%d。'
                         '想每块各用各的比例，选「独立复制」。' % (m, src.Name, src.Scale, m) if m != src.Scale else
                         '从属视图和主视图共用比例：统一用 1:%d。' % m)
    for r in rows:
        w, h = r['zone'].size_in_view(src)
        pw, ph = w / r['scale'], h / r['scale']
        r['paper'] = (pw, ph)
        if pw > opt['area_w_mm'] * 1.001 or ph > opt['area_h_mm'] * 1.001:
            notes.append('「%s」在 1:%d 下纸面 %.0f×%.0f mm，超出可用区 %.0f×%.0f mm。'
                         % (r['zone'].name, r['scale'], pw, ph, opt['area_w_mm'], opt['area_h_mm']))
    return rows, notes


def _set_crop(view, zone):
    if zone.kind == 'scope':
        p = view.get_Parameter(DB.BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)
        if p is not None and not p.IsReadOnly:
            p.Set(zone.box.Id)
            return True
        return False
    x0, y0, x1, y1 = zone.xy
    view.CropBoxActive = True
    cb = view.CropBox
    inv = cb.Transform.Inverse
    a = inv.OfPoint(DB.XYZ(min(x0, x1), min(y0, y1), 0))
    b = inv.OfPoint(DB.XYZ(max(x0, x1), max(y0, y1), 0))
    nb = DB.BoundingBoxXYZ()
    nb.Transform = cb.Transform
    nb.Min = DB.XYZ(min(a.X, b.X), min(a.Y, b.Y), cb.Min.Z)
    nb.Max = DB.XYZ(max(a.X, b.X), max(a.Y, b.Y), cb.Max.Z)
    view.CropBox = nb
    return True


def execute(src, rows, opt, tb_type, tpl):
    legends, schedules, annos, main_center, main_type = template_parts(tpl)
    made, errs = [], []
    tg = DB.TransactionGroup(doc, '天河落 · 分区出图')
    tg.Start()
    try:
        # 1) 视图
        t = DB.Transaction(doc, '分区出图：建视图')
        t.Start()
        views = []
        try:
            if opt['dependent'] and rows and src.Scale != rows[0]['scale']:
                src.Scale = rows[0]['scale']
            for r in rows:
                try:
                    if opt['dependent']:
                        vid = src.Duplicate(DB.ViewDuplicateOption.AsDependent)
                    else:
                        vid = src.Duplicate(DB.ViewDuplicateOption.WithDetailing)
                    v = doc.GetElement(vid)
                    v.Name = r['view_name']
                    if not opt['dependent']:
                        try:
                            v.Scale = r['scale']
                        except Exception:
                            pass      # 视图样板锁定了比例
                    v.CropBoxActive = True
                    if not _set_crop(v, r['zone']):
                        errs.append('「%s」：视图不允许套用范围框（样板锁定了「范围框」？）' % r['zone'].name)
                    try:
                        v.CropBoxVisible = False
                    except Exception:
                        pass
                    views.append((r, v))
                except Exception as ex:
                    errs.append('「%s」建视图失败：%s' % (r['zone'].name, ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        doc.Regenerate()
        # 2) 图纸 + 视口 + 样板内容
        t = DB.Transaction(doc, '分区出图：建图纸')
        t.Start()
        try:
            for r, v in views:
                try:
                    sh = DB.ViewSheet.Create(doc, tb_type.Id if tb_type is not None else DB.ElementId.InvalidElementId)
                    sh.SheetNumber = r['sheet_no']
                    sh.Name = r['sheet_name']
                    doc.Regenerate()
                    if main_center is not None:
                        c = main_center
                    else:
                        c = _tb_center(sh)
                        c = DB.XYZ(c.X + opt['center_dx_mm'] / FT, c.Y + opt['center_dy_mm'] / FT, 0)
                    vp = DB.Viewport.Create(doc, sh.Id, v.Id, c)
                    if main_type is not None:
                        try:
                            vp.ChangeTypeId(main_type)
                        except Exception:
                            pass
                    doc.Regenerate()
                    vp.SetBoxCenter(c)
                    for lid, lc, ltype in legends:
                        try:
                            lvp = DB.Viewport.Create(doc, sh.Id, lid, lc)
                            try:
                                lvp.ChangeTypeId(ltype)
                            except Exception:
                                pass
                            doc.Regenerate()
                            lvp.SetBoxCenter(lc)
                        except Exception as ex:
                            errs.append('「%s」放图例失败：%s' % (r['sheet_no'], ex))
                    for sid, pt in schedules:
                        try:
                            DB.ScheduleSheetInstance.Create(doc, sh.Id, sid, pt)
                        except Exception as ex:
                            errs.append('「%s」放明细表失败：%s' % (r['sheet_no'], ex))
                    if annos:
                        try:
                            DB.ElementTransformUtils.CopyElements(tpl, List[DB.ElementId](annos), sh,
                                                                  DB.Transform.Identity, DB.CopyPasteOptions())
                        except Exception as ex:
                            errs.append('「%s」复制说明/注释失败：%s' % (r['sheet_no'], ex))
                    made.append((r, sh))
                except Exception as ex:
                    errs.append('「%s」建图纸失败：%s' % (r['zone'].name, ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return made, errs


def _tb_center(sheet):
    for tb in DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).ToElements():
        bb = tb.get_BoundingBox(sheet)
        if bb is not None:
            return DB.XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0)
    o = sheet.Outline
    return DB.XYZ((o.Min.U + o.Max.U) / 2, (o.Min.V + o.Max.V) / 2, 0)


# ============================================================
# Excel 图纸信息
# ============================================================

ID_COL, NO_COL, NAME_COL = '元素ID（勿改）', '图号', '图名'
TB_PREFIX = '图框:'
SKIP_PARAMS = set(['图纸编号', '图纸名称', 'Sheet Number', 'Sheet Name'])


def _title_block(sheet):
    for tb in DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks) \
            .WhereElementIsNotElementType().ToElements():
        return tb
    return None


def _text_params(e):
    """可写的文字参数：{名称: Parameter}。"""
    out = {}
    if e is None:
        return out
    for p in e.Parameters:
        try:
            if p.IsReadOnly or p.StorageType != DB.StorageType.String:
                continue
            n = p.Definition.Name
            if n in SKIP_PARAMS or n in out:
                continue
            bip = getattr(p.Definition, 'BuiltInParameter', None)
            if bip in (DB.BuiltInParameter.SHEET_NUMBER, DB.BuiltInParameter.SHEET_NAME):
                continue
            out[n] = p
        except Exception:
            pass
    return out


def export_excel(sheets):
    cols_s, cols_t = [], []
    data = []
    for s in sheets:
        ps = _text_params(s)
        tb = _title_block(s)
        pt = _text_params(tb)
        for n in ps:
            if n not in cols_s:
                cols_s.append(n)
        for n in pt:
            if n not in cols_t:
                cols_t.append(n)
        data.append((s, ps, pt))
    cols_s.sort()
    cols_t.sort()
    header = [ID_COL, NO_COL, NAME_COL] + cols_s + [TB_PREFIX + n for n in cols_t]
    rows = [header]
    for s, ps, pt in data:
        row = ['%d' % thl_eid(s.Id), s.SheetNumber, s.Name]
        row += [(ps[n].AsString() or '') if n in ps else '' for n in cols_s]
        row += [(pt[n].AsString() or '') if n in pt else '' for n in cols_t]
        rows.append(row)
    if not os.path.isdir(KT_DIR):
        os.makedirs(KT_DIR)
    safe = re.sub(r'[\\/:*?"<>|]', '_', _doc_key())
    path = os.path.join(KT_DIR, '图纸信息_%s_%s.xlsx' % (safe, time.strftime('%Y%m%d_%H%M%S')))
    xlsx_write(path, [('图纸信息', rows, {'widths': [14, 18, 36] + [16] * (len(header) - 3), 'header_rows': 1})])
    return path, len(sheets), len(header) - 1


def _cell(v):
    v = ('%s' % v).strip()
    if re.match(r'^-?\d+\.0$', v):
        v = v[:-2]
    return v


def read_table(path):
    if path.lower().endswith('.csv'):
        import csv
        with io.open(path, 'r', encoding='utf-8-sig') as f:
            return [[_cell(c) for c in r] for r in csv.reader(f)]
    sheets = xlsx_read(path)
    if not sheets:
        return []
    return [[_cell(c) for c in r] for r in sheets[0][1]]


def plan_import(table):
    """返回 changes=[(sheet, 字段, 旧, 新, 写入函数)]、问题列表。"""
    if not table:
        return [], ['表格是空的']
    hi = None
    for i, r in enumerate(table[:10]):
        if NO_COL in r or ID_COL in r:
            hi = i
            break
    if hi is None:
        return [], ['前 10 行里找不到表头（要有「图号」或「%s」列）' % ID_COL]
    head = table[hi]
    idx = dict((h, i) for i, h in enumerate(head) if h)
    by_id = dict((thl_eid(s.Id), s) for s in all_sheets())
    by_no = dict((s.SheetNumber, s) for s in all_sheets())
    changes, probs = [], []
    for r in table[hi + 1:]:
        if not any(r):
            continue
        get = lambda h: r[idx[h]] if h in idx and idx[h] < len(r) else None
        s = None
        sid = get(ID_COL)
        if sid and sid.isdigit():
            s = by_id.get(int(sid))
        if s is None and get(NO_COL):
            s = by_no.get(get(NO_COL))
        if s is None:
            probs.append('找不到图纸：%s' % (sid or get(NO_COL)))
            continue
        ps = _text_params(s)
        tb = _title_block(s)
        pt = _text_params(tb)
        for h, i in idx.items():
            if h == ID_COL or i >= len(r):
                continue
            new = r[i]
            if h == NO_COL:
                if new and new != s.SheetNumber:
                    changes.append((s, '图号', s.SheetNumber, new, 'no'))
            elif h == NAME_COL:
                if new and new != s.Name:
                    changes.append((s, '图名', s.Name, new, 'name'))
            elif h.startswith(TB_PREFIX):
                p = pt.get(h[len(TB_PREFIX):])
                if p is not None and (p.AsString() or '') != new:
                    changes.append((s, h, p.AsString() or '', new, p))
            else:
                p = ps.get(h)
                if p is not None and (p.AsString() or '') != new:
                    changes.append((s, h, p.AsString() or '', new, p))
    # 图号撞车检查
    final = dict((thl_eid(s.Id), s.SheetNumber) for s in all_sheets())
    for s, f, old, new, w in changes:
        if w == 'no':
            final[thl_eid(s.Id)] = new
    seen = {}
    for k, v in final.items():
        if v in seen:
            probs.append('图号重复：%s（导入后会有两张图纸同号，图号这一项不会写入）' % v)
        seen[v] = k
    dup = set(v for v in final.values() if list(final.values()).count(v) > 1)
    if dup:
        changes = [c for c in changes if not (c[4] == 'no' and c[3] in dup)]
    return changes, probs


def apply_import(changes):
    t = DB.Transaction(doc, '天河落 · Excel 改图纸信息')
    t.Start()
    n, errs = 0, []
    try:
        nos = [c for c in changes if c[4] == 'no']
        # 先改成临时号，避免互换图号时撞车
        for s, f, old, new, w in nos:
            s.SheetNumber = '~thl~%d' % thl_eid(s.Id)
        for s, f, old, new, w in nos:
            try:
                s.SheetNumber = new
                n += 1
            except Exception as ex:
                s.SheetNumber = old
                errs.append('%s 图号 → %s 失败：%s' % (old, new, ex))
        for s, f, old, new, w in changes:
            if w == 'no':
                continue
            try:
                if w == 'name':
                    s.Name = new
                else:
                    w.Set(new)
                n += 1
            except Exception as ex:
                errs.append('%s %s 失败：%s' % (s.SheetNumber, f, ex))
        t.Commit()
    except Exception:
        t.RollBack()
        raise
    return n, errs


# ============================================================
# 界面
# ============================================================

def _lbl(parent, text, x, y, w=120, h=22):
    l = WF.Label()
    l.Text = text
    l.Location = SD.Point(x, y + 3)
    l.Size = SD.Size(w, h)
    parent.Controls.Add(l)
    return l


def _btn(parent, text, x, y, w=110, h=28, cb=None):
    b = WF.Button()
    b.Text = text
    b.Location = SD.Point(x, y)
    b.Size = SD.Size(w, h)
    if cb is not None:
        b.Click += lambda s, e: cb()
    parent.Controls.Add(b)
    return b


def _combo(parent, items, x, y, w):
    c = WF.ComboBox()
    c.DropDownStyle = WF.ComboBoxStyle.DropDownList
    c.Location = SD.Point(x, y)
    c.Size = SD.Size(w, 24)
    for it in items:
        c.Items.Add(it)
    parent.Controls.Add(c)
    return c


def _text(parent, val, x, y, w):
    t = WF.TextBox()
    t.Text = '%s' % val
    t.Location = SD.Point(x, y)
    t.Size = SD.Size(w, 24)
    parent.Controls.Add(t)
    return t


def preview_dialog(title, intro, headers, rows, ok_text='应用'):
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(900, 560)
    lb = WF.Label()
    lb.Text = intro
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(876, 70)
    lb.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    f.Controls.Add(lb)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.FullRowSelect = True
    lv.GridLines = True
    lv.Location = SD.Point(12, 82)
    lv.Size = SD.Size(876, 424)
    lv.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Bottom | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    for h, w in headers:
        lv.Columns.Add(h, w)
    for r in rows[:3000]:
        it = WF.ListViewItem('%s' % r[0])
        for c in r[1:]:
            it.SubItems.Add('%s' % c)
        lv.Items.Add(it)
    f.Controls.Add(lv)
    ok = WF.Button()
    ok.Text = ok_text
    ok.Size = SD.Size(110, 30)
    ok.Location = SD.Point(660, 516)
    ok.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    ok.DialogResult = WF.DialogResult.OK
    ca = WF.Button()
    ca.Text = '取消'
    ca.Size = SD.Size(110, 30)
    ca.Location = SD.Point(778, 516)
    ca.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    ca.DialogResult = WF.DialogResult.Cancel
    f.Controls.Add(ok)
    f.Controls.Add(ca)
    f.AcceptButton = ok
    f.CancelButton = ca
    ff_fit(f)
    return f.ShowDialog() == WF.DialogResult.OK


class MainForm(WF.Form):
    def __init__(self):
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(820, 640)
        self.action = None          # 'pick' | 'run' | None
        tabs = WF.TabControl()
        tabs.Location = SD.Point(8, 8)
        tabs.Size = SD.Size(804, 624)
        self.Controls.Add(tabs)
        t1 = WF.TabPage()
        t1.Text = '分区出图'
        t2 = WF.TabPage()
        t2.Text = 'Excel 图纸信息'
        tabs.TabPages.Add(t1)
        tabs.TabPages.Add(t2)
        self.tabs = tabs
        self._build_zone_tab(t1)
        self._build_excel_tab(t2)

    # ---------------- 分区出图 ----------------
    def _build_zone_tab(self, p):
        self.views = plan_views()
        _lbl(p, '源平面视图', 12, 12, 100)
        self.c_view = _combo(p, [v.Name for v in self.views], 116, 12, 420)
        av = doc.ActiveView
        idx = 0
        for i, v in enumerate(self.views):
            if av is not None and v.Id == av.Id:
                idx = i
        if self.views:
            self.c_view.SelectedIndex = idx
        _lbl(p, '分区（勾选要出图的；范围框按楼栋画好并起名，也可框选新增）', 12, 44, 640)
        lv = WF.ListView()
        lv.View = WF.View.Details
        lv.CheckBoxes = True
        lv.FullRowSelect = True
        lv.GridLines = True
        lv.LabelEdit = False
        lv.Location = SD.Point(12, 70)
        lv.Size = SD.Size(640, 190)
        lv.Columns.Add('分区名称', 260)
        lv.Columns.Add('来源', 110)
        lv.Columns.Add('大小（m）', 200)
        p.Controls.Add(lv)
        self.lv = lv
        _btn(p, '框选新增…', 664, 70, 120, cb=self.on_pick)
        _btn(p, '重命名…', 664, 104, 120, cb=self.on_rename)
        _btn(p, '删除框选分区', 664, 138, 120, cb=self.on_delete)
        _btn(p, '全选 / 全不选', 664, 172, 120, cb=self.on_toggle)
        self.zones = load_zones()
        self.refresh_zones()

        y = 274
        self.tbs = title_block_types()
        _lbl(p, '图框', 12, y, 100)
        self.c_tb = _combo(p, ['（不放图框）'] + [_tb_name(s) for s in self.tbs], 116, y, 420)
        self.c_tb.SelectedIndex = 1 if self.tbs else 0
        y += 34
        self.sheets = all_sheets()
        _lbl(p, '样板图纸', 12, y, 100)
        self.c_tpl = _combo(p, ['（无）'] + ['%s  %s' % (s.SheetNumber, s.Name) for s in self.sheets], 116, y, 420)
        self.c_tpl.SelectedIndex = 0
        _lbl(p, '其上的图例、明细表、说明文字按原位置复制到每张新图', 544, y, 260, 40)
        y += 40
        _lbl(p, '视图方式', 12, y, 100)
        self.r_dep = WF.RadioButton()
        self.r_dep.Text = '从属视图（随主视图更新，比例统一）'
        self.r_dep.Location = SD.Point(116, y)
        self.r_dep.Size = SD.Size(300, 24)
        self.r_dep.Checked = True
        self.r_ind = WF.RadioButton()
        self.r_ind.Text = '独立复制（每块可用不同比例）'
        self.r_ind.Location = SD.Point(420, y)
        self.r_ind.Size = SD.Size(300, 24)
        p.Controls.Add(self.r_dep)
        p.Controls.Add(self.r_ind)
        y += 34
        _lbl(p, '比例', 12, y, 100)
        self.scale_items = ['保持源视图比例', '自动：放得下的最大标准比例'] + ['1:%d' % s for s in STD_SCALES]
        self.c_scale = _combo(p, self.scale_items, 116, y, 260)
        self.c_scale.SelectedIndex = 1
        _lbl(p, '可用区 宽×高 mm', 392, y, 120)
        self.t_aw = _text(p, CFG['area_w_mm'], 516, y, 60)
        self.t_ah = _text(p, CFG['area_h_mm'], 584, y, 60)
        _btn(p, '更多设置…', 664, y - 2, 120, cb=self.on_settings)
        y += 34
        _lbl(p, '图号', 12, y, 100)
        self.t_pre = _text(p, CFG['number_prefix'], 116, y, 120)
        _lbl(p, '起始', 246, y, 40)
        self.t_start = _text(p, CFG['number_start'], 288, y, 60)
        _lbl(p, '位数', 358, y, 40)
        self.t_dig = _text(p, CFG['number_digits'], 400, y, 40)
        y += 34
        _lbl(p, '图名模板', 12, y, 100)
        self.t_sname = _text(p, CFG['sheet_name_tpl'], 116, y, 260)
        _lbl(p, '视图名模板', 392, y, 90)
        self.t_vname = _text(p, CFG['view_name_tpl'], 486, y, 160)
        y += 28
        _lbl(p, '{分区}=分区名称，{视图}=源视图名称。例：「{分区}管道综合平面图」→「F栋管道综合平面图」', 116, y, 660)
        y += 34
        _btn(p, '预览并生成…', 544, y, 130, 32, cb=self.on_run)
        _btn(p, '关闭', 684, y, 100, 32, cb=self.Close)

    def refresh_zones(self):
        self.lv.Items.Clear()
        for z in self.zones:
            w, h = z.size_m()
            it = WF.ListViewItem(z.name)
            it.SubItems.Add('范围框' if z.kind == 'scope' else '框选')
            it.SubItems.Add('%.1f × %.1f' % (w, h))
            it.Checked = True
            it.Tag = z
            self.lv.Items.Add(it)

    def _sel_zone(self):
        if self.lv.SelectedItems.Count == 0:
            forms.alert('先在列表里选中一个分区。', title=TITLE)
            return None
        return self.lv.SelectedItems[0].Tag

    def on_pick(self):
        v = self.cur_view()
        if v is None or doc.ActiveView is None or doc.ActiveView.Id != v.Id:
            forms.alert('框选要在源平面视图里进行：请先关闭本窗口，打开「%s」视图再运行。' % (v.Name if v else '源视图'), title=TITLE)
            return
        self.action = 'pick'
        self.Close()

    def on_rename(self):
        z = self._sel_zone()
        if z is None:
            return
        if z.kind == 'scope':
            forms.alert('范围框的名字请在 Revit 里改（选中范围框 → 属性 → 名称），改完重新打开本窗口。', title=TITLE)
            return
        n = forms.ask_for_string(default=z.name, prompt='分区名称', title=TITLE)
        if n:
            z.name = n.strip()
            save_picked(self.zones)
            self.refresh_zones()

    def on_delete(self):
        z = self._sel_zone()
        if z is None:
            return
        if z.kind == 'scope':
            forms.alert('范围框不在这里删（它是模型里的元素）。不想出这一块，去掉前面的勾即可。', title=TITLE)
            return
        self.zones.remove(z)
        save_picked(self.zones)
        self.refresh_zones()

    def on_toggle(self):
        on = not all(it.Checked for it in self.lv.Items)
        for it in self.lv.Items:
            it.Checked = on

    def on_settings(self):
        fields = [{'key': 'area_w_mm', 'label': '可用区宽', 'kind': 'num', 'hint': 'mm，图框里放主视图的宽度'},
                  {'key': 'area_h_mm', 'label': '可用区高', 'kind': 'num', 'hint': 'mm'},
                  {'key': 'center_dx_mm', 'label': '主视图中心 X 偏移', 'kind': 'num', 'hint': 'mm，相对图框中心；右侧有图签栏填负数'},
                  {'key': 'center_dy_mm', 'label': '主视图中心 Y 偏移', 'kind': 'num', 'hint': 'mm'},
                  {'key': 'margin_pct', 'label': '自动比例余量', 'kind': 'num', 'hint': '%'}]
        r = su_fields_dialog(TITLE + ' · 设置', DEFAULTS['说明'], fields, CFG, DEFAULTS, height=360)
        if r:
            CFG.update(r)
            save_cfg(CFG)
            self.t_aw.Text = '%s' % CFG['area_w_mm']
            self.t_ah.Text = '%s' % CFG['area_h_mm']

    def cur_view(self):
        i = self.c_view.SelectedIndex
        return self.views[i] if 0 <= i < len(self.views) else None

    def options(self):
        si = self.c_scale.SelectedIndex
        mode = 'keep' if si == 0 else ('auto' if si == 1 else str(STD_SCALES[si - 2]))
        o = {'dependent': self.r_dep.Checked, 'scale_mode': mode,
             'area_w_mm': float(self.t_aw.Text), 'area_h_mm': float(self.t_ah.Text),
             'center_dx_mm': float(CFG['center_dx_mm']), 'center_dy_mm': float(CFG['center_dy_mm']),
             'margin_pct': float(CFG['margin_pct']),
             'number_prefix': self.t_pre.Text, 'number_start': int(self.t_start.Text), 'number_digits': int(self.t_dig.Text),
             'sheet_name_tpl': self.t_sname.Text, 'view_name_tpl': self.t_vname.Text}
        for k in ('area_w_mm', 'area_h_mm', 'number_prefix', 'number_start', 'number_digits', 'sheet_name_tpl', 'view_name_tpl'):
            CFG[k] = o[k]
        save_cfg(CFG)
        return o

    def on_run(self):
        try:
            opt = self.options()
        except Exception:
            forms.alert('数字格式不对：可用区、起始号、位数要填数字。', title=TITLE)
            return
        src = self.cur_view()
        zs = [it.Tag for it in self.lv.Items if it.Checked]
        if src is None or not zs:
            forms.alert('要选一个源平面视图，并至少勾选一个分区。', title=TITLE)
            return
        tb = self.tbs[self.c_tb.SelectedIndex - 1] if self.c_tb.SelectedIndex > 0 else None
        tpl = self.sheets[self.c_tpl.SelectedIndex - 1] if self.c_tpl.SelectedIndex > 0 else None
        rows, notes = build_plan(src, zs, opt)
        lg, sc, an, mc, _ = template_parts(tpl)
        intro = ('将新建 %d 个%s视图、%d 张图纸（图框：%s）。%s\n%s' % (
            len(rows), '从属' if opt['dependent'] else '独立', len(rows), _tb_name(tb) if tb else '无',
            ('样板「%s」：每张复制图例 %d 个、明细表 %d 个、说明/注释 %d 个%s。' % (
                tpl.SheetNumber, len(lg), len(sc), len(an), '，主视图放在样板平面视口的位置' if mc else '')) if tpl else '',
            '  '.join(notes)))
        data = [(r['sheet_no'], r['sheet_name'], r['view_name'], '1:%d' % r['scale'],
                 '%.0f × %.0f' % r['paper'], '1:%.0f' % r['need']) for r in rows]
        if not preview_dialog(TITLE + ' · 预览', intro,
                              [('图号', 110), ('图名', 230), ('视图名', 220), ('比例', 70), ('纸面 mm', 100), ('最小可用比例', 100)],
                              data, '生成'):
            return
        self.run_args = (src, rows, opt, tb, tpl)
        self.action = 'run'
        self.Close()

    # ---------------- Excel ----------------
    def _build_excel_tab(self, p):
        _lbl(p, ('① 导出：把全部图纸的图号、图名，以及图纸和图框上所有可写的文字参数（设计、校对、审核、日期、版本、项目名…）写成一张 Excel。\n'
                 '② 在 Excel 里改（不要改「%s」列，加行/删行都没关系；不想改的列可以整列删掉）。\n'
                 '③ 导入：按元素 ID 对应图纸（没有 ID 时按图号），先预览「旧 → 新」，确认后批量写入。图号互换也可以（自动避开撞号）。'
                 '\n支持 .xlsx 和 UTF-8 的 .csv。' % ID_COL), 16, 16, 760, 120)
        _btn(p, '导出全部图纸到 Excel', 16, 150, 220, 34, cb=self.on_export)
        _btn(p, '从 Excel 导入…', 250, 150, 220, 34, cb=self.on_import)

    def on_export(self):
        try:
            path, n, c = export_excel(all_sheets())
            forms.alert('已导出 %d 张图纸、%d 列：\n%s' % (n, c, path), title=TITLE)
            try:
                System.Diagnostics.Process.Start(path)
            except Exception:
                pass
        except Exception as ex:
            forms.alert('导出失败：%s' % ex, title=TITLE)

    def on_import(self):
        d = WF.OpenFileDialog()
        d.Filter = 'Excel / CSV (*.xlsx;*.csv)|*.xlsx;*.csv'
        d.InitialDirectory = KT_DIR if os.path.isdir(KT_DIR) else ''
        if d.ShowDialog() != WF.DialogResult.OK:
            return
        try:
            table = read_table(d.FileName)
        except Exception as ex:
            forms.alert('读不了这个文件（Excel 里开着也能读；如果是 .xls 老格式，请另存为 .xlsx）：%s' % ex, title=TITLE)
            return
        changes, probs = plan_import(table)
        if not changes:
            forms.alert('没有需要改的内容。' + ('\n' + '\n'.join(probs[:20]) if probs else ''), title=TITLE)
            return
        intro = '共 %d 处改动，涉及 %d 张图纸。%s' % (len(changes), len(set(thl_eid(c[0].Id) for c in changes)),
                                              ('\n注意：' + '；'.join(probs[:6]) + ('…' if len(probs) > 6 else '')) if probs else '')
        data = [(c[0].SheetNumber, c[1], c[2], c[3]) for c in changes]
        if not preview_dialog(TITLE + ' · 导入预览', intro, [('图纸', 140), ('字段', 160), ('旧值', 270), ('新值', 270)], data):
            return
        try:
            n, errs = apply_import(changes)
            forms.alert('已写入 %d 处。%s' % (n, ('\n失败 %d 处：\n' % len(errs) + '\n'.join(errs[:20])) if errs else '\n可 Ctrl+Z 整次撤销。'),
                        title=TITLE)
        except Exception as ex:
            forms.alert('写入失败，已全部回滚：%s' % ex, title=TITLE)


# ============================================================
# 主流程
# ============================================================

def main():
    while True:
        f = MainForm()
        ff_fit(f)
        f.ShowDialog()
        if f.action == 'pick':
            try:
                box = uidoc.Selection.PickBox(PickBoxStyle.Directional, '框选一个分区范围（从一角拖到对角）')
            except Exception:
                continue          # Esc 取消，回到窗口
            n = forms.ask_for_string(default='分区%d' % (len([z for z in f.zones if z.kind == 'pick']) + 1),
                                     prompt='这个分区叫什么（如 F栋、门卫室）', title=TITLE)
            if n:
                zs = [z for z in load_zones() if z.kind == 'pick']
                zs.append(Zone(n.strip(), 'pick', xy=(box.Min.X, box.Min.Y, box.Max.X, box.Max.Y)))
                save_picked(zs)
            continue
        if f.action == 'run':
            src, rows, opt, tb, tpl = f.run_args
            try:
                made, errs = execute(src, rows, opt, tb, tpl)
            except Exception as ex:
                forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
                return
            msg = '已生成 %d 张图纸：%s' % (len(made), '、'.join(r['sheet_no'] for r, s in made[:12]) + ('…' if len(made) > 12 else ''))
            if errs:
                msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:15]))
            msg += '\n\n整次可 Ctrl+Z 撤销。'
            forms.alert(msg, title=TITLE)
            if made:
                try:
                    uidoc.ActiveView = made[0][1]
                except Exception:
                    pass
        return


if __name__ == '__main__':
    main()
