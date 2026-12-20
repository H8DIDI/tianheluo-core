# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "回路负荷\n名称生成"
__author__ = "tianheluo"
__doc__ = ("按模板把回路所接设备的参数拼成「负荷名称」，例如「{房间编号}_{标记}」→「101_插座3」，配电盘明细表里一眼看出每条回路接的是哪儿。\n"
           "先选中回路或设备则只处理相关回路，否则处理全部回路；多台设备取值不同时用「/」并列；先预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re

TOKEN = re.compile(r"\{([^{}]+)\}")


def tokens(template):
    return TOKEN.findall(template)


def merge(values):
    """多台设备的取值去重、去空，按出现顺序用「/」并列。"""
    out = []
    for v in values:
        v = (v or "").strip()
        if v and v not in out:
            out.append(v)
    return "/".join(out)


def render(template, values):
    """values={参数名: 文字}；缺的参数当空。空值留下的重复分隔符会合并，首尾分隔符去掉。"""
    s = TOKEN.sub(lambda m: values.get(m.group(1), ""), template)
    s = re.sub(r"([_\-\s/])\1+", r"\1", s)
    s = re.sub(r"[_\-]\s*[_\-]", "_", s)
    return s.strip(" _-/")


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "回路负荷名称生成"


def pval(e, name):
    if name == "房间编号" or name == "房间名称":
        r = None
        try:
            r = e.Room
        except Exception:
            pass
        if r is None:
            return ""
        if name == "房间编号":
            return r.Number or ""
        p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
        return p.AsString() if p is not None else ""
    for src in (e, e.Document.GetElement(e.GetTypeId())):
        if src is None:
            continue
        p = src.LookupParameter(name)
        if p is not None and p.HasValue:
            if p.StorageType == DB.StorageType.String:
                return p.AsString() or ""
            return p.AsValueString() or ""
    return ""


def main():
    doc = revit.doc
    ES = DB.Electrical.ElectricalSystem
    circuits = list(DB.FilteredElementCollector(doc).OfClass(ES))
    if not circuits:
        forms.alert("模型里没有电气回路。", title=TITLE)
        return
    sel = set(thl_eid(i) for i in revit.uidoc.Selection.GetElementIds())
    if sel:
        picked = []
        for c in circuits:
            if thl_eid(c.Id) in sel or any(thl_eid(e.Id) in sel for e in c.Elements):
                picked.append(c)
        if picked:
            circuits = picked
    tpl = forms.ask_for_string(default="{房间编号}_{标记}",
                               prompt="负荷名称模板：花括号里写设备参数名（实例或类型参数），另有 {房间编号} {房间名称}",
                               title=TITLE)
    if not tpl:
        return
    if not tokens(tpl):
        forms.alert("模板里没有 {参数名}。", title=TITLE)
        return
    plan, empty = [], 0
    for c in circuits:
        devs = [e for e in c.Elements]
        vals = {}
        for t in tokens(tpl):
            vals[t] = merge([pval(e, t) for e in devs])
        name = render(tpl, vals)
        if not name:
            empty += 1
            continue
        if (c.LoadName or "") != name:
            plan.append((c, name))
    msg = "共 {} 条回路，要改名 {} 条。".format(len(circuits), len(plan))
    if empty:
        msg += "\n{} 条回路的参数全是空的，跳过。".format(empty)
    if plan:
        msg += "\n\n示例：\n" + "\n".join("{} → {}".format(c.LoadName or "（空）", n) for c, n in plan[:8])
    if not plan:
        forms.alert(msg, title=TITLE)
        return
    if not forms.alert(msg + "\n\n现在写入吗？", title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for c, n in plan:
            try:
                c.LoadName = n
                ok += 1
            except Exception:
                pass
    forms.alert("已改 {} 条回路的负荷名称。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
