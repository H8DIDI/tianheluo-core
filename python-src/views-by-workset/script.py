# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按工作集\n建三维视图"
__author__ = "tianheluo"
__doc__ = ("为每个用户工作集建一个三维视图，视图名就是工作集名，视图里只显示这个工作集的构件（其他工作集设为隐藏）。\n"
           "检查谁把东西放错了工作集、给各专业看自己的模型都很方便。已存在的同名视图会更新可见性而不是重复建。\n"
           "只适用于启用了工作共享的模型。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def view_name(prefix, ws_name):
    s = "{}{}".format(prefix, ws_name)
    for ch in '\\:{}[]|;<>?`~':
        s = s.replace(ch, "_")
    return s


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "按工作集建三维视图"


def main():
    doc = revit.doc
    if not doc.IsWorkshared:
        forms.alert("当前模型没有启用工作共享。", title=TITLE)
        return
    wss = list(DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset))
    picked = forms.SelectFromList.show(sorted(w.Name for w in wss), title="为哪些工作集建视图", multiselect=True,
                                       button_name="下一步")
    if not picked:
        return
    prefix = forms.ask_for_string(default="工作集-", prompt="视图名称前缀", title=TITLE)
    if prefix is None:
        return
    vft = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType)
           if t.ViewFamily == DB.ViewFamily.ThreeDimensional][0]
    existing = dict((v.Name, v) for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate)
    made, upd, bad = 0, 0, []
    with revit.Transaction(TITLE):
        for w in wss:
            if w.Name not in picked:
                continue
            name = view_name(prefix, w.Name)
            try:
                v = existing.get(name)
                if v is None:
                    v = DB.View3D.CreateIsometric(doc, vft.Id)
                    v.Name = name
                    made += 1
                else:
                    upd += 1
                if thl_eid(v.ViewTemplateId) > 0:
                    v.ViewTemplateId = DB.ElementId.InvalidElementId
                for o in wss:
                    v.SetWorksetVisibility(o.Id, DB.WorksetVisibility.Visible if o.Id == w.Id else DB.WorksetVisibility.Hidden)
            except Exception as ex:
                bad.append("{}：{}".format(w.Name, ex))
    msg = "新建 {} 个、更新 {} 个三维视图。".format(made, upd)
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
