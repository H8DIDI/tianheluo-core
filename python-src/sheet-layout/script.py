# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图纸布局\n对齐与复制"
__author__ = "tianheluo"
__doc__ = ("多张图纸的视图、图例、明细表对齐到同一位置，图纸连视图一起复制。\n"
           "对齐：以一张图为样板，其他图上的视口摆到同一位置（按图形位置或按视口中心）。\n"
           "还能把图例、明细表一次放到很多张图的相同位置，或一次撤掉；按位置重排视图的详图编号。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def match_viewports(base, target):
    """base / target: [(键, 视图类型, x, y)]。先按类型配对，同类型的按距离最近一对一。返回 [(base键, target键)]。"""
    out, used = [], set()
    pairs = []
    for b in base:
        for t in target:
            if b[1] == t[1]:
                pairs.append(((b[2] - t[2]) ** 2 + (b[3] - t[3]) ** 2, len(pairs), b[0], t[0]))
    pairs.sort()
    ub = set()
    for _, _, b, t in pairs:
        if b not in ub and t not in used:
            ub.add(b)
            used.add(t)
            out.append((b, t))
    return out


def next_number(num, used):
    """图号递增：最后一段数字 +1，保留补零；没有数字就加「-2」。避开 used。"""
    m = _re.search(r"(\d+)(\D*)$", num)
    if not m:
        i = 2
        while "%s-%d" % (num, i) in used:
            i += 1
        return "%s-%d" % (num, i)
    head, d, tail = num[:m.start()], m.group(1), m.group(2)
    n = int(d)
    while True:
        n += 1
        s = head + ("%0" + str(len(d)) + "d") % n + tail
        if s not in used:
            return s


def reading_order(items, tol):
    """items: [(键, x, y)]，y 向上。按「从上到下分行、行内从左到右」排；y 相差不超过 tol 算同一行。"""
    rest = sorted(items, key=lambda t: -t[2])
    out = []
    while rest:
        y = rest[0][2]
        row = [t for t in rest if y - t[2] <= tol]
        rest = [t for t in rest if y - t[2] > tol]
        out += [t[0] for t in sorted(row, key=lambda t: t[1])]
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
TITLE = "图纸布局对齐与复制"
PLANS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.EngineeringPlan, DB.ViewType.AreaPlan)


def doc_():
    return revit.doc


def viewports(sheet):
    return [sheet.Document.GetElement(i) for i in sheet.GetAllViewports()]


def schedules(sheet):
    out = []
    for s in DB.FilteredElementCollector(sheet.Document, sheet.Id).OfClass(DB.ScheduleSheetInstance):
        if not s.IsTitleblockRevisionSchedule:
            out.append(s)
    return out


def pick_base(msg):
    doc = doc_()
    sheets = rk_sheets(doc)
    v = doc.ActiveView
    if isinstance(v, DB.ViewSheet) and rk_yes("用当前打开的图纸「%s」做样板吗？选「否」从列表里挑。" % rk_vlabel(v), TITLE):
        return v
    return rk_pick(sheets, rk_vlabel, msg)


def pick_targets(base, msg):
    return rk_pick([s for s in rk_sheets(doc_()) if base is None or s.Id != base.Id], rk_vlabel, msg, multi=True)


def do_align():
    doc = doc_()
    base = pick_base("选样板图纸（别的图纸向它看齐）")
    if not base:
        return
    bv = viewports(base)
    if not bv:
        forms.alert("样板图纸上没有视图。", title=TITLE)
        return
    how = ["平面按图形对齐（同一根轴线落在同一处）", "都按视口中心对齐"]
    mode = forms.CommandSwitchWindow.show(how, message="怎么对齐？")
    if not mode:
        return
    tg = pick_targets(base, "勾选要对齐的图纸")
    if not tg:
        return

    def info(vps):
        out = []
        for i, p in enumerate(vps):
            c = p.GetBoxCenter()
            out.append((i, "%s" % doc.GetElement(p.ViewId).ViewType, c.X, c.Y))
        return out
    plan, rows, note = [], [], []
    for s in tg:
        tv = viewports(s)
        pairs = match_viewports(info(bv), info(tv))
        if len(pairs) < len(tv):
            note.append("%s：有 %d 个视图在样板图上没有对应的，不动" % (s.SheetNumber, len(tv) - len(pairs)))
        for b, t in pairs:
            pb, pt = bv[b], tv[t]
            vb, vt = doc.GetElement(pb.ViewId), doc.GetElement(pt.ViewId)
            by_model = mode == how[0] and vb.ViewType in PLANS and vb.Scale == vt.Scale
            if by_model:
                a, c = thl_vp_transform(pb, vb).Origin, thl_vp_transform(pt, vt).Origin
            else:
                a, c = pb.GetBoxCenter(), pt.GetBoxCenter()
            d = DB.XYZ(a.X - c.X, a.Y - c.Y, 0)
            mm = d.GetLength() * RK_FT
            rows.append([s.SheetNumber, vt.Name, vb.Name, "图形" if by_model else "视口中心", "%.1f" % mm])
            if mm > 0.05:
                plan.append((pt, pb, d))
    if not plan:
        forms.alert("都已经对齐，不需要移动。" + ("\n" + "\n".join(note[:10]) if note else ""), title=TITLE)
        return
    if not ui_preview(TITLE, "将移动 %d 个视口，向图纸「%s」对齐。只动视口位置，不改视图。\n%s" % (len(plan), rk_vlabel(base), "；".join(note[:3])),
                      [("图号", 90), ("视图", 260), ("对应样板上的", 260), ("按什么对齐", 90), ("移动 mm", 80)], rows, ok_text="对齐"):
        return

    def go(it):
        vp, ref, d = it
        vp.SetBoxCenter(vp.GetBoxCenter() + d)
        if hasattr(DB.Viewport, "LabelOffset"):      # 2022 起能连标题一起对齐
            vp.LabelOffset = ref.LabelOffset
    done, bad = rk_each(doc, TITLE, plan, go, lambda it: doc.GetElement(it[0].ViewId).Name)
    rk_report(TITLE, "已对齐 %d 个视口。" % len(done), bad + note, "Ctrl+Z 可撤销。")


def shared_items(sheet):
    """样板图上能放到别的图的东西：图例视口、明细表。"""
    doc = sheet.Document
    out = []
    for p in viewports(sheet):
        v = doc.GetElement(p.ViewId)
        if v.ViewType == DB.ViewType.Legend:
            out.append(("legend", v, p))
    for s in schedules(sheet):
        out.append(("schedule", doc.GetElement(s.ScheduleId), s))
    return out


def find_on(sheet, kind, view):
    if kind == "legend":
        hit = [p for p in viewports(sheet) if p.ViewId == view.Id]
    else:
        hit = [s for s in schedules(sheet) if s.ScheduleId == view.Id]
    return hit


def do_spread():
    doc = doc_()
    base = pick_base("选样板图纸（图例、明细表已经摆好的那张）")
    if not base:
        return
    items = shared_items(base)
    if not items:
        forms.alert("样板图纸上没有图例或明细表。", title=TITLE)
        return
    pick = rk_pick(items, lambda t: "%s：%s" % ("图例" if t[0] == "legend" else "明细表", t[1].Name), "勾选要放到其他图纸的内容", multi=True)
    if not pick:
        return
    tg = pick_targets(base, "勾选要放到哪些图纸")
    if not tg:
        return
    jobs, rows = [], []
    for s in tg:
        for kind, v, inst in pick:
            old = find_on(s, kind, v)
            jobs.append((s, kind, v, inst, old))
            rows.append([s.SheetNumber, v.Name, "已有，移到相同位置" if old else "新放"])
    if not ui_preview(TITLE, "将在 %d 张图纸上放置或对齐 %d 项内容，位置和样板图「%s」相同。" % (len(tg), len(pick), rk_vlabel(base)),
                      [("图号", 100), ("内容", 380), ("动作", 200)], rows, ok_text="放置"):
        return

    def go(it):
        s, kind, v, inst, old = it
        if kind == "legend":
            if old:
                old[0].SetBoxCenter(inst.GetBoxCenter())
                return
            p = DB.Viewport.Create(doc, s.Id, v.Id, inst.GetBoxCenter())
            if p.GetTypeId() != inst.GetTypeId():
                p.ChangeTypeId(inst.GetTypeId())
            doc.Regenerate()
            p.SetBoxCenter(inst.GetBoxCenter())
        elif old:
            old[0].Point = inst.Point
        else:
            DB.ScheduleSheetInstance.Create(doc, s.Id, v.Id, inst.Point)
    done, bad = rk_each(doc, "放置图例和明细表", jobs, go, lambda it: "%s %s" % (it[0].SheetNumber, it[2].Name))
    rk_report(TITLE, "已处理 %d 处。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_remove():
    doc = doc_()
    use = {}
    for s in rk_sheets(doc):
        for kind, v, inst in shared_items(s):
            use.setdefault((kind, thl_eid(v.Id)), [v, []])[1].append((s, inst))
    if not use:
        forms.alert("图纸上没有图例或明细表。", title=TITLE)
        return
    k = rk_pick(sorted(use.values(), key=lambda t: natural_key(t[0].Name)), lambda t: "%s（在 %d 张图上）" % (t[0].Name, len(t[1])), "从图纸上撤掉哪一个")
    if not k:
        return
    pick = rk_pick(k[1], lambda t: rk_vlabel(t[0]), "勾选要从哪些图纸撤掉", multi=True)
    if not pick or not rk_yes("从 %d 张图纸上撤掉「%s」？图例和明细表本身不会删除。" % (len(pick), k[0].Name), TITLE):
        return
    done, bad = rk_each(doc, "撤掉图例或明细表", pick, lambda it: doc.Delete(it[1].Id) and None, lambda it: rk_vlabel(it[0]))
    rk_report(TITLE, "已从 %d 张图纸撤掉。" % len(done), bad, "Ctrl+Z 可撤销。")


SKIP_PARAMS = ("SHEET_NUMBER", "SHEET_NAME", "VIEW_NAME")


def clone(doc, s, num, name, opt, vnames):
    """复制一张图纸；opt: None 表示视图不带，其它是 ViewDuplicateOption。返回新图纸和说明。"""
    new = DB.ViewSheet.Create(doc, DB.ElementId.InvalidElementId)
    new.SheetNumber = num
    new.Name = name
    skip = set(getattr(DB.BuiltInParameter, n) for n in SKIP_PARAMS)
    for p in s.Parameters:
        if p.IsReadOnly or (isinstance(p.Definition, DB.InternalDefinition) and p.Definition.BuiltInParameter in skip):
            continue
        q = new.get_Parameter(p.Definition)
        if q is not None and not q.IsReadOnly and p.HasValue:
            try:
                rk_pcopy(p, q)
            except Exception:
                pass      # 个别系统参数不让写，不影响图纸
    taken = set()
    for p in viewports(s):
        taken.add(thl_eid(p.Id))
    own = []
    for e in DB.FilteredElementCollector(doc, s.Id).WhereElementIsNotElementType():
        if thl_eid(e.OwnerViewId) != thl_eid(s.Id) or e.Category is None or isinstance(e, (DB.Viewport, DB.ScheduleSheetInstance, DB.RevisionCloud)):
            continue
        if e.GroupId != DB.ElementId.InvalidElementId:
            continue
        own.append(e)
    if own:
        DB.ElementTransformUtils.CopyElements(s, rk_ids(own), new, DB.Transform.Identity, DB.CopyPasteOptions())
    for t in schedules(s):
        DB.ScheduleSheetInstance.Create(doc, new.Id, t.ScheduleId, t.Point)
    note = []
    for p in viewports(s):
        v = doc.GetElement(p.ViewId)
        if v.ViewType == DB.ViewType.Legend:
            vid = v.Id
        elif opt is None:
            continue
        else:
            if not v.CanViewBeDuplicated(opt):
                note.append("%s 不能这样复制" % v.Name)
                continue
            vid = v.Duplicate(opt)
            doc.GetElement(vid).Name = rk_free(v.Name + " " + num, vnames)
        q = DB.Viewport.Create(doc, new.Id, vid, p.GetBoxCenter())
        if q.GetTypeId() != p.GetTypeId():
            q.ChangeTypeId(p.GetTypeId())
        doc.Regenerate()
        q.SetBoxCenter(p.GetBoxCenter())
    return new, note


def do_clone():
    doc = doc_()
    src = pick_targets(None, "勾选要复制的图纸")
    if not src:
        return
    ways = ["视图连注释一起复制", "只复制视图，不带注释", "复制成从属视图", "不带视图（只复制图框、图例、明细表、说明文字）"]
    r = rk_form(TITLE, "图例和明细表直接复用；修订云线不复制。图号自动往后顺延，避开已有图号。",
                [("way", "图上的视图", "combo", ways[0], ways), ("n", "每张复制几份", "text", "1"), ("suffix", "新图名后缀", "text", "")], ok="复制")
    if not r:
        return
    n = rk_num(r["n"], "每张复制几份", 1, 50)
    if n is None:
        return
    opt = [DB.ViewDuplicateOption.WithDetailing, DB.ViewDuplicateOption.Duplicate, DB.ViewDuplicateOption.AsDependent, None][ways.index(r["way"])]
    used = set(v.SheetNumber for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSheet))
    jobs = []
    for s in src:
        num = s.SheetNumber
        for _ in range(int(n)):
            num = next_number(num, used)
            used.add(num)
            jobs.append((s, num, s.Name + r["suffix"]))
    if not ui_preview(TITLE, "将新建 %d 张图纸。" % len(jobs), [("原图纸", 320), ("新图号", 140), ("新图名", 320)],
                      [[rk_vlabel(s), a, b] for s, a, b in jobs], ok_text="复制"):
        return
    names, notes = rk_view_names(doc), []

    def go(it):
        new, note = clone(doc, it[0], it[1], it[2], opt, names)
        notes.extend("%s：%s" % (it[1], x) for x in note)
    done, bad = rk_each(doc, "复制图纸", jobs, go, lambda it: it[1])
    rk_report(TITLE, "已新建 %d 张图纸。" % len(done), bad + notes, "Ctrl+Z 可撤销。")


def do_number():
    doc = doc_()
    tg = pick_targets(None, "勾选要重排详图编号的图纸")
    if not tg:
        return
    r = rk_form(TITLE, "按视图在图纸上的位置，从上到下、从左到右重编详图编号（图例不编号）。",
                [("pre", "前缀", "text", ""), ("start", "起始号", "text", "1"), ("tol", "高差多少 mm 内算同一行", "text", "40")], ok="预览")
    if not r:
        return
    st, tol = rk_num(r["start"], "起始号", 0), rk_num(r["tol"], "同一行高差", 0)
    if st is None or tol is None:
        return
    plan, rows = [], []
    for s in tg:
        vps = [p for p in viewports(s) if doc.GetElement(p.ViewId).ViewType != DB.ViewType.Legend]
        pos = []
        for i, p in enumerate(vps):
            o = p.GetBoxOutline()
            pos.append((i, o.MinimumPoint.X * RK_FT, o.MaximumPoint.Y * RK_FT))
        chg = []
        for k, i in enumerate(reading_order(pos, tol)):
            q = vps[i].get_Parameter(DB.BuiltInParameter.VIEWPORT_DETAIL_NUMBER)
            new = "%s%d" % (r["pre"], int(st) + k)
            if q is not None and q.AsString() != new:
                rows.append([s.SheetNumber, doc.GetElement(vps[i].ViewId).Name, q.AsString(), new])
                chg.append((q, new))
        if chg:
            plan.append((s, chg))
    if not plan:
        forms.alert("编号已经是这个顺序。", title=TITLE)
        return
    if not ui_preview(TITLE, "将改 %d 个详图编号。" % len(rows), [("图号", 100), ("视图", 400), ("原编号", 100), ("新编号", 100)], rows, ok_text="写入"):
        return

    def go(it):
        for i, (q, new) in enumerate(it[1]):      # 同一张图里编号不能重复，先换成临时号
            q.Set("~thl%d" % i)
        for q, new in it[1]:
            if not q.Set(new):
                return "编号「%s」没写进去" % new
    done, bad = rk_each(doc, "重排详图编号", plan, go, lambda it: rk_vlabel(it[0]))
    rk_report(TITLE, "已重排 %d 张图纸。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.IsFamilyDocument or not rk_sheets(revit.doc):
        forms.alert("这个文件里没有图纸。", title=TITLE)
        return
    rk_menu(TITLE, [("多张图纸的视图对齐到同一位置", do_align), ("把图例、明细表放到多张图纸", do_spread), ("从多张图纸撤掉图例、明细表", do_remove),
                    ("图纸连视图一起复制", do_clone), ("按位置重排详图编号", do_number)])


if __name__ == "__main__":
    main()
