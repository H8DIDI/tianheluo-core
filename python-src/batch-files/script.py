# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型文件\n批量处理"
__author__ = "tianheluo"
__doc__ = ("对一批 rvt 一次处理：分离中心、去掉链接和 CAD、删没上图的视图、清除未使用项、另存成新文件。\n"
           "也能把当前模型按楼层拆成几个 rvt。提资、归档、发给外单位之前用。\n"
           "原来的文件都不动，结果另存到新文件夹。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def out_name(name, pre, suf, used):
    """输出文件名：前后缀 + 去重。"""
    n = base = "%s%s%s" % (pre, name, suf)
    i = 2
    while n.lower() in used:
        n = "%s_%d" % (base, i)
        i += 1
    used.add(n.lower())
    return n


def level_split(items, keep, order):
    """items: [(键, 标高名)]。返回 (留下的键, 删掉的键)；没有标高的两边都留（轴网、场地等）。"""
    a, b = [], []
    for k, l in items:
        (a if not l or l == keep or l not in order else b).append(k)
    return a, b


# ============================================================
# Revit
# ============================================================
import os
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py
# @include _shared/rv_family.py
# @include _shared/rv_files.py

TITLE = "模型文件批量处理"


def open_detached(app, p, keep_ws):
    o = DB.OpenOptions()
    try:
        ws = DB.BasicFileInfo.Extract(p).IsWorkshared
    except Exception:
        ws = False
    if ws:
        o.DetachFromCentralOption = DB.DetachFromCentralOption.DetachAndPreserveWorksets if keep_ws else DB.DetachFromCentralOption.DetachAndDiscardWorksets
    return app.OpenDocumentFile(DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p), o)


def drop(d, title, ids):
    """逐个删，返回数量。"""
    es = [e for e in (d.GetElement(i) for i in ids) if e is not None]
    if not es:
        return 0
    keys = [thl_eid(e.Id) for e in es]

    def go(k):
        if d.GetElement(thl_make_eid(k)) is not None:
            d.Delete(thl_make_eid(k))
    return len(rk_each(d, title, keys, go, lambda k: "%s" % k, bar=False)[0])


def loose_views(d):
    """没放到图纸上的视图和明细表。"""
    F = lambda c: DB.FilteredElementCollector(d).OfClass(c)
    on = set(thl_eid(v.ViewId) for v in F(DB.Viewport)) | set(thl_eid(s.ScheduleId) for s in F(DB.ScheduleSheetInstance))
    for v in F(DB.View):
        if thl_eid(v.Id) in on and v.GetPrimaryViewId() != DB.ElementId.InvalidElementId:
            on.add(thl_eid(v.GetPrimaryViewId()))
    st = DB.StartingViewSettings.GetStartingViewSettings(d).ViewId
    out = [v for v in rk_views(d) if thl_eid(v.Id) not in on and v.Id != st]
    if len(on) == 0:
        out = [v for v in out if not isinstance(v, DB.View3D)]      # 至少给对方留个三维
    out += [v for v in F(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule and thl_eid(v.Id) not in on]
    return [v.Id for v in out]


JOBS = ["去掉 Revit 链接", "去掉 CAD（链接和导入）", "去掉图片", "删没放到图纸上的视图和明细表", "清除未使用的族和类型"]


def work(d, jobs):
    F = lambda c: [e.Id for e in DB.FilteredElementCollector(d).OfClass(c)]
    note = []
    for i, c in enumerate((DB.RevitLinkType, DB.CADLinkType, DB.ImageType)):
        if JOBS[i] in jobs:
            n = drop(d, JOBS[i], F(c))
            if i == 1:
                n += rf_drop_cad(d)
            if n:
                note.append("%s %d" % (JOBS[i][2:], n))
    if JOBS[3] in jobs:
        note.append("删视图 %d" % drop(d, JOBS[3], loose_views(d)))
    if JOBS[4] in jobs:
        note.append("清除未使用 %d" % rf_purge(d))
    return "，".join(note)


def do_batch():
    app = revit.uidoc.Application.Application
    ps = rv_files("选要处理的模型（可多选）", "Revit 项目|*.rvt", True)
    if not ps:
        return
    jobs = forms.SelectFromList.show(JOBS, title="做哪些处理（协同文件一律先分离，不影响中心文件）", button_name="下一步", multiselect=True)
    if jobs is None:
        return
    r = rk_form(TITLE, "已选 %d 个模型。" % len(ps), [("pre", "文件名前缀", "text", ""), ("suf", "文件名后缀", "text", "_提资"), ("ws", "协同文件保留工作集（存成新的中心文件）", "check", False)], ok="选保存位置")
    dest = forms.pick_folder(title="处理好的模型存到哪里") if r else None
    if not dest:
        return
    used, ok, notes = set(f[:-4].lower() for f in os.listdir(dest) if f.lower().endswith(".rvt")), 0, []
    with forms.ProgressBar(title="正在处理 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(ps):
            if pb.cancelled:
                notes.append("已取消，后面 %d 个没处理" % (len(ps) - i))
                break
            pb.update_progress(i, len(ps))
            name, d = os.path.splitext(os.path.basename(p))[0], None
            try:
                d = open_detached(app, p, r["ws"])
                n = work(d, jobs)
                to = os.path.join(dest, out_name(rk_safe_file(name), r["pre"], r["suf"], used) + ".rvt")
                rf_save_as(d, to, False)
                ok += 1
                d.Close(False)
                d = None
                notes.append("%s：%s → %s%s" % (name, rf_mb(rf_size(p)), rf_mb(rf_size(to)), "（%s）" % n if n else ""))
            except Exception as ex:
                notes.append("%s：没成功，%s" % (name, rk_err(ex)))
            finally:
                if d is not None:
                    d.Close(False)
    rk_report(TITLE, "处理好 %d 个，存在：\n%s" % (ok, dest), notes, "原来的文件没有改动。")


def do_split():
    doc = revit.doc
    p = doc.PathName
    if not p or not os.path.exists(p):
        forms.alert("请先把当前模型保存到本机或共享盘。", title=TITLE)
        return
    if doc.IsModified and not rk_yes("当前模型有没保存的改动，拆出去的是上次保存的内容。继续吗？", TITLE):
        return
    lvs = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)
    cnt = {}
    for e in rk_elems(doc):
        n = rk_name(rk_level(e))
        cnt[n] = cnt.get(n, 0) + 1
    pick = rk_pick([l for l in lvs if cnt.get(l.Name)], lambda l: "%s（%d 个构件）" % (l.Name, cnt[l.Name]), "勾选要单独存成文件的楼层", "下一步", multi=True)
    if not pick:
        return
    dest = forms.pick_folder(title="拆出来的模型存到哪里")
    if not dest:
        return
    app = revit.uidoc.Application.Application
    order = set(l.Name for l in lvs)
    base = os.path.splitext(os.path.basename(p))[0]
    used, ok, notes = set(f[:-4].lower() for f in os.listdir(dest) if f.lower().endswith(".rvt")), 0, []
    with forms.ProgressBar(title="正在拆分 {value}/{max_value}…", cancellable=True) as pb:
        for i, l in enumerate(pick):
            if pb.cancelled:
                break
            pb.update_progress(i, len(pick))
            d = None
            try:
                d = open_detached(app, p, False)
                keep, gone = level_split([(e.Id, rk_name(rk_level(e))) for e in rk_elems(d)], l.Name, order)
                n = drop(d, "按楼层拆分", gone)
                to = os.path.join(dest, out_name(rk_safe_file(base + "_" + l.Name), "", "", used) + ".rvt")
                rf_save_as(d, to, False)
                ok += 1
                notes.append("%s：留 %d 个构件，删 %d 个" % (l.Name, len(keep), n))
            except Exception as ex:
                notes.append("%s：没成功，%s" % (l.Name, rk_err(ex)))
            finally:
                if d is not None:
                    d.Close(False)
    rk_report(TITLE, "拆出 %d 个文件，存在：\n%s" % (ok, dest), notes, "跨楼层的构件按它的底部标高归层；没有标高的构件每个文件里都留。")


def main():
    rk_menu(TITLE, [("批量处理一批模型，另存", do_batch), ("当前模型按楼层拆成几个文件", do_split)])


if __name__ == "__main__":
    main()
