# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "视图样板\n使用情况"
__author__ = "tianheluo"
__doc__ = ("列出每个视图样板被多少个视图套用着、被谁设成默认样板，点一个看具体视图；没人用的样板可以勾选后一次删掉，样板列表清爽好找。\n"
           "查看是只读的；删除前会再确认，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def tally(templates, uses):
    """templates={id:名称}；uses=[(样板id, 视图名, 是否默认样板)]。返回 {id:{'name','views':[],'defaults':[]}}。"""
    out = {}
    for k, n in templates.items():
        out[k] = {"name": n, "views": [], "defaults": []}
    for k, vname, is_default in uses:
        if k in out:
            out[k]["defaults" if is_default else "views"].append(vname)
    return out


def line(rec):
    n = len(rec["views"])
    d = len(rec["defaults"])
    if not n and not d:
        return "{}  —  没有用到".format(rec["name"])
    s = "{}  —  {} 个视图".format(rec["name"], n)
    if d:
        s += "，{} 个视图类型默认用它".format(d)
    return s


def unused(table):
    return sorted([k for k, r in table.items() if not r["views"] and not r["defaults"]], key=lambda k: table[k]["name"])


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "视图样板使用情况"


def collect(doc):
    templates, uses = {}, []
    views = list(DB.FilteredElementCollector(doc).OfClass(DB.View))
    for v in views:
        if v.IsTemplate:
            templates[thl_eid(v.Id)] = v.Name
    for v in views:
        if not v.IsTemplate:
            t = thl_eid(v.ViewTemplateId)
            if t > 0:
                uses.append((t, v.Name, False))
    for vt in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType):
        try:
            t = thl_eid(vt.DefaultTemplateId)
        except Exception:
            t = -1
        if t > 0:
            uses.append((t, DB.Element.Name.GetValue(vt), True))
    return tally(templates, uses)


def main():
    doc = revit.doc
    table = collect(doc)
    if not table:
        forms.alert("模型里没有视图样板。", title=TITLE)
        return
    free = unused(table)
    mode = forms.CommandSwitchWindow.show(["查看每个样板用在哪", "删除没用到的样板（{} 个）".format(len(free))],
                                          message="共 {} 个视图样板".format(len(table)))
    if not mode:
        return
    if mode.startswith("查看"):
        keys = sorted(table, key=lambda k: table[k]["name"])
        lines = [line(table[k]) for k in keys]
        pick = forms.SelectFromList.show(lines, title="选一个看明细", button_name="看明细")
        if not pick:
            return
        rec = table[keys[lines.index(pick)]]
        body = "套用它的视图：\n" + ("\n".join(sorted(rec["views"])[:60]) or "（无）")
        body += "\n\n默认用它的视图类型：\n" + ("\n".join(sorted(rec["defaults"])) or "（无）")
        forms.alert(body, title=rec["name"])
        return
    if not free:
        forms.alert("每个样板都有视图在用，没有可删的。", title=TITLE)
        return
    picked = forms.SelectFromList.show([table[k]["name"] for k in free], title="勾选要删除的视图样板", multiselect=True, button_name="删除")
    if not picked:
        return
    if not forms.alert("删除 {} 个没用到的视图样板？".format(len(picked)), title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for k in free:
            if table[k]["name"] in picked:
                try:
                    doc.Delete(thl_make_eid(k))
                    ok += 1
                except Exception:
                    pass
    forms.alert("已删除 {} 个视图样板。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
