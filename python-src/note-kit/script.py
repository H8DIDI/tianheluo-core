# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "常用说明\n与参数文字"
__author__ = "tianheluo"
__doc__ = ("把常用的设计说明存成说明库，点一下位置就放到图上；库文件可放共享盘大家一起用。\n"
           "参数文字：写「管径 {直径}」这样的模板，放在构件旁边就显示它的真实参数。\n"
           "模型改了以后点「更新」，全项目的参数文字一次刷新。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def fields(tpl):
    return _re.findall(r"\{([^{}]+)\}", tpl)


def fill(tpl, look):
    """look(名字) → 文字，没有返回 None；取不到的显示成「？」。"""
    return _re.sub(r"\{([^{}]+)\}", lambda m: (lambda v: "？" if v is None else v)(look(m.group(1))), tpl)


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
# @include _shared/rv_store.py
import io
import json
from Autodesk.Revit.UI.Selection import ObjectType
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "常用说明与参数文字"
GUID = "6b0f1c62-6a0f-4a55-9a53-0d1a6c0f7e21"
SCHEMA = "THL_NoteKit"


def lib_path():
    p = rk_load("note-kit", {}).get("lib")
    return p or os.path.join(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments), "天河落 说明库.json")


def lib_load():
    p = lib_path()
    if not os.path.exists(p):
        return []
    with io.open(p, "r", encoding="utf-8") as f:
        return json.load(f)


def lib_save(items):
    with io.open(lib_path(), "w", encoding="utf-8") as f:
        f.write(json.dumps(items, ensure_ascii=False, indent=1))


def tidy(t):
    return t.replace("\r\n", "\n").replace("\r", "\n").strip("\n")


def text_type(doc):
    ts = sorted(DB.FilteredElementCollector(doc).OfClass(DB.TextNoteType), key=lambda t: natural_key(rk_name(t)))
    last = rk_load("note-kit", {}).get("typ")
    ts.sort(key=lambda t: rk_name(t) != last)
    t = rk_pick(ts, rk_name, "文字样式")
    if t is not None:
        s = rk_load("note-kit", {})
        s["typ"] = rk_name(t)
        rk_save("note-kit", s)
    return t


def can_text(view):
    if isinstance(view, DB.View3D) or isinstance(view, DB.ViewSchedule):
        forms.alert("三维视图和明细表里不能放文字，请换到平面、剖面、图纸或绘图视图。", title=TITLE)
        return False
    return True


def ensure_plane(doc, view):
    """剖面、立面里点取位置要先有工作平面。"""
    if view.SketchPlane is None and not isinstance(view, DB.ViewSheet) and view.ViewType not in (DB.ViewType.DraftingView, DB.ViewType.Legend):
        with RkTx(doc, "设置工作平面"):
            view.SketchPlane = DB.SketchPlane.Create(doc, DB.Plane.CreateByNormalAndOrigin(view.ViewDirection, view.Origin))


def do_place():
    doc, uidoc = revit.doc, revit.uidoc
    items = lib_load()
    if not items:
        forms.alert("说明库还是空的。先在图上选中写好的文字，再运行本插件选「把选中的文字存进说明库」。\n库文件：%s" % lib_path(), title=TITLE)
        return
    if not can_text(doc.ActiveView):
        return
    act, pick = rk_table(TITLE, "双击一条，然后在图上点位置。", [("分类", 110), ("名称", 180), ("内容", 560)], [([x.get("cat", ""), x["name"], x["text"].replace("\n", " ⏎ ")], x) for x in items], ["放到图上"])
    if not act or not pick:
        return
    t = text_type(doc)
    if t is None:
        return
    ensure_plane(doc, doc.ActiveView)
    n = 0
    for x in pick:
        try:
            p = uidoc.Selection.PickPoint("点「%s」左上角的位置（Esc 结束）" % x["name"])
        except OperationCanceledException:
            break
        with RkTx(doc, "放说明"):
            DB.TextNote.Create(doc, doc.ActiveView.Id, p, x["text"].replace("\n", "\r"), t.Id)
        n += 1


def do_store():
    doc, uidoc = revit.doc, revit.uidoc
    sel = [e for e in rk_sel(uidoc) if isinstance(e, DB.TextNote)]
    if not sel:
        forms.alert("请先在图上选中要存的文字注释。", title=TITLE)
        return
    items = lib_load()
    cats = sorted(set(x.get("cat", "") for x in items if x.get("cat")))
    k = 0
    for e in sel:
        t = tidy(e.Text)
        r = rk_form(TITLE, t[:120].replace("\n", " ⏎ "), [("name", "名称", "text", t.split("\n")[0][:20]), ("cat", "分类", "edit", cats[0] if cats else "通用", cats or ["通用"])], ok="存进说明库")
        if not r:
            break
        items = [x for x in items if not (x["name"] == r["name"] and x.get("cat", "") == r["cat"])] + [{"name": r["name"], "cat": r["cat"], "text": t}]
        k += 1
    if k:
        lib_save(items)
        forms.alert("存了 %d 条。说明库：\n%s" % (k, lib_path()), title=TITLE)


def do_lib():
    ways = ["改用别的库文件（可放共享盘）", "删除库里的条目"]
    w = forms.CommandSwitchWindow.show(ways, message="现在的说明库：%s" % lib_path())
    if w == ways[0]:
        p = forms.save_file(file_ext="json", default_name="天河落 说明库.json", title="选说明库文件（已有的不会被清空）")
        if p:
            s = rk_load("note-kit", {})
            s["lib"] = p
            rk_save("note-kit", s)
            forms.alert("说明库改为：\n%s\n现有 %d 条。" % (p, len(lib_load())), title=TITLE)
    elif w == ways[1]:
        items = lib_load()
        pick = rk_pick(items, lambda x: "%s｜%s" % (x.get("cat", ""), x["name"]), "勾选要删除的条目", "删除", multi=True)
        if pick:
            lib_save([x for x in items if x not in pick])


def looker(e):
    def look(k):
        if k in ("族", "类型", "类别", "标高"):
            t = rk_type(e)
            return {"族": lambda: getattr(t, "FamilyName", "") or "", "类型": lambda: rk_name(t), "类别": lambda: rk_cat(e), "标高": lambda: rk_name(rk_level(e))}[k]()
        p = rk_look(e, k)
        return None if p is None else rk_pstr(p)
    return look


def do_param():
    doc, uidoc = revit.doc, revit.uidoc
    if not can_text(doc.ActiveView):
        return
    sel = [e for e in rk_sel(uidoc) if e.Category is not None and not e.ViewSpecific]
    try:
        if not sel:
            sel = [doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, "点选构件"))]
    except OperationCanceledException:
        return
    names = rk_pnames(sel)
    last = rk_load("note-kit", {})
    r = rk_form(TITLE, "用 {参数名} 表示要显示的参数，另外可用 {族} {类型} {类别} {标高}。\n这些构件的参数有：%s" % "、".join(names[:40]), [("tpl", "文字模板", "memo", last.get("tpl", "{类型}"))], ok="下一步")
    if not r or not r["tpl"].strip():
        return
    tpl = tidy(r["tpl"])
    miss = [k for k in fields(tpl) if looker(sel[0])(k) is None]
    if miss and not rk_yes("第一个构件没有这些参数：%s\n仍然继续吗？" % "、".join(miss), TITLE):
        return
    last["tpl"] = tpl
    rk_save("note-kit", last)
    t = text_type(doc)
    if t is None:
        return
    view = doc.ActiveView
    pts = {}
    if len(sel) == 1:
        ensure_plane(doc, view)
        try:
            pts[0] = uidoc.Selection.PickPoint("点文字的位置")
        except OperationCanceledException:
            return

    def go(i):
        e = sel[i]
        p = pts.get(i)
        if p is None:
            bb = e.get_BoundingBox(view) or e.get_BoundingBox(None)
            if bb is None:
                return "没有位置"
            p = (bb.Min + bb.Max).Multiply(0.5)
        n = DB.TextNote.Create(doc, view.Id, p, fill(tpl, looker(e)).replace("\n", "\r"), t.Id)
        rs_put(n, GUID, SCHEMA, json.dumps({"id": e.UniqueId, "tpl": tpl}))
    done, bad = rk_each(doc, "放参数文字", range(len(sel)), go, lambda i: "%s" % thl_eid(sel[i].Id))
    if bad or len(sel) > 1:
        rk_report(TITLE, "放了 %d 段参数文字。" % len(done), bad, "模型改了以后，用「更新参数文字」刷新。")


def do_update():
    doc = revit.doc
    jobs, bad, total = [], [], 0
    for n in DB.FilteredElementCollector(doc).OfClass(DB.TextNote):
        s = rs_get(n, GUID)
        if not s:
            continue
        total += 1
        d = json.loads(s)
        e = doc.GetElement(d["id"])
        if e is None:
            bad.append("「%s」对应的构件已经删除" % tidy(n.Text)[:20])
            continue
        t = fill(d["tpl"], looker(e))
        if tidy(n.Text) != tidy(t):
            jobs.append((n, t))
    if not jobs:
        rk_report(TITLE, "%d 段参数文字都是最新的。" % total if total else "项目里没有参数文字。", bad)
        return

    def go(j):
        j[0].Text = j[1].replace("\n", "\r")
    done, b2 = rk_each(doc, "更新参数文字", jobs, go, lambda j: tidy(j[0].Text)[:20])
    rk_report(TITLE, "共 %d 段参数文字，更新了 %d 段。" % (total, len(done)), bad + b2, "Ctrl+Z 可撤销。")


def main():
    rk_menu(TITLE, [("从说明库放到图上", do_place), ("把选中的文字存进说明库", do_store), ("放参数文字", do_param), ("更新全部参数文字", do_update), ("说明库设置", do_lib)])


if __name__ == "__main__":
    main()
