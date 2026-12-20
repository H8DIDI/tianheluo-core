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
    """mode: 'replace' arg=(找, 换) / 'map' arg=dict / 'reset'。没有变化返回 None。"""
    if mode == "replace":
        a, b = arg
        new = old.replace(a, b) if a else old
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
from pyrevit import revit, DB, forms

# @include _shared/compat.py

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
    mode = forms.CommandSwitchWindow.show(["查找替换", "按对照表文件改", "恢复成参数原名"], message="怎么改列标题")
    if not mode:
        return
    if mode == "查找替换":
        a = forms.ask_for_string(prompt="查找的文字", title=TITLE)
        if not a:
            return
        b = forms.ask_for_string(default="", prompt="替换成（可留空）", title=TITLE)
        if b is None:
            return
        m, arg = "replace", (a, b)
    elif mode == "按对照表文件改":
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
