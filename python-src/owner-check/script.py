# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件归属\n查询"
__author__ = "tianheluo"
__doc__ = ("协同模型里查构件是谁建的、最后谁改的、现在被谁占着、在哪个工作集。\n"
           "选中构件直接看；也能按人统计整个模型，双击选中某个人建的或占着的全部构件。\n"
           "被占用改不了的时候，马上知道该找谁。只读。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def tally(rows):
    """rows: [(创建人, 最后修改人, 占用人)] → [(人, 建的, 最后改的, 占着的)]，按最后改的多少排。"""
    by = {}
    for r in rows:
        for i, n in enumerate(r):
            if n:
                by.setdefault(n, [0, 0, 0])[i] += 1
    return [(n,) + tuple(v) for n, v in sorted(by.items(), key=lambda t: (-t[1][1], t[0]))]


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
# @include _shared/xlsx_lite.py

TITLE = "构件归属查询"


def tip(doc, e):
    i = DB.WorksharingUtils.GetWorksharingTooltipInfo(doc, e.Id)
    return i.Creator or "", i.LastChangedBy or "", i.Owner or ""


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if not doc.IsWorkshared:
        forms.alert("这个文件没有启用工作共享（不是协同文件），Revit 不记录谁建、谁改。", title=TITLE)
        return
    ws = doc.GetWorksetTable()
    es = rk_sel(uidoc)
    if es:
        st = {DB.ModelUpdatesStatus.CurrentWithCentral: "最新", DB.ModelUpdatesStatus.UpdatedInCentral: "中心里有新版", DB.ModelUpdatesStatus.DeletedInCentral: "已在中心删除", DB.ModelUpdatesStatus.NotYetInCentral: "还没同步到中心"}
        rows = []
        for e in es[:3000]:
            t = tip(doc, e)
            rows.append(([rk_type_name(e), t[0], t[1], t[2], ws.GetWorkset(e.WorksetId).Name, st.get(DB.WorksharingUtils.GetModelUpdatesStatus(doc, e.Id), ""), "%s" % thl_eid(e.Id)], e))
        act, pick = rk_table(TITLE, "选中的 %d 个构件。「占用人」有名字的，要请他同步并释放后才能改。" % len(es), [("构件", 300), ("谁建的", 110), ("最后谁改的", 110), ("占用人", 110), ("工作集", 140), ("和中心比", 110), ("ID", 80)], rows, ["定位", "导出 Excel"], size=(1040, 560))
        if act == "定位" and pick:
            rk_show(uidoc, pick)
        elif act == "导出 Excel":
            path = forms.save_file(file_ext="xlsx", default_name="构件归属.xlsx", title="保存到")
            if path:
                xlsx_write(path, [("构件归属", [["构件", "谁建的", "最后谁改的", "占用人", "工作集", "和中心比", "ID"]] + [r[0] for r in rows], {"widths": [44, 16, 16, 16, 20, 16, 12]})])
                forms.alert("已导出：\n%s" % path, title=TITLE)
        return
    allv = rk_elems(doc)
    info = []
    with forms.ProgressBar(title="正在统计 {value}/{max_value}…", cancellable=True) as pb:
        for i, e in enumerate(allv):
            if i % 200 == 0:
                if pb.cancelled:
                    return
                pb.update_progress(i, len(allv))
            info.append(tip(doc, e))
    ways = ["选中他建的", "选中他最后改的", "选中他占着的"]
    act, pick = rk_table(TITLE, "全模型 %d 个构件，按人统计。先勾选人，再点按钮选中对应构件。" % len(allv), [("人", 220), ("建的", 90), ("最后改的", 90), ("占着的", 90)], [(["%s" % c for c in r], r[0]) for r in tally(info)], ways, size=(760, 460))
    if act and pick:
        k = ways.index(act)
        hit = [e for e, t in zip(allv, info) if t[k] in pick]
        rk_select(uidoc, hit)
        forms.alert("已选中 %d 个构件。" % len(hit), title=TITLE)


if __name__ == "__main__":
    main()
