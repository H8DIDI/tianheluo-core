# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "工作集\n阶段工具"
__author__ = "tianheluo"
__doc__ = ("按清单一次建好全部工作集：手写、Excel、从别的模型文件里抄都行。\n"
           "按「类别=工作集」的规则把构件归到对应工作集；工作集批量改名、删空的。\n"
           "还能给选中的构件批量改创建阶段和拆除阶段。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_rules(text):
    """每行「类别、类别=工作集」→ ({类别: 工作集}, 写错的行)"""
    out, bad = {}, []
    for ln in text.replace("\r", "").split("\n"):
        ln = ln.strip()
        if not ln:
            continue
        a, eq, b = ln.replace("＝", "=").partition("=")
        cs = [c.strip() for c in a.replace("，", "、").replace(",", "、").split("、") if c.strip()]
        if eq and cs and b.strip():
            for c in cs:
                out[c] = b.strip()
        else:
            bad.append(ln)
    return out, bad


def fresh(names, have):
    """去空、去重、去掉已有的（工作集名不分大小写）。"""
    seen, out = set(h.lower() for h in have), []
    for n in names:
        n = ("%s" % n).strip()
        if n and n.lower() not in seen:
            seen.add(n.lower())
            out.append(n)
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
# @include _shared/xlsx_read.py

TITLE = "工作集阶段工具"
DEMO = "轴网、标高=共享标高和轴网\n墙、门、窗=建筑\n结构柱、结构框架、结构基础=结构"


def wid(w):
    i = w.Id      # WorksetId，不是 ElementId，各年份都用 IntegerValue
    return i.IntegerValue


def users(doc):
    return sorted(DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset), key=lambda w: natural_key(w.Name))


def shared(doc):
    if not doc.IsWorkshared:
        forms.alert("这个文件还没有启用工作共享。请先在「协作」选项卡里启用。", title=TITLE)
        return False
    return True


def do_create():
    doc = revit.doc
    if not shared(doc):
        return
    ways = ["手写清单", "从 Excel 读（第一列）", "从别的模型文件抄"]
    w = forms.CommandSwitchWindow.show(ways, message="工作集名字从哪里来")
    if not w:
        return
    if w == ways[0]:
        r = rk_form(TITLE, "每行一个工作集名字。", [("t", "清单", "memo", "")], ok="下一步")
        names = r["t"].replace("\r", "").split("\n") if r else []
    elif w == ways[1]:
        p = forms.pick_file(file_ext="xlsx", title="选 Excel")
        names = [row[0] for row in xlsx_read(p)[0][1] if row] if p else []
    else:
        p = forms.pick_file(file_ext="rvt", title="选协同模型（不会打开它）")
        names = [i.Name for i in DB.WorksharingUtils.GetUserWorksetInfo(DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p))] if p else []
    new = fresh(names, [x.Name for x in users(doc)])
    if not new:
        if names:
            forms.alert("清单里的工作集都已经有了。", title=TITLE)
        return
    pick = forms.SelectFromList.show(new, title="勾选要新建的工作集", button_name="新建", multiselect=True)
    if pick:
        done, bad = rk_each(doc, "新建工作集", pick, lambda n: (DB.Workset.Create(doc, n), None)[1], lambda n: n)
        rk_report(TITLE, "新建了 %d 个工作集。" % len(done), bad, "Ctrl+Z 可撤销。")


def move(doc, jobs):
    """jobs: [(构件, 工作集编号)]"""
    def go(j):
        p = j[0].get_Parameter(DB.BuiltInParameter.ELEM_PARTITION_PARAM)
        if p is None or p.IsReadOnly:
            return "不能改工作集（组里的或被占用）"
        p.Set(j[1])
    return rk_each(doc, "调整工作集", jobs, go, lambda j: "%s %s" % (rk_cat(j[0]), thl_eid(j[0].Id)))


def do_rule():
    doc = revit.doc
    if not shared(doc):
        return
    mem = rk_load("workset-kit", {})
    r = rk_form(TITLE, "每行一条：类别、类别=工作集。没有的工作集会自动新建。", [("t", "规则", "memo", mem.get("t", DEMO).replace("\n", "\r\n"))], ok="预览")
    if not r:
        return
    rules, wrong = parse_rules(r["t"])
    if wrong:
        forms.alert("这几行写法不对：\n%s" % "\n".join(wrong), title=TITLE)
        return
    rk_save("workset-kit", {"t": r["t"].replace("\r", "")})
    ws = dict((w.Name.lower(), wid(w)) for w in users(doc))
    plan, hit = {}, set()
    for e in list(rk_elems(doc)) + list(DB.FilteredElementCollector(doc).OfClass(DB.Level)) + list(DB.FilteredElementCollector(doc).OfClass(DB.Grid)):
        c = rk_cat(e)
        if c in rules:
            hit.add(c)
            if ws.get(rules[c].lower()) != e.WorksetId.IntegerValue:
                plan.setdefault((c, rules[c]), {})[thl_eid(e.Id)] = e
    miss = [c for c in rules if c not in hit]
    if not plan:
        forms.alert("都已经在对应的工作集里了。%s" % ("\n模型里没有这些类别：%s" % "、".join(miss) if miss else ""), title=TITLE)
        return
    rows = [([c, w, "%d" % len(es), "" if w.lower() in ws else "新建"], (w, es)) for (c, w), es in sorted(plan.items())]
    act, pick = rk_table(TITLE, "勾选要执行的。%s" % ("模型里没有这些类别：%s" % "、".join(miss) if miss else ""), [("类别", 180), ("放到工作集", 260), ("要移动的构件", 100), ("", 60)], rows, ["移动"], checked=True, size=(700, 460))
    if not act or not pick:
        return
    new = fresh([w for w, _ in pick], [x.Name for x in users(doc)])
    if new:
        with RkTx(doc, "新建工作集"):
            for n in new:
                DB.Workset.Create(doc, n)
        ws = dict((w.Name.lower(), wid(w)) for w in users(doc))
    done, bad = move(doc, [(e, ws[w.lower()]) for w, es in pick for e in es.values()])
    rk_report(TITLE, "移动了 %d 个构件。" % len(done), bad, "Ctrl+Z 可撤销。")


def do_manage():
    doc, uidoc = revit.doc, revit.uidoc
    if not shared(doc):
        return
    cnt, own = {}, {}
    for w in users(doc):
        cnt[wid(w)] = DB.FilteredElementCollector(doc).WherePasses(DB.ElementWorksetFilter(w.Id)).WhereElementIsNotElementType().GetElementCount()
    rows = [([w.Name, "%d" % cnt[wid(w)], "开" if w.IsOpen else "关", w.Owner or "", "当前" if w.Id == doc.GetWorksetTable().GetActiveWorksetId() else ""], w) for w in users(doc)]
    act, pick = rk_table(TITLE, "勾选后操作。", [("工作集", 320), ("构件数", 70), ("开关", 50), ("占用人", 110), ("", 50)], rows, ["把选中的构件移进来", "设为当前", "批量改名", "删空的"], size=(760, 520))
    if not act or not pick:
        return
    if act == "把选中的构件移进来":
        es = rk_sel(uidoc)
        if not es:
            forms.alert("请先选中构件。", title=TITLE)
            return
        done, bad = move(doc, [(e, wid(pick[0])) for e in es])
        rk_report(TITLE, "移动了 %d 个构件到「%s」。" % (len(done), pick[0].Name), bad, "Ctrl+Z 可撤销。")
    elif act == "设为当前":
        doc.GetWorksetTable().SetActiveWorksetId(pick[0].Id)
    elif act == "批量改名":
        r = rk_form(TITLE, "给勾选的 %d 个工作集改名。" % len(pick), [("a", "把", "text", ""), ("b", "换成", "text", ""), ("pre", "加前缀", "text", ""), ("suf", "加后缀", "text", "")], ok="改名")
        if not r:
            return

        def go(w):
            n = r["pre"] + (w.Name.replace(r["a"], r["b"]) if r["a"] else w.Name) + r["suf"]
            if n != w.Name:
                if not DB.WorksetTable.IsWorksetNameUnique(doc, n):
                    return "已经有「%s」" % n
                DB.WorksetTable.RenameWorkset(doc, w.Id, n)
        done, bad = rk_each(doc, "工作集改名", pick, go, lambda w: w.Name)
        rk_report(TITLE, "改了 %d 个。" % len(done), bad, "Ctrl+Z 可撤销。")
    else:
        if not hasattr(DB.WorksetTable, "DeleteWorkset"):
            forms.alert("这个版本的 Revit 不允许插件删工作集（2022.1 起才可以），请在「工作集」窗口里删。", title=TITLE)
            return
        es = [w for w in pick if not cnt[wid(w)]]
        if not es:
            forms.alert("勾选的工作集里都有构件，没有删。", title=TITLE)
            return
        if rk_yes("删除 %d 个空工作集：\n%s" % (len(es), "、".join(w.Name for w in es)), TITLE):
            done, bad = rk_each(doc, "删空工作集", es, lambda w: (DB.WorksetTable.DeleteWorkset(doc, w.Id, DB.DeleteWorksetSettings()), None)[1], lambda w: w.Name)
            rk_report(TITLE, "删了 %d 个。" % len(done), bad)


def do_phase():
    doc = revit.doc
    es = [e for e in rk_sel(revit.uidoc) if e.HasPhases() and e.ArePhasesModifiable()]
    if not es:
        forms.alert("请先选中构件（组里的构件和没有阶段的不能改）。", title=TITLE)
        return
    ph = list(doc.Phases)
    names, same = [p.Name for p in ph], "不改"
    r = rk_form(TITLE, "选中了 %d 个能改阶段的构件。" % len(es), [("a", "创建阶段", "combo", same, [same] + names), ("b", "拆除阶段", "combo", same, [same, "未拆除"] + names)], ok="修改")
    if not r or r["a"] == same and r["b"] == same:
        return
    by = dict((p.Name, p.Id) for p in ph)

    def go(e):
        if r["b"] == "未拆除":
            e.DemolishedPhaseId = DB.ElementId.InvalidElementId
        if r["a"] != same:
            e.CreatedPhaseId = by[r["a"]]
        if r["b"] in by:
            e.DemolishedPhaseId = by[r["b"]]
    done, bad = rk_each(doc, "改阶段", es, go, lambda e: "%s %s" % (rk_cat(e), thl_eid(e.Id)))
    rk_report(TITLE, "改了 %d 个。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    rk_menu(TITLE, [("按清单新建工作集", do_create), ("按类别规则归工作集", do_rule), ("工作集改名、删空的、移入选中构件", do_manage), ("批量改构件阶段", do_phase)])


if __name__ == "__main__":
    main()
