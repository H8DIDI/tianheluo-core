# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "选择工具箱"
__author__ = "tianheluo"
__doc__ = ("补上 Revit 选不方便的那些：反选、同参数值、各楼层同一位置、房间或楼板范围内、同工作集同标高。\n"
           "选择集可以起名存起来，下次一键选回；也能累加、扣减。\n"
           "还能选出没打标记的构件、用视图过滤器选、选出和所选构件相碰的。只改选择，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def inside(pt, loops):
    """点在多条闭合边界围成的区域里（奇偶规则，内环算洞）。loops: [[(x, y)]]"""
    x, y = pt
    n = False
    for ps in loops:
        j = len(ps) - 1
        for i in range(len(ps)):
            (xi, yi), (xj, yj) = ps[i], ps[j]
            if (yi > y) != (yj > y) and x < (xj - xi) * (y - yi) / (yj - yi) + xi:
                n = not n
            j = i
    return n


def same_spot(a, b, tol):
    """平面位置相同、高度不同。"""
    return abs(a[0] - b[0]) <= tol and abs(a[1] - b[1]) <= tol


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
from Autodesk.Revit.UI.Selection import ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "选择工具箱"


def mid(e):
    l = e.Location
    if isinstance(l, DB.LocationPoint):
        return l.Point.X, l.Point.Y
    if isinstance(l, DB.LocationCurve):
        p = l.Curve.Evaluate(0.5, True) if l.Curve.IsBound else l.Curve.GetEndPoint(0)
        return p.X, p.Y
    bb = e.get_BoundingBox(None)
    return None if bb is None else ((bb.Min.X + bb.Max.X) / 2, (bb.Min.Y + bb.Max.Y) / 2)


def done(es, word="选中了"):
    rk_select(revit.uidoc, es)
    forms.alert("%s %d 个。" % (word, len(es)), title=TITLE)


def need(n=1):
    es = rk_sel(revit.uidoc)
    if len(es) < n:
        forms.alert("请先选中构件，再运行这一项。", title=TITLE)
        return None
    return es


def rng():
    """在当前视图还是整个模型里找。"""
    w = forms.CommandSwitchWindow.show(["当前视图", "整个模型"], message="在哪里找")
    return None if not w else rk_elems(revit.doc, revit.doc.ActiveView if w == "当前视图" else None)


def do_invert():
    es = set(thl_eid(e.Id) for e in rk_sel(revit.uidoc))
    done([e for e in rk_elems(revit.doc, revit.doc.ActiveView) if thl_eid(e.Id) not in es])


def do_same_value():
    es = need()
    if not es:
        return
    ns = forms.SelectFromList.show(["类别", "族", "类型", "标高", "工作集"] + rk_pnames(es), title="哪些内容相同就算（可多选，同时满足）", button_name="选择", multiselect=True)
    pool = rng() if ns else None
    if pool is None:
        return
    doc = revit.doc

    def key(e):
        out = []
        for n in ns:
            if n == "类别":
                out.append(rk_cat(e))
            elif n == "族":
                out.append(getattr(rk_type(e), "FamilyName", ""))
            elif n == "类型":
                out.append("%s" % thl_eid(e.GetTypeId()))
            elif n == "标高":
                out.append(rk_name(rk_level(e)))
            elif n == "工作集":
                out.append("%s" % e.WorksetId.IntegerValue)
            else:
                p = rk_look(e, n)
                out.append(None if p is None else rk_pstr(p))
        return tuple(out)
    want = set(key(e) for e in es)
    done([e for e in pool if key(e) in want])


def do_stack():
    es = need()
    if not es:
        return
    ps = [(thl_eid(e.Category.Id), mid(e)) for e in es if e.Category is not None and mid(e)]
    out = []
    for e in rk_elems(revit.doc):
        m = mid(e)
        if m and any(c == thl_eid(e.Category.Id) and same_spot(m, p, 50 / RK_FT) for c, p in ps):
            out.append(e)
    done(out, "各层同一位置（误差 50 mm 内）、同类别的，选中了")


def loops_of(e):
    """房间、面积或楼板、屋顶、天花板的平面边界。"""
    out = []
    if isinstance(e, DB.SpatialElement):
        for b in e.GetBoundarySegments(DB.SpatialElementBoundaryOptions()):
            out.append([(p.X, p.Y) for s in b for p in list(s.GetCurve().Tessellate())[:-1]])
        return out
    for r in DB.HostObjectUtils.GetTopFaces(e) if isinstance(e, (DB.Floor, DB.RoofBase)) else DB.HostObjectUtils.GetBottomFaces(e):
        f = e.GetGeometryObjectFromReference(r)
        for lp in f.EdgeLoops:
            pts = []
            for ed in lp:
                pts += [(p.X, p.Y) for p in list(ed.AsCurveFollowingFace(f).Tessellate())[:-1]]
            out.append(pts)
    return out


def do_within():
    es = [e for e in (need() or []) if isinstance(e, (DB.SpatialElement, DB.Floor, DB.RoofBase, DB.Ceiling))]
    if not es:
        forms.alert("请先选中房间、面积、楼板、屋顶或天花板，再运行这一项。", title=TITLE)
        return
    doc = revit.doc
    lvs = sorted(l.ProjectElevation for l in DB.FilteredElementCollector(doc).OfClass(DB.Level))
    zones = []
    for e in es:
        bb = e.get_BoundingBox(None)
        z0 = bb.Min.Z if bb is not None else (rk_level(e).ProjectElevation if rk_level(e) is not None else 0)
        up = [z for z in lvs if z > z0 + 3]
        zones.append((loops_of(e), z0 - 1.0, max(bb.Max.Z if bb is not None else 0, up[0] - 0.1 if up else z0 + 13)))
    own = set(thl_eid(e.Id) for e in es)
    out = []
    for e in rk_elems(doc):
        if thl_eid(e.Id) in own:
            continue
        m, bb = mid(e), e.get_BoundingBox(None)
        if m and any(z0 <= (bb.Min.Z + bb.Max.Z) / 2 <= z1 and inside(m, lp) for lp, z0, z1 in zones):
            out.append(e)
    done(out, "这个范围上方（到上一层标高）的构件，选中了")


def do_untagged():
    doc = revit.doc
    v = doc.ActiveView
    has = set()
    for t in DB.FilteredElementCollector(doc, v.Id).OfClass(DB.IndependentTag):
        if hasattr(t, "GetTaggedLocalElementIds"):      # 2022 起
            has.update(thl_eid(i) for i in t.GetTaggedLocalElementIds())
        else:
            has.add(thl_eid(t.TaggedLocalElementId))
    for t in DB.FilteredElementCollector(doc, v.Id).OfClass(DB.SpatialElementTag):
        for a in ("Room", "Space", "Area"):
            r = getattr(t, a, None)
            if r is not None:
                has.add(thl_eid(r.Id))
    by = {}
    for e in list(rk_elems(doc, v)) + [r for r in DB.FilteredElementCollector(doc, v.Id).OfClass(DB.SpatialElement) if r.Area > 0]:
        if thl_eid(e.Id) not in has:
            by.setdefault(rk_cat(e), {})[thl_eid(e.Id)] = e
    pick = rk_pick(sorted(by), lambda k: "%s（%d 个没标记）" % (k, len(by[k])), "当前视图里没打标记的，勾选类别", "选中", multi=True)
    if pick:
        done([e for k in pick for e in by[k].values()])


def do_filter():
    doc = revit.doc
    fs = sorted(DB.FilteredElementCollector(doc).OfClass(DB.ParameterFilterElement), key=lambda f: natural_key(f.Name))
    fs = [f for f in fs if hasattr(f, "GetElementFilter")]
    if not fs:
        forms.alert("项目里没有过滤器，或 Revit 2018 不支持这一项。", title=TITLE)
        return
    f = rk_pick(fs, lambda x: x.Name, "用哪个视图过滤器选")
    pool = rng() if f else None
    if pool is None:
        return
    cs, ef = set(thl_eid(i) for i in f.GetCategories()), f.GetElementFilter()
    done([e for e in pool if thl_eid(e.Category.Id) in cs and (ef is None or ef.PassesFilter(e))])


def do_touch():
    es = need()
    if not es:
        return
    doc, hit = revit.doc, {}
    own = set(thl_eid(e.Id) for e in es)
    for e in es:
        try:
            for x in DB.FilteredElementCollector(doc).WhereElementIsNotElementType().WherePasses(DB.ElementIntersectsElementFilter(e)):
                if thl_eid(x.Id) not in own and x.Category is not None:
                    hit[thl_eid(x.Id)] = x
        except Exception:      # 没有实体的构件不能做相交过滤
            pass
    done(list(hit.values()), "和所选构件实体相交的，选中了")


def do_hosted():
    es = need()
    if not es:
        return
    out = {}
    for e in es:
        if isinstance(e, DB.HostObject):
            for i in e.FindInserts(True, False, False, False):
                out[thl_eid(i)] = revit.doc.GetElement(i)
        elif isinstance(e, DB.FamilyInstance) and e.Host is not None:
            out[thl_eid(e.Host.Id)] = e.Host
    done(list(out.values()), "主体或附着的构件，选中了")


def sets(doc):
    return sorted(DB.FilteredElementCollector(doc).OfClass(DB.SelectionFilterElement), key=lambda s: natural_key(s.Name))


def do_save():
    es = need()
    if not es:
        return
    doc = revit.doc
    old = dict((s.Name, s) for s in sets(doc))
    r = rk_form(TITLE, "选择集存在项目里，也会出现在「管理 → 选择」和视图过滤器里。", [("n", "名字", "edit", "", sorted(old)), ("how", "已有同名时", "combo", "换成这次选的", ["换成这次选的", "加进去", "从里面去掉"])], ok="保存")
    n = r["n"].strip() if r else ""
    if not n:
        return
    with RkTx(doc, "保存选择集"):
        s = old.get(n)
        if s is None:
            DB.SelectionFilterElement.Create(doc, n).SetElementIds(rk_ids(es))
        elif r["how"] == "加进去":
            s.AddSet(rk_ids(es))
        elif r["how"] == "从里面去掉":
            s.RemoveSet(rk_ids(es))
        else:
            s.SetElementIds(rk_ids(es))
    forms.alert("已保存选择集「%s」。" % n, title=TITLE)


def do_load():
    doc = revit.doc
    ss = sets(doc)
    if not ss:
        forms.alert("项目里还没有选择集。先选中构件，用「存成选择集」。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "双击选中；勾选几个可以一起选。", [("选择集", 420), ("构件数", 80)], [([s.Name, "%d" % s.GetElementIds().Count], s) for s in ss], ["选中", "加到当前选择", "删除选择集"], size=(620, 460))
    if not act or not pick:
        return
    if act == "删除选择集":
        if rk_yes("删除 %d 个选择集？构件本身不受影响。" % len(pick), TITLE):
            with RkTx(doc, "删除选择集"):
                doc.Delete(rk_ids(pick))
        return
    ids = set(thl_eid(i) for s in pick for i in s.GetElementIds())
    if act != "选中":
        ids |= set(thl_eid(e.Id) for e in rk_sel(revit.uidoc))
    done([e for e in (doc.GetElement(thl_make_eid(i)) for i in ids) if e is not None])


def main():
    rk_menu(TITLE, [("反选（当前视图）", do_invert), ("和所选参数值相同的", do_same_value), ("各楼层同一位置的", do_stack), ("房间 / 楼板范围内的", do_within), ("主体 / 附着的构件", do_hosted), ("与所选实体相交的", do_touch),
                    ("当前视图没打标记的", do_untagged), ("用视图过滤器选", do_filter), ("存成选择集", do_save), ("选择集（选中、删除）", do_load)])


if __name__ == "__main__":
    main()
