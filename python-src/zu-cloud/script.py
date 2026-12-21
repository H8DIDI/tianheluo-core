# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "云族库\n搜索载入"
__author__ = "tianheluo"
__doc__ = ("在 Revit 里直接搜天河落族库 zu.tianheluo.com：按专业、关键字找族，勾选后下载并一键载入当前项目。\n"
           "只列出你这个 Revit 版本能打开的族（高版本族 Revit 无法降级）。项目里已有同名族可选跳过或覆盖。载入可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re

_BAD = _re.compile(r'[\\/:*?"<>|\r\n\t]')


def item_label(it):
    """族库条目 → 列表里的一行：「专业 ｜ 族名（类别 · 2020 版 · 3 个类型）#12」。末尾 #id 用来反查。"""
    bits = []
    if it.get("revit_category"):
        bits.append(it["revit_category"])
    if it.get("revit_version"):
        bits.append("%s 版" % it["revit_version"])
    if it.get("type_count"):
        bits.append("%d 个类型" % it["type_count"])
    tail = "（%s）" % " · ".join(bits) if bits else ""
    return "%s ｜ %s%s #%d" % (it.get("discipline") or "其他", it.get("name") or "", tail, it.get("id", 0))


def label_id(label):
    m = _re.search(r"#(\d+)$", label or "")
    return int(m.group(1)) if m else None


def safe_filename(name):
    return _BAD.sub("_", name or "").strip(" .") or "family"


# ============================================================
# Revit
# ============================================================
import os
import tempfile
import clr
from pyrevit import revit, DB, forms
import System

# @include _shared/compat.py
# @include _shared/zu_client.py

TITLE = "云族库"


class _LoadOpts(DB.IFamilyLoadOptions):
    def __init__(self, overwrite):
        self.overwrite = overwrite

    def OnFamilyFound(self, familyInUse, overwriteParameterValues):
        overwriteParameterValues.Value = False
        return self.overwrite

    def OnSharedFamilyFound(self, sharedFamily, familyInUse, source, overwriteParameterValues):
        source.Value = DB.FamilySource.Family
        overwriteParameterValues.Value = False
        return self.overwrite


def main():
    doc = revit.doc
    ver = doc.Application.VersionNumber
    try:
        cats = zu_get_json("/api/categories")
    except Exception as ex:
        forms.alert("连不上族库 %s：\n%s" % (ZU_BASE, ex), title=TITLE)
        return
    counts = cats.get("counts", {})
    discs = ["全部专业（%d）" % cats.get("total", 0)] + ["%s（%d）" % (d, counts.get(d, 0))
                                                     for d in cats.get("disciplines", []) if counts.get(d) and d != "源模型"]
    d = forms.SelectFromList.show(discs, title="选专业", button_name="下一步")
    if not d:
        return
    disc = "" if d.startswith("全部专业") else d.rsplit("（", 1)[0]
    kw = forms.ask_for_string(default="", prompt="关键字（族名、类别、参数都能搜；空格分隔多个；留空列出全部）", title=TITLE)
    if kw is None:
        return
    try:
        res = zu_get_json("/api/families?" + zu_query({"q": kw.strip(), "disc": disc, "maxver": ver,
                                                         "kind": "family", "sort": "hot", "size": 200}))
    except Exception as ex:
        forms.alert("查询失败：%s" % ex, title=TITLE)
        return
    items = res.get("items", [])
    if not items:
        forms.alert("没找到 Revit %s 能打开的族。换个关键字试试，或去 %s 看看。" % (ver, ZU_BASE), title=TITLE)
        return
    by_label = {item_label(it): it for it in items}
    more = "，只列出下载最多的 200 个，可换更具体的关键字" if res.get("total", 0) > len(items) else ""
    picked = forms.SelectFromList.show(sorted(by_label), title="勾选要载入的族（找到 %d 个%s）" % (res.get("total", 0), more),
                                       button_name="下载并载入", multiselect=True)
    if not picked:
        return
    mode = forms.CommandSwitchWindow.show(["跳过已有的同名族", "覆盖更新（保留项目里的参数值）"],
                                          message="项目里已经有同名族时怎么办？")
    if not mode:
        return
    overwrite = mode.startswith("覆盖")
    tmpdir = tempfile.mkdtemp(prefix="thl_zu_dl_")
    files, fail = [], []
    with forms.ProgressBar(title="正在下载 {value}/{max_value} …", cancellable=True) as pb:
        for k, lab in enumerate(picked):
            if pb.cancelled:
                break
            pb.update_progress(k, len(picked))
            it = by_label[lab]
            local = os.path.join(tmpdir, safe_filename(it.get("name")) + ".rfa")
            try:
                zu_download(it["download"], local)
                files.append((it, local))
            except Exception as ex:
                fail.append("%s（下载失败：%s）" % (it.get("name"), ex))
    loaded, skipped = 0, 0
    if files:
        t = DB.Transaction(doc, "云族库载入族")
        t.Start()
        try:
            for it, local in files:
                try:
                    ref = clr.Reference[DB.Family]()
                    ok = doc.LoadFamily(local, _LoadOpts(overwrite), ref)
                    if isinstance(ok, tuple):
                        ok = ok[0]
                    if ok:
                        loaded += 1
                    else:
                        skipped += 1
                except Exception as ex:
                    fail.append("%s（%s）" % (it.get("name"), ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
    for _it, local in files:
        try:
            os.remove(local)
        except Exception:
            pass
    msg = "载入 %d 个，已有同名族跳过 %d 个，失败 %d 个。" % (loaded, skipped, len(fail))
    if fail:
        msg += "\n\n" + "\n".join(fail[:20])
    msg += "\n\n载入在一次操作里完成，Ctrl+Z 可整体撤销。"
    forms.alert(msg, title=TITLE)


if __name__ == "__main__":
    main()
