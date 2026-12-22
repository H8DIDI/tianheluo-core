# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "图面文字\n导出翻译回写"
__author__ = "tianheluo"
__doc__ = ("把项目里的文字注释、图名、视图标题、房间名导出成 Excel，填好译文再一次写回来。\n"
           "相同的文字只列一行，译文可以替换原文，也可以加在原文下面做成双语图。\n"
           "也适合请人统一校对：在 Excel 里改好再导回；写回前先列清单。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def norm(s):
    return s.replace("\r\n", "\n").replace("\r", "\n").replace("\v", "\n").strip()


def combine(old, new, both):
    """both=True 时译文加在原文下一行；已经加过的不重复加。"""
    a, b = norm(old), norm(new)
    if not b or a == b:
        return a
    if not both:
        return b
    return a if a.endswith("\n" + b) else a + "\n" + b


def group(items):
    """items: [(种类, 文字, 对象)] → [(种类, 文字, [对象])]，按出现先后；空文字不要。"""
    idx, out = {}, []
    for k, t, o in items:
        t = norm(t or "")
        if not t:
            continue
        if (k, t) not in idx:
            idx[k, t] = len(out)
            out.append((k, t, []))
        out[idx[k, t]][2].append(o)
    return out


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
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

TITLE = "图面文字导出翻译回写"
B = DB.BuiltInParameter


def par(e, bip):
    p = e.get_Parameter(bip)
    return p if p is not None and p.StorageType == DB.StorageType.String and not p.IsReadOnly else None


def collect(doc):
    out = []
    for n in DB.FilteredElementCollector(doc).OfClass(DB.TextNote):
        out.append(("文字注释", n.Text, n))
    for s in rk_sheets(doc):
        out.append(("图纸名称", s.Name, s))
    for v in rk_views(doc):
        p = par(v, B.VIEW_DESCRIPTION)
        if p is not None and p.AsString():
            out.append(("图纸上的标题", p.AsString(), v))
    for bic in (DB.BuiltInCategory.OST_Rooms, DB.BuiltInCategory.OST_Areas):
        for r in DB.FilteredElementCollector(doc).OfCategory(bic).WhereElementIsNotElementType():
            p = par(r, B.ROOM_NAME)
            if p is not None:
                out.append(("房间面积名称", p.AsString(), r))
    for d in DB.FilteredElementCollector(doc).OfClass(DB.Dimension):
        for q in (list(d.Segments) if d.NumberOfSegments > 1 else [d]):
            for a in ("Above", "Below", "Prefix", "Suffix", "ValueOverride"):
                try:
                    t = getattr(q, a)
                except Exception:
                    t = None
                if t:
                    out.append(("尺寸上的文字", t, (q, a)))
    return group(out)


def put(k, o, text):
    if k == "文字注释":
        o.Text = text.replace("\n", "\r")
    elif k == "图纸名称":
        o.Name = text.replace("\n", " ")
    elif k == "图纸上的标题":
        par(o, B.VIEW_DESCRIPTION).Set(text.replace("\n", " "))
    elif k == "房间面积名称":
        par(o, B.ROOM_NAME).Set(text.replace("\n", " "))
    else:
        setattr(o[0], o[1], text.replace("\n", " "))


def do_export():
    doc = revit.doc
    gs = collect(doc)
    if not gs:
        forms.alert("项目里没有图面文字。", title=TITLE)
        return
    path = forms.save_file(file_ext="xlsx", default_name="图面文字_%s.xlsx" % rk_safe_file(doc.Title), title="保存到")
    if not path:
        return
    xlsx_write(path, [("图面文字", [["种类（不要改）", "原文（不要改）", "译文 / 改成", "出现次数"]] + [[k, t, "", len(o)] for k, t, o in gs], {"widths": [16, 60, 60, 10]})])
    forms.alert("已导出 %d 条不同的文字。把第三列填好，再运行本插件选「导回」。空着的不会改。\n%s" % (len(gs), path), title=TITLE)


def do_import():
    doc = revit.doc
    path = forms.pick_file(file_ext="xlsx", title="选填好的 Excel")
    if not path:
        return
    want = {}
    for row in xlsx_read(path)[0][1][1:]:
        if len(row) >= 3 and ("%s" % row[2]).strip():
            want[row[0], norm("%s" % row[1])] = "%s" % row[2]
    if not want:
        forms.alert("第三列都是空的，没有要写回的内容。", title=TITLE)
        return
    ways = ["替换原文", "加在原文下面（双语）"]
    w = forms.CommandSwitchWindow.show(ways, message="译文怎么写")
    if not w:
        return
    jobs, rows = [], []
    for k, t, objs in collect(doc):
        if (k, t) in want:
            n = combine(t, want[k, t], w == ways[1])
            if n != t:
                rows.append([k, t.replace("\n", " ⏎ "), n.replace("\n", " ⏎ "), "%d" % len(objs)])
                jobs += [(k, o, n) for o in objs]
    if not jobs:
        forms.alert("模型里没有找到和 Excel 原文一致的文字，或已经写过了。", title=TITLE)
        return
    if not ui_preview(TITLE, "将改 %d 处。文字注释里单独加粗、变色的个别字，写回后会恢复成统一格式。" % len(jobs), [("种类", 110), ("原文", 330), ("改成", 330), ("处", 50)], rows, ok_text="写回"):
        return
    done, bad = rk_each(doc, "写回图面文字", jobs, lambda j: put(j[0], j[1], j[2]), lambda j: "%s「%s」" % (j[0], j[2][:16]))
    rk_report(TITLE, "写回了 %d 处。" % len(done), bad, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("导出到 Excel", do_export), ("从 Excel 导回", do_import)])


if __name__ == "__main__":
    main()
