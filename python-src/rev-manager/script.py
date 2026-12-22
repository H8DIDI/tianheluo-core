# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "修订云线\n管理"
__author__ = "tianheluo"
__doc__ = ("图纸修订和修订云线集中管理：批量加减修订、导出修订矩阵、查找云线。\n"
           "可一次给很多张图纸加上或去掉某个修订，把「图纸 × 修订」导出成 Excel。\n"
           "云线清单能定位、改挂到别的修订、批量删除。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def matrix_rows(sheets, revs, has):
    """sheets: [(键, 图号, 图名)]；revs: [(键, 标题)]；has: {(图纸键, 修订键)}。返回 (表头, 行)，末列是修订次数。"""
    head = ["图号", "图名"] + [t for _, t in revs] + ["修订次数"]
    rows = []
    for k, no, nm in sheets:
        marks = ["●" if (k, r) in has else "" for r, _ in revs]
        rows.append([no, nm] + marks + [sum(1 for m in marks if m)])
    return head, rows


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

TITLE = "修订云线管理"


def revisions(doc):
    return [doc.GetElement(i) for i in DB.Revision.GetAllRevisionIds(doc)]


def rev_label(r):
    d = r.Description or "（没有说明）"
    return "%s. %s %s%s" % (r.SequenceNumber, r.RevisionDate or "", d, "（已发布）" if r.Issued else "")


def do_sheets(add):
    doc = revit.doc
    r = rk_pick(revisions(doc), rev_label, "选修订")
    if not r:
        return
    want = []
    for s in rk_sheets(doc):
        ex = [thl_eid(i) for i in s.GetAdditionalRevisionIds()]
        al = [thl_eid(i) for i in s.GetAllRevisionIds()]
        k = thl_eid(r.Id)
        if add and k not in al:
            want.append(s)
        elif not add and k in ex:
            want.append(s)
    if not want:
        forms.alert("所有图纸都已经有这个修订。" if add else "没有手动加上这个修订的图纸。\n由云线带出来的修订要删掉云线才会消失。", title=TITLE)
        return
    pick = rk_pick(want, rk_vlabel, "勾选要%s「%s」的图纸" % ("加上" if add else "去掉", rev_label(r)), multi=True)
    if not pick:
        return

    def go(s):
        ids = [i for i in s.GetAdditionalRevisionIds() if i != r.Id]
        if add:
            ids.append(r.Id)
        s.SetAdditionalRevisionIds(rk_ids(ids))
    done, bad = rk_each(doc, "图纸%s修订" % ("加" if add else "减"), pick, go, rk_vlabel)
    rk_report(TITLE, "已处理 %d 张图纸。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_matrix():
    doc = revit.doc
    revs = revisions(doc)
    sheets = rk_sheets(doc)
    has = set()
    for s in sheets:
        for i in s.GetAllRevisionIds():
            has.add((thl_eid(s.Id), thl_eid(i)))
    head, rows = matrix_rows([(thl_eid(s.Id), s.SheetNumber, s.Name) for s in sheets], [(thl_eid(r.Id), rev_label(r)) for r in revs], has)
    path = forms.save_file(file_ext="xlsx", default_name="图纸修订矩阵.xlsx", title="保存到")
    if not path:
        return
    rl = [["序号", "日期", "说明", "发布给", "发布者", "已发布"]] + [[r.SequenceNumber, r.RevisionDate, r.Description, r.IssuedTo, r.IssuedBy, "是" if r.Issued else ""] for r in revs]
    xlsx_write(path, [("图纸修订矩阵", [head] + rows, {"widths": [14, 36] + [16] * (len(revs) + 1)}), ("修订清单", rl, {"widths": [8, 14, 40, 16, 16, 8]})])
    forms.alert("已导出 %d 张图纸、%d 个修订：\n%s" % (len(sheets), len(revs), path), title=TITLE)


def do_clouds():
    doc, uidoc = revit.doc, revit.uidoc
    while True:
        rows = []
        for c in DB.FilteredElementCollector(doc).OfClass(DB.RevisionCloud):
            r, v = doc.GetElement(c.RevisionId), doc.GetElement(c.OwnerViewId)
            nos = []
            for i in c.GetSheetIds():
                s = doc.GetElement(i)
                if s is not None:
                    nos.append(s.SheetNumber)
            mk = c.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
            cm = c.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
            rows.append(([rev_label(r) if r else "", "、".join(sorted(nos, key=natural_key)), rk_vlabel(v) if v else "", rk_pstr(mk), rk_pstr(cm)], c))
        if not rows:
            forms.alert("模型里没有修订云线。", title=TITLE)
            return
        rows.sort(key=lambda t: natural_key(t[0][0] + t[0][1]))
        act, pick = rk_table(TITLE, "双击一行跳到那朵云线。改挂和删除按勾选的执行；已发布的修订 Revit 不让改。",
                             [("修订", 280), ("所在图纸", 150), ("画在哪个视图", 260), ("标记", 70), ("注释", 180)], rows, ["定位", "改挂到别的修订", "删除云线", "导出 Excel"])
        if act is None:
            return
        if act == "导出 Excel":
            path = forms.save_file(file_ext="xlsx", default_name="修订云线清单.xlsx", title="保存到")
            if path:
                xlsx_write(path, [("修订云线", [["修订", "所在图纸", "视图", "标记", "注释"]] + [r for r, _ in rows], {"widths": [40, 18, 36, 10, 30]})])
                forms.alert("已导出：\n%s" % path, title=TITLE)
            continue
        if not pick:
            forms.alert("先勾选云线。", title=TITLE)
            continue
        if act == "定位":
            uidoc.ActiveView = doc.GetElement(pick[0].OwnerViewId)
            rk_show(uidoc, pick[:1])
            return
        if act == "删除云线":
            if not rk_yes("删除 %d 朵修订云线？" % len(pick), TITLE):
                continue
            done, bad = rk_each(doc, "删除修订云线", pick, lambda c: doc.Delete(c.Id) and None, lambda c: "%s" % thl_eid(c.Id))
        else:
            r = rk_pick(revisions(doc), rev_label, "改挂到哪个修订")
            if not r:
                continue

            def go(c):
                c.RevisionId = r.Id
            done, bad = rk_each(doc, "云线改挂修订", pick, go, lambda c: "%s" % thl_eid(c.Id))
        rk_report(TITLE, "已处理 %d 朵云线。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_new():
    doc = revit.doc
    d = System.DateTime.Now.ToString("yyyy-MM-dd")
    r = rk_form(TITLE, "新建一个修订，可接着加到图纸上。", [("desc", "修订说明", "text", ""), ("date", "日期", "text", d), ("to", "发布给", "text", ""), ("by", "发布者", "text", "")], ok="新建")
    if not r or not r["desc"].strip():
        return
    with RkTx(doc, "新建修订"):
        v = DB.Revision.Create(doc)
        v.Description, v.RevisionDate, v.IssuedTo, v.IssuedBy = r["desc"], r["date"], r["to"], r["by"]
    if rk_yes("已新建修订「%s」。现在加到图纸上吗？" % r["desc"], TITLE):
        do_sheets(True)


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("给图纸批量加上修订", lambda: do_sheets(True)), ("给图纸批量去掉修订", lambda: do_sheets(False)), ("修订云线清单（定位、改挂、删除）", do_clouds),
                    ("导出图纸修订矩阵 Excel", do_matrix), ("新建修订", do_new)])


if __name__ == "__main__":
    main()
