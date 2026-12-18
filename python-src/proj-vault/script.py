# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "项目\n文件柜"
__author__ = "tianheluo"
__doc__ = ("把模型和项目文件夹绑在一起：按模板一键建好标准目录（收资、模型、图纸、报审、变更、纪要、成果归档…），\n"
           "体检模型里的 Revit 链接、CAD 链接/导入、图片、点云的路径（丢了的、在 C 盘桌面上的、不在项目文件夹里的都列出来），\n"
           "把导出的 PDF / DWG / NWC 归档到「日期_说明」文件夹并留一份带校验码的清单，谁、什么时候、从哪个模型出的都查得到。不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re

MARKER = "天河落项目.json"
LOG = "归档记录.csv"
DEFAULT_TEMPLATE = [
    "01_收资/甲方资料", "01_收资/外部条件", "01_收资/规范标准",
    "02_模型/中心文件", "02_模型/链接模型", "02_模型/族库", "02_模型/CAD底图",
    "03_图纸/PDF", "03_图纸/DWG", "03_图纸/NWC",
    "04_报审", "05_变更", "06_会议纪要", "07_成果归档", "99_临时",
]


def clean_template(lines):
    """模板每行一个相对路径（/ 或 \\ 分隔都行），去空行、去重、去掉 .. 和盘符。"""
    out = []
    for ln in lines or []:
        parts = [p.strip() for p in re.split(r"[\\/]+", ln or "") if p.strip() and p.strip() not in (".", "..")]
        parts = [p for p in parts if ":" not in p]
        if not parts:
            continue
        rel = "/".join(parts)
        if rel not in out:
            out.append(rel)
    return out


def missing_dirs(template, existing):
    """existing: 已存在的相对路径集合（/ 分隔）→ 模板里还缺的。"""
    ex = set(e.lower() for e in existing)
    return [t for t in clean_template(template) if t.lower() not in ex]


def archive_folder(template):
    """模板里名字带「归档」的那一项，没有就 07_成果归档。"""
    for t in clean_template(template):
        if "归档" in t.split("/")[-1]:
            return t
    return "07_成果归档"


def archive_name(date_str, label):
    label = re.sub(r"[\\/:*?\"<>|]+", "_", (label or "").strip()) or "成果"
    return "%s_%s" % (date_str, label)


def norm(p):
    return (p or "").replace("/", "\\").rstrip("\\").lower()


def path_issue(path, exists, root):
    """一个外部文件引用的问题（没问题返回空字符串）。"""
    if not path:
        return "没有路径"
    p = norm(path)
    if not exists:
        return "文件找不到"
    if re.match(r"^[a-z]:\\users\\[^\\]+\\(desktop|downloads|桌面|下载)\\", p):
        return "在个人桌面/下载里，别人打不开"
    if root and not (p == norm(root) or p.startswith(norm(root) + "\\")):
        if p.startswith("\\\\"):
            return "在别的共享盘，建议挪进项目文件夹"
        return "不在项目文件夹里"
    return ""


def manifest_rows(files, model, who, when):
    """files: [(文件名, 字节数, sha256, 来源路径)] → 清单行（带表头）。"""
    rows = [["文件", "大小(字节)", "SHA256", "来源", "模型", "归档人", "归档时间"]]
    for name, size, sha, src in files:
        rows.append([name, size, sha, src, model, who, when])
    return rows


def csv_cell(v):
    s = "%s" % ("" if v is None else v)
    if any(ch in s for ch in (",", "\"", "\n", "\r")):
        s = "\"" + s.replace("\"", "\"\"") + "\""
    return s


def csv_text(rows):
    return "\r\n".join(",".join(csv_cell(c) for c in r) for r in rows) + "\r\n"


# ============================================================
# Revit
# ============================================================
import io
import os
import json
import shutil
import hashlib
import datetime
import clr
clr.AddReference('RevitAPI')
from pyrevit import revit, DB, forms, script

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/xlsx_lite.py

import System

TITLE = "项目文件柜"


def _map_path():
    return script.get_universal_data_file("proj-vault-map", "json")


def load_map():
    try:
        with io.open(_map_path(), "r", encoding="utf-8") as f:
            return json.load(f)
    except Exception:
        return {}


def save_map(m):
    try:
        with io.open(_map_path(), "w", encoding="utf-8") as f:
            f.write(json.dumps(m, ensure_ascii=False, indent=1))
    except Exception:
        pass


def model_key(doc):
    try:
        if doc.IsWorkshared:
            mp = doc.GetWorksharingCentralModelPath()
            if mp is not None:
                return DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(mp)
    except Exception:
        pass
    return doc.PathName or doc.Title


def find_marker(start):
    """从模型所在文件夹往上找「天河落项目.json」。"""
    d = os.path.dirname(start) if start and not os.path.isdir(start) else start
    for _ in range(8):
        if not d:
            break
        if os.path.isfile(os.path.join(d, MARKER)):
            return d
        up = os.path.dirname(d)
        if up == d:
            break
        d = up
    return None


def read_marker(root):
    try:
        with io.open(os.path.join(root, MARKER), "r", encoding="utf-8-sig") as f:
            return json.load(f)
    except Exception:
        return {}


def write_marker(root, data):
    with io.open(os.path.join(root, MARKER), "w", encoding="utf-8") as f:
        f.write(json.dumps(data, ensure_ascii=False, indent=2))


def current_root(doc):
    key = model_key(doc)
    r = load_map().get(key)
    if r and os.path.isdir(r):
        return r
    r = find_marker(key if os.path.isabs(key or "") else doc.PathName)
    if r:
        m = load_map()
        m[key] = r
        save_map(m)
    return r


def existing_rel(root):
    out = set()
    for dp, dns, _ in os.walk(root):
        rel = os.path.relpath(dp, root).replace("\\", "/")
        if rel != ".":
            out.add(rel)
        if rel.count("/") >= 3:
            del dns[:]
    return out


def bind(doc):
    root = forms.pick_folder(title="选项目文件夹（没有就先在资源管理器里新建一个空文件夹）")
    if not root:
        return None
    mk = read_marker(root)
    tpl = mk.get("template") or DEFAULT_TEMPLATE
    got = su_fields_dialog(TITLE, "项目文件夹：%s\n下面每行一个子文件夹，缺的会建上（已有的不动）。" % root,
                           [{"key": "name", "label": "项目名称", "kind": "text"},
                            {"key": "template", "label": "目录模板", "kind": "lines", "rows": 14}],
                           {"name": mk.get("name") or _proj_name(doc), "template": tpl},
                           {"name": _proj_name(doc), "template": DEFAULT_TEMPLATE}, height=560)
    if not got:
        return None
    tpl = clean_template(got["template"])
    made = []
    for rel in missing_dirs(tpl, existing_rel(root)):
        p = os.path.join(root, *rel.split("/"))
        if not os.path.isdir(p):
            os.makedirs(p)
            made.append(rel)
    key = model_key(doc)
    models = mk.get("models") or []
    if key not in models:
        models.append(key)
    mk.update({"name": got["name"], "template": tpl, "models": models,
               "updated": datetime.datetime.now().strftime("%Y-%m-%d %H:%M")})
    mk.setdefault("created", mk["updated"])
    write_marker(root, mk)
    m = load_map()
    m[key] = root
    save_map(m)
    forms.alert("已绑定项目文件夹：\n%s\n\n新建了 %d 个子文件夹。%s" % (root, len(made), ("\n" + "\n".join(made[:20])) if made else ""),
                title=TITLE)
    return root


def _proj_name(doc):
    try:
        return doc.ProjectInformation.Name or doc.Title
    except Exception:
        return doc.Title


TYPE_CN = {"RevitLink": "Revit 链接", "CADLink": "CAD 链接", "DWFMarkup": "DWF 标记", "DecalReference": "贴花",
           "KeynoteTable": "注释记号表", "AssemblyCodeTable": "部件代码表", "RevitLinkedModel": "Revit 链接",
           "PointCloud": "点云", "Image": "图片", "IFCLink": "IFC 链接"}


def scan_refs(doc, root):
    rows = []
    try:
        ids = DB.ExternalFileUtils.GetAllExternalFileReferences(doc)
    except Exception:
        ids = []
    for i in ids:
        try:
            ref = DB.ExternalFileUtils.GetExternalFileReference(doc, i)
            kind = str(ref.ExternalFileReferenceType)
            mp = ref.GetAbsolutePath()
            path = DB.ModelPathUtils.ConvertModelPathToUserVisiblePath(mp) if mp is not None else ""
            el = doc.GetElement(i)
            name = getattr(el, "Name", "") or os.path.basename(path)
            server = path.lower().startswith(("rsn:", "autodesk docs:", "bim 360:", "cloud:"))
            exists = server or (bool(path) and os.path.isfile(path))
            issue = "" if server else path_issue(path, exists, root)
            rows.append([TYPE_CN.get(kind, kind), name, path, "是" if exists else "否", str(ref.PathType), issue])
        except Exception:
            pass
    # CAD 导入（不是链接，炸在模型里，路径改了也不会更新）
    for imp in DB.FilteredElementCollector(doc).OfClass(DB.ImportInstance):
        try:
            if imp.IsLinked:
                continue
            nm = imp.Category.Name if imp.Category else "CAD 导入"
            rows.append(["CAD 导入", nm, "", "", "", "是导入不是链接：底图更新后模型里不会变，建议改成链接"])
        except Exception:
            pass
    return rows


def check_refs(doc, root):
    rows = scan_refs(doc, root)
    if not rows:
        forms.alert("模型里没有外部文件引用（链接、CAD、图片、点云）。", title=TITLE)
        return
    bad = [r for r in rows if r[5]]
    msg = "共 %d 个外部文件引用，%d 个有问题。" % (len(rows), len(bad))
    if bad:
        msg += "\n\n" + "\n".join("· %s %s：%s" % (r[0], r[1], r[5]) for r in bad[:15])
        if len(bad) > 15:
            msg += "\n……"
    if not root:
        msg += "\n\n（还没绑定项目文件夹，所以没检查「是否在项目文件夹里」。）"
    if forms.alert(msg + "\n\n导出 Excel 明细吗？", title=TITLE, yes=True, no=True, ok=False):
        out = forms.save_file(file_ext="xlsx", default_name="外部文件体检_%s.xlsx" % doc.Title, title=TITLE)
        if out:
            xlsx_write(out, [("外部文件", [["类型", "名称", "路径", "找得到", "路径类型", "问题"]] + rows,
                              {"widths": [12, 30, 70, 8, 10, 40], "header_rows": 1})])
            forms.alert("已导出：\n" + out, title=TITLE)


def _sha256(path):
    h = hashlib.sha256()
    with io.open(path, "rb") as f:
        while True:
            b = f.read(1 << 20)
            if not b:
                break
            h.update(b)
    return h.hexdigest()


def archive(doc, root):
    src = forms.pick_folder(title="选要归档的文件所在文件夹（比如刚导出的 PDF / DWG 文件夹）")
    if not src:
        return
    files = []
    for n in os.listdir(src):
        p = os.path.join(src, n)
        if os.path.isfile(p) and not n.startswith("~$"):
            files.append((os.path.getmtime(p), n))
    if not files:
        forms.alert("这个文件夹里没有文件。", title=TITLE)
        return
    files.sort(reverse=True)
    labels = ["%s  （%s）" % (n, datetime.datetime.fromtimestamp(t).strftime("%m-%d %H:%M")) for t, n in files]
    got = forms.SelectFromList.show(labels, title="勾选要归档的文件（按修改时间从新到旧）", multiselect=True)
    if not got:
        return
    names = [files[labels.index(g)][1] for g in got]
    label = forms.ask_for_string(default="施工图出图", prompt="这次归档叫什么？（会建文件夹「日期_说明」）", title=TITLE)
    if not label:
        return
    mk = read_marker(root)
    now = datetime.datetime.now()
    dest = os.path.join(root, *archive_folder(mk.get("template") or DEFAULT_TEMPLATE).split("/"))
    dest = os.path.join(dest, archive_name(now.strftime("%Y%m%d"), label))
    base, k = dest, 2
    while os.path.exists(dest):
        dest = "%s_%d" % (base, k)
        k += 1
    os.makedirs(dest)
    who = System.Environment.UserName
    when = now.strftime("%Y-%m-%d %H:%M")
    rec = []
    with forms.ProgressBar(title="正在复制并计算校验码…") as pb:
        for i, n in enumerate(names):
            pb.update_progress(i, len(names))
            s = os.path.join(src, n)
            shutil.copy2(s, os.path.join(dest, n))
            rec.append((n, os.path.getsize(s), _sha256(s), s))
    rows = manifest_rows(rec, model_key(doc), who, when)
    with io.open(os.path.join(dest, "归档清单.csv"), "w", encoding="utf-8-sig", newline="") as f:
        f.write(csv_text(rows))
    lp = os.path.join(root, LOG)
    new = not os.path.isfile(lp)
    with io.open(lp, "a", encoding="utf-8-sig" if new else "utf-8", newline="") as f:
        f.write(csv_text(([["归档时间", "说明", "文件数", "文件夹", "模型", "归档人"]] if new else []) +
                         [[when, label, len(rec), os.path.relpath(dest, root), model_key(doc), who]]))
    forms.alert("已归档 %d 个文件到：\n%s\n\n文件夹里有「归档清单.csv」（含 SHA256 校验码），项目根目录的「%s」记了这一笔。"
                % (len(rec), dest, LOG), title=TITLE)


def open_folder(root):
    mk = read_marker(root)
    subs = [""] + clean_template(mk.get("template") or DEFAULT_TEMPLATE)
    got = forms.SelectFromList.show(["（项目根目录）"] + subs[1:], title="打开哪个文件夹？", multiselect=False)
    if not got:
        return
    p = root if got == "（项目根目录）" else os.path.join(root, *got.split("/"))
    try:
        System.Diagnostics.Process.Start("explorer.exe", "\"%s\"" % p)
    except Exception:
        try:
            System.Windows.Forms.Clipboard.SetText(p)
        except Exception:
            pass
        forms.alert("打不开资源管理器，路径已复制：\n" + p, title=TITLE)


def main():
    doc = revit.doc
    root = current_root(doc)
    if not root:
        pick = forms.CommandSwitchWindow.show(["绑定 / 新建项目文件夹", "只体检链接和外部文件", "取消"],
                                              message="这个模型还没绑定项目文件夹。")
        if not pick or pick == "取消":
            return
        if pick.startswith("只体检"):
            check_refs(doc, None)
            return
        root = bind(doc)
        if not root:
            return
    mk = read_marker(root)
    while True:
        pick = forms.CommandSwitchWindow.show(
            ["打开项目文件夹", "成果归档（导出的 PDF / DWG / NWC）", "体检链接和外部文件", "补建目录 / 改目录模板", "换一个项目文件夹", "结束"],
            message="项目：%s\n文件夹：%s" % (mk.get("name") or "", root))
        if not pick or pick == "结束":
            return
        if pick.startswith("打开"):
            open_folder(root)
            return
        if pick.startswith("成果归档"):
            archive(doc, root)
            return
        if pick.startswith("体检"):
            check_refs(doc, root)
            return
        if pick.startswith("补建") or pick.startswith("换一个"):
            r = bind(doc)
            if r:
                root = r
                mk = read_marker(root)


if __name__ == "__main__":
    main()
