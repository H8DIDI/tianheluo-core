# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图过滤器\n使用情况"
__author__ = "tianheluo"
__doc__ = ("列出项目里每个视图过滤器被哪些视图、视图样板用到，导出 CSV；找出一个视图都没用到的过滤器，可勾选删除。\n"
           "整理样板、给项目瘦身时用。删除前确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def usage_table(filters, view_filters):
    """filters: {过滤器id: 名称}；view_filters: [(视图名, 是否样板, [过滤器id...])]。
    返回 ({过滤器id: [视图名...]}, [未使用的过滤器id，按名称排序])。"""
    use = dict((f, []) for f in filters)
    for vname, is_tpl, fids in view_filters:
        for f in fids:
            if f in use:
                use[f].append(("[样板] " if is_tpl else "") + vname)
    unused = sorted([f for f, vs in use.items() if not vs], key=lambda f: filters[f])
    return use, unused


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
import codecs
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "视图过滤器使用情况"


def main():
    doc = revit.doc
    filters = dict((thl_eid(f.Id), f.Name) for f in DB.FilteredElementCollector(doc).OfClass(DB.FilterElement))
    if not filters:
        forms.alert("项目里没有视图过滤器。", title=TITLE)
        return
    vf = []
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View):
        try:
            if v.AreGraphicsOverridesAllowed():
                vf.append((v.Name, v.IsTemplate, [thl_eid(i) for i in v.GetFilters()]))
        except Exception:
            pass
    use, unused = usage_table(filters, vf)
    out = os.path.join(os.path.expanduser("~"), "Desktop", "视图过滤器使用情况.csv")
    try:
        with codecs.open(out, "w", "utf-8-sig") as f:
            f.write("过滤器,使用次数,使用它的视图/样板\n")
            for fid in sorted(filters, key=lambda i: filters[i]):
                f.write('"{}",{},"{}"\n'.format(filters[fid].replace('"', '""'), len(use[fid]),
                                               "；".join(use[fid]).replace('"', '""')))
    except Exception:
        out = "（CSV 未能写到桌面）"
    msg = "共 {} 个过滤器，{} 个没有任何视图或样板使用。\n明细：{}".format(len(filters), len(unused), out)
    if not unused:
        forms.alert(msg, title=TITLE)
        return
    picked = forms.SelectFromList.show([filters[f] for f in unused], title=msg.split("\n")[0] + " — 勾选要删除的",
                                       multiselect=True, button_name="删除所选")
    if not picked:
        return
    ids = [f for f in unused if filters[f] in picked]
    if not forms.alert("删除 {} 个未使用的过滤器吗？".format(len(ids)), title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for f in ids:
            try:
                doc.Delete(thl_make_eid(f))
                ok += 1
            except Exception:
                pass
    forms.alert("已删除 {} 个过滤器。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
