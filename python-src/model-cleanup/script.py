# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型清理\n瘦身"
__author__ = "yz"
__doc__ = ("清理模型里的「垃圾」和常见警告：删除「同一位置有相同实例」的重复图元、按 Revit「清除未使用项」的清单清理未使用的族和类型，"
           "并可批量处理其它警告：已连接但不相交（取消连接）、线稍微偏离轴（摆正）、标记值重复（自动加后缀）、线重叠（删被盖住的短线）、"
           "多个房间/空间在同一区域（删多余的）、房间标记在房间外（移回房间）、房间未闭合（删除），其余警告可选「删除较新的构件」或导出清单。\n"
           "会修改模型：先预览确认，一次 Ctrl+Z 全部撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试：tests/test_ref_ports.py）
# ============================================================
import math as _m

# 警告种类：(键, 名称, 处理方式, 描述关键词（中文版/英文版 Revit 的警告文字，小写比较，全部命中才算）)
WARN_KINDS = [
    ("dup", "同一位置有相同实例", "删除重复的（每组留 1 个）", []),
    ("unjoin", "构件已连接但不相交", "取消连接", [["连接", "不相交"], ["joined", "not intersect"]]),
    ("offaxis", "线/墙稍微偏离轴", "转正到最近的 0°/90°", [["偏离轴"], ["off axis"]]),
    ("mark", "标记值重复", "重复的改成「原值-2、-3…」", [["标记", "重复"], ["duplicate", "mark"]]),
    ("lines", "线重叠", "删除被完全盖住的那条线", [["线", "重叠"], ["lines overlap"]]),
    ("room_multi", "多个房间/空间在同一闭合区域", "保留最早建的，删除多余的", [["多个", "同一"], ["multiple", "same"]]),
    ("tag_out", "房间/空间标记在房间外", "把标记移回房间中心", [["标记", "之外"], ["标记", "外部"], ["tag", "outside"]]),
    ("room_open", "房间/空间未闭合", "删除这个房间/空间（房间数据会丢失）", [["不", "闭合"], ["not in a properly"], ["not enclosed"]]),
]
KIND_NAME = dict((k[0], k[1]) for k in WARN_KINDS)
KIND_ACTION = dict((k[0], k[2]) for k in WARN_KINDS)
OTHER_ACTION = "删除每条警告里较新的那个构件（慎用）"


def classify(desc, is_dup=False):
    """警告文字 → 种类键；认不出返回 'other'。重复实例按 GUID 认（is_dup），不靠文字。"""
    if is_dup:
        return "dup"
    t = (desc or "").lower()
    if "type mark" in t or "类型标记" in t:
        return "other"           # 类型标记重复是类型参数，不按实例标记改
    for key, _n, _a, groups in WARN_KINDS:
        for words in groups:
            if words and all(w in t for w in words):
                return key        # 表里「多个房间在同一区域」排在「未闭合」前面，先判多个
    return "other"


def next_mark(base, used):
    """标记 base 重复时给出不重复的新值：base-2、base-3…（used 是已占用的值集合，会被更新）。"""
    n = 2
    while True:
        cand = "%s-%d" % (base, n)
        if cand not in used:
            used.add(cand)
            return cand
        n += 1


def snap_angle(dx, dy, max_deg=2.0):
    """平面方向 (dx, dy) 离最近的 0°/90°/180°/270° 差多少（弧度，逆时针为正）。
    已经是正的（< 1e-9）或偏得太多（> max_deg，可能本来就是斜的）返回 0。"""
    if abs(dx) < 1e-12 and abs(dy) < 1e-12:
        return 0.0
    a = _m.atan2(dy, dx)
    q = _m.pi / 2
    d = a - round(a / q) * q
    if abs(d) < 1e-9 or abs(d) > _m.radians(max_deg):
        return 0.0
    return d


def contained(a0, a1, b0, b1, tol=1e-4):
    """二维线段 b 是否完全落在线段 a 上（共线且两端都在 a 的范围内）。点为 (x, y)。"""
    ax, ay = a1[0] - a0[0], a1[1] - a0[1]
    la = _m.hypot(ax, ay)
    if la < tol:
        return False
    for p in (b0, b1):
        px, py = p[0] - a0[0], p[1] - a0[1]
        if abs(ax * py - ay * px) / la > tol:      # 到 a 所在直线的距离
            return False
        t = (ax * px + ay * py) / (la * la)
        if t < -tol / la or t > 1 + tol / la:
            return False
    return True


def newest_to_delete(ids):
    """「删除较新的构件」：一条警告里 id 最大的那个（Revit 里 id 越大越晚建）；少于 2 个不删。"""
    ids = sorted(set(ids))
    return ids[-1] if len(ids) >= 2 else None


def csv_cell(s):
    s = "%s" % (s,)
    if any(c in s for c in ',"\n'):
        s = '"' + s.replace('"', '""') + '"'
    return s


# ============================================================
# Revit
# ============================================================
import io
import os
import time
import clr
import System
from System import Guid
from System.Collections.Generic import List

from pyrevit import revit, DB, forms

# @include _shared/compat.py

TITLE = "模型清理瘦身"
MAX_PURGE_ROUNDS = 3     # 删掉一批后可能释放出新的未使用项，最多清几轮

# 这些类别的图元即使位置完全重叠也不删除（「删除较新的构件」也不碰）
PROTECTED_CATEGORIES = [
    "OST_Rooms", "OST_MEPSpaces", "OST_Areas", "OST_Levels", "OST_Grids",
    "OST_ReferencePlanes", "OST_Viewports",
]
# 这些类别的类型即使在清除清单里也不删
NEVER_PURGED_CATEGORIES = ["OST_Wire"]

# Revit 自带的性能顾问规则「项目包含未使用的族和类型」= 「清除未使用项」用的清单
PURGE_RULE_GUID = "e8c63650-70b7-435a-9010-ec97660c1bda"

eid_int = thl_eid
INVALID = -1


def category_ids(names):
    """类别名列表 -> 类别 id(int) 集合；某个年份没有的类别自动跳过。"""
    ids = set()
    for name in names:
        bic = getattr(DB.BuiltInCategory, name, None)
        if bic is not None:
            ids.add(eid_int(thl_make_eid(bic)))
    return ids


# ---- 扫描：清除未使用项 ----
def purge_rule_id():
    adviser = DB.PerformanceAdviser.GetPerformanceAdviser()
    want = Guid(PURGE_RULE_GUID)
    for rid in adviser.GetAllRuleIds():
        if rid.Guid == want:
            return rid
    return None


def find_purgeable(doc, rule_id, skip_cats):
    """Revit 判定为可清除的族/类型（跳过锁定的、以及 skip_cats 类别的）。
    不自己按「有没有实例」判断：幕墙竖梃、嵌板、轮廓等类型没有实例也在被引用，删了会破坏模型。"""
    rules = List[DB.PerformanceAdviserRuleId]()
    rules.Add(rule_id)
    found, seen = [], set()
    for msg in DB.PerformanceAdviser.GetPerformanceAdviser().ExecuteRules(doc, rules):
        for eid in msg.GetFailingElements():
            k = eid_int(eid)
            if k in seen:
                continue
            seen.add(k)
            e = doc.GetElement(eid)
            if e is None or e.Pinned:
                continue
            cat = e.Category
            if cat is not None and eid_int(cat.Id) in skip_cats:
                continue
            found.append(e)
    return found


# ---- 扫描：重复图元 ----
def hosted_counts(doc):
    counts = {}
    for fi in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance).WhereElementIsNotElementType():
        try:
            host = fi.Host
        except Exception:
            host = None
        if host is not None:
            k = eid_int(host.Id)
            counts[k] = counts.get(k, 0) + 1
    return counts


def duplicate_key(e, protected):
    """图元的「身份指纹」：类型、位置、标高、阶段、所属视图都相同才算重复。不该删或无法判断时返回 None。"""
    try:
        if e is None or e.Pinned or isinstance(e, DB.View):
            return None
        cat = e.Category
        if cat is None or eid_int(cat.Id) in protected:
            return None
        if eid_int(e.GroupId) != INVALID:     # 组里的图元不能单独删除
            return None
        box = e.get_BoundingBox(None)
        if box is None:
            return None
        coords = []
        for p in (box.Min, box.Max):
            coords.extend([round(p.X, 4), round(p.Y, 4), round(p.Z, 4)])
        return (eid_int(e.GetTypeId()), eid_int(e.LevelId), eid_int(e.OwnerViewId),
                eid_int(e.CreatedPhaseId), eid_int(e.DemolishedPhaseId)) + tuple(coords)
    except Exception:
        return None


DUP_GUID = DB.BuiltInFailures.OverlapFailures.DuplicateInstances.Guid


def find_duplicates(doc, protected):
    """只看「同一位置有相同实例」这一种警告。返回 (要删除的图元, 处理的警告条数, 跳过的警告条数)。"""
    hosts = None
    to_delete, hit, skipped = [], 0, 0
    for w in doc.GetWarnings():
        if w.GetFailureDefinitionId().Guid != DUP_GUID:
            continue
        elems = [doc.GetElement(i) for i in w.GetFailingElements()]
        keys = [duplicate_key(e, protected) for e in elems]
        if len(elems) < 2 or None in keys or len(set(keys)) != 1:
            skipped += 1
            continue
        if hosts is None:
            hosts = hosted_counts(doc)
        with_hosted = [e for e in elems if hosts.get(eid_int(e.Id), 0) > 0]
        if len(with_hosted) > 1:
            skipped += 1
            continue
        keep = with_hosted[0] if with_hosted else min(elems, key=lambda e: eid_int(e.Id))
        hit += 1
        to_delete.extend(e for e in elems if eid_int(e.Id) != eid_int(keep.Id))
    return to_delete, hit, skipped


# ---- 写模型 ----
def delete_elements(doc, elements):
    """删除一组图元（必须在事务里调用）。整批失败时改为逐个删，删不掉的跳过。"""
    ids = List[DB.ElementId]()
    for e in elements:
        ids.Add(e.Id if hasattr(e, "Id") else e)
    if ids.Count == 0:
        return
    try:
        doc.Delete(ids)
        return
    except Exception:
        pass
    for eid in ids:
        try:
            if doc.GetElement(eid) is not None:
                doc.Delete(eid)
        except Exception:
            pass


def category_summary(elems, limit=6):
    counts = {}
    for e in elems:
        cat = e.Category
        name = cat.Name if cat is not None else ("族" if isinstance(e, DB.Family) else "其它")
        counts[name] = counts.get(name, 0) + 1
    rows = sorted(counts.items(), key=lambda kv: (-kv[1], kv[0]))
    text = "、".join("{}：{}".format(n, c) for n, c in rows[:limit])
    if len(rows) > limit:
        text += " 等"
    return "{} 个类别（{}）".format(len(rows), text)


# ============================================================ 其它警告
def warning_groups(doc):
    """把当前全部警告按种类分组：{键: [警告...]}；认不出的按警告文字分组，键为 ('other', 文字)。"""
    groups = {}
    for w in doc.GetWarnings():
        try:
            desc = w.GetDescriptionText()
        except Exception:
            desc = ""
        is_dup = w.GetFailureDefinitionId().Guid == DUP_GUID
        k = classify(desc, is_dup)
        key = k if k != "other" else ("other", desc)
        groups.setdefault(key, []).append(w)
    return groups


def _elems(doc, w, additional=False):
    ids = list(w.GetFailingElements())
    if additional:
        try:
            ids += list(w.GetAdditionalElements())
        except Exception:
            pass
    out = []
    for i in ids:
        e = doc.GetElement(i)
        if e is not None:
            out.append(e)
    return out


def _editable(e, protected=None):
    try:
        if e is None or e.Pinned or eid_int(e.GroupId) != INVALID:
            return False
        if protected is not None and e.Category is not None and eid_int(e.Category.Id) in protected:
            return False
        return True
    except Exception:
        return False


def _line_of(e):
    """图元的直线（墙/线/梁等 LocationCurve、轴网、参照平面）；不是直线返回 None。"""
    try:
        loc = e.Location
        if isinstance(loc, DB.LocationCurve) and isinstance(loc.Curve, DB.Line):
            return loc.Curve
    except Exception:
        pass
    try:
        if isinstance(e, DB.Grid) and isinstance(e.Curve, DB.Line):
            return e.Curve
    except Exception:
        pass
    try:
        if isinstance(e, DB.ReferencePlane):
            return DB.Line.CreateBound(e.BubbleEnd, e.FreeEnd)
    except Exception:
        pass
    try:
        if isinstance(e, DB.CurveElement) and isinstance(e.GeometryCurve, DB.Line):
            return e.GeometryCurve
    except Exception:
        pass
    return None


def fix_unjoin(doc, warns, stat):
    done = set()
    for w in warns:
        es = [e for e in _elems(doc, w) if _editable(e)]
        for i in range(len(es)):
            for j in range(i + 1, len(es)):
                a, b = es[i], es[j]
                k = tuple(sorted((eid_int(a.Id), eid_int(b.Id))))
                if k in done:
                    continue
                done.add(k)
                try:
                    if DB.JoinGeometryUtils.AreElementsJoined(doc, a, b):
                        DB.JoinGeometryUtils.UnjoinGeometry(doc, a, b)
                        stat["ok"] += 1
                except Exception:
                    stat["fail"] += 1


def fix_offaxis(doc, warns, stat):
    seen = set()
    for w in warns:
        for e in _elems(doc, w):
            k = eid_int(e.Id)
            if k in seen or not _editable(e):
                continue
            seen.add(k)
            ln = _line_of(e)
            if ln is None:
                stat["skip"] += 1
                continue
            p0, p1 = ln.GetEndPoint(0), ln.GetEndPoint(1)
            if abs(p1.Z - p0.Z) > 1e-6 * max(1.0, ln.Length):
                stat["skip"] += 1     # 斜线（有高差）不动
                continue
            d = snap_angle(p1.X - p0.X, p1.Y - p0.Y)
            if d == 0.0:
                stat["skip"] += 1
                continue
            try:
                axis = DB.Line.CreateBound(p0, DB.XYZ(p0.X, p0.Y, p0.Z + 1.0))
                DB.ElementTransformUtils.RotateElement(doc, e.Id, axis, -d)
                stat["ok"] += 1
            except Exception:
                stat["fail"] += 1


def _mark_param(e):
    try:
        p = e.get_Parameter(DB.BuiltInParameter.ALL_MODEL_MARK)
        if p is not None and not p.IsReadOnly:
            return p
    except Exception:
        pass
    try:
        p = e.get_Parameter(DB.BuiltInParameter.DOOR_NUMBER)
        if p is not None and not p.IsReadOnly:
            return p
    except Exception:
        pass
    return None


def fix_marks(doc, warns, stat):
    used = set()
    for e in DB.FilteredElementCollector(doc).WhereElementIsNotElementType():
        p = _mark_param(e)
        if p is not None:
            v = p.AsString()
            if v:
                used.add(v)
    seen = set()
    for w in warns:
        es = sorted(_elems(doc, w), key=lambda e: eid_int(e.Id))
        for e in es[1:]:                 # 最早建的保留原值
            k = eid_int(e.Id)
            if k in seen or not _editable(e):
                continue
            seen.add(k)
            p = _mark_param(e)
            if p is None or not p.AsString():
                stat["skip"] += 1
                continue
            try:
                p.Set(next_mark(p.AsString(), used))
                stat["ok"] += 1
            except Exception:
                stat["fail"] += 1


def fix_lines(doc, warns, stat):
    gone = set()
    for w in warns:
        es = [e for e in _elems(doc, w) if _editable(e) and eid_int(e.Id) not in gone]
        pairs = []
        for e in es:
            ln = _line_of(e)
            if ln is not None:
                pairs.append((e, ln))
        victim = None
        for i in range(len(pairs)):
            for j in range(len(pairs)):
                if i == j:
                    continue
                (ea, la), (eb, lb) = pairs[i], pairs[j]
                a0, a1, b0, b1 = la.GetEndPoint(0), la.GetEndPoint(1), lb.GetEndPoint(0), lb.GetEndPoint(1)
                if abs(a0.Z - b0.Z) > 1e-4:
                    continue
                if contained((a0.X, a0.Y), (a1.X, a1.Y), (b0.X, b0.Y), (b1.X, b1.Y)):
                    # b 被 a 盖住；两条一样长时删较新的
                    if victim is None:
                        if abs(la.Length - lb.Length) < 1e-4:
                            victim = ea if eid_int(ea.Id) > eid_int(eb.Id) else eb
                        else:
                            victim = eb
        if victim is None:
            stat["skip"] += 1
            continue
        try:
            doc.Delete(victim.Id)
            gone.add(eid_int(victim.Id))
            stat["ok"] += 1
        except Exception:
            stat["fail"] += 1


def _is_spatial(e):
    return isinstance(e, DB.SpatialElement)


def fix_room_multi(doc, warns, stat):
    gone = set()
    for w in warns:
        rooms = sorted([e for e in _elems(doc, w, True) if _is_spatial(e) and not e.Pinned], key=lambda e: eid_int(e.Id))
        for r in rooms[1:]:
            k = eid_int(r.Id)
            if k in gone:
                continue
            try:
                doc.Delete(r.Id)
                gone.add(k)
                stat["ok"] += 1
            except Exception:
                stat["fail"] += 1


def fix_room_open(doc, warns, stat):
    gone = set()
    for w in warns:
        for r in _elems(doc, w):
            k = eid_int(r.Id)
            if k in gone or not _is_spatial(r) or r.Pinned:
                continue
            try:
                doc.Delete(r.Id)
                gone.add(k)
                stat["ok"] += 1
            except Exception:
                stat["fail"] += 1


def fix_tags(doc, warns, stat):
    for w in warns:
        for t in _elems(doc, w):
            room = None
            for attr in ("Room", "Space", "Area"):
                try:
                    room = getattr(t, attr)
                    if room is not None:
                        break
                except Exception:
                    room = None
            if room is None or not _editable(t):
                stat["skip"] += 1
                continue
            try:
                rp = room.Location.Point
                tp = t.Location.Point
                DB.ElementTransformUtils.MoveElement(doc, t.Id, DB.XYZ(rp.X - tp.X, rp.Y - tp.Y, 0))
                stat["ok"] += 1
            except Exception:
                stat["fail"] += 1


def fix_other(doc, warns, stat, protected):
    gone = set()
    for w in warns:
        es = [e for e in _elems(doc, w) if _editable(e, protected) and not isinstance(e, DB.View)]
        k = newest_to_delete([eid_int(e.Id) for e in es])
        if k is None or k in gone:
            stat["skip"] += 1
            continue
        try:
            doc.Delete(thl_make_eid(k))
            gone.add(k)
            stat["ok"] += 1
        except Exception:
            stat["fail"] += 1


FIXERS = {"unjoin": fix_unjoin, "offaxis": fix_offaxis, "mark": fix_marks, "lines": fix_lines,
          "room_multi": fix_room_multi, "room_open": fix_room_open, "tag_out": fix_tags}


def export_warnings(doc):
    path = forms.save_file(file_ext="csv", default_name="警告清单_%s.csv" % time.strftime("%Y%m%d_%H%M"), title="导出警告清单")
    if not path:
        return
    rows = ["序号,警告种类,可自动处理,警告内容,相关构件ID"]
    n = 0
    for w in doc.GetWarnings():
        n += 1
        try:
            desc = w.GetDescriptionText()
        except Exception:
            desc = ""
        k = classify(desc, w.GetFailureDefinitionId().Guid == DUP_GUID)
        ids = [eid_int(i) for i in w.GetFailingElements()]
        try:
            ids += [eid_int(i) for i in w.GetAdditionalElements()]
        except Exception:
            pass
        rows.append(",".join(csv_cell(x) for x in (n, KIND_NAME.get(k, "其它"), "是" if k != "other" else "否", desc,
                                                       " ".join(str(i) for i in ids))))
    with io.open(path, "w", encoding="utf-8-sig") as f:
        f.write("\n".join(rows) + "\n")
    forms.alert("已导出 {} 条警告：\n{}".format(n, path), title=TITLE)


def handle_warnings(doc):
    groups = warning_groups(doc)
    if not groups:
        forms.alert("当前模型没有警告。", title=TITLE)
        return
    total = sum(len(v) for v in groups.values())
    options, keys = [], []
    order = [k[0] for k in WARN_KINDS]
    for key in sorted(groups, key=lambda k: (order.index(k) if k in order else 99, "%s" % (k,))):
        ws = groups[key]
        if key == "dup":
            continue     # 重复实例用「只删重复图元」处理（有门窗依附等安全规则）
        if key in KIND_NAME:
            label = "[可修复] {} · {} 条 → {}".format(KIND_NAME[key], len(ws), KIND_ACTION[key])
        else:
            desc = key[1] if len(key[1]) <= 60 else key[1][:58] + "…"
            label = "[其它] {} · {} 条 → {}".format(desc, len(ws), OTHER_ACTION)
        options.append(label)
        keys.append(key)
    if not options:
        forms.alert("当前 {} 条警告都是「同一位置有相同实例」，请用「只删重复图元」处理。".format(total), title=TITLE)
        return
    picked = forms.SelectFromList.show(options, title="选择要处理的警告（共 {} 条）".format(total), button_name="下一步", multiselect=True)
    if not picked:
        return
    chosen = [keys[options.index(p)] for p in picked]
    risky = [k for k in chosen if k == "room_open" or k not in KIND_NAME]
    lines = ["将处理以下警告：", ""]
    for k in chosen:
        name = KIND_NAME.get(k, k[1] if isinstance(k, tuple) else k)
        act = KIND_ACTION.get(k, OTHER_ACTION)
        lines.append("· {}（{} 条）：{}".format(name, len(groups[k]), act))
    if risky:
        lines += ["", "注意：「删除」类处理会删掉构件（房间、较新的构件），删之前请确认这些构件确实多余。"]
    lines += ["", "锁定的构件、组里的构件不动；轴网、标高、房间等不会被「删除较新的构件」删掉。",
              "全部操作在一个事务里，按一次 Ctrl+Z 可全部撤销。是否继续？"]
    if not forms.alert("\n".join(lines), title="确认处理警告", yes=True, no=True):
        return
    protected = category_ids(PROTECTED_CATEGORIES)
    before = len(list(doc.GetWarnings()))
    stats = {}
    try:
        with revit.Transaction(TITLE + "：处理警告"):
            for k in chosen:
                st = {"ok": 0, "skip": 0, "fail": 0}
                if k in FIXERS:
                    FIXERS[k](doc, groups[k], st)
                else:
                    fix_other(doc, groups[k], st, protected)
                stats[k] = st
    except Exception as err:
        forms.alert("处理没有完成，本次改动已全部撤销：\n{}".format(err), title=TITLE)
        return
    after = len(list(doc.GetWarnings()))
    out = ["处理完成：", ""]
    for k in chosen:
        st = stats.get(k, {})
        name = KIND_NAME.get(k, k[1][:40] if isinstance(k, tuple) else k)
        out.append("· {}：处理 {} 处{}{}".format(name, st.get("ok", 0),
                                              "，跳过 {}".format(st["skip"]) if st.get("skip") else "",
                                              "，失败 {}".format(st["fail"]) if st.get("fail") else ""))
    out += ["", "警告数量：{} → {}".format(before, after), "如需恢复，按 Ctrl+Z 即可撤销本次全部操作。"]
    forms.alert("\n".join(out), title=TITLE)


# ============================================================ 主流程
def cleanup(doc, mode):
    do_purge = mode != "只删重复图元"
    do_dups = mode != "只清未使用项"
    protected = category_ids(PROTECTED_CATEGORIES)
    skip_cats = category_ids(NEVER_PURGED_CATEGORIES)
    warn_before = len(list(doc.GetWarnings()))
    dup_elems, dup_hit, dup_skipped, purgeable, rule_id = [], 0, 0, [], None
    try:
        if do_dups:
            dup_elems, dup_hit, dup_skipped = find_duplicates(doc, protected)
        if do_purge:
            rule_id = purge_rule_id()
            if rule_id is None:
                forms.alert("这个 Revit 版本里找不到「未使用的族和类型」检查规则，跳过清除未使用项。", title=TITLE)
                do_purge = False
            else:
                purgeable = find_purgeable(doc, rule_id, skip_cats)
    except Exception as err:
        forms.alert("扫描模型时出错，模型没有改动：\n{}".format(err), title=TITLE)
        return

    if not dup_elems and not purgeable:
        msg = "没有找到可清理的内容。\n当前警告：{} 条（其它警告可用「处理其它警告」）".format(warn_before)
        if dup_skipped:
            msg += "\n有 {} 条重叠警告的图元不完全相同或带有门窗等依附，为安全起见没有处理。".format(dup_skipped)
        forms.alert(msg, title=TITLE)
        return

    lines = ["将在当前项目中执行以下操作：", ""]
    if do_dups:
        lines.append("· 删除重复图元 {} 个（来自 {} 条「相同实例重叠」警告，每组保留 1 个）".format(len(dup_elems), dup_hit))
        if dup_skipped:
            lines.append("  另有 {} 条重叠警告为安全起见不处理（图元不完全相同，或多个都带门窗等依附）".format(dup_skipped))
    if do_purge:
        lines.append("· 清除未使用的族和类型 {} 个，{}".format(len(purgeable), category_summary(purgeable)))
        lines.append("  （与 Revit「清除未使用项」的清单一致）")
    lines.extend(["", "全部操作在一个事务里，按一次 Ctrl+Z 可全部撤销。",
                  "建议先另存一份项目副本再清理。是否继续？"])
    if not forms.alert("\n".join(lines), title="确认清理", yes=True, no=True):
        return

    dup_ids = [e.Id for e in dup_elems]
    purge_ids = []
    try:
        with revit.Transaction(TITLE):
            if do_dups:
                delete_elements(doc, dup_elems)
            if do_purge:
                targets = purgeable if purgeable else find_purgeable(doc, rule_id, skip_cats)
                rounds = 0
                while targets and rounds < MAX_PURGE_ROUNDS:
                    rounds += 1
                    purge_ids.extend(t.Id for t in targets)
                    delete_elements(doc, targets)
                    if not any(doc.GetElement(t.Id) is None for t in targets):
                        break
                    targets = find_purgeable(doc, rule_id, skip_cats)
    except Exception as err:
        forms.alert("清理没有完成，本次改动已全部撤销：\n{}".format(err), title=TITLE)
        return

    seen, purge_unique = set(), []
    for i in purge_ids:
        if eid_int(i) not in seen:
            seen.add(eid_int(i))
            purge_unique.append(i)
    dup_gone = sum(1 for i in dup_ids if doc.GetElement(i) is None)
    purge_gone = sum(1 for i in purge_unique if doc.GetElement(i) is None)
    warn_after = len(list(doc.GetWarnings()))
    result = ["清理完成："]
    if do_dups:
        result.append("· 已删除重复图元 {} 个".format(dup_gone))
    if do_purge:
        result.append("· 已清除未使用的族和类型 {} 个".format(purge_gone))
    result.append("· 警告数量：{} → {}".format(warn_before, warn_after))
    kept = (len(dup_ids) - dup_gone) + (len(purge_unique) - purge_gone)
    if kept:
        result.append("\n有 {} 个对象删不掉（可能被别人占用或被引用），已保留在模型里。".format(kept))
    result.append("\n如需恢复，按 Ctrl+Z 即可撤销本次全部操作。")
    forms.alert("\n".join(result), title=TITLE)


def main():
    doc = revit.doc
    if doc is None or doc.IsFamilyDocument:
        forms.alert("请在项目文件（.rvt）里运行，族文件不清理。", title=TITLE)
        return
    if doc.IsReadOnly:
        forms.alert("当前文档是只读的，无法清理。", title=TITLE)
        return
    mode = forms.CommandSwitchWindow.show(["全部清理", "只清未使用项", "只删重复图元", "处理其它警告", "导出警告清单"],
                                          message="要清理的内容：")
    if not mode:
        return
    if mode == "处理其它警告":
        handle_warnings(doc)
    elif mode == "导出警告清单":
        export_warnings(doc)
    else:
        cleanup(doc, mode)


if __name__ == "__main__":
    main()
