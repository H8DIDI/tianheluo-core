# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件为什么\n看不见"
__author__ = "tianheluo"
__doc__ = ("构件明明在模型里，视图里却看不见？逐项查原因：类别关了、单独隐藏、过滤器、工作集、阶段、\n"
           "设计选项、视图范围、裁剪框、规程、临时隐藏，一次全列出来。\n"
           "能直接修的点一下就修好。先选中构件，或输入 ID。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def z_reason(z0, z1, cut, top, bottom, depth):
    """构件高度范围和平面视图范围比较。None 表示该边界不限。返回原因或空串。"""
    if cut is not None and z0 > cut and (top is None or z0 > top):
        return "构件在视图范围「顶部」以上"
    lo = min(x for x in (bottom, depth) if x is not None) if (bottom is not None or depth is not None) else None
    if lo is not None and z1 < lo:
        return "构件在「视图深度」以下"
    if cut is not None and z0 > cut and top is not None and z0 <= top:
        return "构件在剖切面以上、顶部以下：平面里只有常规模型、柜子、窗等少数类别会显示"
    return ""


def off_box(b, crop):
    """两个 (x0, y0, x1, y1) 完全不相交。"""
    return b[2] < crop[0] or b[0] > crop[2] or b[3] < crop[1] or b[1] > crop[3]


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
# @include _shared/look.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py
from System.Collections.Generic import List

TITLE = "构件为什么看不见"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)
P = DB.PlanViewPlane


def plane_z(doc, view, rng, k):
    """视图范围某个平面的绝对高度；「无限制」返回 None。"""
    i = rng.GetLevelId(k)
    off = rng.GetOffset(k)
    if i == DB.PlanViewRange.Unlimited:
        return None
    ls = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)
    base = view.GenLevel
    if i == DB.PlanViewRange.Current:
        l = base
    elif i in (DB.PlanViewRange.LevelAbove, DB.PlanViewRange.LevelBelow):
        n = [x.Id == base.Id for x in ls].index(True) + (1 if i == DB.PlanViewRange.LevelAbove else -1)
        if not 0 <= n < len(ls):
            return None
        l = ls[n]
    else:
        l = doc.GetElement(i)
    return None if l is None else l.ProjectElevation + off


def check(doc, view, e):
    """返回 [(原因, 怎么办, 修复函数或 None)]"""
    out = []
    add = lambda why, tip, fix=None: out.append((why, tip, fix))
    c = e.Category
    T = DB.TemporaryViewMode.TemporaryHideIsolate
    if view.IsInTemporaryViewMode(T):
        ids = DB.FilteredElementCollector(doc, view.Id).ToElementIds()
        if e.Id not in set(ids):
            add("视图正处在「临时隐藏/隔离」状态", "退出临时隐藏", lambda: view.DisableTemporaryViewMode(T))
    if e.ViewSpecific and e.OwnerViewId != view.Id:
        add("它是另一个视图「%s」专属的注释或详图" % rk_name(doc.GetElement(e.OwnerViewId)), "到那个视图里看")
    if e.IsHidden(view):
        add("被「在视图中隐藏 → 图元」单独藏起来了", "取消隐藏", lambda: view.UnhideElements(rk_ids([e])))
    if c is not None:
        big = view.AreModelCategoriesHidden if c.CategoryType == DB.CategoryType.Model else view.AreAnnotationCategoriesHidden if c.CategoryType == DB.CategoryType.Annotation else False
        if big:
            add("可见性设置里「在此视图中显示%s类别」被整个关掉了" % ("模型" if c.CategoryType == DB.CategoryType.Model else "注释"), "打开它",
                (lambda: setattr(view, "AreModelCategoriesHidden", False)) if c.CategoryType == DB.CategoryType.Model else (lambda: setattr(view, "AreAnnotationCategoriesHidden", False)))
        if view.GetCategoryHidden(c.Id):
            add("类别「%s」在这个视图里关掉了" % c.Name, "打开这个类别", lambda: view.SetCategoryHidden(c.Id, False))
    for fid in ([] if isinstance(view, DB.ViewSheet) or not view.AreGraphicsOverridesAllowed() else view.GetFilters()):
        f = doc.GetElement(fid)
        if view.GetFilterVisibility(fid) or (hasattr(view, "GetIsFilterEnabled") and not view.GetIsFilterEnabled(fid)):
            continue
        hit = False
        if isinstance(f, DB.SelectionFilterElement):
            hit = f.Contains(e.Id)
        elif hasattr(f, "GetElementFilter"):
            ef = f.GetElementFilter()
            hit = c is not None and any(i == c.Id for i in f.GetCategories()) and (ef is None or ef.PassesFilter(e))
        elif c is not None and any(i == c.Id for i in f.GetCategories()):
            add("可能被过滤器「%s」关掉了（Revit 2018 查不出规则是否命中）" % f.Name, "到可见性设置的「过滤器」页检查")
        if hit:
            add("被过滤器「%s」关掉了" % f.Name, "在这个视图里打开该过滤器的可见性", (lambda i: lambda: view.SetFilterVisibility(i, True))(fid))
    if doc.IsWorkshared:
        w = doc.GetWorksetTable().GetWorkset(e.WorksetId)
        if w.Kind == DB.WorksetKind.UserWorkset:
            vis = view.GetWorksetVisibility(w.Id)
            glob = DB.WorksetDefaultVisibilitySettings.GetWorksetDefaultVisibilitySettings(doc).IsWorksetVisible(w.Id)
            if vis == DB.WorksetVisibility.Hidden or vis == DB.WorksetVisibility.UseGlobalSetting and not glob:
                add("工作集「%s」在这个视图里不显示" % w.Name, "设为显示", lambda: view.SetWorksetVisibility(w.Id, DB.WorksetVisibility.Visible))
            if not w.IsOpen:
                add("工作集「%s」没有打开" % w.Name, "到「协作 → 工作集」里打开它")
    ph = view.get_Parameter(DB.BuiltInParameter.VIEW_PHASE)
    pf = view.get_Parameter(DB.BuiltInParameter.VIEW_PHASE_FILTER)
    if ph is not None and e.HasPhases():
        st = e.GetPhaseStatus(ph.AsElementId())
        O = DB.ElementOnPhaseStatus
        cn = {O.New: "新建", O.Existing: "现有", O.Demolished: "已拆除", O.Temporary: "临时", O.Past: "更早阶段已拆除", O.Future: "以后阶段才有"}
        flt = doc.GetElement(pf.AsElementId()) if pf is not None else None
        if st in (O.Past, O.Future):
            add("阶段不对：视图是「%s」，构件%s" % (rk_name(doc.GetElement(ph.AsElementId())), cn[st]), "改视图的「阶段」属性，或改构件的「创建阶段」")
        elif flt is not None and st in (O.New, O.Existing, O.Demolished, O.Temporary) and flt.GetPhaseStatusPresentation(st) == DB.PhaseStatusPresentation.DontShow:
            add("阶段过滤器「%s」不显示「%s」的构件" % (rk_name(flt), cn[st]), "把视图的「阶段过滤器」改成「全部显示」")
    d = e.DesignOption
    if d is not None and not d.IsPrimary:
        add("它属于设计选项「%s」，不是主选项" % rk_name(d), "在可见性设置的「设计选项」页切换")
    bb = e.get_BoundingBox(None)
    if bb is None and not e.ViewSpecific:
        add("这个构件没有任何几何图形", "检查族在当前详细程度下是否有图形")
    if bb is not None and view.ViewType in PLANS and view.GenLevel is not None:
        r = view.GetViewRange()
        z = [plane_z(doc, view, r, k) for k in (P.CutPlane, P.TopClipPlane, P.BottomClipPlane, P.ViewDepthPlane)]
        why = z_reason(bb.Min.Z, bb.Max.Z, *z) if view.ViewType != DB.ViewType.CeilingPlan else ""
        if why:
            add(why, "调整视图的「视图范围」")
    if bb is not None and view.CropBoxActive and not isinstance(view, DB.ViewSheet):
        cb = view.CropBox
        inv = cb.Transform.Inverse
        ps = [inv.OfPoint(DB.XYZ(x, y, z)) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
        q = (min(p.X for p in ps), min(p.Y for p in ps), max(p.X for p in ps), max(p.Y for p in ps))
        if off_box(q, (cb.Min.X, cb.Min.Y, cb.Max.X, cb.Max.Y)):
            add("在视图裁剪框外面", "关闭「裁剪视图」", lambda: setattr(view, "CropBoxActive", False))
        elif isinstance(view, DB.ViewSection) and (min(p.Z for p in ps) > cb.Max.Z or max(p.Z for p in ps) < cb.Min.Z):
            add("在剖面的剖切线后面，或超出「远剪裁偏移」", "移动剖面线，或加大远剪裁偏移")
    if bb is not None and isinstance(view, DB.View3D) and view.IsSectionBoxActive:
        sb = view.GetSectionBox()
        inv = sb.Transform.Inverse
        ps = [inv.OfPoint(DB.XYZ(x, y, z)) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
        if any(max(getattr(p, k) for p in ps) < getattr(sb.Min, k) or min(getattr(p, k) for p in ps) > getattr(sb.Max, k) for k in "XYZ"):
            add("在三维视图的剖面框外面", "关闭剖面框", lambda: setattr(view, "IsSectionBoxActive", False))
    try:
        if view.Discipline == DB.ViewDiscipline.Structural and isinstance(e, DB.Wall) and e.StructuralUsage == DB.Structure.StructuralWallUsage.NonBearing:
            add("视图规程是「结构」，非承重墙不显示", "把视图「规程」改成「协调」", lambda: setattr(view, "Discipline", DB.ViewDiscipline.Coordination))
    except Exception:
        pass
    return out


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    if isinstance(view, (DB.ViewSchedule, DB.ViewSheet)):
        forms.alert("请切换到要检查的平面、剖面或三维视图。", title=TITLE)
        return
    es = rk_sel(uidoc)
    if len(es) != 1:
        s = forms.ask_for_string(prompt="输入看不见的构件的 ID\n（也可以先在别的视图里选中它，再切回这个视图运行）", title=TITLE)
        if not s:
            return
        try:
            e = doc.GetElement(thl_make_eid(int(s.strip())))
        except ValueError:
            e = None
        if e is None:
            forms.alert("模型里没有这个 ID 的构件，可能已经删除，或在链接模型里。", title=TITLE)
            return
    else:
        e = es[0]
    seen = e.Id in set(DB.FilteredElementCollector(doc, view.Id).ToElementIds())
    res = check(doc, view, e)
    name = "%s（%s，ID %s）" % (rk_type_name(e), rk_cat(e), thl_eid(e.Id))
    if not res:
        forms.alert("%s\n\n%s" % (name, "它在当前视图里是可见的。看不到的话，可能是被别的构件挡住，或显示得太小：已经帮你选中并缩放过去。" if seen else "常见原因都查过，没有命中。\n再看看：族在当前详细程度下有没有图形；是不是在平面区域（plan region）里；线样式、材质是不是白色；是不是组里被排除的成员。"), title=TITLE)
        if seen:
            rk_show(uidoc, [e])
        return
    tpl = doc.GetElement(view.ViewTemplateId)
    intro = "%s\n在「%s」里看不见的原因：%s" % (name, view.Name, "\n这个视图套着样板「%s」，部分修复要改样板才有效。" % rk_name(tpl) if tpl is not None else "")
    rows = [([w, t, "可以" if f else "手动"], (w, f)) for w, t, f in res]
    act, pick = rk_table(TITLE, intro, [("原因", 430), ("怎么办", 330), ("能自动修", 80)], rows, ["修复勾选的"], checked=True, size=(900, 420))
    pick = [p for p in pick if p[1] is not None]
    if not act or not pick:
        return
    done, bad = rk_each(doc, TITLE, pick, lambda p: p[1]() and None, lambda p: p[0])
    now = e.Id in set(DB.FilteredElementCollector(doc, view.Id).ToElementIds())
    rk_report(TITLE, "修了 %d 项。%s" % (len(done), "现在看得见了。" if now else "还是看不见，可能要同时处理上面「手动」的几项。"), bad, "Ctrl+Z 可撤销。")
    if now:
        rk_show(uidoc, [e])


if __name__ == "__main__":
    main()
