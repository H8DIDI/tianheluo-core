# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '按类别\n自动标记'
__author__ = 'didi'
__doc__ = ('给选中的视图里指定类别的构件批量打标记：勾选视图 → 勾选类别（门、窗、墙、设备、管道、风管、桥架、结构柱/梁、房间等）→ 预览 → 生成。'
           '标记类型用项目里该类别的默认标记类型；可选「只标还没标记的」「带引线」。标记围着构件一圈圈找空位，自动躲开已有标记和刚打的标记，'
           '实在没空位的会照样放下并在结果里提示。不动任何已有标记，整次可 Ctrl+Z 撤销。')

import io
import os
import re
import json
import math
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
TITLE = '按类别自动标记'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '自动标记设置.json')

# (显示名, 构件类别, 对应的标记类别)；房间用专门的房间标记
CATS = [('门', 'OST_Doors', 'OST_DoorTags'), ('窗', 'OST_Windows', 'OST_WindowTags'), ('墙', 'OST_Walls', 'OST_WallTags'),
        ('房间', 'OST_Rooms', None), ('机械设备', 'OST_MechanicalEquipment', 'OST_MechanicalEquipmentTags'),
        ('电气设备', 'OST_ElectricalEquipment', 'OST_ElectricalEquipmentTags'), ('照明设备', 'OST_LightingFixtures', 'OST_LightingFixtureTags'),
        ('卫浴装置', 'OST_PlumbingFixtures', 'OST_PlumbingFixtureTags'), ('管道', 'OST_PipeCurves', 'OST_PipeTags'),
        ('风管', 'OST_DuctCurves', 'OST_DuctTags'), ('桥架', 'OST_CableTray', 'OST_CableTrayTags'),
        ('结构柱', 'OST_StructuralColumns', 'OST_StructuralColumnTags'), ('结构框架/梁', 'OST_StructuralFraming', 'OST_StructuralFramingTags'),
        ('楼板', 'OST_Floors', 'OST_FloorTags'), ('常规模型', 'OST_GenericModel', 'OST_GenericModelTags')]
VIEW_TYPES = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan,
              DB.ViewType.Elevation, DB.ViewType.Section, DB.ViewType.Detail)
PLAN_TYPES = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)
VT_NAME = {DB.ViewType.FloorPlan: '楼层平面', DB.ViewType.CeilingPlan: '天花板平面', DB.ViewType.EngineeringPlan: '结构平面',
           DB.ViewType.AreaPlan: '面积平面', DB.ViewType.Elevation: '立面', DB.ViewType.Section: '剖面', DB.ViewType.Detail: '详图'}
DEFAULTS = {'说明': '自动标记的设置。offset_mm = 标记离构件的纸面距离（mm，实际按视图比例换算）；leader = 带引线；only_untagged = 只标还没标记的。',
            'offset_mm': 8.0, 'leader': True, 'only_untagged': True, 'cats': ['门', '窗']}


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

def bic_of(name):
    return getattr(DB.BuiltInCategory, name, None) if name else None


def default_tag_type(tag_bic_name):
    """项目里该标记类别的默认标记类型；没有就取第一个标记类型；都没有返回 None。"""
    bic = bic_of(tag_bic_name)
    if bic is None:
        return None
    try:
        cat = DB.Category.GetCategory(doc, bic)
        tid = doc.GetDefaultFamilyTypeId(cat.Id)
        if tid is not None and tid != DB.ElementId.InvalidElementId and doc.GetElement(tid) is not None:
            return tid
    except Exception:
        pass
    for s in DB.FilteredElementCollector(doc).OfCategory(bic).OfClass(DB.FamilySymbol).ToElements():
        return s.Id
    return None


def candidate_views():
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements():
        try:
            if v.IsTemplate or v.ViewType not in VIEW_TYPES:
                continue
            out.append(v)
        except Exception:
            pass
    out.sort(key=lambda v: (VT_NAME.get(v.ViewType, ''), natural_key(v.Name)))
    return out


def tagged_ids(view):
    """视图里已被标记的构件 id 集合（本文档内的构件）。"""
    s = set()
    for tg in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.IndependentTag).ToElements():
        try:
            if hasattr(tg, 'GetTaggedLocalElementIds'):
                for i in tg.GetTaggedLocalElementIds():
                    s.add(thl_eid(i))
            else:
                s.add(thl_eid(tg.TaggedLocalElementId))
        except Exception:
            pass
    for rt in DB.FilteredElementCollector(doc, view.Id).OfCategory(DB.BuiltInCategory.OST_RoomTags).WhereElementIsNotElementType().ToElements():
        try:
            s.add(thl_eid(rt.Room.Id))
        except Exception:
            pass
    return s


def anchor_of(el, view):
    """构件在视图里的标记锚点（模型坐标）。"""
    loc = el.Location
    try:
        if isinstance(loc, DB.LocationPoint):
            return loc.Point
        if isinstance(loc, DB.LocationCurve):
            return loc.Curve.Evaluate(0.5, True)
    except Exception:
        pass
    bb = el.get_BoundingBox(view)
    if bb is None:
        bb = el.get_BoundingBox(None)
    if bb is None:
        return None
    return DB.XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, (bb.Min.Z + bb.Max.Z) / 2)


def plan(views, cats, opt):
    """预览用：每个视图×类别要标几个、有无标记类型。返回 (行, 任务列表)。"""
    rows, jobs = [], []
    for v in views:
        done = tagged_ids(v) if opt['only_untagged'] else set()
        for label, bname, tname in cats:
            bic = bic_of(bname)
            if bic is None:
                continue
            if label == '房间' and v.ViewType not in PLAN_TYPES:
                continue
            els = [e for e in DB.FilteredElementCollector(doc, v.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements()
                   if thl_eid(e.Id) not in done]
            if label == '房间':
                els = [e for e in els if e.Area > 0]
            tt = default_tag_type(tname) if tname else None
            note = ''
            if tname and tt is None:
                note = '项目里没有该类别的标记族，跳过（先载入标记族）'
                els = []
            if els or note:
                rows.append((v.Name, label, len(els), note or ('默认标记类型' if tname else '房间标记')))
            if els:
                jobs.append((v, label, els, tt))
    return rows, jobs


# ============================================================
# 打标记 + 避让
# ============================================================

def rect_of(bb, view):
    """标记外框在视图坐标 (右, 上) 里的矩形 (x0,y0,x1,y1)。"""
    if bb is None:
        return None
    r, u = view.RightDirection, view.UpDirection
    xs, ys = [], []
    for x in (bb.Min.X, bb.Max.X):
        for y in (bb.Min.Y, bb.Max.Y):
            for z in (bb.Min.Z, bb.Max.Z):
                p = DB.XYZ(x, y, z)
                xs.append(p.DotProduct(r))
                ys.append(p.DotProduct(u))
    return (min(xs), min(ys), max(xs), max(ys))


def hit(a, rects, pad=0.0):
    for b in rects:
        if a[0] < b[2] + pad and a[2] > b[0] - pad and a[1] < b[3] + pad and a[3] > b[1] - pad:
            return True
    return False


def new_tag(view, el, leader, pt):
    ref = DB.Reference(el)
    try:
        return DB.IndependentTag.Create(doc, view.Id, ref, leader, DB.TagMode.TM_ADDBY_CATEGORY, DB.TagOrientation.Horizontal, pt)
    except Exception:
        return doc.Create.NewTag(view, el, leader, DB.TagMode.TM_ADDBY_CATEGORY, DB.TagOrientation.Horizontal, pt)


def candidates(anchor, view, r, leader):
    """围着锚点一圈圈的候选点：先近后远，先斜上方再两侧。"""
    right, up = view.RightDirection, view.UpDirection
    angles = [45, 135, -45, -135, 90, -90, 0, 180, 20, 160, -20, -160]
    out = []
    for k in (1.0, 1.8, 2.8, 4.0):
        for a in angles:
            rad = math.radians(a)
            out.append(anchor + right * (math.cos(rad) * r * k) + up * (math.sin(rad) * r * k))
    if not leader:
        out.insert(0, anchor)
    return out


def existing_rects(view):
    rects = []
    for tg in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.IndependentTag).ToElements():
        try:
            rc = rect_of(tg.get_BoundingBox(view), view)
            if rc:
                rects.append(rc)
        except Exception:
            pass
    return rects


def execute(jobs, opt):
    made, errs, crowded = 0, [], 0
    tg = DB.TransactionGroup(doc, '天河落 · 自动标记')
    tg.Start()
    try:
        t = DB.Transaction(doc, '自动标记')
        t.Start()
        try:
            by_view = {}
            for v, label, els, tt in jobs:
                by_view.setdefault(thl_eid(v.Id), (v, []))[1].append((label, els, tt))
            for vid, (v, items) in by_view.items():
                rects = existing_rects(v)
                r = opt['offset_mm'] / FT * v.Scale if hasattr(v, 'Scale') else opt['offset_mm'] / FT * 100
                for label, els, tt in items:
                    for el in els:
                        try:
                            if label == '房间':
                                lp = el.Location.Point
                                doc.Create.NewRoomTag(DB.LinkElementId(el.Id), DB.UV(lp.X, lp.Y), v.Id)
                                made += 1
                                continue
                            a = anchor_of(el, v)
                            if a is None:
                                continue
                            tag = None
                            for pt in candidates(a, v, r, opt['leader']):
                                if tag is None:
                                    tag = new_tag(v, el, opt['leader'], pt)
                                    if tt is not None and tag.GetTypeId() != tt:
                                        try:
                                            tag.ChangeTypeId(tt)
                                        except Exception:
                                            pass
                                else:
                                    tag.TagHeadPosition = pt
                                doc.Regenerate()
                                rc = rect_of(tag.get_BoundingBox(v), v)
                                if rc is None or not hit(rc, rects):
                                    if rc:
                                        rects.append(rc)
                                    break
                            else:
                                crowded += 1                 # 所有候选位都撞：留在最后一个位置并记下
                                rc = rect_of(tag.get_BoundingBox(v), v)
                                if rc:
                                    rects.append(rc)
                            made += 1
                        except Exception as ex:
                            errs.append('%s「%s」Id %s：%s' % (label, v.Name, thl_eid(el.Id), ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return made, crowded, errs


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
        self.ClientSize = SD.Size(820, 560)
        self.result = None
        p = self
        ui_lbl(p, '勾选要打标记的视图', 12, 8, 400)
        self.views = candidate_views()
        self.lv = ui_checklist(p, [('视图', 300), ('类型', 100)], 12, 34, 420, 300)
        cur = doc.ActiveView
        for v in self.views:
            ui_item(self.lv, [v.Name, VT_NAME.get(v.ViewType, '')], v, cur is not None and thl_eid(v.Id) == thl_eid(cur.Id))
        ui_btn(p, '全选', 12, 340, 80, cb=lambda: self.set_all(self.lv, True))
        ui_btn(p, '全不选', 98, 340, 80, cb=lambda: self.set_all(self.lv, False))
        ui_lbl(p, '勾选要标记的构件类别', 446, 8, 300)
        self.lv2 = ui_checklist(p, [('类别', 330)], 446, 34, 360, 300)
        for c in CATS:
            ui_item(self.lv2, [c[0]], c, c[0] in CFG.get('cats', []))
        ui_btn(p, '全选', 446, 340, 80, cb=lambda: self.set_all(self.lv2, True))
        ui_btn(p, '全不选', 532, 340, 80, cb=lambda: self.set_all(self.lv2, False))
        y = 384
        self.k_un = WF.CheckBox()
        self.k_un.Text = '只标还没标记的构件'
        self.k_un.Checked = bool(CFG['only_untagged'])
        self.k_un.Location = SD.Point(12, y)
        self.k_un.Size = SD.Size(220, 24)
        p.Controls.Add(self.k_un)
        self.k_ld = WF.CheckBox()
        self.k_ld.Text = '带引线'
        self.k_ld.Checked = bool(CFG['leader'])
        self.k_ld.Location = SD.Point(250, y)
        self.k_ld.Size = SD.Size(120, 24)
        p.Controls.Add(self.k_ld)
        ui_lbl(p, '离构件（纸面 mm）', 390, y, 130)
        self.t_off = ui_text(p, CFG['offset_mm'], 524, y, 60)
        y += 40
        ui_lbl(p, '标记类型 = 项目里该类别的默认标记类型；没载入标记族的类别会跳过。标记按视图比例围着构件找空位，躲开已有标记。', 12, y, 800, 40)
        y += 60
        ui_btn(p, '计算并预览…', 540, y, 130, 32, cb=self.on_run)
        ui_btn(p, '关闭', 680, y, 100, 32, cb=self.Close)

    def set_all(self, lv, on):
        for it in lv.Items:
            it.Checked = on

    def on_run(self):
        try:
            opt = {'offset_mm': float(self.t_off.Text), 'leader': self.k_ld.Checked, 'only_untagged': self.k_un.Checked}
        except Exception:
            forms.alert('距离要填数字（mm）。', title=TITLE)
            return
        views = [it.Tag for it in self.lv.Items if it.Checked]
        cats = [it.Tag for it in self.lv2.Items if it.Checked]
        if not views or not cats:
            forms.alert('至少勾选一个视图和一个类别。', title=TITLE)
            return
        rows, jobs = plan(views, cats, opt)
        total = sum(len(j[2]) for j in jobs)
        if not jobs:
            forms.alert('没有要标记的构件（可能都已标记，或所选视图里没有这些类别）。', title=TITLE)
            return
        opt['cats'] = [c[0] for c in cats]
        if not ui_preview(TITLE + ' · 预览', '将在 %d 个视图里新打 %d 个标记（%s；离构件 %.0f mm；%s）。' % (
                len(set(j[0].Id.ToString() for j in jobs)), total, '带引线' if opt['leader'] else '不带引线', opt['offset_mm'],
                '只标未标记的' if opt['only_untagged'] else '全部都标'),
                [('视图', 280), ('类别', 100), ('个数', 70), ('说明', 330)], rows, '生成'):
            return
        self.result = (jobs, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    jobs, opt = f.result
    save_cfg(opt)
    try:
        made, crowded, errs = execute(jobs, opt)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已打 %d 个标记。' % made
    if crowded:
        msg += '\n其中 %d 个周围实在没空位，已照样放下（可能压到别的标记，请手动挪）。' % crowded
    if errs:
        msg += '\n\n失败 %d 个：\n%s' % (len(errs), '\n'.join(errs[:12]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
