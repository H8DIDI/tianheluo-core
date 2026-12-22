# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "项目参数\n清点清理"
__author__ = "tianheluo"
__doc__ = ("列出项目里所有项目参数和共享参数：绑定了哪些类别、多少构件填了值、有没有明细表在用。\n"
           "找出从没用过的、重名的参数，勾选后删除；整张「参数 × 类别」表可导出 Excel。\n"
           "删除前会列出每个参数的使用情况，一次撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def advise(filled, total, scheds, same):
    """给出建议文字。"""
    out = []
    if same > 1:
        out.append("有 %d 个同名参数" % same)
    if not filled and not scheds:
        out.append("没人填、没有明细表在用，可以删")
    elif not filled:
        out.append("没人填，但明细表在用")
    return "；".join(out)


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

TITLE = "项目参数清点清理"


def collect(doc):
    binds = []
    it = doc.ParameterBindings.ForwardIterator()
    while it.MoveNext():
        d, b = it.Key, it.Current
        cats = sorted(c.Name for c in b.Categories)
        binds.append(dict(name=d.Name, id=d.Id, inst=isinstance(b, DB.InstanceBinding), cats=cats, cids=[c.Id for c in b.Categories], filled=0, total=0, sch=[]))
    byid = dict((thl_eid(b["id"]), b) for b in binds)
    for b in binds:
        e = doc.GetElement(b["id"])
        b["guid"] = "%s" % e.GuidValue if isinstance(e, DB.SharedParameterElement) else ""
        b["same"] = sum(1 for x in binds if x["name"] == b["name"])
    want = {}
    for b in binds:
        for c in b["cids"]:
            want.setdefault(thl_eid(c), ([], []))[0 if b["inst"] else 1].append(thl_eid(b["id"]))
    n = 0
    with forms.ProgressBar(title="正在清点构件…", cancellable=True) as pb:
        for kind in (0, 1):
            col = DB.FilteredElementCollector(doc)
            col = col.WhereElementIsNotElementType() if kind == 0 else col.WhereElementIsElementType()
            for e in col:
                n += 1
                if n % 500 == 0:
                    if pb.cancelled:
                        return None
                    pb.update_progress(n % 100000, 100000)
                c = e.Category
                ids = set(want.get(thl_eid(c.Id), ([], []))[kind]) if c is not None else None
                if not ids:
                    continue
                for p in e.Parameters:
                    k = thl_eid(p.Id)
                    if k in ids:
                        byid[k]["total"] += 1
                        if p.HasValue and rk_pstr(p) != "":
                            byid[k]["filled"] += 1
    for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule):
        d = v.Definition
        for i in range(d.GetFieldCount()):
            k = thl_eid(d.GetField(i).ParameterId)
            if k in byid and v.Name not in byid[k]["sch"]:
                byid[k]["sch"].append(v.Name)
    return sorted(binds, key=lambda b: natural_key(b["name"]))


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    bs = collect(doc)
    if bs is None:
        return
    if not bs:
        forms.alert("这个项目没有加过项目参数。", title=TITLE)
        return
    rows = [([b["name"], "共享" if b["guid"] else "项目", "实例" if b["inst"] else "类型", "%d" % len(b["cats"]), "%d / %d" % (b["filled"], b["total"]), "%d" % len(b["sch"]),
              advise(b["filled"], b["total"], b["sch"], b["same"]), "、".join(b["cats"])], b) for b in bs]
    while True:
        act, pick = rk_table(TITLE, "共 %d 个参数。「填了值」是有内容的构件数 / 有这个参数的构件数；数字型参数默认的 0 也算有内容。\n过滤器、标记族、别的插件有没有用到，这里查不出来，删之前自己确认。" % len(bs),
                             [("参数", 190), ("来源", 50), ("实例/类型", 70), ("类别数", 60), ("填了值", 100), ("明细表", 60), ("建议", 240), ("绑定的类别", 300)], rows, ["删除勾选的参数", "导出 Excel"], size=(1100, 640))
        if act is None:
            return
        if act == "导出 Excel":
            path = forms.save_file(file_ext="xlsx", default_name="项目参数清单.xlsx", title="保存到")
            if path:
                allc = sorted(set(c for b in bs for c in b["cats"]))
                a = [["参数", "来源", "实例/类型", "填了值", "总数", "用到它的明细表", "GUID", "建议"]]
                a += [[b["name"], "共享" if b["guid"] else "项目", "实例" if b["inst"] else "类型", b["filled"], b["total"], "、".join(b["sch"]), b["guid"], advise(b["filled"], b["total"], b["sch"], b["same"])] for b in bs]
                m = [["参数"] + allc] + [[b["name"]] + ["●" if c in b["cats"] else "" for c in allc] for b in bs]
                xlsx_write(path, [("参数清单", a, {"widths": [26, 8, 10, 10, 10, 40, 40, 36]}), ("参数×类别", m, {"widths": [26] + [10] * len(allc)})])
                forms.alert("已导出：\n%s" % path, title=TITLE)
            continue
        if not pick:
            forms.alert("先勾选参数。", title=TITLE)
            continue
        used = [b for b in pick if b["filled"] or b["sch"]]
        msg = "删除 %d 个参数？删掉后构件上填的值也没了，明细表里对应的列会消失。" % len(pick)
        if used:
            msg += "\n\n注意，这些正在使用：\n" + "\n".join("%s（%d 个构件有值，%d 张明细表）" % (b["name"], b["filled"], len(b["sch"])) for b in used[:12])
        if not rk_yes(msg, TITLE):
            continue
        done, bad = rk_each(doc, "删除项目参数", pick, lambda b: doc.Delete(b["id"]) and None, lambda b: b["name"])
        rk_report(TITLE, "已删除 %d 个参数。" % len(done), bad, "Ctrl+Z 可撤销。")
        return


if __name__ == "__main__":
    main()
