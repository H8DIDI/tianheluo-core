# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "三维模型\n导入"
__author__ = "tianheluo"
__doc__ = ("把 OBJ、STL 网格模型导进 Revit，变成可以归类别、能出图的构件。\n"
           "单位、哪个轴朝上都能选，放在你点的位置；OBJ 的颜色转成 Revit 材质，按部件分成多个构件。\n"
           "适合家具、雕塑、设备、扫描件等。SketchUp、Rhino、3ds Max 先导出 OBJ 再用。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import struct as _st


def parse_obj(text):
    """→ (顶点, [(部件名, 材质名, [顶点下标…])], mtl 文件名)"""
    vs, fs, part, mat, lib = [], [], "模型", "", ""
    for ln in text.replace("\\\n", " ").splitlines():
        t = ln.split()
        if not t:
            continue
        if t[0] == "v":
            vs.append((float(t[1]), float(t[2]), float(t[3])))
        elif t[0] == "f":
            ix = []
            for x in t[1:]:
                i = int(x.split("/")[0])
                ix.append(i - 1 if i > 0 else len(vs) + i)
            fs.append((part, mat, ix))
        elif t[0] in ("o", "g") and len(t) > 1:
            part = " ".join(t[1:])
        elif t[0] == "usemtl":
            mat = " ".join(t[1:])
        elif t[0] == "mtllib":
            lib = " ".join(t[1:])
    return vs, fs, lib


def parse_mtl(text):
    """{材质名: ((r,g,b) 0-255, 透明度 0-100)}"""
    out, cur = {}, None
    for ln in text.splitlines():
        t = ln.split()
        if not t:
            continue
        if t[0] == "newmtl":
            cur = " ".join(t[1:])
            out[cur] = ((200, 200, 200), 0)
        elif cur and t[0] == "Kd":
            out[cur] = (tuple(max(0, min(255, int(round(float(x) * 255)))) for x in t[1:4]), out[cur][1])
        elif cur and t[0] == "d":
            out[cur] = (out[cur][0], int(round((1 - float(t[-1])) * 100)))
        elif cur and t[0] == "Tr":
            out[cur] = (out[cur][0], int(round(float(t[-1]) * 100)))
    return out


def parse_stl(data):
    """二进制或文本 STL → (顶点, 面)，重合顶点合并。"""
    tri = []
    n = _st.unpack("<I", data[80:84])[0] if len(data) >= 84 else 0
    if len(data) >= 84 and len(data) == 84 + n * 50:
        for i in range(n):
            f = _st.unpack("<9f", data[84 + i * 50 + 12:84 + i * 50 + 48])
            tri.append((f[0:3], f[3:6], f[6:9]))
    else:
        cur = []
        for ln in data.decode("latin-1").splitlines():
            t = ln.split()
            if t and t[0].lower() == "vertex":
                cur.append((float(t[1]), float(t[2]), float(t[3])))
                if len(cur) == 3:
                    tri.append(tuple(cur))
                    cur = []
    vs, at, fs = [], {}, []
    for f in tri:
        ix = []
        for p in f:
            p = tuple(p)
            if p not in at:
                at[p] = len(vs)
                vs.append(p)
            ix.append(at[p])
        fs.append(("模型", "", ix))
    return vs, fs


def fan(ix):
    """多边形面拆三角。"""
    return [(ix[0], ix[i], ix[i + 1]) for i in range(1, len(ix) - 1)]


def place(vs, scale, yup):
    """换单位、转成 Z 朝上，底面中心移到原点。"""
    ps = [((x, -z, y) if yup else (x, y, z)) for x, y, z in vs]
    lo = [min(p[i] for p in ps) for i in range(3)]
    hi = [max(p[i] for p in ps) for i in range(3)]
    c = ((lo[0] + hi[0]) / 2.0, (lo[1] + hi[1]) / 2.0, lo[2])
    return [tuple((p[i] - c[i]) * scale for i in range(3)) for p in ps], [(hi[i] - lo[i]) * scale for i in range(3)]


def flat_tri(a, b, c, eps):
    """三个点几乎共线（面积太小）时 Revit 不收。"""
    u, v = [b[i] - a[i] for i in range(3)], [c[i] - a[i] for i in range(3)]
    x = (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])
    l = max(sum(t * t for t in u), sum(t * t for t in v), sum((c[i] - b[i]) ** 2 for i in range(3))) ** 0.5
    return l < eps or (sum(t * t for t in x) ** 0.5) / l < eps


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
# @include _shared/rv_files.py
import io
from Autodesk.Revit.Exceptions import OperationCanceledException

TITLE = "三维模型导入"
UNITS = [("毫米", 1.0), ("厘米", 10.0), ("米", 1000.0), ("英寸", 25.4), ("英尺", 304.8)]
CATS = [("常规模型", DB.BuiltInCategory.OST_GenericModel), ("家具", DB.BuiltInCategory.OST_Furniture), ("专用设备", DB.BuiltInCategory.OST_SpecialityEquipment), ("机械设备", DB.BuiltInCategory.OST_MechanicalEquipment), ("植物", DB.BuiltInCategory.OST_Planting), ("场地", DB.BuiltInCategory.OST_Site), ("环境", DB.BuiltInCategory.OST_Entourage)]


def read(path):
    if path.lower().endswith(".stl"):
        with io.open(path, "rb") as f:
            vs, fs = parse_stl(f.read())
        return vs, fs, {}
    with io.open(path, encoding="utf-8", errors="replace") as f:
        vs, fs, lib = parse_obj(f.read())
    m = os.path.join(os.path.dirname(path), lib)
    mats = {}
    if lib and os.path.isfile(m):
        with io.open(m, encoding="utf-8", errors="replace") as f:
            mats = parse_mtl(f.read())
    return vs, fs, mats


def material(doc, name, look, cache):
    if not name:
        return DB.ElementId.InvalidElementId
    if name not in cache:
        n = rk_view_name("导入-" + name)
        old = [m for m in DB.FilteredElementCollector(doc).OfClass(DB.Material) if m.Name == n]
        if old:
            cache[name] = old[0].Id
        else:
            m = doc.GetElement(DB.Material.Create(doc, n))
            (r, g, b), t = look or ((200, 200, 200), 0)
            m.Color = DB.Color(r, g, b)
            m.Transparency = max(0, min(100, t))
            cache[name] = m.Id
    return cache[name]


def shape(doc, name, faces, pts, mats, cache, cat, tmp):
    """一个部件 → 一个 DirectShape。faces: [(材质名, 下标)]。返回跳过的面数。"""
    b = DB.TessellatedShapeBuilder()
    b.OpenConnectedFaceSet(False)
    skip = n = 0
    for mt, ix in faces:
        for tri in fan(ix):
            p = [pts[i] for i in tri]
            if flat_tri(p[0], p[1], p[2], tmp):
                skip += 1
                continue
            loop = System.Collections.Generic.List[DB.XYZ]()
            for q in p:
                loop.Add(DB.XYZ(*q))
            f = DB.TessellatedFace(loop, material(doc, mt, mats.get(mt), cache))
            if b.DoesFaceHaveEnoughLoopsAndVertices(f):
                b.AddFace(f)
                n += 1
            else:
                skip += 1
    b.CloseConnectedFaceSet()
    if not n:
        raise ValueError("没有有效的面")
    b.Target = DB.TessellatedShapeBuilderTarget.AnyGeometry
    b.Fallback = DB.TessellatedShapeBuilderFallback.Mesh
    b.Build()
    d = DB.DirectShape.CreateElement(doc, doc.Settings.Categories.get_Item(cat).Id)
    d.ApplicationId = "tianheluo.mesh-import"
    d.SetShape(b.GetBuildResult().GetGeometricalObjects())
    d.Name = name[:100]
    return d, skip


def main():
    doc, uidoc = revit.doc, revit.uidoc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    path = rv_files("选三维模型", "三维模型|*.obj;*.stl")
    if not path:
        return
    vs, fs, mats = read(path)
    if not fs:
        forms.alert("文件里没有面（只有线或点的模型导不进来）。", title=TITLE)
        return
    tn = sum(len(f[2]) - 2 for f in fs)
    if tn > 100000 and not rk_yes("这个模型有 %d 个三角面，导入会很慢，模型也会变大。建议先在建模软件里减面到 5 万以下。\n\n仍然导入吗？" % tn, TITLE):
        return
    size = [max(v[i] for v in vs) - min(v[i] for v in vs) for i in range(3)]
    mem = rk_load("mesh-import", {})
    r = rk_form(TITLE, "%s：%d 个三角面，%d 个部件。\n文件里的尺寸是 %.4g × %.4g × %.4g，据此选单位。" % (os.path.basename(path), tn, len(set(f[0] for f in fs)), size[0], size[1], size[2]),
                [("u", "文件单位", "combo", mem.get("u", "毫米"), [u for u, _ in UNITS]), ("up", "文件里朝上的轴", "combo", mem.get("up", "Z 轴"), ["Z 轴", "Y 轴"]), ("c", "归到哪个类别", "combo", mem.get("c", "常规模型"), [c for c, _ in CATS]), ("one", "合成一个构件（不勾 = 每个部件一个）", "check", mem.get("one", False)), ("pt", "放在哪里", "combo", mem.get("pt", "点一个位置"), ["点一个位置", "项目原点"])], ok="导入")
    if not r:
        return
    rk_save("mesh-import", r)
    pts, box = place(vs, dict(UNITS)[r["u"]] / RK_FT, r["up"] == "Y 轴")
    at = DB.XYZ.Zero
    if r["pt"] != "项目原点":
        try:
            at = uidoc.Selection.PickPoint("点放置位置（模型底面中心），尺寸 %.0f × %.0f × %.0f mm" % tuple(b * RK_FT for b in box))
        except OperationCanceledException:
            return
    pts = [(p[0] + at.X, p[1] + at.Y, p[2] + at.Z) for p in pts]
    parts, order = {}, []
    base = os.path.splitext(os.path.basename(path))[0]
    for n, m, ix in fs:
        k = base if r["one"] else n
        if k not in parts:
            parts[k] = []
            order.append(k)
        parts[k].append((m, ix))
    cache, new, sk = {}, [], [0]

    def go(k):
        d, s = shape(doc, k, parts[k], pts, mats, cache, dict(CATS)[r["c"]], doc.Application.ShortCurveTolerance / 20)
        new.append(d.Id)
        sk[0] += s
    done, bad = rk_each(doc, TITLE, order, go, lambda k: k, sub=False)
    rk_select(uidoc, [e for e in (doc.GetElement(i) for i in new) if e is not None])
    rk_report(TITLE, "导入了 %d 个构件%s。" % (len(done), "，跳过太小的面 %d 个" % sk[0] if sk[0] else ""), bad, "贴图不会带过来，只带颜色。Ctrl+Z 可撤销。")


if __name__ == "__main__":
    main()
