# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '批量建视图'
__author__ = 'didi'
__doc__ = ('按条件一次建一批视图，建完不改任何已有视图：①按楼层建平面（楼层/天花板/结构平面）；②按范围框建平面（范围框 × 楼层，自动套范围框裁剪）；'
           '③按房间建平面（按房间外框加偏移裁剪）；④按房间建三维（截面框围住房间）；⑤按构件类别建三维（每个构件一个三维视图，截面框围住它）。\n'
           '可选「视图样板」自动套用；平面类可选「从属视图」（挂在你选的父视图下，随父视图更新）。视图名用模板自动起：'
           '{楼层}{范围框}{房间号}{房间名}{类别}{类型}{序号}。生成前先预览，整次可 Ctrl+Z 撤销。')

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

doc = revit.doc
uidoc = revit.uidoc
TITLE = '批量建视图'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '批量建视图设置.json')
MODES = ['按楼层建平面', '按范围框建平面（范围框 × 楼层）', '按房间建平面（按房间裁剪）', '按房间建三维（截面框围住房间）',
         '按构件类别建三维（每个构件一个）']
PLAN_FAMILIES = ['FloorPlan', 'CeilingPlan', 'StructuralPlan']
CATS = [('墙', 'OST_Walls'), ('柱', 'OST_Columns'), ('结构柱', 'OST_StructuralColumns'), ('结构框架/梁', 'OST_StructuralFraming'),
        ('楼板', 'OST_Floors'), ('门', 'OST_Doors'), ('窗', 'OST_Windows'), ('机械设备', 'OST_MechanicalEquipment'),
        ('电气设备', 'OST_ElectricalEquipment'), ('管道', 'OST_PipeCurves'), ('风管', 'OST_DuctCurves'),
        ('桥架', 'OST_CableTray'), ('卫浴装置', 'OST_PlumbingFixtures'), ('楼梯', 'OST_Stairs'), ('常规模型', 'OST_GenericModel')]
MAX_ELEMENT_VIEWS = 200

DEFAULTS = {'说明': '批量建视图的设置。offset_mm = 房间/构件裁剪或截面框向外扩的距离（mm）；name_tpl = 视图名模板。',
            'offset_mm': 500.0, 'name_tpl': '{楼层}-{房间号}{房间名}', 'dependent': False}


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

def _nm(e):
    return DB.Element.Name.GetValue(e)


def levels():
    return sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level).ToElements(), key=lambda l: l.Elevation)


def scope_boxes():
    return sorted(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest)
                  .WhereElementIsNotElementType().ToElements(), key=lambda e: natural_key(e.Name))


def rooms():
    out = []
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType().ToElements():
        try:
            if r.Area > 0 and r.Level is not None:
                out.append(r)
        except Exception:
            pass
    out.sort(key=lambda r: (r.Level.Elevation, natural_key(room_no(r))))
    return out


def _param_str(e, bip):
    try:
        p = e.get_Parameter(bip)
        return (p.AsString() or '') if p is not None else ''
    except Exception:
        return ''


def room_no(r):
    return _param_str(r, DB.BuiltInParameter.ROOM_NUMBER)


def room_name(r):
    return _param_str(r, DB.BuiltInParameter.ROOM_NAME)


def view_family_types(families):
    """families = ['FloorPlan', ...] → [ViewFamilyType]"""
    out = []
    for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType).ToElements():
        try:
            if str(t.ViewFamily) in families:
                out.append(t)
        except Exception:
            pass
    out.sort(key=lambda t: (str(t.ViewFamily), _nm(t)))
    return out


def view_templates(plan):
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements():
        try:
            if not v.IsTemplate:
                continue
            is_plan = v.ViewType in (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)
            if plan == is_plan and (plan or v.ViewType == DB.ViewType.ThreeD):
                out.append(v)
        except Exception:
            pass
    out.sort(key=lambda v: natural_key(v.Name))
    return out


def parent_plans():
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan).ToElements():
        try:
            if v.IsTemplate or v.GetPrimaryViewId() != DB.ElementId.InvalidElementId:
                continue
            if v.ViewType not in (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan):
                continue
            out.append(v)
        except Exception:
            pass
    out.sort(key=lambda v: natural_key(v.Name))
    return out


def category_elements(bic_name):
    bic = getattr(DB.BuiltInCategory, bic_name, None)
    if bic is None:
        return []
    return list(DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType().ToElements())


# ============================================================
# 计划：纯数据，先预览再执行
# ============================================================

def fmt_name(tpl, **kw):
    s = tpl
    for k, v in kw.items():
        s = s.replace('{%s}' % k, '%s' % v)
    return re.sub('[\\\\:{}\\[\\]|;<>?`~]', '-', s).strip(' -') or '视图'


def build_plan(mode, objs, lvls, opt):
    """返回 [dict(name, kind, level, obj, ...)]。kind: plan | plan_scope | plan_room | 3d_room | 3d_el"""
    rows = []
    n = 0
    if mode == 0:
        for lv in objs:
            rows.append({'name': fmt_name(opt['name_tpl'], 楼层=lv.Name, 序号=len(rows) + 1, 范围框='', 房间号='', 房间名='', 类别='', 类型=''),
                         'kind': 'plan', 'level': lv, 'obj': lv, 'src': '楼层 ' + lv.Name})
    elif mode == 1:
        for sb in objs:
            for lv in lvls:
                rows.append({'name': fmt_name(opt['name_tpl'], 楼层=lv.Name, 范围框=sb.Name, 序号=len(rows) + 1, 房间号='', 房间名='', 类别='', 类型=''),
                             'kind': 'plan_scope', 'level': lv, 'obj': sb, 'src': '范围框 %s @ %s' % (sb.Name, lv.Name)})
    elif mode in (2, 3):
        for r in objs:
            rows.append({'name': fmt_name(opt['name_tpl'], 楼层=r.Level.Name, 房间号=room_no(r), 房间名=room_name(r), 序号=len(rows) + 1, 范围框='', 类别='房间', 类型=''),
                         'kind': 'plan_room' if mode == 2 else '3d_room', 'level': r.Level, 'obj': r,
                         'src': '房间 %s %s' % (room_no(r), room_name(r))})
    else:
        for label, els in objs:
            for e in els:
                try:
                    tn = _nm(doc.GetElement(e.GetTypeId()))
                except Exception:
                    tn = ''
                rows.append({'name': fmt_name(opt['name_tpl'], 类别=label, 类型=tn, 序号=len(rows) + 1, 楼层='', 范围框='', 房间号=str(thl_eid(e.Id)), 房间名=''),
                             'kind': '3d_el', 'level': None, 'obj': e, 'src': '%s %s' % (label, thl_eid(e.Id))})
    return rows


def unique_names(rows, used):
    for r in rows:
        base, n, nm = r['name'], 2, r['name']
        while nm in used:
            nm = '%s (%d)' % (base, n)
            n += 1
        used.add(nm)
        r['name'] = nm


def existing_view_names():
    return set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements())


# ============================================================
# 执行
# ============================================================

def _crop_plan_to_box(view, wmin, wmax):
    view.CropBoxActive = True
    cb = view.CropBox
    tr = cb.Transform
    inv = tr.Inverse
    pts = [inv.OfPoint(DB.XYZ(x, y, 0)) for x in (wmin.X, wmax.X) for y in (wmin.Y, wmax.Y)]
    nb = DB.BoundingBoxXYZ()
    nb.Transform = tr
    nb.Min = DB.XYZ(min(p.X for p in pts), min(p.Y for p in pts), cb.Min.Z)
    nb.Max = DB.XYZ(max(p.X for p in pts), max(p.Y for p in pts), cb.Max.Z)
    view.CropBox = nb
    try:
        view.CropBoxVisible = False
    except Exception:
        pass


def _section_box(view3d, bb, off):
    nb = DB.BoundingBoxXYZ()
    nb.Min = DB.XYZ(bb.Min.X - off, bb.Min.Y - off, bb.Min.Z - off)
    nb.Max = DB.XYZ(bb.Max.X + off, bb.Max.Y + off, bb.Max.Z + off)
    view3d.SetSectionBox(nb)


def execute(plan, vft, tpl, dep_parent, off_ft):
    made, errs = [], []
    tg = DB.TransactionGroup(doc, '天河落 · 批量建视图')
    tg.Start()
    try:
        t = DB.Transaction(doc, '批量建视图')
        t.Start()
        try:
            for r in plan:
                try:
                    k = r['kind']
                    v = None
                    if k in ('plan', 'plan_scope', 'plan_room') and dep_parent is not None and k != 'plan' \
                            and dep_parent.GenLevel is not None and thl_eid(dep_parent.GenLevel.Id) == thl_eid(r['level'].Id):
                        v = doc.GetElement(dep_parent.Duplicate(DB.ViewDuplicateOption.AsDependent))
                    elif k in ('plan', 'plan_scope', 'plan_room'):
                        if dep_parent is not None and k != 'plan':
                            errs.append('「%s」：父视图不在 %s，改建独立视图' % (r['name'], r['level'].Name))
                        v = DB.ViewPlan.Create(doc, vft.Id, r['level'].Id)
                    else:
                        v = DB.View3D.CreateIsometric(doc, vft.Id)
                    if tpl is not None:
                        try:
                            v.ViewTemplateId = tpl.Id
                        except Exception as ex:
                            errs.append('「%s」套视图样板失败：%s' % (r['name'], ex))
                    v.Name = r['name']
                    doc.Regenerate()
                    if k == 'plan_scope':
                        p = v.get_Parameter(DB.BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)
                        if p is None or p.IsReadOnly or not p.Set(r['obj'].Id):
                            errs.append('「%s」套范围框失败（视图样板锁定了范围框？）' % r['name'])
                        v.CropBoxActive = True
                    elif k == 'plan_room':
                        bb = r['obj'].get_BoundingBox(None)
                        _crop_plan_to_box(v, DB.XYZ(bb.Min.X - off_ft, bb.Min.Y - off_ft, 0), DB.XYZ(bb.Max.X + off_ft, bb.Max.Y + off_ft, 0))
                    elif k in ('3d_room', '3d_el'):
                        bb = r['obj'].get_BoundingBox(None)
                        if bb is None:
                            raise Exception('取不到构件外框')
                        _section_box(v, bb, off_ft)
                    made.append((r['name'], v))
                except Exception as ex:
                    errs.append('「%s」失败：%s' % (r['name'], ex))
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

class MainForm(WF.Form):
    def __init__(self):
        self.Text = TITLE
        self.Font = SD.Font('Microsoft YaHei UI', 9.0)
        self.StartPosition = WF.FormStartPosition.CenterScreen
        self.FormBorderStyle = WF.FormBorderStyle.FixedDialog
        self.MaximizeBox = False
        self.ClientSize = SD.Size(860, 640)
        self.result = None
        p = self
        self.lvls = levels()
        self.sbs = scope_boxes()
        self.rms = None
        self.cache_cat = {}
        ui_lbl(p, '建什么', 12, 10, 70)
        self.c_mode = ui_combo(p, MODES, 86, 10, 360)
        self.c_mode.SelectedIndex = 0
        self.c_mode.SelectedIndexChanged += lambda s, e: self.on_mode()
        self.l_obj = ui_lbl(p, '', 12, 44, 400)
        self.lv = ui_checklist(p, [('名称', 270), ('说明', 130)], 12, 70, 420, 230)
        ui_btn(p, '全选', 12, 306, 80, cb=lambda: self.set_all(self.lv, True))
        ui_btn(p, '全不选', 98, 306, 80, cb=lambda: self.set_all(self.lv, False))
        self.l_lv = ui_lbl(p, '在哪些楼层建', 446, 44, 300)
        self.lv2 = ui_checklist(p, [('楼层', 280), ('标高 m', 100)], 446, 70, 400, 230)
        for lv in self.lvls:
            ui_item(self.lv2, [lv.Name, '%.2f' % (lv.Elevation * FT / 1000.0)], lv)
        self.b_all2 = ui_btn(p, '全选', 446, 306, 80, cb=lambda: self.set_all(self.lv2, True))
        self.b_none2 = ui_btn(p, '全不选', 532, 306, 80, cb=lambda: self.set_all(self.lv2, False))
        y = 346
        self.l_vt = ui_lbl(p, '视图类型', 12, y, 70)
        self.c_vt = ui_combo(p, [], 86, y, 360)
        ui_lbl(p, '视图样板', 460, y, 70)
        self.c_tpl = ui_combo(p, [], 534, y, 300)
        y += 34
        ui_lbl(p, '视图方式', 12, y, 70)
        self.c_dep = ui_combo(p, ['新建独立视图', '从属视图（挂在父视图下）'], 86, y, 200)
        self.c_dep.SelectedIndex = 1 if CFG.get('dependent') else 0
        ui_lbl(p, '父视图', 300, y, 50)
        self.parents = parent_plans()
        self.c_par = ui_combo(p, [v.Name for v in self.parents], 354, y, 300)
        if self.parents:
            self.c_par.SelectedIndex = 0
        y += 34
        ui_lbl(p, '外扩 mm', 12, y, 70)
        self.t_off = ui_text(p, CFG['offset_mm'], 86, y, 70)
        ui_lbl(p, '视图名模板', 180, y, 80)
        self.t_name = ui_text(p, CFG['name_tpl'], 264, y, 300)
        y += 28
        ui_lbl(p, '可用：{楼层} {范围框} {房间号} {房间名} {类别} {类型} {序号}（构件三维里 {房间号} = 构件 Id）。重名自动加 (2)。', 12, y, 830)
        y += 40
        ui_btn(p, '计算并预览…', 580, y, 130, 32, cb=self.on_run)
        ui_btn(p, '关闭', 720, y, 100, 32, cb=self.Close)
        self.on_mode()

    def set_all(self, lv, on):
        for it in lv.Items:
            it.Checked = on

    def on_mode(self):
        m = self.c_mode.SelectedIndex
        self.lv.Items.Clear()
        two = (m == 1)
        for c in (self.l_lv, self.lv2, self.b_all2, self.b_none2):
            c.Visible = two
        plan = m in (0, 1, 2)
        self.vts = view_family_types(PLAN_FAMILIES if plan else ['ThreeDimensional'])
        self.c_vt.Items.Clear()
        for t in self.vts:
            self.c_vt.Items.Add('%s · %s' % (str(t.ViewFamily), _nm(t)) if plan else _nm(t))
        if self.vts:
            self.c_vt.SelectedIndex = 0
        self.tpls = view_templates(plan)
        self.c_tpl.Items.Clear()
        self.c_tpl.Items.Add('（不套样板）')
        for v in self.tpls:
            self.c_tpl.Items.Add(v.Name)
        self.c_tpl.SelectedIndex = 0
        self.c_dep.Enabled = m in (1, 2)
        self.c_par.Enabled = m in (1, 2)
        if m == 0:
            self.l_obj.Text = '勾选要建平面的楼层'
            for lv in self.lvls:
                ui_item(self.lv, [lv.Name, '%.2f m' % (lv.Elevation * FT / 1000.0)], lv)
        elif m == 1:
            self.l_obj.Text = '勾选范围框（右边再勾选楼层）'
            for sb in self.sbs:
                ui_item(self.lv, [sb.Name, ''], sb)
        elif m in (2, 3):
            self.l_obj.Text = '勾选房间（只列已放置、有面积的房间）'
            if self.rms is None:
                self.rms = rooms()
            for r in self.rms:
                ui_item(self.lv, ['%s %s' % (room_no(r), room_name(r)), r.Level.Name], r)
        else:
            self.l_obj.Text = '勾选构件类别（会给该类别每个构件各建一个三维视图，最多 %d 个）' % MAX_ELEMENT_VIEWS
            for label, bic in CATS:
                if label not in self.cache_cat:
                    self.cache_cat[label] = category_elements(bic)
                n = len(self.cache_cat[label])
                if n:
                    ui_item(self.lv, [label, '%d 个' % n], (label, self.cache_cat[label]))

    def on_run(self):
        m = self.c_mode.SelectedIndex
        try:
            opt = {'offset_mm': float(self.t_off.Text), 'name_tpl': self.t_name.Text or '{楼层}', 'dependent': self.c_dep.SelectedIndex == 1}
        except Exception:
            forms.alert('外扩要填数字（mm）。', title=TITLE)
            return
        objs = [it.Tag for it in self.lv.Items if it.Checked]
        lvls = [it.Tag for it in self.lv2.Items if it.Checked] if m == 1 else []
        if not objs or (m == 1 and not lvls):
            forms.alert('先勾选要建视图的对象%s。' % '和楼层' if m == 1 else '先勾选要建视图的对象。', title=TITLE)
            return
        if not self.vts:
            forms.alert('项目里没有可用的视图类型。', title=TITLE)
            return
        plan = build_plan(m, objs, lvls, opt)
        if m == 4 and len(plan) > MAX_ELEMENT_VIEWS:
            forms.alert('一次要建 %d 个三维视图，太多了（上限 %d）。请少选几个类别。' % (len(plan), MAX_ELEMENT_VIEWS), title=TITLE)
            return
        unique_names(plan, existing_view_names())
        vft = self.vts[self.c_vt.SelectedIndex]
        tpl = self.tpls[self.c_tpl.SelectedIndex - 1] if self.c_tpl.SelectedIndex > 0 else None
        par = None
        if opt['dependent'] and m in (1, 2):
            if not self.parents:
                forms.alert('没有可作为父视图的平面视图。', title=TITLE)
                return
            par = self.parents[self.c_par.SelectedIndex]
        intro = '将新建 %d 个视图（视图类型：%s；视图样板：%s；%s）。已有视图一律不动。' % (
            len(plan), _nm(vft), tpl.Name if tpl else '无', ('从属于「%s」（仅父视图楼层相同的）' % par.Name) if par else '独立视图')
        if not ui_preview(TITLE + ' · 预览', intro, [('视图名', 330), ('来源', 400)], [(r['name'], r['src']) for r in plan]):
            return
        self.result = (plan, vft, tpl, par, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    plan, vft, tpl, par, opt = f.result
    save_cfg(opt)
    try:
        made, errs = execute(plan, vft, tpl, par, opt['offset_mm'] / FT)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已建 %d 个视图：%s' % (len(made), '、'.join(n for n, v in made[:8]) + ('…' if len(made) > 8 else ''))
    if errs:
        msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:15]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)
    if made:
        try:
            uidoc.ActiveView = made[0][1]
        except Exception:
            pass


if __name__ == '__main__':
    main()
