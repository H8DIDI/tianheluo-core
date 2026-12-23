# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "构件贴面\n落位"
__author__ = "tianheluo"
__doc__ = ("选中的族构件（灯具、设备、吊架、井盖等）沿竖直方向「打一条射线」，自动贴到上方的板底/天花，或落到下方的楼板/基础/地形顶面。\n"
           "可选包括链接模型里的楼板；找不到面的构件原地不动并列出。先预览「将移动 N 个，平均移动多少」再确认；一个事务，Ctrl+Z 可撤销。\n"
           "射线用模型里一个三维视图来计算：在该三维视图里被隐藏的楼板不参与。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def plan_dz(direction, bottom_z, top_z, hit_dist, ray_start_z, gap=0.0):
    """direction: 'up' / 'down'。射线从 ray_start_z 出发，打到的面在 hit_dist 远处。
    返回构件应移动的竖向距离（向上为正）：贴上面 = 构件顶面到达该面（留 gap），落下面 = 底面到达该面。"""
    if direction == 'up':
        face_z = ray_start_z + hit_dist
        return (face_z - gap) - top_z
    face_z = ray_start_z - hit_dist
    return (face_z + gap) - bottom_z


def summary(dzs):
    """dzs: [英尺]。返回 (个数, 平均毫米, 最大毫米)。"""
    if not dzs:
        return 0, 0.0, 0.0
    mm = [abs(d) * 304.8 for d in dzs]
    return len(mm), sum(mm) / len(mm), max(mm)


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "构件贴面落位"
UP = "向上贴：顶面贴到上方板底 / 天花"
DOWN = "向下落：底面落到下方楼板 / 基础 / 地形"
EPS = 0.01  # 英尺，射线起点离开构件表面一点点，避免打到自己


def _targets(beam):
    cats = [DB.BuiltInCategory.OST_Floors, DB.BuiltInCategory.OST_Ceilings, DB.BuiltInCategory.OST_Roofs,
            DB.BuiltInCategory.OST_StructuralFoundation]
    if beam:
        cats.append(DB.BuiltInCategory.OST_StructuralFraming)
    for name in ("OST_Toposolid", "OST_Topography"):
        b = thl_bic_by_name(name)
        if b is not None:
            cats.append(b)
    return List[DB.BuiltInCategory](cats)


def _view3d(doc):
    """射线用的三维视图：当前是正交三维视图就用它，否则优先默认三维视图「{3D}/{三维}」，
    再选没开剖面框的。用户自己的三维视图常隐藏了楼板或开了剖面框，射线会打不到面。"""
    v = doc.ActiveView
    if isinstance(v, DB.View3D) and not v.IsTemplate and not v.IsPerspective:
        return v
    cands = [x for x in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not x.IsTemplate and not x.IsPerspective]
    if not cands:
        return None

    def rank(x):
        name = x.Name or ""
        default = name.startswith("{") and name.endswith("}")
        return (0 if default else 1, 1 if x.IsSectionBoxActive else 0)
    return sorted(cands, key=rank)[0]


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if isinstance(e, DB.FamilyInstance) and hasattr(e.Location, 'Point')]
    if not sel:
        forms.alert("请先选中要贴面的族构件（点式放置的族，例如灯具、设备、吊架）。", title=TITLE)
        return
    v3 = _view3d(doc)
    if v3 is None:
        forms.alert("模型里没有可用的正交三维视图。请先建一个默认三维视图再运行。", title=TITLE)
        return
    c = rk_ask("snap-to-face", TITLE, "已选 %d 个构件。按三维视图「%s」里看得见的面计算。" % (len(sel), v3.Name), [
        ("mode", "往哪边贴", "combo", UP, [UP, DOWN]), ("gap", "离开面的距离（毫米）", "text", "0"),
        ("far", "最多移动（毫米，0 = 不限）", "text", "0"), ("links", "也贴到链接模型里的面", "check", False),
        ("beam", "也贴到梁（不勾只认板、天花、屋顶、基础、地形）", "check", True)], {"gap": (-100000, 100000), "far": (0, 1000000)}, "下一步")
    if c is None:
        return
    mode, gap, links = c["mode"], c["gap"] / RK_FT, c["links"]
    direction = 'up' if mode == UP else 'down'
    ri = DB.ReferenceIntersector(DB.ElementMulticategoryFilter(_targets(c["beam"])), DB.FindReferenceTarget.Face, v3)
    ri.FindReferencesInRevitLinks = bool(links)
    vec = DB.XYZ(0, 0, 1) if direction == 'up' else DB.XYZ(0, 0, -1)

    plans, miss = [], []
    for e in sel:
        bb = e.get_BoundingBox(None)
        if bb is None:
            miss.append(thl_eid(e.Id))
            continue
        p = e.Location.Point
        z0 = bb.Max.Z + EPS if direction == 'up' else bb.Min.Z - EPS
        hit = ri.FindNearest(DB.XYZ(p.X, p.Y, z0), vec)
        if hit is None:
            miss.append(thl_eid(e.Id))
            continue
        dz = plan_dz(direction, bb.Min.Z, bb.Max.Z, hit.Proximity, z0, gap)
        if c["far"] and abs(dz) * RK_FT > c["far"]:
            miss.append(thl_eid(e.Id))
            continue
        if abs(dz) > 1e-6:
            plans.append((e, dz))
    n, avg, mx = summary([d for _, d in plans])
    if not plans:
        forms.alert("没有需要移动的构件。" + ("\n找不到面的：{} 个".format(len(miss)) if miss else ""), title=TITLE)
        return
    msg = "将移动 {} 个构件，平均 {:.0f} mm，最大 {:.0f} mm。\n（按三维视图「{}」计算，那里隐藏的楼板不参与）".format(n, avg, mx, v3.Name)
    if miss:
        msg += "\n另有 {} 个在该方向上找不到面（或超过最多移动距离），保持不动。".format(len(miss))
    if not forms.alert(msg + "\n\n继续吗？", title=TITLE, yes=True, no=True):
        return
    ok, bad = 0, []
    with revit.Transaction(TITLE):
        for e, dz in plans:
            try:
                DB.ElementTransformUtils.MoveElement(doc, e.Id, DB.XYZ(0, 0, dz))
                ok += 1
            except Exception as ex:
                bad.append("{}：{}".format(thl_eid(e.Id), ex))
    out = "完成：移动 {} 个。".format(ok)
    if bad:
        out += "\n失败 {} 个（多半是被主体约束或锁定）：\n".format(len(bad)) + "\n".join(bad[:10])
    if miss:
        out += "\n找不到面的构件 ID：" + ", ".join(str(m) for m in miss[:20])
    forms.alert(out, title=TITLE)


if __name__ == "__main__":
    main()
