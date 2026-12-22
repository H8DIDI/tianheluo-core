# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "点选编号"
__author__ = "tianheluo"
__doc__ = ("点一个编一个：按点的顺序给门窗、车位、柱、房间、灯具等任何构件写编号。\n"
           "也可以点一条线，按沿线先后给选中的构件一次编完；门可以按所在房间编成「101A、101B」。\n"
           "前后缀、起始号、步长、补零都能设；重号会提醒。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def code(pre, n, width, suf):
    return "%s%s%s" % (pre, ("%0" + str(width) + "d") % n if width else "%d" % n, suf)


def letter(i):
    """0→A，25→Z，26→AA"""
    s = ""
    i += 1
    while i:
        i, r = divmod(i - 1, 26)
        s = chr(65 + r) + s
    return s


def start_of(s):
    """「A-005」→ 前缀 A-、起始 5、位数 3、后缀 ''。没有数字返回 None。"""
    m = _re.search(r"(\d+)(\D*)$", s)
    if not m:
        return None
    d = m.group(1)
    return s[:m.start()], int(d), len(d) if d.startswith("0") else 0, m.group(2)


def along(pts, line):
    """pts: [(键, x, y)]，line: [(x, y)] 折线。按投影到线上的里程排序。"""
    out = []
    for k, x, y in pts:
        best, s0 = None, 0.0
        for (ax, ay), (bx, by) in zip(line, line[1:]):
            dx, dy = bx - ax, by - ay
            l2 = dx * dx + dy * dy
            if l2 < 1e-12:
                continue
            t = max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / l2))
            d = (ax + t * dx - x) ** 2 + (ay + t * dy - y) ** 2
            l = l2 ** 0.5
            if best is None or d < best[0] - 1e-12:
                best = (d, s0 + t * l)
            s0 += l
        out.append((best[1], best[0], k))
    return [k for _, _, k in sorted(out, key=lambda t: t[:2])]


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
from Autodesk.Revit.UI.Selection import ISelectionFilter, ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "点选编号"


class Flt(ISelectionFilter):
    def __init__(self, fn):
        self.fn = fn

    def AllowElement(self, e):
        return self.fn(e)

    def AllowReference(self, r, p):
        return False


def ask(names, extra=()):
    s = rk_load("pick-number", {})
    r = rk_form(TITLE, "起始编号里最后一段数字会递增，补零位数照着写，例如 A-001、B1-车位05。",
                [("p", "写到哪个参数", "combo", s.get("p", "标记"), names), ("s", "起始编号", "text", s.get("s", "1")), ("d", "步长", "text", "1")] + list(extra), ok="开始")
    if not r:
        return None
    st, d = start_of(r["s"].strip()), rk_num(r["d"], "步长")
    if st is None:
        forms.alert("起始编号里要有数字。", title=TITLE)
        return None
    if d is None:
        return None
    s.update(r)
    rk_save("pick-number", s)
    return r["p"], st, int(d)


def used_by(doc, cid, name):
    """这个类别里已经用掉的编号 → 构件 ID"""
    out = {}
    for e in DB.FilteredElementCollector(doc).OfCategoryId(cid).WhereElementIsNotElementType():
        v = rk_pstr(e.LookupParameter(name))
        if v:
            out[v] = thl_eid(e.Id)
    return out


def do_pick():
    doc, uidoc = revit.doc, revit.uidoc
    try:
        first = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, "点第一个要编号的构件（之后只能点同类别的）"))
    except OperationCanceledException:
        return
    if first is None or first.Category is None:
        return
    names = rk_pnames([first], True, "inst")
    got = ask(names) if names else None
    if not got:
        return
    name, (pre, n, w, suf), step = got
    cid = first.Category.Id
    used = used_by(doc, cid, name)
    e, k, dup, seen = first, 0, [], set()
    flt = Flt(lambda x: x.Category is not None and x.Category.Id == cid)
    while True:
        if e is not None and thl_eid(e.Id) not in seen:
            s = code(pre, n, w, suf)
            with RkTx(doc, "编号 %s" % s):
                why = rk_pset(e.LookupParameter(name), s)
            if why:
                forms.alert("写不进去：%s" % why, title=TITLE)
            else:
                if used.get(s, thl_eid(e.Id)) != thl_eid(e.Id):
                    dup.append(s)
                seen.add(thl_eid(e.Id))
                k += 1
                n += step
            uidoc.RefreshActiveView()
        try:
            e = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, flt, "下一个编 %s，点构件（Esc 结束）" % code(pre, n, w, suf)))
        except OperationCanceledException:
            break
    dup = [d for d in dup if len([1 for v in DB.FilteredElementCollector(doc).OfCategoryId(cid).WhereElementIsNotElementType() if rk_pstr(v.LookupParameter(name)) == d]) > 1]
    if dup:
        rk_report(TITLE, "编了 %d 个。" % k, ["%s 和别的构件重号" % d for d in dup], "每编一个是一步，Ctrl+Z 可逐个撤销。")


def pos(e):
    l = e.Location
    if isinstance(l, DB.LocationPoint):
        return l.Point.X, l.Point.Y
    if isinstance(l, DB.LocationCurve):
        p = l.Curve.Evaluate(0.5, True)
        return p.X, p.Y
    bb = e.get_BoundingBox(None)
    return None if bb is None else ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2)


def do_line():
    doc, uidoc = revit.doc, revit.uidoc
    es = [e for e in rk_sel(uidoc) if e.Category is not None and pos(e)]
    if not es:
        forms.alert("请先选中要编号的构件，再运行这一项，然后点路径线。", title=TITLE)
        return
    try:
        x = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, "点路径线（模型线、详图线等；从靠近起点的一头开始编）"))
        q = uidoc.Selection.PickPoint("在起点那一头点一下")
    except OperationCanceledException:
        return
    c = getattr(x.Location, "Curve", None) or getattr(x, "GeometryCurve", None) or getattr(x, "Curve", None)
    if c is None:
        forms.alert("点到的不是线。", title=TITLE)
        return
    ln = [(p.X, p.Y) for p in c.Tessellate()]
    if (ln[0][0] - q.X) ** 2 + (ln[0][1] - q.Y) ** 2 > (ln[-1][0] - q.X) ** 2 + (ln[-1][1] - q.Y) ** 2:
        ln.reverse()
    got = ask(rk_pnames(es, True, "inst"))
    if not got:
        return
    name, (pre, n, w, suf), step = got
    by = dict((thl_eid(e.Id), e) for e in es)
    order = along([(k,) + pos(e) for k, e in by.items()], ln)
    write(doc, name, [(by[k], code(pre, n + i * step, w, suf)) for i, k in enumerate(order)])


def write(doc, name, jobs):
    if not ui_preview(TITLE, "将编号 %d 个。" % len(jobs), [("构件", 300), ("ID", 90), ("原编号", 130), ("新编号", 130)], [[rk_type_name(e), "%s" % thl_eid(e.Id), rk_pstr(e.LookupParameter(name)), s] for e, s in jobs], ok_text="写入"):
        return
    new = set(s for _, s in jobs)
    ids = set(thl_eid(e.Id) for e, _ in jobs)
    dup = [s for s, i in used_by(doc, jobs[0][0].Category.Id, name).items() if s in new and i not in ids]
    done, bad = rk_each(doc, TITLE, jobs, lambda j: rk_pset(j[0].LookupParameter(name), j[1]), lambda j: "%s" % thl_eid(j[0].Id))
    rk_report(TITLE, "编了 %d 个。" % len(done), bad + ["%s 和没选中的构件重号" % s for s in dup], "Ctrl+Z 可撤销。")


def do_doors():
    """门按房间编号：房间号 + 字母。优先取「到房间」，没有取「从房间」。"""
    doc, uidoc = revit.doc, revit.uidoc
    w = forms.CommandSwitchWindow.show(["门", "窗"], message="给什么按房间编号")
    if not w:
        return
    bic = DB.BuiltInCategory.OST_Doors if w == "门" else DB.BuiltInCategory.OST_Windows
    pool = [e for e in rk_sel(uidoc) if e.Category is not None and thl_bic(e.Category) == bic]
    if not pool:
        pool = list(DB.FilteredElementCollector(doc, doc.ActiveView.Id).OfCategory(bic).OfClass(DB.FamilyInstance))
    if not pool:
        forms.alert("当前视图里没有%s。" % w, title=TITLE)
        return
    ph = doc.ActiveView.get_Parameter(DB.BuiltInParameter.VIEW_PHASE)
    ph = doc.GetElement(ph.AsElementId()) if ph is not None else list(doc.Phases)[-1]
    by, none = {}, 0
    for e in pool:
        r = e.get_ToRoom(ph) or e.get_FromRoom(ph)
        if r is None:
            none += 1
            continue
        by.setdefault(r.Number, []).append(e)
    names = rk_pnames(pool, True, "inst")
    r = rk_form(TITLE, "%d 个%s找到了房间%s。" % (len(pool) - none, w, "，%d 个两边都没有房间，跳过" % none if none else ""),
                [("p", "写到哪个参数", "combo", "标记", names), ("sep", "房间号和字母之间", "text", ""), ("one", "一个房间只有一个时也加字母", "check", False)], ok="预览")
    if not r or not by:
        return
    jobs = []
    for num in sorted(by, key=natural_key):
        xs = sorted(by[num], key=lambda e: (round(-pos(e)[1], 1), pos(e)[0]))
        for i, e in enumerate(xs):
            jobs.append((e, num + (r["sep"] + letter(i) if len(xs) > 1 or r["one"] else "")))
    write(doc, r["p"], jobs)


def main():
    rk_menu(TITLE, [("点一个编一个", do_pick), ("沿一条线给选中的构件编号", do_line), ("门窗按所在房间编号（101A、101B）", do_doors)])


if __name__ == "__main__":
    main()
