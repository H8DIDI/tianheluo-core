# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "常用族库\n一键载入"
__author__ = "tianheluo"
__doc__ = ("把公司或个人的族库文件夹登记一次，以后按关键字搜、勾选几个族一键载入当前项目；\n"
           "常用的加收藏，最近载入过的自动记住。已载入的族可选跳过或覆盖更新。\n"
           "也能把当前项目里的族一次另存到族库文件夹，攒自己的族库；还能生成带缩略图的族库目录网页，或把族的预览图统一重做成三维着色。载入可撤销。")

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


def _html(s):
    return ("%s" % s).replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace('"', "&quot;")


def catalog_html(title, rows):
    """族库目录网页（单文件，离线可看）。rows: [dict(name, folder, category, version, size, png64)]。"""
    cards = []
    for r in rows:
        img = '<img loading="lazy" src="data:image/png;base64,%s" alt="">' % r["png64"] if r.get("png64") else '<div class="no">没有预览图</div>'
        meta = " · ".join(x for x in (r.get("category"), r.get("version") and "Revit " + r["version"], r.get("size")) if x)
        key = _html(" ".join([r["name"], r.get("folder") or "", r.get("category") or ""]).lower())
        cards.append('<div class="c" data-k="%s" data-c="%s">%s<b>%s</b><i>%s</i><i>%s</i></div>' % (
            key, _html(r.get("category") or "其他"), img, _html(r["name"]), _html(meta), _html(r.get("folder") or "")))
    cats = sorted(set(r.get("category") or "其他" for r in rows))
    opts = "".join('<option>%s</option>' % _html(c) for c in cats)
    return ("""<!DOCTYPE html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>@T@</title><style>body{font:14px/1.5 "Microsoft YaHei UI",sans-serif;margin:0;background:#f4f5f7;color:#222}
header{position:sticky;top:0;background:#fff;padding:12px 20px;border-bottom:1px solid #ddd;display:flex;gap:12px;flex-wrap:wrap;align-items:center}
h1{font-size:17px;margin:0 12px 0 0}input,select{font:inherit;padding:6px 10px;border:1px solid #bbb;border-radius:6px}input{width:260px}
main{display:grid;grid-template-columns:repeat(auto-fill,minmax(170px,1fr));gap:12px;padding:16px 20px}
.c{background:#fff;border:1px solid #e2e2e2;border-radius:8px;padding:10px;overflow-wrap:anywhere}.c[hidden]{display:none}
.c img,.no{width:100%;height:130px;object-fit:contain;display:block;margin-bottom:6px}.no{line-height:130px;text-align:center;color:#888;background:#f7f7f7}
.c b{display:block;font-weight:600}.c i{display:block;font-style:normal;font-size:12px;color:#666}</style></head><body>
<header><h1>@T@</h1><input id="q" placeholder="搜族名、文件夹、类别"><select id="s"><option value="">全部类别</option>@O@</select><span id="n"></span></header>
<main>@C@</main><script>var q=document.getElementById("q"),s=document.getElementById("s"),n=document.getElementById("n"),a=[].slice.call(document.querySelectorAll(".c"));
function f(){var w=q.value.toLowerCase().split(/\\s+/).filter(Boolean),k=0;a.forEach(function(e){var ok=(!s.value||e.dataset.c===s.value)&&w.every(function(x){return e.dataset.k.indexOf(x)>=0});e.hidden=!ok;if(ok)k++});n.textContent=k+" 个族"}
q.oninput=s.onchange=f;f()</script></body></html>"""
            .replace("@T@", _html(title)).replace("@O@", opts).replace("@C@", "\n".join(cards)))


# @include _shared/rfa_preview.py


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import base64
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


def make_catalog(st):
    """读每个 .rfa 自带的预览图，生成一个目录网页。不打开族、不改文件。"""
    paths = all_library(st)
    if not paths:
        forms.alert("登记的族库文件夹里没有族。", title=TITLE)
        return
    out = forms.save_file(file_ext="html", default_name="族库目录.html", title=TITLE)
    if not out:
        return
    rows, bad, nopng = [], [], 0
    with forms.ProgressBar(title="正在读缩略图 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(paths):
            if pb.cancelled:
                return
            pb.update_progress(i, len(paths))
            root = ([r for r in st["roots"] if p.lower().startswith(r.lower())] or [os.path.dirname(p)])[0]
            rel = os.path.relpath(os.path.dirname(p), root)
            row = dict(name=os.path.splitext(os.path.basename(p))[0], folder="" if rel == "." else rel,
                       size="%d KB" % max(1, os.path.getsize(p) // 1024))
            try:
                with io.open(p, 'rb') as f:
                    info = rfa_preview(f.read())
                row.update(category=info["category"], version=info["version"])
                if info["png"]:
                    row["png64"] = base64.b64encode(info["png"]).decode("ascii")
                else:
                    nopng += 1
            except Exception as ex:
                bad.append("%s（%s）" % (row["name"], ex))
            rows.append(row)
    rows.sort(key=lambda r: ((r.get("folder") or "").lower(), r["name"].lower()))
    with io.open(out, 'w', encoding='utf-8') as f:
        f.write(catalog_html("族库目录", rows))
    msg = "已生成 %d 个族的目录：\n%s" % (len(rows), out)
    if nopng:
        msg += "\n其中 %d 个族没有预览图，可以用「统一重做族预览图」补上。" % nopng
    if bad:
        msg += "\n读不出 %d 个：\n%s" % (len(bad), "\n".join(bad[:10]))
    if forms.alert(msg + "\n\n现在用浏览器打开吗？", title=TITLE, yes=True, no=True, ok=False):
        try:
            System.Diagnostics.Process.Start(System.Diagnostics.ProcessStartInfo(out, UseShellExecute=True))
        except Exception:
            pass


def preview_view(fdoc):
    """在族里建一个干净的三维轴测视图做预览：着色、精细、不显示参照平面和尺寸。调用方负责事务。"""
    vt = [t for t in DB.FilteredElementCollector(fdoc).OfClass(DB.ViewFamilyType) if t.ViewFamily == DB.ViewFamily.ThreeDimensional]
    if not vt:
        raise Exception("这种族不能建三维视图（如注释、轮廓、详图族）")
    v = DB.View3D.CreateIsometric(fdoc, vt[0].Id)
    v.DisplayStyle = DB.DisplayStyle.ShadingWithEdges
    v.DetailLevel = DB.ViewDetailLevel.Fine
    v.Scale = 10
    try:
        v.AreAnnotationCategoriesHidden = True
    except Exception:
        pass
    return v


def redo_previews(doc, st):
    paths = pick_from(all_library(st), st["roots"], "勾选要重做预览图的族", button="下一步")
    if not paths:
        return
    out = forms.pick_folder(title="重做后另存到哪个文件夹（原文件不动，同名文件不覆盖）")
    if not out:
        return
    if not forms.alert("将逐个打开 %d 个族，用统一的三维着色视图做预览图，另存到：\n%s\n\n"
                       "另存的族是当前 Revit 版本，低版本 Revit 打不开。继续吗？" % (len(paths), out), title=TITLE, yes=True, no=True, ok=False):
        return
    app, done, bad = doc.Application, 0, []
    with forms.ProgressBar(title="正在重做预览图 {value}/{max_value}…", cancellable=True) as pb:
        for i, p in enumerate(paths):
            if pb.cancelled:
                bad.append("已取消，后面 %d 个没有处理" % (len(paths) - i))
                break
            pb.update_progress(i, len(paths))
            root = ([r for r in st["roots"] if p.lower().startswith(r.lower())] or [os.path.dirname(p)])[0]
            dst = os.path.join(out, os.path.relpath(p, root))
            fdoc = None
            try:
                if os.path.exists(dst):
                    raise Exception("目标位置已有同名文件")
                fdoc = app.OpenDocumentFile(p)
                with revit.Transaction("族预览图", doc=fdoc):
                    v = preview_view(fdoc)
                if not os.path.isdir(os.path.dirname(dst)):
                    os.makedirs(os.path.dirname(dst))
                so = DB.SaveAsOptions()
                so.PreviewViewId = v.Id
                so.OverwriteExistingFile = False
                fdoc.SaveAs(dst, so)
                done += 1
            except Exception as ex:
                bad.append("%s：%s" % (os.path.basename(p), ("%s" % ex).split("\n")[0][:140]))
            finally:
                if fdoc is not None:
                    fdoc.Close(False)
    msg = "重做了 %d 个族的预览图，另存在：\n%s" % (done, out)
    if bad:
        msg += "\n\n没成功 %d 个：\n%s" % (len(bad), "\n".join(bad[:15]))
    forms.alert(msg, title=TITLE)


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
                "把族库里的族加进收藏", "管理族库文件夹（%d）" % len(roots), "把项目里的族另存成族库",
                "生成带缩略图的族库目录（网页）", "统一重做族预览图（另存）", "关闭"]
        pick = forms.CommandSwitchWindow.show(opts, message="常用族库：登记一次族库文件夹，以后按关键字搜、勾选载入。")
        if not pick or pick == "关闭":
            return
        if pick.startswith("管理"):
            manage_roots(st)
            continue
        if pick.startswith("把项目"):
            collect_to_library(doc, st)
            return
        if not roots and pick[:2] in ("从族", "把族", "生成", "统一"):
            forms.alert("还没登记族库文件夹，先点「管理族库文件夹」添加一个。", title=TITLE)
            continue
        if pick.startswith("生成"):
            make_catalog(st)
            return
        if pick.startswith("统一"):
            redo_previews(doc, st)
            return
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
