# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "所选高亮\n其余灰显"
__author__ = "tianheluo"
__doc__ = ("当前视图里让选中的构件显示成红色，其余构件半色调变灰，开会讲解、截图标问题时一眼看到重点。\n"
           "再运行一次（不选构件）就恢复：清掉本插件改过的构件的视图替换（这些构件原来若有手动替换也会一并清掉，建议在没有手动替换的视图或临时复制的视图里用）。\n"
           "一个事务，Ctrl+Z 也可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def split_ids(all_ids, selected):
    """返回 (要高亮的, 要灰显的)，都按 id 排序。"""
    sel = set(selected)
    return sorted(i for i in all_ids if i in sel), sorted(i for i in all_ids if i not in sel)


def dumps_state(view_id, ids):
    return "{}\n{}".format(view_id, " ".join(str(i) for i in ids))


def loads_state(text):
    lines = (text or "").split("\n")
    if not lines or not lines[0].strip().lstrip("-").isdigit():
        return None, []
    ids = [int(x) for x in (lines[1].split() if len(lines) > 1 else []) if x.lstrip("-").isdigit()]
    return int(lines[0]), ids


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py

TITLE = "所选高亮其余灰显"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    view = doc.ActiveView
    state = script.get_document_data_file("highlight-sel", "txt")
    sel = [thl_eid(i) for i in uidoc.Selection.GetElementIds()]
    if not sel:
        vid, ids = (None, [])
        if os.path.exists(state):
            vid, ids = loads_state(open(state).read())
        if vid != thl_eid(view.Id) or not ids:
            forms.alert("请先选中要突出显示的构件；要恢复，请回到高亮过的视图再运行。", title=TITLE)
            return
        with revit.Transaction("恢复高亮前显示"):
            for i in ids:
                eid = thl_make_eid(i)
                if doc.GetElement(eid) is not None:
                    view.SetElementOverrides(eid, DB.OverrideGraphicSettings())
        os.remove(state)
        return
    all_ids = [thl_eid(i) for i in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().ToElementIds()]
    hi, grey = split_ids(all_ids, sel)
    red = DB.OverrideGraphicSettings()
    red.SetProjectionLineColor(DB.Color(230, 0, 0))
    red.SetCutLineColor(DB.Color(230, 0, 0))
    if hasattr(red, "SetProjectionLineWeight"):
        red.SetProjectionLineWeight(5)
    gr = DB.OverrideGraphicSettings()
    gr.SetHalftone(True)
    if hasattr(gr, "SetSurfaceTransparency"):
        gr.SetSurfaceTransparency(60)
    touched = []
    with revit.Transaction(TITLE):
        for i in hi:
            try:
                view.SetElementOverrides(thl_make_eid(i), red)
                touched.append(i)
            except Exception:
                pass
        for i in grey:
            try:
                view.SetElementOverrides(thl_make_eid(i), gr)
                touched.append(i)
            except Exception:
                pass
    with open(state, "w") as f:
        f.write(dumps_state(thl_eid(view.Id), touched))


if __name__ == "__main__":
    main()
