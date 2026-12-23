# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "族与类型\n批量改名"
__author__ = "tianheluo"
__doc__ = ("批量整理可载入族的族名和类型名：先改好、检查无误，再一次性写入。\n"
           "① 导出 CSV（类别、族名、类型名，另带两列「新族名」「新类型名」），在 Excel 里填好再导入；\n"
           "② 或直接按规则改：加前缀/后缀、查找替换、全部大写/小写，可按类别筛选。\n"
           "写入前会检查非法字符、同类别重名、同族内类型重名，并列出将改的条目；一个事务，Ctrl+Z 可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
BAD_CHARS = set('\\:{}[]|;<>?`~')
RULES = ["加前缀", "加后缀", "查找替换", "全部大写", "全部小写", "去掉首尾空格", "去掉前几个字", "去掉后几个字"]


def name_problem(name):
    """返回名字的问题（None 表示没问题）。"""
    if name is None or not name.strip():
        return "名字为空"
    if name != name.strip():
        return "首尾有空格"
    bad = sorted(set(c for c in name if c in BAD_CHARS))
    if bad:
        return "含 Revit 不允许的字符 " + " ".join(bad)
    return None


def apply_rule(name, rule, a="", b=""):
    if rule == "加前缀":
        return name if name.startswith(a) else a + name
    if rule == "加后缀":
        return name if name.endswith(a) else name + a
    if rule == "查找替换":
        return name.replace(a, b) if a else name
    if rule == "全部大写":
        return name.upper()
    if rule == "全部小写":
        return name.lower()
    if rule == "去掉首尾空格":
        return name.strip()
    if rule in ("去掉前几个字", "去掉后几个字"):
        n = int(a) if a.isdigit() else 0
        return name if not 0 < n < len(name) else name[n:] if rule == "去掉前几个字" else name[:-n]
    return name


def check_plan(rows):
    """rows: [dict(cat, fam_id, fam, type_id, typ, new_fam, new_typ)]。
    返回 (fam_changes{fam_id: new}, type_changes{type_id: new}, errors[])。
    规则：同一个族的新族名要一致；同类别下族名不能重复；同族下类型名不能重复；名字不能有非法字符。"""
    errors = []
    fam_new, fam_cat, fam_old = {}, {}, {}
    for r in rows:
        nf = (r.get('new_fam') or '').strip() or r['fam']
        prev = fam_new.get(r['fam_id'])
        if prev is not None and prev != nf:
            errors.append("族「{}」的新族名不一致：{} / {}".format(r['fam'], prev, nf))
        fam_new[r['fam_id']] = nf
        fam_cat[r['fam_id']] = r['cat']
        fam_old[r['fam_id']] = r['fam']
    seen = {}
    for fid, nf in fam_new.items():
        p = name_problem(nf)
        if p:
            errors.append("族名「{}」：{}".format(nf, p))
        key = (fam_cat[fid], nf.lower())
        if key in seen and seen[key] != fid:
            errors.append("类别「{}」下族名重复：{}".format(fam_cat[fid], nf))
        seen[key] = fid
    typ_new, tseen = {}, {}
    for r in rows:
        nt = (r.get('new_typ') or '').strip() or r['typ']
        p = name_problem(nt)
        if p:
            errors.append("类型名「{}」（族 {}）：{}".format(nt, r['fam'], p))
        key = (r['fam_id'], nt.lower())
        if key in tseen and tseen[key] != r['type_id']:
            errors.append("族「{}」下类型名重复：{}".format(r['fam'], nt))
        tseen[key] = r['type_id']
        if nt != r['typ']:
            typ_new[r['type_id']] = nt
    fam_changes = dict((k, v) for k, v in fam_new.items() if v != fam_old[k])
    return fam_changes, typ_new, errors


def plan_steps(items):
    """items=[(id, 范围, 现名, 新名)]，范围内名字不能重复（类型按族、族按类别）。
    返回依次执行的改名步骤 [(id, 名字)]：先改不冲突的；互换名字（A↔B）这种转圈的，先借一个临时名让开。"""
    occupied = {}
    cur = {}
    for i, scope, old, new in items:
        occupied[(scope, old.lower())] = i
        cur[i] = old
    pending = [(i, scope, new) for i, scope, old, new in items if new != old]
    steps = []
    guard = 0
    while pending and guard < 10000:
        guard += 1
        moved = False
        for it in list(pending):
            i, scope, new = it
            holder = occupied.get((scope, new.lower()))
            if holder is None or holder == i:
                occupied.pop((scope, cur[i].lower()), None)
                occupied[(scope, new.lower())] = i
                cur[i] = new
                steps.append((i, new))
                pending.remove(it)
                moved = True
        if not moved:
            i, scope, new = pending[0]
            n = 1
            tmp = "{}~{}".format(cur[i], n)
            while (scope, tmp.lower()) in occupied:
                n += 1
                tmp = "{}~{}".format(cur[i], n)
            occupied.pop((scope, cur[i].lower()), None)
            occupied[(scope, tmp.lower())] = i
            cur[i] = tmp
            steps.append((i, tmp))
    return steps


HEAD = ["类别", "族名", "类型名", "新族名", "新类型名", "族ID", "类型ID"]


def rows_from_csv(lines):
    """lines: csv.reader 读出的行（含表头）。返回 rows。"""
    it = iter(lines)
    head = next(it)
    idx = dict((h.strip(), i) for i, h in enumerate(head))
    for h in HEAD:
        if h not in idx:
            raise ValueError("CSV 缺少列：" + h)
    rows = []
    for ln in it:
        if not ln or not "".join(ln).strip():
            continue
        g = lambda h: ln[idx[h]] if idx[h] < len(ln) else ""
        rows.append(dict(cat=g("类别"), fam=g("族名"), typ=g("类型名"), new_fam=g("新族名"), new_typ=g("新类型名"),
                         fam_id=int(g("族ID")), type_id=int(g("类型ID"))))
    return rows


# ============================================================
# Revit
# ============================================================
import io
import csv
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

TITLE = "族与类型批量改名"
EXPORT, IMPORT, RULE = "导出 CSV（到 Excel 里填新名字）", "导入 CSV 并改名", "按规则直接改"


def collect(doc):
    rows = []
    for fam in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        if fam.IsInPlace or not fam.IsEditable:
            continue
        cat = fam.FamilyCategory.Name if fam.FamilyCategory else ""
        for sid in fam.GetFamilySymbolIds():
            s = doc.GetElement(sid)
            if s is None:
                continue
            rows.append(dict(cat=cat, fam=fam.Name, typ=revit.query.get_name(s), new_fam="", new_typ="",
                             fam_id=thl_eid(fam.Id), type_id=thl_eid(s.Id)))
    rows.sort(key=lambda r: (r['cat'], r['fam'], r['typ']))
    return rows


def apply(doc, fam_changes, typ_changes):
    total = len(fam_changes) + len(typ_changes)
    if total == 0:
        forms.alert("没有需要改的名字。", title=TITLE)
        return
    fam_items, typ_items = [], []
    for fid, nf in fam_changes.items():
        f = doc.GetElement(thl_make_eid(fid))
        cat = thl_eid(f.FamilyCategory.Id) if f.FamilyCategory else 0
        fam_items.append((fid, cat, f.Name, nf))
    for fid, f in [(thl_eid(f.Id), f) for f in DB.FilteredElementCollector(doc).OfClass(DB.Family)]:
        if fid not in fam_changes:
            cat = thl_eid(f.FamilyCategory.Id) if f.FamilyCategory else 0
            fam_items.append((fid, cat, f.Name, f.Name))
    fams_touched = set()
    for tid, nt in typ_changes.items():
        t = doc.GetElement(thl_make_eid(tid))
        fams_touched.add(thl_eid(t.Family.Id))
        typ_items.append((tid, thl_eid(t.Family.Id), revit.query.get_name(t), nt))
    for fid in fams_touched:
        for sid in doc.GetElement(thl_make_eid(fid)).GetFamilySymbolIds():
            if thl_eid(sid) not in typ_changes:
                t = doc.GetElement(sid)
                typ_items.append((thl_eid(sid), fid, revit.query.get_name(t), revit.query.get_name(t)))
    target = dict(list(fam_changes.items()) + list(typ_changes.items()))
    kind = dict([(k, "族") for k in fam_changes] + [(k, "类型") for k in typ_changes])
    old = dict([(i, o) for i, _, o, _ in fam_items + typ_items])
    ok, bad, failed = 0, [], set()
    with revit.Transaction(TITLE):
        for i, name in plan_steps(fam_items) + plan_steps(typ_items):
            if i in failed:
                continue
            e = doc.GetElement(thl_make_eid(i))
            try:
                e.Name = name
                if name == target.get(i):
                    ok += 1
            except Exception as ex:
                failed.add(i)
                bad.append("{} {} → {}：{}".format(kind.get(i, ""), old.get(i, i), target.get(i, name), ex))
                try:
                    e.Name = old[i]     # 借过临时名的，失败时改回原名
                except Exception:
                    pass
    msg = "完成：改名 {} 处。".format(ok)
    if bad:
        msg += "\n失败 {} 处：\n".format(len(bad)) + "\n".join(bad[:10])
    forms.alert(msg, title=TITLE)


def confirm_and_apply(doc, rows, fam_changes, typ_changes, errors):
    if errors:
        forms.alert("发现 {} 个问题，未做任何修改：".format(len(errors)), title=TITLE, sub_msg="\n".join(errors[:25]))
        return
    names = dict((r['fam_id'], r['fam']) for r in rows)
    tnames = dict((r['type_id'], (r['fam'], r['typ'])) for r in rows)
    lines = ["族：{} → {}".format(names[k], v) for k, v in list(fam_changes.items())[:10]]
    lines += ["类型：{} / {} → {}".format(tnames[k][0], tnames[k][1], v) for k, v in list(typ_changes.items())[:10]]
    if forms.alert("将改 {} 个族名、{} 个类型名。继续吗？".format(len(fam_changes), len(typ_changes)), title=TITLE,
                   sub_msg="示例：\n" + "\n".join(lines), yes=True, no=True):
        apply(doc, fam_changes, typ_changes)


def do_export(doc):
    path = forms.save_file(file_ext='csv', default_name="族与类型名.csv", title=TITLE)
    if not path:
        return
    rows = collect(doc)
    with io.open(path, 'w', encoding='utf-8-sig', newline='') as f:
        w = csv.writer(f)
        w.writerow(HEAD)
        for r in rows:
            w.writerow([r['cat'], r['fam'], r['typ'], "", "", r['fam_id'], r['type_id']])
    forms.alert("已导出 {} 个类型到：\n{}\n\n在「新族名」「新类型名」两列填新名字（留空 = 不改），保存后用「导入 CSV 并改名」。".format(len(rows), path), title=TITLE)


def do_import(doc):
    path = forms.pick_file(file_ext='csv', title=TITLE)
    if not path:
        return
    try:
        with io.open(path, 'r', encoding='utf-8-sig', newline='') as f:
            rows = rows_from_csv(list(csv.reader(f)))
    except Exception as ex:
        forms.alert("读取 CSV 失败：{}\n请用本插件导出的表格修改（保留表头和 ID 列）。".format(ex), title=TITLE)
        return
    live = dict((r['type_id'], r) for r in collect(doc))
    rows = [r for r in rows if r['type_id'] in live]
    for r in rows:      # 以模型当前名字为准，防止表格是旧的
        r['fam'], r['typ'], r['cat'] = live[r['type_id']]['fam'], live[r['type_id']]['typ'], live[r['type_id']]['cat']
    fc, tc, errs = check_plan(rows)
    confirm_and_apply(doc, rows, fc, tc, errs)


def do_rule(doc):
    rows = collect(doc)
    cats = sorted(set(r['cat'] for r in rows))
    pick = forms.SelectFromList.show(cats, title="选择类别（可多选）", multiselect=True, button_name="下一步")
    if not pick:
        return
    rows = [r for r in rows if r['cat'] in pick]
    targets, none = ["只改族名", "只改类型名", "族名和类型名都改"], "（不用）"
    c = rk_ask("family-rename", TITLE, "{} 个类型。文字：加前缀、后缀时填要加的，查找替换时填要找的，去掉几个字时填个数。改之前会检查重名并列出示例。".format(len(rows)), [
        ("target", "改哪个名字", "combo", targets[0], targets),
        ("rule", "规则", "combo", RULES[0], RULES), ("a", "文字", "text", ""), ("b", "替换为（可留空）", "text", ""),
        ("rule2", "接着再做", "combo", none, [none] + RULES), ("a2", "文字", "text", ""), ("b2", "替换为（可留空）", "text", ""),
        ("has", "只改名字里含这些字的", "text", "")], None, "预览")
    if c is None:
        return
    target = c["target"]
    steps = [(c["rule"], c["a"], c["b"])] + ([(c["rule2"], c["a2"], c["b2"])] if c["rule2"] != none else [])
    for rule, a, _b in steps:
        if rule in ("加前缀", "加后缀", "查找替换") and not a:
            forms.alert("「{}」还没填文字。".format(rule), title=TITLE)
            return
        if rule.startswith("去掉") and rule.endswith("个字") and not a.strip().isdigit():
            forms.alert("「{}」要填个数。".format(rule), title=TITLE)
            return
    has = c["has"].strip().lower()

    def change(name):
        if has and has not in name.lower():
            return name
        for rule, a, b in steps:
            name = apply_rule(name, rule, a.strip() if rule.endswith("个字") else a, b)
        return name
    for r in rows:
        if target != "只改类型名":
            r['new_fam'] = change(r['fam'])
        if target != "只改族名":
            r['new_typ'] = change(r['typ'])
    fc, tc, errs = check_plan(rows)
    confirm_and_apply(doc, rows, fc, tc, errs)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（族编辑器里改不了已载入族的名字）。", title=TITLE)
        return
    c = forms.CommandSwitchWindow.show([EXPORT, IMPORT, RULE], message=TITLE)
    if c == EXPORT:
        do_export(doc)
    elif c == IMPORT:
        do_import(doc)
    elif c == RULE:
        do_rule(doc)


if __name__ == "__main__":
    main()
