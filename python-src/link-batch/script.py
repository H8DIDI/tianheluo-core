# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "链接批量\n载入管理"
__author__ = "tianheluo"
__doc__ = ("一次链接很多个 Revit 模型，已有的链接也能批量重载、卸载、换文件夹。\n"
           "载入：选文件夹或多选文件，统一定位方式（原点 / 共享坐标 / 项目基点），已经链接过的自动跳过，可顺手锁定。\n"
           "换路径：把整批链接指到新文件夹里的同名文件，先列出每个能不能找到再执行。也能重载 CAD 链接。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

_BACKUP = _re.compile(r"\.\d{4}\.rvt$", _re.I)


def is_model_file(name):
    """.rvt 才算；「模型.0001.rvt」这种自动备份不算。"""
    n = (name or "").lower()
    return n.endswith(".rvt") and not _BACKUP.search(n)


def base_name(path):
    return _re.split(r"[\\/]+", path or "")[-1]


def norm(path):
    return _re.sub(r"[\\/]+", "\\\\", (path or "").strip()).rstrip("\\").lower()


def plan_new(paths, linked, host):
    """要新链接的文件 → [(路径, 动作, 说明)]。linked: 已链接的路径或文件名；host: 当前模型路径。
    同一路径已链接、或同名文件已链接都跳过（Revit 不允许两个同名链接）；当前模型自己不能链接自己。"""
    have = set(base_name(p).lower() for p in linked)
    out, seen = [], set()
    for p in paths:
        b = base_name(p).lower()
        if not is_model_file(b):
            out.append((p, "skip", "不是模型文件或是自动备份"))
        elif host and (norm(p) == norm(host)):
            out.append((p, "skip", "就是当前模型自己"))
        elif b in have:
            out.append((p, "skip", "已经链接过同名文件"))
        elif b in seen:
            out.append((p, "skip", "这次选的文件里有重名，只链接第一个"))
        else:
            seen.add(b)
            out.append((p, "link", "新链接"))
    return out


def plan_repath(links, found):
    """links: [(键, 当前路径)]；found: 新文件夹里扫到的全部路径。按文件名配对。
    返回 [(键, 旧路径, 新路径或空, 说明)]；新文件夹里有多个同名的不自动选。"""
    by = {}
    for p in found:
        by.setdefault(base_name(p).lower(), []).append(p)
    out = []
    for k, old in links:
        hit = by.get(base_name(old).lower(), [])
        if not hit:
            out.append((k, old, "", "新文件夹里没有同名文件"))
        elif len(hit) > 1:
            out.append((k, old, "", "新文件夹里有 %d 个同名文件，请单独处理" % len(hit)))
        elif norm(hit[0]) == norm(old):
            out.append((k, old, "", "路径没变"))
        else:
            out.append((k, old, hit[0], "换到新文件夹"))
    return out


# ============================================================
# Revit
# ============================================================
import os
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms
import System
from Autodesk.Revit import Exceptions as DB_EXC
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py

TITLE = "链接批量载入管理"
PLACE = ["原点到原点（各专业用同一个原点）", "共享坐标（模型之间已发布/获取过坐标）", "项目基点到项目基点"]


def eid_name(e):
    return DB.Element.Name.GetValue(e)


def link_types(doc):
    """顶层 Revit 链接（嵌套链接不能单独管理）→ [dict(t, path, loaded, status)]。"""
    out = []
    for t in DB.FilteredElementCollector(doc).OfClass(DB.RevitLinkType):
        try:
            if t.IsNestedLink:
                continue
        except Exception:
            pass
        path = ""
        try:
            ref = DB.ExternalFileUtils.GetExternalFileReference(doc, t.Id)
            path = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(ref.GetAbsolutePath())
        except Exception:
            path = eid_name(t)      # 云模型等外部资源没有文件路径
        loaded = DB.RevitLinkType.IsLoaded(doc, t.Id)
        out.append(dict(t=t, path=path, loaded=loaded, name=eid_name(t)))
    out.sort(key=lambda d: natural_key(d['name']))
    return out


def pick_files():
    d = WF.OpenFileDialog()
    d.Title = "选要链接的 Revit 模型（可多选）"
    d.Filter = "Revit 模型 (*.rvt)|*.rvt"
    d.Multiselect = True
    if d.ShowDialog() != WF.DialogResult.OK:
        return None
    return [f for f in d.FileNames]


def scan(folder):
    out = []
    for dp, dirs, files in os.walk(folder):
        # 「xxx_backup」是中心文件的备份数据，「Revit_temp」是临时文件
        dirs[:] = [x for x in dirs if not x.lower().endswith("_backup") and x.lower() != "revit_temp"]
        for fn in files:
            if is_model_file(fn):
                out.append(os.path.join(dp, fn))
    out.sort(key=natural_key)
    return out


def err_text(ex):
    return ("%s" % ex).split("\n")[0][:160]


def load_ok(res):
    return DB.LinkLoadResult.IsCodeSuccess(res.LoadResult)


def report(done, bad, verb, extra=""):
    msg = "%s %d 个。" % (verb, len(done))
    if bad:
        msg += "\n没成功 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
        if len(bad) > 15:
            msg += "\n……"
    forms.alert(msg + extra, title=TITLE)


def do_new(doc):
    how = forms.CommandSwitchWindow.show(["多选文件", "选一个文件夹（连子文件夹一起找）"], message="要链接的模型在哪？")
    if not how:
        return
    if how == "多选文件":
        paths = pick_files()
    else:
        folder = forms.pick_folder(title="选放模型的文件夹")
        paths = scan(folder) if folder else None
        if folder and not paths:
            forms.alert("这个文件夹里没有 .rvt 文件。", title=TITLE)
            return
    if not paths:
        return
    linked = []
    for d in link_types(doc):
        linked += [d['path'], d['name']]
    plan = plan_new(paths, linked, doc.PathName)
    can = [p for p, a, _ in plan if a == "link"]
    skipped = [(p, w) for p, a, w in plan if a != "link"]
    if not can:
        forms.alert("没有可以新链接的文件：\n" + "\n".join("%s：%s" % (base_name(p), w) for p, w in skipped[:15]), title=TITLE)
        return
    if how != "多选文件":
        pick = forms.SelectFromList.show(can, title="勾选要链接的模型（已链接过的不在列表里）", button_name="下一步", multiselect=True)
        if not pick:
            return
        can = pick
    place = forms.CommandSwitchWindow.show(PLACE, message="这 %d 个模型统一用哪种定位？" % len(can))
    if not place:
        return
    placement = [DB.ImportPlacement.Origin, DB.ImportPlacement.Shared, DB.ImportPlacement.Site][PLACE.index(place)]
    kinds = ["相对路径（项目文件夹整体搬走也不断链）", "绝对路径"]
    kind = forms.CommandSwitchWindow.show(kinds, message="链接路径怎么存？")
    if not kind:
        return
    relative = kind == kinds[0]
    if relative and not doc.PathName:
        forms.alert("当前模型还没保存过，没法用相对路径，这次改用绝对路径。", title=TITLE)
        relative = False
    pin = forms.alert("链接好以后要锁定位置（防止误拖动）吗？", title=TITLE, yes=True, no=True, ok=False)
    rows = [[base_name(p), "链接", os.path.dirname(p)] for p in can] + [[base_name(p), "跳过", w] for p, w in skipped]
    if not ui_preview(TITLE, "将链接 %d 个模型，定位：%s。\n大模型每个可能要几十秒，中途可以取消，已经链接好的会保留。" % (len(can), place),
                      [("文件", 300), ("动作", 60), ("位置 / 原因", 440)], rows, ok_text="开始链接"):
        return
    done, bad, moved = [], [], []
    with forms.ProgressBar(title="正在链接 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(can):
            if pb.cancelled:
                bad.append("已取消，后面 %d 个没有链接" % (len(can) - i))
                break
            pb.update_progress(i, len(can))
            t = DB.Transaction(doc, "链接 " + base_name(p))
            t.Start()
            try:
                mp = DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p)
                res = DB.RevitLinkType.Create(doc, mp, DB.RevitLinkOptions(relative))
                if not load_ok(res):
                    raise Exception("Revit 返回 %s" % res.LoadResult)
                try:
                    inst = DB.RevitLinkInstance.Create(doc, res.ElementId, placement)
                except Exception:
                    if placement != DB.ImportPlacement.Shared:
                        raise
                    # 没有共用的共享坐标时 Revit 会拒绝，改按原点放并告诉用户
                    inst = DB.RevitLinkInstance.Create(doc, res.ElementId, DB.ImportPlacement.Origin)
                    moved.append(base_name(p))
                if pin:
                    inst.Pinned = True
                if t.Commit() != DB.TransactionStatus.Committed:
                    raise Exception("Revit 没有接受这个链接")
                done.append(p)
            except Exception as ex:
                if t.HasStarted() and not t.HasEnded():
                    t.RollBack()
                bad.append("%s：%s" % (base_name(p), err_text(ex)))
    extra = ""
    if moved:
        extra = "\n\n下面这些和当前模型没有共用的共享坐标，已改按「原点到原点」放，请核对位置：\n" + "\n".join(moved[:15])
    report(done, bad, "已链接", extra + "\n\n每个链接是一步，可以用 Ctrl+Z 逐个撤销。")


def choose_links(items, title, button):
    labels, m = [], {}
    for d in items:
        s = "%s  · %s" % (d['name'], "已载入" if d['loaded'] else "未载入")
        while s in m:
            s += " "
        labels.append(s)
        m[s] = d
    pick = forms.SelectFromList.show(labels, title=title, button_name=button, multiselect=True)
    return [m[x] for x in pick] if pick else None


WARN = "\n\n注意：Revit 规定重载、卸载、换路径不能撤销，做完后之前的撤销记录也会清空。继续吗？"


def run_each(items, fn, verb):
    done, bad = [], []
    with forms.ProgressBar(title="正在处理 {value}/{max_value}…", cancellable=True) as pb:
        for i, d in enumerate(items):
            if pb.cancelled:
                bad.append("已取消，后面 %d 个没有处理" % (len(items) - i))
                break
            pb.update_progress(i, len(items))
            try:
                res = fn(d)
                if res is not None and not load_ok(res):
                    raise Exception("Revit 返回 %s" % res.LoadResult)
                done.append(d['name'])
            except Exception as ex:
                bad.append("%s：%s" % (d['name'], err_text(ex)))
    report(done, bad, verb)


def do_reload(doc):
    items = choose_links(link_types(doc), "勾选要重载的链接（未载入的会重新载入）", "重载")
    if items and forms.alert("将重载 %d 个链接。" % len(items) + WARN, title=TITLE, yes=True, no=True, ok=False):
        run_each(items, lambda d: d['t'].Reload(), "已重载")


def do_unload(doc):
    have = [d for d in link_types(doc) if d['loaded']]
    if not have:
        forms.alert("没有已载入的链接。", title=TITLE)
        return
    items = choose_links(have, "勾选要卸载的链接（只是卸载，不会删除）", "卸载")
    if items and forms.alert("将卸载 %d 个链接（链接还在，随时可以重载）。" % len(items) + WARN, title=TITLE, yes=True, no=True, ok=False):
        run_each(items, lambda d: d['t'].Unload(None), "已卸载")


def do_repath(doc):
    items = choose_links(link_types(doc), "勾选要换路径的链接", "下一步")
    if not items:
        return
    folder = forms.pick_folder(title="新文件在哪个文件夹（连子文件夹一起按文件名找）")
    if not folder:
        return
    plan = plan_repath([(i, d['path']) for i, d in enumerate(items)], scan(folder))
    todo = [(items[k], new) for k, old, new, w in plan if new]
    rows = [[items[k]['name'], "换路径" if new else "不动", new or w, old] for k, old, new, w in plan]
    if not todo:
        forms.alert("没有能换的链接：\n" + "\n".join("%s：%s" % (r[0], r[2]) for r in rows[:15]), title=TITLE)
        return
    if not ui_preview(TITLE, "将把 %d 个链接指到新文件，位置和图形设置保留。\nRevit 规定换路径不能撤销，之前的撤销记录也会清空。" % len(todo),
                      [("链接", 200), ("动作", 60), ("新文件 / 原因", 300), ("原路径", 260)], rows, ok_text="换路径"):
        return
    for d, new in todo:
        d['new'] = new

    def go(d):
        mp = DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(d['new'])
        return d['t'].LoadFrom(mp, None)
    run_each([d for d, _ in todo], go, "已换路径")


def do_cad(doc):
    items = []
    for t in DB.FilteredElementCollector(doc).OfClass(DB.CADLinkType):
        if t.IsExternalFileReference():
            loaded = False
            try:
                loaded = t.GetExternalFileReference().GetLinkedFileStatus() == DB.LinkedFileStatus.Loaded
            except Exception:
                pass
            items.append(dict(t=t, name=eid_name(t), loaded=loaded))
    if not items:
        forms.alert("模型里没有链接的 CAD（导入的 CAD 不能重载）。", title=TITLE)
        return
    items.sort(key=lambda d: natural_key(d['name']))
    pick = choose_links(items, "勾选要重载的 CAD 链接", "重载")
    if not pick or not forms.alert("将重载 %d 个 CAD 链接。" % len(pick), title=TITLE, yes=True, no=True, ok=False):
        return

    def go(d):
        try:
            with revit.Transaction("重载 CAD 链接", doc=doc):
                return d['t'].Reload()
        except DB_EXC.InvalidOperationException:
            return d['t'].Reload()      # 有的版本要求在事务外重载
    run_each(pick, go, "已重载")


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    n = len(link_types(doc))
    acts = [("批量链接新的 Revit 模型", do_new)]
    if n:
        acts += [("批量重载已有链接（%d 个）" % n, do_reload), ("批量卸载链接", do_unload), ("批量换路径（指到新文件夹）", do_repath)]
    acts.append(("批量重载 CAD 链接", do_cad))
    pick = forms.CommandSwitchWindow.show([a for a, _ in acts], message="链接批量载入管理")
    if pick:
        dict(acts)[pick](doc)


if __name__ == "__main__":
    main()
