# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "尺寸标注\n冻结"
__author__ = "tianheluo"
__doc__ = ("把当前视图（或选中的）线性尺寸从墙、门窗、设备上「摘下来」，改为量到同位置的短详图线，数值和文字不变。\n"
           "之后替换族、删改墙体，这些尺寸不会被删掉也不会跟着变，适合定稿的大样、报审图。轴网、标高、参照平面上的端点可以保留。\n"
           "短线放在自己的线样式「冻结尺寸界线」里，可在可见性里统一隐藏；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。长度单位随调用方
# ============================================================


def witness_positions(parts):
    """parts=[(中点在尺寸线上的位置, 数值)]，按尺寸段顺序；返回各尺寸界线在尺寸线上的位置。
    段的顺序可能和尺寸线方向相反，按前两段的先后判断。"""
    if not parts:
        return []
    sign = -1.0 if len(parts) > 1 and parts[1][0] < parts[0][0] else 1.0
    c0, v0 = parts[0]
    out = [c0 - sign * v0 / 2.0]
    for c, v in parts:
        out.append(c + sign * v / 2.0)
    return out


def free_positions(ts, kept, tol):
    """ts：全部尺寸界线位置；kept：要保留的端点（轴网等）的位置。
    返回还需要补短线的位置；有保留端点对不上任何界线时返回 None（这时整条尺寸都改用短线）。"""
    rest = list(ts)
    for k in kept:
        if not rest:
            return None
        j = min(range(len(rest)), key=lambda i: abs(rest[i] - k))
        if abs(rest[j] - k) > tol:
            return None
        rest.pop(j)
    return rest


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "尺寸标注冻结"
STYLE = "冻结尺寸界线"
MM = 1.0 / 304.8
TEXTS = ("Prefix", "Suffix", "Above", "Below", "ValueOverride")
OK_VIEWS = (DB.ViewType.FloorPlan, DB.ViewType.CeilingPlan, DB.ViewType.AreaPlan, DB.ViewType.EngineeringPlan,
            DB.ViewType.Section, DB.ViewType.Elevation, DB.ViewType.Detail)


def is_datum(el):
    return isinstance(el, (DB.Grid, DB.Level, DB.ReferencePlane))


def datum_t(el, o, d):
    """保留端点在尺寸线上的位置；算不出返回 None。"""
    if isinstance(el, DB.ReferencePlane):
        return (el.BubbleEnd - o).DotProduct(d)
    if isinstance(el, DB.Level):
        if abs(abs(d.Z) - 1.0) < 1e-6:
            return (el.ProjectElevation - o.Z) * d.Z
        return None
    curve = None
    if isinstance(el, DB.Grid):
        curve = el.Curve
    elif isinstance(el, DB.DetailCurve):
        curve = el.GeometryCurve
    if isinstance(curve, DB.Line) and abs(curve.Direction.DotProduct(d)) < 1e-6:
        return (curve.GetEndPoint(0) - o).DotProduct(d)
    return None


def needs_freeze(doc, dim, keep_datum):
    for r in dim.References:
        el = doc.GetElement(r)
        if isinstance(el, DB.DetailCurve):
            continue
        if keep_datum and is_datum(el):
            continue
        return True
    return False


def get_style(doc):
    lines = doc.Settings.Categories.get_Item(DB.BuiltInCategory.OST_Lines)
    for sub in lines.SubCategories:
        if sub.Name == STYLE:
            return sub.GetGraphicsStyle(DB.GraphicsStyleType.Projection)
    sub = doc.Settings.Categories.NewSubcategory(lines, STYLE)
    sub.LineColor = DB.Color(128, 128, 128)
    sub.SetLineWeight(1, DB.GraphicsStyleType.Projection)
    return sub.GetGraphicsStyle(DB.GraphicsStyleType.Projection)


def tick_len(doc, view, dtype):
    size = 2.5 * MM
    p = dtype.get_Parameter(DB.BuiltInParameter.DIM_LEADER_ARROWHEAD)
    arrow = doc.GetElement(p.AsElementId()) if p else None
    q = arrow.get_Parameter(DB.BuiltInParameter.ARROW_SIZE) if arrow else None
    if q and q.AsDouble() > 0:
        size = q.AsDouble()
    return size * 2 * max(view.Scale, 1)


def on_plane(view, p):
    n = view.ViewDirection
    return p - n.Multiply((p - view.Origin).DotProduct(n))


def text_sources(dim):
    return list(dim.Segments) if dim.NumberOfSegments > 0 else [dim]


def freeze_one(doc, view, dim, style, keep_datum):
    line = dim.Curve
    if not isinstance(line, DB.Line):
        raise ValueError("不是直线尺寸")
    o, d = line.Origin, line.Direction
    parts = [(s.Origin, s.Value) for s in dim.Segments] if dim.NumberOfSegments > 0 else [(dim.Origin, dim.Value)]
    if any(v is None for _, v in parts):
        raise ValueError("读不到尺寸数值")
    ts = witness_positions([((c - o).DotProduct(d), v) for c, v in parts])
    refs = DB.ReferenceArray()
    kept = []
    for r in dim.References:
        el = doc.GetElement(r)
        if isinstance(el, DB.DetailCurve):
            t = datum_t(el, o, d)
            if t is None:
                kept = None
                break
            kept.append(("ref", r, t))
        elif keep_datum and is_datum(el):
            t = datum_t(el, o, d)
            if t is None:
                kept = None
                break
            kept.append(("el", el, t))
    rest = None
    if kept is not None:
        rest = free_positions(ts, [k[2] for k in kept], 1.0 * MM)
    if rest is None:
        kept, rest = [], list(ts)
    for kind, x, _ in kept:
        refs.Append(DB.Reference(x) if kind == "el" else x)
    half = tick_len(doc, view, dim.DimensionType) / 2.0
    perp = view.ViewDirection.CrossProduct(d).Normalize()
    for t in rest:
        c = on_plane(view, o + d.Multiply(t))
        dl = doc.Create.NewDetailCurve(view, DB.Line.CreateBound(c - perp.Multiply(half), c + perp.Multiply(half)))
        dl.LineStyle = style
        refs.Append(dl.GeometryCurve.Reference)
    new = doc.Create.NewDimension(view, line, refs, dim.DimensionType)
    olds, news = text_sources(dim), text_sources(new)
    if len(olds) == len(news) > 1 and olds[0].Origin.DistanceTo(news[-1].Origin) < olds[0].Origin.DistanceTo(news[0].Origin):
        news = list(reversed(news))
    for a, b in zip(olds, news):
        for prop in TEXTS:
            try:
                v = getattr(a, prop)
                if v:
                    setattr(b, prop, v)
            except Exception:
                pass
    new.Pinned = dim.Pinned
    doc.Delete(dim.Id)


def main():
    doc = revit.doc
    view = doc.ActiveView
    if view.ViewType not in OK_VIEWS:
        forms.alert("请在平面、剖面、立面或详图视图里运行（要在视图里画短详图线）。", title=TITLE)
        return
    sel = [doc.GetElement(i) for i in revit.uidoc.Selection.GetElementIds()]
    sel = [e for e in sel if isinstance(e, DB.Dimension)]
    pool = sel or list(DB.FilteredElementCollector(doc, view.Id).OfClass(DB.Dimension))
    pool = [d for d in pool if d.DimensionShape == DB.DimensionShape.Linear and thl_eid(d.OwnerViewId) == thl_eid(view.Id)]
    keep = forms.CommandSwitchWindow.show(["保留轴网、标高、参照平面端点（推荐）", "全部端点都冻结"],
                                          message="{}里有 {} 个线性尺寸".format("选中的尺寸" if sel else "当前视图", len(pool)))
    if not keep:
        return
    keep_datum = keep.startswith("保留")
    dims = [d for d in pool if needs_freeze(doc, d, keep_datum)]
    if not dims:
        forms.alert("没有需要冻结的尺寸（都已经只量到详图线或轴网标高）。", title=TITLE)
        return
    if not forms.alert("将冻结 {} 个尺寸。冻结后它们不再跟着墙、门窗等构件变化，构件删掉尺寸也还在。\n"
                       "被锁定的尺寸会解除锁定约束。继续吗？".format(len(dims)), title=TITLE, yes=True, no=True):
        return
    done, failed = 0, []
    with revit.Transaction(TITLE):
        style = get_style(doc)
        for dim in dims:
            did = thl_eid(dim.Id)
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                freeze_one(doc, view, dim, style, keep_datum)
                st.Commit()
                done += 1
            except Exception as ex:
                st.RollBack()
                failed.append("{}：{}".format(did, ex))
    msg = "已冻结 {} 个尺寸，短线在线样式「{}」里。".format(done, STYLE)
    if failed:
        msg += "\n\n{} 个没冻结（保持原样）：\n".format(len(failed)) + "\n".join(failed[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
