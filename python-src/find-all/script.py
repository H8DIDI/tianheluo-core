# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "全模型搜索"
__author__ = "tianheluo"
__doc__ = ("一个框搜遍整个项目：构件的编号、标记、注释等任意参数，房间、视图、图纸、族类型、图上文字。\n"
           "也能连链接模型一起搜。双击就跳过去：构件框进三维，视图图纸直接打开。\n"
           "多个词用空格隔开，同时满足才算。只读。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def match(texts, words):
    """所有词都要在这些文字里出现（可以分散在不同参数里）。返回命中的那条文字，没命中返回 None。"""
    low = [t.lower() for t in texts]
    first = None
    for w in words:
        hit = [i for i, t in enumerate(low) if w in t]
        if not hit:
            return None
        if first is None:
            first = hit[0]
    return texts[first] if first is not None else None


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
TITLE = "全模型搜索"


def texts_of(e, deep):
    """[(显示用文字)]：类别、名字、ID，deep 时加全部有值的参数。"""
    out = ["%s" % rk_cat(e), rk_type_name(e), "ID %s" % thl_eid(e.Id)]
    if isinstance(e, DB.TextNote):
        out.append(e.Text.replace("\r", " "))
    if isinstance(e, DB.ViewSheet):
        out.append("%s %s" % (e.SheetNumber, e.Name))
    elif isinstance(e, DB.View):
        out.append(e.Name)
    if deep:
        for p in e.Parameters:
            if p.StorageType == DB.StorageType.String and p.HasValue:
                s = p.AsString()
                if s:
                    out.append("%s = %s" % (p.Definition.Name, s))
    return out


def scan(doc, words, deep, link, pb):
    out, n = [], 0
    noise = (DB.ImportInstance,)
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        n += 1
        if n % 500 == 0:
            if pb.cancelled:
                return out
            pb.update_progress(n % 50000, 50000)
        c = e.Category
        view = isinstance(e, DB.View)
        if c is None and not view or isinstance(e, noise) or view and e.IsTemplate:
            continue
        if not view and c.CategoryType not in (DB.CategoryType.Model, DB.CategoryType.Annotation):
            continue
        t = match(texts_of(e, deep), words)
        if t is not None:
            kind = "视图图纸" if view else c.Name
            out.append(([kind, rk_vlabel(e) if view else rk_type_name(e), t, rk_name(rk_level(e)) if not view else "", link.Name if link is not None else "", "%s" % thl_eid(e.Id)], (e, link)))
            if len(out) >= 3000:
                return out
    return out


def main():
    doc, uidoc = revit.doc, revit.uidoc
    last = rk_load("find-all", {})
    r = rk_form(TITLE, "多个词用空格隔开，都出现才算找到。", [("q", "找什么", "text", last.get("q", "")), ("deep", "连构件的全部文字参数一起搜", "check", last.get("deep", True)), ("link", "连链接模型一起搜", "check", last.get("link", False))], ok="搜索")
    words = r["q"].lower().split() if r else []
    if not words:
        return
    rk_save("find-all", r)
    with forms.ProgressBar(title="正在搜索…", cancellable=True) as pb:
        rows = scan(doc, words, r["deep"], None, pb)
        if r["link"]:
            for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
                d = l.GetLinkDocument()
                if d is not None and len(rows) < 3000:
                    rows += scan(d, words, r["deep"], l, pb)
    if not rows:
        forms.alert("没有找到「%s」。" % r["q"], title=TITLE)
        return
    act, pick = rk_table(TITLE, "「%s」找到 %d 处%s。双击跳过去。" % (r["q"], len(rows), "（太多了，只列前 3000 处）" if len(rows) >= 3000 else ""),
                         [("种类", 100), ("名称", 280), ("命中内容", 320), ("标高", 80), ("链接", 120), ("ID", 80)], rows, ["跳过去", "选中勾选的"], size=(1060, 620))
    if not act or not pick:
        return
    if act == "选中勾选的":
        rk_select(uidoc, [e for e, l in pick if l is None])
        return
    e, l = pick[0]
    if l is None:
        if isinstance(e, DB.View):
            uidoc.ActiveView = e
        elif e.ViewSpecific and doc.GetElement(e.OwnerViewId) is not None:
            uidoc.ActiveView = doc.GetElement(e.OwnerViewId)
            rk_show(uidoc, [e])
        elif rk_box3d(uidoc, [e], 800) is None:
            rk_show(uidoc, [e])
        return
    bb = e.get_BoundingBox(None)
    if bb is None:
        forms.alert("它在链接模型里，而且没有三维位置（比如视图、图纸），不能跳过去。", title=TITLE)
        return
    t = l.GetTotalTransform()
    ps = [t.OfPoint(DB.XYZ(x, y, z)) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
    rk_box3d_at(uidoc, DB.XYZ(min(p.X for p in ps), min(p.Y for p in ps), min(p.Z for p in ps)), DB.XYZ(max(p.X for p in ps), max(p.Y for p in ps), max(p.Z for p in ps)), 800)


if __name__ == "__main__":
    main()
