# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "部门面积\n汇总"
__author__ = "tianheluo"
__doc__ = ("按部门、楼层、房间名称汇总房间面积，和任务书要求的面积逐项对比，超了少了一眼看出。\n"
           "任务书用 Excel 填（名称、要求面积、数量），第一次可以先导出模板。\n"
           "结果可导出 Excel：明细、部门汇总、楼层 × 部门交叉表、任务书对比。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def cross(rows):
    """rows: [(行键, 列键, 数)] → (列键列表, [(行键, [各列], 合计)])，按出现先后。"""
    cs, rs, v = [], [], {}
    for r, c, n in rows:
        if c not in cs:
            cs.append(c)
        if r not in rs:
            rs.append(r)
        v[r, c] = v.get((r, c), 0.0) + n
    return cs, [(r, [v.get((r, c), 0.0) for c in cs], sum(v.get((r, c), 0.0) for c in cs)) for r in rs]


def compare(need, got, tol):
    """need: [(名称, 要求单间面积, 要求数量)]；got: {名称: [面积]}；tol 是允许偏差的百分比。
    返回 [(名称, 要求总面积, 要求数量, 实际总面积, 实际数量, 差, 结论)]，任务书没有的排在最后。"""
    out, seen = [], set()
    for n, a, k in need:
        xs = got.get(n, [])
        seen.add(n)
        s, t = sum(xs), a * k
        why = []
        if not xs:
            why.append("缺这个房间")
        else:
            if len(xs) != k:
                why.append("数量%s %d 间" % ("少" if len(xs) < k else "多", abs(len(xs) - k)))
            if t and abs(s - t) / t * 100 > tol:
                why.append("面积%s %.1f%%" % ("偏小" if s < t else "偏大", abs(s - t) / t * 100))
        out.append((n, t, k, s, len(xs), s - t, "，".join(why) or "符合"))
    for n in sorted(got):
        if n not in seen:
            out.append((n, 0.0, 0, sum(got[n]), len(got[n]), sum(got[n]), "任务书里没有"))
    return out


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
# @include _shared/xlsx_lite.py
# @include _shared/xlsx_read.py

TITLE = "部门面积汇总"
M2 = 0.09290304


def main():
    doc = revit.doc
    rooms = [r for r in DB.FilteredElementCollector(doc).OfCategory(DB.BuiltInCategory.OST_Rooms).WhereElementIsNotElementType() if r.Area > 0]
    if not rooms:
        forms.alert("模型里没有已放置且闭合的房间。", title=TITLE)
        return
    names = rk_pnames(rooms)
    s = rk_load("room-dept", {})
    r = rk_form(TITLE, "共 %d 个有面积的房间。" % len(rooms), [("dep", "部门取哪个参数", "combo", s.get("dep", "部门"), names), ("nm", "和任务书对比时按哪个参数对应", "combo", s.get("nm", "名称"), names),
                                                 ("tol", "面积允许偏差 %", "text", s.get("tol", "5")), ("cmp", "和任务书 Excel 对比", "check", s.get("cmp", False))], ok="汇总")
    tol = rk_num(r["tol"], "允许偏差", 0) if r else None
    if tol is None:
        return
    rk_save("room-dept", r)
    data = []
    for x in rooms:
        data.append((rk_name(x.Level), rk_pstr(rk_look(x, r["dep"])) or "（没填）", rk_pstr(rk_look(x, r["nm"])), x.Number, x.Area * M2, x))
    data.sort(key=lambda t: (t[5].Level.ProjectElevation, natural_key(t[3])))
    cmpr = []
    if r["cmp"]:
        p = forms.pick_file(file_ext="xlsx", title="选任务书 Excel（没有的话点取消，会帮你生成模板）")
        if not p:
            p = forms.save_file(file_ext="xlsx", default_name="任务书模板.xlsx", title="任务书模板保存到")
            if p:
                have = {}
                for d in data:
                    have.setdefault(d[2], []).append(d[4])
                xlsx_write(p, [("任务书", [["名称", "要求单间面积 m²", "数量"]] + [[k, round(sum(v) / len(v), 1), len(v)] for k, v in sorted(have.items())], {"widths": [30, 18, 10]})])
                forms.alert("模板已生成（先按现在的模型填了一遍，改成任务书的要求即可）：\n%s\n改好后再运行一次。" % p, title=TITLE)
            return
        need, wrong = [], []
        for row in xlsx_read(p)[0][1][1:]:
            if not row or not ("%s" % row[0]).strip():
                continue
            try:
                need.append((("%s" % row[0]).strip(), float(row[1]), int(float(row[2])) if len(row) > 2 and "%s" % row[2] != "" else 1))
            except (ValueError, IndexError):
                wrong.append("%s" % row[0])
        if wrong:
            forms.alert("任务书这几行的面积或数量不是数字，已跳过：\n%s" % "、".join(wrong[:10]), title=TITLE)
        got = {}
        for d in data:
            got.setdefault(d[2], []).append(d[4])
        cmpr = compare(need, got, tol)
    cs, tab = cross([(d[1], d[0], d[4]) for d in data])
    tot = sum(d[4] for d in data)
    if cmpr:
        rows = [([n, "%.1f" % a, "%d" % k, "%.1f" % b, "%d" % c, "%+.1f" % d, w], n) for n, a, k, b, c, d, w in cmpr]
        head = [("名称", 200), ("要求总面积", 90), ("要求间数", 70), ("实际总面积", 90), ("实际间数", 70), ("差", 80), ("结论", 260)]
        intro = "和任务书对比：%d 项里有 %d 项不符合。双击选中对应房间。" % (len(cmpr), sum(1 for c in cmpr if c[6] != "符合"))
        key = 2
    else:
        rows = [([n, "%.1f" % t, "%.1f%%" % (t / tot * 100), "%d" % sum(1 for d in data if d[1] == n)] + ["%.1f" % x if x else "" for x in v], n) for n, v, t in tab]
        head = [("部门", 180), ("面积 m²", 90), ("占比", 70), ("房间数", 70)] + [(c or "（无标高）", 90) for c in cs]
        intro = "共 %d 个房间，%.1f m²。双击选中这个部门的房间。" % (len(data), tot)
        key = 1
    while True:
        act, pick = rk_table(TITLE, intro, head, rows, ["选中房间", "导出 Excel"])
        if act == "选中房间" and pick:
            rk_select(revit.uidoc, [d[5] for d in data if d[key] in pick])
            return
        if act != "导出 Excel":
            return
        path = forms.save_file(file_ext="xlsx", default_name="部门面积_%s.xlsx" % rk_safe_file(doc.Title), title="保存到")
        if not path:
            continue
        sh = [("部门×楼层", [["部门"] + [c or "（无标高）" for c in cs] + ["合计 m²", "占比 %"]] + [[n] + [round(x, 2) for x in v] + [round(t, 2), round(t / tot * 100, 1)] for n, v, t in tab] + [["合计"] + [round(sum(v[i] for _, v, _ in tab), 2) for i in range(len(cs))] + [round(tot, 2), 100]], {"widths": [24] + [12] * (len(cs) + 2)}),
              ("房间明细", [["标高", "部门", r["nm"], "编号", "面积 m²"]] + [[a, b, c, d, round(e, 2)] for a, b, c, d, e, _ in data], {"widths": [14, 24, 24, 12, 12]})]
        if cmpr:
            sh.insert(0, ("任务书对比", [["名称", "要求总面积", "要求间数", "实际总面积", "实际间数", "差", "结论"]] + [[n, round(a, 2), k, round(b, 2), c, round(d, 2), w] for n, a, k, b, c, d, w in cmpr], {"widths": [24, 14, 10, 14, 10, 12, 40]}))
        xlsx_write(path, sh)
        forms.alert("已导出：\n%s" % path, title=TITLE)


if __name__ == "__main__":
    main()
