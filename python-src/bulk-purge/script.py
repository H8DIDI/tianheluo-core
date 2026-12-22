# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "多余内容\n批量删除"
__author__ = "tianheluo"
__doc__ = ("清掉项目里攒下的多余内容：没上图纸的视图和明细表、空图纸、没放置的房间、没用到的组和图片等。\n"
           "每一项列出来由你勾选，不会自动删。\n"
           "还能先查「删掉这个会连带删掉什么」，心里有数再删。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def impact(items):
    """items: [类别名] → 「尺寸标注 5、门 2」，多的在前。"""
    by = {}
    for c in items:
        by[c or "其他"] = by.get(c or "其他", 0) + 1
    return "、".join("%s %d" % (k, n) for k, n in sorted(by.items(), key=lambda t: (-t[1], t[0])))


def dup_lines(items, k=0.003):
    """items: [(键, 归属, 起点, 终点, 中点)]，坐标英尺。返回重复的键（每组留第一条）；和画线方向无关。"""
    seen, out = set(), []
    for key, own, a, b, m in items:
        a, b, m = [tuple(int(round(v / k)) for v in p) for p in (a, b, m)]
        t = (own, min(a, b), max(a, b), m)
        if t in seen:
            out.append(key)
        seen.add(t)
    return out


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
TITLE = "多余内容批量删除"


def try_delete(doc, ids):
    """试删再回滚：返回会被删掉的 [(类别, 说明)]。"""
    before = dict((thl_eid(i), True) for i in ids)
    t = DB.Transaction(doc, "试删")
    t.Start()
    try:
        gone = list(doc.Delete(rk_ids(ids)))
    finally:
        t.RollBack()
    out = []
    for i in gone:
        e = doc.GetElement(i)
        if e is not None and thl_eid(i) not in before:
            out.append(e)
    return out


def do_impact():
    doc, uidoc = revit.doc, revit.uidoc
    es = rk_sel(uidoc)
    if not es:
        forms.alert("请先选中想删的东西（构件、标高、视图、材质都行，项目浏览器里选也可以）。", title=TITLE)
        return
    try:
        ex = try_delete(doc, [e.Id for e in es])
    except Exception as err:
        forms.alert("Revit 不允许删除：%s" % rk_err(err), title=TITLE)
        return
    shown = [e for e in ex if e.Category is not None]
    if not shown:
        forms.alert("删掉选中的 %d 个，不会连带删掉别的构件。" % len(es), title=TITLE)
        return
    rows = [([rk_cat(e), rk_vlabel(e) if isinstance(e, DB.View) else rk_type_name(e), "%s" % thl_eid(e.Id)], e) for e in shown]
    act, pick = rk_table(TITLE, "删掉选中的 %d 个，会连带删掉 %d 个：%s" % (len(es), len(shown), impact([rk_cat(e) for e in shown])[:160]), [("类别", 160), ("名称", 480), ("ID", 100)], rows, ["选中看看", "照样删除"])
    if act == "选中看看" and pick:
        rk_show(uidoc, pick)
    elif act == "照样删除" and rk_yes("确定删除选中的 %d 个，并连带删掉上面 %d 个？" % (len(es), len(shown)), TITLE):
        with RkTx(doc, TITLE):
            doc.Delete(rk_ids(es))


def groups(doc):
    F = lambda c: DB.FilteredElementCollector(doc).OfClass(c)
    C = lambda b: DB.FilteredElementCollector(doc).OfCategory(b).WhereElementIsNotElementType()
    BC = DB.BuiltInCategory
    on = set(thl_eid(p.ViewId) for p in F(DB.Viewport))
    dep = set()      # 有从属视图上了图纸的，父视图也算在用
    for v in F(DB.View):
        if not v.IsTemplate and thl_eid(v.Id) in on:
            p = v.GetPrimaryViewId()
            if p != DB.ElementId.InvalidElementId:
                dep.add(thl_eid(p))
    st = DB.StartingViewSettings.GetStartingViewSettings(doc).ViewId
    act = doc.ActiveView.Id
    views = [v for v in rk_views(doc) if thl_eid(v.Id) not in on and thl_eid(v.Id) not in dep and v.Id != st and v.Id != act and v.ViewType != DB.ViewType.Legend]
    sch_on = set(thl_eid(s.ScheduleId) for s in F(DB.ScheduleSheetInstance))
    sch = [v for v in F(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule and thl_eid(v.Id) not in sch_on and v.Id != act]
    leg = [v for v in rk_views(doc) if v.ViewType == DB.ViewType.Legend and thl_eid(v.Id) not in on and v.Id != act]
    tb = BC.OST_TitleBlocks
    sheets = [s for s in rk_sheets(doc) if not s.GetAllPlacedViews().Count and s.Id != act and all(e.Category is None or thl_bic(e.Category) == tb or e.OwnerViewId != s.Id for e in DB.FilteredElementCollector(doc, s.Id))]
    out = [("没放到图纸上的视图", views, rk_vlabel), ("没放到图纸上的明细表", sch, rk_name), ("没放到图纸上的图例", leg, rk_name), ("没有任何内容的图纸", sheets, rk_vlabel)]
    sp = []
    for b in (BC.OST_Rooms, BC.OST_Areas, BC.OST_MEPSpaces):
        sp += [r for r in C(b) if r.Location is None or r.Area <= 1e-6]
    out.append(("没放置或不闭合的房间、面积、空间", sp, lambda r: "%s %s%s" % (rk_cat(r), rk_name(r), "（没放置）" if r.Location is None else "（不闭合或多余）")))
    out.append(("没有用到的组", [g for g in F(DB.GroupType) if not g.Groups.Size], lambda g: "%s %s" % (rk_cat(g), rk_name(g))))
    used = set(thl_eid(e.GetTypeId()) for e in C(BC.OST_RasterImages))
    out.append(("没有放置的图片", [t for t in F(DB.ImageType) if thl_eid(t.Id) not in used], rk_name))
    rp = [p for p in F(DB.ReferencePlane) if not rk_pstr(p.get_Parameter(DB.BuiltInParameter.DATUM_TEXT)) and not p.Pinned]
    out.append(("没有命名的参照平面（可能有构件靠它定位）", rp, lambda p: "参照平面 %s" % thl_eid(p.Id)))
    ln = {}
    for e in F(DB.CurveElement):
        st = rk_name(e.LineStyle) if e.LineStyle is not None else "<"
        c = e.GeometryCurve
        if e.CurveElementType not in (DB.CurveElementType.ModelCurve, DB.CurveElementType.DetailCurve) or st.startswith("<") or thl_eid(e.GroupId) > 0 or c is None or not c.IsBound:
            continue      # 草图里的线、组里的线不碰
        q = lambda p: (p.X, p.Y, p.Z)
        ln[thl_eid(e.Id)] = (e, (thl_eid(e.OwnerViewId), st), q(c.GetEndPoint(0)), q(c.GetEndPoint(1)), q(c.Evaluate(0.5, True)))
    out.append(("完全重叠的详图线、模型线（每处留一条）", [ln[k][0] for k in dup_lines([(k,) + v[1:] for k, v in ln.items()])], lambda e: "%s %.0f mm %s" % (rk_name(e.LineStyle), e.GeometryCurve.Length * RK_FT, rk_name(doc.GetElement(e.OwnerViewId)) if thl_eid(e.OwnerViewId) > 0 else "模型线")))
    lt = set(thl_eid(e.GetTypeId()) for e in F(DB.ImportInstance))
    out.append(("没有放置的 CAD 类型", [t for t in F(DB.CADLinkType) if thl_eid(t.Id) not in lt], rk_name))
    return [(n, list(es), lab) for n, es, lab in out if es]


def do_clean():
    doc = revit.doc
    with forms.ProgressBar(title="正在统计…") as pb:
        gs = groups(doc)
    if not gs:
        forms.alert("没有找到多余的内容。", title=TITLE)
        return
    g = rk_pick(gs, lambda t: "%s（%d）" % (t[0], len(t[1])), "清理哪一项", "看清单")
    if not g:
        return
    n, es, lab = g
    names = dict((thl_eid(e.Id), lab(e)) for e in es)
    act, pick = rk_table(TITLE, "%s，共 %d 个。勾选要删除的；拿不准的先别删。" % (n, len(es)), [("名称", 640), ("ID", 100)], [([names[thl_eid(e.Id)], "%s" % thl_eid(e.Id)], thl_eid(e.Id)) for e in es], ["删除勾选的"], size=(820, 600))
    if not act or not pick or not rk_yes("删除 %d 个「%s」？" % (len(pick), n), TITLE):
        return

    def go(i):
        if doc.GetElement(thl_make_eid(i)) is not None:      # 删父视图时从属视图已经一起没了
            doc.Delete(thl_make_eid(i))
    done, bad = rk_each(doc, "删除%s" % n, pick, go, lambda i: names[i])
    rk_report(TITLE, "删除了 %d 个。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_ungroup():
    doc = revit.doc
    ts = sorted([g for g in DB.FilteredElementCollector(doc).OfClass(DB.GroupType) if g.Groups.Size], key=lambda g: natural_key(rk_name(g)))
    if not ts:
        forms.alert("项目里没有放置的组。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "勾选要解组的，构件都保留。嵌套在里面的组不会继续拆，需要的话再运行一次。", [("组", 420), ("类别", 120), ("放了几个", 80)], [([rk_name(g), rk_cat(g), "%d" % g.Groups.Size], g) for g in ts], ["解组"], size=(680, 520))
    if not act or not pick:
        return
    gs = [x for g in pick for x in g.Groups]
    done, bad = rk_each(doc, "批量解组", gs, lambda g: (g.UngroupMembers(), None)[1], rk_name)
    rk_report(TITLE, "解开了 %d 个组。" % len(done), bad, "空的组类型可以再用「没有用到的组」清掉。Ctrl+Z 可撤销。")


def do_keep():
    """只留选中的视图和图纸（做提资、归档文件用）。"""
    doc, uidoc = revit.doc, revit.uidoc
    if not rk_yes("这个功能会删掉没勾选的全部视图、图纸和明细表，适合在「另存出来的副本」里做提资文件。\n现在打开的文件是：\n%s\n\n确定在这个文件里做吗？" % (doc.PathName or doc.Title), TITLE):
        return
    allv = rk_sheets(doc) + rk_views(doc) + sorted([v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule], key=lambda v: natural_key(v.Name))
    keep = rk_pick(allv, lambda v: ("图纸：" if isinstance(v, DB.ViewSheet) else "") + rk_vlabel(v), "勾选要留下的（图纸上放的视图会自动留下）", "下一步", multi=True)
    if not keep:
        return
    ids = set(thl_eid(v.Id) for v in keep) | set([thl_eid(doc.ActiveView.Id)])
    for v in keep:
        if isinstance(v, DB.ViewSheet):
            ids.update(thl_eid(i) for i in v.GetAllPlacedViews())
            ids.update(thl_eid(s.ScheduleId) for s in DB.FilteredElementCollector(doc, v.Id).OfClass(DB.ScheduleSheetInstance))
    for v in allv:
        if not isinstance(v, DB.ViewSchedule) and thl_eid(v.Id) in ids and v.GetPrimaryViewId() != DB.ElementId.InvalidElementId:
            ids.add(thl_eid(v.GetPrimaryViewId()))
    gone = [thl_eid(v.Id) for v in allv if thl_eid(v.Id) not in ids]
    if not gone or not rk_yes("将留下 %d 个，删掉 %d 个。继续吗？" % (len(allv) - len(gone), len(gone)), TITLE):
        return
    names = dict((thl_eid(v.Id), rk_vlabel(v)) for v in allv)

    def go(i):
        if doc.GetElement(thl_make_eid(i)) is not None:
            doc.Delete(thl_make_eid(i))
    done, bad = rk_each(doc, "只留选中的视图", gone, go, lambda i: names[i])
    rk_report(TITLE, "删掉了 %d 个。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("找出多余内容，勾选删除", do_clean), ("查选中的东西删掉会连带删什么", do_impact), ("批量解组", do_ungroup), ("只留选中的视图图纸，其余全删（提资副本用）", do_keep)])


if __name__ == "__main__":
    main()
