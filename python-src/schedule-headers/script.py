# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "明细表\n表头批量改"
__author__ = "tianheluo"
__doc__ = ("一次改多张明细表的列标题：查找替换（如「Length」→「长度」）、按对照表文件批量改，或者把列标题恢复成参数原名。\n"
           "勾选要改的明细表，先预览改动数量，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_map(text):
    """对照表：每行「旧标题=新标题」或「旧标题,新标题」或用制表符分隔；# 开头和空行忽略。"""
    out = {}
    for raw in text.splitlines():
        line = raw.strip().lstrip("\ufeff")
        if not line or line.startswith("#"):
            continue
        for sep in ("=", "\t", ",", "，"):
            if sep in line:
                a, b = line.split(sep, 1)
                if a.strip():
                    out[a.strip()] = b.strip()
                break
    return out


def new_heading(old, field_name, mode, arg):
    """mode: 'replace' arg=[(找, 换)…] / 'affix' arg=(前缀, 后缀) / 'map' arg=dict / 'reset'。没有变化返回 None。"""
    if mode == "replace":
        new = old
        for a, b in arg:
            new = new.replace(a, b) if a else new
    elif mode == "affix":
        new = (arg[0] if not old.startswith(arg[0]) else "") + old + (arg[1] if not old.endswith(arg[1]) else "")
    elif mode == "map":
        new = arg.get(old.strip(), old)
    else:
        new = field_name
    return None if new == old else new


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

TITLE = "明细表表头批量改"


def main():
    doc = revit.doc
    scheds = {}
    for s in DB.FilteredElementCollector(doc).OfClass(DB.ViewSchedule):
        if s.IsTemplate or getattr(s, "IsTitleblockRevisionSchedule", False) or getattr(s, "IsInternalKeynoteSchedule", False):
            continue
        scheds[s.Name] = s
    if not scheds:
        forms.alert("模型里没有明细表。", title=TITLE)
        return
    modes = ["查找替换", "整个标题对照着改", "按对照表文件改", "加前缀、后缀", "恢复成参数原名"]
    c = rk_ask("schedule-headers", TITLE, "对照写在大框里，一行一条，写成「旧=新」。下一步勾选明细表，改之前会先看示例。", [
        ("mode", "怎么改列标题", "combo", modes[0], modes),
        ("map", "旧=新", "memo", ""),
        ("pre", "前缀", "text", ""),
        ("suf", "后缀", "text", ""),
        ("hid", "隐藏的列也改", "check", True)], None, "下一步")
    if c is None:
        return
    mode = c["mode"]
    if mode in modes[:2]:
        lines = [x for x in c["map"].replace("\r", "").split("\n") if "=" in x and x.split("=", 1)[0]]
        if not lines:
            forms.alert("请在大框里至少写一行「旧=新」。", title=TITLE)
            return
        m, arg = ("replace", [tuple(x.split("=", 1)) for x in lines]) if mode == modes[0] else ("map", parse_map(c["map"]))
    elif mode == modes[3]:
        if not c["pre"] and not c["suf"]:
            forms.alert("请填前缀或后缀。", title=TITLE)
            return
        m, arg = "affix", (c["pre"], c["suf"])
    elif mode == modes[2]:
        path = forms.pick_file(file_ext="txt")
        if not path:
            return
        import io
        with io.open(path, "r", encoding="utf-8-sig") as f:
            arg = parse_map(f.read())
        if not arg:
            forms.alert("对照表里没有读到「旧=新」这样的行。", title=TITLE)
            return
        m = "map"
    else:
        m, arg = "reset", None
    picked = forms.SelectFromList.show(sorted(scheds), title="勾选要改的明细表", multiselect=True, button_name="预览")
    if not picked:
        return
    plan = []
    for n in picked:
        d = scheds[n].Definition
        for i in range(d.GetFieldCount()):
            fld = d.GetField(i)
            if fld.IsHidden and not c["hid"]:
                continue
            try:
                fname = fld.GetName()
            except Exception:
                fname = fld.ColumnHeading
            new = new_heading(fld.ColumnHeading or "", fname, m, arg)
            if new is not None:
                plan.append((n, fld, new))
    if not plan:
        forms.alert("没有需要改的列标题。", title=TITLE)
        return
    msg = "{} 张明细表，共 {} 个列标题要改。\n\n示例：\n".format(len(set(p[0] for p in plan)), len(plan))
    msg += "\n".join("{}：{} → {}".format(n, f.ColumnHeading, new) for n, f, new in plan[:10])
    if not forms.alert(msg + "\n\n现在修改吗？", title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for n, fld, new in plan:
            try:
                fld.ColumnHeading = new
                ok += 1
            except Exception:
                pass
    forms.alert("已改 {} 个列标题。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
