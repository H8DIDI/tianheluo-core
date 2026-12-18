# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "照明功率\n密度计算"
__author__ = "tianheluo"
__doc__ = ("按房间（或空间）汇总灯具功率，算出照明功率密度 LPD（W/m²），和限值比较，超标的标出来。\n"
           "灯具功率取「视在负荷」，也可以选灯具上的其他功率参数；限值可以统一填一个数，也可以按房间名称关键字分别设置（如 办公=8、走廊=3.5）。\n"
           "结果导出 CSV，超标房间可选中。只读，不修改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_limits(text):
    """「办公=8, 走廊=3.5, 默认=9」→ ({关键字: 限值}, 默认限值或 None)。分隔符可用逗号、分号、换行。"""
    import re
    rules, default = {}, None
    for part in re.split(r"[,，;；\n]+", text or ""):
        if "=" not in part:
            part = part.strip()
            if part:
                try:
                    default = float(part)
                except ValueError:
                    pass
            continue
        k, v = part.split("=", 1)
        k = k.strip()
        try:
            v = float(v.strip())
        except ValueError:
            continue
        if k in ("默认", "其他", "*"):
            default = v
        elif k:
            rules[k] = v
    return rules, default


def limit_for(name, rules, default):
    """房间名包含的关键字里取最长的那个（更具体）。"""
    best = None
    for k in rules:
        if k in name and (best is None or len(k) > len(best)):
            best = k
    return rules[best] if best is not None else default


def lpd(watts, area_m2):
    return watts / area_m2 if area_m2 > 1e-9 else None


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
import os
import codecs
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "照明功率密度计算"
SQFT2M2 = 0.09290304


def watts_of(e, pname):
    p = None
    if pname == "视在负荷":
        p = e.get_Parameter(DB.BuiltInParameter.RBS_ELEC_APPARENT_LOAD)
    if p is None:
        p = e.LookupParameter(pname)
        if p is None:
            t = e.Document.GetElement(e.GetTypeId())
            p = t.LookupParameter(pname) if t is not None else None
    if p is None or not p.HasValue:
        return 0.0
    if p.StorageType == DB.StorageType.Double:
        s = p.AsValueString() or ""
        import re
        m = re.search(r"-?\d+(?:\.\d+)?", s.replace(",", ""))
        if m:
            v = float(m.group(0))
            if "kW" in s or "kVA" in s:
                v *= 1000.0
            return v
        return p.AsDouble()
    if p.StorageType == DB.StorageType.Integer:
        return float(p.AsInteger())
    try:
        return float((p.AsString() or "0").strip())
    except ValueError:
        return 0.0


def main():
    doc = revit.doc
    lights = list(DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_LightingFixtures)
                  .WhereElementIsNotElementType())
    if not lights:
        forms.alert("模型里没有灯具（照明设备）。", title=TITLE)
        return
    use_space = forms.CommandSwitchWindow.show(["按房间", "按空间（机电模型）"], message="{} 个灯具".format(len(lights)))
    if not use_space:
        return
    use_space = use_space.startswith("按空间")
    names = set(["视在负荷"])
    for p in lights[0].Parameters:
        if p.StorageType in (DB.StorageType.Double, DB.StorageType.Integer):
            names.add(p.Definition.Name)
    t0 = doc.GetElement(lights[0].GetTypeId())
    if t0 is not None:
        for p in t0.Parameters:
            if p.StorageType in (DB.StorageType.Double, DB.StorageType.Integer):
                names.add(p.Definition.Name)
    pname = forms.SelectFromList.show(sorted(names), title="灯具功率取哪个参数（单位 W）", button_name="下一步")
    if not pname:
        return
    text = forms.ask_for_string(default="办公=8, 会议=8, 走廊=3.5, 卫生间=5, 默认=9", title=TITLE,
                                prompt="LPD 限值（W/m²）：按房间名关键字设置，或只填一个数作为统一限值")
    if text is None:
        return
    rules, default = parse_limits(text)
    phase = doc.Phases[doc.Phases.Size - 1]
    acc = {}
    unplaced = 0
    for f in lights:
        sp = None
        try:
            sp = f.get_Space(phase) if use_space else f.get_Room(phase)
            if sp is None and not use_space:
                lp = f.Location.Point if isinstance(f.Location, DB.LocationPoint) else None
                if lp is not None:
                    sp = doc.GetRoomAtPoint(lp - DB.XYZ(0, 0, 0.5), phase)
        except Exception:
            sp = None
        if sp is None:
            unplaced += 1
            continue
        k = thl_eid(sp.Id)
        if k not in acc:
            acc[k] = [sp, 0.0, 0]
        acc[k][1] += watts_of(f, pname)
        acc[k][2] += 1
    if not acc:
        forms.alert("灯具都没落在任何{}里。".format("空间" if use_space else "房间"), title=TITLE)
        return
    rows = []
    for sp, w, n in acc.values():
        area = sp.Area * SQFT2M2
        name = sp.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or ""
        d = lpd(w, area)
        lim = limit_for(name, rules, default)
        over = d is not None and lim is not None and d > lim + 1e-9
        rows.append((sp, sp.Number or "", name, area, n, w, d, lim, over))
    rows.sort(key=lambda r: (not r[8], r[1]))
    out = os.path.join(os.path.expanduser("~"), "Desktop", "照明功率密度.csv")
    try:
        with codecs.open(out, "w", "utf-8-sig") as fo:
            fo.write("编号,名称,面积m2,灯具数,功率W,LPD W/m2,限值,是否超标\n")
            for r in rows:
                fo.write('"{}","{}",{:.2f},{},{:.1f},{},{},{}\n'.format(
                    r[1], r[2], r[3], r[4], r[5], "" if r[6] is None else "{:.2f}".format(r[6]),
                    "" if r[7] is None else r[7], "超标" if r[8] else ""))
    except Exception:
        out = "（CSV 未能写到桌面）"
    over = [r for r in rows if r[8]]
    msg = "{} 个{}有灯具，{} 个超标。{}\n明细：{}".format(
        len(rows), "空间" if use_space else "房间", len(over),
        "\n另有 {} 个灯具不在任何房间里。".format(unplaced) if unplaced else "", out)
    if over and forms.alert(msg + "\n\n选中超标的{}吗？".format("空间" if use_space else "房间"), title=TITLE, yes=True, no=True):
        revit.uidoc.Selection.SetElementIds(List[DB.ElementId]([r[0].Id for r in over]))
    elif not over:
        forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
