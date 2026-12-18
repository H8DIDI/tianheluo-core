# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型变化\n对比"
__author__ = "tianheluo"
__doc__ = ("收到合作方的新版模型，不知道改了哪里？先给旧模型拍一个「快照」（保存为 .json 文件），打开新模型后再「对比」。\n"
           "按构件 ID 比较类别、族类型、位置和全部实例参数，列出新增、删除、修改的构件，导出 CSV 明细，"
           "并可在当前视图里把新增标绿、修改标橙后选中。只读模型（着色除外，着色一个事务、可撤销）。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def diff_snapshots(old, new):
    """old/new: {id字符串: {"cat":..,"type":..,"loc":[x,y,z],"p":{参数名: 值}}}。
    返回 (新增id列表, 删除id列表, {id: [变化说明...]})。"""
    added = sorted(set(new) - set(old), key=_k)
    removed = sorted(set(old) - set(new), key=_k)
    changed = {}
    for i in set(old) & set(new):
        a, b = old[i], new[i]
        notes = []
        if a.get("type") != b.get("type"):
            notes.append("类型：{} → {}".format(a.get("type"), b.get("type")))
        if moved(a.get("loc"), b.get("loc")):
            notes.append("位置移动 {:.0f} mm".format(dist(a.get("loc"), b.get("loc")) * 304.8))
        pa, pb = a.get("p", {}), b.get("p", {})
        for n in sorted(set(pa) | set(pb)):
            if pa.get(n) != pb.get(n):
                notes.append("{}：{} → {}".format(n, pa.get(n, "<无>"), pb.get(n, "<无>")))
        if notes:
            changed[i] = notes
    return added, removed, changed


def _k(s):
    try:
        return (0, int(s))
    except ValueError:
        return (1, s)


def dist(a, b):
    if not a or not b:
        return 0.0
    return sum((x - y) ** 2 for x, y in zip(a, b)) ** 0.5


def moved(a, b, tol=1.0 / 304.8):
    if (a is None) != (b is None):
        return True
    return dist(a, b) > tol


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
import json
import codecs
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "模型变化对比"
SKIP = ("编辑者", "Edited by", "ID", "IFC")


def loc_of(e):
    try:
        lc = e.Location
        if isinstance(lc, DB.LocationPoint):
            p = lc.Point
            return [round(p.X, 4), round(p.Y, 4), round(p.Z, 4)]
        if isinstance(lc, DB.LocationCurve):
            c = lc.Curve
            p = (c.GetEndPoint(0) + c.GetEndPoint(1)) / 2.0
            return [round(p.X, 4), round(p.Y, 4), round(p.Z, 4)]
    except Exception:
        pass
    bb = e.get_BoundingBox(None)
    if bb is not None:
        p = (bb.Min + bb.Max) / 2.0
        return [round(p.X, 4), round(p.Y, 4), round(p.Z, 4)]
    return None


def params_of(e):
    out = {}
    for p in e.Parameters:
        n = p.Definition.Name
        if not p.HasValue or any(n.startswith(s) for s in SKIP):
            continue
        st = p.StorageType
        if st == DB.StorageType.String:
            v = p.AsString() or ""
        elif st == DB.StorageType.Double:
            v = p.AsValueString() or str(round(p.AsDouble(), 6))
        elif st == DB.StorageType.Integer:
            v = p.AsValueString() or str(p.AsInteger())
        elif st == DB.StorageType.ElementId:
            v = str(thl_eid(p.AsElementId()))
        else:
            continue
        out[n] = v
    return out


def snapshot(doc):
    snap = {}
    with forms.ProgressBar(title="正在读取构件…") as pb:
        elems = [e for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType()
                 if e.Category is not None and e.Category.CategoryType == DB.CategoryType.Model and not e.ViewSpecific]
        for k, e in enumerate(elems):
            t = doc.GetElement(e.GetTypeId())
            tn = ""
            if t is not None:
                tn = "{} : {}".format(getattr(t, "FamilyName", "") or "", revit.query.get_name(t))
            snap[str(thl_eid(e.Id))] = {"cat": e.Category.Name, "type": tn, "loc": loc_of(e), "p": params_of(e)}
            if k % 200 == 0:
                pb.update_progress(k, len(elems))
    return snap


def main():
    doc = revit.doc
    mode = forms.CommandSwitchWindow.show(["拍快照（旧模型）", "与快照对比（新模型）"], message=doc.Title)
    if not mode:
        return
    if mode.startswith("拍快照"):
        path = forms.save_file(file_ext="json", default_name="{}_快照.json".format(doc.Title))
        if not path:
            return
        snap = snapshot(doc)
        with codecs.open(path, "w", "utf-8") as f:
            json.dump({"title": doc.Title, "elements": snap}, f, ensure_ascii=False)
        forms.alert("已保存 {} 个构件的快照：\n{}".format(len(snap), path), title=TITLE)
        return
    path = forms.pick_file(file_ext="json")
    if not path:
        return
    with codecs.open(path, "r", "utf-8") as f:
        old = json.load(f)["elements"]
    new = snapshot(doc)
    added, removed, changed = diff_snapshots(old, new)
    out = os.path.splitext(path)[0] + "_对比结果.csv"
    with codecs.open(out, "w", "utf-8-sig") as f:
        f.write("变化,ID,类别,类型,说明\n")
        for i in added:
            f.write('新增,{},"{}","{}",\n'.format(i, new[i]["cat"], new[i]["type"]))
        for i in removed:
            f.write('删除,{},"{}","{}",\n'.format(i, old[i]["cat"], old[i]["type"]))
        for i in sorted(changed, key=_k):
            f.write('修改,{},"{}","{}","{}"\n'.format(i, new[i]["cat"], new[i]["type"],
                                                    "；".join(changed[i]).replace('"', '""')))
    msg = "新增 {} 个，删除 {} 个，修改 {} 个。\n明细已导出：{}".format(len(added), len(removed), len(changed), out)
    if not (added or changed):
        forms.alert(msg, title=TITLE)
        return
    if not forms.alert(msg + "\n\n在当前视图里把新增标绿、修改标橙，并选中它们吗？", title=TITLE, yes=True, no=True):
        return
    view = doc.ActiveView
    ids = []
    with revit.Transaction("标出模型变化"):
        for group, color in ((added, DB.Color(40, 180, 60)), (list(changed), DB.Color(245, 130, 0))):
            ogs = DB.OverrideGraphicSettings()
            ogs.SetProjectionLineColor(color)
            if hasattr(ogs, "SetProjectionLineWeight"):
                ogs.SetProjectionLineWeight(6)
            for i in group:
                eid = thl_make_eid(int(i))
                if doc.GetElement(eid) is None:
                    continue
                try:
                    view.SetElementOverrides(eid, ogs)
                    ids.append(eid)
                except Exception:
                    pass
    from System.Collections.Generic import List
    revit.uidoc.Selection.SetElementIds(List[DB.ElementId](ids))


if __name__ == "__main__":
    main()
