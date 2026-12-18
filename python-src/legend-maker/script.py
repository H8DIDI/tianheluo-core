# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = '按类别\n建图例'
__author__ = 'didi'
__doc__ = ('把某一类别里选中的族类型，一次排成一张图例（门窗表图例、设备图例、卫浴图例、常规模型图例……）：每个族类型一个「图例构件」，按网格排好，下面可带「族名：类型名」文字。\n'
           '做法：先在项目里建好一张图例，里面放一个图例构件（图例视图 → 注释 → 图例构件，随便选一个族类型）；本插件复制这张图例，把图例构件逐个换成你勾选的族类型。'
           '图例构件的视图方向（前/平面…）、详细程度、比例沿用你那个构件的设置。不改源图例，新图例名自动避开重名；整次可 Ctrl+Z 撤销。')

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
TITLE = '按类别建图例'
FT = 304.8
KT_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), 'KaifaTools')
CFG_FILE = os.path.join(KT_DIR, '建图例设置.json')
DEFAULTS = {'说明': '建图例的设置。cols = 每行几个；gap_mm = 构件之间的纸面间距（mm，按图例比例换算）；label = 带文字。',
            'cols': 4, 'gap_mm': 15.0, 'label': True, 'name_tpl': '图例-{类别}'}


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

def legend_components(view):
    return list(DB.FilteredElementCollector(doc, view.Id).OfCategory(DB.BuiltInCategory.OST_LegendComponents)
                .WhereElementIsNotElementType().ToElements())


def source_legends():
    """里面至少有一个图例构件的图例视图。"""
    out = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements():
        try:
            if v.ViewType == DB.ViewType.Legend and not v.IsTemplate and legend_components(v):
                out.append(v)
        except Exception:
            pass
    out.sort(key=lambda v: natural_key(v.Name))
    return out


def symbols_by_category():
    """{类别名: [FamilySymbol]}，只要模型类别、且族能放进图例（排除注释类、标题栏）。"""
    out = {}
    for s in DB.FilteredElementCollector(doc).OfClass(DB.FamilySymbol).ToElements():
        try:
            c = s.Category
            if c is None or c.CategoryType != DB.CategoryType.Model:
                continue
            out.setdefault(c.Name, []).append(s)
        except Exception:
            pass
    for k in out:
        out[k].sort(key=lambda s: (natural_key(s.FamilyName), natural_key(DB.Element.Name.GetValue(s))))
    return out


def sym_label(s):
    return '%s：%s' % (s.FamilyName, DB.Element.Name.GetValue(s))


def existing_view_names():
    return set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View).ToElements())


def unique_name(base):
    used = existing_view_names()
    n, nm = 2, base
    while nm in used:
        nm = '%s (%d)' % (base, n)
        n += 1
    return nm


def clean_name(s):
    return re.sub('[\\\\:{}\\[\\]|;<>?`~]', '-', s).strip(' -') or '图例'


# ============================================================
# 生成
# ============================================================

def execute(src, cat_name, syms, opt):
    errs = []
    tg = DB.TransactionGroup(doc, '天河落 · 按类别建图例')
    tg.Start()
    try:
        t = DB.Transaction(doc, '建图例')
        t.Start()
        try:
            if not src.CanViewBeDuplicated(DB.ViewDuplicateOption.WithDetailing):
                raise Exception('这张图例不能复制。')
            new = doc.GetElement(src.Duplicate(DB.ViewDuplicateOption.WithDetailing))
            new.Name = unique_name(clean_name(opt['name_tpl'].replace('{类别}', cat_name)))
            comps = legend_components(new)
            if not comps:
                raise Exception('复制出来的图例里没有图例构件。')
            tmpl = comps[0]
            for c in comps[1:]:
                doc.Delete(c.Id)
            doc.Regenerate()
            made = []
            for s in syms:
                try:
                    ids = DB.ElementTransformUtils.CopyElement(doc, tmpl.Id, DB.XYZ.Zero)
                    el = doc.GetElement(list(ids)[0])
                    p = el.get_Parameter(DB.BuiltInParameter.LEGEND_COMPONENT)
                    if p is None or p.IsReadOnly or not p.Set(s.Id):
                        errs.append('「%s」设不上（这个族可能不能做图例构件）' % sym_label(s))
                        doc.Delete(el.Id)
                        continue
                    made.append((el, s))
                except Exception as ex:
                    errs.append('「%s」：%s' % (sym_label(s), ex))
            doc.Delete(tmpl.Id)
            doc.Regenerate()
            # 量尺寸 → 排网格
            boxes = []
            for el, s in made:
                bb = el.get_BoundingBox(new)
                boxes.append(bb)
            ws = [b.Max.X - b.Min.X for b in boxes if b is not None] or [1.0]
            hs = [b.Max.Y - b.Min.Y for b in boxes if b is not None] or [1.0]
            gap = opt['gap_mm'] / FT * new.Scale
            label_h = (opt['gap_mm'] * 1.2 / FT * new.Scale) if opt['label'] else 0.0
            cw, ch = max(ws) + gap, max(hs) + gap + label_h
            tt = doc.GetDefaultElementTypeId(DB.ElementTypeGroup.TextNoteType)
            cols = max(1, opt['cols'])
            for i, ((el, s), bb) in enumerate(zip(made, boxes)):
                if bb is None:
                    continue
                r, c = i // cols, i % cols
                cx, cy = c * cw + max(ws) / 2.0, -(r * ch + max(hs) / 2.0)
                mid = DB.XYZ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2, 0)
                DB.ElementTransformUtils.MoveElement(doc, el.Id, DB.XYZ(cx, cy, 0) - mid)
                if opt['label']:
                    try:
                        DB.TextNote.Create(doc, new.Id, DB.XYZ(cx - max(ws) / 2.0, cy - max(hs) / 2.0 - gap * 0.3, 0), sym_label(s), tt)
                    except Exception as ex:
                        errs.append('「%s」文字没加上：%s' % (sym_label(s), ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        tg.Assimilate()
    except Exception:
        tg.RollBack()
        raise
    return new, len(made), errs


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
        self.ClientSize = SD.Size(780, 600)
        self.result = None
        p = self
        self.srcs = source_legends()
        self.cats = symbols_by_category()
        self.cat_names = sorted(self.cats.keys(), key=natural_key)
        ui_lbl(p, '源图例', 12, 10, 60)
        self.c_src = ui_combo(p, [v.Name for v in self.srcs], 76, 10, 420)
        if self.srcs:
            self.c_src.SelectedIndex = 0
        ui_lbl(p, '（里面要有至少一个图例构件，复制它的样式）', 506, 10, 270)
        ui_lbl(p, '类别', 12, 46, 60)
        self.c_cat = ui_combo(p, ['%s（%d 个类型）' % (n, len(self.cats[n])) for n in self.cat_names], 76, 46, 420)
        self.c_cat.SelectedIndexChanged += lambda s, e: self.fill()
        self.lv = ui_checklist(p, [('族：类型', 640)], 12, 82, 756, 300)
        ui_btn(p, '全选', 12, 388, 80, cb=lambda: self.set_all(True))
        ui_btn(p, '全不选', 98, 388, 80, cb=lambda: self.set_all(False))
        y = 434
        ui_lbl(p, '每行', 12, y, 40)
        self.t_cols = ui_text(p, CFG['cols'], 56, y, 50)
        ui_lbl(p, '间距 mm', 120, y, 70)
        self.t_gap = ui_text(p, CFG['gap_mm'], 192, y, 60)
        self.k_lb = WF.CheckBox()
        self.k_lb.Text = '带文字（族：类型）'
        self.k_lb.Checked = bool(CFG['label'])
        self.k_lb.Location = SD.Point(270, y)
        self.k_lb.Size = SD.Size(190, 24)
        p.Controls.Add(self.k_lb)
        ui_lbl(p, '图例名', 470, y, 60)
        self.t_name = ui_text(p, CFG['name_tpl'], 534, y, 230)
        y += 36
        ui_lbl(p, '{类别}=所选类别名。重名自动加 (2)。族里没有图例用的视图时，个别族类型可能放不进图例，会在结果里列出。', 12, y, 750, 40)
        y += 60
        ui_btn(p, '预览并生成…', 520, y, 130, 32, cb=self.on_run)
        ui_btn(p, '关闭', 660, y, 100, 32, cb=self.Close)
        if self.cat_names:
            self.c_cat.SelectedIndex = 0
        if not self.srcs:
            forms.alert('项目里还没有带图例构件的图例。\n先建一张图例视图，在里面放一个图例构件（注释 → 构件 → 图例构件），再运行本插件。', title=TITLE)

    def fill(self):
        self.lv.Items.Clear()
        i = self.c_cat.SelectedIndex
        if i < 0:
            return
        for s in self.cats[self.cat_names[i]]:
            ui_item(self.lv, [sym_label(s)], s)

    def set_all(self, on):
        for it in self.lv.Items:
            it.Checked = on

    def on_run(self):
        try:
            opt = {'cols': max(1, int(self.t_cols.Text)), 'gap_mm': float(self.t_gap.Text), 'label': self.k_lb.Checked,
                   'name_tpl': self.t_name.Text or '图例-{类别}'}
        except Exception:
            forms.alert('每行个数、间距要填数字。', title=TITLE)
            return
        if not self.srcs or self.c_cat.SelectedIndex < 0:
            forms.alert('需要一张带图例构件的源图例和一个类别。', title=TITLE)
            return
        syms = [it.Tag for it in self.lv.Items if it.Checked]
        if not syms:
            forms.alert('先勾选要放进图例的族类型。', title=TITLE)
            return
        src = self.srcs[self.c_src.SelectedIndex]
        cat = self.cat_names[self.c_cat.SelectedIndex]
        nm = unique_name(clean_name(opt['name_tpl'].replace('{类别}', cat)))
        rows = [(sym_label(s), cat) for s in syms]
        if not ui_preview(TITLE + ' · 预览', '将复制图例「%s」，新建图例「%s」，放 %d 个族类型（每行 %d 个）。源图例不改。' % (src.Name, nm, len(syms), opt['cols']),
                          [('族：类型', 520), ('类别', 250)], rows, '生成'):
            return
        self.result = (src, cat, syms, opt)
        self.Close()


def main():
    f = MainForm()
    ff_fit(f)
    f.ShowDialog()
    if f.result is None:
        return
    src, cat, syms, opt = f.result
    save_cfg(opt)
    try:
        new, n, errs = execute(src, cat, syms, opt)
    except Exception:
        forms.alert('生成失败，已全部回滚：\n%s' % traceback.format_exc()[-1500:], title=TITLE)
        return
    msg = '已建图例「%s」，放了 %d 个族类型。' % (new.Name, n)
    if errs:
        msg += '\n\n问题 %d 个：\n%s' % (len(errs), '\n'.join(errs[:12]))
    msg += '\n\n整次可 Ctrl+Z 撤销。'
    forms.alert(msg, title=TITLE)
    try:
        uidoc.ActiveView = new
    except Exception:
        pass


if __name__ == '__main__':
    main()
