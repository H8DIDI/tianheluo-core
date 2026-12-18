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
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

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
    scope = forms.CommandSwitchWindow.show(["当前视图", "整个模型"], message="在哪里找")
    if not scope:
        return
    col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if scope == "当前视图" else DB.FilteredElementCollector(doc)
    cats = {}
    for e in col.WhereElementIsNotElementType():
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
    pname = forms.SelectFromList.show(sorted(names), title="按哪个参数", button_name="下一步")
    if not pname:
        return
    op = forms.CommandSwitchWindow.show(OPS, message="条件：「{}」…".format(pname))
    if not op:
        return
    target = ""
    if op not in ("为空", "不为空"):
        target = forms.ask_for_string(default="", prompt="「{}」{} …".format(pname, op), title=TITLE)
        if target is None:
            return
    hits = [e.Id for e in elems if match(pstr(e, pname), op, target)]
    uidoc.Selection.SetElementIds(List[DB.ElementId](hits))
    forms.alert("在 {} 个构件里选中了 {} 个。".format(len(elems), len(hits)), title=TITLE)


if __name__ == "__main__":
    main()
