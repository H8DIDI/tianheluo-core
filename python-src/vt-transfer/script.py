# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图样板\n跨项目传递"
__author__ = "tianheluo"
__doc__ = ("从另一个已打开的项目（或样板文件）把视图样板复制到当前项目，过滤器、线型、填充图案会一起带过来。\n"
           "当前项目已有同名样板时可选：跳过，或复制后把旧样板的名字加「_旧」保留（不会删除，视图仍指向旧样板）。\n"
           "先在 Revit 里打开源项目再运行。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def free_name(name, taken, suffix="_旧"):
    """name 被占用时返回 name_旧、name_旧2…中第一个没被占用的。"""
    if name not in taken:
        return name
    cand = name + suffix
    i = 2
    while cand in taken:
        cand = "{}{}{}".format(name, suffix, i)
        i += 1
    return cand


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "视图样板跨项目传递"


class _UseDest(DB.IDuplicateTypeNamesHandler):
    def OnDuplicateTypeNamesFound(self, args):
        return DB.DuplicateTypeAction.UseDestinationTypes


def templates(doc):
    return [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View) if v.IsTemplate]


def main():
    doc = revit.doc
    others = [d for d in revit.uidoc.Application.Application.Documents if not d.IsFamilyDocument and d.Title != doc.Title]
    if not others:
        forms.alert("请先在 Revit 里打开源项目（或样板文件），再运行本插件。", title=TITLE)
        return
    src_title = forms.SelectFromList.show(sorted(d.Title for d in others), title="从哪个项目复制", button_name="下一步")
    if not src_title:
        return
    src = [d for d in others if d.Title == src_title][0]
    stemps = templates(src)
    if not stemps:
        forms.alert("「{}」里没有视图样板。".format(src_title), title=TITLE)
        return
    picked = forms.SelectFromList.show(sorted("{} ({})".format(v.Name, v.ViewType) for v in stemps),
                                       title="选要复制的视图样板", multiselect=True, button_name="下一步")
    if not picked:
        return
    chosen = [v for v in stemps if "{} ({})".format(v.Name, v.ViewType) in picked]
    mine = dict((v.Name, v) for v in templates(doc))
    dup = [v.Name for v in chosen if v.Name in mine]
    keep_old = True
    if dup:
        keep_old = forms.alert("当前项目已有 {} 个同名样板：\n{}\n\n复制新的，并把旧的改名加「_旧」保留吗？".format(
            len(dup), "\n".join(dup[:10])), title=TITLE, yes=True, no=True, sub_msg="选「否」跳过这些同名样板")
    todo = [v for v in chosen if keep_old or v.Name not in mine]
    if not todo:
        return
    opts = DB.CopyPasteOptions()
    opts.SetDuplicateTypeNamesHandler(_UseDest())
    taken = set(mine)
    renamed, copied = [], 0
    with revit.Transaction(TITLE):
        for v in todo:
            if v.Name in mine:
                old = mine[v.Name]
                nn = free_name(v.Name, taken)
                old.Name = nn
                taken.add(nn)
                renamed.append("{} → {}".format(v.Name, nn))
        ids = DB.ElementTransformUtils.CopyElements(src, List[DB.ElementId]([v.Id for v in todo]), doc,
                                                    DB.Transform.Identity, opts)
        copied = ids.Count
    msg = "已复制 {} 个视图样板。".format(copied)
    if renamed:
        msg += "\n旧样板已改名保留：\n" + "\n".join(renamed[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
