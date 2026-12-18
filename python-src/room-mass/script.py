# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "房间生成\n体块"
__author__ = "tianheluo"
__doc__ = ("把房间按边界和高度拉伸成三维体块（DirectShape，类别为「常规模型」），可按房间名称或部门自动上色。\n"
           "用于方案阶段的功能分区三维展示、体量推敲、给业主看面积分布；体块写入房间名称、编号和面积，可做明细表。\n"
           "可选当前视图的房间或全部房间；再次运行会先删掉上次生成的体块。一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def outer_loop_index(loop_areas):
    """多个边界环里面积绝对值最大的是外轮廓。"""
    best, idx = -1.0, 0
    for i, a in enumerate(loop_areas):
        if abs(a) > best:
            best, idx = abs(a), i
    return idx


def polygon_area(pts):
    """平面多边形有向面积（逆时针为正）。"""
    s = 0.0
    n = len(pts)
    for i in range(n):
        x0, y0 = pts[i]
        x1, y1 = pts[(i + 1) % n]
        s += x0 * y1 - x1 * y0
    return s / 2.0


def color_for(key, palette):
    """同一个值总是同一种颜色（按出现顺序分配）。"""
    if key not in palette["map"]:
        cols = palette["colors"]
        palette["map"][key] = cols[len(palette["map"]) % len(cols)]
    return palette["map"][key]


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "房间生成体块"
TAG = "THL_ROOM_MASS"
COLORS = [(230, 25, 75), (60, 180, 75), (255, 225, 25), (0, 130, 200), (245, 130, 48), (145, 30, 180),
          (70, 240, 240), (240, 50, 230), (210, 245, 60), (250, 190, 212), (0, 128, 128), (170, 110, 40)]


def room_solid(room, height):
    opt = DB.SpatialElementBoundaryOptions()
    loops = room.GetBoundarySegments(opt)
    if loops is None or loops.Count == 0:
        return None
    curve_loops = []
    for segs in loops:
        cl = DB.CurveLoop()
        for s in segs:
            c = s.GetCurve()
            cl.Append(c)
        curve_loops.append(cl)
    pts = []
    areas = []
    for cl in curve_loops:
        p = [(c.GetEndPoint(0).X, c.GetEndPoint(0).Y) for c in cl]
        areas.append(polygon_area(p))
    outer = outer_loop_index(areas)
    ordered = [curve_loops[outer]] + [cl for i, cl in enumerate(curve_loops) if i != outer]
    return DB.GeometryCreationUtilities.CreateExtrusionGeometry(List[DB.CurveLoop](ordered), DB.XYZ.BasisZ, height)


def main():
    doc = revit.doc
    scope = forms.CommandSwitchWindow.show(["当前视图的房间", "全部房间"], message=TITLE)
    if not scope:
        return
    col = DB.FilteredElementCollector(doc, doc.ActiveView.Id) if scope.startswith("当前") else DB.FilteredElementCollector(doc)
    rooms = [r for r in col.OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType() if r.Area > 0]
    if not rooms:
        forms.alert("没有已放置、面积大于 0 的房间。", title=TITLE)
        return
    by = forms.CommandSwitchWindow.show(["按房间名称上色", "按部门上色", "不上色"], message="{} 个房间".format(len(rooms)))
    if not by:
        return
    old = [e.Id for e in DB.FilteredElementCollector(doc).OfClass(DB.DirectShape)
           if (e.ApplicationDataId or "") == TAG]
    ok, bad = 0, []
    pal = {"map": {}, "colors": COLORS}
    view = doc.ActiveView
    solid_id = None
    for f in DB.FilteredElementCollector(doc).OfClass(DB.FillPatternElement):
        if f.GetFillPattern().IsSolidFill:
            solid_id = f.Id
            break
    with revit.Transaction(TITLE):
        if old:
            doc.Delete(List[DB.ElementId](old))
        for r in rooms:
            try:
                h = r.UnboundedHeight
                if h <= 0:
                    h = 3000 / 304.8
                solid = room_solid(r, h)
                if solid is None:
                    raise Exception("房间边界读不到")
                ds = DB.DirectShape.CreateElement(doc, DB.ElementId(DB.BuiltInCategory.OST_GenericModel))
                ds.ApplicationId = "Tianheluo"
                ds.ApplicationDataId = TAG
                ds.SetShape(List[DB.GeometryObject]([solid]))
                name = r.get_Parameter(DB.BuiltInParameter.ROOM_NAME).AsString() or ""
                num = r.Number or ""
                if hasattr(ds, "SetName"):
                    ds.SetName("{} {}".format(num, name).strip())
                cm = ds.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
                if cm is not None:
                    cm.Set("{} {}｜{:.2f} m²".format(num, name, r.Area * 0.09290304).strip())
                mk = ds.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
                if mk is not None:
                    mk.Set(num)
                if by != "不上色":
                    key = name
                    if by == "按部门上色":
                        dp = r.get_Parameter(DB.BuiltInParameter.ROOM_DEPARTMENT)
                        key = (dp.AsString() if dp is not None else "") or "<无部门>"
                    rgb = color_for(key, pal)
                    ogs = DB.OverrideGraphicSettings()
                    c = DB.Color(*rgb)
                    ogs.SetProjectionLineColor(c)
                    if solid_id is not None:
                        if hasattr(ogs, "SetSurfaceForegroundPatternColor"):
                            ogs.SetSurfaceForegroundPatternId(solid_id)
                            ogs.SetSurfaceForegroundPatternColor(c)
                        else:
                            ogs.SetProjectionFillPatternId(solid_id)
                            ogs.SetProjectionFillColor(c)
                    ogs.SetSurfaceTransparency(30)
                    view.SetElementOverrides(ds.Id, ogs)
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(r.Number, ex))
    msg = "已生成 {} 个房间体块{}。".format(ok, "（替换了上次的 {} 个）".format(len(old)) if old else "")
    msg += "\n房间编号写在「标记」，名称和面积写在「注释」，可做常规模型明细表。"
    if by != "不上色":
        msg += "\n颜色只在当前视图「{}」里生效。".format(view.Name)
    if bad:
        msg += "\n\n失败 {} 个：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
