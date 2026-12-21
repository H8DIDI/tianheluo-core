# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "项目族\n一键上传"
__author__ = "didi"
__doc__ = ("把当前项目里的族、或一个文件夹里的 .rfa，勾选后批量上传到天河落族库 zu.tianheluo.com 公开分享。\n"
           "族库会自动读出族的 Revit 版本、族类别、各类型参数和预览图，并按专业自动分类（管理员可在后台再调整）。\n"
           "同一个文件传过的自动跳过；内建族无法导出，自动跳过。不读取、不上传项目里的其他数据。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re
import os as _os

_BACKUP = _re.compile(r"\.\d{4}\.rfa$", _re.I)
_BAD = _re.compile(r'[\\/:*?"<>|\r\n\t]')
UPLOAD_EXTS = (".rfa",)


def is_family_file(name):
    """.rfa 才算族；Revit 自动备份「门.0001.rfa」不算。"""
    n = (name or "").lower()
    return n.endswith(UPLOAD_EXTS) and not _BACKUP.search(n)


def safe_filename(name):
    return _BAD.sub("_", name or "").strip(" .") or "family"


def family_label(cat, name):
    """列表里显示「类别 ｜ 族名」，按类别排在一起。"""
    return "%s ｜ %s" % (cat or "其他", name)


def folder_label(path, root):
    rel = _os.path.relpath(path, root).replace("\\", "/")
    return rel[:-4] if rel.lower().endswith(".rfa") else rel


def summary_text(new, dup, fail, cancelled=False, base="https://zu.tianheluo.com"):
    lines = ["新上传 %d 个，族库里已有（跳过）%d 个，失败 %d 个。" % (new, dup, len(fail))]
    if cancelled:
        lines.append("（中途取消，后面的没有上传）")
    if fail:
        lines.append("")
        lines.append("失败清单：")
        lines.extend(fail[:20])
        if len(fail) > 20:
            lines.append("……另外 %d 个" % (len(fail) - 20))
    lines.append("")
    lines.append("到 %s 搜索下载；在 Revit 里可用插件「云族库搜索载入」直接载入。" % base)
    return "\n".join(lines)


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import tempfile
import clr
from pyrevit import revit, DB, forms, script
import System

# @include _shared/compat.py
# @include _shared/zu_client.py

TITLE = "项目族一键上传"
MAX_LIST = 3000


def _cfg_path():
    return script.get_universal_data_file("project-family-upload", "json")


def load_cfg():
    d = {"author": "", "last_dir": ""}
    try:
        with io.open(_cfg_path(), "r", encoding="utf-8") as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def save_cfg(d):
    try:
        with io.open(_cfg_path(), "w", encoding="utf-8") as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def preview_png(fam):
    """族的第一个类型的预览图 → PNG（.NET byte[]），取不到返回 None（族库会自己从文件里读）。"""
    try:
        for asm in ("System.Drawing", "System.Drawing.Common"):
            try:
                clr.AddReference(asm)
            except Exception:
                pass
        import System.Drawing as SD
        import System.Drawing.Imaging as SDI
        ids = list(fam.GetFamilySymbolIds())
        if not ids:
            return None
        sym = fam.Document.GetElement(ids[0])
        bmp = sym.GetPreviewImage(SD.Size(320, 240))
        if bmp is None:
            return None
        ms = System.IO.MemoryStream()
        bmp.Save(ms, SDI.ImageFormat.Png)
        return ms.ToArray()
    except Exception:
        return None


def pick_project_families(doc):
    fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and not f.IsInPlace]
    if not fams:
        forms.alert("项目里没有可以导出的可载入族（内建族无法导出）。", title=TITLE)
        return None
    items = {}
    for f in fams:
        try:
            cat = f.FamilyCategory.Name if f.FamilyCategory is not None else "其他"
        except Exception:
            cat = "其他"
        items[family_label(cat, f.Name)] = (f, cat)
    labels = sorted(items)
    picked = forms.SelectFromList.show(labels, title="勾选要上传的族（共 %d 个，可搜索）" % len(labels),
                                       button_name="下一步", multiselect=True)
    if not picked:
        return None
    return [items[x] for x in picked]


def pick_folder_files(cfg):
    root = forms.pick_folder(title="选择族文件夹（含子文件夹里的 .rfa）")
    if not root:
        return None, None
    cfg["last_dir"] = root
    paths = []
    for dp, _dn, fns in os.walk(root):
        for n in fns:
            if is_family_file(n):
                paths.append(os.path.join(dp, n))
                if len(paths) >= MAX_LIST:
                    break
    if not paths:
        forms.alert("这个文件夹里没有 .rfa 族文件。", title=TITLE)
        return None, None
    labels = {folder_label(p, root): p for p in paths}
    keys = sorted(labels)
    picked = forms.SelectFromList.show(keys, title="勾选要上传的族（共 %d 个%s）" % (len(keys), "，只列前 %d 个" % MAX_LIST if len(paths) >= MAX_LIST else ""),
                                       button_name="下一步", multiselect=True)
    if not picked:
        return None, None
    return [labels[k] for k in picked], root


def main():
    doc = revit.doc
    cfg = load_cfg()
    ver = doc.Application.VersionNumber
    opts = ["当前项目里的族", "文件夹里的 .rfa 族文件"]
    if doc.IsFamilyDocument:
        opts = ["文件夹里的 .rfa 族文件"]
    src = forms.CommandSwitchWindow.show(opts, message="上传到天河落族库（公开分享）。从哪里选族？")
    if not src:
        return
    project_items, folder_items = None, None
    if src == "当前项目里的族":
        project_items = pick_project_families(doc)
        if not project_items:
            return
        n = len(project_items)
    else:
        folder_items, _root = pick_folder_files(cfg)
        if not folder_items:
            return
        n = len(folder_items)
    author = forms.ask_for_string(default=cfg.get("author", ""), prompt="署名（显示在族库里，可留空匿名）", title=TITLE)
    if author is None:
        return
    cfg["author"] = author.strip()[:40]
    save_cfg(cfg)
    note = ""
    if project_items:
        note = ("\n\n版本提示：从项目导出的族会存成 Revit %s 版，%s 以前的 Revit 打不开（Revit 只能升级不能降级）。"
                "想让更多人能用，可以在低版本 Revit 里上传。" % (ver, ver))
    if not forms.alert("将上传 %d 个族到 zu.tianheluo.com，所有人都能下载。\n含公司保密内容的族请不要上传。%s" % (n, note),
                       title=TITLE, yes=True, no=True):
        return
    new, dup, fail = 0, 0, []
    cancelled = False
    tmpdir = tempfile.mkdtemp(prefix="thl_zu_")
    base_fields = {"author": cfg["author"]}
    with forms.ProgressBar(title="正在上传 {value}/{max_value} …", cancellable=True) as pb:
        for k in range(n):
            if pb.cancelled:
                cancelled = True
                break
            pb.update_progress(k, n)
            fdoc = None
            try:
                if project_items:
                    fam, cat = project_items[k]
                    name = fam.Name
                    path = os.path.join(tmpdir, safe_filename(name) + ".rfa")
                    fdoc = doc.EditFamily(fam)
                    so = DB.SaveAsOptions()
                    so.OverwriteExistingFile = True
                    fdoc.SaveAs(path, so)
                    fdoc.Close(False)
                    fdoc = None
                    fields = dict(base_fields)
                    fields["meta"] = json.dumps({"revit_category": cat, "revit_version": ver,
                                                 "plugin": "project-family-upload"}, ensure_ascii=False)
                    fields["description"] = "从 Revit %s 项目导出" % ver
                    ok, res = zu_upload(path, os.path.basename(path), fields, preview_png(fam))
                    try:
                        os.remove(path)
                    except Exception:
                        pass
                else:
                    path = folder_items[k]
                    name = os.path.splitext(os.path.basename(path))[0]
                    fields = dict(base_fields)
                    fields["meta"] = json.dumps({"plugin": "project-family-upload"}, ensure_ascii=False)
                    ok, res = zu_upload(path, os.path.basename(path), fields)
                if ok:
                    if res.get("new"):
                        new += 1
                    else:
                        dup += 1
                else:
                    fail.append("%s（%s）" % (name, res))
                    if "频繁" in ("%s" % res):
                        cancelled = True
                        break
            except Exception as ex:
                fail.append("%s（%s）" % (locals().get("name", "?"), ex))
            finally:
                if fdoc is not None:
                    try:
                        fdoc.Close(False)
                    except Exception:
                        pass
        pb.update_progress(n, n)
    forms.alert(summary_text(new, dup, fail, cancelled, ZU_BASE), title=TITLE)


if __name__ == "__main__":
    main()
