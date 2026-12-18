# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型规则\n质检"
__author__ = "tianheluo"
__doc__ = ("一键跑一遍建筑/结构模型的常见质检规则（只读，不改模型），报审或出图前用。\n"
           "规则：未放置房间、未闭合房间、没放到图纸上的视图、镜像的门窗、墙顶部未约束、未使用的族类型/族、同名的项目参数、没有起始视图、Revit 警告汇总。\n"
           "结果先给汇总；可以选一条规则把对应构件在模型里选中，也可以把明细导出成 CSV（Excel 能直接打开）。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
LEVELS = {"error": "错误", "warn": "警告", "info": "提示"}


class Finding(object):
    def __init__(self, code, level, title):
        self.code, self.level, self.title = code, level, title
        self.items = []        # [(element_id_int 或 None, 说明)]

    def add(self, eid, note):
        self.items.append((eid, note))

    def label(self):
        return "[{}] {} {}：{} 处".format(self.code, LEVELS[self.level], self.title, len(self.items))


def duplicate_names(names):
    """返回出现不止一次的名字 → 次数（忽略大小写和首尾空格）。"""
    cnt, show = {}, {}
    for n in names:
        k = (n or "").strip().lower()
        cnt[k] = cnt.get(k, 0) + 1
        show.setdefault(k, n)
    return dict((show[k], c) for k, c in cnt.items() if c > 1)


def unused(all_ids, used_ids):
    u = set(used_ids)
    return [i for i in all_ids if i not in u]


def csv_rows(findings):
    out = [["规则", "级别", "说明", "元素ID", "明细"]]
    for f in findings:
        for eid, note in f.items:
            out.append([f.code, LEVELS[f.level], f.title, "" if eid is None else str(eid), note])
    return out


# ============================================================
# Revit
# ============================================================
import io
import csv
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "模型规则质检"
VIEW_TYPES_ON_SHEET = ("FloorPlan", "CeilingPlan", "Elevation", "Section", "Detail", "DraftingView",
                       "ThreeD", "EngineeringPlan", "AreaPlan", "Legend")


def _name(e):
    try:
        return revit.query.get_name(e)
    except Exception:
        return "?"


def check_rooms(doc):
    a = Finding("ARCH001", "error", "房间未放置")
    b = Finding("ARCH002", "error", "房间未闭合（有位置但面积为 0）")
    for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType():
        try:
            area = r.Area
        except Exception:
            continue
        if area > 1e-6:
            continue
        label = "{} {}".format(r.Number or "", _name(r))
        if r.Location is None:
            a.add(thl_eid(r.Id), label)
        else:
            b.add(thl_eid(r.Id), label)
    return [a, b]


def check_views(doc):
    f = Finding("SHRD004", "warn", "视图没有放到任何图纸上")
    placed = set()
    for vp in DB.FilteredElementCollector(doc).OfClass(DB.Viewport):
        placed.add(thl_eid(vp.ViewId))
    for v in DB.FilteredElementCollector(doc).OfClass(DB.View):
        if v.IsTemplate or str(v.ViewType) not in VIEW_TYPES_ON_SHEET:
            continue
        if isinstance(v, DB.View3D) and v.Name.startswith("{"):
            continue       # {3D} 之类的工作视图
        if thl_eid(v.Id) not in placed:
            f.add(thl_eid(v.Id), "{}：{}".format(v.ViewType, v.Name))
    return [f]


def check_mirrored(doc):
    f = Finding("SHRD003", "warn", "门窗被镜像")
    for bic in (DB.BuiltInCategory.OST_Doors, DB.BuiltInCategory.OST_Windows):
        for e in DB.FilteredElementCollector(doc).OfCategory(bic).OfClass(DB.FamilyInstance):
            if e.Mirrored:
                f.add(thl_eid(e.Id), "{} : {}".format(e.Symbol.FamilyName, _name(e.Symbol)))
    return [f]


def check_walls(doc):
    f = Finding("SHRD005", "warn", "墙顶部未约束到标高")
    for w in DB.FilteredElementCollector(doc).OfClass(DB.Wall):
        p = w.get_Parameter(DB.BuiltInParameter.WALL_HEIGHT_TYPE)
        if p is not None and p.AsElementId() == DB.ElementId.InvalidElementId:
            f.add(thl_eid(w.Id), _name(w))
    return [f]


def check_unused(doc):
    used = set()
    for e in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance):
        used.add(thl_eid(e.GetTypeId()))
    ft = Finding("SHRD002", "info", "族类型未使用")
    fa = Finding("SHRD001", "info", "族未使用（所有类型都没放置）")
    for fam in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        if fam.IsInPlace:
            continue
        sids = [thl_eid(i) for i in fam.GetFamilySymbolIds()]
        un = unused(sids, used)
        if sids and len(un) == len(sids):
            fa.add(thl_eid(fam.Id), fam.Name)
        else:
            for i in un:
                s = doc.GetElement(thl_make_eid(i))
                ft.add(i, "{} : {}".format(fam.Name, _name(s)))
    return [fa, ft]


def check_doc(doc):
    out = []
    names = []
    it = doc.ParameterBindings.ForwardIterator()
    while it.MoveNext():
        names.append(it.Key.Name)
    f = Finding("DOC004", "warn", "项目参数同名")
    for n, c in sorted(duplicate_names(names).items()):
        f.add(None, "「{}」出现 {} 次".format(n, c))
    out.append(f)
    g = Finding("DOC001", "info", "没有设置起始视图")
    try:
        if DB.StartingViewSettings.GetStartingViewSettings(doc).ViewId == DB.ElementId.InvalidElementId:
            g.add(None, doc.Title)
    except Exception:
        pass
    out.append(g)
    h = Finding("RVT001", "warn", "Revit 警告")
    try:
        groups = {}
        for w in doc.GetWarnings():
            d = w.GetDescriptionText()
            groups.setdefault(d, []).append(w)
        for d, ws in sorted(groups.items(), key=lambda kv: -len(kv[1])):
            ids = list(ws[0].GetFailingElements())
            h.add(thl_eid(ids[0]) if ids else None, "{}（{} 条）".format(d, len(ws)))
    except Exception:
        pass
    out.append(h)
    return out


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    findings = []
    steps = [check_rooms, check_views, check_mirrored, check_walls, check_unused, check_doc]
    with forms.ProgressBar(title=TITLE + "（{value}/{max_value}）") as pb:
        for i, fn in enumerate(steps):
            try:
                findings.extend(fn(doc))
            except Exception as ex:
                bad = Finding("ERR", "info", "规则运行失败：" + fn.__name__)
                bad.add(None, str(ex))
                findings.append(bad)
            pb.update_progress(i + 1, len(steps))
    hits = [f for f in findings if f.items]
    if not hits:
        forms.alert("全部规则通过，没有发现问题。", title=TITLE)
        return
    order = {"error": 0, "warn": 1, "info": 2}
    hits.sort(key=lambda f: (order[f.level], f.code))
    EXPORT = "导出明细 CSV"
    while True:
        labels = [f.label() for f in hits] + [EXPORT]
        pick = forms.SelectFromList.show(labels, title=TITLE + "：选一条把构件选中，或导出", button_name="确定")
        if not pick:
            return
        if pick == EXPORT:
            path = forms.save_file(file_ext='csv', default_name="模型质检.csv", title=TITLE)
            if path:
                with io.open(path, 'w', encoding='utf-8-sig', newline='') as fp:
                    csv.writer(fp).writerows(csv_rows(hits))
                forms.alert("已导出：\n" + path, title=TITLE)
            continue
        f = hits[labels.index(pick)]
        ids = [i for i, _ in f.items if i is not None and i >= 0 and doc.GetElement(thl_make_eid(i)) is not None]
        if not ids:
            forms.alert("这条规则针对整个文档，没有可选中的构件：\n" + "\n".join(n for _, n in f.items[:15]), title=TITLE)
            continue
        uidoc.Selection.SetElementIds(List[DB.ElementId]([thl_make_eid(i) for i in ids]))
        forms.alert("已选中 {} 个。可以关掉本窗口去模型里处理。".format(len(ids)), title=TITLE,
                    sub_msg="\n".join(n for _, n in f.items[:15]))
        return


if __name__ == "__main__":
    main()
