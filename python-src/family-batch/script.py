# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "族文件\n批量处理"
__author__ = "tianheluo"
__doc__ = ("对一个文件夹里的全部族一次处理：加共享参数、删参数、改参数名、从样板族抄参数。\n"
           "还能一起清除未使用项和 CAD。处理结果另存到新文件夹，原来的族不动。\n"
           "哪个族没成功、为什么，最后有清单。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
def parse_pairs(text):
    """每行「旧名=新名」。返回 ([(旧, 新)], [写错的行])。"""
    out, bad = [], []
    for ln in text.replace("\r", "").split("\n"):
        ln = ln.strip()
        if not ln:
            continue
        a, eq, b = ln.replace("＝", "=").partition("=")
        if eq and a.strip() and b.strip():
            out.append((a.strip(), b.strip()))
        else:
            bad.append(ln)
    return out, bad


def out_path(path, root, dest):
    """保持子文件夹结构。"""
    r = path[len(root):].replace("\\", "/").lstrip("/")
    return dest.rstrip("\\/") + "/" + r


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

TITLE = "族文件批量处理"


def params(fm):
    return dict((p.Definition.Name, p) for p in fm.Parameters)


def add_shared(fd, defs, inst, group):
    fm, have, n = fd.FamilyManager, params(fd.FamilyManager), 0
    for d in defs:
        if d.Name not in have:
            fm.AddParameter(d, thl_group(group), inst)
            n += 1
    return n


def remove(fd, names):
    fm, n, why = fd.FamilyManager, 0, []
    for k in names:
        p = params(fm).get(k)
        if p is None:
            continue
        try:
            fm.RemoveParameter(p)
            n += 1
        except Exception as ex:
            why.append("%s 删不掉（%s）" % (k, rk_err(ex)))
    return n, why


def rename(fd, pairs):
    fm, n, why = fd.FamilyManager, 0, []
    for a, b in pairs:
        ps = params(fm)
        if a not in ps:
            continue
        if ps[a].IsShared:
            why.append("%s 是共享参数，不能直接改名" % a)
        elif b in ps:
            why.append("已经有 %s" % b)
        else:
            fm.RenameParameter(ps[a], b)
            n += 1
    return n, why


def shared_defs(app):
    f = app.OpenSharedParameterFile()
    if f is None:
        forms.alert("还没有指定共享参数文件。请先在「管理 → 共享参数」里选一个。", title=TITLE)
        return None
    ds = [(g.Name, d) for g in f.Groups for d in g.Definitions]
    r = rk_pick(ds, lambda t: "%s ｜ %s" % (t[0], t[1].Name), "勾选要加的共享参数", multi=True)
    return [d for _, d in r] if r else None


def template_params(app):
    """从样板族里抄普通参数的定义：(名字, 类型, 分组, 是否实例, 公式)。"""
    p = forms.pick_file(file_ext="rfa", title="选样板族（要抄它的参数）")
    if not p:
        return None
    fd = app.OpenDocumentFile(p)
    try:
        ps = [x for x in fd.FamilyManager.Parameters if not x.IsShared and thl_eid(x.Id) > 0]
        ps = rk_pick(sorted(ps, key=lambda x: natural_key(x.Definition.Name)), lambda x: "%s%s" % (x.Definition.Name, "（实例）" if x.IsInstance else ""), "勾选要抄的参数（共享参数请用「加共享参数」）", multi=True)
        out = []
        for x in ps or []:
            d = x.Definition
            new = hasattr(d, "GetDataType")
            out.append((d.Name, d.GetDataType() if new else d.ParameterType, d.GetGroupTypeId() if hasattr(d, "GetGroupTypeId") else d.ParameterGroup, x.IsInstance, x.Formula))
        return out
    finally:
        fd.Close(False)


def add_plain(fd, defs):
    fm, n, why = fd.FamilyManager, 0, []
    for name, typ, grp, inst, formula in defs:
        if name in params(fm):
            continue
        p = fm.AddParameter(name, grp, typ, inst)
        n += 1
        if formula:
            try:
                fm.SetFormula(p, formula)
            except Exception:
                why.append("%s 的公式没加上" % name)
    return n, why


def thumb(fd):
    """统一缩略图：东南向轴测、着色、精细，返回用作预览的三维视图编号；二维族没有三维视图时返回 None。"""
    vs = [v for v in DB.FilteredElementCollector(fd).OfClass(DB.View3D) if not v.IsTemplate and not v.IsPerspective]
    with RkTx(fd, "统一缩略图"):
        if vs:
            v = vs[0]
        else:
            vt = [t for t in DB.FilteredElementCollector(fd).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.ThreeDimensional]
            if not vt:
                return None
            v = DB.View3D.CreateIsometric(fd, vt[0].Id)
        if not v.IsLocked:
            f, u = DB.XYZ(-1, 1, -0.8).Normalize(), DB.XYZ.BasisZ
            u = (u - f.Multiply(u.DotProduct(f))).Normalize()
            v.SetOrientation(DB.ViewOrientation3D(f.Multiply(-30), u, f))
        v.DisplayStyle = DB.DisplayStyle.ShadingWithEdges
        v.DetailLevel = DB.ViewDetailLevel.Fine
    return v.Id


def do_folder():
    app = revit.uidoc.Application.Application
    root = forms.pick_folder(title="选放族的文件夹（包括子文件夹）")
    if not root:
        return
    files = rf_files(root, [".rfa"])
    if not files:
        forms.alert("这个文件夹里没有 .rfa 文件。", title=TITLE)
        return
    ways = ["加共享参数", "从样板族抄普通参数", "删除参数", "改参数名", "清除未使用项（可含 CAD）", "统一缩略图（轴测、着色）"]
    pick = forms.SelectFromList.show(ways, title="对 %d 个族做什么（可多选，按顺序执行）" % len(files), button_name="下一步", multiselect=True)
    if not pick:
        return
    job = {}
    if ways[0] in pick:
        job["add"] = shared_defs(app)
        if not job["add"]:
            return
        w = forms.CommandSwitchWindow.show(["实例参数", "类型参数"], message="加成哪种")
        if not w:
            return
        job["inst"] = w == "实例参数"
    if ways[1] in pick:
        job["plain"] = template_params(app)
        if not job["plain"]:
            return
    if ways[2] in pick or ways[3] in pick:
        r = rk_form(TITLE, "名字要和族里的完全一样；族里没有的自动跳过。", ([("rm", "要删除的参数（每行一个）", "memo", "")] if ways[2] in pick else []) + ([("rn", "改名（每行 旧名=新名）", "memo", "")] if ways[3] in pick else []), ok="下一步")
        if not r:
            return
        job["rm"] = [x.strip() for x in r.get("rm", "").replace("\r", "").split("\n") if x.strip()]
        job["rn"], wrong = parse_pairs(r.get("rn", ""))
        if wrong:
            forms.alert("这几行写法不对，应为「旧名=新名」：\n%s" % "\n".join(wrong), title=TITLE)
            return
    if ways[4] in pick:
        job["purge"] = True
        job["cad"] = rk_yes("族里的 CAD 底图也删掉吗？\n（直接用 CAD 当图形的族，删了会变空）", TITLE)
    dest = forms.pick_folder(title="处理好的族存到哪个文件夹（不能和原来的相同）")
    if not dest:
        return
    if (os.path.normcase(os.path.abspath(dest)) + os.sep).startswith(os.path.normcase(os.path.abspath(root)) + os.sep):
        forms.alert("保存位置不能在原文件夹里面，免得覆盖原来的族。", title=TITLE)
        return
    ok, notes = 0, []
    with forms.ProgressBar(title="正在处理 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(files):
            if pb.cancelled:
                notes.append("已取消，后面 %d 个没处理" % (len(files) - i))
                break
            pb.update_progress(i, len(files))
            name, fd = os.path.basename(p), None
            try:
                to = out_path(p, root, dest).replace("/", os.sep)
                if os.path.exists(to):
                    notes.append("%s：目标文件夹里已经有了，跳过" % name)
                    continue
                fd = app.OpenDocumentFile(p)
                why = []
                with RkTx(fd, TITLE):
                    if job.get("add"):
                        if fd.FamilyManager.CurrentType is None:
                            fd.FamilyManager.NewType("默认")
                        add_shared(fd, job["add"], job["inst"], "Data")
                    for k, fn in (("plain", add_plain), ("rm", remove), ("rn", rename)):
                        if job.get(k):
                            why += fn(fd, job[k])[1]
                if job.get("purge"):
                    rf_purge(fd)
                if job.get("cad"):
                    rf_drop_cad(fd)
                rf_save_as(fd, to, False, thumb(fd) if ways[5] in pick else None)
                ok += 1
                if why:
                    notes.append("%s：%s" % (name, "；".join(why)))
            except Exception as ex:
                notes.append("%s：%s" % (name, rk_err(ex)))
            finally:
                if fd is not None:
                    fd.Close(False)
    rk_report(TITLE, "处理好 %d 个族，存在：\n%s" % (ok, dest), notes, "原来的族没有改动。")

def do_export():
    """项目里的族按类别存成 rfa。"""
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行这一项。", title=TITLE)
        return
    by = {}
    for f in DB.FilteredElementCollector(doc).OfClass(DB.Family):
        if f.IsEditable and not f.IsInPlace:
            by.setdefault(f.FamilyCategory.Name if f.FamilyCategory is not None else "其他", []).append(f)
    pick = rk_pick(sorted(by), lambda c: "%s（%d）" % (c, len(by[c])), "勾选要导出的类别", "下一步", multi=True)
    dest = forms.pick_folder(title="存到哪个文件夹（按类别分子文件夹）") if pick else None
    if not dest:
        return
    jobs = [(c, f) for c in pick for f in sorted(by[c], key=lambda f: natural_key(rk_name(f)))]
    ok, notes = 0, []
    with forms.ProgressBar(title="正在导出 {value}/{max_value}…", cancellable=True) as pb:
        for i, (c, f) in enumerate(jobs):
            if pb.cancelled:
                notes.append("已取消，后面 %d 个没导出" % (len(jobs) - i))
                break
            pb.update_progress(i, len(jobs))
            to, fd = os.path.join(dest, rk_safe_file(c), rk_safe_file(rk_name(f)) + ".rfa"), None
            try:
                if os.path.exists(to):
                    notes.append("%s：已经有同名文件，跳过" % rk_name(f))
                    continue
                fd = doc.EditFamily(f)
                rf_save_as(fd, to, False)
                ok += 1
            except Exception as ex:
                notes.append("%s：%s" % (rk_name(f), rk_err(ex)))
            finally:
                if fd is not None:
                    fd.Close(False)
    rk_report(TITLE, "导出了 %d 个族，存在：\n%s" % (ok, dest), notes)


def main():
    rk_menu(TITLE, [("处理一个文件夹里的族（参数、清理）", do_folder), ("把项目里的族按类别导出成 rfa", do_export)])


if __name__ == "__main__":
    main()
