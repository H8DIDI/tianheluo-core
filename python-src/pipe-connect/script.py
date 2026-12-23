# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管线\n自动连接"
__author__ = "tianheluo"
__doc__ = ("选中两根或多根管道/风管/桥架/线管，一键在三维里连起来：相交的自动修剪/延伸并加弯头；一根的端头对着另一根中间的加三通；"
           "同一直线上断开的接上（加直通）；高度不同、平面交叉的自动加一段立管、两头弯头（翻弯连接）；平行错开的用斜段加两个弯头连上。\n"
           "管件按各管道类型「布管系统配置」里设的族来放，没设的会提示（可用「管件选择设置」插件先设好）。先预览，一次 Ctrl+Z 撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）。点、向量都是 (x, y, z) 元组，单位英尺。
# ============================================================
import math as _m


def v_sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def v_add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def v_mul(a, k):
    return (a[0] * k, a[1] * k, a[2] * k)


def v_dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def v_cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def v_len(a):
    return _m.sqrt(v_dot(a, a))


def v_unit(a):
    n = v_len(a)
    return v_mul(a, 1.0 / n) if n > 1e-12 else (0.0, 0.0, 0.0)


def closest_on_lines(p0, d0, p1, d1):
    """两条无限长直线 p0 + t·d0 与 p1 + s·d1 的最近点参数 (t, s, 距离)；平行返回 None。d0、d1 不必单位化。"""
    a, b, c = v_dot(d0, d0), v_dot(d0, d1), v_dot(d1, d1)
    w = v_sub(p0, p1)
    d, e = v_dot(d0, w), v_dot(d1, w)
    den = a * c - b * b
    if den < 1e-12 * a * c:
        return None
    t = (b * e - c * d) / den
    s = (a * e - b * d) / den
    q0 = v_add(p0, v_mul(d0, t))
    q1 = v_add(p1, v_mul(d1, s))
    return t, s, v_len(v_sub(q0, q1))


def is_parallel(d0, d1, tol_deg=1.0):
    return v_len(v_cross(v_unit(d0), v_unit(d1))) < _m.sin(_m.radians(tol_deg))


def point_line_dist(p, a, d):
    """点 p 到直线 a + t·d 的距离和参数 t。"""
    dd = v_dot(d, d)
    t = v_dot(v_sub(p, a), d) / dd if dd > 1e-12 else 0.0
    return v_len(v_sub(p, v_add(a, v_mul(d, t)))), t


def where_on(t, length, end_tol):
    """直线参数 t（0..1 对应线段两端）落在哪：'start' / 'end'（离端点 end_tol 以内或在外面）、'inside'（中间）。"""
    if t * length <= end_tol:
        return "start"
    if (1.0 - t) * length <= end_tol:
        return "end"
    return "inside"


def plan_job(a0, a1, b0, b1, tol=0.01, end_tol=1.0):
    """两段管线（端点 a0-a1、b0-b1）应该怎么连。返回 dict：
      kind = 'elbow'（相交，两端都在交点附近）/ 'tee'（a 的端头对着 b 的中间，或反过来）/ 'cross'（都穿过交点，不处理）
             'union'（同一直线、端头相对）/ 'riser'（都水平、高度不同、平面上交叉 → 加立管）/ 'bridge'（其它：直接连最近两端）
      p = 交点（elbow/tee），pa/pb = riser 时两根管在交点处的点，ea/eb = 'start'/'end' 用哪一头（tee 时主管那根为 None）
      branch = 'a'/'b'（tee 时哪根是支管）"""
    da, db = v_sub(a1, a0), v_sub(b1, b0)
    la, lb = v_len(da), v_len(db)
    if la < 1e-9 or lb < 1e-9:
        return {"kind": "none"}
    if is_parallel(da, db):
        dist, _t = point_line_dist(b0, a0, da)
        if dist < tol:
            j = _bridge(a0, a1, b0, b1)          # 同一直线：用离得最近的两头
            j["kind"] = "union"
            return j
        return _bridge(a0, a1, b0, b1)
    r = closest_on_lines(a0, da, b0, db)
    if r is not None and r[2] < tol:
        t, s, _d = r
        wa, wb = where_on(t, la, end_tol), where_on(s, lb, end_tol)
        p = v_add(a0, v_mul(da, t))
        if wa != "inside" and wb != "inside":
            return {"kind": "elbow", "p": p, "ea": wa, "eb": wb}
        if wa != "inside" and wb == "inside":
            return {"kind": "tee", "p": p, "ea": wa, "eb": None, "branch": "a"}
        if wb != "inside" and wa == "inside":
            return {"kind": "tee", "p": p, "ea": None, "eb": wb, "branch": "b"}
        return {"kind": "cross", "p": p}
    horiz = abs(da[2]) < 1e-6 * la and abs(db[2]) < 1e-6 * lb
    if horiz:
        pa0, pda = (a0[0], a0[1], 0.0), (da[0], da[1], 0.0)
        pb0, pdb = (b0[0], b0[1], 0.0), (db[0], db[1], 0.0)
        r = closest_on_lines(pa0, pda, pb0, pdb)
        if r is not None:
            t, s, _d = r
            wa, wb = where_on(t, la, end_tol), where_on(s, lb, end_tol)
            pa = v_add(a0, v_mul(da, t))
            pb = v_add(b0, v_mul(db, s))
            if abs(pa[2] - pb[2]) > tol and not (wa == "inside" and wb == "inside"):
                job = {"kind": "riser", "pa": pa, "pb": pb, "ea": None if wa == "inside" else wa,
                       "eb": None if wb == "inside" else wb}
                return job
    return _bridge(a0, a1, b0, b1)


def _bridge(a0, a1, b0, b1):
    best = None
    for ea, pa in (("start", a0), ("end", a1)):
        for eb, pb in (("start", b0), ("end", b1)):
            d = v_len(v_sub(pa, pb))
            if best is None or d < best[0]:
                best = (d, ea, eb)
    return {"kind": "bridge", "ea": best[1], "eb": best[2], "gap": best[0]}


def pair_up(items, max_gap):
    """多根管自动配对：items = [(id, a0, a1, free_start, free_end)]。每根管的每个空着的端头，
    找离它最近（到对方线段的距离）的另一根管，按距离从近到远贪心配对，一个端头只用一次。返回 [(id_a, id_b)]（不重复）。"""
    cands = []
    for i, (ia, a0, a1, fs, fe) in enumerate(items):
        for end, p, free in (("start", a0, fs), ("end", a1, fe)):
            if not free:
                continue
            for j, (ib, b0, b1, _fs, _fe) in enumerate(items):
                if i == j:
                    continue
                d = seg_dist(p, b0, b1)
                if d <= max_gap:
                    cands.append((d, ia, end, ib))
    cands.sort(key=lambda c: c[0])
    used_end, pairs, seen = set(), [], set()
    for d, ia, end, ib in cands:
        if (ia, end) in used_end:
            continue
        k = tuple(sorted((ia, ib)))
        if k in seen:
            continue
        used_end.add((ia, end))
        seen.add(k)
        pairs.append((ia, ib))
    return pairs


def seg_dist(p, a, b):
    d = v_sub(b, a)
    dd = v_dot(d, d)
    t = 0.0 if dd < 1e-12 else max(0.0, min(1.0, v_dot(v_sub(p, a), d) / dd))
    return v_len(v_sub(p, v_add(a, v_mul(d, t))))


KIND_TEXT = {"elbow": "修剪/延伸后加弯头", "tee": "支管接到主管中间加三通", "union": "同一直线接上加直通",
             "riser": "加一段立管、两头弯头（翻弯）", "bridge": "最近两端加连接段和弯头", "cross": "十字交叉（不处理，请手动加四通）",
             "none": "长度为零，跳过"}


# ============================================================
# Revit
# ============================================================
import clr
clr.AddReference('RevitAPI')
clr.AddReference('RevitAPIUI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
import System
from System.Collections.Generic import List
from pyrevit import revit, DB, UI, forms
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "管线自动连接"
FT = 304.8
MEP_CLASSES = (DB.MEPCurve,)


def xyz(p):
    return (p.X, p.Y, p.Z)


def XYZ(t):
    return DB.XYZ(t[0], t[1], t[2])


def kind_name(e):
    try:
        return e.Category.Name
    except Exception:
        return "管线"


def curve_of(e):
    c = e.Location.Curve
    return xyz(c.GetEndPoint(0)), xyz(c.GetEndPoint(1))


def end_conn(e, which):
    """管线 start/end 那一头的连接件。"""
    a0, a1 = curve_of(e)
    p = a0 if which == "start" else a1
    best, bd = None, None
    for c in e.ConnectorManager.Connectors:
        if c.ConnectorType != DB.ConnectorType.End:
            continue
        d = v_len(v_sub(xyz(c.Origin), p))
        if bd is None or d < bd:
            best, bd = c, d
    return best


def conn_at(e, p):
    best, bd = None, None
    for c in e.ConnectorManager.Connectors:
        if c.ConnectorType != DB.ConnectorType.End:
            continue
        d = v_len(v_sub(xyz(c.Origin), p))
        if bd is None or d < bd:
            best, bd = c, d
    return best


def is_free(e, which):
    c = end_conn(e, which)
    return c is not None and not c.IsConnected


def set_end(e, which, p):
    """把管线的 start/end 那一头挪到点 p（另一头不动）。"""
    a0, a1 = curve_of(e)
    if which == "start":
        a0 = p
    else:
        a1 = p
    if v_len(v_sub(a0, a1)) < 0.01:
        raise Exception("修剪后长度太短")
    e.Location.Curve = DB.Line.CreateBound(XYZ(a0), XYZ(a1))


def copy_as(doc, e, p0, p1):
    """复制管线 e（类型、系统、尺寸、参数都一样），改成 p0→p1 这一段。"""
    ids = DB.ElementTransformUtils.CopyElement(doc, e.Id, DB.XYZ(0, 0, 0))
    ne = doc.GetElement(list(ids)[0])
    ne.Location.Curve = DB.Line.CreateBound(XYZ(p0), XYZ(p1))
    return ne


def break_at(doc, e, p):
    """把管线在点 p 打断，返回 (前半段, 后半段)。只支持水管、风管（Revit 自带打断接口）。"""
    if isinstance(e, DB.Plumbing.Pipe):
        nid = DB.Plumbing.PlumbingUtils.BreakCurve(doc, e.Id, XYZ(p))
    elif isinstance(e, DB.Mechanical.Duct):
        nid = DB.Mechanical.MechanicalUtils.BreakCurve(doc, e.Id, XYZ(p))
    else:
        raise Exception("桥架/线管不支持在中间打断加三通，请手动处理")
    return e, doc.GetElement(nid)


def fit_err(ex, what):
    m = "%s" % ex
    return "加%s失败：%s（请检查该类型的「布管系统配置」里有没有设%s族，可用「管件选择设置」插件设置）" % (what, m.split("\n")[0][:80], what)


def connect_pair(doc, a, b, job, tol_end):
    """按 plan_job 的结果连 a、b。返回说明文字；失败抛异常（调用方用子事务回滚这一对）。"""
    k = job["kind"]
    if k in ("none", "cross"):
        raise Exception(KIND_TEXT[k])
    if k == "elbow":
        set_end(a, job["ea"], job["p"])
        set_end(b, job["eb"], job["p"])
        doc.Regenerate()
        try:
            doc.Create.NewElbowFitting(end_conn(a, job["ea"]), end_conn(b, job["eb"]))
        except Exception as ex:
            raise Exception(fit_err(ex, "弯头"))
        return "弯头"
    if k == "tee":
        br, main, be = (a, b, job["ea"]) if job["branch"] == "a" else (b, a, job["eb"])
        set_end(br, be, job["p"])
        m1, m2 = break_at(doc, main, job["p"])
        doc.Regenerate()
        try:
            doc.Create.NewTeeFitting(conn_at(m1, job["p"]), conn_at(m2, job["p"]), end_conn(br, be))
        except Exception as ex:
            raise Exception(fit_err(ex, "三通"))
        return "三通"
    if k == "union":
        ea, eb = job["ea"], job["eb"]
        pa = curve_of(a)[0 if ea == "start" else 1]
        pb = curve_of(b)[0 if eb == "start" else 1]
        if v_len(v_sub(pa, pb)) > 0.005:
            set_end(a, ea, pb)            # 延伸 a 碰到 b
            doc.Regenerate()
        ca, cb = end_conn(a, ea), end_conn(b, eb)
        try:
            doc.Create.NewUnionFitting(ca, cb)
            return "直通"
        except Exception:
            ca.ConnectTo(cb)              # 没设直通族时直接连上
            return "直接连接"
    if k == "riser":
        pa, pb = job["pa"], job["pb"]
        made = []
        if job["ea"] is not None:
            set_end(a, job["ea"], pa)
        else:
            a1, a2 = break_at(doc, a, pa)
        if job["eb"] is not None:
            set_end(b, job["eb"], pb)
        else:
            b1, b2 = break_at(doc, b, pb)
        r = copy_as(doc, a if job["ea"] is not None else b, pa, pb)
        doc.Regenerate()
        try:
            if job["ea"] is not None:
                doc.Create.NewElbowFitting(end_conn(a, job["ea"]), conn_at(r, pa))
            else:
                doc.Create.NewTeeFitting(conn_at(a1, pa), conn_at(a2, pa), conn_at(r, pa))
            if job["eb"] is not None:
                doc.Create.NewElbowFitting(end_conn(b, job["eb"]), conn_at(r, pb))
            else:
                doc.Create.NewTeeFitting(conn_at(b1, pb), conn_at(b2, pb), conn_at(r, pb))
        except Exception as ex:
            raise Exception(fit_err(ex, "弯头/三通"))
        return "立管 %.0f mm" % (abs(pa[2] - pb[2]) * FT)
    if k == "bridge":
        ea, eb = job["ea"], job["eb"]
        pa = curve_of(a)[0 if ea == "start" else 1]
        pb = curve_of(b)[0 if eb == "start" else 1]
        if job.get("gap", 1) < 0.01:
            end_conn(a, ea).ConnectTo(end_conn(b, eb))
            return "端头重合，直接连接"
        r = copy_as(doc, a, pa, pb)
        doc.Regenerate()
        out = []
        for e, end, p in ((a, ea, pa), (b, eb, pb)):
            ce, cr = end_conn(e, end), conn_at(r, p)
            de = v_sub(curve_of(e)[1], curve_of(e)[0])
            dr = v_sub(curve_of(r)[1], curve_of(r)[0])
            try:
                if is_parallel(de, dr):
                    try:
                        doc.Create.NewUnionFitting(ce, cr)
                    except Exception:
                        ce.ConnectTo(cr)
                    out.append("直通")
                else:
                    doc.Create.NewElbowFitting(ce, cr)
                    out.append("弯头")
            except Exception as ex:
                raise Exception(fit_err(ex, "弯头"))
        return "连接段 + " + "、".join(out)
    raise Exception("不认识的连接方式")


def main():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    mep = [e for e in sel if isinstance(e, DB.MEPCurve) and not isinstance(e, DB.Electrical.Wire)
           and isinstance(getattr(e, "Location", None), DB.LocationCurve)
           and isinstance(e.Location.Curve, DB.Line)]
    if len(mep) < 2:
        forms.alert("请先选中至少两根直的管道 / 风管 / 桥架 / 线管（软管、弧形管不处理），再运行。", title=TITLE)
        return
    c = rk_ask("pipe-connect", TITLE, "已选 %d 根管线。两根时直接连，多根时自动配对。" % len(mep), [
        ("gap", "多远以内才配对（毫米）", "text", "3000"), ("tol", "轴线允许错开（毫米）", "text", "10"),
        ("end", "端头范围（毫米）", "text", "300")], {"gap": (1, 100000), "tol": (0.1, 500), "end": (0, 10000)}, "下一步")
    if c is None:
        return
    max_gap = c["gap"] / FT
    byid = dict((thl_eid(e.Id), e) for e in mep)
    items = []
    for e in mep:
        a0, a1 = curve_of(e)
        items.append((thl_eid(e.Id), a0, a1, is_free(e, "start"), is_free(e, "end")))
    if len(mep) == 2:
        pairs = [(items[0][0], items[1][0])]
    else:
        pairs = pair_up(items, max_gap)
    if not pairs:
        forms.alert("没有找到能配对的管线：每根管的空端头离别的管都超过 {:.0f} mm，或端头都已经接了东西。".format(max_gap * FT), title=TITLE)
        return
    tol, end_tol = c["tol"] / FT, c["end"] / FT
    jobs = []
    for ia, ib in pairs:
        a, b = byid[ia], byid[ib]
        if type(a) is not type(b):
            jobs.append((a, b, {"kind": "none"}, "类型不同（{} 和 {}）不能直接连".format(kind_name(a), kind_name(b))))
            continue
        a0, a1 = curve_of(a)
        b0, b1 = curve_of(b)
        job = plan_job(a0, a1, b0, b1, tol=tol, end_tol=end_tol)
        jobs.append((a, b, job, KIND_TEXT.get(job["kind"], job["kind"])))
    lines = ["将连接 {} 对管线：".format(len(jobs)), ""]
    for a, b, job, txt in jobs[:20]:
        lines.append("· {} {} ↔ {}：{}".format(kind_name(a), thl_eid(a.Id), thl_eid(b.Id), txt))
    if len(jobs) > 20:
        lines.append("…… 共 {} 对".format(len(jobs)))
    lines += ["", "每一对单独处理，失败的那对会还原不影响其它；全部在一个事务里，一次 Ctrl+Z 撤销。继续吗？"]
    if not forms.alert("\n".join(lines), title=TITLE, yes=True, no=True):
        return
    ok, bad = [], []
    with revit.Transaction(TITLE):
        for a, b, job, txt in jobs:
            if job["kind"] in ("none", "cross"):
                bad.append("{} ↔ {}：{}".format(thl_eid(a.Id), thl_eid(b.Id), txt))
                continue
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                if not a.IsValidObject or not b.IsValidObject:
                    raise Exception("这根管已在前面被打断，请对这一对单独再运行一次")
                res = connect_pair(doc, a, b, job, end_tol)
                st.Commit()
                ok.append("{} ↔ {}：{}".format(thl_eid(a.Id), thl_eid(b.Id), res))
            except Exception as ex:
                if st.HasStarted() and not st.HasEnded():
                    st.RollBack()
                bad.append("{} ↔ {}：{}".format(thl_eid(a.Id), thl_eid(b.Id), ex))
    msg = ["完成：连上 {} 对，没连上 {} 对。".format(len(ok), len(bad))]
    if ok:
        msg += [""] + ok[:15]
    if bad:
        msg += ["", "没连上的："] + bad[:15]
    msg.append("\n不满意按 Ctrl+Z 一次撤销。")
    forms.alert("\n".join(msg), title=TITLE)


if __name__ == "__main__":
    main()
