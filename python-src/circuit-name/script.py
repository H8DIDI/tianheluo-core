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


def merge(values, sep="/"):
    """多台设备的取值去重、去空，按出现顺序用 sep 并列。"""
    out = []
    for v in values:
        v = (v or "").strip()
        if v and v not in out:
            out.append(v)
    return sep.join(out)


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
    picked = []
    if sel:
        for c in circuits:
            if thl_eid(c.Id) in sel or any(thl_eid(e.Id) in sel for e in c.Elements):
                picked.append(c)
    every, chosen = "全部 %d 条回路" % len(circuits), "选中的 %d 条回路" % len(picked)
    v = rk_ask("circuit-name", TITLE, "花括号里写设备参数名（实例或类型参数），另有 {房间编号} {房间名称}。写入前会先看示例。", [
        ("scope", "处理哪些", "combo", chosen if picked else every, [chosen, every] if picked else [every]),
        ("tpl", "名称模板", "edit", "{房间编号}_{标记}", ["{房间编号}_{标记}", "{房间名称}_{标记}", "{房间编号}{房间名称}", "{类型标记}_{标记}"]),
        ("sep", "多台设备取值并列用", "edit", "/", ["/", "、", ",", "+"]),
        ("maxn", "名称最长几个字（0 = 不限）", "text", "0"),
        ("blank", "只填还没有名称的回路", "check", False)], {"maxn": (0, 500)}, "预览", fresh=("scope",))
    if v is None:
        return
    if picked and v["scope"] == chosen:
        circuits = picked
    tpl = v["tpl"]
    if not tokens(tpl):
        forms.alert("模板里没有 {参数名}。", title=TITLE)
        return
    plan, empty = [], 0
    for c in circuits:
        if v["blank"] and (c.LoadName or "").strip():
            continue
        devs = [e for e in c.Elements]
        vals = {}
        for t in tokens(tpl):
            vals[t] = merge([pval(e, t) for e in devs], v["sep"] or "/")
        name = render(tpl, vals)
        if v["maxn"]:
            name = name[:int(v["maxn"])]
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
