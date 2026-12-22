# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "管段预制\n切分下料"
__author__ = "tianheluo"
__doc__ = ("选中水管、风管，按标准管长自动切成一段段（如水管 6 m、风管 1.2 m），断口自动加接头，保温和内衬跟着补齐。\n"
           "沿管路走向给每段编号写进参数，并导出 Excel：管段明细、下料汇总（同规格同长度合并）、整根管材的套裁方案和利用率、管件清单。\n"
           "也可以不切分、只编号出表。先预览切分结果再执行，一步撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）。长度单位：毫米。
# ============================================================
import math


def cut_plan(L, std, tail):
    """长 L 的直管按标准长 std 切 → 各段长度。最后一段短于 tail 时，从倒数第二段匀一点过来，避免短头。"""
    if std <= 0 or L <= std + 0.5:
        return [L]
    n = int(math.floor(L / std + 1e-9))
    rest = L - n * std
    out = [std] * n
    if rest > 0.5:
        if rest < tail and std - (tail - rest) >= tail:
            out[-1] = std - (tail - rest)
            rest = tail
        out.append(rest)
    return out


def walk_order(n, edges, keys):
    """沿连接关系排序：每个连通分量从端头（邻居最少的）开始一路走到底，再回来走支路。keys 决定分量先后和同等情况的先后。"""
    nb = [set() for _ in range(n)]
    for a, b in edges:
        if a != b:
            nb[a].add(b)
            nb[b].add(a)
    seen, comps = set(), []
    for i in range(n):
        if i in seen:
            continue
        comp, st = [], [i]
        seen.add(i)
        while st:
            k = st.pop()
            comp.append(k)
            for j in nb[k]:
                if j not in seen:
                    seen.add(j)
                    st.append(j)
        comps.append(comp)
    comps.sort(key=lambda c: min(keys[i] for i in c))
    out, done = [], set()
    for c in comps:
        start = min(c, key=lambda i: (len(nb[i]), keys[i]))
        st = [start]
        while st:
            k = st.pop()
            if k in done:
                continue
            done.add(k)
            out.append(k)
            st += sorted((j for j in nb[k] if j not in done), key=lambda j: keys[j], reverse=True)
    return out


def assign_numbers(specs, prefix, width, share):
    """specs: 排好序的 [(规格键, 长度)] → 编号列表。share：规格相同、长度差 1 mm 以内的共用一个编号。"""
    out, seen, k = [], {}, 0
    for key, L in specs:
        g = (key, int(round(L)))
        if share and g in seen:
            out.append(seen[g])
            continue
        k += 1
        no = "%s%0*d" % (prefix, width, k)
        seen[g] = no
        out.append(no)
    return out


def nest(pieces, stock, kerf):
    """套裁（先长后短、能塞就塞）。pieces: [(编号, 长度)] → ([[(编号, 长度), ...] 每根整料], [比整料还长的])。
    每切一刀扣 kerf。"""
    bars, left, over = [], [], []
    for no, L in sorted(pieces, key=lambda t: (-t[1], t[0])):
        if L > stock + 0.5:
            over.append((no, L))
            continue
        best = None
        for i, r in enumerate(left):
            if L <= r + 0.5 and (best is None or r < left[best]):
                best = i
        if best is None:
            bars.append([(no, L)])
            left.append(stock - L - kerf)
        else:
            bars[best].append((no, L))
            left[best] -= L + kerf
    return bars, over


def summary_rows(items):
    """items: [dict(no, sys, typ, size, cut)] → 下料汇总行 [类型, 规格, 下料长度, 数量, 总长 m, 编号]。"""
    g = {}
    for it in items:
        g.setdefault((it["typ"], it["size"], int(round(it["cut"]))), []).append(it["no"])
    out = []
    for (t, s, L) in sorted(g, key=lambda k: (k[0], k[1], -k[2])):
        nos = g[(t, s, L)]
        uniq = []
        for x in nos:
            if x not in uniq:
                uniq.append(x)
        out.append([t, s, L, len(nos), round(L * len(nos) / 1000.0, 3), "、".join(uniq)])
    return out


# ============================================================
# Revit
# ============================================================
import io
import json
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms, script
import System
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py
# @include _shared/xlsx_lite.py

TITLE = "管段预制切分下料"
FT = 304.8
DEF = {"split": True, "pipe": 6000, "duct": 1200, "tail": 300, "union": True, "prefix": "GD-", "width": 3, "share": True,
       "param": "注释", "insert": 0, "kerf": 3}
FIELDS = [dict(kind="header", label="切分"),
          dict(key="split", label="切分管段", kind="bool", bool_text="按标准长度切分（不勾 = 只编号和出表，不改管线）"),
          dict(key="pipe", label="水管标准长度 mm", kind="num", min=200, hint="整根管材长度；填了插入长度时每段会相应切短"),
          dict(key="duct", label="风管标准节长 mm", kind="num", min=200),
          dict(key="tail", label="最短尾段 mm", kind="num", min=100, hint="最后一段比它短时，从前一段匀过来"),
          dict(key="union", label="断口接头", kind="bool", bool_text="加接头管件（按布管系统配置；没配就直接对接）"),
          dict(kind="header", label="编号"),
          dict(key="prefix", label="编号前缀"), dict(key="width", label="序号位数", kind="num", int=True, min=1, max=6),
          dict(key="share", label="相同管段", kind="bool", bool_text="同类型、同规格、同长度的共用一个编号"),
          dict(key="param", label="编号写入哪个参数", hint="实例的文字参数，如 注释、标记；共用编号时写「标记」会有重复标记警告。留空不写"),
          dict(kind="header", label="下料"),
          dict(key="insert", label="每端插入管件的长度 mm", kind="num", min=0, hint="承插、丝接等要多留的长度；下料长度 = 管长 + 接管件的端数 × 它"),
          dict(key="kerf", label="锯缝 mm", kind="num", min=0)]


def _store():
    return script.get_universal_data_file("pipe-spool", "json")


def load_state():
    d = dict(DEF)
    try:
        with io.open(_store(), 'r', encoding='utf-8') as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_state(d):
    try:
        with io.open(_store(), 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def err_text(ex):
    return ("%s" % ex).split("\n")[0][:140]


def is_pipe(e):
    return isinstance(e, DB.Plumbing.Pipe)


def ends(e):
    return e.Location.Curve.GetEndPoint(0), e.Location.Curve.GetEndPoint(1)


def length(e):
    return e.Location.Curve.Length * FT


def pstr(e, bip):
    p = e.get_Parameter(bip)
    return (p.AsString() or p.AsValueString() or "") if p is not None else ""


def size_of(e):
    return pstr(e, DB.BuiltInParameter.RBS_CALCULATED_SIZE)


def sys_of(e):
    return pstr(e, DB.BuiltInParameter.RBS_SYSTEM_NAME_PARAM)


def type_name(doc, e):
    return DB.Element.Name.GetValue(doc.GetElement(e.GetTypeId()))


def end_conns(e):
    return [c for c in e.ConnectorManager.Connectors if c.ConnectorType == DB.ConnectorType.End]


def near(e, p):
    return min(end_conns(e), key=lambda c: c.Origin.DistanceTo(p))


def owners(c, me):
    """和连接件 c 相接的其它构件（排除系统、保温这类逻辑连接）。"""
    out = []
    if c.IsConnected:
        for r in c.AllRefs:
            if r.ConnectorType != DB.ConnectorType.Logical and thl_eid(r.Owner.Id) != thl_eid(me.Id) and not isinstance(r.Owner, DB.MEPSystem):
                out.append(r.Owner)
    return out


def covers(doc, e):
    """保温和内衬 → [(类, 类型ID, 厚度)]。"""
    out = []
    for fn in (DB.InsulationLiningBase.GetInsulationIds, DB.InsulationLiningBase.GetLiningIds):
        try:
            for i in fn(doc, e.Id):
                x = doc.GetElement(i)
                out.append((type(x), x.GetTypeId(), x.Thickness))
        except Exception:
            pass
    return out


def fix_covers(doc, e, want):
    """打断后 Revit 没带过来的保温、内衬补上。"""
    have = [c[0] for c in covers(doc, e)]
    for cls, tid, th in want:
        if cls not in have:
            cls.Create(doc, e.Id, tid, th)


def split(doc, e, lens, union, notes):
    """按 lens 从起点依次打断，返回全部管段（按顺序）。"""
    p0, p1 = ends(e)
    u = (p1 - p0).Normalize()
    want = covers(doc, e)
    rest, out, at = e, [], 0.0
    cuts = []
    for L in lens[:-1]:
        at += L
        q = p0 + u * (at / FT)
        if is_pipe(rest):
            nid = DB.Plumbing.PlumbingUtils.BreakCurve(doc, rest.Id, q)
        else:
            nid = DB.Mechanical.MechanicalUtils.BreakCurve(doc, rest.Id, q)
        doc.Regenerate()
        two = [rest, doc.GetElement(nid)]
        # 打断后哪一半沿用原来的 ID 不固定，按离终点远近认
        two.sort(key=lambda x: min(a.DistanceTo(p1) for a in ends(x)))
        rest = two[0]
        out.append(two[1])
        cuts.append(q)
    out.append(rest)
    for i, q in enumerate(cuts):
        a, b = near(out[i], q), near(out[i + 1], q)
        if a.IsConnectedTo(b):
            continue
        done = False
        if union:
            st = DB.SubTransaction(doc)
            st.Start()
            try:
                doc.Create.NewUnionFitting(a, b)
                st.Commit()
                done = True
            except Exception:
                st.RollBack()
                notes.add("%s 没有可用的接头管件，断口是直接对接的（可在布管系统配置里加「活接头」）" % type_name(doc, e))
        if not done:
            near(out[i], q).ConnectTo(near(out[i + 1], q))
    doc.Regenerate()
    for x in out:
        fix_covers(doc, x, want)
    return out


def order(doc, runs):
    ix = dict((thl_eid(e.Id), i) for i, e in enumerate(runs))
    edges, via = [], {}
    for i, e in enumerate(runs):
        for c in e.ConnectorManager.Connectors:
            for o in owners(c, e):
                j = ix.get(thl_eid(o.Id))
                if j is not None:
                    edges.append((i, j))
                else:
                    via.setdefault(thl_eid(o.Id), []).append(i)
    for v in via.values():
        edges += [(a, b) for a in v for b in v if a < b]
    keys = [(sys_of(e), thl_eid(e.Id)) for e in runs]
    return [runs[i] for i in walk_order(len(runs), edges, keys)]


def text_param(e, name):
    b = {"注释": DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, "标记": DB.BuiltInParameter.ALL_MODEL_MARK}.get(name)
    p = e.get_Parameter(b) if b is not None else e.LookupParameter(name)
    return p if p is not None and p.StorageType == DB.StorageType.String and not p.IsReadOnly else None


def write_xlsx(path, doc, items, fits, st):
    det = [["编号", "系统", "类型", "规格", "管长 mm", "接管件端数", "下料长度 mm", "构件ID"]]
    for it in items:
        det.append([it["no"], it["sys"], it["typ"], it["size"], round(it["len"], 1), it["ends"], round(it["cut"], 1), "%d" % it["id"]])
    summ = [["类型", "规格", "下料长度 mm", "数量", "总长 m", "编号"]] + summary_rows(items)
    cut = [["类型", "规格", "第几根", "切法（编号 × 长度）", "用掉 mm", "余料 mm", "利用率 %"]]
    groups = {}
    for it in items:
        if it["pipe"]:
            groups.setdefault((it["typ"], it["size"]), []).append((it["no"], round(it["cut"], 1)))
    for (t, s) in sorted(groups):
        bars, over = nest(groups[(t, s)], st["pipe"], st["kerf"])
        used_all = 0.0
        for i, b in enumerate(bars):
            used = sum(L for _, L in b)
            used_all += used
            cut.append([t, s, i + 1, " + ".join("%s × %g" % x for x in b), round(used, 1),
                        round(max(0.0, st["pipe"] - used - st["kerf"] * (len(b) - 1)), 1), round(100.0 * used / st["pipe"], 1)])
        if bars:
            cut.append([t, s, "合计", "%d 根整料" % len(bars), round(used_all, 1), "", round(100.0 * used_all / st["pipe"] / len(bars), 1)])
        for no, L in over:
            cut.append([t, s, "", "%s × %g 比整料长，请先切分" % (no, L), "", "", ""])
    fr = [["类别", "族与类型", "规格", "数量"]] + [list(k) + [n] for k, n in sorted(fits.items())]
    xlsx_write(path, [("管段明细", det, {"widths": [12, 22, 26, 16, 12, 12, 14, 12]}),
                      ("下料汇总", summ, {"widths": [26, 16, 14, 8, 10, 60]}),
                      ("水管套裁", cut, {"widths": [26, 16, 8, 70, 12, 12, 10]}),
                      ("管件清单", fr, {"widths": [16, 40, 20, 8]})])


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    runs = [doc.GetElement(i) for i in uidoc.Selection.GetElementIds()]
    runs = [e for e in runs if isinstance(e, (DB.Plumbing.Pipe, DB.Mechanical.Duct)) and isinstance(e.Location, DB.LocationCurve)
            and isinstance(e.Location.Curve, DB.Line)]
    if not runs:
        forms.alert("请先选中要预制的水管或风管（可以框选，管件会自动忽略），再运行。\n桥架、线管 Revit 没有打断接口，暂不支持。", title=TITLE)
        return
    st = su_fields_dialog(TITLE, "选中了 %d 根直管。填好参数点「保存」进入预览。" % len(runs), FIELDS, load_state(), DEF)
    if st is None:
        return
    save_state(st)
    plan, rows = [], []
    for e in runs:
        L = length(e)
        lens = cut_plan(L, st["pipe"] - 2 * st["insert"] if is_pipe(e) else st["duct"], st["tail"]) if st["split"] else [L]      # 水管留出两端插入量，下料不超过整根
        why = "不切" if len(lens) == 1 else "切成 %d 段：%s" % (len(lens), " + ".join("%.0f" % x for x in lens[:12]) + (" …" if len(lens) > 12 else ""))
        if len(lens) > 1 and (e.Pinned or thl_eid(e.GroupId) > 0):
            why, lens = "锁定或在组里，不切", [L]
        plan.append((e, lens))
        rows.append(["%d" % thl_eid(e.Id), sys_of(e), type_name(doc, e), size_of(e), "%.0f" % L, why])
    total = sum(len(x) for _, x in plan)
    pname = (st["param"] or "").strip()
    if pname and text_param(runs[0], pname) is None:
        forms.alert("管线上没有能写文字的参数「%s」，请换一个（如 注释）。" % pname, title=TITLE)
        return
    if not ui_preview(TITLE, "%d 根直管 → %d 段。%s\n接头管件会占一点长度，最终长度以导出的表为准。整次可以 Ctrl+Z 撤销。" %
                      (len(runs), total, "编号写进「%s」，会覆盖原来的内容。" % pname if pname else "编号只写进表格。"),
                      [("构件ID", 80), ("系统", 130), ("类型", 170), ("规格", 90), ("长度 mm", 80), ("切分", 270)], rows, ok_text="执行"):
        return
    path = forms.save_file(file_ext="xlsx", default_name="%s_管段下料表.xlsx" % doc.Title, title=TITLE)
    if not path:
        return
    notes, bad, pieces = set(), [], []
    t = DB.Transaction(doc, TITLE)
    t.Start()
    try:
        with forms.ProgressBar(title="正在切分 {value}/{max_value}…", cancellable=True) as pb:
            for i, (e, lens) in enumerate(plan):
                if pb.cancelled:
                    t.RollBack()
                    forms.alert("已取消，模型没有变化。", title=TITLE)
                    return
                pb.update_progress(i, len(plan))
                if len(lens) == 1:
                    pieces.append(e)
                    continue
                sub = DB.SubTransaction(doc)
                sub.Start()
                try:
                    got = split(doc, e, lens, st["union"], notes)
                    sub.Commit()
                    pieces += got
                except Exception as ex:
                    sub.RollBack()
                    bad.append("%d：没切成（%s）" % (thl_eid(e.Id), err_text(ex)))
                    pieces.append(e)
        doc.Regenerate()
        pieces = order(doc, pieces)
        items, fits, seen = [], {}, set()
        for e in pieces:
            n_fit = 0
            for c in end_conns(e):
                fs = [o for o in owners(c, e) if isinstance(o, DB.FamilyInstance)]
                n_fit += 1 if fs else 0
                for o in fs:
                    if thl_eid(o.Id) not in seen:
                        seen.add(thl_eid(o.Id))
                        k = (o.Category.Name, "%s : %s" % (o.Symbol.FamilyName, DB.Element.Name.GetValue(o.Symbol)), size_of(o))
                        fits[k] = fits.get(k, 0) + 1
            L = length(e)
            items.append(dict(e=e, id=thl_eid(e.Id), sys=sys_of(e), typ=type_name(doc, e), size=size_of(e), len=L, ends=n_fit,
                              cut=L + n_fit * st["insert"], pipe=is_pipe(e)))
        nos = assign_numbers([((it["typ"], it["size"]), it["cut"]) for it in items], st["prefix"], st["width"], st["share"])
        miss = 0
        for it, no in zip(items, nos):
            it["no"] = no
            if pname:
                p = text_param(it["e"], pname)
                try:
                    if p is None or not p.Set(no):
                        miss += 1
                except Exception:
                    miss += 1
        if t.Commit() != DB.TransactionStatus.Committed:
            forms.alert("Revit 没有接受这次修改，模型没有变化。", title=TITLE)
            return
    finally:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
    msg = "完成：%d 段，%d 个编号。" % (len(items), len(set(nos)))
    if miss:
        bad.append("有 %d 段的编号没写进去（参数只读或在组里）" % miss)
    try:
        write_xlsx(path, doc, items, fits, st)
        msg += "\n下料表：%s" % path
    except Exception as ex:
        bad.append("下料表没写成（%s），表格是不是正开着？关掉后取消勾选「切分管段」再运行一次即可出表" % err_text(ex))
    more = bad + sorted(notes)
    if more:
        msg += "\n\n要注意：\n" + "\n".join(more[:12])
    forms.alert(msg + "\n\n要出加工图，可以接着用「部件自动生成标注」。", title=TITLE)


if __name__ == "__main__":
    main()
