# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型文件\n整理"
__author__ = "tianheluo"
__doc__ = ("不打开模型就能看一批 rvt / rfa 的保存版本、大小、是不是中心文件、连了哪些外部文件，可导出 Excel。\n"
           "把散在各处的 .0001、.0002 备份移到一个文件夹；清掉几个月前的 Revit 日志，腾出 C 盘。\n"
           "给当前模型存一份带日期的归档；也能另存一份「打开时不加载链接」的副本。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def is_backup(name):
    """Revit 自动备份：名字.0001.rvt"""
    return bool(_re.search(r"\.\d{4}\.(rvt|rfa|rte|rft)$", name, _re.I))


def year_of(text):
    """「Autodesk Revit 2020 (Build: …)」或「2020」→ 2020"""
    m = _re.search(r"(20\d\d)", text or "")
    return m.group(1) if m else ""


def mb(n):
    return "%.1f MB" % (n / 1048576.0)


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
import datetime
import shutil

TITLE = "模型文件整理"


def info(p):
    b = DB.BasicFileInfo.Extract(p)
    v = getattr(b, "Format", None) or getattr(b, "SavedInVersion", "")
    kind = "中心文件" if b.IsCentral else "本地副本" if b.IsLocal else "协同文件" if b.IsWorkshared else ""
    return year_of(v), kind, b.CentralPath if b.IsWorkshared else "", b.Username or ""


def refs(p):
    """不打开文件读外部引用：[(种类, 路径, 载入状态)]"""
    t = DB.TransmissionData.ReadTransmissionData(DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p))
    if t is None:
        return []
    out = []
    names = {"RevitLink": "Revit 链接", "CADLink": "CAD 链接", "DWFMarkup": "DWF 标记", "KeynoteTable": "注释记号", "Decal": "贴花", "AssemblyCodeTable": "部件代码"}
    for i in t.GetAllExternalFileReferenceIds():
        r = t.GetLastSavedReferenceData(i)
        out.append((names.get("%s" % r.ExternalFileReferenceType, "%s" % r.ExternalFileReferenceType), DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(r.GetPath()), "%s" % r.GetLinkedFileStatus()))
    return out


def do_scan():
    folder = forms.pick_folder(title="看哪个文件夹（包括子文件夹）")
    if not folder:
        return
    fs = rf_files(folder, [".rvt", ".rfa", ".rte"])
    if not fs:
        forms.alert("没有 Revit 文件。", title=TITLE)
        return
    here = revit.uidoc.Application.Application.VersionNumber
    rows, deep = [], []
    with forms.ProgressBar(title="正在读 {value}/{max_value}…", cancellable=True) as pb:
        for n, p in enumerate(fs):
            if pb.cancelled:
                break
            pb.update_progress(n, len(fs))
            try:
                y, kind, cen, who = info(p)
                rs = refs(p) if p.lower().endswith(".rvt") else []
            except Exception as ex:
                y, kind, cen, who, rs = "读不出", rk_err(ex)[:40], "", "", []
            t = datetime.datetime.fromtimestamp(os.path.getmtime(p)).strftime("%Y-%m-%d %H:%M")
            rows.append(([os.path.basename(p), y + ("（比当前新，打不开）" if y.isdigit() and int(y) > int(here) else ""), rf_mb(rf_size(p)), t, kind, "%d" % len(rs), os.path.dirname(p)], p))
            deep += [[os.path.basename(p)] + list(r) for r in rs]
            rows[-1][0].append(cen)
    act, pick = rk_table(TITLE, "共 %d 个文件。现在用的是 Revit %s。" % (len(rows), here), [("文件", 260), ("保存版本", 130), ("大小", 80), ("修改时间", 120), ("协同", 80), ("外部引用", 65), ("文件夹", 300)], [(c[:7], p) for c, p in rows], ["导出 Excel", "打开所在文件夹"], size=(1080, 600))
    if act == "打开所在文件夹" and pick:
        System.Diagnostics.Process.Start("explorer.exe", '/select,"%s"' % pick[0])
    elif act == "导出 Excel":
        path = forms.save_file(file_ext="xlsx", default_name="模型文件清单.xlsx", title="保存到")
        if path:
            xlsx_write(path, [("文件", [["文件", "保存版本", "大小", "修改时间", "协同", "外部引用数", "文件夹", "中心文件路径"]] + [c for c, _ in rows], {"widths": [44, 12, 12, 18, 12, 12, 60, 60]}),
                              ("外部引用", [["文件", "种类", "路径", "上次状态"]] + deep, {"widths": [44, 14, 90, 14]})])
            forms.alert("已导出：\n%s" % path, title=TITLE)


def move_all(files, dest, base):
    ok, bad, size = 0, [], 0
    for p in files:
        try:
            to = os.path.join(dest, os.path.relpath(os.path.dirname(p), base))
            if not os.path.isdir(to):
                os.makedirs(to)
            n = rf_size(p)
            q, i = os.path.join(to, os.path.basename(p)), 1
            while os.path.exists(q):
                q = os.path.join(to, "%d_%s" % (i, os.path.basename(p)))
                i += 1
            shutil.move(p, q)
            ok, size = ok + 1, size + n
        except Exception as ex:
            bad.append("%s：%s" % (os.path.basename(p), rk_err(ex)))
    return ok, size, bad


def do_backup():
    folder = forms.pick_folder(title="整理哪个文件夹里的备份（包括子文件夹）")
    if not folder:
        return
    dest = os.path.join(folder, "旧备份_%s" % datetime.date.today().strftime("%Y%m%d"))
    fs = [os.path.join(d, f) for d, _, ns in os.walk(folder) for f in ns if is_backup(f) and "旧备份_" not in d]
    if not fs:
        forms.alert("没有找到 .0001 这样的备份文件。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "找到 %d 个备份，共 %s。会移到：\n%s\n确认没用后，自己把这个文件夹删掉即可。" % (len(fs), mb(sum(rf_size(p) for p in fs)), dest), [("备份", 300), ("大小", 90), ("文件夹", 400)], [([os.path.basename(p), rf_mb(rf_size(p)), os.path.dirname(p)], p) for p in fs], ["移到备份文件夹"], checked=True, size=(860, 560))
    if act and pick:
        n, s, bad = move_all(pick, dest, folder)
        rk_report(TITLE, "移走了 %d 个，共 %s。" % (n, mb(s)), bad)


def do_journal():
    root = os.path.join(os.environ.get("LOCALAPPDATA", ""), "Autodesk", "Revit")
    old = datetime.datetime.now() - datetime.timedelta(days=30)
    fs = []
    for d, _, ns in os.walk(root):
        if os.path.basename(d) == "Journals":
            fs += [os.path.join(d, f) for f in ns if f.lower().startswith("journal") and datetime.datetime.fromtimestamp(os.path.getmtime(os.path.join(d, f))) < old]
    if not fs:
        forms.alert("没有 30 天以前的 Revit 日志。", title=TITLE)
        return
    if not rk_yes("30 天以前的 Revit 日志有 %d 个，共 %s。\n日志只用来排查崩溃原因，删掉不影响模型和设置，但不能恢复。\n\n删掉吗？" % (len(fs), mb(sum(rf_size(p) for p in fs))), TITLE):
        return
    n, s, bad = 0, 0, []
    for p in fs:
        try:
            k = rf_size(p)
            os.remove(p)
            n, s = n + 1, s + k
        except Exception as ex:
            bad.append("%s：%s" % (os.path.basename(p), rk_err(ex)))
    rk_report(TITLE, "删掉了 %d 个日志，腾出 %s。" % (n, mb(s)), bad)


def saved_path():
    p = revit.doc.PathName
    if not p or not os.path.exists(p):
        forms.alert("请先把当前模型保存到本机或共享盘（云端模型不支持）。", title=TITLE)
        return None
    if revit.doc.IsModified and not rk_yes("当前模型有还没保存的改动，存出去的是上次保存的内容。继续吗？", TITLE):
        return None
    return p


def do_archive():
    p = saved_path()
    if not p:
        return
    a, x = os.path.splitext(os.path.basename(p))
    q = forms.save_file(file_ext=x[1:], default_name="%s_%s%s" % (a, datetime.datetime.now().strftime("%Y%m%d_%H%M"), x), title="归档保存到")
    if q:
        if os.path.normcase(q) == os.path.normcase(p):
            forms.alert("不能覆盖正在用的文件。", title=TITLE)
            return
        shutil.copyfile(p, q)
        forms.alert("已归档（当前模型没有切换）：\n%s" % q, title=TITLE)


def do_nolink():
    p = forms.pick_file(file_ext="rvt", title="选模型（原文件不动，会另存一份副本）")
    if not p:
        return
    q = forms.save_file(file_ext="rvt", default_name="%s_不加载链接.rvt" % os.path.splitext(os.path.basename(p))[0], title="副本保存到")
    if not q:
        return
    if os.path.normcase(q) == os.path.normcase(p):
        forms.alert("副本不能和原文件同名同位置。", title=TITLE)
        return
    shutil.copyfile(p, q)
    mp = DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(q)
    t = DB.TransmissionData.ReadTransmissionData(mp)
    n = 0
    for i in t.GetAllExternalFileReferenceIds() if t is not None else []:
        r = t.GetLastSavedReferenceData(i)
        if "%s" % r.ExternalFileReferenceType in ("RevitLink", "CADLink"):
            t.SetDesiredReferenceData(i, r.GetPath(), r.PathType, False)
            n += 1
    if n:
        t.IsTransmitted = True
        DB.TransmissionData.WriteTransmissionData(mp, t)
    forms.alert("已另存：\n%s\n打开它时 %d 个链接都不会加载。协同模型打开时会提示「已传递」，按提示另存即可。" % (q, n), title=TITLE)


def main():
    rk_menu(TITLE, [("看一批文件的版本、大小、外部引用", do_scan), ("把 .0001 备份移到一个文件夹", do_backup), ("清理 30 天前的 Revit 日志", do_journal), ("当前模型归档一份（带日期）", do_archive), ("另存一份打开时不加载链接的副本", do_nolink)])


if __name__ == "__main__":
    main()
