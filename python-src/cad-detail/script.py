# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "CAD 图形\n转详图线"
__author__ = "tianheluo"
__doc__ = ("把视图里链接或导入的 DWG 节点图，按图层转成 Revit 自己的详图线。\n"
           "勾选要转的图层；每层一种线样式，颜色跟 CAD 走，线宽你定。重复线和碎线自动去掉。\n"
           "转完就能删掉 CAD，不再拖慢模型。文字和填充 Revit 读不到，需要自己补。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def r3(v, k=0.01):
    return int(round(v / k))


def seg_key(a, b, k=0.01):
    """线段的去重键，和方向无关。a、b：(x, y, z)"""
    p, q = tuple(r3(v, k) for v in a), tuple(r3(v, k) for v in b)
    return (p, q) if p <= q else (q, p)


def style_name(layer, bad='\\:{}[]|;<>?`~'):
    """图层名里 Revit 不允许的字符换成 -"""
    return "".join("-" if c in bad else c for c in layer).strip() or "CAD"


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
from Autodesk.Revit.UI.Selection import ISelectionFilter, ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "CAD 图形转详图线"


class Flt(ISelectionFilter):
    def AllowElement(self, e):
        return isinstance(e, DB.ImportInstance)

    def AllowReference(self, r, p):
        return True


def curves(doc, inst, v):
    """{图层名: ([曲线], 颜色)}"""
    o = DB.Options()
    o.View = v
    out = {}

    def put(g, cs):
        st = doc.GetElement(g.GraphicsStyleId)
        c = st.GraphicsStyleCategory if st is not None else None
        n = c.Name if c is not None else "0"
        if n not in out:
            out[n] = ([], c.LineColor if c is not None else None)
        out[n][0].extend(cs)

    def walk(gs):
        for g in gs:
            if isinstance(g, DB.GeometryInstance):
                walk(g.GetInstanceGeometry())
            elif isinstance(g, DB.PolyLine):
                ps = list(g.GetCoordinates())
                put(g, list(zip(ps, ps[1:])))
            elif isinstance(g, DB.Curve):
                put(g, [g])
    ge = inst.get_Geometry(o)
    if ge is not None:
        walk(ge)
    return out


def flat(c, o, n, short):
    """压到视图平面上，返回曲线列表。"""
    dn = lambda p: p - n.Multiply((p - o).DotProduct(n))
    line = lambda a, b: [DB.Line.CreateBound(a, b)] if a.DistanceTo(b) > short else []
    if isinstance(c, tuple):
        return line(dn(c[0]), dn(c[1]))
    if isinstance(c, DB.Line):
        return line(dn(c.GetEndPoint(0)), dn(c.GetEndPoint(1))) if c.IsBound else []
    if isinstance(c, (DB.Arc, DB.Ellipse)) and abs(abs(c.Normal.DotProduct(n)) - 1) < 1e-6:
        if c.IsBound and c.Length <= short:
            return []
        m = c.CreateTransformed(DB.Transform.CreateTranslation(n.Multiply(-(c.Center - o).DotProduct(n))))
        if isinstance(m, DB.Arc) and not m.IsBound:      # 整圆拆成两个半圆
            x, y, r, k = m.XDirection, m.YDirection, m.Radius, m.Center
            e, w = k + x.Multiply(r), k - x.Multiply(r)
            return [DB.Arc.Create(e, w, k + y.Multiply(r)), DB.Arc.Create(w, e, k - y.Multiply(r))]
        return [m]
    ps = [dn(p) for p in c.Tessellate()]
    return [l for a, b in zip(ps, ps[1:]) for l in line(a, b)]


def style(doc, name, color, weight):
    cs = doc.Settings.Categories
    top = cs.get_Item(DB.BuiltInCategory.OST_Lines)
    for s in top.SubCategories:
        if s.Name == name:
            return s.GetGraphicsStyle(DB.GraphicsStyleType.Projection)
    s = cs.NewSubcategory(top, name)
    if color is not None and color.IsValid:
        s.LineColor = color
    s.SetLineWeight(weight, DB.GraphicsStyleType.Projection)
    return s.GetGraphicsStyle(DB.GraphicsStyleType.Projection)


def main():
    doc, uidoc = revit.doc, revit.uidoc
    v = doc.ActiveView
    if isinstance(v, (DB.View3D, DB.ViewSchedule)):
        forms.alert("请在平面、剖面、绘图视图或图例里用。", title=TITLE)
        return
    es = [e for e in rk_sel(uidoc) if isinstance(e, DB.ImportInstance)]
    if not es:
        try:
            es = [doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, Flt(), "点要转换的 CAD"))]
        except OperationCanceledException:
            return
    lay = curves(doc, es[0], v)
    if not lay:
        forms.alert("这个 CAD 在当前视图里没有能读到的线。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "勾选要转的图层。文字、填充、标注的数字 Revit 不提供，转不过来。", [("图层", 320), ("线段数", 90), ("颜色", 120)],
                         [([n, "%d" % len(c), "%d,%d,%d" % (k.Red, k.Green, k.Blue) if k is not None and k.IsValid else ""], n) for n, (c, k) in sorted(lay.items())], ["下一步"], checked=True, size=(620, 520))
    if not act or not pick:
        return
    n = sum(len(lay[x][0]) for x in pick)
    r = rk_form(TITLE, "共 %d 段%s" % (n, "，比较多，可能要几分钟。" if n > 5000 else "。"), [("way", "线样式", "combo", "每个图层一种", ["每个图层一种", "全部用同一种"]), ("pre", "线样式名前缀", "text", "CAD-"), ("w", "线宽（1–16）", "text", "1"),
                                                                                   ("grp", "转完编成一个详图组", "check", True), ("rm", "转完删掉这个 CAD", "check", False)], ok="转换")
    w = rk_num(r["w"], "线宽", 1, 16) if r else None
    if w is None:
        return
    short = doc.Application.ShortCurveTolerance
    seen, jobs, dup = set(), [], 0
    for x in pick:
        for c in lay[x][0]:
            for m in flat(c, v.Origin, v.ViewDirection, short):
                q = lambda p: (p.X, p.Y, p.Z)
                k = seg_key(q(m.GetEndPoint(0)), q(m.GetEndPoint(1))) if m.IsBound else None
                if k is not None:
                    k += (tuple(r3(t) for t in q(m.Evaluate(0.5, True))),)
                    if k in seen:
                        dup += 1
                        continue
                    seen.add(k)
                jobs.append((x, m))
    st = {}
    with RkTx(doc, "CAD 线样式"):
        for x in pick:
            nm = r["pre"] + style_name(x) if r["way"] == "每个图层一种" else (r["pre"].rstrip("-") or "CAD") + "-详图线"
            st[x] = style(doc, nm, lay[x][1], int(w))
    made = []

    def go(j):
        d = doc.Create.NewDetailCurve(v, j[1])
        d.LineStyle = st[j[0]]
        made.append(d.Id)
    done, bad = rk_each(doc, TITLE, jobs, go, lambda j: j[0], sub=False)
    if done and (r["grp"] or r["rm"]):
        with RkTx(doc, "整理转换结果"):
            if r["grp"] and len(made) > 1:
                doc.Create.NewGroup(rk_ids([e for e in (doc.GetElement(i) for i in made) if e is not None]))
            if r["rm"] and not bad:
                if es[0].Pinned:
                    es[0].Pinned = False
                doc.Delete(es[0].Id)
    rk_report(TITLE, "转了 %d 条详图线，去掉重复 %d 条。" % (len(done), dup), sorted(set(bad))[:20], "有没转成的线，所以没有删 CAD。" if r["rm"] and bad else "Ctrl+Z 可撤销。")


if __name__ == "__main__":
    main()
