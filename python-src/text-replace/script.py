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

TITLE = "文字批量查找替换"


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    notes = [e for e in sel if isinstance(e, DB.TextNote)]
    scopes = (["选中的 %d 条文字" % len(notes)] if notes else []) + ["当前视图", "整个项目"]
    v = rk_ask("text-replace", TITLE, "多组替换写在下面的大框里，一行一组，写成「旧=新」，从上到下依次替换。替换前会先列出命中的文字。", [
        ("scope", "范围", "combo", scopes[0], scopes),
        ("find", "查找", "text", ""),
        ("repl", "替换为（留空 = 删掉）", "text", ""),
        ("more", "更多组（可不填）", "memo", ""),
        ("case", "区分大小写", "check", False),
        ("whole", "整段文字完全相同才替换", "check", False)], None, "预览", fresh=("scope",))
    if v is None:
        return
    pairs = [(v["find"], v["repl"])] if v["find"] else []
    for ln in v["more"].replace("\r", "").split("\n"):
        if "=" in ln and ln.split("=", 1)[0]:
            pairs.append(tuple(ln.split("=", 1)))
    if not pairs:
        forms.alert("请填要查找的文字。", title=TITLE)
        return
    if v["scope"] in ("当前视图", "整个项目"):
        col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if v["scope"] == "当前视图" else DB.FilteredElementCollector(doc)
        notes = list(col.OfClass(DB.TextNote))
    if not notes:
        forms.alert("没有找到文字注释。", title=TITLE)
        return
    plan = []
    for t in notes:
        old = (t.Text or "").rstrip("\r")
        new, n = old, 0
        for a, b in pairs:
            new, k = replace_text(new, a, b, v["case"], v["whole"])
            n += k
        if n and new != old:
            plan.append((t, new, n))
    if not plan:
        forms.alert("没有文字包含「{}」。".format("」「".join(a for a, _ in pairs[:5])), title=TITLE)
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
