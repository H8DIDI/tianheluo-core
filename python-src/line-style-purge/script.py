# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "未使用\n线样式清理"
__author__ = "tianheluo"
__doc__ = ("找出项目里自己建的、没有任何模型线或详图线在用的线样式（「线」类别下的子类别），列出来勾选后一次删掉，线样式列表不再一长串。\n"
           "Revit 自带的线样式不会列出；删除前会确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def unused_styles(styles, used):
    """styles={id:名称}（只含用户建的）；used=在用的线样式 id 集合。返回按名称排序的 [(id, 名称)]。"""
    return sorted([(k, n) for k, n in styles.items() if k not in used], key=lambda x: x[1])


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "未使用线样式清理"


def main():
    doc = revit.doc
    lines = doc.Settings.Categories.get_Item(DB.BuiltInCategory.OST_Lines)
    styles = {}
    for sub in lines.SubCategories:
        k = thl_eid(sub.Id)
        if k > 0:
            styles[k] = sub.Name
    if not styles:
        forms.alert("项目里没有自己建的线样式。", title=TITLE)
        return
    used = set()
    for ce in DB.FilteredElementCollector(doc).OfClass(DB.CurveElement):
        try:
            gs = ce.LineStyle
            if gs is not None and gs.GraphicsStyleCategory is not None:
                used.add(thl_eid(gs.GraphicsStyleCategory.Id))
        except Exception:
            pass
    free = unused_styles(styles, used)
    if not free:
        forms.alert("{} 个自建线样式都有线在用，没有可删的。".format(len(styles)), title=TITLE)
        return
    picked = forms.SelectFromList.show([n for k, n in free], title="勾选要删除的线样式（共 {} 个没用到）".format(len(free)),
                                       multiselect=True, button_name="删除")
    if not picked:
        return
    if not forms.alert("删除 {} 个线样式？\n填充区域边线、族里如果用到它们，会改成默认线样式。".format(len(picked)),
                       title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for k, n in free:
            if n in picked:
                try:
                    doc.Delete(thl_make_eid(k))
                    ok += 1
                except Exception:
                    pass
    forms.alert("已删除 {} 个线样式。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
