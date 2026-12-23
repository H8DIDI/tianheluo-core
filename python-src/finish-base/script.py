# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "饰面墙\n基层写入"
__author__ = "tianheluo"
__doc__ = ("找出每道饰面墙（抹灰、面砖、保温等单独建的薄墙）贴着的结构墙，把结构墙的某个参数（如「类型名称」「材质说明」）写进饰面墙的参数，"
           "装修做法表就能按基层分类。\n"
           "饰面墙按关键字识别（类型名或你指定参数里含「饰面」「抹灰」等）；贴合判断：两墙平行、间距不超过容差、平面上有重叠。\n"
           "先预览，一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math as _m


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1])


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1]


def _len(a):
    return _m.hypot(a[0], a[1])


def touching(fin, base, fin_half, base_half, tol):
    """fin/base: ((x0,y0),(x1,y1)) 墙中心线；*_half: 墙厚的一半。两墙平行、中心线距离≈两半厚之和(±tol)、沿线方向有重叠 → True。"""
    d1 = _sub(fin[1], fin[0])
    d2 = _sub(base[1], base[0])
    l1, l2 = _len(d1), _len(d2)
    if l1 < 1e-9 or l2 < 1e-9:
        return False
    u = (d1[0] / l1, d1[1] / l1)
    cross = abs(u[0] * d2[1] - u[1] * d2[0]) / l2
    if cross > 0.02:                       # 约 1.1° 以内算平行
        return False
    n = (-u[1], u[0])
    dist = abs(_dot(_sub(base[0], fin[0]), n))
    if abs(dist - (fin_half + base_half)) > tol:
        return False
    t0 = _dot(_sub(base[0], fin[0]), u)
    t1 = _dot(_sub(base[1], fin[0]), u)
    lo, hi = min(t0, t1), max(t0, t1)
    return min(hi, l1) - max(lo, 0.0) > tol


def is_finish(text, keywords):
    t = (text or "").lower()
    return any(k.lower() in t for k in keywords if k)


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
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "饰面墙基层写入"


def pstr(e, name):
    doc = e.Document
    if name == "类型名称":
        t = doc.GetElement(e.GetTypeId())
        return revit.query.get_name(t) if t is not None else ""
    p = e.LookupParameter(name)
    if p is None:
        t = doc.GetElement(e.GetTypeId())
        p = t.LookupParameter(name) if t is not None else None
    if p is None or not p.HasValue:
        return ""
    return (p.AsString() if p.StorageType == DB.StorageType.String else p.AsValueString()) or ""


def seg(w):
    c = w.Location.Curve
    a, b = c.GetEndPoint(0), c.GetEndPoint(1)
    return ((a.X, a.Y), (b.X, b.Y))


def main():
    doc = revit.doc

    def find(col):
        return [w for w in col.OfClass(DB.Wall) if isinstance(w.Location, DB.LocationCurve) and w.Location.Curve.IsBound
                and isinstance(w.Location.Curve, DB.Line)]
    walls = find(DB.FilteredElementCollector(doc))
    if not walls:
        forms.alert("没有直墙。", title=TITLE)
        return
    names = set(["类型名称"])
    for p in walls[0].Parameters:
        names.add(p.Definition.Name)
    t0 = doc.GetElement(walls[0].GetTypeId())
    for p in t0.Parameters:
        names.add(p.Definition.Name)
    names = sorted(names)
    writable = sorted(p.Definition.Name for p in walls[0].Parameters if not p.IsReadOnly and p.StorageType == DB.StorageType.String)
    if not writable:
        forms.alert("墙上没有可写的文字型实例参数，请先用「共享参数批量添加」给墙加一个文字参数。", title=TITLE)
        return
    scopes = ["当前视图", "整个模型"]
    c = rk_ask("finish-base", TITLE, "找出每道饰面墙贴着的结构墙，把结构墙的参数写到饰面墙上。", [
        ("scope", "范围", "combo", scopes[0], scopes),
        ("key", "按哪个参数认饰面墙", "combo", "类型名称", names),
        ("kw", "里面含这些字算饰面", "text", "饰面,抹灰,面砖,保温,涂料"),
        ("src", "取结构墙的哪个参数", "combo", "类型名称", names),
        ("dst", "写到饰面墙的哪个参数", "combo", "注释" if "注释" in writable else writable[0], writable),
        ("tol", "贴合允许误差 mm", "text", "20"),
        ("maxw", "饰面墙最厚 mm（0 = 不限）", "text", "0"),
        ("pre", "写入内容前面加", "text", ""),
        ("keep", "参数里已经有内容的不改", "check", False)], {"tol": (1, 500), "maxw": (0, 2000)}, "预览")
    if c is None:
        return
    key_param, src, dst = c["key"], c["src"], c["dst"]
    keywords = [k.strip() for k in c["kw"].replace("，", ",").split(",") if k.strip()]
    if not keywords:
        forms.alert("至少写一个识别饰面墙的关键字。", title=TITLE)
        return
    if c["scope"] == scopes[0]:
        walls = find(DB.FilteredElementCollector(doc, doc.ActiveView.Id))
    fins, bases = [], []
    for w in walls:
        thin = not c["maxw"] or w.Width * 304.8 <= c["maxw"] + 0.1
        (fins if thin and is_finish(pstr(w, key_param), keywords) else bases).append(w)
    tol = c["tol"] / 304.8
    plan, alone = [], 0
    for f in fins:
        fs, fh = seg(f), f.Width / 2.0
        hit = None
        for b in bases:
            if touching(fs, seg(b), fh, b.Width / 2.0, tol):
                hit = b
                break
        v = pstr(hit, src) if hit is not None else ""
        if hit is None or not v:
            alone += 1
            continue
        v = c["pre"] + v
        p = f.LookupParameter(dst)
        if p is not None and not p.IsReadOnly and (p.AsString() or "") != v and not (c["keep"] and (p.AsString() or "").strip()):
            plan.append((f, p, v))
    if not plan:
        forms.alert("饰面墙 {} 道，没有需要写入的（{} 道没找到贴合的结构墙或结构墙参数为空）。".format(len(fins), alone), title=TITLE)
        return
    prev = "\n".join("{} → {}".format(thl_eid(f.Id), v) for f, _, v in plan[:12])
    if not forms.alert("将给 {} 道饰面墙写入「{}」（{} 道未找到基层）：\n{}".format(len(plan), dst, alone, prev),
                       title=TITLE, yes=True, no=True):
        return
    ok = 0
    with revit.Transaction(TITLE):
        for f, p, v in plan:
            try:
                p.Set(v)
                ok += 1
            except Exception:
                pass
    forms.alert("已写入 {} 道饰面墙。".format(ok), title=TITLE)


if __name__ == "__main__":
    main()
