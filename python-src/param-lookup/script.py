# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "对照表\n填参数"
__author__ = "tianheluo"
__doc__ = ("按对照表批量填参数：A 参数是什么值，B 参数就填什么。比如「类型名称 → 材料编码」「系统类型 → 管道颜色」。\n"
           "第一步导出 A 参数的全部不同值到 CSV（第二列留空给你填）；在 Excel 里填好后第二步读回，按表写入 B 参数。\n"
           "表里没有的值不动；写入前预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_table(lines):
    """CSV 行（第一行表头）→ {键: 值}。支持带引号的字段；值为空的行忽略。"""
    import csv
    out = {}
    rows = list(csv.reader(lines))
    for r in rows[1:]:
        if len(r) < 2:
            continue
        k, v = r[0].strip(), r[1].strip()
        if v != "":
            out[k] = v
    return out


def plan_writes(items, table):
    """items: [(id, 源值, 目标当前值)] → [(id, 新值)]，只包括表里有、且和现值不同的。"""
    out = []
    for i, src, cur in items:
        if src in table and table[src] != cur:
            out.append((i, table[src]))
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import io
import codecs
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "对照表填参数"


def pstr(e, name):
    doc = e.Document
    if name in ("类型名称", "Type Name"):
        t = doc.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    p = e.LookupParameter(name)
    if p is None:
        t = doc.GetElement(e.GetTypeId())
        p = t.LookupParameter(name) if t is not None else None
    if p is None or not p.HasValue:
        return ""
    if p.StorageType == DB.StorageType.String:
        return p.AsString() or ""
    if p.StorageType == DB.StorageType.ElementId:
        el = doc.GetElement(p.AsElementId())
        return el.Name if el is not None else ""
    return p.AsValueString() or ""


def q(s):
    return '"' + (s or "").replace('"', '""') + '"'


def main():
    doc = revit.doc
    cats = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model:
            cats.setdefault(e.Category.Name, []).append(e)
    cat = forms.SelectFromList.show(sorted(cats), title="处理哪个类别", button_name="下一步")
    if not cat:
        return
    elems = cats[cat]
    names = set(["类型名称"])
    for p in elems[0].Parameters:
        names.add(p.Definition.Name)
    t0 = doc.GetElement(elems[0].GetTypeId())
    if t0 is not None:
        for p in t0.Parameters:
            names.add(p.Definition.Name)
    src = forms.SelectFromList.show(sorted(names), title="A：按哪个参数查表", button_name="下一步")
    if not src:
        return
    writable = sorted(p.Definition.Name for p in elems[0].Parameters
                      if not p.IsReadOnly and p.StorageType == DB.StorageType.String)
    dst = forms.SelectFromList.show(writable, title="B：写入哪个参数（文字型实例参数）", button_name="下一步")
    if not dst:
        return
    step = forms.CommandSwitchWindow.show(["① 导出对照表模板", "② 读入对照表并写入"], message="{} → {}".format(src, dst))
    if not step:
        return
    if step.startswith("①"):
        path = forms.save_file(file_ext="csv", default_name="对照表_{}_{}.csv".format(src, dst))
        if not path:
            return
        counts = {}
        for e in elems:
            v = pstr(e, src)
            counts[v] = counts.get(v, 0) + 1
        with codecs.open(path, "w", "utf-8-sig") as f:
            f.write("{},{},数量\n".format(q(src), q(dst)))
            for v in sorted(counts):
                f.write("{},,{}\n".format(q(v), counts[v]))
        forms.alert("已导出 {} 个不同值：\n{}\n\n在第二列填好要写入的值，保存后运行「② 读入对照表」。".format(len(counts), path), title=TITLE)
        return
    path = forms.pick_file(file_ext="csv")
    if not path:
        return
    with io.open(path, "r", encoding="utf-8-sig") as f:
        table = parse_table(f.read().splitlines())
    items = [(e, pstr(e, src), pstr(e, dst)) for e in elems]
    plan = plan_writes([(i, s, c) for i, s, c in items], table)
    if not plan:
        forms.alert("对照表里有 {} 条，但没有需要改的构件（值相同或表里没有）。".format(len(table)), title=TITLE)
        return
    prev = "\n".join("{}  {} → {}".format(thl_eid(e.Id), pstr(e, src), v) for e, v in plan[:15])
    if not forms.alert("将改写 {} 个构件的「{}」：\n{}".format(len(plan), dst, prev), title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for e, v in plan:
            try:
                e.LookupParameter(dst).Set(v)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    msg = "已写入 {} 个。".format(ok)
    if bad:
        msg += "\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
