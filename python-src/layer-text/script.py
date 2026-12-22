# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构造做法\n写成文字"
__author__ = "tianheluo"
__doc__ = ("把墙、楼板、屋顶、天花板的多层构造写成文字，存到类型参数里，做法表和标记直接能用。\n"
           "每层一行，格式可改，如「1. 20厚水泥砂浆」；可选从外到内或从内到外。\n"
           "改了构造再跑一次就更新；也能把全部构造层导出成 Excel。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def num(v):
    s = "%.1f" % v
    return s[:-2] if s.endswith(".0") else s


def layer_text(layers, fmt, sep, rev=False, skip_membrane=True):
    """layers: [(厚度mm, 材质, 功能, 是否核心)]，从外到内。fmt 可用 {序号}{厚度}{材质}{功能}。"""
    ls = [l for l in layers if not (skip_membrane and l[0] <= 0.0001)]
    if rev:
        ls = ls[::-1]
    out = []
    for i, (t, m, fn, core) in enumerate(ls):
        out.append(fmt.replace("{序号}", "%d" % (i + 1)).replace("{厚度}", num(t)).replace("{材质}", m or "未指定材质").replace("{功能}", fn))
    return sep.join(out)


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

TITLE = "构造做法写成文字"
FN = {"Structure": "结构", "Substrate": "衬底", "Insulation": "保温", "Finish1": "面层1", "Finish2": "面层2", "Membrane": "涂膜", "StructuralDeck": "压型板"}


def types(doc):
    out = []
    for cls in (DB.WallType, DB.FloorType, DB.RoofType, DB.CeilingType):
        for t in DB.FilteredElementCollector(doc).OfClass(cls):
            cs = t.GetCompoundStructure()
            if cs is not None and cs.LayerCount:
                out.append((t, cs))
    return out


def layers(doc, cs):
    out = []
    a, b = cs.GetFirstCoreLayerIndex(), cs.GetLastCoreLayerIndex()
    for i, l in enumerate(cs.GetLayers()):
        out.append((l.Width * RK_FT, rk_name(doc.GetElement(l.MaterialId)), FN.get("%s" % l.Function, "%s" % l.Function), a <= i <= b))
    return out


def main():
    doc = revit.doc
    ts = [] if doc.IsFamilyDocument else types(doc)
    if not ts:
        forms.alert("没有带构造层的墙、楼板、屋顶或天花板类型。", title=TITLE)
        return
    ts.sort(key=lambda t: (rk_cat(t[0]), natural_key(rk_name(t[0]))))
    rows = []
    for t, cs in ts:
        ls = layers(doc, cs)
        rows.append(([rk_cat(t), rk_name(t), "%d" % len(ls), num(sum(l[0] for l in ls)), " / ".join("%s %s" % (num(l[0]), l[1]) for l in ls)], (t, cs)))
    act, pick = rk_table(TITLE, "勾选要写做法文字的类型，或导出构造层清单。", [("类别", 80), ("类型", 260), ("层数", 50), ("总厚", 60), ("构造", 500)], rows, ["写成文字", "导出 Excel"])
    if not act or not pick:
        return
    if act == "导出 Excel":
        path = forms.save_file(file_ext="xlsx", default_name="构造层清单.xlsx", title="保存到")
        if not path:
            return
        out = [["类别", "类型", "层号（外→内）", "厚度 mm", "材质", "功能", "在核心层内"]]
        for t, cs in pick:
            for i, l in enumerate(layers(doc, cs)):
                out.append([rk_cat(t), rk_name(t), i + 1, round(l[0], 1), l[1], l[2], "是" if l[3] else ""])
        xlsx_write(path, [("构造层", out, {"widths": [10, 36, 14, 10, 36, 10, 12]})])
        forms.alert("已导出 %d 个类型：\n%s" % (len(pick), path), title=TITLE)
        return
    names = rk_pnames_types([t for t, _ in pick])
    if not names:
        forms.alert("这些类型没有共同的可写文字参数。可以先加一个文字类型参数（如「构造做法」）。", title=TITLE)
        return
    last = rk_load("layer-text", {})
    r = rk_form(TITLE, "格式里可用 {序号} {厚度} {材质} {功能}。墙从外侧数起，楼板和屋顶从上面数起。",
                [("p", "写到哪个类型参数", "combo", last.get("p", names[0]), names), ("fmt", "每层格式", "text", last.get("fmt", "{序号}. {厚度}厚{材质}")),
                 ("sep", "层与层之间", "combo", last.get("sep", "换行"), ["换行", "；", "、", " / "]), ("rev", "倒过来写（从内到外 / 从下到上）", "check", last.get("rev", False)),
                 ("skip", "不写零厚度的涂膜层", "check", last.get("skip", True))], ok="预览")
    if not r:
        return
    rk_save("layer-text", r)
    sep = "\r\n" if r["sep"] == "换行" else r["sep"]
    jobs = []
    for t, cs in pick:
        s = layer_text(layers(doc, cs), r["fmt"], sep, r["rev"], r["skip"])
        if rk_pstr(t.LookupParameter(r["p"])).replace("\r\n", "\n") != s.replace("\r\n", "\n"):
            jobs.append((t, s))
    if not jobs:
        forms.alert("文字都已经是最新的。", title=TITLE)
        return
    if not ui_preview(TITLE, "将更新 %d 个类型的「%s」。" % (len(jobs), r["p"]), [("类型", 240), ("原内容", 280), ("新内容", 300)],
                      [[rk_name(t), rk_pstr(t.LookupParameter(r["p"])).replace("\n", " ⏎ "), s.replace("\r\n", " ⏎ ")] for t, s in jobs], ok_text="写入"):
        return
    done, bad = rk_each(doc, TITLE, jobs, lambda j: rk_pset(j[0].LookupParameter(r["p"]), j[1]), lambda j: rk_name(j[0]))
    rk_report(TITLE, "已更新 %d 个类型。" % len(done), bad, "Ctrl+Z 可撤销。")


def rk_pnames_types(ts):
    """这些类型共同拥有的可写文字参数。"""
    common = None
    for t in ts:
        s = set(p.Definition.Name for p in t.Parameters if not p.IsReadOnly and p.StorageType == DB.StorageType.String)
        common = s if common is None else common & s
    return sorted(common or [], key=natural_key)


if __name__ == "__main__":
    main()
