# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "直管段\n合并"
__author__ = "tianheluo"
__doc__ = ("把选中的、首尾相接排成一条直线的多段管道合并成一根（市政排水、给水管道整理用）。\n"
           "新管从这一串的两个最远端点精确连起（不改标高和坡度），继承最长那段的管道类型、系统类型、参照标高、标记和注释，管径取最大值；\n"
           "中间的接头/管件删除，两端原来接着的弯头、三通会重新接到新管上。先确认「将合并 N 串」再执行；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。点用 (x, y, z) 元组。
# 思路参考 fadil-karim/digital-construction-automation（MIT）的 Merge Pipes 工具说明，代码独立重写。
# ============================================================
import math


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _len(a):
    return math.sqrt(_dot(a, a))


def _unit(a):
    L = _len(a)
    return (a[0] / L, a[1] / L, a[2] / L)


def _line_dist(p, o, d):
    """点 p 到过 o、方向 d（单位向量）的直线的距离。"""
    return _len(_cross(_sub(p, o), d))


def collinear_groups(segs, ang_tol=0.01, off_tol=0.1):
    """segs: [(id, p0, p1, 管径)]。两段方向平行（叉积 < ang_tol）且端点离对方轴线不超过 max(off_tol, 管径) 就算一串。
    返回 [[id, ...]]（只含 ≥2 段的串）。"""
    n = len(segs)
    parent = list(range(n))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    dirs = [_unit(_sub(s[2], s[1])) for s in segs]
    for i in range(n):
        for j in range(i + 1, n):
            if _len(_cross(dirs[i], dirs[j])) > ang_tol:
                continue
            tol = max(off_tol, segs[i][3], segs[j][3])
            if _line_dist(segs[j][1], segs[i][1], dirs[i]) <= tol and _line_dist(segs[j][2], segs[i][1], dirs[i]) <= tol:
                parent[find(i)] = find(j)
    out = {}
    for i in range(n):
        out.setdefault(find(i), []).append(segs[i][0])
    return [sorted(v) for v in out.values() if len(v) > 1]


def extremes(segs):
    """一串管段的两个最远端点（取原始坐标，不投影）。segs: [(id, p0, p1, 管径)]。"""
    longest = max(segs, key=lambda s: _len(_sub(s[2], s[1])))
    d = _unit(_sub(longest[2], longest[1]))
    o = longest[1]
    pts = []
    for s in segs:
        pts.append(s[1])
        pts.append(s[2])
    pts.sort(key=lambda p: _dot(_sub(p, o), d))
    return pts[0], pts[-1]


def max_gap(segs):
    """串内相邻管段之间最大的空隙（沿轴线），用于提示中间是否缺管。"""
    longest = max(segs, key=lambda s: _len(_sub(s[2], s[1])))
    d = _unit(_sub(longest[2], longest[1]))
    o = longest[1]
    iv = sorted([tuple(sorted((_dot(_sub(s[1], o), d), _dot(_sub(s[2], o), d)))) for s in segs])
    gap, reach = 0.0, iv[0][1]
    for a, b in iv[1:]:
        gap = max(gap, a - reach)
        reach = max(reach, b)
    return gap


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
from System.Collections.Generic import List
from pyrevit import revit, DB, forms
from Autodesk.Revit.DB.Plumbing import Pipe

# @include _shared/compat.py

TITLE = "直管段合并"
FT = 304.8


def _t(p):
    return (p.X, p.Y, p.Z)


def _seg(p):
    c = p.Location.Curve
    dia = p.get_Parameter(DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).AsDouble()
    return (thl_eid(p.Id), _t(c.GetEndPoint(0)), _t(c.GetEndPoint(1)), dia)


def _connectors(e):
    try:
        if isinstance(e, DB.MEPCurve):
            return list(e.ConnectorManager.Connectors)
        return list(e.MEPModel.ConnectorManager.Connectors)
    except Exception:
        return []


def _fitting_inside(f, ids):
    """管件的所有接口都只接到本串的管子上 → 是串中间的接头，可以删。"""
    cons = _connectors(f)
    if not cons:
        return False
    for c in cons:
        refs = [r for r in c.AllRefs if r.Owner is not None and r.Owner.Id != f.Id]
        if not refs:
            return False
        if any(thl_eid(r.Owner.Id) not in ids for r in refs):
            return False
    return True


def plan_group(doc, ids):
    pipes = [doc.GetElement(thl_make_eid(i)) for i in ids]
    segs = [_seg(p) for p in pipes]
    a, b = extremes(segs)
    idset = set(ids)
    inner, outer = set(), []      # outer: [(端点, 外部构件id)]
    for p in pipes:
        for c in _connectors(p):
            for r in c.AllRefs:
                o = r.Owner
                if o is None or o.Id == p.Id or thl_eid(o.Id) in idset:
                    continue
                if isinstance(o, DB.FamilyInstance) and _fitting_inside(o, idset):
                    inner.add(thl_eid(o.Id))
                    continue
                pt = _t(c.Origin)
                end = a if _len(_sub(pt, a)) <= _len(_sub(pt, b)) else b
                if min(_len(_sub(pt, a)), _len(_sub(pt, b))) < 0.05:
                    outer.append((end, thl_eid(o.Id)))
    longest = max(pipes, key=lambda p: p.Location.Curve.Length)
    return dict(ids=ids, a=a, b=b, dia=max(s[3] for s in segs), gap=max_gap(segs), src=longest,
                inner=sorted(inner), outer=outer)


def _reconnect(doc, new_pipe, outer):
    done = 0
    for pt, oid in outer:
        o = doc.GetElement(thl_make_eid(oid))
        if o is None:
            continue
        mine = min(_connectors(new_pipe), key=lambda c: _len(_sub(_t(c.Origin), pt)))
        cands = [c for c in _connectors(o) if not c.IsConnected]
        if not cands:
            continue
        theirs = min(cands, key=lambda c: _len(_sub(_t(c.Origin), pt)))
        if _len(_sub(_t(theirs.Origin), pt)) < 0.05 and not mine.IsConnected:
            mine.ConnectTo(theirs)
            done += 1
    return done


def main():
    doc, uidoc = revit.doc, revit.uidoc
    pipes = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    pipes = [p for p in pipes if isinstance(p, Pipe) and isinstance(p.Location, DB.LocationCurve)]
    if len(pipes) < 2:
        forms.alert("请选中至少 2 段排成一条直线的管道（中间的接头可以不选）。", title=TITLE)
        return
    groups = collinear_groups([_seg(p) for p in pipes])
    if not groups:
        forms.alert("选中的管道里没有可以合并的直线段（方向不一致，或不在一条线上）。", title=TITLE)
        return
    plans = [plan_group(doc, g) for g in groups]
    lines = ["{} 段 → 1 根，长 {:.2f} m，DN{:.0f}{}".format(
        len(p['ids']), _len(_sub(p['b'], p['a'])) * FT / 1000.0, p['dia'] * FT,
        "（中间有 {:.0f} mm 空缺）".format(p['gap'] * FT) if p['gap'] * FT > 50 else "") for p in plans]
    if not forms.alert("将合并 {} 串管道，删除 {} 个中间接头：".format(len(plans), sum(len(p['inner']) for p in plans)),
                       title=TITLE, sub_msg="\n".join(lines[:15]) + "\n\n继续吗？", yes=True, no=True):
        return
    ok, bad, recon = 0, [], 0
    with revit.Transaction(TITLE):
        for p in plans:
            src = p['src']
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                sys_id = src.get_Parameter(DB.BuiltInParameter.RBS_PIPING_SYSTEM_TYPE_PARAM).AsElementId()
                a, b = p['a'], p['b']
                new = Pipe.Create(doc, sys_id, src.GetTypeId(), src.ReferenceLevel.Id, DB.XYZ(*a), DB.XYZ(*b))
                new.get_Parameter(DB.BuiltInParameter.RBS_PIPE_DIAMETER_PARAM).Set(p['dia'])
                for bip in (DB.BuiltInParameter.ALL_MODEL_MARK, DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS):
                    v = src.get_Parameter(bip)
                    t = new.get_Parameter(bip)
                    if v is not None and t is not None and not t.IsReadOnly and v.AsString():
                        t.Set(v.AsString())
                dels = List[DB.ElementId]([thl_make_eid(i) for i in p['ids'] + p['inner']])
                doc.Delete(dels)
                recon += _reconnect(doc, new, p['outer'])
                st.Commit()
                ok += 1
            except Exception as ex:
                st.RollBack()
                bad.append("{}：{}".format(p['ids'][0], ex))
    msg = "完成：合并 {} 串，重新接上两端管件 {} 处。".format(ok, recon)
    if bad:
        msg += "\n失败 {} 串：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
