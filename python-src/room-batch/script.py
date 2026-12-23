# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间清单\n批量创建"
__author__ = "tianheluo"
__doc__ = ("把房间清单（txt/csv，每行「编号,名称」，可再加一列部门）一次建成「未放置」的房间，之后在平面里用「放置房间」从下拉列表直接点放，编号名称不用再手敲。\n"
           "也可以勾选楼层，把每层围合好的区域自动全部放上房间，按位置从上到下、从左到右编号。\n"
           "已有同编号的房间会跳过；先预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_rooms(text):
    """每行：编号,名称[,部门]；分隔符认 逗号/中文逗号/制表符；# 开头、空行、表头（编号 或 Number 开头）忽略。
    返回 (rows, bad)：rows=[(编号,名称,部门)]，同编号只留第一行；bad=[(行号, 原文)]。"""
    rows, bad, seen = [], [], set()
    for i, raw in enumerate(text.splitlines()):
        line = raw.strip().lstrip("\ufeff")
        if not line or line.startswith("#"):
            continue
        for sep in ("\t", ",", "，"):
            if sep in line:
                parts = [p.strip() for p in line.split(sep)]
                break
        else:
            parts = [line]
        if parts[0] in ("编号", "房间编号", "Number"):
            continue
        if len(parts) < 2 or not parts[0] or not parts[1]:
            bad.append((i + 1, raw))
            continue
        if parts[0] in seen:
            continue
        seen.add(parts[0])
        rows.append((parts[0], parts[1], parts[2] if len(parts) > 2 else ""))
    return rows, bad


def reading_order(pts, row):
    """按看图的顺序排：先上后下，同一排（高差不超过 row）从左到右。pts=[(键, x, y)]，返回键的列表。"""
    rest, out = sorted(pts, key=lambda p: -p[2]), []
    while rest:
        top = rest[0][2]
        line = [p for p in rest if top - p[2] <= row]
        rest = rest[len(line):]
        out += [p[0] for p in sorted(line, key=lambda p: p[1])]
    return out


def make_numbers(prefix, count, used, digits=2):
    """前缀加流水号，跳过已经用掉的编号。used 会被更新。"""
    out, i = [], 0
    while len(out) < count:
        i += 1
        n = prefix + str(i).zfill(digits)
        if n not in used:
            used.add(n)
            out.append(n)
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

TITLE = "房间清单批量创建"
NUMS = ["楼层序号 + 流水号，如 301、302", "标高名 + 流水号，如 F3-01", "用 Revit 自动给的编号"]


def room_numbers(doc):
    have = set()
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms):
        try:
            have.add(r.Number)
        except Exception:
            pass
    return have


def auto_place(doc):
    """勾选的楼层里，还没有房间的围合区域全部放上房间。"""
    levels = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.Elevation)
    labels = ["{}（{:.3f}）".format(l.Name, l.Elevation * 0.3048) for l in levels]
    pick = forms.SelectFromList.show(labels, title="在哪些楼层自动放房间（可多选）", multiselect=True, button_name="下一步")
    if not pick:
        return
    phs = [p.Name for p in doc.Phases]
    c = rk_ask("room-batch-auto", TITLE, "在 %d 个楼层里自动放房间，已有房间的区域不动。" % len(pick), [
        ("amin", "小于多少平方米的不要", "text", "2"), ("num", "房间怎么编号", "combo", NUMS[0], NUMS),
        ("name", "房间名称（可空）", "text", ""), ("phase", "阶段", "combo", phs[-1], phs)], {"amin": (0, 100000)}, "下一步", ("name", "phase"))
    if c is None:
        return
    amin, num = c["amin"] / 0.09290304, c["num"]
    phase = [p for p in doc.Phases if p.Name == c["phase"]][0]
    if not forms.alert("在 {} 个楼层里放房间，阶段「{}」。已有房间的区域不动。继续吗？".format(len(pick), phase.Name), title=TITLE, yes=True, no=True):
        return
    lines, total = [], 0
    with revit.Transaction(TITLE + "：自动放房间"):
        for lab in pick:
            lv = levels[labels.index(lab)]
            sub = DB.SubTransaction(doc)
            sub.Start()
            try:
                made = [doc.GetElement(i) for i in doc.Create.NewRooms2(lv, phase)]
                doc.Regenerate()
                small = [r for r in made if r.Area < amin]
                keep = [r for r in made if r.Area >= amin]
                for r in small:
                    doc.Delete(r.Id)
                if c["name"].strip():
                    for r in keep:
                        r.Name = c["name"].strip()
                if not num.startswith("用 Revit") and keep:
                    pts = [(k, r.Location.Point.X, r.Location.Point.Y) for k, r in enumerate(keep)]
                    order = reading_order(pts, 2000 / 304.8)
                    for k, r in enumerate(keep):
                        r.Number = "~thl{}-{}".format(thl_eid(lv.Id), k)      # 先腾开，免得和自动编号撞上
                    used = room_numbers(doc)
                    floors = [l for l in levels if l.Elevation > -0.01]
                    if num.startswith("标高名"):
                        prefix = lv.Name + "-"
                    elif lv.Elevation > -0.01:
                        prefix = str([l.Id for l in floors].index(lv.Id) + 1)
                    else:
                        under = [l for l in levels if l.Elevation <= -0.01]
                        prefix = "B" + str(len(under) - [l.Id for l in under].index(lv.Id))
                    for k, n in zip(order, make_numbers(prefix, len(keep), used)):
                        keep[k].Number = n
                sub.Commit()
                total += len(keep)
                lines.append("{}：放了 {} 个".format(lv.Name, len(keep)) + ("，太小没放的 {} 个".format(len(small)) if small else ""))
            except Exception as ex:
                if sub.HasStarted() and not sub.HasEnded():
                    sub.RollBack()
                lines.append("{}：没有放成，{}".format(lv.Name, ex))
    forms.alert("一共放了 {} 个房间。\n".format(total) + "\n".join(lines[:25]) + "\n\n没放上的区域多半没有围合好。不满意可以 Ctrl+Z 撤销。", title=TITLE)


def main():
    doc = revit.doc
    mode = forms.CommandSwitchWindow.show(["按清单文件建未放置的房间", "在各楼层的围合区域里自动放房间"], message=TITLE)
    if not mode:
        return
    if mode.startswith("在各楼层"):
        auto_place(doc)
        return
    path = forms.pick_file(file_ext="txt") or None
    if not path:
        return
    import io
    try:
        with io.open(path, "r", encoding="utf-8-sig") as f:
            text = f.read()
    except UnicodeDecodeError:
        with io.open(path, "r", encoding="gbk") as f:
            text = f.read()
    rows, bad = parse_rooms(text)
    if not rows:
        forms.alert("没读到房间。每行写「编号,名称」，例如：\n101,办公室\n102,会议室", title=TITLE)
        return
    have = room_numbers(doc)
    todo = [r for r in rows if r[0] not in have]
    phases = list(doc.Phases)
    phase = phases[-1]
    msg = "清单 {} 个房间：新建 {} 个，已存在跳过 {} 个。".format(len(rows), len(todo), len(rows) - len(todo))
    if bad:
        msg += "\n格式不对的行：" + "、".join(str(b[0]) for b in bad[:20])
    if not todo:
        forms.alert(msg, title=TITLE)
        return
    msg += "\n房间建在阶段「{}」，是未放置状态。".format(phase.Name)
    if not forms.alert(msg + "\n\n现在创建吗？", title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for num, name, dept in todo:
            try:
                r = doc.Create.NewRoom(phase)
                r.Number = num
                p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
                if p is not None:
                    p.Set(name)
                if dept:
                    p = r.get_Parameter(DB.BuiltInParameter.ROOM_DEPARTMENT)
                    if p is not None and not p.IsReadOnly:
                        p.Set(dept)
                ok += 1
            except Exception:
                pass
    forms.alert("已创建 {} 个未放置房间。在平面里用「房间」命令，从属性栏的下拉列表里选它们放置。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
