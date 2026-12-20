# -*- coding: utf-8 -*-
"""梁交点打断：把选中的梁在与「当前视图内任意结构梁」的交点处打断。
求交对象 = 当前视图内所有结构梁（含未选中的）；打断对象 = 仅选中的梁。
写模型标准流程：读取选择集 → 计算交点 → 预览确认 → 单个事务打断 → 统计成功/失败 → 一次 Ctrl+Z 撤销全部。
在 Revit 2018~2026 都能运行。

v0.1.2：打断阶段直接沿用求交算出的归一化参数，不再重投影；失败原因完整显示。
v0.1.3：求交对象从「仅选中梁之间」扩展到「当前视图内所有结构梁」——
        选中的梁与未选中的梁相交时也会被打断；未选中的梁不会被改动。
v0.1.4：按用户更正，求交改为「三维真实相交」——直线梁用三维解析法求交并要求两线段共面，
        平面上看着交叉但标高不同（三维异面）的梁不再被误判为相交；圆弧梁仍用 Curve.Intersect（本身就是三维求交）。
"""
from pyrevit import revit, DB, forms
import clr


# ---- 跨版本兼容（Revit 2018–2026）----
def eid_int(eid):
    """ElementId -> int。2024+ 有 .Value，2018-2025 有 .IntegerValue（2026 已删）。"""
    v = getattr(eid, "Value", None)
    return int(v) if v is not None else int(eid.IntegerValue)


MM = 304.8
TITLE = "梁交点打断"
EPS = 1e-6       # 归一化参数须满足 EPS < t < 1-EPS（远离梁两端）
PARA_EPS = 1e-9  # 三维向量判平行阈值
COPLANAR_TOL = 1e-3  # 异面判定容差（英尺，约 0.3mm）：两线段最近距离超过此值视为异面不相交
BB_TOL = 1e-3    # 三维包围盒粗筛的容差（英尺）


def is_beam(e):
    """是不是结构梁（结构框架类别的族实例）。"""
    if not isinstance(e, DB.FamilyInstance):
        return False
    cat = e.Category
    if cat is None:
        return False
    return cat.Id == DB.ElementId(DB.BuiltInCategory.OST_StructuralFraming)


def curve_of(e):
    """梁的定位曲线；不是曲线驱动的构件返回 None。"""
    if e is None:
        return None
    loc = e.Location
    if not isinstance(loc, DB.LocationCurve):
        return None
    try:
        return loc.Curve
    except Exception:
        return None


def bb_overlap_3d(a, b):
    """两个包围盒在三维空间是否相交（含标高），用于三维求交前的粗筛。"""
    if a is None or b is None:
        return False
    t = BB_TOL
    return (a.Min.X <= b.Max.X + t and b.Min.X <= a.Max.X + t and
            a.Min.Y <= b.Max.Y + t and b.Min.Y <= a.Max.Y + t and
            a.Min.Z <= b.Max.Z + t and b.Min.Z <= a.Max.Z + t)


def lerp(c, t):
    """直线上归一化参数 t 处的点；用两端点线性插值。"""
    p0 = c.GetEndPoint(0)
    p1 = c.GetEndPoint(1)
    return DB.XYZ(p0.X + t * (p1.X - p0.X),
                  p0.Y + t * (p1.Y - p0.Y),
                  p0.Z + t * (p1.Z - p0.Z))


def line3_intersect(ca, cb):
    """两条直线梁在三维空间的线段求交，返回 (ta, tb)（各自归一化参数）或 None。
    真正的三维相交：要求两线段共面且交点重合；平面上看着交叉但标高不同（三维异面）
    的梁会判为不相交，不会打断。
    算法：以 A 线段为基准解参数；把交点同时投影到两线段上，若两处三维点重合（距离<=容差）
    则确实相交。用「点到直线的垂足」而非直接线性组合，保证即使两线段端点取整不同也能对齐。
    """
    a0 = ca.GetEndPoint(0)
    a1 = ca.GetEndPoint(1)
    b0 = cb.GetEndPoint(0)
    b1 = cb.GetEndPoint(1)
    ua = DB.XYZ(a1.X - a0.X, a1.Y - a0.Y, a1.Z - a0.Z)  # A 方向
    ub = DB.XYZ(b1.X - b0.X, b1.Y - b0.Y, b1.Z - b0.Z)  # B 方向
    la = ua.GetLength()
    lb = ub.GetLength()
    if la <= 0 or lb <= 0:
        return None
    # 判平行：夹角正弦 <= 阈值
    uan = ua.Normalize()
    ubn = ub.Normalize()
    cross = uan.CrossProduct(ubn)
    if cross.GetLength() <= PARA_EPS:
        return None  # 平行或共线，不处理
    # 解两条无限直线的最近点参数（单位：长度），用标准化方向
    # 令 P(t)=a0+t*uan, Q(s)=b0+s*ubn，求 |P-Q| 最小的 t,s
    w0 = DB.XYZ(a0.X - b0.X, a0.Y - b0.Y, a0.Z - b0.Z)
    dot_ab = uan.DotProduct(ubn)
    dot_aw = uan.DotProduct(w0)
    dot_bw = ubn.DotProduct(w0)
    den = 1.0 - dot_ab * dot_ab
    if den <= PARA_EPS:
        return None
    t = (dot_ab * dot_bw - dot_aw) / den            # A 上最近点（长度）
    s = (dot_bw - dot_ab * dot_aw) / den            # B 上最近点（长度）
    pa = DB.XYZ(a0.X + t * uan.X, a0.Y + t * uan.Y, a0.Z + t * uan.Z)
    qb = DB.XYZ(b0.X + s * ubn.X, b0.Y + s * ubn.Y, b0.Z + s * ubn.Z)
    d = DB.XYZ(pa.X - qb.X, pa.Y - qb.Y, pa.Z - qb.Z)
    if d.GetLength() > COPLANAR_TOL:
        return None  # 三维异面：两直线最近距离不为 0
    # 归一化到各自线段的 0~1 参数，并须落在内部
    ta = t / la
    tb = s / lb
    if EPS < ta < 1.0 - EPS and EPS < tb < 1.0 - EPS:
        return ta, tb
    return None  # 交点在延长线上或落在端点附近


def curve_param_at(curve, point):
    """交点 point 在曲线 curve 上的归一化参数。
    直线用向量点积自己算（不依赖 Curve.Project，避免标高差/投影容差导致失败）；
    圆弧等曲线退回 Project + ComputeNormalizedParameter。返回 t 或 None。"""
    if isinstance(curve, DB.Line):
        p0 = curve.GetEndPoint(0)
        p1 = curve.GetEndPoint(1)
        dx = p1.X - p0.X
        dy = p1.Y - p0.Y
        dz = p1.Z - p0.Z
        den = dx * dx + dy * dy + dz * dz
        if den <= 0:
            return None
        t = ((point.X - p0.X) * dx + (point.Y - p0.Y) * dy +
             (point.Z - p0.Z) * dz) / den
        return t if (EPS < t < 1.0 - EPS) else None
    try:
        proj = curve.Project(point)
        if proj is None or proj.Distance > 1e-3:
            return None
        t = curve.ComputeNormalizedParameter(proj.XYZPoint)
        return t if (t is not None and EPS < t < 1.0 - EPS) else None
    except Exception:
        return None


def curve_intersect_points(ca, cb):
    """通用曲线（含圆弧）求交：用 clr.Reference 显式传 out 参数，避免重载选错。
    返回曲线上的交点 XYZ 列表。"""
    pts = []
    try:
        out = clr.Reference[DB.IntersectionResultArray]()
        ca.Intersect(cb, out)
        arr = out.Value
        if arr is not None:
            for i in range(arr.Size):
                pts.append(arr[i].XYZPoint)
    except Exception:
        pass
    return pts


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（不能在族编辑器里）。", title=TITLE)
        return
    if doc.IsReadOnly:
        forms.alert("当前文档是只读的，无法打断梁。", title=TITLE)
        return

    ids = list(revit.uidoc.Selection.GetElementIds())
    diag = []
    diag.append("选中图元：{} 个".format(len(ids)))
    if not ids:
        forms.alert("请先在视图里框选要打断的梁，再运行插件。", title=TITLE)
        return

    # 1) 选中的梁 = 打断目标（记录其 id 用于判断“谁该被打断”）
    selected_ids = set()
    selected = []   # [(ElementId, curve, bbox)]
    for eid in ids:
        e = doc.GetElement(eid)
        if e is None or not is_beam(e):
            continue
        try:
            if not e.CanSplit:
                continue
        except Exception:
            continue
        cv = curve_of(e)
        if cv is None or cv.Length <= 0:
            continue
        selected_ids.add(eid_int(e.Id))
        selected.append((e.Id, cv, e.get_BoundingBox(None)))
    diag.append("选中的可打断梁：{} 根".format(len(selected)))
    for idx, (_sid, scv, _sbb) in enumerate(selected[:12]):
        try:
            p0 = scv.GetEndPoint(0)
            p1 = scv.GetEndPoint(1)
            kind = "直线" if isinstance(scv, DB.Line) else "曲线"
            diag.append("  [选中{}] {} Z={:.0f}~{:.0f}mm".format(
                idx + 1, kind, p0.Z * MM, p1.Z * MM))
        except Exception:
            pass
    if not selected:
        forms.alert("选中的图元里没有可打断的梁。\n\n【诊断】\n" + "\n".join(diag), title=TITLE)
        return

    # 2) 求交对象 = 当前视图内所有结构梁（含未选中的）
    #    限定在当前视图，避免拿全模型的梁求交导致跨楼层无关梁参与计算。
    view = revit.uidoc.ActiveView
    view_name = "未知"
    try:
        view_name = view.Name
    except Exception:
        pass
    pool = []   # [(ElementId, curve, bbox)] 视图内所有梁
    try:
        refs = (DB.FilteredElementCollector(doc, view.Id)
                .OfCategory(DB.BuiltInCategory.OST_StructuralFraming)
                .WhereElementIsNotElementType()
                .ToElements())
    except Exception as ex:
        forms.alert("读取当前视图的梁失败，请切到平面/天花板/三维视图后重试。\n{}".format(ex),
                    title=TITLE)
        return
    for e in refs:
        cv = curve_of(e)
        if cv is None or cv.Length <= 0:
            continue
        pool.append((e.Id, cv, e.get_BoundingBox(None)))
    diag.append("当前视图：{}；求交范围内的梁：{} 根（含未选中的）".format(view_name, len(pool)))
    for line in diag:
        print(line)

    # 3) 选中梁 × 视图内所有梁 求交；交点只登记在“选中的梁”上
    plan = {}     # int(id) -> (ElementId, [(t, XYZ), ...])  仅含选中梁
    seen = {}     # int(id) -> set(round(t,6))
    cross = 0
    checked = 0
    for ida, ca, bba in selected:
        ka = eid_int(ida)
        for idb, cb, bbb in pool:
            kb = eid_int(idb)
            if kb == ka:
                continue
            if not bb_overlap_3d(bba, bbb):
                continue
            checked += 1
            hits = []   # 只放选中梁上的交点
            if isinstance(ca, DB.Line) and isinstance(cb, DB.Line):
                r = line3_intersect(ca, cb)
                if r is not None:
                    ta, tb = r
                    # 选中梁 A 上的交点一定要打断
                    hits.append((ida, ta, lerp(ca, ta)))
                    # 梁 B 只有在也被选中时才打断
                    if kb in selected_ids:
                        hits.append((idb, tb, lerp(cb, tb)))
            else:
                pts = curve_intersect_points(ca, cb)
                for p in pts:
                    ta = curve_param_at(ca, p)
                    if ta is not None:
                        hits.append((ida, ta, p))
                    if kb in selected_ids:
                        tb = curve_param_at(cb, p)
                        if tb is not None:
                            hits.append((idb, tb, p))

            for eid, t, p in hits:
                k = eid_int(eid)
                key = round(t, 6)
                st = seen.setdefault(k, set())
                if key in st:
                    continue
                st.add(key)
                plan.setdefault(k, (eid, []))[1].append((t, p))
            if hits:
                cross += 1

    diag.append("细查梁对 {} 对，测到交点 {} 处，需打断的选中梁 {} 根".format(
        checked, cross, len(plan)))
    for line in diag:
        print(line)

    if not plan:
        msg = ("选中的梁在当前视图内没有找到需要打断的交点。\n"
               "按三维真实相交判断：中心线必须在空间中真正交于一点。"
               "常见原因：与周围梁在三维上不相交（平面看着交叉但标高不同）、"
               "仅端点相接、平行/共线，或相交梁不在当前视图可见范围内。\n\n"
               "【诊断，可发给开发者】\n" + "\n".join(diag))
        if len(msg) > 2600:
            msg = msg[:2600] + "\n…（完整信息见日志 logs 目录）"
        forms.alert(msg, title=TITLE)
        return

    # 4) 预览确认
    msg = ("检测到 {} 处相交，需打断 {} 根选中梁。\n\n"
           "只要选中的梁与视图内其他梁（无论是否选中）相交，"
           "就在交点处把【选中的梁】打断；未选中的梁不会被改动。"
           "两根都选中的梁相交时，两根都会被打断。\n"
           "交点正好落在梁端点的自动跳过。\n"
           "所有改动在一个事务内完成，写入后按 Ctrl+Z 可一步撤销。\n\n"
           "确定继续吗？").format(cross, len(plan))
    if not forms.alert(msg, title=TITLE, yes=True, no=True):
        return

    # 5) 单个事务：逐梁、逐交点打断
    # segments: [(段id, 该段在原梁上的参数区间 lo, hi)]，用于处理同一根梁多个交点时的参数映射
    ok_splits = 0
    failed = 0
    touched = 0
    fail_log = []
    with revit.Transaction(TITLE):
        for k in plan:
            seed, items = plan[k]
            items = sorted(items, key=lambda x: x[0], reverse=True)  # 先断远端
            segments = [(seed, 0.0, 1.0)]
            touched += 1
            for t, p in items:
                placed = False
                for idx in range(len(segments)):
                    sid, lo, hi = segments[idx]
                    if not (lo < t < hi):
                        continue
                    rt = (t - lo) / (hi - lo)   # 交点的相对参数（相对当前段）
                    if not (EPS < rt < 1.0 - EPS):
                        continue
                    seg = doc.GetElement(sid)
                    if seg is None:
                        fail_log.append("梁{} 段{} 找不到图元".format(eid_int(seed), eid_int(sid)))
                        continue
                    try:
                        can = seg.CanSplit
                    except Exception as ex:
                        can = False
                        fail_log.append("梁{} CanSplit读取失败: {}".format(eid_int(seed), ex))
                    if not can:
                        fail_log.append("梁{} 段{} 不可打断 rt={:.4f}".format(
                            eid_int(seed), eid_int(sid), rt))
                        continue
                    try:
                        new_id = seg.Split(rt)
                        # Split 后原 id 保留 [lo,t] 段，新 id 为 [t,hi] 段
                        segments[idx] = (sid, lo, t)
                        segments.append((new_id, t, hi))
                        ok_splits += 1
                        placed = True
                        break
                    except Exception as ex:
                        fail_log.append("梁{} Split({:.4f}) 失败: {}".format(
                            eid_int(seed), rt, ex))
                        continue
                if not placed:
                    failed += 1

    for line in fail_log:
        print("[失败] " + line)

    msg = "完成：成功打断 {} 处，涉及 {} 根梁；失败/跳过 {} 处。\n".format(
        ok_splits, touched, failed)
    if fail_log:
        msg += "\n【失败原因，可发给开发者】\n" + "\n".join(fail_log[:12])
    msg += "\n按 Ctrl+Z 可撤销。"
    if len(msg) > 2600:
        msg = msg[:2600] + "\n…（完整见日志 logs 目录）"
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
