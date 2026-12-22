# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "族类型表\n导入导出"
__author__ = "tianheluo"
__doc__ = ("在族编辑器里把全部类型和参数值导出成 Excel，改好、加好新类型再导回来。\n"
           "几十个规格的设备、阀门、型材，不用在「族类型」窗口里一个个新建填数。\n"
           "也能直接生成载入时用的类型目录 txt。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def plan(rows, types, params):
    """Excel 行 → 要做的事。rows 首行是表头（第一列类型名，其余参数名，可带单位说明「 [mm]」）。
    types: {类型名: {参数名: 现值}}；params: 可写的参数名集合。
    返回 (新类型名列表, [(类型, 参数, 旧值, 新值)], [提示])。空格子不改。"""
    head = [("%s" % h).split(" [")[0].strip() for h in rows[0]]
    new, jobs, notes, seen = [], [], [], set()
    for h in head[1:]:
        if h and h not in params:
            notes.append("「%s」族里没有或不能写，这一列跳过" % h)
    for r in rows[1:]:
        t = ("%s" % (r[0] if r else "")).strip()
        if not t:
            continue
        if t in seen:
            notes.append("类型「%s」出现了两次，只用第一次的" % t)
            continue
        seen.add(t)
        if t not in types:
            new.append(t)
        for h, v in zip(head[1:], r[1:]):
            v = ("%s" % v).strip()
            if h in params and v != "" and v != types.get(t, {}).get(h, ""):
                jobs.append((t, h, types.get(t, {}).get(h, ""), v))
    return new, jobs, notes


def csv_line(cells):
    out = []
    for c in cells:
        c = "%s" % c
        out.append('"%s"' % c.replace('"', '""') if any(ch in c for ch in ',"\n') else c)
    return ",".join(out)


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
import io

TITLE = "族类型表导入导出"
ST = DB.StorageType


def usable(fm, write=False):
    """可导出 / 可写的参数。"""
    out = []
    for p in fm.Parameters:
        if p.StorageType in (getattr(ST, "None"), ST.ElementId) or write and (p.IsDeterminedByFormula or p.IsReadOnly):
            continue
        out.append(p)
    return sorted(out, key=lambda p: natural_key(p.Definition.Name))


def val(t, p):
    if not t.HasValue(p):
        return ""
    if p.StorageType == ST.String:
        return t.AsString(p) or ""
    if p.StorageType == ST.Integer:
        s = t.AsValueString(p)
        return s or "%s" % t.AsInteger(p)
    return t.AsValueString(p) or "%.10g" % t.AsDouble(p)


def put(fm, p, s):
    if p.StorageType == ST.String:
        fm.Set(p, s)
    elif p.StorageType == ST.Integer:
        if s in ("是", "否", "Yes", "No"):
            fm.Set(p, 1 if s in ("是", "Yes") else 0)
        else:
            fm.Set(p, int(float(s)))
    else:
        fm.SetValueString(p, s)


def types_of(fm):
    return sorted([t for t in fm.Types if t.Name.strip()], key=lambda t: natural_key(t.Name))


def do_export(fd):
    fm = fd.FamilyManager
    ps, ts = usable(fm), types_of(fm)
    path = forms.save_file(file_ext="xlsx", default_name="%s_类型表.xlsx" % rk_safe_file(fd.Title.replace(".rfa", "")), title="保存到")
    if not path:
        return
    rows = [["类型名"] + [p.Definition.Name + (" [公式]" if p.IsDeterminedByFormula else "") for p in ps]] + [[t.Name] + [val(t, p) for p in ps] for t in ts]
    xlsx_write(path, [("类型表", rows, {"widths": [30] + [16] * len(ps)})])
    forms.alert("已导出 %d 个类型、%d 个参数。\n改数值直接改，加规格就在下面加行；空着的格子导回时不改。标着 [公式] 的列由公式算，改了也不生效。\n%s" % (len(ts), len(ps), path), title=TITLE)


def do_import(fd):
    fm = fd.FamilyManager
    path = forms.pick_file(file_ext="xlsx", title="选填好的类型表")
    if not path:
        return
    rows = xlsx_read(path)[0][1]
    if len(rows) < 2:
        forms.alert("表里没有内容。", title=TITLE)
        return
    ps = dict((p.Definition.Name, p) for p in usable(fm, True))
    now = dict((t.Name, dict((n, val(t, p)) for n, p in ps.items())) for t in fm.Types)
    new, jobs, notes = plan(rows, now, set(ps))
    if not new and not jobs:
        rk_report(TITLE, "和族里现在的一样，没有要改的。", notes)
        return
    show = [["新建类型", n, "", ""] for n in new] + [[t, k, a, b] for t, k, a, b in jobs]
    if not ui_preview(TITLE, "新建 %d 个类型，改 %d 个值。%s" % (len(new), len(jobs), "\n" + "；".join(notes[:3]) if notes else ""), [("类型", 240), ("参数", 200), ("原值", 160), ("新值", 160)], show, ok_text="写入"):
        return
    by = {}
    for t, k, a, b in jobs:
        by.setdefault(t, []).append((k, b))
    cur = fm.CurrentType.Name if fm.CurrentType is not None else None
    fresh = set(new)

    def go(t):
        if t in fresh:
            fm.CurrentType = fm.NewType(t)
        else:
            fm.CurrentType = [x for x in fm.Types if x.Name == t][0]
        why = []
        for k, v in by.get(t, []):
            try:
                put(fm, ps[k], v)
            except Exception as ex:
                why.append("%s=%s 写不进（%s）" % (k, v, rk_err(ex)))
        if why:
            notes.append("%s：%s" % (t, "；".join(why[:3])))
    order = new + [t for t in by if t not in fresh]
    done, bad = rk_each(fd, TITLE, order, go, lambda t: t)
    if cur and done:
        with RkTx(fd, "切回原来的类型"):
            fm.CurrentType = [x for x in fm.Types if x.Name == cur][0]
    rk_report(TITLE, "处理了 %d 个类型，其中新建 %d 个。" % (len(done), len([t for t in done if t in fresh])), bad + notes, "Ctrl+Z 可撤销。")


UNIT = {"Length": ("LENGTH", "MILLIMETERS", RK_FT), "Area": ("AREA", "SQUARE_METERS", 0.09290304), "Angle": ("ANGLE", "DECIMAL_DEGREES", 57.29577951308232)}


def do_txt(fd):
    """Revit 类型目录：表头写「参数##类型##单位」，数字用固定单位，和族同名放一起。"""
    fm = fd.FamilyManager
    ps = rk_pick(usable(fm, True), lambda p: p.Definition.Name, "勾选写进类型目录的参数", multi=True)
    if not ps:
        return
    base = fd.PathName[:-4] + ".txt" if fd.PathName.lower().endswith(".rfa") else ""
    path = forms.save_file(file_ext="txt", default_name=os.path.basename(base) or "类型目录.txt", title="保存到（要和族文件同名、放在同一个文件夹）")
    if not path:
        return
    heads, conv = [], []
    for p in ps:
        u = [UNIT[k] for k in UNIT if thl_is_spec(p.Definition, k)] if p.StorageType == ST.Double else []
        heads.append("%s##%s##%s" % ((p.Definition.Name,) + (u[0][:2] if u else ("OTHER", ""))))
        conv.append(u[0][2] if u else None)
    out = [csv_line([""] + heads)]
    for t in types_of(fm):
        row = [t.Name]
        for p, k in zip(ps, conv):
            if not t.HasValue(p):
                row.append("")
            elif p.StorageType == ST.Double:
                row.append("%.10g" % round(t.AsDouble(p) * k, 6) if k else t.AsValueString(p) or "%.10g" % t.AsDouble(p))
            elif p.StorageType == ST.Integer:
                row.append("%d" % t.AsInteger(p))
            else:
                row.append(t.AsString(p) or "")
        out.append(csv_line(row))
    with io.open(path, "w", encoding="utf-16") as f:
        f.write("\r\n".join(out) + "\r\n")
    forms.alert("已生成类型目录：\n%s\n和族文件同名放在一起，载入时就会弹出类型选择。" % path, title=TITLE)


def main():
    fd = revit.doc
    if not fd.IsFamilyDocument:
        forms.alert("请先打开（编辑）一个族，再运行。", title=TITLE)
        return
    rk_menu(TITLE, [("导出类型表到 Excel", lambda: do_export(fd)), ("从 Excel 导回类型表", lambda: do_import(fd)), ("生成类型目录 txt", lambda: do_txt(fd))])


if __name__ == "__main__":
    main()
