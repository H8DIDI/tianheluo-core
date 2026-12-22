# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "警告中心"
__author__ = "tianheluo"
__doc__ = ("把模型全部警告分类列出来：每类多少条、涉及哪些构件，搜得到、排得了序。\n"
           "双击就在局部三维里框出出错的构件；也能选中、隔离、导出 Excel 分派给各人。\n"
           "记住上次的数量，一眼看出这次多了还是少了。只读，不会替你改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def trend(now, old):
    """{类别: 数量} 和上次比较 → {类别: "+3" / "-2" / "新增" / ""}"""
    out = {}
    for k, n in now.items():
        o = old.get(k)
        out[k] = "" if o == n or not old else "新增" if o is None else "%+d" % (n - o)
    return out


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
import datetime

TITLE = "警告中心"


def who(doc, e):
    if not doc.IsWorkshared or e is None:
        return ""
    try:
        return DB.WorksharingUtils.GetWorksharingTooltipInfo(doc, e.Id).LastChangedBy or ""
    except Exception:
        return ""


def collect(doc):
    by = {}
    for w in doc.GetWarnings():
        ids = list(w.GetFailingElements()) + list(w.GetAdditionalElements())
        by.setdefault(w.GetDescriptionText().strip(), []).append((w, [e for e in (doc.GetElement(i) for i in ids) if e is not None]))
    return by


def detail(doc, uidoc, name, items):
    rows = []
    for w, es in items:
        lv = rk_name(rk_level(es[0])) if es else ""
        rows.append(([" / ".join(sorted(set(rk_type_name(e) for e in es)))[:120], lv, who(doc, es[0]) if es else "", "、".join("%s" % thl_eid(e.Id) for e in es[:6])], es))
    while True:
        act, pick = rk_table(TITLE, "%s\n共 %d 条，双击在局部三维里看。" % (name, len(items)), [("构件", 420), ("标高", 110), ("最后修改人", 110), ("ID", 260)], rows, ["三维里看", "选中", "在当前视图隔离"])
        if act is None:
            return False
        es = [e for x in pick for e in x]
        if not es:
            continue
        if act == "三维里看":
            if rk_box3d(uidoc, es, 800, "天河落 警告定位") is None:
                rk_show(uidoc, es)
        elif act == "选中":
            rk_select(uidoc, es)
        else:
            with RkTx(doc, "隔离警告构件"):
                doc.ActiveView.IsolateElementsTemporary(rk_ids(es))
        return True


def export(doc, by):
    path = forms.save_file(file_ext="xlsx", default_name="警告清单_%s_%s.xlsx" % (rk_safe_file(doc.Title), datetime.date.today().strftime("%Y%m%d")), title="保存到")
    if not path:
        return
    a = [["警告", "条数"]] + [[k, len(v)] for k, v in sorted(by.items(), key=lambda t: -len(t[1]))]
    b = [["警告", "构件", "标高", "工作集", "最后修改人", "ID", "分派给", "处理结果"]]
    ws = doc.GetWorksetTable() if doc.IsWorkshared else None
    for k, v in a[1:]:
        for w, es in by[k]:
            e = es[0] if es else None
            b.append([k, " / ".join(sorted(set(rk_type_name(x) for x in es))), rk_name(rk_level(e)) if e is not None else "", ws.GetWorkset(e.WorksetId).Name if ws is not None and e is not None else "",
                      who(doc, e), "、".join("%s" % thl_eid(x.Id) for x in es), "", ""])
    xlsx_write(path, [("汇总", a, {"widths": [90, 8]}), ("明细", b, {"widths": [60, 50, 14, 16, 14, 30, 12, 20]})])
    forms.alert("已导出：\n%s" % path, title=TITLE)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    by = collect(doc)
    if not by:
        forms.alert("这个模型没有警告。", title=TITLE)
        return
    now = dict((k, len(v)) for k, v in by.items())
    mem = rk_load("warn-center", {})
    key = doc.PathName or doc.Title
    old = mem.get(key, {})
    tr = trend(now, old.get("n", {}))
    mem[key] = {"n": now, "t": datetime.datetime.now().strftime("%Y-%m-%d %H:%M")}
    rk_save("warn-center", mem)
    tot, was = sum(now.values()), sum(old.get("n", {}).values())
    rows = [(["%d" % n, tr[k], k], k) for k, n in sorted(now.items(), key=lambda t: -t[1])]
    while True:
        act, pick = rk_table(TITLE, "共 %d 条警告、%d 类。%s\n双击一类看明细。" % (tot, len(now), "上次（%s）是 %d 条。" % (old["t"], was) if old else ""), [("条数", 60), ("比上次", 70), ("警告内容", 780)], rows, ["看明细", "导出 Excel"])
        if act is None:
            return
        if act == "导出 Excel":
            export(doc, by)
        elif pick and detail(doc, uidoc, pick[0], by[pick[0]]):
            return


if __name__ == "__main__":
    main()
