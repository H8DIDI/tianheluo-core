# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '视图自动\n排版上图'
__author__ = 'didi'
__doc__ = ('把一批视图（平面、立面、剖面、详图、三维、图例、明细表）自动摆到图纸上：勾选视图 → 选图框 → 预览 → 生成。'
           '每张图的可用区按图框外形扣掉四边留白算（可改）；视口按「一行一行往里填」排布，一行放不下换下一行，'
           '一张图放不下就自动新建下一张（也可限制每张最多几个视图）。比例保持各视图原来的比例，不会改视图。\n'
           '排布方式：自动装箱（大图优先，行高自适应）或固定网格（列×行，每格居中）；起点可选左上/左下/居中。'
           '图号按前缀+序号自动生成并避开已有图号。已经在图纸上的视图自动跳过。整次可 Ctrl+Z 撤销。')

import io
import os
import re
import json
import traceback
import clr
import System
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from Autodesk.Revit import DB
from pyrevit import revit, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/form_fit.py
# @include _shared/compat.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = '视图自动排版上图'
FT = 304.8                      # 1 英尺 = 304.8 mm
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '视图排版设置.json')

DEFAULTS = {
    '说明': ('视图自动排版的设置（长度 mm，按图纸坐标）。margin_* = 图框四边留白（左边默认 25 是装订边，右边留给图签栏）；'
            'gap_mm = 视口之间的间距；cols/rows = 固定网格的列数和行数。'),
    'margin_left_mm': 25.0, 'margin_right_mm': 60.0, 'margin_top_mm': 10.0, 'margin_bottom_mm': 10.0,
    'gap_mm': 10.0,
    'mode': 'pack',            # pack 自动装箱 | grid 固定网格
    'anchor': 'topleft',       # topleft | bottomleft | center
    'cols': 2, 'rows': 2,
    'max_per_sheet': 0,        # 0 = 不限
    'number_prefix': 'P-', 'number_start': 1, 'number_digits': 3,
    'sheet_name_tpl': '{视图}',
}

VT = DB.ViewType
TYPE_LABEL = [
    (VT.FloorPlan, '楼层平面'), (VT.CeilingPlan, '天花板平面'), (VT.EngineeringPlan, '结构平面'),
    (VT.AreaPlan, '面积平面'), (VT.Elevation, '立面'), (VT.Section, '剖面'), (VT.Detail, '详图'),
    (VT.ThreeD, '三维'), (VT.DraftingView, '绘图视图'), (VT.Legend, '图例'), (VT.Schedule, '明细表'),
]
TYPE_NAME = dict(TYPE_LABEL)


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


# ============================================================
# 查询
# ============================================================

def _natural_key(s):
    return [int(t) if t.isdigit() else t.lower() for t in re.split('(\\d+)', s or '')]


def placed_view_ids():
    """已经放在某张图纸上的视图 id（图例可重复上图，这里仍按「已上图」跳过，避免重复）。"""
    used = set()
    for vp in DB.FilteredElementCollector(doc).OfClass(DB.Viewport).ToElements():
        used.add(thl_eid(vp.ViewId))
    for si in DB.FilteredElementCollector(doc).OfClass(DB.ScheduleSheetInstance).ToElements():
        try:
            used.add(thl_eid(si.ScheduleId))
        except Exception:
            pass
    return used


def candidate_views():
    used = placed_view_ids()
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements():
        try:
            if v.IsTemplate or v.ViewType not in TYPE_NAME:
                continue
            if isinstance(v, DB.ViewSchedule):
                if v.IsTitleblockRevisionSchedule or v.IsInternalKeynoteSchedule:
                    continue
            if thl_eid(v.Id) in used:
                continue
            out.append(v)
        except Exception:
            pass
    out.sort(key=lambda x: (TYPE_NAME.get(x.ViewType, ''), _natural_key(x.Name)))
    return out


def title_block_types():
    out = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks)
               .OfClass(DB.FamilySymbol).ToElements())
    out.sort(key=lambda s: (s.FamilyName, DB.Element.Name.GetValue(s)))
    return out


def _tb_name(s):
    return '%s : %s' % (s.FamilyName, DB.Element.Name.GetValue(s))


def used_sheet_numbers():
    return set(s.SheetNumber for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet).ToElements())


def _title_block_box(sheet):
    """图框在图纸上的外框（英尺）：(minx, miny, maxx, maxy)；没图框就取图纸轮廓。"""
    for tb in DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks) \
            .WhereElementIsNotElementType().ToElements():
        bb = tb.get_BoundingBox(sheet)
        if bb is not None:
            return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)
    o = sheet.Outline
    return (o.Min.U, o.Min.V, o.Max.U, o.Max.V)


# ============================================================
# 量视口尺寸：在临时图纸上放一次，读外框，再整体回滚
# ============================================================

def measure(views, tb_type):
    """返回 ({view_id: (宽mm, 高mm)}, 图框外框(英尺), 失败说明列表)。全程回滚，不留任何痕迹。"""
    sizes, errs = {}, []
    box = None
    t = DB.Transaction(doc, '量视口尺寸（会回滚）')
    t.Start()
    try:
        sh = DB.ViewSheet.Create(doc, tb_type.Id if tb_type is not None else DB.ElementId.InvalidElementId)
        doc.Regenerate()
        box = _title_block_box(sh)
        for v in views:
            try:
                if isinstance(v, DB.ViewSchedule):
                    si = DB.ScheduleSheetInstance.Create(doc, sh.Id, v.Id, DB.XYZ.Zero)
                    doc.Regenerate()
                    bb = si.get_BoundingBox(sh)
                    sizes[thl_eid(v.Id)] = ((bb.Max.X - bb.Min.X) * FT, (bb.Max.Y - bb.Min.Y) * FT)
                    doc.Delete(si.Id)
                else:
                    vp = DB.Viewport.Create(doc, sh.Id, v.Id, DB.XYZ.Zero)
                    doc.Regenerate()
                    o = vp.GetBoxOutline()
                    sizes[thl_eid(v.Id)] = ((o.MaximumPoint.X - o.MinimumPoint.X) * FT,
                                            (o.MaximumPoint.Y - o.MinimumPoint.Y) * FT)
                    doc.Delete(vp.Id)           # 删掉才能量下一个（同一视图只能上一张图一次，这里是不同视图，但保持图纸干净）
            except Exception as ex:
                errs.append('「%s」量不出尺寸：%s' % (v.Name, ex))
    finally:
        t.RollBack()
    return sizes, box, errs


# ============================================================
# 排布算法（纯计算，单位 mm，原点在可用区左上角，y 向下）
# ============================================================

def pack_sheets(items, W, H, gap, mode, cols, rows, max_per):
    """items = [(view, w, h)]。返回 (sheets, oversize)：
    sheets = [[(view, x, y, w, h), ...], ...]（x,y 为视口左上角相对可用区左上角，y 向下）；
    oversize = 单个视图本身就比可用区大的视图名。"""
    sheets, over = [], []
    if mode == 'grid':
        cw = (W - gap * (cols - 1)) / float(cols)
        ch = (H - gap * (rows - 1)) / float(rows)
        per = cols * rows
        if max_per > 0:
            per = min(per, max_per)
        cur = []
        for it in items:
            v, w, h = it
            if w > cw + 0.5 or h > ch + 0.5:
                over.append(v.Name)
            i = len(cur)
            r, c = i // cols, i % cols
            x0 = c * (cw + gap) + (cw - w) / 2.0
            y0 = r * (ch + gap) + (ch - h) / 2.0
            cur.append((v, x0, y0, w, h))
            if len(cur) >= per:
                sheets.append(cur)
                cur = []
        if cur:
            sheets.append(cur)
        return sheets, over

    # 自动装箱：大图优先，一行一行填；行放不下换行，整张放不下换图纸
    cur, row, x, y, rowh = [], [], 0.0, 0.0, 0.0

    def flush_sheet():
        if cur:
            sheets.append(list(cur))
        del cur[:]

    for v, w, h in items:
        if w > W + 0.5 or h > H + 0.5:
            over.append(v.Name)
        if max_per > 0 and len(cur) >= max_per:
            flush_sheet()
            x, y, rowh = 0.0, 0.0, 0.0
        if x > 0 and x + gap + w > W + 0.5:          # 这行放不下 → 换行
            y += rowh + gap
            x, rowh = 0.0, 0.0
        if y > 0 and y + h > H + 0.5:                # 这页放不下 → 换图纸
            flush_sheet()
            x, y, rowh = 0.0, 0.0, 0.0
        px = x + (gap if x > 0 else 0.0)
        cur.append((v, px, y, w, h))
        x = px + w
        rowh = max(rowh, h)
    flush_sheet()
    return sheets, over


def _shift_for_anchor(placed, W, H, anchor):
    """装箱后按起点整体平移：topleft 不动；bottomleft 贴下边；center 整体居中。"""
    if not placed or anchor == 'topleft':
        return 0.0, 0.0
    maxx = max(x + w for _, x, y, w, h in placed)
    maxy = max(y + h for _, x, y, w, h in placed)
    if anchor == 'bottomleft':
        return 0.0, H - maxy
    return (W - maxx) / 2.0, (H - maxy) / 2.0


# ============================================================
# 生成
# ============================================================

def next_numbers(count, prefix, start, digits):
    used = used_sheet_numbers()
    out, n = [], start
    while len(out) < count:
        no = '%s%0*d' % (prefix, digits, n)
        n += 1
        if no not in used:
            out.append(no)
            used.add(no)
    return out


def sheet_name(tpl, placed):
    names = [v.Name for v, _, _, _, _ in placed]
    shown = '、'.join(names[:3]) + ('等' if len(names) > 3 else '')
    return tpl.replace('{视图}', shown).replace('{数量}', str(len(names)))


def execute(plan, tb_type, box, opt):
    """plan = [(图号, 图名, [(view, x, y, w, h)...], (dx, dy)偏移mm)]；全部在一个事务组里。"""
    made, errs = [], []
    # 可用区左上角（英尺，图纸坐标）：图框左边+左留白，图框顶边-上留白
    ox = box[0] + opt['margin_left_mm'] / FT
    oy = box[3] - opt['margin_top_mm'] / FT
    tg = DB.TransactionGroup(doc, '天河落 · 视图自动排版')
    tg.Start()
    try:
        t = DB.Transaction(doc, '视图排版：建图纸并放视口')
        t.Start()
        try:
            for no, name, placed, (dx, dy) in plan:
                try:
                    sh = DB.ViewSheet.Create(doc, tb_type.Id if tb_type is not None else DB.ElementId.InvalidElementId)
                    sh.SheetNumber = no
                    sh.Name = name
                    for v, x, y, w, h in placed:
                        cx = ox + (x + dx + w / 2.0) / FT
                        cy = oy - (y + dy + h / 2.0) / FT
                        pt = DB.XYZ(cx, cy, 0)
                        try:
                            if isinstance(v, DB.ViewSchedule):
                                si = DB.ScheduleSheetInstance.Create(doc, sh.Id, v.Id, DB.XYZ.Zero)
                                doc.Regenerate()
                                bb = si.get_BoundingBox(sh)
                                mid = DB.XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0)
                                DB.ElementTransformUtils.MoveElement(doc, si.Id, pt - mid)
                            else:
                                vp = DB.Viewport.Create(doc, sh.Id, v.Id, pt)
                                doc.Regenerate()
                                vp.SetBoxCenter(pt)
                        except Exception as ex:
                            errs.append('「%s」放「%s」失败：%s' % (no, v.Name, ex))
                    made.append((no, name, len(placed)))
                except Exception as ex:
                    errs.append('建图纸「%s」失败：%s' % (no, ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return made, errs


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


def preview_dialog(title, intro, headers, rows, ok_text='生成'):
    f = WF.Form()
    f.Text = title
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.ClientSize = SD.Size(860, 540)
    lb = WF.Label()
    lb.Text = intro
    lb.Location = SD.Point(12, 8)
    lb.Size = SD.Size(836, 70)
    lb.Anchor = WF.AnchorStyles.Top | WF.AnchorStyles.Left | WF.AnchorStyles.Right
    f.Controls.Add(lb)
    lv = WF.ListView()
    lv.View = WF.View.Details
    lv.FullRowSelect = True
    lv.GridLines = True
    lv.Location = SD.Point(12, 82)
    lv.Size = SD.Size(836, 404)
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
    ok.Location = SD.Point(620, 496)
    ok.Anchor = WF.AnchorStyles.Bottom | WF.AnchorStyles.Right
    ok.DialogResult = WF.DialogResult.OK
    ca = WF.Button()
    ca.Text = '取消'
    ca.Size = SD.Size(110, 30)
    ca.Location = SD.Point(738, 496)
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
        self.ClientSize = SD.Size(820, 660)
        self.result = None
        p = self
        self.views = candidate_views()
        _lbl(p, '勾选要上图的视图（已在图纸上的自动不显示）', 12, 8, 500)
        _lbl(p, '类型', 520, 8, 40)
        self.c_type = _combo(p, ['全部'] + [n for _, n in TYPE_LABEL], 562, 8, 150)
        self.c_type.SelectedIndex = 0
        self.c_type.SelectedIndexChanged += lambda s, e: self.refresh()
        lv = WF.ListView()
        lv.View = WF.View.Details
        lv.CheckBoxes = True
        lv.FullRowSelect = True
        lv.GridLines = True
        lv.Location = SD.Point(12, 38)
        lv.Size = SD.Size(690, 230)
        lv.Columns.Add('视图名称', 380)
        lv.Columns.Add('类型', 120)
        lv.Columns.Add('比例', 100)
        p.Controls.Add(lv)
        self.lv = lv
        _btn(p, '全选', 712, 38, 96, cb=lambda: self.set_all(True))
        _btn(p, '全不选', 712, 72, 96, cb=lambda: self.set_all(False))
        self.refresh()

        y = 282
        self.tbs = title_block_types()
        _lbl(p, '图框', 12, y, 90)
        self.c_tb = _combo(p, ['（不放图框）'] + [_tb_name(s) for s in self.tbs], 106, y, 460)
        self.c_tb.SelectedIndex = 1 if self.tbs else 0
        y += 34
        _lbl(p, '排布方式', 12, y, 90)
        self.c_mode = _combo(p, ['自动装箱（大图优先，一行行填）', '固定网格（列×行，每格居中）'], 106, y, 260)
        self.c_mode.SelectedIndex = 1 if CFG['mode'] == 'grid' else 0
        _lbl(p, '列', 380, y, 20)
        self.t_cols = _text(p, CFG['cols'], 402, y, 40)
        _lbl(p, '行', 452, y, 20)
        self.t_rows = _text(p, CFG['rows'], 474, y, 40)
        _lbl(p, '每张最多', 530, y, 70)
        self.t_max = _text(p, CFG['max_per_sheet'], 604, y, 40)
        _lbl(p, '（0=不限）', 650, y, 80)
        y += 34
        _lbl(p, '起点', 12, y, 90)
        self.c_anchor = _combo(p, ['左上角', '左下角', '居中'], 106, y, 120)
        self.c_anchor.SelectedIndex = {'topleft': 0, 'bottomleft': 1, 'center': 2}.get(CFG['anchor'], 0)
        _lbl(p, '间距 mm', 246, y, 70)
        self.t_gap = _text(p, CFG['gap_mm'], 320, y, 50)
        y += 34
        _lbl(p, '留白 mm', 12, y, 90)
        _lbl(p, '左', 106, y, 20)
        self.t_ml = _text(p, CFG['margin_left_mm'], 128, y, 50)
        _lbl(p, '右', 190, y, 20)
        self.t_mr = _text(p, CFG['margin_right_mm'], 212, y, 50)
        _lbl(p, '上', 274, y, 20)
        self.t_mt = _text(p, CFG['margin_top_mm'], 296, y, 50)
        _lbl(p, '下', 358, y, 20)
        self.t_mb = _text(p, CFG['margin_bottom_mm'], 380, y, 50)
        _lbl(p, '（右边留给图签栏；图框外形减去四边留白 = 可用区）', 440, y, 360)
        y += 34
        _lbl(p, '图号', 12, y, 90)
        self.t_pre = _text(p, CFG['number_prefix'], 106, y, 110)
        _lbl(p, '起始', 226, y, 40)
        self.t_start = _text(p, CFG['number_start'], 268, y, 50)
        _lbl(p, '位数', 328, y, 40)
        self.t_dig = _text(p, CFG['number_digits'], 370, y, 40)
        y += 34
        _lbl(p, '图名模板', 12, y, 90)
        self.t_name = _text(p, CFG['sheet_name_tpl'], 106, y, 300)
        _lbl(p, '{视图}=本张视图名（多个用顿号），{数量}=本张视图个数', 416, y, 390)
        y += 44
        _btn(p, '计算并预览…', 560, y, 130, 32, cb=self.on_run)
        _btn(p, '关闭', 700, y, 100, 32, cb=self.Close)

    def refresh(self):
        sel = self.c_type.SelectedIndex
        label = None if sel <= 0 else TYPE_LABEL[sel - 1][1]
        old = set(thl_eid(it.Tag.Id) for it in self.lv.Items if it.Checked) if self.lv.Items.Count else set()
        self.lv.Items.Clear()
        for v in self.views:
            tn = TYPE_NAME.get(v.ViewType, '')
            if label is not None and tn != label:
                continue
            try:
                sc = '1:%d' % v.Scale if not isinstance(v, DB.ViewSchedule) else ''
            except Exception:
                sc = ''
            it = WF.ListViewItem(v.Name)
            it.SubItems.Add(tn)
            it.SubItems.Add(sc)
            it.Tag = v
            it.Checked = thl_eid(v.Id) in old
            self.lv.Items.Add(it)

    def set_all(self, on):
        for it in self.lv.Items:
            it.Checked = on

    def options(self):
        o = {
            'mode': 'grid' if self.c_mode.SelectedIndex == 1 else 'pack',
            'cols': max(1, int(self.t_cols.Text)), 'rows': max(1, int(self.t_rows.Text)),
            'max_per_sheet': max(0, int(self.t_max.Text)),
            'anchor': ['topleft', 'bottomleft', 'center'][self.c_anchor.SelectedIndex],
            'gap_mm': float(self.t_gap.Text),
            'margin_left_mm': float(self.t_ml.Text), 'margin_right_mm': float(self.t_mr.Text),
            'margin_top_mm': float(self.t_mt.Text), 'margin_bottom_mm': float(self.t_mb.Text),
            'number_prefix': self.t_pre.Text, 'number_start': int(self.t_start.Text),
            'number_digits': max(1, int(self.t_dig.Text)), 'sheet_name_tpl': self.t_name.Text or '{视图}',
        }
        return o

    def on_run(self):
        try:
            opt = self.options()
        except Exception:
            forms.alert('数字格式不对：列、行、间距、留白、起始号、位数都要填数字。', title=TITLE)
            return
        views = [it.Tag for it in self.lv.Items if it.Checked]
        if not views:
            forms.alert('先勾选要上图的视图。', title=TITLE)
            return
        tb = self.tbs[self.c_tb.SelectedIndex - 1] if self.c_tb.SelectedIndex > 0 else None
        try:
            sizes, box, merrs = measure(views, tb)
        except Exception:
            forms.alert('量视口尺寸失败（已回滚，模型没变）：\n%s' % traceback.format_exc()[-1200:], title=TITLE)
            return
        if box is None:
            forms.alert('取不到图框外形。', title=TITLE)
            return
        W = (box[2] - box[0]) * FT - opt['margin_left_mm'] - opt['margin_right_mm']
        H = (box[3] - box[1]) * FT - opt['margin_top_mm'] - opt['margin_bottom_mm']
        if W <= 50 or H <= 50:
            forms.alert('可用区只剩 %.0f × %.0f mm，留白设得太大了。' % (W, H), title=TITLE)
            return
        items = [(v, sizes[thl_eid(v.Id)][0], sizes[thl_eid(v.Id)][1]) for v in views if thl_eid(v.Id) in sizes]
        if opt['mode'] == 'pack':
            items.sort(key=lambda it: -(it[1] * it[2]))
        sheets, over = pack_sheets(items, W, H, opt['gap_mm'], opt['mode'], opt['cols'], opt['rows'], opt['max_per_sheet'])
        if not sheets:
            forms.alert('没有可排的视图。\n' + '\n'.join(merrs[:10]), title=TITLE)
            return
        nos = next_numbers(len(sheets), opt['number_prefix'], opt['number_start'], opt['number_digits'])
        plan, rows = [], []
        for no, placed in zip(nos, sheets):
            dx, dy = _shift_for_anchor(placed, W, H, opt['anchor']) if opt['mode'] == 'pack' else (0.0, 0.0)
            nm = sheet_name(opt['sheet_name_tpl'], placed)
            plan.append((no, nm, placed, (dx, dy)))
            rows.append((no, nm, len(placed), '、'.join(v.Name for v, _, _, _, _ in placed)[:80]))
        notes = []
        if over:
            notes.append('有 %d 个视图比可用区还大（会超出图框，需手动调比例）：%s' % (len(over), '、'.join(over[:5])))
        if merrs:
            notes.append('%d 个视图量不出尺寸，已跳过。' % len(merrs))
        intro = ('将新建 %d 张图纸，共放 %d 个视图（图框：%s；可用区 %.0f × %.0f mm；%s）。视图比例不变。\n%s' % (
            len(plan), len(items), _tb_name(tb) if tb else '无', W, H,
            '固定网格 %d×%d' % (opt['cols'], opt['rows']) if opt['mode'] == 'grid' else '自动装箱', '\n'.join(notes)))
        if not preview_dialog(TITLE + ' · 预览', intro,
                              [('图号', 100), ('图名', 260), ('视图数', 70), ('包含的视图', 380)], rows, '生成'):
            return
        self.result = (plan, tb, box, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    plan, tb, box, opt = f.result
    save_cfg(dict((k, v) for k, v in opt.items()))
    try:
        made, errs = execute(plan, tb, box, opt)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已生成 %d 张图纸：%s' % (len(made), '、'.join(m[0] for m in made[:12]) + ('…' if len(made) > 12 else ''))
    if errs:
        msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:15]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
