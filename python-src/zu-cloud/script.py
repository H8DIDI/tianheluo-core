# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "云族库"
__author__ = "didi / tianheluo"
__doc__ = ("天河落云族库 zu.tianheluo.com 一站式：\n"
           "1. 把项目里的族或文件夹里的 .rfa 批量上传分享（自动读版本、类别、参数、预览图并按专业分类）；\n"
           "2. 按专业、关键字搜族库，勾选载入（只列当前 Revit 版本能打开的族）；\n"
           "3. 把 SketchUp、犀牛、3D 模型（.skp .3dm .obj .stl 或导出包）转成能编辑的 .rfa；也能把高版本族导出成通用包给低版本重建。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import re as _re
import os as _os
import json as _json
import struct as _struct
import math as _math

# ---- 上传 ----
_BACKUP = _re.compile(r"\.\d{4}\.rfa$", _re.I)
_BAD = _re.compile(r'[\\/:*?"<>|\r\n\t]')
UPLOAD_EXTS = (".rfa",)


def is_family_file(name):
    """.rfa 才算族；Revit 自动备份「门.0001.rfa」不算。"""
    n = (name or "").lower()
    return n.endswith(UPLOAD_EXTS) and not _BACKUP.search(n)


def fam_filename(name):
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


# ---- 搜索载入 ----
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


# ---- 模型转族 ----
PACK_FORMAT = "thl-model-pack"
UNIT_MM = {"mm": 1.0, "cm": 10.0, "m": 1000.0, "inch": 25.4, "in": 25.4, "ft": 304.8, "feet": 304.8}
_BAD_PARAM = _re.compile(r'[\\:{}\[\]|;<>?`~"\r\n\t]')
_BAD_FILE = _re.compile(r'[\\/:*?"<>|\r\n\t]')
NATIVE_EXTS = (".skp", ".3dm")
MESH_EXTS = (".obj", ".stl")
ALL_EXTS = NATIVE_EXTS + MESH_EXTS


def parse_obj(text):
    """OBJ 文字 → {'v': [(x,y,z)], 'groups': {材质名: [(i,j,k), ...]}, 'mtllib': [文件名]}。
    多边形按扇形拆成三角形；支持 v/vt/vn 写法、负数索引、行尾反斜杠续行。"""
    verts, groups, mtllib = [], {}, []
    cur = groups.setdefault("", [])
    cur_name = ""
    lines = text.replace("\\\r\n", " ").replace("\\\n", " ").splitlines()
    for line in lines:
        s = line.strip()
        if not s or s[0] == "#":
            continue
        tok = s.split()
        k = tok[0]
        if k == "v" and len(tok) >= 4:
            try:
                verts.append((float(tok[1]), float(tok[2]), float(tok[3])))
            except ValueError:
                verts.append((0.0, 0.0, 0.0))
        elif k == "f" and len(tok) >= 4:
            idx = []
            n = len(verts)
            for t in tok[1:]:
                a = t.split("/")[0]
                if not a:
                    continue
                try:
                    i = int(a)
                except ValueError:
                    continue
                i = i - 1 if i > 0 else n + i
                if 0 <= i < n:
                    idx.append(i)
            for j in range(1, len(idx) - 1):
                tri = (idx[0], idx[j], idx[j + 1])
                if len(set(tri)) == 3:
                    cur.append(tri)
        elif k == "usemtl":
            cur_name = s[6:].strip()
            cur = groups.setdefault(cur_name, [])
        elif k == "mtllib":
            mtllib.extend(s[6:].strip().split())
    groups = dict((g, f) for g, f in groups.items() if f)
    return {"v": verts, "groups": groups, "mtllib": mtllib}


def parse_mtl(text):
    """MTL 文字 → {材质名: {'rgb': (r,g,b) 0-255, 'alpha': 0~1}}。"""
    out, cur = {}, None
    for line in text.splitlines():
        tok = line.strip().split()
        if not tok:
            continue
        if tok[0] == "newmtl":
            cur = line.strip()[6:].strip()
            out[cur] = {"rgb": (200, 200, 200), "alpha": 1.0}
        elif cur is not None and tok[0] == "Kd" and len(tok) >= 4:
            try:
                out[cur]["rgb"] = tuple(max(0, min(255, int(round(float(x) * 255)))) for x in tok[1:4])
            except ValueError:
                pass
        elif cur is not None and tok[0] in ("d", "Tr") and len(tok) >= 2:
            try:
                a = float(tok[1])
                out[cur]["alpha"] = a if tok[0] == "d" else 1.0 - a
            except ValueError:
                pass
    return out


def parse_stl(data):
    """STL（二进制或文字）→ [((x,y,z),(x,y,z),(x,y,z))]。"""
    tris = []
    if len(data) >= 84:
        n = _struct.unpack_from("<I", data, 80)[0]
        if 84 + n * 50 == len(data):
            for i in range(n):
                o = 84 + i * 50 + 12
                v = _struct.unpack_from("<9f", data, o)
                tris.append(((v[0], v[1], v[2]), (v[3], v[4], v[5]), (v[6], v[7], v[8])))
            return tris
    try:
        txt = data.decode("utf-8", "ignore")
    except Exception:
        return tris
    pts = []
    for m in _re.finditer(r"vertex\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)\s+([-+0-9.eE]+)", txt):
        pts.append((float(m.group(1)), float(m.group(2)), float(m.group(3))))
        if len(pts) == 3:
            tris.append(tuple(pts))
            pts = []
    return tris


def stl_to_mesh(tris):
    """三角形列表 → parse_obj 同样的结构（合并相同顶点）。"""
    verts, index, faces = [], {}, []
    for tri in tris:
        ids = []
        for p in tri:
            key = (round(p[0], 6), round(p[1], 6), round(p[2], 6))
            i = index.get(key)
            if i is None:
                i = len(verts)
                index[key] = i
                verts.append(p)
            ids.append(i)
        if len(set(ids)) == 3:
            faces.append(tuple(ids))
    return {"v": verts, "groups": {"": faces} if faces else {}, "mtllib": []}


def split_components(faces):
    """三角形按共用顶点分成互不相连的几块（每块单独试着建成封闭实体）。→ [[三角形...], ...]，大块在前。"""
    parent = {}

    def find(a):
        while parent.get(a, a) != a:
            parent[a] = parent.get(parent[a], parent[a])
            a = parent[a]
        return a

    for a, b, c in faces:
        ra, rb, rc = find(a), find(b), find(c)
        if ra != rb:
            parent[rb] = ra
        rc = find(c)
        ra = find(a)
        if ra != rc:
            parent[rc] = ra
    comps = {}
    for f in faces:
        comps.setdefault(find(f[0]), []).append(f)
    return sorted(comps.values(), key=len, reverse=True)


def bbox(verts):
    if not verts:
        return (0.0, 0.0, 0.0), (0.0, 0.0, 0.0)
    xs, ys, zs = zip(*verts)
    return (min(xs), min(ys), min(zs)), (max(xs), max(ys), max(zs))


def guess_unit(verts):
    """没写单位的模型：按最大边长猜单位。家具/设备一般 0.1~30 米。→ 'm' / 'cm' / 'mm'。"""
    lo, hi = bbox(verts)
    ext = max(hi[i] - lo[i] for i in range(3)) if verts else 0.0
    if ext <= 0:
        return "mm"
    if ext < 60:
        return "m"
    if ext < 600:
        return "cm"
    return "mm"


def transform_verts(verts, scale_mm, y_up=False, center=True):
    """→ 毫米坐标的新顶点列表。y_up：Y 朝上的模型转成 Z 朝上。center：底面中心挪到原点（族的插入点）。"""
    out = []
    for x, y, z in verts:
        if y_up:
            x, y, z = x, -z, y
        out.append((x * scale_mm, y * scale_mm, z * scale_mm))
    if center and out:
        lo, hi = bbox(out)
        cx, cy, cz = (lo[0] + hi[0]) / 2.0, (lo[1] + hi[1]) / 2.0, lo[2]
        out = [(x - cx, y - cy, z - cz) for x, y, z in out]
    return out


def weld(verts, groups, tol=0.01):
    """坐标相同（误差 tol 毫米内）的顶点合成一个，三角形改用合并后的编号；退化三角形去掉。
    很多 OBJ 每个面单独存顶点，不合并就分不出哪些面连成一个封闭体。"""
    index, out, remap = {}, [], []
    for x, y, z in verts:
        key = (int(round(x / tol)), int(round(y / tol)), int(round(z / tol)))
        i = index.get(key)
        if i is None:
            i = len(out)
            index[key] = i
            out.append((x, y, z))
        remap.append(i)
    ng = {}
    for g, faces in groups.items():
        lst = []
        for a, b, c in faces:
            t = (remap[a], remap[b], remap[c])
            if len(set(t)) == 3:
                lst.append(t)
        if lst:
            ng[g] = lst
    return out, ng


def size_text(verts):
    lo, hi = bbox(verts)
    return "%.0f × %.0f × %.0f mm" % (hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2])


def clean_param_name(name):
    """Revit 参数名不能含 \\ : { } [ ] | ; < > ? ` ~ 等字符；SU 动态属性里 _ 开头的是内部字段，不要。"""
    n = _BAD_PARAM.sub("_", ("%s" % (name or "")).strip())
    n = _re.sub(r"\s+", " ", n).strip(" _")
    return n[:60]


def clean_params(params):
    """{名: 值} → 去掉内部字段、空名，值统一成文字。"""
    out = {}
    for k, v in (params or {}).items():
        if ("%s" % k).startswith("_"):
            continue
        n = clean_param_name(k)
        if not n:
            continue
        if isinstance(v, float):
            v = ("%.4f" % v).rstrip("0").rstrip(".")
        elif isinstance(v, bool):
            v = "是" if v else "否"
        elif v is None:
            v = ""
        elif isinstance(v, (list, tuple, dict)):
            v = _json.dumps(v, ensure_ascii=False)
        out[n] = ("%s" % v)[:1000]
    return out


def safe_filename(name, default="模型"):
    return _BAD_FILE.sub("_", ("%s" % (name or "")).strip()).strip(" .")[:80] or default


def read_manifest(text):
    """导出包 manifest.json 文字 → (items, info)。items: [{'name','obj','params','types','category'}]。格式不对抛 ValueError。"""
    d = _json.loads(text)
    if d.get("format") != PACK_FORMAT:
        raise ValueError("不是天河落导出包（manifest.json 的 format 应为 %s）" % PACK_FORMAT)
    unit = (d.get("unit") or "mm").lower()
    if unit not in UNIT_MM:
        raise ValueError("导出包单位「%s」不认识" % unit)
    items = []
    for it in d.get("items") or []:
        if not it.get("obj"):
            continue
        types = []
        for t in it.get("types") or []:
            types.append({"name": "%s" % (t.get("name") or ""), "params": clean_params(t.get("params"))})
        items.append({"name": "%s" % (it.get("name") or it["obj"]), "obj": it["obj"], "params": clean_params(it.get("params")),
                      "types": types, "category": it.get("category") or "", "source_file": it.get("source_file") or ""})
    info = {"source": d.get("source") or "", "unit": unit, "up": (d.get("up") or "z").lower(), "file": d.get("file") or "",
            "origin": (d.get("origin") or "").lower()}
    return items, info


def unique_name(name, used):
    base, k, n = name, 2, name
    while n.lower() in used:
        n = "%s (%d)" % (base, k)
        k += 1
    used.add(n.lower())
    return n


def obj_text(verts_mm, groups, mtl_name="model.mtl"):
    """反过来写 OBJ（毫米、Z 朝上）。groups: {材质名: [(i,j,k)]}。"""
    lines = ["# 天河落 SU/犀牛转族 · 族导出为通用包", "mtllib %s" % mtl_name]
    for x, y, z in verts_mm:
        lines.append("v %.3f %.3f %.3f" % (x, y, z))
    for g, faces in groups.items():
        lines.append("usemtl %s" % (g or "default"))
        for a, b, c in faces:
            lines.append("f %d %d %d" % (a + 1, b + 1, c + 1))
    return "\n".join(lines) + "\n"


def mtl_text(materials):
    """materials: {名: (r,g,b,alpha)} → MTL 文字。"""
    lines = []
    for n, (r, g, b, a) in materials.items():
        lines += ["newmtl %s" % (n or "default"), "Kd %.4f %.4f %.4f" % (r / 255.0, g / 255.0, b / 255.0), "d %.3f" % a, ""]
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
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/zu_client.py
# @include _shared/model_exporters.py

TITLE = "SU/犀牛转族"
UP_TITLE = "云族库 · 上传"
CLOUD_TITLE = "云族库 · 载入"
MAX_LIST = 3000
FT = 1.0 / 304.8
CATS = [("常规模型", "OST_GenericModel"), ("家具", "OST_Furniture"), ("家具系统", "OST_FurnitureSystems"),
        ("橱柜", "OST_Casework"), ("专用设备", "OST_SpecialityEquipment"), ("机械设备", "OST_MechanicalEquipment"),
        ("卫浴装置", "OST_PlumbingFixtures"), ("照明设备", "OST_LightingFixtures"), ("电气设备", "OST_ElectricalEquipment"),
        ("植物", "OST_Planting"), ("环境", "OST_Entourage"), ("场地", "OST_Site"), ("停车场", "OST_Parking"),
        ("结构框架", "OST_StructuralFraming"), ("结构柱", "OST_StructuralColumns")]


def _cfg_path():
    return script.get_universal_data_file("model-to-family", "json")


def load_cfg():
    d = {"last_dir": "", "out_dir": "", "cat": "OST_GenericModel", "template": "", "after": 0}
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


def log(msg):
    try:
        print(msg)
    except Exception:
        pass


# ------------------------------------------------------------------ 对话框
def pick_files(cfg, title, flt, multi=True):
    clr.AddReference("System.Windows.Forms")
    from System.Windows.Forms import OpenFileDialog, DialogResult
    dlg = OpenFileDialog()
    dlg.Title = title
    dlg.Filter = flt
    dlg.Multiselect = multi
    if cfg.get("last_dir") and os.path.isdir(cfg["last_dir"]):
        dlg.InitialDirectory = cfg["last_dir"]
    if dlg.ShowDialog() != DialogResult.OK:
        return []
    files = list(dlg.FileNames)
    if files:
        cfg["last_dir"] = os.path.dirname(files[0])
    return files


def ask_category(cfg, hint=None):
    names = [n for n, _ in CATS]
    last = dict((b, n) for n, b in CATS).get(cfg.get("cat"), "常规模型")
    items = ["%s%s" % (n, "（上次）" if n == last else "") for n in names]
    pick = forms.SelectFromList.show(items, title="转成哪种族类别%s" % (hint or ""), button_name="下一步")
    if not pick:
        return None
    n = pick.replace("（上次）", "")
    cfg["cat"] = dict(CATS)[n]
    return cfg["cat"]


def ask_after(doc, cfg):
    opts = ["只保存 .rfa 到文件夹"]
    if not doc.IsFamilyDocument:
        opts.append("保存并载入当前项目")
        opts.append("保存、载入项目，并上传到天河落族库")
    else:
        opts.append("保存并上传到天河落族库")
    pick = forms.CommandSwitchWindow.show(opts, message="转好的族怎么处理？")
    if not pick:
        return None
    return {"load": "载入" in pick, "upload": "上传" in pick}


def ask_unit_axis(sample_verts):
    g = guess_unit(sample_verts)
    lo, hi = bbox(sample_verts)
    ext = "%.3g × %.3g × %.3g" % (hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2])
    labels = {"m": "米", "cm": "厘米", "mm": "毫米", "inch": "英寸"}
    opts = ["自动：按%s（模型尺寸 %s）" % (labels[g], ext), "毫米", "厘米", "米", "英寸"]
    pick = forms.CommandSwitchWindow.show(opts, message="模型文件没写单位，按什么单位读？")
    if not pick:
        return None
    unit = g if pick.startswith("自动") else dict((v, k) for k, v in labels.items())[pick]
    ax = forms.CommandSwitchWindow.show(["Z 轴朝上（SketchUp、犀牛、Revit 导出的）", "Y 轴朝上（Blender、3ds Max、网上下载的通用 OBJ）"],
                                        message="模型哪个轴朝上？转反了会躺倒，可以重新转。")
    if not ax:
        return None
    return UNIT_MM[unit], ax.startswith("Y")


# ------------------------------------------------------------------ 族文档
def find_template(doc, cfg):
    if cfg.get("template") and os.path.isfile(cfg["template"]):
        return cfg["template"]
    app = doc.Application
    roots = []
    try:
        roots.append(app.FamilyTemplatePath)
    except Exception:
        pass
    pd = System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonApplicationData)
    roots.append(os.path.join(pd, "Autodesk", "RVT %s" % app.VersionNumber, "Family Templates"))
    for r in roots:
        if not r or not os.path.isdir(r):
            continue
        for dp, _dn, fn in os.walk(r):
            for n in fn:
                ln = n.lower()
                if ln.endswith(".rft") and (n in ("公制常规模型.rft", "Metric Generic Model.rft") or
                                             ("常规模型" in n and "基于" not in n and "自适应" not in n and "线" not in n)):
                    return os.path.join(dp, n)
    for r in roots:
        if r and os.path.isdir(r):
            for dp, _dn, fn in os.walk(r):
                for n in fn:
                    if n.lower() in ("generic model.rft", "metric generic model.rft"):
                        return os.path.join(dp, n)
    return None


def set_category(fdoc, bic_name):
    bic = getattr(DB.BuiltInCategory, bic_name or "", None)
    if bic is None or bic_name == "OST_GenericModel":
        return
    try:
        fdoc.OwnerFamily.FamilyCategory = fdoc.Settings.Categories.get_Item(bic)
    except Exception as ex:
        log("改族类别失败 %s：%s" % (bic_name, ex))


def material_spec():
    if hasattr(DB, "SpecTypeId"):
        try:
            return DB.SpecTypeId.Reference.Material
        except Exception:
            pass
    return DB.ParameterType.Material


def add_family_param(fm, name, spec, instance=False, group="Data"):
    """→ FamilyParameter；同名已有就直接用。"""
    try:
        p = fm.get_Parameter(name)
        if p is not None:
            return p
    except Exception:
        pass
    errs = []
    for args in ((name, thl_group(group), spec, instance),):
        try:
            return fm.AddParameter(*args)
        except Exception as ex:
            errs.append(ex)
    try:
        return fm.AddParameter(name + "_源", thl_group(group), spec, instance)
    except Exception as ex:
        errs.append(ex)
    log("加参数失败 %s：%s" % (name, errs))
    return None


class MatCache(object):
    def __init__(self, fdoc):
        self.fdoc = fdoc
        self.ids = {}
        self.names = dict((m.Name, m.Id) for m in DB.FilteredElementCollector(fdoc).OfClass(DB.Material))

    def get(self, name, rgb=None, alpha=1.0):
        key = (name or "默认").strip()[:60] or "默认"
        if key in self.ids:
            return self.ids[key]
        mid = self.names.get(key)
        if mid is None:
            try:
                mid = DB.Material.Create(self.fdoc, key)
                m = self.fdoc.GetElement(mid)
                if rgb:
                    m.Color = DB.Color(int(rgb[0]), int(rgb[1]), int(rgb[2]))
                    try:
                        m.Transparency = int(max(0, min(100, round((1.0 - alpha) * 100))))
                    except Exception:
                        pass
                self.names[key] = mid
            except Exception as ex:
                log("建材质失败 %s：%s" % (key, ex))
                mid = DB.ElementId.InvalidElementId
        self.ids[key] = mid
        return mid


MAX_PARTS = 1500


def _build(pts, faces, mat, target_solid):
    b = DB.TessellatedShapeBuilder()
    b.OpenConnectedFaceSet(target_solid)
    bad = 0
    for a, c, d in faces:
        try:
            b.AddFace(DB.TessellatedFace(List[DB.XYZ]([pts[a], pts[c], pts[d]]), mat))
        except Exception:
            bad += 1
    b.CloseConnectedFaceSet()
    # Revit 只接受这几种组合：AnyGeometry + Mesh（能封闭就出实体，不能就出网格）、Mesh + Salvage
    b.Target = DB.TessellatedShapeBuilderTarget.AnyGeometry if target_solid else DB.TessellatedShapeBuilderTarget.Mesh
    b.Fallback = DB.TessellatedShapeBuilderFallback.Mesh if target_solid else DB.TessellatedShapeBuilderFallback.Salvage
    b.Build()
    return list(b.GetBuildResult().GetGeometricalObjects()), bad


def _union(solids):
    """同一材质的实体尽量合成一个（族里少几个元素，好编辑）；合不上的保持单独。"""
    out = []
    for s in solids:
        merged = False
        if out:
            try:
                u = DB.BooleanOperationsUtils.ExecuteBooleanOperation(out[0], s, DB.BooleanOperationsType.Union)
                if u is not None and u.Volume > 1e-9:
                    out[0] = u
                    merged = True
            except Exception:
                pass
        if not merged:
            out.append(s)
    return out


def build_geometry(fdoc, verts_mm, groups, mats, stats):
    """毫米顶点 + {材质名: 三角形} → 族里的原生实体（FreeFormElement，可在族编辑器里选中编辑）；
    不封闭的部分做成网格形状（DirectShape）。返回 [(元素, 材质名或 None)]。"""
    pts = [DB.XYZ(x * FT, y * FT, z * FT) for x, y, z in verts_mm]
    made, loose = [], []
    for mname, faces in groups.items():
        mat = mats.get(mname, DB.ElementId.InvalidElementId)
        comps = split_components(faces)
        solids = []
        if len(comps) > MAX_PARTS:
            # 碎片太多（比如整片草地、树叶）：整组做成一块网格，免得卡死
            try:
                geo, bad = _build(pts, faces, mat, False)
                loose.extend(geo)
                stats["bad_faces"] += bad
            except Exception as ex:
                log("网格失败 %s：%s" % (mname, ex))
                stats["fail_groups"] += 1
            continue
        for comp in comps:
            try:
                geo, bad = _build(pts, comp, mat, len(comp) >= 4)
                stats["bad_faces"] += bad
            except Exception as ex:
                log("建几何失败 %s：%s" % (mname, ex))
                stats["fail_groups"] += 1
                continue
            for g in geo:
                if isinstance(g, DB.Solid) and g.Volume > 1e-9:
                    solids.append(g)
                else:
                    loose.append(g)
        for s in _union(solids):
            pieces = [s]
            for attempt in (0, 1):
                left = []
                for one in pieces:
                    try:
                        ff = DB.FreeFormElement.Create(fdoc, one)
                        p = ff.get_Parameter(DB.BuiltInParameter.MATERIAL_ID_PARAM)
                        if p is not None and not p.IsReadOnly and mat != DB.ElementId.InvalidElementId:
                            p.Set(mat)
                        made.append((ff, mname))
                        stats["solids"] += 1
                    except Exception as ex:
                        left.append((one, ex))
                if not left:
                    break
                if attempt == 0:
                    # 合并后的实体有好几块互不相连时，拆开再试
                    pieces = []
                    for one, _ex in left:
                        try:
                            pieces.extend(DB.SolidUtils.SplitVolumes(one))
                        except Exception:
                            loose.append(one)
                else:
                    for one, ex in left:
                        log("实体建族失败，改成网格：%s" % ex)
                        loose.append(one)
    if loose:
        ds = None
        try:
            ds = DB.DirectShape.CreateElement(fdoc, thl_make_eid(DB.BuiltInCategory.OST_GenericModel))
            ok = []
            try:
                ds.SetShape(List[DB.GeometryObject](loose))
                ok = loose
            except Exception:
                # 有个别坏块时逐块试，能放的放进去
                for g in loose:
                    try:
                        if ds.IsValidShape(List[DB.GeometryObject]([g])):
                            ok.append(g)
                    except Exception:
                        pass
                if ok:
                    ds.SetShape(List[DB.GeometryObject](ok))
            if ok:
                stats["meshes"] += len(ok)
                made.append((ds, None))
            else:
                fdoc.Delete(ds.Id)
        except Exception as ex:
            log("网格形状失败：%s" % ex)
            stats["fail_groups"] += 1
            if ds is not None:
                try:
                    fdoc.Delete(ds.Id)
                except Exception:
                    pass
    return made


def bind_materials(fdoc, made):
    """每种材质做一个族参数「材质 - xxx」，关联到用这种材质的实体：载入项目后在族类型里就能换材质。"""
    fm = fdoc.FamilyManager
    spec = material_spec()
    params = {}
    for el, mname in made:
        if mname is None or not isinstance(el, DB.FreeFormElement):
            continue
        pn = clean_param_name("材质 - %s" % (mname or "默认"))
        if pn not in params:
            params[pn] = add_family_param(fm, pn, spec, False, "Materials")
        fp = params[pn]
        p = el.get_Parameter(DB.BuiltInParameter.MATERIAL_ID_PARAM)
        if fp is None or p is None:
            continue
        try:
            fm.AssociateElementParameterToFamilyParameter(p, fp)
        except Exception as ex:
            log("材质参数关联失败：%s" % ex)
    return params


def write_params(fdoc, item_name, params, types, extra, mat_params, mats_by_param):
    """写文字族参数：types 有就建多个类型，否则建一个和族同名的类型。"""
    fm = fdoc.FamilyManager
    allkeys = []
    for k in list(params) + [k for t in types for k in t["params"]] + list(extra):
        if k not in allkeys:
            allkeys.append(k)
    fps = {}
    for k in allkeys:
        fp = add_family_param(fm, k, thl_spec("Text"), False, "IdentityData" if k in extra else "Data")
        if fp is not None:
            fps[k] = fp
    tlist = types or [{"name": item_name, "params": {}}]
    used = set()
    for i, t in enumerate(tlist):
        tname = unique_name(clean_param_name(t["name"]) or item_name, used)
        try:
            if i == 0 and fm.CurrentType is not None:
                fm.RenameCurrentType(tname)
            else:
                fm.NewType(tname)
        except Exception:
            try:
                fm.NewType(tname)
            except Exception as ex:
                log("建类型失败 %s：%s" % (tname, ex))
                continue
        vals = dict(extra)
        vals.update(params)
        vals.update(t["params"])
        for k, v in vals.items():
            fp = fps.get(k)
            if fp is None:
                continue
            try:
                fm.Set(fp, "%s" % v)
            except Exception:
                pass
        for pn, fp in mat_params.items():
            mid = mats_by_param.get(pn)
            if fp is not None and mid is not None and mid != DB.ElementId.InvalidElementId:
                try:
                    fm.Set(fp, mid)
                except Exception:
                    pass


def first_view(fdoc):
    for v in DB.FilteredElementCollector(fdoc).OfClass(DB.View):
        try:
            if not v.IsTemplate and v.ViewType in (DB.ViewType.FloorPlan, DB.ViewType.ThreeD, DB.ViewType.EngineeringPlan):
                return v
        except Exception:
            continue
    return None


def native_import(fdoc, path):
    """.skp / .3dm 用 Revit 自带的导入（3dm 要 2022+）→ ImportInstance 或 None。"""
    ext = os.path.splitext(path)[1].lower()
    view = first_view(fdoc)
    if ext == ".skp":
        opts = DB.SKPImportOptions()
    else:
        if not hasattr(DB, "ImportOptions3DM"):
            raise RuntimeError("这个 Revit 版本不能直接读 .3dm（Revit 2022 起才支持）。请在犀牛里运行天河落导出脚本，导出成导出包再转。")
        opts = DB.ImportOptions3DM()
    try:
        opts.Unit = DB.ImportUnit.Default
    except Exception:
        pass
    try:
        opts.Placement = DB.ImportPlacement.Origin
    except Exception:
        pass
    res = fdoc.Import(path, opts, view)
    eid = None
    if isinstance(res, tuple):
        eid = res[-1] if not isinstance(res[-1], bool) else None
    elif isinstance(res, DB.ElementId):
        eid = res
    if eid is None or eid == DB.ElementId.InvalidElementId:
        for imp in DB.FilteredElementCollector(fdoc).OfClass(DB.ImportInstance):
            eid = imp.Id
    return fdoc.GetElement(eid) if eid is not None else None


def import_to_mesh(fdoc, imp):
    """把导入实例里的几何拆成三角形 → (毫米顶点, {(材质名,): 三角形}, {材质名: (rgb, alpha)})。"""
    verts, index, groups, colors = [], {}, {}, {}
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine

    def vid(p):
        key = (round(p.X / FT, 3), round(p.Y / FT, 3), round(p.Z / FT, 3))
        i = index.get(key)
        if i is None:
            i = len(verts)
            index[key] = i
            verts.append(key)
        return i

    def mat_name(mid):
        try:
            m = fdoc.GetElement(mid)
            if m is not None:
                if m.Name not in colors:
                    c = m.Color
                    colors[m.Name] = ((c.Red, c.Green, c.Blue) if c.IsValid else (200, 200, 200), 1.0 - m.Transparency / 100.0)
                return m.Name
        except Exception:
            pass
        return "默认"

    def add_mesh(mesh, mname):
        lst = groups.setdefault(mname, [])
        for k in range(mesh.NumTriangles):
            t = mesh.get_Triangle(k)
            ids = (vid(t.get_Vertex(0)), vid(t.get_Vertex(1)), vid(t.get_Vertex(2)))
            if len(set(ids)) == 3:
                lst.append(ids)

    def walk(geo):
        for g in geo:
            if isinstance(g, DB.GeometryInstance):
                walk(g.GetInstanceGeometry())
            elif isinstance(g, DB.Mesh):
                add_mesh(g, mat_name(g.MaterialElementId))
            elif isinstance(g, DB.Solid) and g.Faces.Size > 0:
                for f in g.Faces:
                    try:
                        add_mesh(f.Triangulate(), mat_name(f.MaterialElementId))
                    except Exception:
                        pass

    walk(imp.get_Geometry(opt))
    return verts, dict((g, f) for g, f in groups.items() if f), colors


def remove_import(fdoc, imp):
    try:
        tid = imp.GetTypeId()
        fdoc.Delete(imp.Id)
        if tid is not None and tid != DB.ElementId.InvalidElementId:
            try:
                fdoc.Delete(tid)
            except Exception:
                pass
    except Exception as ex:
        log("删导入实例失败：%s" % ex)


# ------------------------------------------------------------------ 一个模型 → 一个族
def convert_one(doc, template, job, out_dir, used_names):
    """job: {'name','kind':'mesh'|'native','path', 'mesh':{v,groups}, 'mtl':{...}, 'scale', 'y_up', 'params','types','category','source'}
    → (rfa 路径, 统计)。"""
    stats = {"solids": 0, "meshes": 0, "bad_faces": 0, "fail_groups": 0, "kept_import": False}
    app = doc.Application
    fdoc = app.NewFamilyDocument(template)
    try:
        t = DB.Transaction(fdoc, "模型转族")
        t.Start()
        try:
            set_category(fdoc, job["category"])
            mats = MatCache(fdoc)
            if job["kind"] == "native":
                imp = native_import(fdoc, job["path"])
                if imp is None:
                    raise RuntimeError("Revit 没能导入这个文件（版本太新或文件损坏）。可以在 SU/犀牛里用天河落导出脚本导出再转。")
                fdoc.Regenerate()
                verts, groups, colors = import_to_mesh(fdoc, imp)
                if verts:
                    verts = transform_verts([(x, y, z) for x, y, z in verts], 1.0, False, True)
                    mids = dict((g, mats.get(g, colors.get(g, ((200, 200, 200), 1.0))[0], colors.get(g, ((200, 200, 200), 1.0))[1])) for g in groups)
                    made = build_geometry(fdoc, verts, groups, mids, stats)
                    if made:
                        remove_import(fdoc, imp)
                    else:
                        stats["kept_import"] = True
                else:
                    stats["kept_import"] = True
                    made = []
            else:
                verts = transform_verts(job["mesh"]["v"], job["scale"], job["y_up"], job.get("center", True))
                verts, groups = weld(verts, job["mesh"]["groups"])
                mtl = job.get("mtl") or {}
                mids = {}
                for g in groups:
                    m = mtl.get(g) or {}
                    mids[g] = mats.get(g or "默认", m.get("rgb"), m.get("alpha", 1.0))
                made = build_geometry(fdoc, verts, groups, mids, stats)
            mat_params = bind_materials(fdoc, made)
            mats_by_param = {}
            for el, mname in made:
                if mname is not None:
                    mats_by_param[clean_param_name("材质 - %s" % (mname or "默认"))] = mats.ids.get((mname or "默认").strip()[:60] or "默认")
            extra = {"来源文件": job.get("source_file") or os.path.basename(job.get("path") or ""),
                     "来源软件": job.get("source") or "", "外形尺寸": size_text(verts) if verts else ""}
            write_params(fdoc, job["name"], job.get("params") or {}, job.get("types") or [], extra, mat_params, mats_by_param)
            t.Commit()
        except Exception:
            t.RollBack()
            raise
        name = unique_name(safe_filename(job["name"]), used_names)
        path = os.path.join(out_dir, name + ".rfa")
        k = 2
        while os.path.exists(path):
            path = os.path.join(out_dir, "%s (%d).rfa" % (name, k))
            k += 1
        so = DB.SaveAsOptions()
        so.OverwriteExistingFile = True
        fdoc.SaveAs(path, so)
        return path, stats
    finally:
        try:
            fdoc.Close(False)
        except Exception:
            pass


# ------------------------------------------------------------------ 读输入
def read_text_file(p):
    with io.open(p, "rb") as f:
        raw = f.read()
    for enc in ("utf-8-sig", "gbk", "latin-1"):
        try:
            return raw.decode(enc)
        except Exception:
            continue
    return raw.decode("latin-1", "ignore")


def mesh_job_from_file(path):
    ext = os.path.splitext(path)[1].lower()
    name = os.path.splitext(os.path.basename(path))[0]
    if ext == ".obj":
        mesh = parse_obj(read_text_file(path))
        mtl = {}
        for m in mesh["mtllib"]:
            mp = os.path.join(os.path.dirname(path), m)
            if os.path.isfile(mp):
                mtl.update(parse_mtl(read_text_file(mp)))
    else:
        with io.open(path, "rb") as f:
            mesh = stl_to_mesh(parse_stl(f.read()))
        mtl = {}
    return {"name": name, "kind": "mesh", "path": path, "mesh": mesh, "mtl": mtl, "params": {}, "types": [],
            "source": ext[1:].upper()}


def jobs_from_pack(folder):
    mp = os.path.join(folder, "manifest.json")
    items, info = read_manifest(read_text_file(mp))
    jobs = []
    for it in items:
        op = os.path.join(folder, it["obj"])
        if not os.path.isfile(op):
            log("导出包缺文件：%s" % op)
            continue
        job = mesh_job_from_file(op)
        job.update({"name": it["name"], "params": it["params"], "types": it["types"], "scale": UNIT_MM[info["unit"]],
                    "y_up": info["up"] == "y", "source": {"sketchup": "SketchUp", "rhino": "犀牛 Rhino", "revit": "Revit"}.get(info["source"], info["source"]),
                    "source_file": it.get("source_file") or info.get("file") or "", "pack_category": it.get("category"),
                    "center": info.get("origin") not in ("component", "family")})
        jobs.append(job)
    return jobs, info


# ------------------------------------------------------------------ 高版本族 → 通用包
def family_to_pack(fdoc, out_dir, name, bic_name):
    """族文档的几何（精细）+ 每个类型的参数值 → out_dir 里的 obj/mtl，返回 manifest 条目。"""
    verts, index, groups, colors = [], {}, {}, {}
    opt = DB.Options()
    opt.DetailLevel = DB.ViewDetailLevel.Fine

    def vid(p):
        key = (round(p.X / FT, 3), round(p.Y / FT, 3), round(p.Z / FT, 3))
        i = index.get(key)
        if i is None:
            i = len(verts)
            index[key] = i
            verts.append(key)
        return i

    def mname(mid):
        try:
            m = fdoc.GetElement(mid)
            if m is not None:
                c = m.Color
                colors[m.Name] = ((c.Red, c.Green, c.Blue) if c.IsValid else (200, 200, 200), 1.0 - m.Transparency / 100.0)
                return m.Name
        except Exception:
            pass
        return "默认"

    def add(mesh, mn):
        lst = groups.setdefault(mn, [])
        for k in range(mesh.NumTriangles):
            t = mesh.get_Triangle(k)
            ids = (vid(t.get_Vertex(0)), vid(t.get_Vertex(1)), vid(t.get_Vertex(2)))
            if len(set(ids)) == 3:
                lst.append(ids)

    def walk(geo):
        for g in geo:
            if isinstance(g, DB.GeometryInstance):
                walk(g.GetInstanceGeometry())
            elif isinstance(g, DB.Mesh):
                add(g, mname(g.MaterialElementId))
            elif isinstance(g, DB.Solid):
                for f in g.Faces:
                    try:
                        add(f.Triangulate(), mname(f.MaterialElementId))
                    except Exception:
                        pass

    for el in DB.FilteredElementCollector(fdoc).WhereElementIsNotElementType():
        try:
            cat = el.Category
            if cat is None or cat.CategoryType != DB.CategoryType.Model:
                continue
            if isinstance(el, (DB.ReferencePlane, DB.ModelCurve)):
                continue
            geo = el.get_Geometry(opt)
            if geo is not None:
                walk(geo)
        except Exception:
            continue
    fm = fdoc.FamilyManager
    types = []
    for ft in fm.Types:
        vals = {}
        for fp in fm.Parameters:
            try:
                n = fp.Definition.Name
                v = None
                try:
                    v = ft.AsValueString(fp)
                except Exception:
                    v = None
                if v is None:
                    v = ft.AsString(fp)
                if v not in (None, ""):
                    vals[n] = v
            except Exception:
                continue
        types.append({"name": ft.Name, "params": vals})
    base = safe_filename(name)
    obj_name, mtl_name = base + ".obj", base + ".mtl"
    mats = dict((n, (c[0][0], c[0][1], c[0][2], c[1])) for n, c in colors.items())
    mats.setdefault("默认", (200, 200, 200, 1.0))
    with io.open(os.path.join(out_dir, obj_name), "w", encoding="utf-8") as f:
        f.write(obj_text(verts, groups, mtl_name))
    with io.open(os.path.join(out_dir, mtl_name), "w", encoding="utf-8") as f:
        f.write(mtl_text(mats))
    return {"name": name, "obj": obj_name, "category": bic_name or "", "types": types, "params": {},
            "source_file": name + ".rfa"}, len(verts)


def bic_name_of(fdoc):
    try:
        b = thl_bic(fdoc.OwnerFamily.FamilyCategory)
        return str(b) if b is not None else ""
    except Exception:
        return ""


def export_packs(doc, cfg):
    out = forms.pick_folder(title="通用包存到哪个文件夹（会在里面建 manifest.json 和 obj 文件）")
    if not out:
        return
    items = []
    if doc.IsFamilyDocument:
        it, n = family_to_pack(doc, out, doc.Title.replace(".rfa", ""), bic_name_of(doc))
        items.append(it)
    else:
        fams = [f for f in DB.FilteredElementCollector(doc).OfClass(DB.Family) if f.IsEditable and not f.IsInPlace]
        by = {}
        for f in fams:
            try:
                c = f.FamilyCategory.Name
            except Exception:
                c = "其他"
            by["%s ｜ %s" % (c, f.Name)] = f
        picked = forms.SelectFromList.show(sorted(by), title="勾选要导出成通用包的族", button_name="导出", multiselect=True)
        if not picked:
            return
        with forms.ProgressBar(title="正在导出 {value}/{max_value} …", cancellable=True) as pb:
            for k, lab in enumerate(picked):
                if pb.cancelled:
                    break
                pb.update_progress(k, len(picked))
                fdoc = None
                try:
                    fdoc = doc.EditFamily(by[lab])
                    it, n = family_to_pack(fdoc, out, by[lab].Name, bic_name_of(fdoc))
                    items.append(it)
                except Exception as ex:
                    log("导出失败 %s：%s" % (lab, ex))
                finally:
                    if fdoc is not None:
                        try:
                            fdoc.Close(False)
                        except Exception:
                            pass
    man = {"format": PACK_FORMAT, "version": 1, "source": "revit", "source_version": doc.Application.VersionNumber,
           "unit": "mm", "up": "z", "origin": "family", "items": items}
    with io.open(os.path.join(out, "manifest.json"), "w", encoding="utf-8") as f:
        f.write(json.dumps(man, ensure_ascii=False, indent=1))
    forms.alert("导出了 %d 个族到：\n%s\n\n把这个文件夹拷到低版本 Revit 的电脑上，运行「SU/犀牛转族」→「选导出包文件夹」就能重建。\n"
                "几何形状、材质颜色和各类型的参数值会保留；尺寸驱动、可见性开关等参数化逻辑不会保留。" % (len(items), out), title=TITLE)


def save_exporters():
    out = forms.pick_folder(title="把 SketchUp / 犀牛导出脚本存到哪个文件夹")
    if not out:
        return
    p1 = os.path.join(out, "thl_su_export.rb")
    p2 = os.path.join(out, "thl_rhino_export.py")
    with io.open(p1, "w", encoding="utf-8", newline="\n") as f:
        f.write(SU_EXPORTER_RB)
    with io.open(p2, "w", encoding="utf-8", newline="\n") as f:
        f.write(RHINO_EXPORTER_PY)
    forms.alert("已保存：\n%s\n%s\n\n" % (p1, p2) + EXPORTER_HELP, title=TITLE)


# ------------------------------------------------------------------ 主流程
def run_convert(doc, cfg, jobs, ask_unit):
    template = find_template(doc, cfg)
    if not template:
        forms.alert("找不到「公制常规模型」族样板。请在 Revit 的选项 → 文件位置里设置族样板文件夹，或安装族样板后再试。", title=TITLE)
        return
    need_cat = any(not j.get("pack_category") for j in jobs)
    cat = cfg.get("cat", "OST_GenericModel")
    if need_cat:
        cat = ask_category(cfg)
        if not cat:
            return
    if ask_unit:
        sample = []
        for j in jobs:
            if j["kind"] == "mesh" and j.get("scale") is None:
                sample = j["mesh"]["v"]
                break
        if sample:
            ua = ask_unit_axis(sample)
            if ua is None:
                return
            for j in jobs:
                if j["kind"] == "mesh" and j.get("scale") is None:
                    j["scale"], j["y_up"] = ua
    after = ask_after(doc, cfg)
    if after is None:
        return
    out = forms.pick_folder(title="转好的 .rfa 存到哪个文件夹")
    if not out:
        return
    cfg["out_dir"] = out
    save_cfg(cfg)
    done, fails, notes = [], [], []
    used = set()
    with forms.ProgressBar(title="正在转换 {value}/{max_value} …（大模型会慢一些）", cancellable=True) as pb:
        for k, j in enumerate(jobs):
            if pb.cancelled:
                break
            pb.update_progress(k, len(jobs))
            pc = j.get("pack_category") or ""
            j["category"] = pc if pc.startswith("OST_") else cat
            try:
                path, st = convert_one(doc, template, j, out, used)
                done.append((j, path))
                tip = "实体 %d 个" % st["solids"]
                if st["meshes"]:
                    tip += "，不封闭的网格 %d 块" % st["meshes"]
                if st["kept_import"]:
                    tip += "，保留为导入几何（没能转成原生实体）"
                notes.append("%s：%s" % (j["name"], tip))
            except Exception as ex:
                fails.append("%s（%s）" % (j["name"], ex))
        pb.update_progress(len(jobs), len(jobs))
    loaded, up_ok, up_fail = 0, 0, []
    if done and after["load"] and not doc.IsFamilyDocument:
        t = DB.Transaction(doc, "载入转换的族")
        t.Start()
        try:
            for j, p in done:
                try:
                    ref = clr.Reference[DB.Family]()
                    if doc.LoadFamily(p, ref):
                        loaded += 1
                except Exception as ex:
                    fails.append("%s（载入失败：%s）" % (j["name"], ex))
            t.Commit()
        except Exception:
            t.RollBack()
            raise
    if done and after["upload"]:
        for j, p in done:
            meta = {"plugin": "model-to-family", "source": j.get("source") or "", "source_file": j.get("source_file") or os.path.basename(j.get("path") or "")}
            ok, res = zu_upload(p, os.path.basename(p), {"meta": json.dumps(meta, ensure_ascii=False),
                                                          "description": "由「SU/犀牛转族」从 %s 模型转换" % (j.get("source") or "")})
            if ok:
                up_ok += 1
            else:
                up_fail.append("%s（%s）" % (j["name"], res))
    msg = ["转成 %d 个族，失败 %d 个。保存在：%s" % (len(done), len(fails), out)]
    if after["load"]:
        msg.append("载入当前项目 %d 个（Ctrl+Z 可撤销载入）。" % loaded)
    if after["upload"]:
        msg.append("上传族库 %d 个%s。" % (up_ok, "，失败 %d 个" % len(up_fail) if up_fail else ""))
    if notes:
        msg.append("")
        msg.extend(notes[:15])
    if fails or up_fail:
        msg.append("")
        msg.extend((fails + up_fail)[:15])
    msg.append("")
    msg.append("转出来的族：形状是固定的实体，可在族编辑器里移动、删除、改可见性；材质在族类型的「材质 - xxx」参数里换。")
    forms.alert("\n".join(msg), title=TITLE)


def convert_main():
    doc = revit.doc
    cfg = load_cfg()
    ver = int(doc.Application.VersionNumber)
    opts = ["选模型文件（.skp .3dm .obj .stl，可多选）", "选 SU/犀牛导出包文件夹（带参数）",
            "把族导出为通用包（给低版本 Revit 重建用）", "获取 SketchUp / 犀牛导出脚本"]
    pick = forms.CommandSwitchWindow.show(opts, message="把 SU / 犀牛 / 3D 模型转成能编辑的 Revit 族。\n"
                                                         ".3dm 直接转需要 Revit 2022 及以上（当前 %d）；要带上 SU/犀牛里的属性参数，请先用导出脚本导出成导出包。" % ver)
    if not pick:
        return
    if pick.startswith("获取"):
        save_exporters()
        return
    if pick.startswith("把族导出"):
        export_packs(doc, cfg)
        save_cfg(cfg)
        return
    jobs, ask_unit = [], False
    if pick.startswith("选模型文件"):
        files = pick_files(cfg, "选择要转成族的模型文件", "3D 模型|*.skp;*.3dm;*.obj;*.stl|SketchUp|*.skp|犀牛|*.3dm|OBJ|*.obj|STL|*.stl")
        if not files:
            return
        for p in files:
            ext = os.path.splitext(p)[1].lower()
            name = os.path.splitext(os.path.basename(p))[0]
            if ext in NATIVE_EXTS:
                if ext == ".3dm" and not hasattr(DB, "ImportOptions3DM"):
                    forms.alert("Revit %d 不能直接读 .3dm（2022 起才支持）。\n请在犀牛里运行天河落导出脚本（本插件「获取 SketchUp / 犀牛导出脚本」），导出成导出包再转。" % ver, title=TITLE)
                    continue
                jobs.append({"name": name, "kind": "native", "path": p, "params": {}, "types": [],
                             "source": "SketchUp" if ext == ".skp" else "犀牛 Rhino"})
            elif ext in MESH_EXTS:
                try:
                    j = mesh_job_from_file(p)
                except Exception as ex:
                    forms.alert("读不了 %s：%s" % (p, ex), title=TITLE)
                    continue
                if not j["mesh"]["groups"]:
                    forms.alert("%s 里没有面。" % os.path.basename(p), title=TITLE)
                    continue
                j["scale"] = None
                jobs.append(j)
                ask_unit = True
            else:
                forms.alert("不支持 %s。FBX/DAE/3DS 请先在原软件里另存为 OBJ。" % ext, title=TITLE)
        save_cfg(cfg)
    else:
        folder = forms.pick_folder(title="选择导出包文件夹（里面有 manifest.json）")
        if not folder:
            return
        try:
            jobs, info = jobs_from_pack(folder)
        except Exception as ex:
            forms.alert("读导出包失败：%s" % ex, title=TITLE)
            return
        if not jobs:
            forms.alert("导出包里没有能转的模型。", title=TITLE)
            return
        labels = dict(("%s（%d 个参数%s）" % (j["name"], len(j["params"]), "，%d 个类型" % len(j["types"]) if j["types"] else ""), j) for j in jobs)
        if len(jobs) > 1:
            sel = forms.SelectFromList.show(sorted(labels), title="勾选要转的模型（来自 %s）" % (info.get("source") or "导出包"),
                                            button_name="下一步", multiselect=True)
            if not sel:
                return
            jobs = [labels[s] for s in sel]
    if not jobs:
        return
    run_convert(doc, cfg, jobs, ask_unit)


# ---- 上传 ----
def _up_cfg_path():
    return script.get_universal_data_file("project-family-upload", "json")


def up_load_cfg():
    d = {"author": "", "last_dir": ""}
    try:
        with io.open(_up_cfg_path(), "r", encoding="utf-8") as f:
            d.update(json.load(f))
    except Exception:
        pass
    return d


def up_save_cfg(d):
    try:
        with io.open(_up_cfg_path(), "w", encoding="utf-8") as f:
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
        forms.alert("项目里没有可以导出的可载入族（内建族无法导出）。", title=UP_TITLE)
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
        forms.alert("这个文件夹里没有 .rfa 族文件。", title=UP_TITLE)
        return None, None
    labels = {folder_label(p, root): p for p in paths}
    keys = sorted(labels)
    picked = forms.SelectFromList.show(keys, title="勾选要上传的族（共 %d 个%s）" % (len(keys), "，只列前 %d 个" % MAX_LIST if len(paths) >= MAX_LIST else ""),
                                       button_name="下一步", multiselect=True)
    if not picked:
        return None, None
    return [labels[k] for k in picked], root


def upload_main():
    doc = revit.doc
    cfg = up_load_cfg()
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
    author = forms.ask_for_string(default=cfg.get("author", ""), prompt="署名（显示在族库里，可留空匿名）", title=UP_TITLE)
    if author is None:
        return
    cfg["author"] = author.strip()[:40]
    up_save_cfg(cfg)
    note = ""
    if project_items:
        note = ("\n\n版本提示：从项目导出的族会存成 Revit %s 版，%s 以前的 Revit 打不开（Revit 只能升级不能降级）。"
                "想让更多人能用，可以在低版本 Revit 里上传。" % (ver, ver))
    if not forms.alert("将上传 %d 个族到 zu.tianheluo.com，所有人都能下载。\n含公司保密内容的族请不要上传。%s" % (n, note),
                       title=UP_TITLE, yes=True, no=True):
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
                    path = os.path.join(tmpdir, fam_filename(name) + ".rfa")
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
    forms.alert(summary_text(new, dup, fail, cancelled, ZU_BASE), title=UP_TITLE)


# ---- 搜索载入 ----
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


def cloud_main():
    doc = revit.doc
    ver = doc.Application.VersionNumber
    try:
        cats = zu_get_json("/api/categories")
    except Exception as ex:
        forms.alert("连不上族库 %s：\n%s" % (ZU_BASE, ex), title=CLOUD_TITLE)
        return
    counts = cats.get("counts", {})
    discs = ["全部专业（%d）" % cats.get("total", 0)] + ["%s（%d）" % (d, counts.get(d, 0))
                                                     for d in cats.get("disciplines", []) if counts.get(d) and d != "源模型"]
    d = forms.SelectFromList.show(discs, title="选专业", button_name="下一步")
    if not d:
        return
    disc = "" if d.startswith("全部专业") else d.rsplit("（", 1)[0]
    kw = forms.ask_for_string(default="", prompt="关键字（族名、类别、参数都能搜；空格分隔多个；留空列出全部）", title=CLOUD_TITLE)
    if kw is None:
        return
    try:
        res = zu_get_json("/api/families?" + zu_query({"q": kw.strip(), "disc": disc, "maxver": ver,
                                                         "kind": "family", "sort": "hot", "size": 200}))
    except Exception as ex:
        forms.alert("查询失败：%s" % ex, title=CLOUD_TITLE)
        return
    items = res.get("items", [])
    if not items:
        forms.alert("没找到 Revit %s 能打开的族。换个关键字试试，或去 %s 看看。" % (ver, ZU_BASE), title=CLOUD_TITLE)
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
            local = os.path.join(tmpdir, fam_filename(it.get("name")) + ".rfa")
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
    forms.alert(msg, title=CLOUD_TITLE)


# ============================================================
# 入口：一个按钮，先选做什么
# ============================================================
ACTIONS = [("从云族库搜索载入族", "cloud"), ("把族批量上传到云族库", "upload"),
           ("SU / 犀牛 / 3D 模型转成族（也可导出通用包降版本）", "convert")]


def main():
    pick = forms.CommandSwitchWindow.show([a for a, _ in ACTIONS],
                                          message="天河落云族库 zu.tianheluo.com：要做什么？")
    if not pick:
        return
    act = dict(ACTIONS)[pick]
    if act == "cloud":
        cloud_main()
    elif act == "upload":
        upload_main()
    else:
        convert_main()


if __name__ == "__main__":
    main()
