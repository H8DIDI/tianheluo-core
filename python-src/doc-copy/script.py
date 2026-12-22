# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "跨项目复制"
__author__ = "tianheluo"
__doc__ = ("从另一个打开着的项目里，把绘图视图、图例、明细表、材质、过滤器和各种类型搬到当前项目。\n"
           "绘图视图和图例连里面画的内容一起搬；勾选就行，不用打开对方视图去复制粘贴。\n"
           "也能把选中的构件按原位置粘贴到其他几个打开的项目里。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def taken(names, exist):
    """哪些名字当前项目已经有了：返回 (新的, 重名的)。"""
    return [n for n in names if n not in exist], [n for n in names if n in exist]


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
TITLE = "跨项目复制"


class Dup(DB.IDuplicateTypeNamesHandler):
    def OnDuplicateTypeNamesFound(self, a):
        return DB.DuplicateTypeAction.UseDestinationTypes


def opts():
    o = DB.CopyPasteOptions()
    o.SetDuplicateTypeNamesHandler(Dup())
    return o


def contents(src, v):
    """绘图视图 / 图例里画的东西。"""
    return [e for e in DB.FilteredElementCollector(src, v.Id).WhereElementIsNotElementType() if e.OwnerViewId == v.Id and e.Category is not None and thl_eid(e.GroupId) < 0]


def copy_view(src, doc, v, used):
    """连内容复制一个绘图视图或图例。"""
    if v.ViewType == DB.ViewType.Legend:
        base = [x for x in DB.FilteredElementCollector(doc).OfClass(DB.View) if x.ViewType == DB.ViewType.Legend and not x.IsTemplate]
        if not base:
            return "当前项目一个图例都没有，请先随便新建一个空图例（Revit 不允许插件从零新建）"
        n = doc.GetElement(base[0].Duplicate(DB.ViewDuplicateOption.Duplicate))
        old = list(DB.FilteredElementCollector(doc, n.Id).WhereElementIsNotElementType())
        old = [e for e in old if e.OwnerViewId == n.Id]
        if old:
            doc.Delete(rk_ids(old))
    else:
        t = [x for x in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if x.ViewFamily == DB.ViewFamily.Drafting]
        n = DB.ViewDrafting.Create(doc, t[0].Id)
    n.Name = rk_free(v.Name, used)
    n.Scale = v.Scale
    es = contents(src, v)
    if es:
        DB.ElementTransformUtils.CopyElements(v, rk_ids(es), n, DB.Transform.Identity, opts())


def kinds(src):
    """种类 → 对方项目里的图元"""
    F = lambda c: [e for e in DB.FilteredElementCollector(src).OfClass(c)]
    named = lambda es: sorted([e for e in es if rk_name(e)], key=lambda e: natural_key(rk_name(e)))
    views = [v for v in F(DB.View) if not v.IsTemplate]
    out = [("绘图视图（连内容）", named(v for v in views if v.ViewType == DB.ViewType.DraftingView)), ("图例（连内容）", named(v for v in views if v.ViewType == DB.ViewType.Legend)),
           ("明细表", named(v for v in F(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule)), ("视图过滤器", named(F(DB.ParameterFilterElement))),
           ("材质", named(F(DB.Material))), ("文字样式", named(F(DB.TextNoteType))), ("尺寸样式", named(F(DB.DimensionType))), ("线型图案", named(F(DB.LinePatternElement))),
           ("填充图案", named(F(DB.FillPatternElement))), ("填充区域类型", named(F(DB.FilledRegionType))), ("墙类型", named(F(DB.WallType))), ("楼板类型", named(F(DB.FloorType))), ("屋顶类型", named(F(DB.RoofType))),
           ("天花板类型", named(F(DB.CeilingType))), ("范围框", named(DB.FilteredElementCollector(src).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType())), ("标高", named(F(DB.Level))), ("轴网", named(F(DB.Grid))), ("载入的族（全部类型）", named(f for f in F(DB.Family) if f.IsEditable and not f.IsInPlace))]
    return [(k, es) for k, es in out if es]


def do_pull():
    doc = revit.doc
    others = rk_docs(revit.uidoc.Application, doc)
    if not others:
        forms.alert("请先在同一个 Revit 里把来源项目也打开。", title=TITLE)
        return
    src = others[0] if len(others) == 1 else rk_pick(others, lambda d: d.Title, "从哪个项目复制")
    if src is None:
        return
    k = rk_pick(kinds(src), lambda t: "%s（%d）" % (t[0], len(t[1])), "从「%s」复制什么" % src.Title)
    if not k:
        return
    kind, es = k
    have = set(rk_name(e) for e in dict(kinds(doc)).get(kind, []))
    is_view = kind.startswith("绘图") or kind.startswith("图例")
    act, pick = rk_table(TITLE, "从「%s」复制到「%s」。%s" % (src.Title, doc.Title, "重名的会自动加序号。" if is_view else "当前项目已有同名的，会沿用已有的，不覆盖。"),
                         [("名字", 480), ("当前项目", 140)], [([rk_name(e), "已有同名" if rk_name(e) in have else ""], e) for e in es], ["复制过来"], size=(700, 600))
    if not act or not pick:
        return
    if is_view:
        used = rk_view_names(doc)
        done, bad = rk_each(doc, TITLE, pick, lambda v: copy_view(src, doc, v, used), rk_name)
        rk_report(TITLE, "复制了 %d 个视图。" % len(done), bad, "Ctrl+Z 可撤销。")
        return
    skip = [e for e in pick if rk_name(e) in have and not isinstance(e, DB.ViewSchedule)]
    todo = [e for e in pick if e not in skip]

    def go(e):
        ids = rk_ids([e]) if not isinstance(e, DB.Family) else rk_ids(e.GetFamilySymbolIds())
        n = DB.ElementTransformUtils.CopyElements(src, ids, doc, DB.Transform.Identity, opts())
        if not n.Count:
            return "没有复制过来"
    done, bad = rk_each(doc, TITLE, todo, go, rk_name)
    rk_report(TITLE, "复制了 %d 个，沿用已有的 %d 个。" % (len(done), len(skip)), bad, "Ctrl+Z 可撤销。")


def do_push():
    doc, uidoc = revit.doc, revit.uidoc
    es = [e for e in rk_sel(uidoc) if not e.ViewSpecific]
    if not es:
        forms.alert("请先选中要复制的模型构件。", title=TITLE)
        return
    tg = rk_pick(rk_docs(uidoc.Application, doc), lambda d: d.Title, "把 %d 个构件粘贴到哪些项目" % len(es), multi=True)
    if not tg:
        return
    ways = ["按内部原点对齐", "按共享坐标对齐"]
    w = forms.CommandSwitchWindow.show(ways, message="位置怎么对")
    if not w:
        return
    ok, bad = 0, []
    for d in tg:
        tf = DB.Transform.Identity
        if w == ways[1]:
            tf = d.ActiveProjectLocation.GetTotalTransform().Multiply(doc.ActiveProjectLocation.GetTotalTransform().Inverse)
        try:
            with RkTx(d, TITLE):
                DB.ElementTransformUtils.CopyElements(doc, rk_ids(es), d, tf, opts())
            ok += 1
        except Exception as ex:
            bad.append("%s：%s" % (d.Title, rk_err(ex)))
    rk_report(TITLE, "已粘贴到 %d 个项目。" % ok, bad, "要撤销请切到对应的项目按 Ctrl+Z。")


def main():
    rk_menu(TITLE, [("从别的项目搬视图、明细表、样式和类型过来", do_pull), ("把选中的构件原位粘贴到其他项目", do_push)])


if __name__ == "__main__":
    main()
