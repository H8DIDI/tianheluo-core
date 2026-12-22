# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "任意类别\n碰撞检查"
__author__ = "tianheluo"
__doc__ = ("任意两组构件查碰撞：梁和风管、门和柱、本模型和链接模型都行，还能查净距不够的。\n"
           "查完按楼层和类别列表，双击在局部三维里看；已确认没问题的标成「忽略」，下次不再报。\n"
           "结果可导出 Excel 和 BCF。常用的检查组合会记住。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def pair_key(a, b):
    """两个构件的唯一标识拼成键，和先后无关。"""
    return "|".join(sorted([a, b]))


def near(a, b, gap):
    """两个包围盒 (x0,y0,z0,x1,y1,z1) 相距是否在 gap 以内。"""
    return all(a[i] - gap <= b[i + 3] and b[i] - gap <= a[i + 3] for i in range(3))


def overlap_box(a, b):
    """相交部分的盒子；差一点没碰上时取两者之间的缝。"""
    lo = [max(a[i], b[i]) for i in range(3)]
    hi = [min(a[i + 3], b[i + 3]) for i in range(3)]
    return [min(l, h) for l, h in zip(lo, hi)] + [max(l, h) for l, h in zip(lo, hi)]


def grid_pairs(A, B, gap, cell):
    """按平面网格粗筛可能相碰的下标对。A、B：包围盒列表。"""
    g = {}

    def cells(x):
        for i in range(int((x[0] - gap) // cell), int((x[3] + gap) // cell) + 1):
            for j in range(int((x[1] - gap) // cell), int((x[4] + gap) // cell) + 1):
                yield i, j
    for k, b in enumerate(B):
        for c in cells(b):
            g.setdefault(c, []).append(k)
    for i, a in enumerate(A):
        seen = set()
        for c in cells(a):
            for k in g.get(c, ()):
                if k not in seen:
                    seen.add(k)
                    if near(a, B[k], gap):
                        yield i, k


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
# @include _shared/code_rules.py
# @include _shared/xlsx_lite.py
import datetime

TITLE = "任意类别碰撞检查"
HERE = "本模型"


class Item(object):
    """一个参与检查的构件，坐标都换到本模型。"""
    def __init__(self, e, tf, src):
        self.e, self.tf, self.src = e, tf, src
        bb = e.get_BoundingBox(None)
        ps = [DB.XYZ(x, y, z) for x in (bb.Min.X, bb.Max.X) for y in (bb.Min.Y, bb.Max.Y) for z in (bb.Min.Z, bb.Max.Z)]
        if tf is not None:
            ps = [tf.OfPoint(p) for p in ps]
        self.box = (min(p.X for p in ps), min(p.Y for p in ps), min(p.Z for p in ps), max(p.X for p in ps), max(p.Y for p in ps), max(p.Z for p in ps))
        self._s = None

    def solids(self):
        if self._s is None:
            o = DB.Options()
            o.DetailLevel = DB.ViewDetailLevel.Fine
            out = []

            def walk(g):
                for x in g:
                    if isinstance(x, DB.Solid):
                        if x.Volume > 1e-6:
                            out.append(x)
                    elif isinstance(x, DB.GeometryInstance):
                        walk(x.GetInstanceGeometry())
            g = self.e.get_Geometry(o)
            if g is not None:
                walk(g)
            self._s = [DB.SolidUtils.CreateTransformed(x, self.tf) for x in out] if self.tf is not None else out
        return self._s

    def label(self):
        return "%s：%s" % (rk_cat(self.e), rk_type_name(self.e))


def sources(doc):
    out = [(HERE, doc, None)]
    for l in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkInstance):
        d = l.GetLinkDocument()
        if d is not None:
            out.append((l.Name, d, l.GetTotalTransform()))
    return out


def by_cat(d):
    out = {}
    for e in rk_elems(d):
        if e.Category.CategoryType == DB.CategoryType.Model and e.get_BoundingBox(None) is not None:
            out.setdefault(e.Category.Name, []).append(e)
    return out


def ask_group(srcs, cats, which, last):
    """选一组：来源 + 类别。返回 [Item]，取消返回 None。"""
    s = srcs[0]
    if len(srcs) > 1:
        s = rk_pick(srcs, lambda t: t[0], "%s取自哪个模型" % which)
        if s is None:
            return None, None
    if s[0] not in cats:
        cats[s[0]] = by_cat(s[1])
    c = cats[s[0]]
    if not c:
        forms.alert("「%s」里没有可以检查的构件。" % s[0], title=TITLE)
        return None, None
    names = sorted(c, key=lambda n: (n not in last, n))
    pick = rk_pick(names, lambda n: "%s（%d）" % (n, len(c[n])), "%s：勾选类别" % which, "下一步", multi=True)
    if not pick:
        return None, None
    return [Item(e, s[2], s[0]) for n in pick for e in c[n]], pick


def volume(a, b):
    """相交体积（立方英尺），算不出返回 None。"""
    v, fail = 0.0, False
    for x in a.solids():
        for y in b.solids():
            try:
                r = DB.BooleanOperationsUtils.ExecuteBooleanOperation(x, y, DB.BooleanOperationsType.Intersect)
                v += r.Volume if r is not None else 0
            except Exception:
                fail = True
    return None if fail and not v else v


def too_close(a, b, gap):
    """把 a 朝六个方向各挪 gap 看会不会碰到 b（近似净距）。"""
    dirs = [DB.XYZ(gap, 0, 0), DB.XYZ(-gap, 0, 0), DB.XYZ(0, gap, 0), DB.XYZ(0, -gap, 0), DB.XYZ(0, 0, gap), DB.XYZ(0, 0, -gap)]
    for d in dirs:
        t = DB.Transform.CreateTranslation(d)
        for x in a.solids():
            m = DB.SolidUtils.CreateTransformed(x, t)
            for y in b.solids():
                try:
                    r = DB.BooleanOperationsUtils.ExecuteBooleanOperation(m, y, DB.BooleanOperationsType.Intersect)
                    if r is not None and r.Volume > 1e-6:
                        return True
                except Exception:
                    pass
    return False


def linked_up(a, b):
    """本来就该挨着的：已连接几何、互为主体、同一个组合、管件接着管线。"""
    if a.src != HERE or b.src != HERE:
        return False
    x, y = a.e, b.e
    for p, q in ((x, y), (y, x)):
        if isinstance(p, DB.FamilyInstance) and (p.Host is not None and p.Host.Id == q.Id or p.SuperComponent is not None and p.SuperComponent.Id == q.Id):
            return True
    try:
        if DB.JoinGeometryUtils.AreElementsJoined(x.Document, x, y):
            return True
    except Exception:
        pass
    m = getattr(x, "ConnectorManager", None) or getattr(getattr(x, "MEPModel", None), "ConnectorManager", None)
    if m is not None:
        for c in m.Connectors:
            if c.ConnectorType in (DB.ConnectorType.End, DB.ConnectorType.Curve):
                for r in c.AllRefs:
                    if r.Owner is not None and r.Owner.Id == y.Id:
                        return True
    return False


def level_at(lvs, z):
    n = ""
    for l in lvs:
        if l.ProjectElevation <= z + 0.1:
            n = l.Name
    return n


def ifc(e):
    p = e.get_Parameter(DB.BuiltInParameter.IFC_GUID)
    if p is not None and p.AsString():
        return p.AsString()
    try:
        return cr_ifc_guid(DB.ExportUtils.GetExportId(e.Document, e.Id).ToString("N"))
    except Exception:
        return ""


def to_bcf(path, hits, title):
    m = 0.3048
    tps = []
    for h in hits:
        lo, hi = [v * m for v in h["box"][:3]], [v * m for v in h["box"][3:]]
        a, b = h["a"], h["b"]
        tps.append({"title": ("%s × %s" % (rk_cat(a.e), rk_cat(b.e)))[:120], "desc": "%s（%s，ID %s）\n%s（%s，ID %s）\n标高：%s\n%s" % (a.label(), a.src, thl_eid(a.e.Id), b.label(), b.src, thl_eid(b.e.Id), h["lv"], h["what"]),
                    "labels": ["碰撞", h["lv"] or "无标高"], "components": [(g, "%s" % thl_eid(x.e.Id)) for x in (a, b) for g in [ifc(x.e)] if g], "camera": cr_bcf_camera(lo, hi)})
    cr_bcf_write(path, tps, date_iso=datetime.datetime.utcnow().strftime("%Y-%m-%dT%H:%M:%SZ"), project=title)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    mem = rk_load("clash-any", {})
    srcs, cats = sources(doc), {}
    A, ca = ask_group(srcs, cats, "第一组", mem.get("a", []))
    if not A:
        return
    B, cb = ask_group(srcs, cats, "第二组", mem.get("b", []))
    if not B:
        return
    r = rk_form(TITLE, "第一组 %d 个（%s）\n第二组 %d 个（%s）" % (len(A), "、".join(ca)[:60], len(B), "、".join(cb)[:60]),
                [("gap", "净距要求 mm（0 = 只查碰上的）", "text", mem.get("gap", "0")), ("vol", "相交体积小于多少升不算", "text", mem.get("vol", "0.01")),
                 ("rel", "已连接、互为主体、管件接管线的不算", "check", mem.get("rel", True)), ("old", "连以前标成「忽略」的也列出来", "check", False)], ok="开始检查")
    if not r:
        return
    gap, vol = rk_num(r["gap"], "净距要求", 0), rk_num(r["vol"], "相交体积", 0)
    if gap is None or vol is None:
        return
    key = doc.PathName or doc.Title
    skip = mem.setdefault("skip", {}).setdefault(key, {})
    mem.update(a=ca, b=cb, gap=r["gap"], vol=r["vol"], rel=r["rel"])
    rk_save("clash-any", mem)
    gap /= RK_FT
    vol *= 0.0353146667
    lvs = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.ProjectElevation)
    pairs = list(grid_pairs([a.box for a in A], [b.box for b in B], gap, 15.0))
    hits, seen, hid = [], set(), 0
    with forms.ProgressBar(title="正在检查 {value}/{max_value}…", cancellable=True) as pb:
        for n, (i, j) in enumerate(pairs):
            if n % 20 == 0:
                if pb.cancelled:
                    break
                pb.update_progress(n, len(pairs))
            a, b = A[i], B[j]
            if a.src == b.src and a.e.Id == b.e.Id:
                continue
            k = pair_key(a.src + a.e.UniqueId, b.src + b.e.UniqueId)
            if k in seen:
                continue
            seen.add(k)
            if k in skip and not r["old"]:
                hid += 1
                continue
            if r["rel"] and linked_up(a, b):
                continue
            v = volume(a, b) if near(a.box, b.box, 0) else 0
            if v is None:
                what = "碰上了（体积算不出，请看三维）" if near(a.box, b.box, -0.01) else ""
            elif v > max(vol, 1e-7):
                what = "相交 %.2f 升" % (v / 0.0353146667)
            else:
                what = "净距不足 %.0f mm" % (gap * RK_FT) if gap and too_close(a, b, gap) else ""
            if what:
                bx = overlap_box(a.box, b.box)
                hits.append({"a": a, "b": b, "k": k, "what": what, "box": bx, "lv": level_at(lvs, bx[2])})
    tail = "\n有 %d 处以前标过「忽略」，没有列出。" % hid if hid else ""
    if not hits:
        forms.alert("没有发现碰撞。%s" % tail, title=TITLE)
        return
    while True:
        rows = [([h["lv"], h["a"].label(), h["b"].label(), h["what"], h["b"].src if h["b"].src != HERE else h["a"].src, "已忽略" if h["k"] in skip else ""], h) for h in hits]
        act, pick = rk_table(TITLE, "发现 %d 处。双击在局部三维里看。%s" % (len(hits), tail), [("标高", 90), ("第一组", 260), ("第二组", 260), ("情况", 170), ("模型", 120), ("状态", 60)], rows, ["三维里看", "标成忽略", "导出 Excel", "导出 BCF"], size=(1040, 620))
        if act is None:
            return
        if act == "三维里看" and pick:
            h = pick[0]
            b = h["box"]
            rk_box3d_at(uidoc, DB.XYZ(*b[:3]), DB.XYZ(*b[3:]), 1000, "天河落 碰撞定位", [x.e for x in (h["a"], h["b"]) if x.src == HERE])
            return
        if act == "标成忽略":
            for h in pick:
                if h["k"] in skip:
                    del skip[h["k"]]
                else:
                    skip[h["k"]] = 1
            rk_save("clash-any", mem)
        elif act == "导出 Excel":
            path = forms.save_file(file_ext="xlsx", default_name="碰撞清单_%s.xlsx" % datetime.date.today().strftime("%Y%m%d"), title="保存到")
            if path:
                xlsx_write(path, [("碰撞", [["序号", "标高", "第一组", "模型", "ID", "第二组", "模型", "ID", "情况", "状态", "负责人", "处理结果"]] +
                                   [[n + 1, h["lv"], h["a"].label(), h["a"].src, "%s" % thl_eid(h["a"].e.Id), h["b"].label(), h["b"].src, "%s" % thl_eid(h["b"].e.Id), h["what"], "已忽略" if h["k"] in skip else "", "", ""] for n, h in enumerate(hits)],
                                   {"widths": [6, 12, 40, 20, 12, 40, 20, 12, 24, 10, 12, 24]})])
                forms.alert("已导出：\n%s" % path, title=TITLE)
        elif act == "导出 BCF":
            path = forms.save_file(file_ext="bcfzip", default_name="碰撞_%s.bcfzip" % datetime.date.today().strftime("%Y%m%d"), title="保存到")
            if path:
                to_bcf(path, pick or [h for h in hits if h["k"] not in skip], doc.Title)
                forms.alert("已导出：\n%s" % path, title=TITLE)


if __name__ == "__main__":
    main()
