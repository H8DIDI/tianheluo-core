# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图过滤器\n复制"
__author__ = "tianheluo"
__doc__ = ("把一个视图（或视图样板）里设好的过滤器，连同可见性和颜色/线型/填充替换，一次复制到多个视图或样板。\n"
           "可只挑其中几个过滤器；目标里已有同名过滤器时可选择覆盖设置或跳过。\n"
           "受视图样板控制的视图会提示改它的样板。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def plan_copy(src_filters, target_filters, overwrite):
    """src_filters: [过滤器id]（按源视图顺序）；target_filters: 目标已有的 id 集合。
    返回 (要新加的, 要覆盖设置的, 跳过的)。"""
    add, upd, skip = [], [], []
    for f in src_filters:
        if f in target_filters:
            (upd if overwrite else skip).append(f)
        else:
            add.append(f)
    return add, upd, skip


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "视图过滤器复制"


def vlabel(v):
    return ("[样板] " if v.IsTemplate else "") + "{} ({})".format(v.Name, v.ViewType)


def main():
    doc = revit.doc
    views = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View)
             if v.AreGraphicsOverridesAllowed() and v.ViewType not in (DB.ViewType.Schedule, DB.ViewType.DrawingSheet)]
    withf = [v for v in views if len(list(v.GetFilters())) > 0]
    if not withf:
        forms.alert("项目里没有设置了过滤器的视图。", title=TITLE)
        return
    av = doc.ActiveView
    labels = sorted(vlabel(v) for v in withf)
    default = vlabel(av) if av in withf else None
    src_label = forms.SelectFromList.show(labels, title="源视图（从这里复制）" + ("，当前视图：" + default if default else ""),
                                          button_name="下一步")
    if not src_label:
        return
    src = [v for v in withf if vlabel(v) == src_label][0]
    fids = list(src.GetFilters())
    fnames = {thl_eid(f): doc.GetElement(f).Name for f in fids}
    picked = forms.SelectFromList.show([fnames[thl_eid(f)] for f in fids], title="复制哪些过滤器", multiselect=True,
                                       button_name="下一步")
    if not picked:
        return
    fids = [f for f in fids if fnames[thl_eid(f)] in picked]
    tlabels = sorted(vlabel(v) for v in views if v.Id != src.Id)
    tpick = forms.SelectFromList.show(tlabels, title="复制到哪些视图 / 样板", multiselect=True, button_name="下一步")
    if not tpick:
        return
    targets = [v for v in views if vlabel(v) in tpick]
    overwrite = forms.alert("目标里已有同名过滤器时，用源视图的设置覆盖吗？", title=TITLE, yes=True, no=True,
                            sub_msg="选「否」则跳过已有的，只加缺的")
    locked = []
    ok_add, ok_upd, bad = 0, 0, []
    with revit.Transaction(TITLE):
        for v in targets:
            if not v.IsTemplate and thl_eid(v.ViewTemplateId) > 0:
                locked.append(v.Name)
                continue
            have = set(thl_eid(x) for x in v.GetFilters())
            add, upd, _ = plan_copy([thl_eid(f) for f in fids], have, overwrite)
            for fi in add + upd:
                f = thl_make_eid(fi)
                try:
                    if fi in add:
                        v.AddFilter(f)
                    v.SetFilterOverrides(f, src.GetFilterOverrides(f))
                    v.SetFilterVisibility(f, src.GetFilterVisibility(f))
                    if fi in add:
                        ok_add += 1
                    else:
                        ok_upd += 1
                except Exception as ex:
                    bad.append("{} / {}：{}".format(v.Name, fnames.get(fi, fi), ex))
    msg = "新加 {} 个、覆盖 {} 个过滤器设置，共处理 {} 个视图。".format(ok_add, ok_upd, len(targets) - len(locked))
    if locked:
        msg += "\n\n{} 个视图受视图样板控制，没有改（请改它们的样板）：\n".format(len(locked)) + "\n".join(locked[:10])
    if bad:
        msg += "\n\n失败 {} 项：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
