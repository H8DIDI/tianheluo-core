# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "参数搬运\n与文字处理"
__author__ = "tianheluo"
__doc__ = ("把参数值从一处搬到另一处：类型和实例之间、主体到附着构件、父族到嵌套族、沿管网传递。\n"
           "文字处理：查找替换、大小写、全角转半角、去空格、取前几位、按分隔符取一段。\n"
           "都先列出旧值和新值再写入，一次撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def to_half(s):
    """全角字母数字和常用符号 → 半角；中文标点里的顿号、句号不动。"""
    out = []
    for ch in s:
        o = ord(ch)
        if o == 0x3000:
            out.append(" ")
        elif 0xFF01 <= o <= 0xFF5E:
            out.append(chr(o - 0xFEE0))
        else:
            out.append(ch)
    return "".join(out)


OPS = ["查找替换", "全部大写", "全部小写", "全角转半角", "去掉首尾和多余空格", "去掉所有空格", "按分隔符取第几段", "取前几个字", "取后几个字", "只留数字"]


def text_op(s, op, a="", b=""):
    if op == "查找替换":
        return s.replace(a, b) if a else s
    if op == "全部大写":
        return s.upper()
    if op == "全部小写":
        return s.lower()
    if op == "全角转半角":
        return to_half(s)
    if op == "去掉首尾和多余空格":
        return _re.sub(r"\s+", " ", s).strip()
    if op == "去掉所有空格":
        return _re.sub(r"\s+", "", s)
    if op == "按分隔符取第几段":
        parts = s.split(a) if a else [s]
        i = int(b)
        i = i - 1 if i > 0 else i
        return parts[i].strip() if -len(parts) <= i < len(parts) else s
    if op == "取前几个字":
        return s[:int(a)]
    if op == "取后几个字":
        return s[-int(a):] if int(a) else ""
    if op == "只留数字":
        m = _re.search(r"-?\d+(\.\d+)?", s)
        return m.group(0) if m else ""
    return s


def op_error(op, a, b):
    """操作参数没填对时返回说明，否则空串。"""
    try:
        if op == "按分隔符取第几段":
            if not a or int(b) == 0:
                return "要填分隔符，以及第几段（从 1 数，-1 是最后一段）"
        elif op in ("取前几个字", "取后几个字"):
            if int(a) < 1:
                return "要填字数"
        elif op == "查找替换" and not a:
            return "要填查找内容"
    except ValueError:
        return "「第几段」「字数」要填整数"
    return ""


def merge_up(pairs):
    """实例 → 类型：pairs [(类型键, 值)]。同类型的值一致才写，返回 ({类型键: 值}, {类型键: 不同的值列表})。"""
    by = {}
    for k, v in pairs:
        by.setdefault(k, [])
        if v not in by[k]:
            by[k].append(v)
    ok, bad = {}, {}
    for k, vs in by.items():
        vs2 = [v for v in vs if v]
        if len(vs2) == 1:
            ok[k] = vs2[0]
        elif vs2:
            bad[k] = vs2
    return ok, bad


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
TITLE = "参数搬运与文字处理"


def scope(doc, uidoc):
    sel = [e for e in rk_sel(uidoc) if e.Category is not None]
    if sel:
        return sel
    by = {}
    for e in rk_elems(doc):
        by.setdefault(e.Category.Name, []).append(e)
    pick = rk_pick(sorted(by), lambda n: "%s（%d）" % (n, len(by[n])), "没有选中构件，按类别处理整个项目", multi=True)
    return [e for n in pick for e in by[n]] if pick else None


def ask_name(names, title):
    return forms.SelectFromList.show(names, title=title, button_name="下一步") if names else None


def run(doc, name, jobs, skipped=()):
    """jobs: [(目标参数, 新文字 或 源参数, 目标构件)]"""
    rows, todo = [], []
    for p, src, h in jobs:
        new = src if not isinstance(src, DB.Parameter) else rk_pstr(src)
        if p is None or rk_pstr(p) == new:
            continue
        todo.append((p, src, h))
        rows.append(["%s" % thl_eid(h.Id), rk_name(h) if isinstance(h, DB.ElementType) else rk_type_name(h), p.Definition.Name, rk_pstr(p), new])
    if not todo:
        rk_report(TITLE, "没有要改的：值都一样，或目标没有这个参数。", list(skipped))
        return
    if not ui_preview(TITLE, "%s：将写入 %d 个值。%s" % (name, len(todo), "\n" + "；".join(list(skipped)[:3]) if skipped else ""),
                      [("ID", 80), ("构件 / 类型", 240), ("参数", 140), ("原值", 170), ("新值", 170)], rows, ok_text="写入"):
        return
    done, bad = rk_each(doc, name, todo, lambda j: rk_pcopy(j[1], j[0]) if isinstance(j[1], DB.Parameter) else rk_pset(j[0], j[1]), lambda j: "%s" % thl_eid(j[2].Id))
    rk_report(TITLE, "已写入 %d 个值。" % len(done), bad + list(skipped), "Ctrl+Z 可撤销。")


def do_text():
    doc, uidoc = revit.doc, revit.uidoc
    es = scope(doc, uidoc)
    if not es:
        return
    inst, typ = rk_pnames(es, True, "inst", True), rk_pnames(es, True, "type", True)
    n = rk_pick([(x, False) for x in inst] + [(x, True) for x in typ], lambda t: ("[类型] " if t[1] else "") + t[0], "处理哪个文字参数")
    if not n:
        return
    r = rk_form(TITLE, "「%s」" % n[0], [("op", "怎么处理", "combo", OPS[0], OPS), ("a", "查找内容 / 分隔符 / 字数", "text", ""), ("b", "替换为 / 第几段", "text", "")], ok="预览")
    if not r:
        return
    why = op_error(r["op"], r["a"], r["b"])
    if why:
        forms.alert(why, title=TITLE)
        return
    jobs, seen = [], set()
    for e in es:
        h = rk_type(e) if n[1] else e
        if h is None or thl_eid(h.Id) in seen:
            continue
        seen.add(thl_eid(h.Id))
        p = h.LookupParameter(n[0])
        if p is not None and not p.IsReadOnly and p.StorageType == DB.StorageType.String:
            jobs.append((p, text_op(rk_pstr(p), r["op"], r["a"], r["b"]), h))
    run(doc, r["op"], jobs)


def do_type(down):
    doc, uidoc = revit.doc, revit.uidoc
    es = scope(doc, uidoc)
    if not es:
        return
    src = ask_name(rk_pnames(es, kind="type" if down else "inst"), "从哪个%s参数取值" % ("类型" if down else "实例"))
    dst = ask_name(rk_pnames(es, True, "inst" if down else "type"), "写到哪个%s参数" % ("实例" if down else "类型")) if src else None
    if not dst:
        return
    if down:
        jobs = []
        for e in es:
            t = rk_type(e)
            s = t.LookupParameter(src) if t is not None else None
            if s is not None:
                jobs.append((e.LookupParameter(dst), s, e))
        run(doc, "类型参数写到实例", jobs)
        return
    pairs = [(thl_eid(e.GetTypeId()), rk_pstr(e.LookupParameter(src))) for e in es if rk_type(e) is not None]
    ok, clash = merge_up(pairs)
    jobs = []
    for k, v in ok.items():
        t = doc.GetElement(thl_make_eid(k))
        jobs.append((t.LookupParameter(dst), v, t))
    run(doc, "实例参数写到类型", jobs, ["%s：同类型的实例值不一样（%s），没写" % (rk_name(doc.GetElement(thl_make_eid(k))), "、".join(v[:3])) for k, v in clash.items()])


def children(doc, e):
    """嵌套的共享族实例，逐层往下。"""
    out = []
    for i in e.GetSubComponentIds():
        c = doc.GetElement(i)
        if c is not None:
            out.append(c)
            if isinstance(c, DB.FamilyInstance):
                out += children(doc, c)
    return out


def do_family(mode):
    doc, uidoc = revit.doc, revit.uidoc
    es = [e for e in (scope(doc, uidoc) or []) if isinstance(e, DB.FamilyInstance)]
    pairs = []
    for e in es:
        if mode == "host":
            if e.Host is not None:
                pairs.append((e.Host, e))
        elif mode == "nest":
            if e.SuperComponent is None:
                pairs += [(e, c) for c in children(doc, e)]
    if not pairs:
        if es:
            forms.alert("这些构件没有%s。" % ("主体（比如门窗所在的墙）" if mode == "host" else "嵌套的共享族"), title=TITLE)
        return
    src = ask_name(rk_pnames([a for a, _ in pairs]), "从%s的哪个参数取值" % ("主体" if mode == "host" else "父族"))
    dst = ask_name(rk_pnames([b for _, b in pairs], True, "inst"), "写到%s的哪个实例参数" % ("附着构件" if mode == "host" else "嵌套构件")) if src else None
    if not dst:
        return
    jobs = []
    for a, b in pairs:
        s = rk_look(a, src)
        if s is not None:
            jobs.append((b.LookupParameter(dst), s, b))
    run(doc, "主体参数写到附着构件" if mode == "host" else "父族参数写到嵌套构件", jobs)


def connectors(e):
    m = None
    if isinstance(e, DB.MEPCurve):
        m = e.ConnectorManager
    elif isinstance(e, DB.FamilyInstance) and e.MEPModel is not None:
        m = e.MEPModel.ConnectorManager
    return list(m.Connectors) if m is not None else []


def network(start, stop_equip, limit=5000):
    """从一个构件沿接口往外走。stop_equip：走到设备就停（设备本身算在内）。"""
    seen, out, todo = set([thl_eid(start.Id)]), [start], [start]
    while todo and len(out) < limit:
        e = todo.pop()
        c0 = e.Category
        if stop_equip and e.Id != start.Id and c0 is not None and thl_eid(c0.Id) in EQUIP:
            continue
        for c in connectors(e):
            if c.ConnectorType == DB.ConnectorType.Logical:
                continue
            for o in c.AllRefs:
                w = o.Owner
                if w is None or isinstance(w, DB.MEPSystem) or thl_eid(w.Id) in seen or not connectors(w):
                    continue
                seen.add(thl_eid(w.Id))
                out.append(w)
                todo.append(w)
    return out


EQUIP = set(thl_eid(thl_make_eid(b)) for b in (DB.BuiltInCategory.OST_MechanicalEquipment, DB.BuiltInCategory.OST_ElectricalEquipment, DB.BuiltInCategory.OST_PlumbingFixtures))


def do_network():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [e for e in rk_sel(uidoc) if connectors(e)]
    if len(sel) != 1:
        forms.alert("请先选中一段管线（水管、风管、桥架、线管或管件），把它的参数值传给整条相连的管线。", title=TITLE)
        return
    stop = rk_yes("碰到设备（机械、电气、卫浴）就停下吗？选「否」会穿过设备继续往后传。", TITLE)
    net = [e for e in network(sel[0], stop) if e.Id != sel[0].Id]
    if not net:
        forms.alert("这段管线没有连着别的构件。", title=TITLE)
        return
    n = forms.SelectFromList.show(rk_pnames(sel, True, "inst"), title="把哪些参数传给相连的 %d 个构件" % len(net), button_name="预览", multiselect=True)
    if not n:
        return
    jobs = [(e.LookupParameter(x), sel[0].LookupParameter(x), e) for e in net for x in n]
    run(doc, "沿管网传参数", [j for j in jobs if j[0] is not None and not j[0].IsReadOnly])


def main():
    rk_menu(TITLE, [("文字处理（替换、大小写、截取）", do_text), ("类型参数写到实例", lambda: do_type(True)), ("实例参数写到类型", lambda: do_type(False)),
                    ("主体参数写到附着构件（墙 → 门窗）", lambda: do_family("host")), ("父族参数写到嵌套构件", lambda: do_family("nest")), ("沿相连管线传参数", do_network)])


if __name__ == "__main__":
    main()
