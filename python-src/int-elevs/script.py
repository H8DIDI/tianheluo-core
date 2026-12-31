# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间室内\n立面一键生成"
__author__ = "tianheluo"
__doc__ = ("在平面里给选中的房间（不选就从列表勾选）每间放一个立面符号、一次建好朝四个方向的室内立面，裁剪框按房间大小收好，视图名自动起成「101 办公室-北」这样。\n"
           "需要在楼层平面里运行；可选立面类型、比例和视图样板；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def facing(dx, dy):
    """视线方向（看向哪边）→ 北/东/南/西（项目北，y 向上为北）。"""
    if abs(dx) >= abs(dy):
        return "东" if dx > 0 else "西"
    return "北" if dy > 0 else "南"


def unique_name(base, taken):
    """taken 是已有视图名集合；重名时加 (2)、(3)…，并把新名字加进 taken。"""
    name = base
    i = 2
    while name in taken:
        name = "{}({})".format(base, i)
        i += 1
    taken.add(name)
    return name


def extent(points, margin):
    """裁剪坐标系里的二维点 → (minx, miny, maxx, maxy)，四周加 margin。"""
    xs = [p[0] for p in points]
    ys = [p[1] for p in points]
    return min(xs) - margin, min(ys) - margin, max(xs) + margin, max(ys) + margin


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
# @include _shared/look.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "房间室内立面一键生成"
NO_TPL = "（不套样板）"


def room_label(r):
    p = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME)
    return "{} {}".format(r.Number or "", p.AsString() if p is not None else "").strip()


def main():
    doc = revit.doc
    plan = doc.ActiveView
    if plan.ViewType != DB.ViewType.FloorPlan:
        forms.alert("请在楼层平面里运行。", title=TITLE)
        return
    rooms = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    rooms = [r for r in rooms if isinstance(r, DB.SpatialElement) and r.Area > 0]
    if not rooms:
        allr = [r for r in DB.FilteredElementCollector(doc, plan.Id).OfCategory(DB.BuiltInCategory.OST_Rooms)
                if r.Area > 0]
        if not allr:
            forms.alert("当前平面里没有已放置的房间。", title=TITLE)
            return
        labels = sorted(set(room_label(r) for r in allr))
        picked = forms.SelectFromList.show(labels, title="勾选要出室内立面的房间", multiselect=True, button_name="下一步")
        if not picked:
            return
        rooms = [r for r in allr if room_label(r) in picked]
    vfts = [t for t in DB.FilteredElementCollector(doc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.Elevation]
    if not vfts:
        forms.alert("项目里没有立面视图类型。", title=TITLE)
        return
    names = [DB.Element.Name.GetValue(t) for t in vfts]
    tpls = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.ViewSection) if v.IsTemplate]
    c = rk_ask("int-elevs", TITLE, "给 %d 个房间生成室内立面。立面类型优先选「室内立面」。" % len(rooms), [
        ("type", "立面类型", "combo", names[0], names), ("scale", "比例 1:", "edit", "50", ["20", "25", "30", "50", "100"]),
        ("tpl", "视图样板", "combo", NO_TPL, [NO_TPL] + sorted(v.Name for v in tpls)),
        ("margin", "裁剪框外扩（毫米）", "text", "300"),
        ("name", "视图名（{房间}、{朝向}）", "text", "{房间}-{朝向}")], {"scale": (1, 10000), "margin": (0, 100000)}, "生成")
    if c is None:
        return
    vft = vfts[names.index(c["type"])]
    scale, margin = int(c["scale"]), c["margin"] / RK_FT
    tpl = ([v for v in tpls if v.Name == c["tpl"]] or [None])[0]
    pat = c["name"].strip() or "{房间}-{朝向}"
    taken = set(v.Name for v in DB.FilteredElementCollector(doc).OfClass(DB.View))
    made, bad = 0, []
    with revit.Transaction(TITLE):
        for r in rooms:
            bb = r.get_BoundingBox(None)
            if bb is None:
                bad.append(room_label(r))
                continue
            o = (bb.Min + bb.Max) * 0.5
            o = DB.XYZ(o.X, o.Y, plan.GenLevel.Elevation if plan.GenLevel is not None else o.Z)
            try:
                m = DB.ElevationMarker.CreateElevationMarker(doc, vft.Id, o, scale)
            except Exception:
                bad.append(room_label(r))
                continue
            for i in range(4):
                try:
                    v = m.CreateElevation(doc, plan.Id, i)
                except Exception:
                    continue
                look = v.ViewDirection.Negate()
                v.Name = unique_name(rk_view_name(pat.replace("{房间}", room_label(r)).replace("{朝向}", facing(look.X, look.Y))), taken)
                try:
                    cb = v.CropBox
                    inv = cb.Transform.Inverse
                    pts = []
                    for x in (bb.Min.X, bb.Max.X):
                        for y in (bb.Min.Y, bb.Max.Y):
                            for z in (bb.Min.Z, bb.Max.Z):
                                q = inv.OfPoint(DB.XYZ(x, y, z))
                                pts.append((q.X, q.Y))
                    x0, y0, x1, y1 = extent(pts, margin)
                    cb.Min = DB.XYZ(x0, y0, cb.Min.Z)
                    cb.Max = DB.XYZ(x1, y1, cb.Max.Z)
                    v.CropBox = cb
                    v.CropBoxActive = True
                except Exception:
                    pass
                if tpl is not None:
                    try:
                        v.ViewTemplateId = tpl.Id
                    except Exception:
                        pass
                made += 1
    msg = "已为 {} 个房间生成 {} 个室内立面。".format(len(rooms) - len(bad), made)
    if bad:
        msg += "\n没生成的房间：" + "、".join(bad[:20])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
