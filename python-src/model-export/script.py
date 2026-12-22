# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "IFC 与三维\n格式批量导出"
__author__ = "tianheluo"
__doc__ = ("把多个三维视图、或一批 .rvt 文件，一次导出成 IFC、GLB、OBJ、STL、FBX、SAT。\n"
           "IFC 可选 2x3 / 4 等版本、基本工程量、属性集；GLB 带材质颜色，还能让每个构件单独成节点并带 ID、族类型、楼层，给网页和 Unity 用。\n"
           "批量导文件时在后台分离打开、导完关闭，不保存原文件。只读，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import json
import re
import struct
from array import array

FORMATS = ["IFC", "GLB", "OBJ", "STL", "FBX", "SAT", "STEP"]
# (IFCVersion 枚举名, 显示)；这个 Revit 版本没有的不列
IFC_VERSIONS = [("IFC2x3CV2", "IFC 2x3 协调视图 2.0（最通用）"), ("IFC4RV", "IFC 4 参照视图"),
                ("IFC4DTV", "IFC 4 设计传递视图"), ("IFC4x3", "IFC 4.3"), ("IFC2x3", "IFC 2x3 协调视图")]


def safe_name(name):
    return re.sub(r'[\\/:*?"<>|{}\x00-\x1f]', "_", name or "").strip(" .") or "未命名"


def out_names(model, views):
    """导出文件名（不带扩展名）：模型_视图；清理后重名的加 (2)。"""
    out, used = [], set()
    for v in views:
        base = safe_name(model + "_" + v if v else model)
        n, k = base, 2
        while n.lower() in used:
            n = "%s(%d)" % (base, k)
            k += 1
        used.add(n.lower())
        out.append(n)
    return out


def _normal(c, i):
    ax, ay, az = c[i + 3] - c[i], c[i + 4] - c[i + 1], c[i + 5] - c[i + 2]
    bx, by, bz = c[i + 6] - c[i], c[i + 7] - c[i + 1], c[i + 8] - c[i + 2]
    n = (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx)
    L = (n[0] * n[0] + n[1] * n[1] + n[2] * n[2]) ** 0.5
    return (n[0] / L, n[1] / L, n[2] / L) if L > 1e-20 else (0.0, 0.0, 1.0)


def stl_bytes(groups, scale):
    """二进制 STL（所有构件合成一个网格）。groups 同 wv_mesh：{(类别, r, g, b, a): (坐标平铺, 构件序号)}，坐标米。"""
    parts = []
    n = 0
    pk = struct.Struct("<12fH")
    for key in sorted(groups):
        c = groups[key][0]
        for i in range(0, len(c), 9):
            v = [x * scale for x in c[i:i + 9]]
            parts.append(pk.pack(*(list(_normal(c, i)) + v + [0])))
            n += 1
    return b"\x00" * 80 + struct.pack("<I", n) + b"".join(parts)


def _runs(es):
    """构件序号列表 → 连续段 [(构件序号, 起, 止)]（导出时同一构件的三角面是连着的）。"""
    out, s = [], 0
    for i in range(1, len(es) + 1):
        if i == len(es) or es[i] != es[s]:
            out.append((es[s], s, i))
            s = i
    return out


def obj_text(groups, cats, elems, mtl_name, scale, y_up):
    """→ (obj 文本, mtl 文本)。每个构件一个 g 组（类别_ID），材质按颜色分。"""
    o = ["# Tianheluo", "mtllib " + mtl_name]
    m, mats = ["# Tianheluo"], {}
    nv = 0
    for key in sorted(groups):
        c, es = groups[key]
        rgba = key[1:]
        if rgba not in mats:
            mats[rgba] = "mat_%d" % (len(mats) + 1)
            m.append("newmtl %s\nKd %.4f %.4f %.4f\nd %.3f\nillum 1" % ((mats[rgba],) + tuple(rgba)))
        o.append("usemtl " + mats[rgba])
        for ei, a, b in _runs(es):
            o.append("g %s_%s" % (re.sub(r"\s+", "_", cats[elems[ei][1]]), elems[ei][0]))
            ix = {}
            faces = []
            for t in range(a, b):
                f = []
                for k in range(3):
                    p = t * 9 + k * 3
                    x, y, z = c[p] * scale, c[p + 1] * scale, c[p + 2] * scale
                    v = "v %.5f %.5f %.5f" % ((x, z, -y) if y_up else (x, y, z))
                    if v not in ix:
                        nv += 1
                        ix[v] = nv
                        o.append(v)
                    f.append(ix[v])
                if f[0] != f[1] and f[1] != f[2] and f[0] != f[2]:
                    faces.append("f %d %d %d" % tuple(f))
            o += faces
    return "\n".join(o) + "\n", "\n".join(m) + "\n"


def glb_bytes(groups, cats, elems, per_elem):
    """→ glb（glTF 2.0 二进制）。单位米、Y 朝上（场景根节点旋转）。
    per_elem：每个构件一个节点，extras 带 id / category / type / level / mark；否则每个类别一个节点。"""
    chunks, views, accs, mats, mat_ix = [], [], [], [], {}
    size = [0]
    prims = {}          # 节点键 → [图元]

    def add(arr, count, typ, lo, hi):
        raw = arr.tobytes()
        views.append({"buffer": 0, "byteOffset": size[0], "byteLength": len(raw), "target": 34962})
        chunks.append(raw)
        size[0] += len(raw)
        a = {"bufferView": len(views) - 1, "componentType": 5126, "count": count, "type": typ}
        if lo is not None:
            a["min"], a["max"] = lo, hi
        accs.append(a)
        return len(accs) - 1

    for key in sorted(groups):
        c, es = groups[key]
        if not es:
            continue
        rgba = key[1:]
        if rgba not in mat_ix:
            mat_ix[rgba] = len(mats)
            # 颜色按 sRGB 存的，glTF 要线性值
            lin = [round(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4, 5) for x in rgba[:3]]
            mt = {"pbrMetallicRoughness": {"baseColorFactor": lin + [rgba[3]], "metallicFactor": 0.0, "roughnessFactor": 0.9},
                  "doubleSided": True}
            if rgba[3] < 0.999:
                mt["alphaMode"] = "BLEND"
            mats.append(mt)
        for nk, a, b in (_runs(es) if per_elem else [(key[0], 0, len(es))]):
            pos = array("f", c[a * 9:b * 9])
            nor = array("f")
            for t in range(a, b):
                n = _normal(c, t * 9)
                nor.extend(n + n + n)
            lo = [min(pos[k::3]) for k in range(3)]
            hi = [max(pos[k::3]) for k in range(3)]
            cnt = (b - a) * 3
            pi = add(pos, cnt, "VEC3", lo, hi)
            ni = add(nor, cnt, "VEC3", None, None)
            prims.setdefault(nk, []).append({"attributes": {"POSITION": pi, "NORMAL": ni}, "material": mat_ix[rgba]})
    nodes = [{"name": "model", "rotation": [-0.7071067811865475, 0.0, 0.0, 0.7071067811865476], "children": []}]
    meshes = []
    for nk in sorted(prims):
        meshes.append({"primitives": prims[nk]})
        nd = {"mesh": len(meshes) - 1}
        if per_elem:
            e = elems[nk]
            nd["name"] = "%s %s" % (e[2] or cats[e[1]], e[0])
            nd["extras"] = {"id": e[0], "category": cats[e[1]], "type": e[2], "level": e[3], "mark": e[4]}
        else:
            nd["name"] = cats[nk]
        nodes.append(nd)
        nodes[0]["children"].append(len(nodes) - 1)
    g = {"asset": {"version": "2.0", "generator": "Tianheluo"}, "scene": 0, "scenes": [{"nodes": [0]}], "nodes": nodes,
         "meshes": meshes, "materials": mats, "accessors": accs, "bufferViews": views, "buffers": [{"byteLength": size[0]}]}
    js = json.dumps(g, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    js += b" " * (-len(js) % 4)
    total = 12 + 8 + len(js) + 8 + size[0]
    return b"".join([struct.pack("<4sII", b"glTF", 2, total), struct.pack("<I4s", len(js), b"JSON"), js,
                     struct.pack("<I4s", size[0], b"BIN\x00")] + chunks)


# ============================================================
# Revit
# ============================================================
import io
import os
import time
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms, script
import System
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/wv_mesh.py
# @include _shared/form_fit.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py

import System.Windows.Forms as WF
import System.Drawing as SD

TITLE = "IFC 与三维格式批量导出"
BUDGETS = [(500000, "标准（每个视图最多 50 万个三角面）"), (2000000, "精细（最多 200 万个，较慢）"), (150000, "草图（最多 15 万个）")]
SCALES = [(1.0, "米"), (1000.0, "毫米"), (100.0, "厘米")]
DEF = {"ifc": True, "glb": False, "obj": False, "stl": False, "fbx": False, "sat": False, "step": False, "ver": "IFC2x3CV2",
       "ifc_view": True, "ifc_qty": True, "ifc_pset": True, "ifc_split": False, "ifc_shared": True,
       "budget": 500000, "scale": 1.0, "yup": True, "per": True, "view_name": "", "folder": ""}


def _store():
    return script.get_universal_data_file("model-export", "json")


def load_state():
    d = dict(DEF)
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


def ask_settings(st, batch):
    vers = [(k, t) for k, t in IFC_VERSIONS if hasattr(DB.IFCVersion, k)]
    fl = [dict(kind="header", label="导出格式（可多选）"),
          dict(key="ifc", label="IFC", kind="bool"), dict(key="glb", label="GLB（glTF，网页、Unity）", kind="bool"),
          dict(key="obj", label="OBJ（带材质 mtl）", kind="bool"), dict(key="stl", label="STL（3D 打印、仿真）", kind="bool"),
          dict(key="fbx", label="FBX（3ds Max，Revit 自带）", kind="bool"), dict(key="sat", label="SAT（ACIS 实体，Revit 自带）", kind="bool")]
    if hasattr(DB, "STEPExportOptions"):
        fl.append(dict(key="step", label="STEP（实体，Revit 自带）", kind="bool"))
    if batch:
        fl += [dict(kind="header", label="批量文件"),
               dict(key="view_name", label="按哪个三维视图导", hint="填三维视图名字（各文件里同名的）；留空用 {三维} / {3D} 或第一个三维视图")]
    fl += [dict(kind="header", label="IFC 选项"),
           dict(key="ver", label="IFC 版本", kind="choice", choices=vers),
           dict(key="ifc_view", label="导出范围", kind="bool", bool_text="只导视图里看得见的（不勾 = 整个模型）"),
           dict(key="ifc_qty", label="基本工程量", kind="bool", bool_text="写入长度、面积、体积"),
           dict(key="ifc_pset", label="属性集", kind="bool", bool_text="写入 Revit 参数和 IFC 通用属性集"),
           dict(key="ifc_split", label="墙柱按楼层拆分", kind="bool"),
           dict(key="ifc_shared", label="坐标", kind="bool", bool_text="用共享坐标（不勾 = 项目内部原点）"),
           dict(kind="header", label="GLB / OBJ / STL 选项"),
           dict(key="budget", label="精细程度", kind="choice", choices=BUDGETS),
           dict(key="per", label="GLB 构件节点", kind="bool", bool_text="每个构件一个节点，带 ID 和类型（不勾 = 按类别合并，更小）"),
           dict(key="scale", label="OBJ / STL 单位", kind="choice", choices=SCALES),
           dict(key="yup", label="OBJ 朝向", kind="bool", bool_text="Y 轴朝上（3ds Max、Blender 等默认导入设置）")]
    while True:
        v = su_fields_dialog(TITLE, "选好格式后点「保存」进入下一步，设置会记住。", fl, st, DEF)
        if v is None:
            return False
        st.update(v)
        if any(st.get(k.lower()) for k in FORMATS):
            return True
        forms.alert("至少选一种格式。", title=TITLE)


def views3d(doc):
    vs = [v for v in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not v.IsTemplate and not v.IsPerspective]
    vs.sort(key=lambda v: natural_key(v.Name))
    return vs


def export_ifc(doc, folder, name, view, st):
    o = DB.IFCExportOptions()
    o.FileVersion = getattr(DB.IFCVersion, st["ver"]) if hasattr(DB.IFCVersion, st["ver"]) else DB.IFCVersion.Default
    o.ExportBaseQuantities = bool(st["ifc_qty"])
    o.WallAndColumnSplitting = bool(st["ifc_split"])
    if st["ifc_view"] and view is not None:
        o.FilterViewId = view.Id
        o.AddOption("VisibleElementsOfCurrentView", "true")
    ps = "true" if st["ifc_pset"] else "false"
    o.AddOption("ExportInternalRevitPropertySets", ps)
    o.AddOption("ExportIFCCommonPropertySets", ps)
    o.AddOption("SitePlacement", "0" if st["ifc_shared"] else "3")      # 0 共享坐标，3 内部原点
    # IFC 导出要求有打开的事务；导完回滚，模型不留任何改动
    t = DB.Transaction(doc, "导出 IFC")
    t.Start()
    try:
        if not doc.Export(folder, name + ".ifc", o):
            raise Exception("Revit 没有导出成功")
    finally:
        if t.HasStarted() and not t.HasEnded():
            t.RollBack()
    return name + ".ifc"


def native_export(doc, folder, name, view, kind):
    if kind == "FBX":
        vs = DB.ViewSet()
        vs.Insert(view)
        ok = doc.Export(folder, name, vs, DB.FBXExportOptions())
    elif kind == "SAT":
        ok = doc.Export(folder, name, List[DB.ElementId]([view.Id]), DB.SATExportOptions())
    else:
        o = DB.STEPExportOptions()
        if hasattr(o, "ViewId"):
            o.ViewId = view.Id
        ok = doc.Export(folder, name, o)
    if not ok:
        raise Exception("Revit 没有导出成功")
    return name + {"FBX": ".fbx", "SAT": ".sat", "STEP": ".stp"}[kind]


def mesh_of(doc, view, budget):
    ex = Exporter(doc, view, budget)
    for e in DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType():
        try:
            ex.add(e)
        except Exception:
            pass
        if ex.truncated:
            break
    if not ex.elems:
        raise Exception("视图里没有可导出的模型构件")
    return ex


def put(path, data):
    with io.open(path, 'wb') as f:
        f.write(data)


def export_view(doc, folder, name, view, st, log, bad):
    """一个视图导出全部选中的格式；一种格式失败不影响其它。"""
    ex = None
    for kind in FORMATS:
        if not st.get(kind.lower()) or (kind == "STEP" and not hasattr(DB, "STEPExportOptions")):
            continue
        t0 = time.time()
        try:
            if kind == "IFC":
                fn = export_ifc(doc, folder, name, view, st)
            elif view is None:
                raise Exception("没有三维视图")
            elif kind in ("FBX", "SAT", "STEP"):
                fn = native_export(doc, folder, name, view, kind)
            else:
                if ex is None:
                    ex = mesh_of(doc, view, int(st["budget"]))
                    if ex.truncated:
                        bad.append("%s：三角面到上限，GLB/OBJ/STL 只含一部分构件，请换「精细」或用剖面框缩小范围" % name)
                fn = name + "." + kind.lower()
                p = os.path.join(folder, fn)
                if kind == "GLB":
                    put(p, glb_bytes(ex.groups, ex.cats, ex.elems, bool(st["per"])))
                elif kind == "STL":
                    put(p, stl_bytes(ex.groups, float(st["scale"])))
                else:
                    o, m = obj_text(ex.groups, ex.cats, ex.elems, name + ".mtl", float(st["scale"]), bool(st["yup"]))
                    put(p, o.encode("utf-8"))
                    put(os.path.join(folder, name + ".mtl"), m.encode("utf-8"))
            fp = os.path.join(folder, fn)
            size = human_size(os.path.getsize(fp)) if os.path.exists(fp) else "大小未知"
            log.append("%s（%s，%d 秒）" % (fn, size, time.time() - t0))
        except Exception as ex2:
            bad.append("%s 导 %s 失败：%s" % (name, kind, ("%s" % ex2).split("\n")[0][:140]))


def pick_out(st):
    folder = forms.pick_folder(title="导出到哪个文件夹（同名文件会被覆盖）")
    if folder:
        st["folder"] = folder
        save_state(st)
    return folder


def finish(log, bad, folder):
    msg = "已导出 %d 个文件到：\n%s\n\n%s" % (len(log), folder, "\n".join(log[:15]))
    if len(log) > 15:
        msg += "\n……"
    if bad:
        msg += "\n\n要注意 %d 处：\n%s" % (len(bad), "\n".join(bad[:12]))
    forms.alert(msg, title=TITLE)


def do_views(doc, st):
    vs = views3d(doc)
    if not vs:
        forms.alert("模型里没有三维视图，请先建一个。", title=TITLE)
        return
    act = doc.ActiveView
    names = [v.Name for v in vs]
    if act is not None and act.Name in names and isinstance(act, DB.View3D):
        names.remove(act.Name)
        names.insert(0, act.Name)
    pick = forms.SelectFromList.show(names, title="勾选要导出的三维视图（每个视图一份文件）", button_name="下一步", multiselect=True)
    if not pick or not ask_settings(st, False):
        return
    folder = pick_out(st)
    if not folder:
        return
    by = dict((v.Name, v) for v in vs)
    title = doc.Title[:-4] if doc.Title.lower().endswith(".rvt") else doc.Title
    log, bad = [], []
    outs = out_names(title, pick)
    with forms.ProgressBar(title="正在导出 {value}/{max_value}…", cancellable=True) as pb:
        for i, n in enumerate(pick):
            if pb.cancelled:
                bad.append("已取消，后面 %d 个视图没有导出" % (len(pick) - i))
                break
            pb.update_progress(i, len(pick))
            export_view(doc, folder, outs[i], by[n], st, log, bad)
    finish(log, bad, folder)


def choose_view(doc, want):
    vs = views3d(doc)
    if want:
        for v in vs:
            if v.Name == want:
                return v
        return None
    for v in vs:
        if v.Name in ("{三维}", "{3D}"):
            return v
    return vs[0] if vs else None


def do_files(app, st):
    d = WF.OpenFileDialog()
    d.Title = "选要导出的 Revit 文件（可多选）"
    d.Filter = "Revit 模型 (*.rvt)|*.rvt"
    d.Multiselect = True
    if d.ShowDialog() != WF.DialogResult.OK:
        return
    files = [f for f in d.FileNames]
    if not ask_settings(st, True):
        return
    folder = pick_out(st)
    if not folder:
        return
    opened = set((x.PathName or "").lower() for x in app.Documents)
    if not forms.alert("将在后台逐个打开 %d 个文件导出，导完关闭、不保存。\n低版本文件打开时会临时升级（不影响原文件），会慢一些。继续吗？" % len(files),
                       title=TITLE, yes=True, no=True, ok=False):
        return
    log, bad = [], []
    outs = out_names("", [os.path.splitext(os.path.basename(p))[0] for p in files])
    outs = [n.lstrip("_") for n in outs]
    with forms.ProgressBar(title="正在导出 {value}/{max_value} 个文件…", cancellable=True) as pb:
        for i, p in enumerate(files):
            if pb.cancelled:
                bad.append("已取消，后面 %d 个文件没有导出" % (len(files) - i))
                break
            pb.update_progress(i, len(files))
            nm = os.path.basename(p)
            if p.lower() in opened:
                bad.append(nm + "：已经在 Revit 里打开，请在那个窗口里用「导出当前模型」")
                continue
            fdoc = None
            try:
                mp = DB.ModelPathUtils.ConvertUserVisiblePathToModelPath(p)
                oo = DB.OpenOptions()
                if DB.BasicFileInfo.Extract(p).IsWorkshared:
                    oo.DetachFromCentralOption = DB.DetachFromCentralOption.DetachAndPreserveWorksets
                fdoc = app.OpenDocumentFile(mp, oo)
                v = choose_view(fdoc, (st.get("view_name") or "").strip())
                if v is None and st.get("view_name"):
                    bad.append("%s：没有叫「%s」的三维视图，已跳过" % (nm, st["view_name"]))
                    continue
                export_view(fdoc, folder, outs[i], v, st, log, bad)
            except Exception as ex:
                bad.append("%s：打不开或导出失败（%s）" % (nm, ("%s" % ex).split("\n")[0][:140]))
            finally:
                if fdoc is not None:
                    try:
                        fdoc.Close(False)
                    except Exception:
                        pass
    finish(log, bad, folder)


def main():
    doc = revit.doc
    st = load_state()
    a, b = "导出当前模型（勾选多个三维视图）", "批量导出一批 .rvt 文件"
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    pick = forms.CommandSwitchWindow.show([a, b], message="导出 IFC、GLB、OBJ、STL、FBX、SAT。从哪导？")
    if pick == a:
        do_views(doc, st)
    elif pick == b:
        do_files(doc.Application, st)


if __name__ == "__main__":
    main()
