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


def bump(text, step, first=False):
    """把文字里最后一个（first=True 时第一个）整数加 step，保留前导零位数；没有数字或结果为负返回 None。"""
    m = (re.search(r"(\d+)", text or "") if first else LAST_NUM.search(text or ""))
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

TITLE = "文字编号递增"


def main():
    doc = revit.doc
    notes = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    notes = [n for n in notes if isinstance(n, DB.TextNote)]
    if not notes:
        forms.alert("请先选中要改的文字注释。", title=TITLE)
        return
    modes = ["全部加同一个数", "按位置依次递增：在原数字上加", "按位置依次编号：从起始号开始"]
    orders = ["先从上到下，再从左到右", "先从左到右，再从上到下"]
    which = ["最后一个数字", "第一个数字"]
    c = rk_ask("text-increment", TITLE, "选中 {} 个文字。补零位数保持不变，例如 A-09 加 1 是 A-10。".format(len(notes)), [
        ("mode", "怎么改", "combo", modes[0], modes),
        ("step", "步长（可以是负数）", "text", "1"),
        ("start", "起始号（依次编号时用）", "text", "1"),
        ("order", "按位置的顺序", "combo", orders[0], orders),
        ("tol", "同一行的允许偏差（图纸 mm）", "text", "2"),
        ("which", "改文字里的", "combo", which[0], which)], {"step": (-100000, 100000), "start": (0, 1000000), "tol": (0.1, 100)}, "修改")
    if c is None:
        return
    mode, step, first = modes.index(c["mode"]), int(c["step"]), c["which"] == which[1]
    if mode:
        v = doc.ActiveView
        pts = []
        for n in notes:
            q = n.Coord - v.Origin
            x, y = q.DotProduct(v.RightDirection), q.DotProduct(v.UpDirection)
            pts.append((x, y) if c["order"] == orders[0] else (-y, -x))      # 换轴后同一个排序就是先左右、后上下
        notes = [notes[i] for i in reading_order(pts, c["tol"] / 304.8 * v.Scale)]
    plan, skip = [], 0
    for i, n in enumerate(notes):
        s = n.Text.rstrip("\r")
        k = step * (i + 1) if mode == 1 else step
        if mode == 2:
            m = re.search(r"(\d+)", s) if first else LAST_NUM.search(s)
            k = int(c["start"]) + step * len(plan) - int(m.group(1)) if m else 0
        new = bump(s, k, first)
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
