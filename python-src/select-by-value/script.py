# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "按参数值\n筛选选择"
__author__ = "tianheluo"
__doc__ = ("按条件选中构件：选类别和参数，再写条件，例如「包含 消防」「= 1F」「> 2400」「为空」。\n"
           "范围可选当前视图或整个模型；数字比较按参数显示值里的数字（如 2400 mm）。\n"
           "只改变选择集，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

OPS = ["包含", "不包含", "=", "≠", ">", "<", "≥", "≤", "开头是", "结尾是", "为空", "不为空"]
_NUM = _re.compile(r"-?\d+(?:\.\d+)?")


def to_num(s):
    m = _NUM.search((s or "").replace(",", ""))
    return float(m.group(0)) if m else None


def match(value, op, target):
    v = value or ""
    t = target or ""
    if op == "为空":
        return v.strip() == ""
    if op == "不为空":
        return v.strip() != ""
    if op == "包含":
        return t.lower() in v.lower()
    if op == "不包含":
        return t.lower() not in v.lower()
    if op == "开头是":
        return v.lower().startswith(t.lower())
    if op == "结尾是":
        return v.lower().endswith(t.lower())
    if op in ("=", "≠"):
        a, b = to_num(v), to_num(t)
        same = (a == b) if (a is not None and b is not None and _NUM.fullmatch(t.strip() or "x")) else (v.strip() == t.strip())
        return same if op == "=" else not same
    a, b = to_num(v), to_num(t)
    if a is None or b is None:
        return False
    return {">": a > b, "<": a < b, "≥": a >= b, "≤": a <= b}[op]


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "按参数值筛选选择"


def pstr(e, name):
    doc = e.Document
    if name in ("类型名称", "Type Name"):
        t = doc.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    p = e.LookupParameter(name)
    if p is None:
        t = doc.GetElement(e.GetTypeId())
        p = t.LookupParameter(name) if t is not None else None
    if p is None or not p.HasValue:
        return ""
    if p.StorageType == DB.StorageType.String:
        return p.AsString() or ""
    if p.StorageType == DB.StorageType.ElementId:
        el = doc.GetElement(p.AsElementId())
        return el.Name if el is not None else ""
    return p.AsValueString() or ""


def main():
    doc, uidoc = revit.doc, revit.uidoc
    scopes = ["当前视图", "整个模型"] + (["现在选中的构件"] if uidoc.Selection.GetElementIds().Count else [])
    scope = forms.CommandSwitchWindow.show(scopes, message="在哪里找")
    if not scope:
        return
    col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if scope == "当前视图" else DB.FilteredElementCollector(doc)
    old = list(uidoc.Selection.GetElementIds())
    cats = {}
    for e in ([doc.GetElement(i) for i in old] if scope.startswith("现在") else col.WhereElementIsNotElementType()):
        if e.Category is not None:
            cats.setdefault(e.Category.Name, []).append(e)
    picked = forms.SelectFromList.show(sorted(cats), title="选类别（可多选）", button_name="下一步", multiselect=True)
    if not picked:
        return
    elems = [e for c in picked for e in cats[c]]
    names = set(["类型名称"])
    for e in elems[:30]:
        for p in e.Parameters:
            names.add(p.Definition.Name)
    names, none = sorted(names), "（不用）"
    joins = ["都满足", "满足任意一条"]
    keeps = ["只选中找到的", "加到现在的选择里", "从现在的选择里去掉"]
    acts = ["不动视图", "在当前视图里临时隔离"]
    c = rk_ask("select-by-value", TITLE, "在 {} 个构件里找。可以写一到三条条件；「为空」「不为空」不用填值。".format(len(elems)), [
        ("p1", "条件 1：参数", "combo", "类型名称", names), ("o1", "　　　条件", "combo", OPS[0], OPS), ("t1", "　　　值", "text", ""),
        ("p2", "条件 2：参数", "combo", none, [none] + names), ("o2", "　　　条件", "combo", OPS[0], OPS), ("t2", "　　　值", "text", ""),
        ("p3", "条件 3：参数", "combo", none, [none] + names), ("o3", "　　　条件", "combo", OPS[0], OPS), ("t3", "　　　值", "text", ""),
        ("join", "几条之间", "combo", joins[0], joins), ("keep", "选择集", "combo", keeps[0], keeps), ("act", "找到以后", "combo", acts[0], acts)], None, "查找")
    if c is None:
        return
    conds = [(c["p" + k], c["o" + k], c["t" + k]) for k in "123" if c["p" + k] != none]
    test = all if c["join"] == joins[0] else any
    hits = [e.Id for e in elems if test(match(pstr(e, p), o, t) for p, o, t in conds)]
    ids = hits
    if c["keep"] != keeps[0]:
        hs, cur = set(thl_eid(i) for i in hits), set(thl_eid(i) for i in old)
        ids = old + [i for i in hits if thl_eid(i) not in cur] if c["keep"] == keeps[1] else [i for i in old if thl_eid(i) not in hs]
    uidoc.Selection.SetElementIds(List[DB.ElementId](ids))
    if c["act"] == acts[1] and ids:
        try:
            with revit.Transaction(TITLE):
                doc.ActiveView.IsolateElementsTemporary(List[DB.ElementId](ids))
        except Exception as ex:
            forms.alert("这个视图不能临时隔离：{}".format(ex), title=TITLE)
    forms.alert("在 {} 个构件里找到 {} 个，现在选中 {} 个。".format(len(elems), len(hits), len(ids)), title=TITLE)


if __name__ == "__main__":
    main()
