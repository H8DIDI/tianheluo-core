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
    levels = [("粗略", DB.ViewDetailLevel.Coarse), ("中等", DB.ViewDetailLevel.Medium), ("精细", DB.ViewDetailLevel.Fine)]
    styles = [("线框", "Wireframe"), ("隐藏线", "HLR"), ("着色", "ShadingWithEdges"), ("一致的颜色", "FlatColors")]
    c = rk_ask("views-by-workset", TITLE, "为 {} 个工作集各建一个三维视图；同名视图只更新，不重复建。".format(len(picked)), [
        ("prefix", "视图名称前缀", "text", "工作集-"),
        ("dl", "详细程度", "combo", "中等", [x[0] for x in levels]),
        ("ds", "视觉样式", "combo", "着色", [x[0] for x in styles]),
        ("links", "所有视图里都显示的工作集（名称含）", "text", ""),
        ("box", "剖切框收到这个工作集的范围", "check", False),
        ("same", "已有视图的详细程度和样式也改", "check", False)], None, "生成")
    if c is None:
        return
    prefix = c["prefix"]
    always = [k.strip().lower() for k in c["links"].replace("，", ",").split(",") if k.strip()]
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
                fresh = v is None
                if fresh:
                    v = DB.View3D.CreateIsometric(doc, vft.Id)
                    v.Name = name
                    made += 1
                else:
                    upd += 1
                if thl_eid(v.ViewTemplateId) > 0:
                    v.ViewTemplateId = DB.ElementId.InvalidElementId
                if fresh or c["same"]:
                    v.DetailLevel = dict(levels)[c["dl"]]
                    v.DisplayStyle = getattr(DB.DisplayStyle, dict(styles)[c["ds"]])
                for o in wss:
                    on = o.Id == w.Id or any(k in o.Name.lower() for k in always)
                    v.SetWorksetVisibility(o.Id, DB.WorksetVisibility.Visible if on else DB.WorksetVisibility.Hidden)
                if c["box"]:
                    lo, hi = None, None
                    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(DB.ElementWorksetFilter(w.Id)):
                        if e.Category is None or e.Category.CategoryType != DB.CategoryType.Model:
                            continue
                        bb = e.get_BoundingBox(None)
                        if bb is None:
                            continue
                        a, b = bb.Min, bb.Max
                        lo = (a.X, a.Y, a.Z) if lo is None else (min(lo[0], a.X), min(lo[1], a.Y), min(lo[2], a.Z))
                        hi = (b.X, b.Y, b.Z) if hi is None else (max(hi[0], b.X), max(hi[1], b.Y), max(hi[2], b.Z))
                    if lo is not None:
                        q = DB.BoundingBoxXYZ()
                        q.Min, q.Max = DB.XYZ(lo[0] - 1, lo[1] - 1, lo[2] - 1), DB.XYZ(hi[0] + 1, hi[1] + 1, hi[2] + 1)
                        v.SetSectionBox(q)
            except Exception as ex:
                bad.append("{}：{}".format(w.Name, ex))
    msg = "新建 {} 个、更新 {} 个三维视图。".format(made, upd)
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
