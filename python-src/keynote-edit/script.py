# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "注释记号\n表编辑"
__author__ = "tianheluo"
__doc__ = ("在 Revit 里直接改注释记号文件：搜索、增删、改编号和文字，保存后自动重新载入。\n"
           "每条记号被多少类型和材质用着一眼可见；改编号时下级条目和模型里用到的一起改。\n"
           "保存前自动备份原文件，编号重复、上级不存在会拦下来。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse(text):
    """注释记号文本 → (头部注释行, [[编号, 文字, 上级]])。"""
    head, rows = [], []
    for ln in text.replace("\r\n", "\n").replace("\r", "\n").split("\n"):
        if not ln.strip():
            continue
        if ln.startswith("#"):
            head.append(ln)
            continue
        p = [x.strip() for x in ln.split("\t")]
        rows.append([p[0], p[1] if len(p) > 1 else "", p[2] if len(p) > 2 else ""])
    return head, rows


def dump(head, rows):
    return "\r\n".join(list(head) + ["\t".join(r).rstrip("\t") if not r[2] else "\t".join(r) for r in rows]) + "\r\n"


def problems(rows):
    out, seen = [], set()
    keys = set(r[0] for r in rows)
    up = dict((r[0], r[2]) for r in rows)
    for k, t, p in rows:
        if not k:
            out.append("有一条没有编号：%s" % t)
        elif k in seen:
            out.append("编号重复：%s" % k)
        seen.add(k)
        if "\t" in k + t or "\n" in k + t:
            out.append("%s 里有制表符或换行" % k)
        if p and p not in keys:
            out.append("%s 的上级 %s 不存在" % (k, p))
    for k in up:
        a, n = k, 0
        while up.get(a) and n <= len(up):
            a, n = up[a], n + 1
        if n > len(up):
            out.append("%s 的上下级绕成了圈" % k)
    return out


def tree(rows):
    """按上下级排好：[(层级, 行)]；找不到上级的放在最后。"""
    kids = {}
    keys = set(r[0] for r in rows)
    for r in rows:
        kids.setdefault(r[2] if r[2] in keys else "", []).append(r)
    out, done = [], set()

    def walk(p, d):
        for r in kids.get(p, []):
            if id(r) in done:
                continue
            done.add(id(r))
            out.append((d, r))
            if r[0]:
                walk(r[0], d + 1)
    walk("", 0)
    return out + [(0, r) for r in rows if id(r) not in done]


def rename(rows, old, new):
    """改编号，下级的「上级」跟着改。"""
    for r in rows:
        if r[0] == old:
            r[0] = new
        if r[2] == old:
            r[2] = new


# ============================================================
# Revit
# ============================================================
import os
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
import io
import datetime

TITLE = "注释记号表编辑"


def file_of(doc, tab):
    ref = DB.ExternalFileUtils.GetExternalFileReference(doc, tab.Id)
    if ref is None:
        return None
    p = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(ref.GetAbsolutePath())
    return p if p and os.path.exists(p) else None


def read(path):
    with io.open(path, "rb") as f:
        b = f.read()
    for bom, enc in ((b"\xff\xfe", "utf-16"), (b"\xfe\xff", "utf-16"), (b"\xef\xbb\xbf", "utf-8-sig")):
        if b.startswith(bom):
            return b.decode(enc), enc
    try:
        return b.decode("utf-8"), "utf-8-sig"
    except UnicodeDecodeError:
        return "%s" % System.Text.Encoding.Default.GetString(System.Array[System.Byte](bytearray(b))), "utf-16"


def users(doc):
    """编号 → 用到它的类型和材质。"""
    out = {}
    bip = DB.BuiltInParameter.KEYNOTE_PARAM
    for col in (DB.FilteredElementCollector(doc).WhereElementIsElementType(), DB.FilteredElementCollector(doc).OfClass(DB.Material)):
        for e in col:
            p = e.get_Parameter(bip)
            if p is not None and p.StorageType == DB.StorageType.String and p.AsString():
                out.setdefault(p.AsString(), []).append(p)
    return out


def edit(row, rows):
    r = rk_form(TITLE, "", [("k", "编号", "text", row[0]), ("t", "文字", "text", row[1]), ("p", "上级编号（可空）", "edit", row[2], [""] + [x[0] for x in rows if x is not row])], ok="确定")
    return [r["k"].strip(), r["t"].strip(), r["p"].strip()] if r else None


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    tab = DB.KeynoteTable.GetKeynoteTable(doc)
    path = file_of(doc, tab)
    if path is None:
        forms.alert("项目没有指定本地的注释记号文件，或文件找不到。\n请先在「注释 → 注释记号 → 注释记号设置」里指定一个 txt 文件。", title=TITLE)
        return
    text, enc = read(path)
    head, rows = parse(text)
    use = users(doc)
    moved, dirty = {}, False
    old_of = lambda k: moved.get(k, k)
    while True:
        tb = [(["　" * d + r[0], r[1], r[2], "%d" % len(use.get(old_of(r[0]), []))], r) for d, r in tree(rows)]
        act, pick = rk_table(TITLE, "%s%s\n双击一行修改。" % (path, "　（有未保存的修改）" if dirty else ""), [("编号", 170), ("文字", 520), ("上级", 110), ("用到次数", 70)], tb, ["修改", "新增", "删除", "保存并载入"])
        if act is None:
            if not dirty or rk_yes("修改还没有保存，确定不要了吗？", TITLE):
                return
            continue
        if act == "修改" and pick:
            row = pick[0]
            n = edit(row, rows)
            if n:
                if n[0] != row[0]:
                    k0 = row[0]
                    moved[n[0]] = old_of(k0)
                    rename(rows, k0, n[0])
                row[:] = n
                dirty = True
        elif act == "新增":
            n = edit(["", "", pick[0][0] if pick else ""], rows)
            if n:
                rows.append(n)
                dirty = True
        elif act == "删除" and pick:
            u = sum(len(use.get(old_of(r[0]), [])) for r in pick)
            if rk_yes("删除 %d 条？%s" % (len(pick), "\n其中有记号正被 %d 个类型或材质使用，删掉后它们的注释记号会显示不出文字。" % u if u else ""), TITLE):
                gone = set(id(r) for r in pick)
                rows = [r for r in rows if id(r) not in gone]
                dirty = True
        elif act == "保存并载入":
            bad = problems(rows)
            if bad:
                rk_report(TITLE, "还不能保存：", bad)
                continue
            bak = "%s.%s.bak" % (path, datetime.datetime.now().strftime("%Y%m%d-%H%M%S"))
            try:
                System.IO.File.Copy(path, bak)
                with io.open(path, "w", encoding=enc, newline="") as f:
                    f.write(dump(head, rows))
            except Exception as ex:
                forms.alert("写不进文件（可能是只读，或别人正开着）：\n%s\n%s" % (path, rk_err(ex)), title=TITLE)
                continue
            n = 0
            keys = set(r[0] for r in rows)
            with RkTx(doc, TITLE):
                for new, old in moved.items():
                    if new in keys and new != old:
                        for p in use.get(old, []):
                            if not p.IsReadOnly and p.Set(new):
                                n += 1
                res = DB.KeyBasedTreeEntriesLoadResults()
                tab.Reload(res)
            forms.alert("已保存 %d 条并重新载入。%s\n原文件备份在：\n%s" % (len(rows), "\n模型里有 %d 处跟着换了编号。" % n if n else "", bak), title=TITLE)
            return


if __name__ == "__main__":
    main()
