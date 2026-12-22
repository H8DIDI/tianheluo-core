# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "文字编号\n递增"
__author__ = "tianheluo"
__doc__ = ("选中一批文字注释，把每个文字里最后一个数字加上（或减去）指定步长，补零位数保持不变：「A-09」→「A-10」、「3F」→「4F」。复制出来的编号文字一次改好。\n"
           "先选中文字再运行，可选所有文字同加一个数，或按位置从上到下、从左到右依次递增；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re

LAST_NUM = re.compile(r"(\d+)(?!.*\d)", re.S)


def bump(text, step):
    """把文字里最后一个整数加 step，保留前导零位数；没有数字或结果为负返回 None。"""
    m = LAST_NUM.search(text or "")
    if not m:
        return None
    s = m.group(1)
    n = int(s) + step
    if n < 0:
        return None
    new = str(n)
    if s.startswith("0") and len(new) < len(s):
        new = new.zfill(len(s))
    return text[:m.start(1)] + new + text[m.end(1):]


def reading_order(points, row_tol):
    """points=[(x,y)] → 按「从上到下、同一行从左到右」排好的下标；y 相差不超过 row_tol 算同一行。"""
    idx = sorted(range(len(points)), key=lambda i: -points[i][1])
    rows = []
    for i in idx:
        if rows and abs(points[rows[-1][0]][1] - points[i][1]) <= row_tol:
            rows[-1].append(i)
        else:
            rows.append([i])
    out = []
    for r in rows:
        out.extend(sorted(r, key=lambda i: points[i][0]))
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "文字编号递增"


def main():
    doc = revit.doc
    notes = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    notes = [n for n in notes if isinstance(n, DB.TextNote)]
    if not notes:
        forms.alert("请先选中要改的文字注释。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(["全部加同一个数", "按位置依次递增（从上到下、从左到右）"], message="选中 {} 个文字".format(len(notes)))
    if not mode:
        return
    s = forms.ask_for_string(default="1", prompt="步长（可以是负数）", title=TITLE)
    try:
        step = int(s)
    except Exception:
        return
    if not mode.startswith("全部"):
        v = doc.ActiveView
        pts = []
        for n in notes:
            q = n.Coord - v.Origin
            pts.append((q.DotProduct(v.RightDirection), q.DotProduct(v.UpDirection)))
        notes = [notes[i] for i in reading_order(pts, 2.0 / 304.8 * v.Scale)]
    plan, skip = [], 0
    for i, n in enumerate(notes):
        k = step if mode.startswith("全部") else step * (i + 1)
        new = bump(n.Text.rstrip("\r"), k)
        if new is None:
            skip += 1
            continue
        plan.append((n, new))
    if not plan:
        forms.alert("选中的文字里没有可递增的数字。", title=TITLE)
        return
    ok = 0
    with revit.Transaction(TITLE):
        for n, new in plan:
            try:
                n.Text = new
                ok += 1
            except Exception:
                pass
    msg = "已改 {} 个文字。".format(ok)
    if skip:
        msg += "\n{} 个文字没有数字或会变成负数，跳过。".format(skip)
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
