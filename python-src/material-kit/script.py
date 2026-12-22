# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "材质管理"
__author__ = "tianheluo"
__doc__ = ("列出全部材质：用在多少地方、颜色、贴图在不在；查出重复的、没用的、贴图丢失的。\n"
           "把一种材质整体换成另一种：墙板构造层、族类型和实例的材质参数一起换。\n"
           "贴图丢了可以指一个文件夹，按文件名自动找回路径。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re


def base_name(n):
    """去掉复制产生的尾巴：「混凝土 (2)」「混凝土(1)」「混凝土 副本」→「混凝土」。"""
    return _re.sub(r"(\s*[(（]\d+[)）]|\s*副本\s*\d*|\s+copy\s*\d*)$", "", n.strip(), flags=_re.I).strip().lower()


def twin_groups(items):
    """items: [(键, 名字, 外观特征)]。名字去掉尾巴后相同、特征也相同 → 同一组。返回 {键: 组号}。"""
    by = {}
    for k, n, f in items:
        by.setdefault((base_name(n), f), []).append(k)
    out, i = {}, 0
    for v in by.values():
        if len(v) > 1:
            i += 1
            for k in v:
                out[k] = i
    return out


def split_paths(s):
    """贴图路径用 | 连着写多个时拆开。"""
    return [x.strip() for x in (s or "").split("|") if x.strip()]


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
from Autodesk.Revit.DB.Visual import AppearanceAssetEditScope, AssetPropertyString

TITLE = "材质管理"
E = DB.StorageType.ElementId


def mats(doc):
    return sorted(DB.FilteredElementCollector(doc).OfClass(DB.Material), key=lambda m: natural_key(m.Name))


def spots(doc):
    """材质编号 → 用到它的地方 [(说明, 改法函数)]"""
    ids = set(thl_eid(m.Id) for m in DB.FilteredElementCollector(doc).OfClass(DB.Material))
    out = {}
    add = lambda i, what, fn: out.setdefault(thl_eid(i), []).append((what, fn))
    for col in (DB.FilteredElementCollector(doc).WhereElementIsElementType(), DB.FilteredElementCollector(doc).WhereElementIsNotElementType()):
        for e in col:
            if isinstance(e, DB.HostObjAttributes):
                cs = e.GetCompoundStructure()
                if cs is not None:
                    for i, l in enumerate(cs.GetLayers()):
                        if thl_eid(l.MaterialId) in ids:
                            def lay(new, t=e, i=i):
                                c = t.GetCompoundStructure()
                                c.SetMaterialId(i, new)
                                t.SetCompoundStructure(c)
                            add(l.MaterialId, "%s 构造层" % rk_name(e), lay)
            for p in e.Parameters:
                if p.StorageType == E and p.HasValue and not p.IsReadOnly and thl_eid(p.AsElementId()) in ids:
                    add(p.AsElementId(), "%s 的「%s」" % (rk_name(e), p.Definition.Name), lambda new, p=p: p.Set(new))
    for c in doc.Settings.Categories:
        for x in [c] + list(c.SubCategories):
            m = x.Material
            if m is not None:
                def cat(new, x=x):
                    x.Material = doc.GetElement(new)
                add(m.Id, "对象样式「%s」" % x.Name, cat)
    return out


def textures(doc, m):
    """[(属性名, 路径)]"""
    a = doc.GetElement(m.AppearanceAssetId)
    if a is None:
        return []
    out = []

    def walk(asset):
        for i in range(asset.Size):
            p = asset.get_Item(i) if hasattr(asset, "get_Item") else asset[i]
            if p.Name == "unifiedbitmap_Bitmap" and isinstance(p, AssetPropertyString):
                out.extend(split_paths(p.Value))
            for j in range(p.NumberOfConnectedProperties):
                c = p.GetConnectedProperty(j)
                if hasattr(c, "Size"):
                    walk(c)
    walk(a.GetRenderingAsset())
    return out


def lib_dirs():
    """Autodesk 自带贴图的位置，路径里只写相对名时到这里找。"""
    out = []
    for r in ("ProgramFilesX86", "CommonProgramFilesX86", "ProgramFiles", "CommonProgramFiles"):
        d = os.path.join(System.Environment.GetFolderPath(getattr(System.Environment.SpecialFolder, r)), "Autodesk Shared", "Materials", "Textures")
        if os.path.isdir(d):
            out += [d] + [os.path.join(d, k, "Mats") for k in ("1", "2", "3")]
    return out


def missing(path, dirs, doc):
    if os.path.isabs(path):
        return not os.path.exists(path)
    here = [os.path.dirname(doc.PathName)] if doc.PathName else []
    return not any(os.path.exists(os.path.join(d, path)) for d in dirs + here)


def look(m):
    c = m.Color
    return (c.Red, c.Green, c.Blue) if c is not None and c.IsValid else (0, 0, 0), m.Transparency


def do_list():
    doc = revit.doc
    ms = mats(doc)
    with forms.ProgressBar(title="正在统计材质用在哪里…"):
        use = spots(doc)
    tw = twin_groups([(thl_eid(m.Id), m.Name, look(m)) for m in ms])
    rows = []
    for m in ms:
        k = thl_eid(m.Id)
        u = use.get(k, [])
        rows.append(([m.Name, "%d" % len(u), "第 %d 组" % tw[k] if k in tw else "", m.MaterialClass or "", "%d,%d,%d" % look(m)[0], "；".join(w for w, _ in u[:3])], m))
    while True:
        act, pick = rk_table(TITLE, "共 %d 个材质。「可能重复」= 名字去掉 (2)、副本后相同，颜色也相同。用涂刷工具刷上去的不计在「用到几处」里。" % len(ms),
                             [("材质", 300), ("用到几处", 70), ("可能重复", 70), ("类别", 110), ("颜色", 100), ("用在", 360)], rows, ["换成另一种材质", "导出 Excel"], size=(1060, 640))
        if act is None:
            return
        if act == "导出 Excel":
            path = forms.save_file(file_ext="xlsx", default_name="材质清单.xlsx", title="保存到")
            if path:
                xlsx_write(path, [("材质", [["材质", "用到几处", "可能重复", "类别", "颜色", "用在"]] + [[r[0][0], int(r[0][1])] + r[0][2:5] + ["；".join(w for w, _ in use.get(thl_eid(r[1].Id), []))[:2000]] for r in rows], {"widths": [40, 10, 10, 16, 14, 100]})])
                forms.alert("已导出：\n%s" % path, title=TITLE)
            continue
        if pick:
            break
    gone = set(thl_eid(m.Id) for m in pick)
    to = rk_pick([m for m in ms if thl_eid(m.Id) not in gone], lambda m: m.Name, "把勾选的 %d 种换成哪一种" % len(pick))
    if to is None:
        return
    names = [m.Name for m in pick]
    n = sum(len(use.get(k, [])) for k in gone)
    rm = rk_yes("把 %s 共 %d 处换成「%s」。\n换完以后把原来的材质删掉吗？\n（选「否」只换不删。用涂刷工具刷上去的面不会换，删材质后那些面会变回默认。）" % ("、".join(names[:5]), n, to.Name), TITLE)
    jobs = [j for k in gone for j in use.get(k, [])]

    def go(j):
        j[1](to.Id)
    if not jobs and not rm:
        forms.alert("这些材质没有用在能换的地方。", title=TITLE)
        return
    done, bad = rk_each(doc, "替换材质", jobs, go, lambda j: j[0]) if jobs else ([], [])
    d2 = []
    if rm and not bad:
        d2, b2 = rk_each(doc, "删除换掉的材质", pick, lambda m: (doc.Delete(m.Id), None)[1], lambda m: "材质")
        bad += b2
    rk_report(TITLE, "换了 %d 处%s。" % (len(done), "，删了 %d 种材质" % len(d2) if rm else ""), bad, "有没换成的地方，所以没有删材质。" if rm and bad and not d2 else "Ctrl+Z 可撤销。")


def do_missing():
    doc = revit.doc
    dirs = lib_dirs()
    rows, seen = [], {}
    for m in mats(doc):
        for p in textures(doc, m):
            if p not in seen:
                seen[p] = missing(p, dirs, doc)
            if seen[p]:
                rows.append(([m.Name, p], (m, p)))
    if not rows:
        forms.alert("没有发现丢失的贴图。", title=TITLE)
        return
    act, pick = rk_table(TITLE, "有 %d 处贴图在本机找不到。勾选后指一个放贴图的文件夹，按文件名自动对上（包括子文件夹）。" % len(rows), [("材质", 260), ("贴图路径", 640)], rows, ["指定文件夹找回"], checked=True)
    if not act or not pick:
        return
    folder = forms.pick_folder(title="贴图放在哪个文件夹")
    if not folder:
        return
    found = {}
    for d, _, fs in os.walk(folder):
        for f in fs:
            found.setdefault(f.lower(), os.path.join(d, f))
    ok, bad, assets = 0, [], {}
    for m, p in pick:
        n = p.replace("\\", "/").split("/")[-1].lower()
        if n in found:
            assets.setdefault(thl_eid(m.AppearanceAssetId), []).append((p, found[n]))
        else:
            bad.append("%s：没找到 %s" % (m.Name, n))
    with RkTx(doc, "找回贴图路径"):
        for aid, ps in assets.items():
            new = dict(ps)
            es = AppearanceAssetEditScope(doc)
            try:
                a = es.Start(thl_make_eid(aid))

                def walk(asset):
                    k = 0
                    for i in range(asset.Size):
                        q = asset.get_Item(i) if hasattr(asset, "get_Item") else asset[i]
                        if q.Name == "unifiedbitmap_Bitmap" and isinstance(q, AssetPropertyString):
                            old = split_paths(q.Value)
                            v = "|".join(new.get(x, x) for x in old)
                            if v != "|".join(old) and q.IsValidValue(v):
                                q.Value = v
                                k += 1
                        for j in range(q.NumberOfConnectedProperties):
                            c = q.GetConnectedProperty(j)
                            if hasattr(c, "Size"):
                                k += walk(c)
                    return k
                ok += walk(a)
                es.Commit(True)
            except Exception as ex:
                bad.append("外观 %s：%s" % (rk_name(doc.GetElement(thl_make_eid(aid))), rk_err(ex)))
            finally:
                es.Dispose()
    rk_report(TITLE, "找回了 %d 处贴图。" % ok, bad, "Ctrl+Z 可撤销。")


def main():
    if revit.doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    rk_menu(TITLE, [("材质清单、查重、整体替换", do_list), ("找出并修复丢失的贴图", do_missing)])


if __name__ == "__main__":
    main()
