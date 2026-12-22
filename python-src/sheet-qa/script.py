# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图纸签发前\n检查"
__author__ = "tianheluo"
__doc__ = ("交图前把全部图纸查一遍：空图纸、缺图框、图框信息没填、视图超出图框或互相压住。\n"
           "还查默认图名、「副本」视图名、没套样板的视图、裁剪框没关、图号断号。\n"
           "只读，不改模型；双击问题直接打开那张图，清单可导出 Excel。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def overlap(a, b, tol):
    """两个矩形 (x0, y0, x1, y1) 重叠的宽、高都超过 tol 才算压住。返回 (宽, 高) 或 None。"""
    w = min(a[2], b[2]) - max(a[0], b[0])
    h = min(a[3], b[3]) - max(a[1], b[1])
    return (w, h) if w > tol and h > tol else None


def outside(a, frame, tol):
    """矩形 a 超出 frame 的最大距离（毫米）；没超出返回 0。"""
    d = max(frame[0] - a[0], frame[1] - a[1], a[2] - frame[2], a[3] - frame[3])
    return d if d > tol else 0.0


def number_gaps(nums):
    """图号断号：前缀相同、最后一段数字不连续的。返回 [(前一个, 后一个, 缺几张)]。"""
    by = {}
    for n in nums:
        m = _re.search(r"^(.*?)(\d+)(\D*)$", n)
        if m:
            by.setdefault((m.group(1), m.group(3), len(m.group(2)) if m.group(2).startswith("0") else 0), []).append((int(m.group(2)), n))
    out = []
    for v in by.values():
        v.sort()
        for a, b in zip(v, v[1:]):
            if 1 < b[0] - a[0] <= 20:
                out.append((a[1], b[1], b[0] - a[0] - 1))
    return sorted(out)


_DEFAULT = ("未命名", "unnamed", "新图纸", "new sheet")


def is_default_name(s):
    s = (s or "").strip().lower()
    return not s or s in _DEFAULT


def is_copy_name(s):
    return bool(_re.search(r"副本|\bcopy\b", s or "", _re.I))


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

TITLE = "图纸签发前检查"


def box(o):
    return (o.MinimumPoint.X * RK_FT, o.MinimumPoint.Y * RK_FT, o.MaximumPoint.X * RK_FT, o.MaximumPoint.Y * RK_FT)


def bb_box(bb):
    return (bb.Min.X * RK_FT, bb.Min.Y * RK_FT, bb.Max.X * RK_FT, bb.Max.Y * RK_FT)


def scan(doc, sheets, need):
    out = []      # (级别, 图纸, 问题, 说明)
    blocks = {}
    for t in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType():
        blocks.setdefault(thl_eid(t.OwnerViewId), []).append(t)
    with forms.ProgressBar(title="正在检查 {value}/{max_value}…", cancellable=True) as pb:
        for i, s in enumerate(sheets):
            if pb.cancelled:
                break
            pb.update_progress(i, len(sheets))
            add = lambda lv, what, why="": out.append((lv, s, what, why))
            tb = blocks.get(thl_eid(s.Id), [])
            if not tb:
                add("错误", "没有图框")
            elif len(tb) > 1:
                add("提醒", "有 %d 个图框" % len(tb))
            if is_default_name(s.Name):
                add("错误", "图名没改", s.Name)
            for n in need:
                p = s.LookupParameter(n)
                if p is None and tb:
                    p = rk_look(tb[0], n)
                if p is not None and not rk_pstr(p).strip():
                    add("错误", "图框信息没填", n)
            frame = bb_box(tb[0].get_BoundingBox(s)) if tb and tb[0].get_BoundingBox(s) is not None else None
            items = []
            for vid in s.GetAllViewports():
                vp = doc.GetElement(vid)
                v = doc.GetElement(vp.ViewId)
                items.append((v.Name, box(vp.GetBoxOutline()), v))
            sch = []
            for t in DB.FilteredElementCollector(doc, s.Id).OfClass(DB.ScheduleSheetInstance):
                if not t.IsTitleblockRevisionSchedule and t.get_BoundingBox(s) is not None:
                    sch.append((rk_name(doc.GetElement(t.ScheduleId)), bb_box(t.get_BoundingBox(s)), None))
            if not items and not sch:
                add("错误", "空图纸", "图上没有视图和明细表")
            allit = items + sch
            for a, (n, r, v) in enumerate(allit):
                if frame:
                    d = outside(r, frame, 1.0)
                    if d:
                        add("错误", "超出图框", "%s，超出 %.0f mm" % (n, d))
                for m, q, _ in allit[a + 1:]:
                    o = overlap(r, q, 5.0)
                    if o:
                        add("提醒", "视图互相压住", "%s 和 %s，重叠约 %.0f × %.0f mm（按外框算）" % (n, m, o[0], o[1]))
                if v is None:
                    continue
                if is_copy_name(n):
                    add("提醒", "视图名带「副本」", n)
                if v.ViewType not in (DB.ViewType.Legend, DB.ViewType.DraftingView):
                    if v.ViewTemplateId == DB.ElementId.InvalidElementId:
                        add("提醒", "视图没套样板", n)
                    if v.CropBoxActive and v.CropBoxVisible:
                        add("提醒", "裁剪框会被打印", n)
                    if v.IsTemporaryHideIsolateActive() if hasattr(v, "IsTemporaryHideIsolateActive") else False:
                        add("错误", "视图还在临时隐藏/隔离状态", n)
    for a, b, k in number_gaps([s.SheetNumber for s in sheets]):
        s = [x for x in sheets if x.SheetNumber == b][0]
        out.append(("提醒", s, "图号断号", "%s 和 %s 之间缺 %d 张" % (a, b, k)))
    return out


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sheets = [] if doc.IsFamilyDocument else rk_sheets(doc)
    if not sheets:
        forms.alert("这个文件里没有图纸。", title=TITLE)
        return
    pick = rk_pick(sheets, rk_vlabel, "勾选要检查的图纸（全选可一次查完）", multi=True)
    if not pick:
        return
    names = [n for n in rk_pnames(pick, kind="inst", texts=True) if n not in ("图纸编号", "图纸名称", "Sheet Number", "Sheet Name")]
    last = rk_load("sheet-qa", {}).get("need", [])
    keep = [n for n in last if n in names]
    use_last = bool(keep) and rk_yes("图框信息必填项沿用上次的吗？\n%s\n选「否」重新挑。" % "、".join(keep), TITLE)
    need = keep if use_last else (forms.SelectFromList.show(names, title="哪些图框信息必须填（可以不选）", button_name="下一步", multiselect=True) or [])
    rk_save("sheet-qa", {"need": need})
    res = scan(doc, pick, need)
    if not res:
        forms.alert("查了 %d 张图纸，没有发现问题。" % len(pick), title=TITLE)
        return
    res.sort(key=lambda t: (t[0] != "错误", natural_key(t[1].SheetNumber)))
    rows = [([lv, s.SheetNumber, s.Name, what, why], s) for lv, s, what, why in res]
    while True:
        act, sel = rk_table(TITLE, "查了 %d 张图纸，错误 %d 条、提醒 %d 条。双击一行打开那张图纸。" % (
            len(pick), sum(1 for r in res if r[0] == "错误"), sum(1 for r in res if r[0] != "错误")),
            [("级别", 60), ("图号", 100), ("图名", 220), ("问题", 160), ("说明", 400)], rows, ["打开图纸", "导出 Excel"])
        if act == "打开图纸" and sel:
            uidoc.ActiveView = sel[0]
            return
        if act != "导出 Excel":
            return
        path = forms.save_file(file_ext="xlsx", default_name="图纸检查清单.xlsx", title="保存到")
        if path:
            xlsx_write(path, [("检查清单", [["级别", "图号", "图名", "问题", "说明"]] + [r for r, _ in rows], {"widths": [8, 14, 30, 22, 60]})])
            forms.alert("已导出：\n%s" % path, title=TITLE)


if __name__ == "__main__":
    main()
