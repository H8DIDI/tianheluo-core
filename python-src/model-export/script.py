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
# @include _shared/look.py
# @include _shared/settings_ui.py
# @include _shared/ui_kit.py

import System.Windows.Forms as WF
import System.Drawing as SD

TITLE = "IFC 与三维格式批量导出"
BUDGETS = [(2000000, "高精度（默认，每个视图最多 200 万个三角面）"), (500000, "标准（最多 50 万个，快一些）"), (150000, "草图（最多 15 万个）")]
SCALES = [(1.0, "米"), (1000.0, "毫米"), (100.0, "厘米")]
DEF = {"ifc": True, "glb": False, "obj": False, "stl": False, "fbx": False, "sat": False, "step": False, "ver": "IFC2x3CV2",
       "ifc_view": True, "ifc_qty": True, "ifc_pset": True, "ifc_split": False, "ifc_shared": True,
       "budget": 2000000, "scale": 1.0, "yup": True, "per": True, "view_name": "", "folder": ""}


def _store():
    return script.get_universal_data_file("model-export", "json")


def load_state():
    d = dict(DEF)
    try:
        with io.open(_store(), 'r', encoding='utf-8') as f:
            d.update(json.load(f))
    except Exception:
        pass
    if d.get("hq") != 1:        # 旧版记下的是标准精度，换成高精度一次
        d["budget"], d["hq"] = 2000000, 1
    return d


def save_state(d):
    try:
        with io.open(_store(), 'w', encoding='utf-8') as f:
            f.write(json.dumps(d, ensure_ascii=False, indent=2))
    except Exception:
        pass


def ask_settings(st):
    vers = [(k, t) for k, t in IFC_VERSIONS if hasattr(DB.IFCVersion, k)]
    fl = [dict(kind="header", label="批量导一批文件时"),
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
    v = su_fields_dialog(TITLE + " · 更多设置", "一般不用改。改完点保存，会记住。", fl, st, DEF)
    if v is not None:
        st.update(v)
        save_state(st)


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
    o.AddOption("TessellationLevelOfDetail", "1")          # 曲面按最高精度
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


def mesh_of(doc, view, budget, note=None):
    ex = Exporter(doc, view, budget)
    els = list(DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
    for i, e in enumerate(els):
        if note and i % 100 == 0:
            note("正在读模型 %d / %d" % (i, len(els)))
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


def export_view(doc, folder, name, view, st, log, bad, note=None):
    """一个视图导出全部选中的格式；一种格式失败不影响其它。"""
    ex = None
    for kind in FORMATS:
        if not st.get(kind.lower()) or (kind == "STEP" and not hasattr(DB, "STEPExportOptions")):
            continue
        t0 = time.time()
        if note:
            note("正在写 %s" % kind)
        try:
            if kind == "IFC":
                fn = export_ifc(doc, folder, name, view, st)
            elif view is None:
                raise Exception("没有三维视图")
            elif kind in ("FBX", "SAT", "STEP"):
                fn = native_export(doc, folder, name, view, kind)
            else:
                if ex is None:
                    ex = mesh_of(doc, view, int(st["budget"]), note)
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


def result(log, bad, folder):
    msg = ["导出了 %d 个文件，在：%s" % (len(log), folder), ""] + log
    if bad:
        msg += ["", "要注意 %d 处：" % len(bad)] + bad
    return "\r\n".join(msg)


def export_views(doc, names, by, st, folder, log, bad, step, note=None):
    title = doc.Title[:-4] if doc.Title.lower().endswith(".rvt") else doc.Title
    outs = out_names(title, names)
    for i, n in enumerate(names):
        if not step(i, len(names), n):
            bad.append("已停止，后面 %d 个视图没有导出" % (len(names) - i))
            return
        export_view(doc, folder, outs[i], by[n], st, log, bad, note)


def export_files(app, files, st, folder, log, bad, step, note=None):
    opened = set((x.PathName or "").lower() for x in app.Documents)
    outs = out_names("", [os.path.splitext(os.path.basename(p))[0] for p in files])
    outs = [n.lstrip("_") for n in outs]
    for i, p in enumerate(files):
        nm = os.path.basename(p)
        if not step(i, len(files), nm):
            bad.append("已停止，后面 %d 个文件没有导出" % (len(files) - i))
            return
        if p.lower() in opened:
            bad.append(nm + "：已经在 Revit 里打开，请改用「当前模型」导")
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
            export_view(fdoc, folder, outs[i], v, st, log, bad, note)
        except Exception as ex:
            bad.append("%s：打不开或导出失败（%s）" % (nm, ("%s" % ex).split("\n")[0][:140]))
        finally:
            if fdoc is not None:
                try:
                    fdoc.Close(False)
                except Exception:
                    pass


def _clip_export(s, t):
    for i, n in enumerate((u'{三维}', u'机电', u'结构')):
        s.Row(i, n, i < 2 and t > 0.12 + 0.13 * i, x=16, w=110)
    s.Button(u'开始导出', 36, 90, 80, 0.45 < t < 0.6)
    s.Mouse(t, 0, 130, 118, 0.12, 24, 20, 0.25, 24, 40, 0.45, 76, 102, 1, 130, 110)
    s.Click(t, 0.47, 76, 102)
    for i, n in enumerate((u'IFC', u'GLB')):
        k = s.Ease(t, 0.55 + 0.1 * i, 0.75 + 0.1 * i)
        if k > 0:
            s.Frame(s.Blue, 160 + 50 * i, 44, 40, 48 * k)
            s.Text(n, 180 + 50 * i, 66, s.Ink, 11)
    s.Done(t)


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    st = load_state()
    vs = views3d(doc)
    by = dict((v.Name, v) for v in vs)
    files = []
    stop = [False]
    busy = [False]

    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(580, 556)

    def ctl(cls, x, y, w, h, text=None, parent=None):
        c = cls()
        if text is not None:
            c.Text = text
        c.Location = SD.Point(x, y)
        c.Size = SD.Size(w, h)
        (parent or f).Controls.Add(c)
        return c

    ctl(WF.Label, 14, 10, 552, 22, "把模型导成别的软件能打开的文件。只读，不改模型。")
    r1 = ctl(WF.RadioButton, 14, 36, 200, 24, "当前模型的三维视图")
    r2 = ctl(WF.RadioButton, 224, 36, 220, 24, "一批 Revit 文件（后台打开）")
    add = ctl(WF.Button, 476, 34, 90, 28, "添加文件")
    lst = ctl(WF.CheckedListBox, 14, 66, 552, 160)
    lst.CheckOnClick = True
    lst.IntegralHeight = False
    ctl(WF.Label, 14, 236, 60, 22, "导成")
    boxes = {}
    x = 76
    for kind in FORMATS:
        if kind == "STEP" and not hasattr(DB, "STEPExportOptions"):
            continue
        c = ctl(WF.CheckBox, x, 234, 68, 24, kind)
        c.Checked = bool(st.get(kind.lower()))
        boxes[kind] = c
        x += 70
    ctl(WF.Label, 14, 268, 60, 22, "保存到")
    folder = st.get("folder") or ""
    if not os.path.isdir(folder):
        folder = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory)
    tf = ctl(WF.TextBox, 76, 265, 394, 24, folder)
    tf.ReadOnly = True
    ch = ctl(WF.Button, 476, 263, 90, 27, "换一个")
    ctl(WF.Label, 76, 292, 490, 20, "同名文件会被覆盖。")
    bar = ctl(WF.ProgressBar, 14, 316, 552, 8)
    out = ctl(WF.TextBox, 14, 332, 552, 170)
    out.Multiline = True
    out.ReadOnly = True
    out.ScrollBars = WF.ScrollBars.Vertical
    more = ctl(WF.Button, 14, 512, 100, 32, "更多设置")
    openb = ctl(WF.Button, 246, 512, 100, 32, "打开文件夹")
    openb.Visible = False
    close = ctl(WF.Button, 354, 512, 100, 32, "关闭")
    ok = ctl(WF.Button, 462, 512, 104, 32, "开始导出")

    def fill():
        lst.Items.Clear()
        if r2.Checked:
            for p in files:
                lst.Items.Add(os.path.basename(p), True)
            out.Text = "点「添加文件」选要导的 .rvt。低版本文件打开时临时升级，不影响原文件。" if not files else ""
        else:
            act = doc.ActiveView
            cur = act.Name if isinstance(act, DB.View3D) and act.Name in by else None
            names = [v.Name for v in vs]
            if cur:
                names.remove(cur)
                names.insert(0, cur)
            for n in names:
                lst.Items.Add(n, n == cur or (cur is None and n in ("{三维}", "{3D}")))
            out.Text = "勾选要导的视图，每个视图一份文件。" if vs else "这个模型里没有三维视图，请先建一个。"
        add.Visible = r2.Checked

    def add_files(s, e):
        d = WF.OpenFileDialog()
        d.Title = "选要导出的 Revit 文件（可多选）"
        d.Filter = "Revit 模型 (*.rvt)|*.rvt"
        d.Multiselect = True
        if d.ShowDialog() == WF.DialogResult.OK:
            for p in d.FileNames:
                if p not in files:
                    files.append(p)
            fill()

    def choose(s, e):
        d = WF.FolderBrowserDialog()
        d.SelectedPath = tf.Text
        if d.ShowDialog() == WF.DialogResult.OK:
            tf.Text = d.SelectedPath

    def remember():
        for kind, c in boxes.items():
            st[kind.lower()] = bool(c.Checked)
        st["folder"] = tf.Text
        save_state(st)

    def settings(s, e):
        remember()
        ask_settings(st)

    now = {"at": "", "done": 0, "t0": 0.0}

    def paint(doing):
        sec = int(time.time() - now["t0"])
        out.Text = "%s\r\n%s\r\n\r\n已用时 %d 分 %02d 秒。大模型的某一步可能要几分钟，这时窗口暂时不动是正常的，没有卡死。" % (
            now["at"], doing, sec // 60, sec % 60)
        out.Refresh()
        WF.Application.DoEvents()

    def note(doing):
        if doing.startswith("正在写"):
            bar.Value = min(now["done"], bar.Maximum)
            now["done"] += 1
        paint(doing)

    def step(i, n, name):
        kinds = max(1, len([k for k in FORMATS if st.get(k.lower())]))
        bar.Maximum = max(1, n * kinds)
        now["done"] = i * kinds
        bar.Value = min(now["done"], bar.Maximum)
        now["at"] = "正在导出 %d / %d：%s" % (i + 1, n, name)
        paint("准备中…")
        return not stop[0]

    def run(s, e):
        remember()
        picked = [i for i in lst.CheckedIndices]
        if not picked:
            out.Text = "先勾上要导的视图或文件。"
            return
        if not any(st.get(k.lower()) for k in FORMATS):
            out.Text = "至少勾一种格式。"
            return
        names = [lst.Items[i] for i in picked]
        log, bad = [], []
        busy[0], stop[0] = True, False
        for c in (ok, add, ch, more, r1, r2, lst):
            c.Enabled = False
        openb.Visible = False
        close.Text = "停止"
        now["t0"] = time.time()
        try:
            if r2.Checked:
                export_files(doc.Application, [files[i] for i in picked], st, tf.Text, log, bad, step, note)
            else:
                export_views(doc, names, by, st, tf.Text, log, bad, step, note)
            bar.Value = bar.Maximum
        except Exception as ex:
            bad.append("出错了：%s" % ex)
        busy[0] = False
        for c in (ok, add, ch, more, r1, r2, lst):
            c.Enabled = True
        close.Text = "关闭"
        openb.Visible = bool(log)
        out.Text = result(log, bad, tf.Text)

    def close_click(s, e):
        if busy[0]:
            stop[0] = True
        else:
            f.Close()

    def closing(s, e):
        if busy[0]:
            stop[0] = True
            e.Cancel = True

    lk_help(f, TITLE, [lk_clip(u'批量导出', u'勾上视图和格式，点「开始导出」，每个视图各出一份文件。', _clip_export)], 122, 514, 70, 28)
    r1.Checked = True
    fill()
    r2.CheckedChanged += lambda s, e: fill()
    add.Click += add_files
    ch.Click += choose
    more.Click += settings
    ok.Click += run
    close.Click += close_click
    openb.Click += lambda s, e: System.Diagnostics.Process.Start("explorer.exe", "\"%s\"" % tf.Text)
    f.FormClosing += closing
    f.AcceptButton = ok
    ff_fit(f)
    f.ShowDialog()


if __name__ == "__main__":
    main()
