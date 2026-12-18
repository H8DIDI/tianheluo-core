# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "常用族库\n一键载入"
__author__ = "tianheluo"
__doc__ = ("把公司或个人的族库文件夹登记一次，以后按关键字搜、勾选几个族一键载入当前项目；\n"
           "常用的加收藏，最近载入过的自动记住。已载入的族可选跳过或覆盖更新。\n"
           "也能把当前项目里的族一次另存到族库文件夹，攒自己的族库。载入可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re
import os as _os

_BACKUP = _re.compile(r"\.\d{4}\.rfa$", _re.I)
_BAD_CHARS = _re.compile(r'[\\/:*?"<>|]')


def is_family_file(name):
    """.rfa 才算族；「门.0001.rfa」这种 Revit 自动备份不算。"""
    n = (name or "").lower()
    return n.endswith(".rfa") and not _BACKUP.search(n)


def keyword_match(text, kw):
    """关键字用空格隔开，全部出现才算（不分大小写）；空关键字全匹配。"""
    low = (text or "").lower()
    return all(k in low for k in (kw or "").lower().split())


def label_of(path, root):
    """列表里显示「子文件夹 / 族名」。"""
    rel = _os.path.relpath(path, root) if root else _os.path.basename(path)
    rel = rel.replace("\\", "/")
    if rel.lower().endswith(".rfa"):
        rel = rel[:-4]
    parts = rel.split("/")
    return parts[-1] if len(parts) == 1 else " / ".join(parts[:-1]) + " / " + parts[-1]


def push_recent(recent, paths, cap=30):
    """最近载入：新的放最前、去重、最多 cap 个。"""
    out = []
    for p in list(paths) + list(recent or []):
        if p not in out:
            out.append(p)
    return out[:cap]


def safe_file_name(name):
    return _BAD_CHARS.sub("_", name or "").strip() or "未命名族"


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms, script
import System

TITLE = "常用族库"
MAX_LIST = 2000


def _store():
    return script.get_universal_data_file("family-lib", "json")


def load_state():
    d = {"roots": [], "favorites": [], "recent": [], "overwrite": "skip"}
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


def scan(root):
    out = []
    for dirpath, dirs, files in os.walk(root):
        dirs[:] = [x for x in dirs if not x.startswith(".") and x.lower() not in ("backup", "备份")]
        for fn in files:
            if is_family_file(fn):
                out.append(os.path.join(dirpath, fn))
    return out


class _LoadOpts(DB.IFamilyLoadOptions):
    def __init__(self, overwrite_values):
        self.ov = overwrite_values

    def OnFamilyFound(self, familyInUse, overwriteParameterValues):
        overwriteParameterValues.Value = self.ov
        return True

    def OnSharedFamilyFound(self, sharedFamily, familyInUse, source, overwriteParameterValues):
        source.Value = DB.FamilySource.Family
        overwriteParameterValues.Value = self.ov
        return True


def loaded_names(doc):
    return set(f.Name for f in DB.FilteredElementCollector(doc).OfClass(DB.Family))


def load_paths(doc, paths, mode):
    """mode: skip 已有同名族就跳过 / keep 覆盖族但保留项目里的参数值 / over 连参数值一起覆盖。返回 (载入, 跳过, 失败)。"""
    have = loaded_names(doc)
    ok, skipped, failed = [], [], []
    with revit.Transaction("载入常用族", doc=doc):
        for p in paths:
            name = os.path.splitext(os.path.basename(p))[0]
            if mode == "skip" and name in have:
                skipped.append(name)
                continue
            try:
                ref = clr.Reference[DB.Family]()
                if mode == "skip":
                    res = doc.LoadFamily(p, ref)
                else:
                    res = doc.LoadFamily(p, _LoadOpts(mode == "over"), ref)
                if res or name in have:
                    ok.append(name)
                else:
                    failed.append(name + "（版本更高或文件损坏）")
            except Exception as ex:
                failed.append("%s（%s）" % (name, ex))
    return ok, skipped, failed


def pick_from(paths, roots, title, button="载入"):
    if not paths:
        return None
    kw = forms.ask_for_string(default="", prompt="共 %d 个族。输入关键字筛选（空格分隔多个词，留空 = 全部）：" % len(paths), title=TITLE)
    if kw is None:
        return None

    def lab(p):
        for r in roots:
            if p.lower().startswith(r.lower()):
                return label_of(p, r)
        return label_of(p, None)
    items = sorted([(lab(p), p) for p in paths if keyword_match(lab(p), kw)])
    if not items:
        forms.alert("没有名字里含「%s」的族。" % kw, title=TITLE)
        return None
    if len(items) > MAX_LIST:
        forms.alert("匹配到 %d 个，只列前 %d 个，可以换个更具体的关键字。" % (len(items), MAX_LIST), title=TITLE)
        items = items[:MAX_LIST]
    labels = [a for a, _ in items]
    picked = forms.SelectFromList.show(labels, title=title, button_name=button, multiselect=True)
    if not picked:
        return None
    m = dict(items)
    return [m[x] for x in picked]


def ask_mode(st):
    opts = ["已经载入的同名族：跳过", "已经载入的同名族：覆盖族，保留项目里的参数值", "已经载入的同名族：覆盖族和参数值"]
    keys = ["skip", "keep", "over"]
    pick = forms.CommandSwitchWindow.show(opts, message="项目里已有同名族时怎么办？（上次：%s）" % opts[keys.index(st.get("overwrite", "skip"))])
    if not pick:
        return None
    return keys[opts.index(pick)]


def do_load(doc, st, paths):
    mode = ask_mode(st)
    if mode is None:
        return
    st["overwrite"] = mode
    ok, skipped, failed = load_paths(doc, paths, mode)
    st["recent"] = push_recent(st.get("recent"), [p for p in paths if os.path.splitext(os.path.basename(p))[0] in ok])
    save_state(st)
    msg = "载入 %d 个族。" % len(ok)
    if skipped:
        msg += "\n已有同名、跳过 %d 个：%s" % (len(skipped), "、".join(skipped[:10]) + ("…" if len(skipped) > 10 else ""))
    if failed:
        msg += "\n失败 %d 个：\n%s" % (len(failed), "\n".join(failed[:10]))
    msg += "\n\n整次载入可以 Ctrl+Z 撤销。"
    forms.alert(msg, title=TITLE)


def all_library(st):
    paths = []
    gone = []
    for r in st.get("roots", []):
        if os.path.isdir(r):
            paths.extend(scan(r))
        else:
            gone.append(r)
    if gone:
        forms.alert("下面这些族库文件夹找不到了（可能换了盘符或网络盘没连上）：\n" + "\n".join(gone), title=TITLE)
    return paths


def manage_roots(st):
    roots = st.get("roots", [])
    opts = ["添加族库文件夹"] + (["移除族库文件夹"] if roots else []) + ["返回"]
    pick = forms.CommandSwitchWindow.show(opts, message="已登记 %d 个族库文件夹：\n%s" % (len(roots), "\n".join(roots) or "（还没有）"))
    if pick == "添加族库文件夹":
        f = forms.pick_folder(title="选族库文件夹（会连子文件夹一起搜）")
        if f and f not in roots:
            roots.append(f)
    elif pick == "移除族库文件夹":
        rm = forms.SelectFromList.show(roots, title="勾选要移除的（只是不再登记，不删文件）", button_name="移除", multiselect=True)
        if rm:
            roots = [r for r in roots if r not in rm]
    st["roots"] = roots
    save_state(st)


def collect_to_library(doc, st):
    """把项目里可编辑的族另存到一个文件夹（按类别分子文件夹），已存在的同名文件跳过。"""
    target = forms.pick_folder(title="把项目里的族另存到哪个文件夹")
    if not target:
        return
    fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and not f.IsInPlace]
    by_cat = {}
    for f in fams:
        try:
            cat = f.FamilyCategory.Name if f.FamilyCategory is not None else "其他"
        except Exception:
            cat = "其他"
        by_cat.setdefault(cat, []).append(f)
    cats = forms.SelectFromList.show(["%s（%d）" % (c, len(v)) for c, v in sorted(by_cat.items())],
                                     title="要另存哪些类别的族", button_name="另存", multiselect=True)
    if not cats:
        return
    names = [c.rsplit("（", 1)[0] for c in cats]
    saved, skipped, failed = 0, 0, []
    opt = DB.SaveAsOptions()
    opt.OverwriteExistingFile = False
    with forms.ProgressBar(title="正在另存族…", cancellable=True) as pb:
        todo = [(c, f) for c in names for f in by_cat[c]]
        for k, (c, f) in enumerate(todo):
            if pb.cancelled:
                break
            pb.update_progress(k + 1, len(todo))
            folder = os.path.join(target, safe_file_name(c))
            path = os.path.join(folder, safe_file_name(f.Name) + ".rfa")
            if os.path.exists(path):
                skipped += 1
                continue
            fdoc = None
            try:
                if not os.path.isdir(folder):
                    os.makedirs(folder)
                fdoc = doc.EditFamily(f)
                fdoc.SaveAs(path, opt)
                saved += 1
            except Exception as ex:
                failed.append("%s（%s）" % (f.Name, ex))
            finally:
                if fdoc is not None:
                    try:
                        fdoc.Close(False)
                    except Exception:
                        pass
    if target not in st.get("roots", []):
        if forms.alert("另存了 %d 个族。要把这个文件夹登记成族库吗？" % saved, title=TITLE, yes=True, no=True):
            st.setdefault("roots", []).append(target)
            save_state(st)
    msg = "另存 %d 个，已有同名文件跳过 %d 个。" % (saved, skipped)
    if failed:
        msg += "\n失败 %d 个：\n%s" % (len(failed), "\n".join(failed[:10]))
    forms.alert(msg + "\n\n不改动当前项目。", title=TITLE)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行（族编辑器里也能载入族，但本插件按项目设计）。", title=TITLE)
        return
    st = load_state()
    while True:
        roots = st.get("roots", [])
        fav = [p for p in st.get("favorites", []) if os.path.exists(p)]
        rec = [p for p in st.get("recent", []) if os.path.exists(p)]
        opts = ["从族库搜索载入", "从收藏载入（%d）" % len(fav), "最近载入过的（%d）" % len(rec),
                "把族库里的族加进收藏", "管理族库文件夹（%d）" % len(roots), "把项目里的族另存成族库", "关闭"]
        pick = forms.CommandSwitchWindow.show(opts, message="常用族库：登记一次族库文件夹，以后按关键字搜、勾选载入。")
        if not pick or pick == "关闭":
            return
        if pick.startswith("管理"):
            manage_roots(st)
            continue
        if pick.startswith("把项目"):
            collect_to_library(doc, st)
            return
        if not roots and (pick.startswith("从族库") or pick.startswith("把族库")):
            forms.alert("还没登记族库文件夹，先点「管理族库文件夹」添加一个。", title=TITLE)
            continue
        if pick.startswith("从族库"):
            paths = pick_from(all_library(st), roots, "勾选要载入的族")
            if paths:
                do_load(doc, st, paths)
                return
        elif pick.startswith("从收藏"):
            paths = pick_from(fav, roots, "勾选要载入的收藏族")
            if paths:
                do_load(doc, st, paths)
                return
        elif pick.startswith("最近"):
            paths = pick_from(rec, roots, "勾选要再次载入的族")
            if paths:
                do_load(doc, st, paths)
                return
        elif pick.startswith("把族库"):
            paths = pick_from(all_library(st), roots, "勾选要收藏的族", button="收藏")
            if paths:
                st["favorites"] = push_recent(fav, paths, cap=500)
                save_state(st)
                forms.alert("收藏夹现在有 %d 个族。" % len(st["favorites"]), title=TITLE)


if __name__ == "__main__":
    main()
