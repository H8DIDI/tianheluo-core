# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '装配体\n一键出图'
__author__ = 'didi'
__doc__ = ('给选中的装配体一键出图：自动建装配体视图（三维正交、前/后/左/右/顶立面、详图剖面 A/B、水平详图、材料提取明细表），'
           '每个装配体建一张图纸（套指定图框），视图按图框可用区一行行排好。装配体里已有的同类视图不会重复建，只放上图纸。\n'
           '装配体要先在项目里建好（选中构件 → 创建装配体）。不改装配体本身，整次可 Ctrl+Z 撤销。')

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
# @include _shared/ui_kit.py
# @include _shared/layout_pack.py

doc = revit.doc
uidoc = revit.uidoc
TITLE = '装配体一键出图'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '装配体出图设置.json')
OR = DB.AssemblyDetailViewOrientation
# (显示名, 种类, 参数)
VIEW_KINDS = [('三维正交', '3d', None), ('前立面', 'detail', OR.ElevationFront), ('后立面', 'detail', OR.ElevationBack),
              ('左立面', 'detail', OR.ElevationLeft), ('右立面', 'detail', OR.ElevationRight), ('顶部立面', 'detail', OR.ElevationTop),
              ('详图剖面 A', 'detail', OR.DetailSectionA), ('详图剖面 B', 'detail', OR.DetailSectionB),
              ('水平详图', 'detail', OR.HorizontalDetail), ('材料提取明细表', 'mat', None)]
DEFAULTS = {'说明': '装配体出图的设置（长度 mm）。margin_* = 图框四边留白；gap_mm = 视口间距。',
            'margin_left_mm': 25.0, 'margin_right_mm': 60.0, 'margin_top_mm': 10.0, 'margin_bottom_mm': 10.0, 'gap_mm': 10.0,
            'kinds': ['三维正交', '前立面', '左立面', '顶部立面', '材料提取明细表'], 'number_prefix': ''}


def load_cfg():
    c = dict(DEFAULTS)
    try:
        if os.path.exists(CFG_FILE):
            with io.open(CFG_FILE, 'r', encoding='utf-8-sig') as f:
                c.update(json.load(f))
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

def assemblies():
    out = list(DB.FilteredElementCollector(doc).OfClass(DB.AssemblyInstance).ToElements())
    out.sort(key=lambda a: natural_key(a.Name))
    return out


def title_block_types():
    out = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).OfClass(DB.FamilySymbol).ToElements())
    out.sort(key=lambda s: (s.FamilyName, DB.Element.Name.GetValue(s)))
    return out


def _tb_name(s):
    return '%s : %s' % (s.FamilyName, DB.Element.Name.GetValue(s))


def asm_views(a):
    """装配体已有的视图 {id整数: View}。"""
    out = {}
    try:
        for i in DB.AssemblyViewUtils.AcquireAssemblyViews(doc, a.Id):
            v = doc.GetElement(i)
            if v is not None:
                out[thl_eid(i)] = v
    except Exception:
        pass
    return out


def kind_of_view(v):
    """已有视图归到哪一种（用来判断「已经有了」）；认不出返回 None。"""
    try:
        if isinstance(v, DB.View3D):
            return '三维正交'
        if isinstance(v, DB.ViewSchedule):
            return '材料提取明细表'
        n = v.Name
        for label, k, o in VIEW_KINDS:
            if k == 'detail' and (label in n or str(o) in n):
                return label
    except Exception:
        pass
    return None


# ============================================================
# 生成
# ============================================================

def create_views(a, wanted):
    """建缺的视图，返回 [View]（含已有的同类视图）。"""
    errs, views = [], []
    have = asm_views(a)
    have_kinds = {}
    for v in have.values():
        k = kind_of_view(v)
        if k:
            have_kinds.setdefault(k, v)
    for label, k, o in VIEW_KINDS:
        if label not in wanted:
            continue
        if label in have_kinds:
            views.append(have_kinds[label])
            continue
        try:
            if k == '3d':
                v = DB.AssemblyViewUtils.Create3DOrthographic(doc, a.Id)
            elif k == 'detail':
                v = DB.AssemblyViewUtils.CreateDetailSection(doc, a.Id, o)
            else:
                v = DB.AssemblyViewUtils.CreateMaterialTakeoff(doc, a.Id)
            views.append(v)
        except Exception as ex:
            errs.append('「%s」建「%s」失败（这种视图可能已经存在，没认出来；已有的请手动放上图纸）：%s' % (a.Name, label, ex))
    return views, errs


def tb_box(sheet):
    for tb in DB.FilteredElementCollector(doc, sheet.Id).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().ToElements():
        bb = tb.get_BoundingBox(sheet)
        if bb is not None:
            return (bb.Min.X, bb.Min.Y, bb.Max.X, bb.Max.Y)
    o = sheet.Outline
    return (o.Min.U, o.Min.V, o.Max.U, o.Max.V)


def place_on_sheet(sheet, views, opt):
    """视图先全部放到图纸原点量尺寸，再按行排布后移到位。返回问题列表。"""
    errs = []
    box = tb_box(sheet)
    W = (box[2] - box[0]) * FT - opt['margin_left_mm'] - opt['margin_right_mm']
    H = (box[3] - box[1]) * FT - opt['margin_top_mm'] - opt['margin_bottom_mm']
    items = []
    for v in views:
        try:
            if isinstance(v, DB.ViewSchedule):
                si = DB.ScheduleSheetInstance.Create(doc, sheet.Id, v.Id, DB.XYZ.Zero)
                doc.Regenerate()
                bb = si.get_BoundingBox(sheet)
                items.append((v, si, (bb.Max.X - bb.Min.X) * FT, (bb.Max.Y - bb.Min.Y) * FT, (bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2))
            else:
                vp = DB.Viewport.Create(doc, sheet.Id, v.Id, DB.XYZ.Zero)
                doc.Regenerate()
                o = vp.GetBoxOutline()
                items.append((v, vp, (o.MaximumPoint.X - o.MinimumPoint.X) * FT, (o.MaximumPoint.Y - o.MinimumPoint.Y) * FT, 0.0, 0.0))
        except Exception as ex:
            errs.append('「%s」放不上图纸：%s' % (v.Name, ex))
    if not items:
        return errs
    lookup = dict((thl_eid(i[0].Id), i) for i in items)
    packed, over = pack_sheets([(i[0], i[2], i[3]) for i in items], W, H, opt['gap_mm'], 'pack', 1, 1, 0)
    if over:
        errs.append('图纸「%s」：视图比可用区大（需手动调比例）：%s' % (sheet.SheetNumber, '、'.join(over[:4])))
    ox = box[0] + opt['margin_left_mm'] / FT
    oy = box[3] - opt['margin_top_mm'] / FT
    # 多出来的页放不下：叠在同一张图上并提示
    flat = [p for pg in packed for p in pg]
    if len(packed) > 1:
        errs.append('图纸「%s」放不下全部视图，后面的叠在第一张可用区里，请手动调整。' % sheet.SheetNumber)
    for v, x, y, w, h in flat:
        _, el, _, _, cx0, cy0 = lookup[thl_eid(v.Id)]
        pt = DB.XYZ(ox + (x + w / 2.0) / FT, oy - (y + h / 2.0) / FT, 0)
        try:
            if isinstance(v, DB.ViewSchedule):
                DB.ElementTransformUtils.MoveElement(doc, el.Id, pt - DB.XYZ(cx0, cy0, 0))
            else:
                el.SetBoxCenter(pt)
        except Exception as ex:
            errs.append('「%s」移位失败：%s' % (v.Name, ex))
    return errs


def execute(asms, tb_type, wanted, opt):
    made, errs = [], []
    tg = DB.TransactionGroup(doc, '天河落 · 装配体出图')
    tg.Start()
    try:
        for a in asms:
            t = DB.Transaction(doc, '装配体出图：' + a.Name)
            t.Start()
            try:
                views, e1 = create_views(a, wanted)
                errs += e1
                tbid = tb_type.Id if tb_type is not None else DB.ElementId.InvalidElementId
                sheet = DB.AssemblyViewUtils.CreateSheet(doc, a.Id, tbid)
                if opt['number_prefix']:
                    try:
                        sheet.SheetNumber = opt['number_prefix'] + sheet.SheetNumber
                    except Exception:
                        pass
                doc.Regenerate()
                errs += place_on_sheet(sheet, views, opt)
                made.append((a.Name, sheet.SheetNumber, len(views)))
                t.Commit()
            except Exception as ex:
                t.RollBack()
                errs.append('装配体「%s」失败，已回滚这一个：%s' % (a.Name, ex))
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return made, errs


# ============================================================
# 界面
# ============================================================

class MainForm(WF.Form):
    def __init__(self):
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(820, 600)
        self.result = None
        p = self
        self.asms = assemblies()
        ui_lbl(p, '勾选要出图的装配体', 12, 8, 300)
        self.lv = ui_checklist(p, [('装配体', 280), ('构件数', 70)], 12, 34, 400, 300)
        for a in self.asms:
            try:
                n = a.GetMemberIds().Count
            except Exception:
                n = ''
            ui_item(self.lv, [a.Name, n], a)
        ui_btn(p, '全选', 12, 340, 80, cb=lambda: self.set_all(self.lv, True))
        ui_btn(p, '全不选', 98, 340, 80, cb=lambda: self.set_all(self.lv, False))
        ui_lbl(p, '要建/放哪些视图', 430, 8, 300)
        self.lv2 = ui_checklist(p, [('视图', 340)], 430, 34, 370, 300)
        for label, k, o in VIEW_KINDS:
            ui_item(self.lv2, [label], label, label in CFG.get('kinds', []))
        self.tbs = title_block_types()
        y = 384
        ui_lbl(p, '图框', 12, y, 50)
        self.c_tb = ui_combo(p, ['（不放图框）'] + [_tb_name(s) for s in self.tbs], 66, y, 420)
        self.c_tb.SelectedIndex = 1 if self.tbs else 0
        ui_lbl(p, '图号前缀', 500, y, 70)
        self.t_pre = ui_text(p, CFG['number_prefix'], 574, y, 100)
        y += 34
        ui_lbl(p, '留白 mm', 12, y, 60)
        ui_lbl(p, '左', 76, y, 20)
        self.t_ml = ui_text(p, CFG['margin_left_mm'], 98, y, 50)
        ui_lbl(p, '右', 160, y, 20)
        self.t_mr = ui_text(p, CFG['margin_right_mm'], 182, y, 50)
        ui_lbl(p, '上', 244, y, 20)
        self.t_mt = ui_text(p, CFG['margin_top_mm'], 266, y, 50)
        ui_lbl(p, '下', 328, y, 20)
        self.t_mb = ui_text(p, CFG['margin_bottom_mm'], 350, y, 50)
        ui_lbl(p, '视口间距', 420, y, 70)
        self.t_gap = ui_text(p, CFG['gap_mm'], 494, y, 50)
        y += 44
        ui_lbl(p, '图号用系统自动生成的（由装配体名称来），前缀可加在前面。装配体里已有的同类视图只放上图纸，不重复建。', 12, y, 790, 40)
        y += 60
        ui_btn(p, '预览并生成…', 560, y, 130, 32, cb=self.on_run)
        ui_btn(p, '关闭', 700, y, 100, 32, cb=self.Close)
        if not self.asms:
            forms.alert('项目里还没有装配体。先选中一组构件 → 创建装配体，再运行本插件。', title=TITLE)

    def set_all(self, lv, on):
        for it in lv.Items:
            it.Checked = on

    def on_run(self):
        try:
            opt = {'margin_left_mm': float(self.t_ml.Text), 'margin_right_mm': float(self.t_mr.Text), 'margin_top_mm': float(self.t_mt.Text),
                   'margin_bottom_mm': float(self.t_mb.Text), 'gap_mm': float(self.t_gap.Text), 'number_prefix': self.t_pre.Text}
        except Exception:
            forms.alert('留白和间距要填数字（mm）。', title=TITLE)
            return
        asms = [it.Tag for it in self.lv.Items if it.Checked]
        wanted = [it.Tag for it in self.lv2.Items if it.Checked]
        if not asms or not wanted:
            forms.alert('至少勾选一个装配体和一种视图。', title=TITLE)
            return
        tb = self.tbs[self.c_tb.SelectedIndex - 1] if self.c_tb.SelectedIndex > 0 else None
        opt['kinds'] = wanted
        rows = []
        for a in asms:
            have = set(filter(None, [kind_of_view(v) for v in asm_views(a).values()]))
            rows.append((a.Name, '、'.join(w for w in wanted if w not in have) or '（无）', '、'.join(w for w in wanted if w in have) or '（无）'))
        if not ui_preview(TITLE + ' · 预览', '将为 %d 个装配体各建一张图纸（图框：%s），并新建缺的视图、全部放上图纸。' % (len(asms), _tb_name(tb) if tb else '无'),
                          [('装配体', 280), ('要新建的视图', 300), ('已有（只放上图）', 240)], rows, '生成'):
            return
        self.result = (asms, tb, wanted, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    asms, tb, wanted, opt = f.result
    save_cfg(opt)
    try:
        made, errs = execute(asms, tb, wanted, opt)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已出图 %d 张：%s' % (len(made), '、'.join('%s(%s)' % (m[0], m[1]) for m in made[:6]) + ('…' if len(made) > 6 else ''))
    if errs:
        msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:15]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
