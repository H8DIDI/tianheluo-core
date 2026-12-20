# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间清单\n批量创建"
__author__ = "tianheluo"
__doc__ = ("把房间清单（txt/csv，每行「编号,名称」，可再加一列部门）一次建成「未放置」的房间，之后在平面里用「放置房间」从下拉列表直接点放，编号名称不用再手敲。\n"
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


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "房间清单批量创建"


def main():
    doc = revit.doc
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
    have = set()
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms):
        try:
            have.add(r.Number)
        except Exception:
            pass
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
