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
    if not writable:
        forms.alert("第一个构件上没有可写的文字型实例参数。", title=TITLE)
        return
    writable = sorted(writable)
    olds = ["直接覆盖", "已有内容的跳过", "接在原内容后面", "放在原内容前面"]
    c = rk_ask("param-combine", TITLE, "{} 个构件。花括号里写参数名，可用 {{类型名称}} {{族名称}} {{ID}} {{序号}}；{{标记:03}} 表示补零到 3 位。".format(len(elems)), [
        ("target", "写入哪个参数", "combo", "注释" if "注释" in writable else writable[0], writable),
        ("tpl", "模板", "edit", "{标高}-{标记:03}", ["{标高}-{标记:03}", "{类型名称}-{标记}", "{族名称}_{类型名称}", "{标高}-{序号:03}"]),
        ("start", "{序号} 从几开始", "text", "1"),
        ("old", "目标参数已有内容时", "combo", olds[0], olds),
        ("case", "英文字母", "combo", "不变", ["不变", "全部大写", "全部小写"]),
        ("skip", "有字段是空的构件跳过", "check", True)], {"start": (0, 1000000)}, "预览")
    if c is None:
        return
    target, tpl, skip = c["target"], c["tpl"], c["skip"]
    if not fields_of(tpl):
        forms.alert("模板里没有 {参数名}。", title=TITLE)
        return
    plan, no = [], int(c["start"])
    for e in elems:
        p = e.LookupParameter(target)
        cur = (p.AsString() or "") if p is not None and p.StorageType == DB.StorageType.String else ""
        if cur.strip() and c["old"] == olds[1]:
            continue
        vals = {n: str(no) if n == "序号" else pstr(e, n) for n in fields_of(tpl)}
        s = render(tpl, vals, skip)
        if s is not None:
            s = s.upper() if c["case"] == "全部大写" else s.lower() if c["case"] == "全部小写" else s
            s = cur + s if c["old"] == olds[2] else s + cur if c["old"] == olds[3] else s
            plan.append((e, s))
            no += 1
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
