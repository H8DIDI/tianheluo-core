# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "工作集\n归属检查"
__author__ = "tianheluo"
__doc__ = ("检查协同模型里构件是否放在了正确的工作集：CAD 链接/导入、轴网标高、Revit 链接、范围框和参照平面各归一个指定工作集，"
           "并找出误放在这些专用工作集里的普通模型构件。\n"
           "列出问题和数量，导出 CSV；确认后把放错的「专用对象」一键移到指定工作集（普通构件只报告不自动移）。\n"
           "只适用于启用了工作共享的模型。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def guess_workset(names, keys):
    """在已有工作集名里按关键字找默认值（不区分大小写），找不到返回 None。"""
    for k in keys:
        for n in names:
            if k.lower() in n.lower():
                return n
    return None


def find_issues(items, rules, special_ws):
    """items: [(id, 种类, 当前工作集名)]；种类为 rules 的键或 'model'（普通构件）。
    rules: {种类: 应在的工作集名或 None(不检查)}；special_ws: 专用工作集名集合。
    返回 [(id, 种类, 当前, 应在 或 None, 可自动修复)]。"""
    out = []
    for i, kind, ws in items:
        if kind == "model":
            if ws in special_ws:
                out.append((i, kind, ws, None, False))
            continue
        want = rules.get(kind)
        if want and ws != want:
            out.append((i, kind, ws, want, True))
    return out


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
import codecs
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "工作集归属检查"
KINDS = [("cad", "CAD 链接 / 导入", ["dwg", "cad", "链接", "link"]),
         ("datum", "轴网和标高", ["轴网", "标高", "level", "grid", "共享"]),
         ("rvt", "Revit 链接", ["rvt", "链接", "link"]),
         ("ref", "范围框和参照平面", ["范围", "参照", "scope", "reference"])]


def kind_of(e):
    if isinstance(e, DB.ImportInstance):
        return "cad"
    if isinstance(e, (DB.Grid, DB.Level)):
        return "datum"
    if isinstance(e, DB.RevitLinkInstance):
        return "rvt"
    if isinstance(e, DB.ReferencePlane):
        return "ref"
    c = e.Category
    if c is not None and thl_bic(c) == DB.BuiltInCategory.OST_VolumeOfInterest:
        return "ref"
    if c is not None and c.CategoryType == DB.CategoryType.Model and not e.ViewSpecific:
        return "model"
    return None


def main():
    doc = revit.doc
    if not doc.IsWorkshared:
        forms.alert("当前模型没有启用工作共享，没有工作集可查。", title=TITLE)
        return
    wss = list(DB.FilteredWorksetCollector(doc).OfKind(DB.WorksetKind.UserWorkset))
    names = sorted(w.Name for w in wss)
    id_of = dict((w.Name, w.Id) for w in wss)
    rules = {}
    for key, label, guess in KINDS:
        g = guess_workset(names, guess)
        opts = ["（不检查）"] + names
        pick = forms.SelectFromList.show(opts, title="{} 应放在哪个工作集{}".format(label, "（建议：{}）".format(g) if g else ""),
                                         button_name="下一步")
        if pick is None:
            return
        rules[key] = None if pick == "（不检查）" else pick
    special = set(v for v in rules.values() if v)
    items = []
    elems = {}
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        try:
            k = kind_of(e)
            if k is None:
                continue
            ws = doc.GetWorksetTable().GetWorkset(e.WorksetId)
            if ws is None or ws.Kind != DB.WorksetKind.UserWorkset:
                continue
            i = thl_eid(e.Id)
            items.append((i, k, ws.Name))
            elems[i] = e
        except Exception:
            continue
    issues = find_issues(items, rules, special)
    if not issues:
        forms.alert("工作集归属没有问题（查了 {} 个对象）。".format(len(items)), title=TITLE)
        return
    label = dict((k, l) for k, l, _ in KINDS)
    label["model"] = "普通构件"
    out = os.path.join(os.path.expanduser("~"), "Desktop", "工作集检查.csv")
    try:
        with codecs.open(out, "w", "utf-8-sig") as f:
            f.write("ID,种类,类别,当前工作集,应在工作集,处理\n")
            for i, k, cur, want, fix in issues:
                c = elems[i].Category.Name if elems[i].Category is not None else ""
                f.write('{},{},"{}","{}","{}",{}\n'.format(i, label[k], c, cur, want or "（不应在专用工作集）",
                                                        "可自动移动" if fix else "请人工处理"))
    except Exception:
        out = "（CSV 未能写到桌面）"
    fixable = [x for x in issues if x[4]]
    msg = "发现 {} 处问题：{} 个专用对象放错工作集（可自动移动），{} 个普通构件放进了专用工作集（只报告）。\n明细：{}".format(
        len(issues), len(fixable), len(issues) - len(fixable), out)
    if not fixable or not forms.alert(msg + "\n\n现在把 {} 个专用对象移到指定工作集吗？".format(len(fixable)),
                                      title=TITLE, yes=True, no=True):
        if not fixable:
            forms.alert(msg, title=TITLE)
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for i, k, cur, want, _ in fixable:
            try:
                p = elems[i].get_Parameter(DB.BuiltInParameter.ELEM_PARTITION_PARAM)
                p.Set(id_of[want].IntegerValue)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(i, ex))
    msg = "已移动 {} 个对象。".format(ok)
    if bad:
        msg += "\n失败 {} 个（可能被别人借用，请同步后重试）：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
