# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "族体积\n检查瘦身"
__author__ = "tianheluo"
__doc__ = ("查出项目里哪些族最大：每个族多少 MB、用了几个、有没有嵌套、带没带 CAD，一张表排好。\n"
           "勾选后自动打开族，清掉里面没用到的嵌套族、材质、线型和 CAD，再载回项目，已填的参数值不变。\n"
           "处理前先给出能省多少的参考，处理后报告实际变化。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def rank(items):
    """items: [(键, 字节, 实例数)] → 按体积从大到小；没用到的同体积里排前面。"""
    return sorted(items, key=lambda t: (-t[1], t[2]))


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
# @include _shared/rv_family.py
# @include _shared/xlsx_lite.py
import shutil
import tempfile

TITLE = "族体积检查瘦身"


def measure(doc, f, tmp):
    """另存到临时文件夹量体积 → (字节, 嵌套族数, CAD 数)"""
    fd = doc.EditFamily(f)
    try:
        p = os.path.join(tmp, "%s.rfa" % thl_eid(f.Id))
        rf_save_as(fd, p)
        nest = sum(1 for x in DB.FilteredElementCollector(fd).OfClass(DB.Family) if x.IsEditable)
        cad = DB.FilteredElementCollector(fd).OfClass(DB.ImportInstance).GetElementCount()
        return rf_size(p), nest, cad
    finally:
        fd.Close(False)


def slim(doc, f, tmp, cad):
    """瘦身并载回，返回 (原大小, 新大小)。"""
    a = os.path.join(tmp, "a.rfa")
    b = os.path.join(tmp, "%s.rfa" % rk_safe_file(rk_name(f)))
    fd = doc.EditFamily(f)
    try:
        rf_save_as(fd, a)
        n = rf_purge(fd) + (rf_drop_cad(fd) if cad else 0)
        rf_save_as(fd, b)
        if n and rf_size(b) < rf_size(a):
            fd.LoadFamily(doc, RfOver())
            return rf_size(a), rf_size(b)
        return rf_size(a), rf_size(a)
    finally:
        fd.Close(False)
        for p in (a, b):
            if os.path.exists(p):
                os.remove(p)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and not f.IsInPlace]
    if not fams:
        forms.alert("项目里没有可编辑的载入族。", title=TITLE)
        return
    cats = {}
    for f in fams:
        cats.setdefault(f.FamilyCategory.Name if f.FamilyCategory is not None else "其他", []).append(f)
    pick = rk_pick(sorted(cats), lambda c: "%s（%d 个族）" % (c, len(cats[c])), "检查哪些类别的族（每个族要打开一次，几百个会比较久）", multi=True)
    if not pick:
        return
    fams = [f for c in pick for f in cats[c]]
    use = {}
    for e in DB.FilteredElementCollector(doc).OfClass(DB.FamilyInstance):
        k = thl_eid(e.Symbol.Family.Id)
        use[k] = use.get(k, 0) + 1
    tmp = tempfile.mkdtemp(prefix="thl_fam_")
    try:
        got, bad = {}, []
        with forms.ProgressBar(title="正在量体积 {value}/{max_value}…", cancellable=True) as pb:
            for i, f in enumerate(fams):
                if pb.cancelled:
                    bad.append("已取消，后面的族没检查")
                    break
                pb.update_progress(i, len(fams))
                try:
                    got[thl_eid(f.Id)] = (f, measure(doc, f, tmp))
                except Exception as ex:
                    bad.append("%s：%s" % (rk_name(f), rk_err(ex)))
        if not got:
            rk_report(TITLE, "没有量出结果。", bad)
            return
        rows = []
        for k, s, n in rank([(k, m[0], use.get(k, 0)) for k, (f, m) in got.items()]):
            f, m = got[k]
            rows.append(([rf_mb(s), rk_name(f), f.FamilyCategory.Name if f.FamilyCategory is not None else "", "%d" % n, "%d" % m[1], "%d" % m[2]], f))
        while True:
            act, sel = rk_table(TITLE, "%d 个族共 %s。实例数是 0 的可以直接用 Revit 的「清除未使用项」删掉。%s" % (len(rows), rf_mb(sum(m[0] for _, m in got.values())), "\n有 %d 个没检查成。" % len(bad) if bad else ""),
                                 [("体积", 90), ("族", 380), ("类别", 140), ("实例数", 70), ("嵌套族", 70), ("CAD", 60)], rows, ["瘦身并载回", "导出 Excel"], size=(920, 620))
            if act is None:
                return
            if act == "导出 Excel":
                path = forms.save_file(file_ext="xlsx", default_name="族体积清单.xlsx", title="保存到")
                if path:
                    xlsx_write(path, [("族体积", [["体积 KB", "族", "类别", "实例数", "嵌套族", "CAD"]] + [[got[thl_eid(f.Id)][1][0] // 1024] + [c[1], c[2]] + [int(x) for x in c[3:]] for c, f in rows], {"widths": [12, 50, 20, 10, 10, 10]})])
                    forms.alert("已导出：\n%s" % path, title=TITLE)
                continue
            break
        if not sel:
            return
        cad = rk_yes("族里的 CAD 底图也一起删掉吗？\n（有些族是直接用 CAD 做的图形，删了会变空，拿不准选「否」）", TITLE)
        if not rk_yes("将处理 %d 个族并载回项目。每个族在撤销列表里是一步。继续吗？" % len(sel), TITLE):
            return
        out, a, b = [], 0, 0
        with forms.ProgressBar(title="正在瘦身 {value}/{max_value}…", cancellable=True) as pb:
            for i, f in enumerate(sel):
                if pb.cancelled:
                    out.append("已取消，后面的族没处理")
                    break
                pb.update_progress(i, len(sel))
                name = rk_name(f)
                try:
                    x, y = slim(doc, f, tmp, cad)
                    a, b = a + x, b + y
                    if x == y:
                        out.append("%s：本来就没有多余内容" % name)
                except Exception as ex:
                    out.append("%s：%s" % (name, rk_err(ex)))
        rk_report(TITLE, "处理完成：%s → %s。项目文件要保存时勾选「压缩文件」体积才会降下来。" % (rf_mb(a), rf_mb(b)), out)
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


if __name__ == "__main__":
    main()
