# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "明细表\n批量工具"
__author__ = "tianheluo"
__doc__ = ("明细表成批处理：一次导出很多张到 Excel、按楼层等参数值拆成多张、按类别批量新建。\n"
           "还能在所有明细表里搜一个值，找出它在哪张表的哪一行。\n"
           "拆分是复制原表再加过滤条件，原表不动。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def sheet_titles(names):
    """Excel 工作表名：去掉不允许的字符，31 字以内，不重名（不分大小写）。"""
    out, used = [], set()
    for n in names:
        for ch in "[]:*?/\\":
            n = n.replace(ch, "_")
        n = (n.strip("'") or "明细表")[:31]
        b, i = n, 2
        while n.lower() in used:
            t = "(%d)" % i
            n = b[:31 - len(t)] + t
            i += 1
        used.add(n.lower())
        out.append(n)
    return out


def widths(rows, lo=8, hi=50):
    """按内容估列宽：中文算 2 个字符。"""
    w = []
    for r in rows[:300]:
        for i, c in enumerate(r):
            n = sum(2 if ord(ch) > 255 else 1 for ch in "%s" % c) + 2
            if i >= len(w):
                w.append(lo)
            w[i] = min(hi, max(w[i], n))
    return w


def to_num(s):
    """纯数字文字转成数字，Excel 里能直接求和；编号类（0 开头、太长）保持文字。"""
    t = s.replace(",", "")
    try:
        v = float(t)
    except ValueError:
        return s
    if (len(t) > 1 and t[0] == "0" and t[1] != ".") or len(t) > 15 or not t or t.lower() in ("nan", "inf", "-inf"):
        return s
    return int(v) if v == int(v) and "." not in t else v


def find_rows(rows, word):
    word = word.lower()
    return [(i, [c for c in r if word in c.lower()][0]) for i, r in enumerate(rows) if any(word in c.lower() for c in r)]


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

TITLE = "明细表批量工具"


def schedules(doc):
    s = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule) if not v.IsTemplate and not v.IsTitleblockRevisionSchedule
         and not (hasattr(v, "IsInternalKeynoteSchedule") and v.IsInternalKeynoteSchedule)]
    return sorted(s, key=lambda v: natural_key(v.Name))


def read(v):
    """整张明细表的文字（标题区 + 正文）。"""
    td = v.GetTableData()
    out = []
    for sec in (DB.SectionType.Header, DB.SectionType.Body):
        d = td.GetSectionData(sec)
        if d is None:
            continue
        for r in range(d.FirstRowNumber, d.LastRowNumber + 1):
            row = []
            for c in range(d.FirstColumnNumber, d.LastColumnNumber + 1):
                try:
                    row.append(v.GetCellText(sec, r, c) or "")
                except Exception:
                    row.append("")
            out.append(row)
    return out


def do_export():
    doc = revit.doc
    pick = rk_pick(schedules(doc), lambda v: v.Name, "勾选要导出的明细表", multi=True)
    if not pick:
        return
    ways = ["放在一个 Excel 文件里，每张表一个工作表", "每张表一个 Excel 文件"]
    w = forms.CommandSwitchWindow.show(ways, message="怎么存")
    if not w:
        return
    dest = forms.save_file(file_ext="xlsx", default_name=rk_safe_file(doc.Title) + "_明细表.xlsx", title="保存到") if w == ways[0] else forms.pick_folder(title="保存到哪个文件夹")
    if not dest:
        return
    data = []
    with forms.ProgressBar(title="正在读取 {value}/{max_value}…", cancellable=True) as pb:
        for i, v in enumerate(pick):
            if pb.cancelled:
                return
            pb.update_progress(i, len(pick))
            data.append([[to_num(c) for c in r] for r in read(v)])
    if w == ways[0]:
        ts = sheet_titles([v.Name for v in pick])
        xlsx_write(dest, [(t, rows, {"widths": widths(rows), "title_rows": 1, "header_rows": 1}) for t, rows in zip(ts, data)])
        forms.alert("已导出 %d 张明细表：\n%s" % (len(pick), dest), title=TITLE)
        return
    used, skip = set(), 0
    for v, rows in zip(pick, data):
        p = os.path.join(dest, rk_free(rk_safe_file(v.Name), used) + ".xlsx")
        if os.path.exists(p) and not rk_yes("已经有这个文件，覆盖吗？\n%s" % p, TITLE):
            skip += 1
            continue
        xlsx_write(p, [(sheet_titles([v.Name])[0], rows, {"widths": widths(rows), "title_rows": 1, "header_rows": 1})])
    forms.alert("已导出 %d 个文件到：\n%s%s" % (len(pick) - skip, dest, "\n跳过 %d 个" % skip if skip else ""), title=TITLE)


def do_find():
    doc, uidoc = revit.doc, revit.uidoc
    word = forms.ask_for_string(prompt="找什么内容（不分大小写，包含就算）", title=TITLE)
    if not word:
        return
    rows, ss = [], schedules(doc)
    with forms.ProgressBar(title="正在搜索 {value}/{max_value}…", cancellable=True) as pb:
        for i, v in enumerate(ss):
            if pb.cancelled:
                break
            pb.update_progress(i, len(ss))
            for r, cell in find_rows(read(v), word):
                rows.append(([v.Name, "%d" % (r + 1), cell], v))
    if not rows:
        forms.alert("%d 张明细表里都没有「%s」。" % (len(ss), word), title=TITLE)
        return
    act, sel = rk_table(TITLE, "「%s」在明细表里出现 %d 处。双击打开那张表。" % (word, len(rows)), [("明细表", 340), ("第几行", 70), ("内容", 480)], rows, ["打开明细表"])
    if act and sel:
        uidoc.ActiveView = sel[0]


def field_name(f):
    return f.GetName()


def do_split():
    doc = revit.doc
    v = rk_pick(schedules(doc), lambda x: x.Name, "选要拆分的明细表")
    if not v:
        return
    d = v.Definition
    if d.GetFilterCount() >= 8:
        forms.alert("这张表的过滤条件已经满 8 个，加不下了。", title=TITLE)
        return
    fs = [d.GetField(i) for i in range(d.GetFieldCount())]
    fs = [f for f in fs if f.CanFilter() and f.CanFilterByValuePresence() or f.CanFilterByString()]
    f = rk_pick(fs, field_name, "按哪一列的值拆成多张（如标高、类型、注释）")
    if not f:
        return
    vals = {}
    for e in DB.FilteredElementCollector(doc, v.Id):
        p = None
        if f.HasSchedulableField and f.ParameterId != DB.ElementId.InvalidElementId:
            for h in (e, rk_type(e)):
                for q in (h.Parameters if h is not None else []):
                    if q.Id == f.ParameterId:
                        p = q
                        break
                if p is not None:
                    break
        if p is None:
            continue
        s = rk_pstr(p)
        if s:
            vals.setdefault(s, p)
    if not vals:
        forms.alert("这一列没有能用来拆分的值。", title=TITLE)
        return
    keys = sorted(vals, key=natural_key)
    pick = forms.SelectFromList.show(keys, title="勾选要单独出表的值", button_name="生成 %s" % "明细表", multiselect=True)
    if not pick:
        return
    names, idx = rk_view_names(doc), f.FieldIndex

    def go(s):
        p = vals[s]
        n = doc.GetElement(v.Duplicate(DB.ViewDuplicateOption.Duplicate))
        n.Name = rk_free(rk_view_name("%s - %s" % (v.Name, s)), names)
        fid = n.Definition.GetField(idx).FieldId
        E = DB.ScheduleFilterType.Equal
        st = p.StorageType
        if st == DB.StorageType.String:
            flt = DB.ScheduleFilter(fid, E, p.AsString())
        elif st == DB.StorageType.ElementId:
            flt = DB.ScheduleFilter(fid, E, p.AsElementId())
        elif st == DB.StorageType.Integer:
            flt = DB.ScheduleFilter(fid, E, p.AsInteger())
        else:
            flt = DB.ScheduleFilter(fid, E, p.AsDouble())
        n.Definition.AddFilter(flt)
    done, bad = rk_each(doc, "拆分明细表", pick, go, lambda s: s)
    rk_report(TITLE, "已生成 %d 张明细表，名字是「%s - 值」。" % (len(done), v.Name), bad, "Ctrl+Z 可撤销。")


def do_create():
    doc = revit.doc
    ids = [i for i in DB.ViewSchedule.GetValidCategoriesForSchedule()]
    count = {}
    for e in rk_elems(doc):
        count[thl_eid(e.Category.Id)] = count.get(thl_eid(e.Category.Id), 0) + 1
    cats = []
    for i in ids:
        c = DB.Category.GetCategory(doc, i)
        if c is not None and thl_eid(i) in count:
            cats.append(c)
    pick = rk_pick(sorted(cats, key=lambda c: -count[thl_eid(c.Id)]), lambda c: "%s（%d）" % (c.Name, count[thl_eid(c.Id)]), "勾选要建明细表的类别（只列模型里有构件的）", multi=True)
    if not pick:
        return
    r = rk_form(TITLE, "每个类别建一张明细表，列按下面的顺序加；某个类别没有的列会跳过。",
                [("cols", "列（用逗号隔开）", "memo", rk_load("schedule-kit", {}).get("cols", "族与类型，标高，标记，长度，面积，体积，注释，合计")),
                 ("suf", "明细表名 = 类别名 +", "text", "明细表"), ("item", "逐个列出每个构件（不勾 = 相同的合并）", "check", True)], ok="生成")
    if not r:
        return
    rk_save("schedule-kit", {"cols": r["cols"]})
    want = [x.strip() for x in r["cols"].replace(",", "，").replace("\n", "，").split("，") if x.strip()]
    names, notes = rk_view_names(doc), []

    def go(c):
        v = DB.ViewSchedule.CreateSchedule(doc, c.Id)
        v.Name = rk_free(rk_view_name(c.Name + r["suf"]), names)
        d = v.Definition
        have = {}
        for sf in d.GetSchedulableFields():
            have.setdefault(sf.GetName(doc), sf)
        miss = []
        first = None
        for n in want:
            if n in have:
                f = d.AddField(have[n])
                first = first or f
            else:
                miss.append(n)
        if first is None:
            return "一列都没对上"
        d.AddSortGroupField(DB.ScheduleSortGroupField(first.FieldId))
        d.IsItemized = r["item"]
        if miss:
            notes.append("%s 没有这些列：%s" % (c.Name, "、".join(miss)))
    done, bad = rk_each(doc, "批量新建明细表", pick, go, lambda c: c.Name)
    rk_report(TITLE, "已新建 %d 张明细表。" % len(done), bad + notes, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("多张明细表一次导出 Excel", do_export), ("按某列的值拆成多张", do_split), ("按类别批量新建明细表", do_create), ("在所有明细表里搜内容", do_find)])


if __name__ == "__main__":
    main()
