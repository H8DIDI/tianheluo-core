# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图批量\n设置与复制"
__author__ = "tianheluo"
__doc__ = ("一次改很多个视图：比例、详细程度、规程、视图样板、范围框、裁剪、视图范围、远剪裁、底图、阶段。\n"
           "只改你填了的那几项，其余保持原样；由样板控制的项会列出来。\n"
           "还能批量复制视图：普通、带细节或从属，一次复制多份，名字按规则起。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def names_for(name, tpl, n):
    """复制 n 份的名字。tpl 里 {名称} 是原名，{序号} 是第几份；n>1 又没写序号时自动加。"""
    if n > 1 and "{序号}" not in tpl:
        tpl += " {序号}"
    return [tpl.replace("{名称}", name).replace("{序号}", "%d" % (i + 1)) for i in range(n)]


def range_ok(top, cut, bottom, depth):
    """视图范围四个偏移（都相对本层）的大小关系；None 表示不改。返回错误说明或空串。"""
    if top is not None and cut is not None and top < cut:
        return "顶部不能低于剖切面"
    if cut is not None and bottom is not None and cut < bottom:
        return "剖切面不能低于底部"
    if bottom is not None and depth is not None and bottom < depth:
        return "底部不能低于视图深度"
    return ""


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
TITLE = "视图批量设置与复制"
KEEP = "（不改）"
B = DB.BuiltInParameter
P = DB.PlanViewPlane
DET = [("粗略", DB.ViewDetailLevel.Coarse), ("中等", DB.ViewDetailLevel.Medium), ("精细", DB.ViewDetailLevel.Fine)]
DIS = [(n, getattr(DB.ViewDiscipline, k)) for n, k in (("建筑", "Architectural"), ("结构", "Structural"), ("机械", "Mechanical"), ("电气", "Electrical"), ("协调", "Coordination"), ("卫浴", "Plumbing")) if hasattr(DB.ViewDiscipline, k)]
YN = [KEEP, "打开", "关闭"]


def pick_views(doc, title):
    sel = [e for e in rk_sel(revit.uidoc) if isinstance(e, DB.View) and not e.IsTemplate and not isinstance(e, (DB.ViewSheet, DB.ViewSchedule))]
    if sel and rk_yes("处理项目浏览器里选中的 %d 个视图吗？选「否」重新勾选。" % len(sel), TITLE):
        return sel
    return rk_pick(rk_views(doc), rk_vlabel, title, multi=True)


def do_set():
    doc = revit.doc
    vs = pick_views(doc, "勾选要改的视图")
    if not vs:
        return
    tpl = sorted(DB.FilteredElementCollector(doc).OfClass(DB.View), key=lambda v: v.Name)
    tpl = [v for v in tpl if v.IsTemplate]
    boxes = sorted(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType(), key=lambda e: natural_key(rk_name(e)))
    phases = list(doc.Phases)
    lv = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)
    r = rk_form(TITLE, "选中 %d 个视图。只会改你选了或填了的项。" % len(vs),
                [("scale", "比例 1:", "text", ""), ("det", "详细程度", "combo", KEEP, [KEEP] + [n for n, _ in DET]), ("dis", "规程", "combo", KEEP, [KEEP] + [n for n, _ in DIS]),
                 ("tpl", "视图样板", "combo", KEEP, [KEEP, "（去掉样板）"] + [t.Name for t in tpl]), ("box", "范围框", "combo", KEEP, [KEEP, "（无）"] + [rk_name(b) for b in boxes]),
                 ("crop", "裁剪视图", "combo", KEEP, YN), ("cropv", "裁剪框可见", "combo", KEEP, YN), ("ann", "注释裁剪", "combo", KEEP, YN),
                 ("phase", "阶段", "combo", KEEP, [KEEP] + [rk_name(p) for p in phases]), ("under", "底图底部标高（平面）", "combo", KEEP, [KEEP, "（无）"] + [rk_name(l) for l in lv]),
                 ("top", "视图范围 顶部 mm（平面）", "text", ""), ("cut", "视图范围 剖切面 mm", "text", ""), ("bot", "视图范围 底部 mm", "text", ""), ("dep", "视图范围 视图深度 mm", "text", ""),
                 ("far", "远剪裁偏移 mm（剖面立面）", "text", "")], ok="应用")
    if not r:
        return
    nums = {}
    for k, n in (("scale", "比例"), ("top", "顶部"), ("cut", "剖切面"), ("bot", "底部"), ("dep", "视图深度"), ("far", "远剪裁偏移")):
        nums[k] = None
        if r[k].strip():
            nums[k] = rk_num(r[k], n, 1 if k in ("scale", "far") else None)
            if nums[k] is None:
                return
    why = range_ok(nums["top"], nums["cut"], nums["bot"], nums["dep"])
    if why:
        forms.alert(why, title=TITLE)
        return
    find = lambda xs, n: [x for x in xs if rk_name(x) == n][0]
    notes = []

    def go(v):
        miss = []

        def put(label, fn, bip=None):
            p = v.get_Parameter(bip) if bip is not None else None
            if bip is not None and (p is None or p.IsReadOnly):
                miss.append(label + ("由样板控制" if p is not None else "不适用"))
                return
            try:
                fn(p) if bip is not None else fn()
            except Exception as ex:
                miss.append("%s %s" % (label, rk_err(ex)))
        if r["tpl"] != KEEP:
            def st():
                v.ViewTemplateId = DB.ElementId.InvalidElementId if r["tpl"].startswith("（") else find(tpl, r["tpl"]).Id
            put("样板", st)
        if nums["scale"]:
            put("比例", lambda: setattr(v, "Scale", int(nums["scale"])))
        if r["det"] != KEEP:
            put("详细程度", lambda: setattr(v, "DetailLevel", dict(DET)[r["det"]]))
        if r["dis"] != KEEP:
            put("规程", lambda: setattr(v, "Discipline", dict(DIS)[r["dis"]]))
        if r["box"] != KEEP:
            put("范围框", lambda p: p.Set(DB.ElementId.InvalidElementId if r["box"] == "（无）" else find(boxes, r["box"]).Id), B.VIEWER_VOLUME_OF_INTEREST_CROP)
        if r["crop"] != KEEP:
            put("裁剪", lambda: setattr(v, "CropBoxActive", r["crop"] == "打开"))
        if r["cropv"] != KEEP:
            put("裁剪框可见", lambda: setattr(v, "CropBoxVisible", r["cropv"] == "打开"))
        if r["ann"] != KEEP:
            put("注释裁剪", lambda p: p.Set(1 if r["ann"] == "打开" else 0), B.VIEWER_ANNOTATION_CROP_ACTIVE)
        if r["phase"] != KEEP:
            put("阶段", lambda p: p.Set(find(phases, r["phase"]).Id), B.VIEW_PHASE)
        plan = isinstance(v, DB.ViewPlan)
        if r["under"] != KEEP and plan:
            put("底图", lambda: v.SetUnderlayBaseLevel(DB.ElementId.InvalidElementId if r["under"] == "（无）" else find(lv, r["under"]).Id))
        rng = [(k, q) for k, q in (("top", P.TopClipPlane), ("cut", P.CutPlane), ("bot", P.BottomClipPlane), ("dep", P.ViewDepthPlane)) if nums[k] is not None]
        if rng and plan:
            def sr():
                g = v.GetViewRange()
                for k, q in rng:
                    if q != P.CutPlane:
                        g.SetLevelId(q, v.GenLevel.Id)
                    g.SetOffset(q, nums[k] / RK_FT)
                v.SetViewRange(g)
            put("视图范围", sr)
        if nums["far"] and isinstance(v, DB.ViewSection):
            def sf(p):
                c = v.get_Parameter(B.VIEWER_BOUND_FAR_CLIPPING)
                if c is not None and not c.IsReadOnly and c.AsInteger() == 0:
                    c.Set(1)
                p.Set(nums["far"] / RK_FT)
            put("远剪裁", sf, B.VIEWER_BOUND_OFFSET_FAR)
        if miss:
            notes.append("%s：%s" % (v.Name, "；".join(miss)))
    done, bad = rk_each(doc, TITLE, vs, go, rk_vlabel)
    rk_report(TITLE, "处理了 %d 个视图。" % len(done), bad + notes, "列出的是没改成的项。Ctrl+Z 可撤销。" if notes else "Ctrl+Z 可撤销。")


def do_copy():
    doc = revit.doc
    vs = pick_views(doc, "勾选要复制的视图")
    if not vs:
        return
    O = DB.ViewDuplicateOption
    ways = [("复制（不带注释）", O.Duplicate), ("带细节复制", O.WithDetailing), ("复制作为从属", O.AsDependent)]
    r = rk_form(TITLE, "名字里 {名称} 是原视图名，{序号} 是第几份。", [("way", "复制方式", "combo", ways[0][0], [w for w, _ in ways]), ("n", "每个复制几份", "text", "1"), ("tpl", "新视图名", "text", "{名称} - 副本")], ok="复制")
    if not r:
        return
    n = rk_num(r["n"], "份数", 1, 50)
    if n is None:
        return
    opt, used = dict(ways)[r["way"]], rk_view_names(doc)

    def go(v):
        if not v.CanViewBeDuplicated(opt):
            return "这种视图不能这样复制"
        for nm in names_for(v.Name, r["tpl"], int(n)):
            doc.GetElement(v.Duplicate(opt)).Name = rk_free(rk_view_name(nm), used)
    done, bad = rk_each(doc, "批量复制视图", vs, go, rk_vlabel)
    rk_report(TITLE, "复制了 %d 个视图，共 %d 份。" % (len(done), len(done) * int(n)), bad, "Ctrl+Z 可撤销。")


def main():
    rk_menu(TITLE, [("批量改视图设置", do_set), ("批量复制视图", do_copy)])


if __name__ == "__main__":
    main()
