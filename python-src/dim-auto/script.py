# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '按类别\n自动标尺寸'
__author__ = 'didi'
__doc__ = ('给选中的平面视图按类别自动标尺寸：①轴网（同方向的轴线连续标注，可加总尺寸）；②墙（互相平行的墙，标出每道墙的厚度和墙与墙之间的净距，可只标外墙/内墙）；'
           '③柱（同一行/同一列的柱，标中心到中心）。尺寸线放在构件范围外侧、离开指定的纸面距离，已经被尺寸标过的轴线组可跳过。'
           '先预览每个视图要建几道尺寸，再生成；不动任何已有尺寸，整次可 Ctrl+Z 撤销。\n'
           '说明：只处理平面里的直线轴网、直墙和不旋转的柱；弧墙、斜柱请手动标。')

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
TITLE = '按类别自动标尺寸'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '自动标尺寸设置.json')
PLAN_TYPES = (DB.ViewType.FloorPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)
TOL = 1.0 / FT                 # 1 mm
DEFAULTS = {'说明': '自动标尺寸的设置。offset_mm = 尺寸线离构件范围的纸面距离（mm，按视图比例换算）；min_wall_mm = 短于它的墙不标。',
            'offset_mm': 10.0, 'total': True, 'skip_done': True, 'min_wall_mm': 1000.0, 'wall_scope': 0,
            'what': ['轴网']}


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
# 几何小工具（都在视图平面里，用 (右, 上) 两个方向）
# ============================================================

def plan_views():
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewPlan).ToElements():
        try:
            if v.IsTemplate or v.ViewType not in PLAN_TYPES:
                continue
            out.append(v)
        except Exception:
            pass
    out.sort(key=lambda v: natural_key(v.Name))
    return out


def level_z(view):
    try:
        return view.GenLevel.Elevation
    except Exception:
        return 0.0


def flat(p, z):
    return DB.XYZ(p.X, p.Y, z)


def unit_dir(line):
    d = line.Direction
    d = DB.XYZ(d.X, d.Y, 0)
    return d.Normalize() if d.GetLength() > 1e-9 else None


def perp(d):
    return DB.XYZ(-d.Y, d.X, 0)


def same_dir(a, b):
    return abs(a.DotProduct(b)) > 0.9995


def group_parallel(items, getdir):
    """按方向把 items 分组（平行视为同组）；返回 [(方向, [item...])]。"""
    groups = []
    for it in items:
        d = getdir(it)
        if d is None:
            continue
        for g in groups:
            if same_dir(g[0], d):
                g[1].append(it)
                break
        else:
            groups.append((d, [it]))
    return groups


def done_element_ids(view):
    """视图里已有线性尺寸引用到的构件 id。"""
    s = set()
    for dm in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Dimension).ToElements():
        try:
            for r in dm.References:
                s.add(thl_eid(r.ElementId))
        except Exception:
            pass
    return s


def make_dim(view, a, b, refs):
    """在 a→b 这条线上建一道尺寸；refs = [Reference]（至少 2 个不同位置）。"""
    arr = DB.ReferenceArray()
    for r in refs:
        arr.Append(r)
    if arr.Size < 2 or a.DistanceTo(b) < TOL:
        return None
    return doc.Create.NewDimension(view, DB.Line.CreateBound(a, b), arr)


def dedupe(sorted_pairs):
    """[(位置, ref)] 已按位置排序；位置差 < 1mm 的只留第一个。"""
    out = []
    for pos, ref in sorted_pairs:
        if out and abs(pos - out[-1][0]) < TOL:
            continue
        out.append((pos, ref))
    return out


def dim_chain(view, d, n, z, along_s, pairs, total, step):
    """沿 n 方向的一组 (n 位置, 参照)：尺寸线沿 n 方向画，放在 d 方向 along_s 处。返回建成的尺寸数。"""
    pairs = dedupe(sorted(pairs, key=lambda x: x[0]))
    if len(pairs) < 2:
        return 0
    made = 0

    def pt(npos, s):
        return DB.XYZ(d.X * s + n.X * npos, d.Y * s + n.Y * npos, z)
    if make_dim(view, pt(pairs[0][0], along_s), pt(pairs[-1][0], along_s), [p[1] for p in pairs]) is not None:
        made += 1
    if total and len(pairs) > 2:
        if make_dim(view, pt(pairs[0][0], along_s + step), pt(pairs[-1][0], along_s + step), [pairs[0][1], pairs[-1][1]]) is not None:
            made += 1
    return made


# ============================================================
# 各类别
# ============================================================

def do_grids(view, opt, step, dry):
    z = level_z(view)
    grids = []
    for g in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Grid).ToElements():
        try:
            if isinstance(g.Curve, DB.Line):
                grids.append(g)
        except Exception:
            pass
    done = done_element_ids(view) if opt['skip_done'] else set()
    count = 0
    for d, gs in group_parallel(grids, lambda g: unit_dir(g.Curve)):
        if len(gs) < 2:
            continue
        if opt['skip_done'] and all(thl_eid(g.Id) in done for g in gs):
            continue
        n = perp(d)
        pairs, ends = [], []
        for g in gs:
            c = g.Curve
            p0, p1 = c.GetEndPoint(0), c.GetEndPoint(1)
            ends += [p0.DotProduct(d), p1.DotProduct(d)]
            pairs.append((p0.DotProduct(n), c.Reference))
        s = max(ends) + step
        if dry:
            count += 1 + (1 if opt['total'] and len(gs) > 2 else 0)
        else:
            count += dim_chain(view, d, n, z, s, pairs, opt['total'], step)
    return count


def wall_refs(w):
    """墙两个侧面的 (面参照, 在 n 方向的位置) 由调用方算位置。"""
    ext = DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Exterior)
    inn = DB.HostObjectUtils.GetSideFaces(w, DB.ShellLayerType.Interior)
    return (ext[0] if ext and len(ext) else None), (inn[0] if inn and len(inn) else None)


def do_walls(view, opt, step, dry):
    z = level_z(view)
    walls = []
    for w in DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Wall).ToElements():
        try:
            c = w.Location.Curve
            if not isinstance(c, DB.Line) or c.Length < opt['min_wall_mm'] / FT:
                continue
            fn = w.WallType.Function
            if opt['wall_scope'] == 1 and fn != DB.WallFunction.Exterior:
                continue
            if opt['wall_scope'] == 2 and fn == DB.WallFunction.Exterior:
                continue
            walls.append(w)
        except Exception:
            pass
    count = 0
    for d, ws in group_parallel(walls, lambda w: unit_dir(w.Location.Curve)):
        if len(ws) < 2 and not dry:
            pass
        n = perp(d)
        pairs, ends = [], []
        for w in ws:
            c = w.Location.Curve
            p0, p1 = c.GetEndPoint(0), c.GetEndPoint(1)
            ends += [p0.DotProduct(d), p1.DotProduct(d)]
            base = p0.DotProduct(n)
            t = w.Width
            o = w.Orientation
            o = DB.XYZ(o.X, o.Y, 0)
            sgn = 1.0 if o.DotProduct(n) >= 0 else -1.0
            try:
                er, ir = wall_refs(w)
            except Exception:
                continue
            if er is not None:
                pairs.append((base + sgn * t / 2.0, er))
            if ir is not None:
                pairs.append((base - sgn * t / 2.0, ir))
        if len(dedupe(sorted(pairs, key=lambda x: x[0]))) < 2:
            continue
        s = max(ends) + step
        if dry:
            count += 1 + (1 if opt['total'] and len(pairs) > 2 else 0)
        else:
            count += dim_chain(view, d, n, z, s, pairs, opt['total'], step)
    return count


def do_columns(view, opt, step, dry):
    z = level_z(view)
    cols = []
    for bic in (DB.BuiltInCategory.OST_StructuralColumns, DB.BuiltInCategory.OST_Columns):
        for c in DB.FilteredElementCollector(doc, view.Id).OfCategory(bic).WhereElementIsNotElementType().ToElements():
            try:
                if isinstance(c, DB.FamilyInstance) and isinstance(c.Location, DB.LocationPoint) and abs(math.sin(c.Location.Rotation * 2)) < 0.01:
                    cols.append(c)
            except Exception:
                pass
    if len(cols) < 2:
        return 0
    right, up = DB.XYZ.BasisX, DB.XYZ.BasisY
    count = 0
    # 行（Y 相同）沿 X 标，列（X 相同）沿 Y 标
    for axis, other, ref_type in ((right, up, DB.FamilyInstanceReferenceType.CenterLeftRight),
                                  (up, right, DB.FamilyInstanceReferenceType.CenterFrontBack)):
        buckets = {}
        for c in cols:
            p = c.Location.Point
            key = round(p.DotProduct(other) / TOL)
            buckets.setdefault(key, []).append(c)
        for key, cs in buckets.items():
            if len(cs) < 2:
                continue
            pairs, ends = [], []
            for c in cs:
                try:
                    refs = list(c.GetReferences(ref_type))
                except Exception:
                    refs = []
                if not refs:
                    continue
                p = c.Location.Point
                if c.Location.Rotation > 0.5 and abs(abs(math.sin(c.Location.Rotation)) - 1) < 0.01:
                    continue                      # 转了 90°：左右/前后互换，跳过免得标错
                pairs.append((p.DotProduct(axis), refs[0]))
                ends.append(p.DotProduct(other))
            if len(dedupe(sorted(pairs, key=lambda x: x[0]))) < 2:
                continue
            s = max(ends) + step
            if dry:
                count += 1
            else:
                count += dim_chain(view, other, axis, z, s, pairs, False, step)
    return count


WHAT = [('轴网', do_grids), ('墙', do_walls), ('柱', do_columns)]


def run(views, whats, opt, dry):
    rows, errs, total = [], [], 0
    for v in views:
        step = opt['offset_mm'] / FT * v.Scale
        for label, fn in WHAT:
            if label not in whats:
                continue
            try:
                n = fn(v, opt, step, dry)
            except Exception as ex:
                errs.append('%s「%s」：%s' % (label, v.Name, ex))
                continue
            if n:
                rows.append((v.Name, label, n))
                total += n
    return rows, total, errs


def execute(views, whats, opt):
    tg = DB.TransactionGroup(doc, '天河落 · 自动标尺寸')
    tg.Start()
    try:
        t = DB.Transaction(doc, '自动标尺寸')
        t.Start()
        try:
            rows, total, errs = run(views, whats, opt, False)
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return rows, total, errs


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
        ui_lbl(p, '勾选要标尺寸的平面视图', 12, 8, 400)
        self.views = plan_views()
        self.lv = ui_checklist(p, [('视图', 330), ('比例', 80)], 12, 34, 440, 300)
        cur = doc.ActiveView
        for v in self.views:
            ui_item(self.lv, [v.Name, '1:%d' % v.Scale], v, cur is not None and thl_eid(v.Id) == thl_eid(cur.Id))
        ui_btn(p, '全选', 12, 340, 80, cb=lambda: self.set_all(self.lv, True))
        ui_btn(p, '全不选', 98, 340, 80, cb=lambda: self.set_all(self.lv, False))
        ui_lbl(p, '标什么', 470, 8, 200)
        self.lv2 = ui_checklist(p, [('类别', 300)], 470, 34, 330, 120)
        for label, fn in WHAT:
            ui_item(self.lv2, [label], label, label in CFG.get('what', []))
        ui_lbl(p, '墙的范围', 470, 168, 80)
        self.c_ws = ui_combo(p, ['全部墙', '只标外墙', '只标内墙'], 554, 168, 150)
        self.c_ws.SelectedIndex = int(CFG.get('wall_scope', 0))
        ui_lbl(p, '短于 mm 的墙不标', 470, 202, 130)
        self.t_min = ui_text(p, CFG['min_wall_mm'], 604, 202, 70)
        self.k_tot = WF.CheckBox()
        self.k_tot.Text = '同时加总尺寸'
        self.k_tot.Checked = bool(CFG['total'])
        self.k_tot.Location = SD.Point(470, 240)
        self.k_tot.Size = SD.Size(160, 24)
        p.Controls.Add(self.k_tot)
        self.k_sk = WF.CheckBox()
        self.k_sk.Text = '已标过的轴网组跳过'
        self.k_sk.Checked = bool(CFG['skip_done'])
        self.k_sk.Location = SD.Point(470, 270)
        self.k_sk.Size = SD.Size(200, 24)
        p.Controls.Add(self.k_sk)
        ui_lbl(p, '尺寸线离构件（纸面 mm）', 470, 304, 170)
        self.t_off = ui_text(p, CFG['offset_mm'], 644, 304, 60)
        ui_lbl(p, '用项目默认的线性尺寸类型。轴网按同方向成组连续标；墙按平行组标厚度和净距；柱按行、列标中心距。', 12, 384, 790, 40)
        ui_btn(p, '计算并预览…', 540, 470, 130, 32, cb=self.on_run)
        ui_btn(p, '关闭', 680, 470, 100, 32, cb=self.Close)

    def set_all(self, lv, on):
        for it in lv.Items:
            it.Checked = on

    def on_run(self):
        try:
            opt = {'offset_mm': float(self.t_off.Text), 'min_wall_mm': float(self.t_min.Text), 'total': self.k_tot.Checked,
                   'skip_done': self.k_sk.Checked, 'wall_scope': self.c_ws.SelectedIndex}
        except Exception:
            forms.alert('距离和墙长要填数字（mm）。', title=TITLE)
            return
        views = [it.Tag for it in self.lv.Items if it.Checked]
        whats = [it.Tag for it in self.lv2.Items if it.Checked]
        if not views or not whats:
            forms.alert('至少勾选一个视图和一个类别。', title=TITLE)
            return
        t = DB.Transaction(doc, '预估（会回滚）')
        t.Start()
        try:
            rows, total, errs = run(views, whats, opt, True)
        finally:
            t.RollBack()
        if not rows:
            forms.alert('没有可标的内容（轴网/墙/柱不够成组，或都已标过）。' + ('\n' + '\n'.join(errs[:5]) if errs else ''), title=TITLE)
            return
        opt['what'] = whats
        if not ui_preview(TITLE + ' · 预览', '预计新建约 %d 道尺寸（实际以生成为准）。%s' % (total, ('有 %d 处预估出错，已忽略。' % len(errs)) if errs else ''),
                          [('视图', 400), ('类别', 150), ('尺寸数', 100)], rows, '生成'):
            return
        self.result = (views, whats, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    views, whats, opt = f.result
    save_cfg(opt)
    try:
        rows, total, errs = execute(views, whats, opt)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已建 %d 道尺寸。' % total
    if errs:
        msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:12]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)


if __name__ == '__main__':
    main()
