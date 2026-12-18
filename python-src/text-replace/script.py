# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "文字批量\n查找替换"
__author__ = "tianheluo"
__doc__ = ("在文字注释里批量查找替换：当前视图、选中的文字，或整个项目（含图纸上的）。\n"
           "可区分大小写、整段匹配；先列出命中的文字和替换后的样子，确认后再写。\n"
           "适合改项目名称、规范编号、错别字等。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def replace_text(text, find, repl, case=False, whole=False):
    """返回 (新文字, 替换次数)。whole=True 时只在整段文字等于 find 时替换。"""
    if not find:
        return text, 0
    if whole:
        same = text == find if case else text.lower() == find.lower()
        return (repl, 1) if same else (text, 0)
    flags = 0 if case else _re.IGNORECASE
    new, n = _re.subn(_re.escape(find), lambda m: repl, text, flags=flags)
    return new, n


def short(s, n=40):
    s = s.replace("\r", " ").replace("\n", " ")
    return s if len(s) <= n else s[:n - 1] + "…"


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "文字批量查找替换"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    notes = [e for e in sel if isinstance(e, DB.TextNote)]
    if not notes:
        scope = forms.CommandSwitchWindow.show(["当前视图", "整个项目"], message="在哪里找文字注释")
        if not scope:
            return
        col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if scope == "当前视图" else DB.FilteredElementCollector(doc)
        notes = list(col.OfClass(DB.TextNote))
    if not notes:
        forms.alert("没有找到文字注释。", title=TITLE)
        return
    find = forms.ask_for_string(default="", prompt="查找（{} 条文字里）".format(len(notes)), title=TITLE)
    if not find:
        return
    repl = forms.ask_for_string(default="", prompt="替换为（留空 = 删除这段文字）", title=TITLE)
    if repl is None:
        return
    opt = forms.CommandSwitchWindow.show(["不区分大小写", "区分大小写", "整段文字完全相同才替换"], message="匹配方式")
    if not opt:
        return
    case = opt != "不区分大小写"
    whole = opt.startswith("整段")
    plan = []
    for t in notes:
        old = t.Text or ""
        new, n = replace_text(old.rstrip("\r"), find, repl, case, whole)
        if n:
            plan.append((t, new, n))
    if not plan:
        forms.alert("没有文字包含「{}」。".format(find), title=TITLE)
        return
    prev = "\n".join("{} → {}".format(short(t.Text), short(new)) for t, new, _ in plan[:12])
    if not forms.alert("{} 条文字、共 {} 处会被替换：\n{}".format(len(plan), sum(p[2] for p in plan), prev),
                       title=TITLE, yes=True, no=True, sub_msg="注意：替换会让这些文字的局部格式（加粗、下划线等）变成整段统一格式。"):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for t, new, _ in plan:
            try:
                t.Text = new
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(t.Id), ex))
    msg = "已替换 {} 条文字。".format(ok)
    if bad:
        msg += "\n失败 {} 条：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
