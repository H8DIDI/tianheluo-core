# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "注释复制到\n其他视图"
__author__ = "tianheluo"
__doc__ = ("把当前视图里的文字、尺寸、标记、详图线、填充区域一次复制到很多个视图的同一位置。\n"
           "可以只复制选中的，也可以按种类挑；图纸之间也能复制图上的说明文字。\n"
           "楼层上下层注释一样时不用再逐层粘贴，一次撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def summary(counts):
    """{种类: 数量} → 「文字 3、尺寸 2」，多的在前。"""
    return "、".join("%s %d" % (k, n) for k, n in sorted(counts.items(), key=lambda t: (-t[1], t[0])))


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
TITLE = "注释复制到其他视图"


def kind(e):
    if isinstance(e, DB.TextNote):
        return "文字"
    if isinstance(e, DB.SpotDimension):
        return "高程点坐标点"
    if isinstance(e, DB.Dimension):
        return "尺寸"
    if isinstance(e, DB.IndependentTag) or isinstance(e, DB.SpatialElementTag):
        return "标记"
    if isinstance(e, DB.DetailCurve):
        return "详图线"
    if isinstance(e, DB.FilledRegion):
        return "填充区域"
    if isinstance(e, DB.RevisionCloud):
        return "修订云线"
    if isinstance(e, DB.FamilyInstance):
        return "详图构件和注释符号"
    if isinstance(e, DB.Group):
        return "详图组"
    return None


def target_ok(src, v):
    """Revit 只允许在同类视图之间复制专属图元：图纸对图纸，其余视图方向要一致。"""
    if v.Id == src.Id:
        return False
    a, b = isinstance(src, DB.ViewSheet), isinstance(v, DB.ViewSheet)
    if a or b:
        return a and b
    free = (DB.ViewType.DraftingView, DB.ViewType.Legend)
    if src.ViewType in free or v.ViewType in free:
        return src.ViewType in free and v.ViewType in free
    return not isinstance(v, DB.View3D) and v.ViewDirection.IsAlmostEqualTo(src.ViewDirection)


class Dup(DB.IDuplicateTypeNamesHandler):
    def OnDuplicateTypeNamesFound(self, a):
        return DB.DuplicateTypeAction.UseDestinationTypes


def main():
    doc, uidoc = revit.doc, revit.uidoc
    src = doc.ActiveView
    ok = lambda e: e.ViewSpecific and e.OwnerViewId == src.Id and kind(e) and thl_eid(e.GroupId) < 0 and not (isinstance(e, DB.FamilyInstance) and e.SuperComponent is not None)
    sel = [e for e in rk_sel(uidoc) if ok(e)]
    if not sel:
        by = {}
        for e in DB.FilteredElementCollector(doc, src.Id).WhereElementIsNotElementType():
            if ok(e) and not (e.Category is not None and thl_eid(e.Category.Id) == thl_eid(thl_make_eid(DB.BuiltInCategory.OST_TitleBlocks))):
                by.setdefault(kind(e), []).append(e)
        if not by:
            forms.alert("当前视图里没有能复制的注释。", title=TITLE)
            return
        pick = rk_pick(sorted(by), lambda k: "%s（%d）" % (k, len(by[k])), "没有选中注释，按种类复制", multi=True)
        if not pick:
            return
        sel = [e for k in pick for e in by[k]]
    views = rk_sheets(doc) if isinstance(src, DB.ViewSheet) else rk_views(doc)
    views = [v for v in views if target_ok(src, v)]
    tg = rk_pick(views, rk_vlabel, "复制到哪些视图（只列能粘贴的）", multi=True)
    if not tg:
        return
    cnt = {}
    for e in sel:
        cnt[kind(e)] = cnt.get(kind(e), 0) + 1
    if not rk_yes("把 %s 复制到 %d 个视图的同一位置？\n尺寸和标记要目标视图里看得见同一个构件才能成功。" % (summary(cnt), len(tg)), TITLE):
        return
    opt = DB.CopyPasteOptions()
    opt.SetDuplicateTypeNamesHandler(Dup())
    lost = {}

    def go(v):
        try:
            st = DB.SubTransaction(doc)
            st.Start()
            n = DB.ElementTransformUtils.CopyElements(src, rk_ids(sel), v, DB.Transform.Identity, opt)
            st.Commit()
            miss = 0
        except Exception:      # 一起粘贴失败时逐个来，能成几个是几个
            st.RollBack()
            n, miss = [], 0
            for e in sel:
                s2 = DB.SubTransaction(doc)
                s2.Start()
                try:
                    n += list(DB.ElementTransformUtils.CopyElements(src, rk_ids([e]), v, DB.Transform.Identity, opt))
                    s2.Commit()
                except Exception:
                    s2.RollBack()
                    miss += 1
        if not len(n):
            return "一个都没粘贴成功"
        if miss:
            lost[rk_vlabel(v)] = miss
    done, bad = rk_each(doc, TITLE, tg, go, rk_vlabel)
    rk_report(TITLE, "已复制到 %d 个视图。" % len(done), bad + ["%s：有 %d 个没粘贴成功" % kv for kv in sorted(lost.items())], "Ctrl+Z 可撤销。")


if __name__ == "__main__":
    main()
