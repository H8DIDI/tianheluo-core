# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "参数组合\n填写"
__author__ = "tianheluo"
__doc__ = ("用一个模板把几个参数拼起来，写进目标参数，例如「{标高}-{类型名称}-{标记}」→ 编号/注释。\n"
           "支持前缀、后缀、分隔符、数字补零（{标记:03}）；空值可选择跳过或保留。\n"
           "作用于当前选择（没选就按类别选）；写入前预览前 15 条，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

_FIELD = _re.compile(r"\{([^{}:]+)(?::(\d+))?\}")


def fields_of(template):
    return [m.group(1).strip() for m in _FIELD.finditer(template)]


def render(template, values, skip_empty=True):
    """values: {参数名: 字符串}。{名:03} 对纯数字补零。任一字段为空且 skip_empty → 返回 None。"""
    missing = []

    def rep(m):
        name, pad = m.group(1).strip(), m.group(2)
        v = values.get(name, "")
        if v is None:
            v = ""
        if v == "":
            missing.append(name)
        if pad and v.isdigit():
            v = v.zfill(int(pad))
        return v

    out = _FIELD.sub(rep, template)
    if missing and skip_empty:
        return None
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "参数组合填写"


def pstr(e, name):
    doc = e.Document
    if name in ("类型名称", "Type Name"):
        t = doc.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    if name in ("族名称", "Family Name"):
        t = doc.GetElement(e.GetTypeId())
        return (getattr(t, "FamilyName", "") or "") if t is not None else ""
    if name in ("ID", "Id"):
        return str(thl_eid(e.Id))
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


def pick_elements(doc, uidoc):
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    if sel:
        return sel
    cats = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model:
            cats.setdefault(e.Category.Name, []).append(e)
    c = forms.SelectFromList.show(sorted(cats), title="没有选择构件 — 按类别处理全部", button_name="下一步")
    return cats.get(c, []) if c else []


def main():
    doc, uidoc = revit.doc, revit.uidoc
    elems = pick_elements(doc, uidoc)
    if not elems:
        return
    writable = set()
    for p in elems[0].Parameters:
        if not p.IsReadOnly and p.StorageType == DB.StorageType.String:
            writable.add(p.Definition.Name)
    target = forms.SelectFromList.show(sorted(writable), title="写入哪个参数（文字型实例参数）", button_name="下一步")
    if not target:
        return
    tpl = forms.ask_for_string(default="{标高}-{标记:03}", title=TITLE,
                               prompt="模板：花括号里写参数名，可用 {类型名称} {族名称} {ID}，{名:03} 表示补零到 3 位")
    if not tpl or not fields_of(tpl):
        return
    keep_empty = forms.alert("有字段为空的构件怎么处理？", title=TITLE, yes=True, no=True,
                             sub_msg="是 = 跳过这些构件；否 = 照样写（空字段留空）")
    skip = bool(keep_empty)
    plan = []
    for e in elems:
        vals = {n: pstr(e, n) for n in fields_of(tpl)}
        s = render(tpl, vals, skip)
        if s is not None:
            plan.append((e, s))
    if not plan:
        forms.alert("没有可写入的构件（字段都为空？）。", title=TITLE)
        return
    prev = "\n".join("{}  →  {}".format(thl_eid(e.Id), s) for e, s in plan[:15])
    if not forms.alert("将给 {} 个构件写入「{}」（跳过 {} 个）：\n{}".format(len(plan), target, len(elems) - len(plan), prev),
                       title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for e, s in plan:
            p = e.LookupParameter(target)
            try:
                if p is None or p.IsReadOnly:
                    raise Exception("参数不存在或只读")
                p.Set(s)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    msg = "已写入 {} 个。".format(ok)
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
