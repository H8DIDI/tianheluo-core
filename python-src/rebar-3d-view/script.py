# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "钢筋\n三维"
__author__ = "KAIFA"
__doc__ = ("一键在三维里看清钢筋：钢筋按真实粗细实体显示、不被混凝土挡住，混凝土半透明（透明度自己调）。\n"
           "框选了构件就只处理选中的，没框选处理全部混凝土构件；不在三维视图时自动开一个「钢筋三维」视图。\n"
           "点「恢复原样」还原本插件改过的东西，构件原有的其它显示设置不动。")

import io
import json
import os
import traceback
import clr
import System
clr.AddReference('RevitAPI')
from Autodesk.Revit import DB
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/look.py

doc = revit.doc
uidoc = revit.uidoc

TITLE = u"钢筋三维"
VIEW_NAME = u"钢筋三维（天河落）"
STATE_DIR = os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "KaifaTools")
STATE_PATH = os.path.join(STATE_DIR, "钢筋三维显示状态.json")
CFG_PATH = os.path.join(STATE_DIR, "钢筋三维设置.json")

CONCRETE_BICS = [
    DB.BuiltInCategory.OST_StructuralColumns,
    DB.BuiltInCategory.OST_StructuralFraming,
    DB.BuiltInCategory.OST_Walls,
    DB.BuiltInCategory.OST_StructuralFoundation,
    DB.BuiltInCategory.OST_Floors,
]
CONCRETE_CAT_IDS = set(int(b) for b in CONCRETE_BICS)


def _is_concrete(e):
    try:
        return e is not None and e.Category is not None and thl_eid(e.Category.Id) in CONCRETE_CAT_IDS
    except Exception:
        return False


def _targets(view):
    """要处理的混凝土构件：有框选用框选的，没有用视图里的全部。"""
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if _is_concrete(e)]
    if sel:
        return sel, u'框选的构件'
    flt = DB.ElementMulticategoryFilter(List[DB.BuiltInCategory](CONCRETE_BICS))
    col = DB.FilteredElementCollector(doc, view.Id)
    return list(col.WherePasses(flt).WhereElementIsNotElementType().ToElements()), u'当前视图的构件'


def _rebars(view, hosts):
    """要设成「不被遮挡」的钢筋：宿主是这些混凝土构件的（框选时），或视图里全部的钢筋。"""
    host_ids = set(thl_eid(h.Id) for h in hosts)
    out = []
    for cls in (DB.Structure.Rebar, DB.Structure.RebarInSystem):
        for r in DB.FilteredElementCollector(doc, view.Id).OfClass(cls):
            try:
                if not host_ids or thl_eid(r.GetHostId()) in host_ids:
                    out.append(r)
            except Exception:
                out.append(r)
    return out


def _read(path):
    try:
        with io.open(path, 'r', encoding='utf-8') as f:
            return json.loads(f.read()) or {}
    except Exception:
        return {}


def _write(path, data):
    if not os.path.exists(STATE_DIR):
        os.makedirs(STATE_DIR)
    with io.open(path, 'w', encoding='utf-8') as f:
        f.write(json.dumps(data, ensure_ascii=False, indent=2))


def _key(view):
    return u"%s|%d" % (doc.Title, thl_eid(view.Id))


def _view3d():
    """当前就是三维视图就用它；否则用（或新建）专用的「钢筋三维」视图。返回 (视图, 要不要新建)。"""
    v = uidoc.ActiveView
    if isinstance(v, DB.View3D) and not v.IsTemplate:
        return v, False
    for x in DB.FilteredElementCollector(doc).OfClass(DB.View3D):
        if not x.IsTemplate and x.Name == VIEW_NAME:
            return x, False
    return None, True


def _solid(r, view, on):
    """2022 及以前要逐根打开「在三维里实体显示」；更新版本视图精细就是实体。返回有没有改。"""
    f = getattr(r, 'SetSolidInView', None)
    if f is None:
        return False
    if bool(r.IsSolidInView(view)) == on:
        return False
    f(view, on)
    return True


def show_3d(trans):
    """实体 + 不被遮挡 + 混凝土半透明（一个事务，失败整体回滚）。改前的值记下来，恢复时还原。"""
    view, make = _view3d()
    picked = list(uidoc.Selection.GetElementIds())
    store = _read(STATE_PATH)
    warn = []
    t = DB.Transaction(doc, u'钢筋三维显示')
    t.Start()
    try:
        if make:
            kind = [x for x in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if x.ViewFamily == DB.ViewFamily.ThreeDimensional][0]
            view = DB.View3D.CreateIsometric(doc, kind.Id)
            view.Name = VIEW_NAME
            view.DisplayStyle = DB.DisplayStyle.ShadingWithEdges
            doc.Regenerate()
        targets, src = _targets(view)
        if not targets:
            t.RollBack()
            forms.alert(u"没有找到混凝土构件（柱、梁、墙、基础、楼板）。", title=TITLE)
            return
        rebars = _rebars(view, targets if picked else [])
        state = store.get(_key(view)) or {'detail': None, 'trans': {}, 'unobs': [], 'solid': []}
        if state.get('detail') is None:
            state['detail'] = int(view.DetailLevel)
        try:
            view.DetailLevel = DB.ViewDetailLevel.Fine
            view.SetCategoryHidden(DB.ElementId(DB.BuiltInCategory.OST_Rebar), False)
        except Exception:
            warn.append(u'这个视图被视图样板锁住了详细程度或可见性，钢筋可能仍显示成线。换一个没套样板的三维视图再点一次。')
        for e in targets:
            key = str(thl_eid(e.Id))
            ogs = view.GetElementOverrides(e.Id)
            if key not in state['trans']:
                state['trans'][key] = ogs.Transparency
            ogs.SetSurfaceTransparency(trans)
            view.SetElementOverrides(e.Id, ogs)
        unobs, solid = set(state.get('unobs') or []), set(state.get('solid') or [])
        for r in rebars:
            try:
                if not r.IsUnobscuredInView(view):
                    r.SetUnobscuredInView(view, True)
                    unobs.add(thl_eid(r.Id))
                if _solid(r, view, True):
                    solid.add(thl_eid(r.Id))
            except Exception:
                pass
        state['unobs'], state['solid'] = sorted(unobs), sorted(solid)
        t.Commit()
    except Exception as ex:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        forms.alert(u"设置失败，已回滚：\n%s" % ex, title=TITLE)
        return
    store[_key(view)] = state
    _write(STATE_PATH, store)
    try:
        uidoc.ActiveView = view
    except Exception:
        pass
    if not rebars:
        warn.append(u'混凝土已经半透明了，但这些构件里还没有钢筋。')
    if warn:
        forms.alert(u'\n'.join(warn), title=TITLE)


def restore():
    """恢复本插件改过的东西：透明度回原值、钢筋取消实体和「不被遮挡」、详细程度还原。"""
    view = uidoc.ActiveView
    store = _read(STATE_PATH)
    keys = [_key(view)] if _key(view) in store else [k for k in store if k.startswith(doc.Title + u"|")]
    if not keys:
        forms.alert(u"没有需要恢复的内容（本项目还没用过，或已经恢复）。", title=TITLE)
        return
    t = DB.Transaction(doc, u'钢筋三维显示恢复')
    t.Start()
    try:
        for k in keys:
            state = store.pop(k)
            v = doc.GetElement(thl_make_eid(int(k.rsplit(u"|", 1)[1])))
            if v is None:
                continue
            for i, old in (state.get('trans') or {}).items():
                e = doc.GetElement(thl_make_eid(int(i)))
                if e is None:
                    continue
                ogs = v.GetElementOverrides(e.Id)
                ogs.SetSurfaceTransparency(int(old or 0))
                v.SetElementOverrides(e.Id, ogs)
            for name, undo in (('unobs', lambda r: r.SetUnobscuredInView(v, False)), ('solid', lambda r: _solid(r, v, False))):
                for i in state.get(name) or []:
                    try:
                        undo(doc.GetElement(thl_make_eid(int(i))))
                    except Exception:
                        pass
            if state.get('detail') is not None:
                try:
                    v.DetailLevel = DB.ViewDetailLevel(int(state['detail']))
                except Exception:
                    pass
        t.Commit()
    except Exception as ex:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
        forms.alert(u"恢复失败，已回滚：\n%s" % ex, title=TITLE)
        return
    _write(STATE_PATH, store)


def _clip(s, t):
    on = t > 0.45
    s.Frame(s.Ink, 30, 26, 130, 90)
    for i in range(4):
        x = 45 + i * 33
        s.Pipe(s.Blue if on else s.Mute, 6 if on else 1, x, 34, x, 108)
    s.Button(u'显示钢筋三维', 180, 56, 92, 0.3 < t < 0.45)
    s.Mouse(t, 0, 130, 130, 0.3, 226, 66)
    s.Click(t, 0.36, 226, 66)
    s.Done(t)


def ask():
    cfg = _read(CFG_PATH)
    n = uidoc.Selection.GetElementIds().Count
    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font('Microsoft YaHei UI', 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(400, 176)

    def add(c, x, y, w, h):
        c.Location, c.Size = SD.Point(x, y), SD.Size(w, h)
        f.Controls.Add(c)
        return c

    add(WF.Label(), 16, 14, 368, 40).Text = (u"选了 %d 个构件，只处理它们的钢筋。" % n if n else u"没有框选：处理视图里全部混凝土构件和钢筋。") + u"\n钢筋显示成实体，混凝土变半透明。"
    add(WF.Label(), 16, 68, 110, 22).Text = u"混凝土透明度 %"
    num = WF.NumericUpDown()
    num.Minimum, num.Maximum, num.Increment = 0, 95, 5
    num.Value = max(0, min(95, int(cfg.get(u"透明度", 60))))
    add(num, 130, 66, 64, 24)
    done = []

    def go(what):
        def run(s, e):
            done.append((what, int(num.Value)))
            f.Close()
        return run

    show = add(WF.Button(), 16, 120, 130, 36)
    show.Text = u"显示钢筋三维"
    show.Click += go('show')
    undo = add(WF.Button(), 156, 120, 100, 36)
    undo.Text = u"恢复原样"
    undo.Click += go('restore')
    lk_help(f, TITLE, [lk_clip(u'一键看钢筋', u'点「显示钢筋三维」，钢筋变实体、混凝土变透明；「恢复原样」改回去。', _clip)], 306, 124, 78, 28)
    f.AcceptButton = show
    lk_apply(f, show)
    ff_fit(f)
    f.ShowDialog()
    if done:
        _write(CFG_PATH, {u"透明度": done[0][1]})
    return done[0] if done else (None, 0)


def main():
    try:
        what, trans = ask()
        if what == 'show':
            show_3d(trans)
        elif what == 'restore':
            restore()
    except Exception as e:
        forms.alert(u'操作异常：\n%s\n\n%s' % (e, traceback.format_exc()), title=TITLE)


if __name__ == '__main__':
    main()
