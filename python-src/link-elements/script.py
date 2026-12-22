# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "链接构件\n工具"
__author__ = "tianheluo"
__doc__ = ("点链接里的构件就能看它的 ID、参数和所在文件；也能按类别把链接里的构件原位复制到本模型。\n"
           "一键隐藏或显示全部链接；链接清单（路径、状态、坐标）导出 Excel。\n"
           "还能直接打开链接的 rvt 去改，改完回来重载就行。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def short_path(p, keep=60):
    """太长的路径中间省略。"""
    return p if len(p) <= keep else p[:keep // 3] + "…" + p[-(keep - keep // 3 - 1):]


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
from Autodesk.Revit.UI.Selection import ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "链接构件工具"


def links(doc):
    return sorted([l for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance)], key=lambda l: natural_key(l.Name))


def loaded(doc):
    ls = [l for l in links(doc) if l.GetLinkDocument() is not None]
    if not ls:
        forms.alert("没有已载入的 Revit 链接。", title=TITLE)
    return ls


def do_info():
    doc, uidoc = revit.doc, revit.uidoc
    try:
        r = uidoc.Selection.PickObject(ObjectType.LinkedElement, "点链接里的构件")
    except OperationCanceledException:
        return
    d = doc.GetElement(r.ElementId).GetLinkDocument()
    e = d.GetElement(r.LinkedElementId)
    rows = [(["ID", "%s" % thl_eid(e.Id)], None), (["所在文件", d.Title], None), (["类别", rk_cat(e)], None), (["族与类型", rk_type_name(e)], None), (["标高", rk_name(rk_level(e))], None)]
    for src, x in (("实例", e), ("类型", rk_type(e))):
        if x is not None:
            rows += sorted([(["%s：%s" % (src, p.Definition.Name), rk_pstr(p)], None) for p in x.Parameters if p.HasValue and rk_pstr(p)], key=lambda t: t[0][0])
    act, _ = rk_table(TITLE, "%s：%s" % (rk_cat(e), rk_type_name(e)), [("项目", 280), ("值", 420)], rows, ["复制 ID", "复制全部"], size=(760, 600))
    if act:
        WF.Clipboard.SetText("%s" % thl_eid(e.Id) if act == "复制 ID" else "\r\n".join("%s\t%s" % tuple(c) for c, _ in rows))


def copy(doc, l, ids):
    d = l.GetLinkDocument()
    try:
        with RkTx(doc, "从链接复制"):
            n = DB.ElementTransformUtils.CopyElements(d, ids, doc, l.GetTotalTransform(), DB.CopyPasteOptions())
        return n.Count, []
    except Exception:      # 整批不行就逐个来
        es = [d.GetElement(i) for i in ids]

        def go(e):
            DB.ElementTransformUtils.CopyElements(d, rk_ids([e]), doc, l.GetTotalTransform(), DB.CopyPasteOptions())
        done, bad = rk_each(doc, "从链接复制", es, go, lambda e: "%s %s" % (rk_cat(e), thl_eid(e.Id)))
        return len(done), bad


def do_copy_pick():
    doc = revit.doc
    try:
        rs = list(revit.uidoc.Selection.PickObjects(ObjectType.LinkedElement, "点选或框选链接里的构件，点左上角「完成」"))
    except OperationCanceledException:
        return
    by = {}
    for r in rs:
        by.setdefault(thl_eid(r.ElementId), []).append(r.LinkedElementId)
    n, bad = 0, []
    for k, ids in by.items():
        l = doc.GetElement(thl_make_eid(k))
        a, b = copy(doc, l, rk_ids([l.GetLinkDocument().GetElement(i) for i in ids]))
        n, bad = n + a, bad + b
    if rs:
        rk_report(TITLE, "复制了 %d 个构件到本模型。" % n, bad, "Ctrl+Z 可撤销。")


def do_copy_cat():
    doc = revit.doc
    ls = loaded(doc)
    l = None if not ls else ls[0] if len(ls) == 1 else rk_pick(ls, lambda x: x.Name, "从哪个链接复制")
    if l is None:
        return
    by = {}
    for e in list(rk_elems(l.GetLinkDocument())) + list(DB.FilteredElementCollector(l.GetLinkDocument()).OfCategory(DB.BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType()):
        if e.Category is not None and not e.ViewSpecific:
            by.setdefault(e.Category.Name, {})[thl_eid(e.Id)] = e
    pick = rk_pick(sorted(by), lambda c: "%s（%d）" % (c, len(by[c])), "勾选要复制的类别", "复制", multi=True)
    if not pick:
        return
    es = [e for c in pick for e in by[c].values()]
    if len(es) > 2000 and not rk_yes("要复制 %d 个构件，会比较久。继续吗？" % len(es), TITLE):
        return
    n, bad = copy(doc, l, rk_ids(es))
    rk_report(TITLE, "复制了 %d 个构件到本模型。" % n, bad, "Ctrl+Z 可撤销。")


def do_vis():
    doc = revit.doc
    v = doc.ActiveView
    c = [("Revit 链接", DB.BuiltInCategory.OST_RvtLinks)]
    ls = links(doc)
    cad = [i for i in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance) if i.IsLinked and (not i.ViewSpecific or i.OwnerViewId == v.Id)]
    items = [(l.Name, l) for l in ls] + [("CAD：%s" % (rk_type_name(i)), i) for i in cad]
    if not items:
        forms.alert("没有链接。", title=TITLE)
        return
    rows = [([n, "隐藏着" if e.IsHidden(v) else ""], e) for n, e in items]
    act, pick = rk_table(TITLE, "当前视图：%s" % rk_vlabel(v), [("链接", 480), ("状态", 80)], rows, ["隐藏勾选的", "显示勾选的", "只留勾选的"], size=(640, 480))
    if not act or not pick:
        return
    on = set(thl_eid(e.Id) for e in pick)
    if act == "显示勾选的":
        hide, show = [], pick
    elif act == "隐藏勾选的":
        hide, show = pick, []
    else:
        hide, show = [e for _, e in items if thl_eid(e.Id) not in on], pick
    hide = [e for e in hide if not e.IsHidden(v) and e.CanBeHidden(v)]
    show = [e for e in show if e.IsHidden(v)]
    with RkTx(doc, "链接显隐"):
        if hide:
            v.HideElements(rk_ids(hide))
        if show:
            v.UnhideElements(rk_ids(show))


def ref_path(doc, t):
    r = t.GetExternalFileReference() if t.IsExternalFileReference() else None
    return DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(r.GetAbsolutePath()) if r is not None else ""


def do_list():
    doc = revit.doc
    rows = []
    for l in links(doc):
        t = doc.GetElement(l.GetTypeId())
        o = l.GetTotalTransform().Origin
        p = ref_path(doc, t)
        d = l.GetLinkDocument()
        rows.append(["Revit", l.Name, "已载入" if d is not None else "没有载入", "是" if l.Pinned else "否", "%.0f, %.0f, %.0f" % (o.X * RK_FT, o.Y * RK_FT, o.Z * RK_FT), len(rk_elems(d)) if d is not None else "", p, "" if not p or "://" in p or os.path.exists(p) else "找不到文件"])
    seen = set()
    for i in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance):
        t = doc.GetElement(i.GetTypeId())
        if i.IsLinked and t is not None and thl_eid(t.Id) not in seen:
            seen.add(thl_eid(t.Id))
            p = ref_path(doc, t)
            rows.append(["CAD", rk_name(t), "", "是" if i.Pinned else "否", "", "", p, "" if not p or "://" in p or os.path.exists(p) else "找不到文件"])
    if not rows:
        forms.alert("没有链接。", title=TITLE)
        return
    head = ["种类", "链接", "状态", "锁定", "原点偏移 mm", "构件数", "路径", "问题"]
    act, _ = rk_table(TITLE, "共 %d 个链接。" % len(rows), list(zip(head, [50, 220, 70, 45, 140, 60, 320, 80])), [([("%s" % c) if i != 6 else short_path(c) for i, c in enumerate(r)], r) for r in rows], ["导出 Excel"], size=(1040, 520))
    if act:
        path = forms.save_file(file_ext="xlsx", default_name="链接清单_%s.xlsx" % rk_safe_file(doc.Title), title="保存到")
        if path:
            xlsx_write(path, [("链接", [head] + rows, {"widths": [8, 40, 10, 8, 26, 10, 80, 14]})])
            forms.alert("已导出：\n%s" % path, title=TITLE)


def do_open():
    doc = revit.doc
    ls = loaded(doc)
    l = None if not ls else ls[0] if len(ls) == 1 else rk_pick(ls, lambda x: x.Name, "打开哪个链接去改")
    if l is None:
        return
    t = doc.GetElement(l.GetTypeId())
    p = ref_path(doc, t)
    if not p or not os.path.exists(p):
        forms.alert("找不到链接的文件（云端模型请从主页打开）：\n%s" % p, title=TITLE)
        return
    if not rk_yes("会先卸载链接，再打开：\n%s\n\n改完保存、关闭后，回到主模型用「管理链接 → 重新载入」（或「链接批量载入管理」插件）。\n如果这是中心文件，请改为自己建本地文件再改。继续吗？" % p, TITLE):
        return
    t.Unload(None)
    revit.uidoc.Application.OpenAndActivateDocument(p)


def main():
    rk_menu(TITLE, [("看链接构件的 ID 和参数", do_info), ("点选链接构件，原位复制过来", do_copy_pick), ("按类别从链接复制（含范围框）", do_copy_cat), ("当前视图里显示 / 隐藏链接", do_vis), ("链接清单，导出 Excel", do_list), ("打开链接文件去修改", do_open)])


if __name__ == "__main__":
    main()
