# ---- wv_mesh（天河落共用片段，打包时内联进脚本）--------------------------------
# 三维视图 → 网页查看器数据（与 web-preview 同一份实现）：ex = Exporter(doc, view, 三角面上限); ex.add(构件) ...;
# pack(ex.groups, ex.cats, ex.elems, 标题) -> JSON，配合 _shared/web_viewer.py 的 wv_html。依赖 compat、pyrevit 的 revit/DB。
import base64
import json
from array import array

# 没有材质颜色时按类别配色（柔和的建筑配色）
CAT_COLORS = {
    "墙": (0.86, 0.85, 0.82), "Walls": (0.86, 0.85, 0.82),
    "楼板": (0.72, 0.72, 0.74), "Floors": (0.72, 0.72, 0.74),
    "屋顶": (0.62, 0.38, 0.30), "Roofs": (0.62, 0.38, 0.30),
    "窗": (0.55, 0.75, 0.92), "Windows": (0.55, 0.75, 0.92),
    "门": (0.66, 0.50, 0.34), "Doors": (0.66, 0.50, 0.34),
    "管道": (0.20, 0.62, 0.38), "Pipes": (0.20, 0.62, 0.38),
    "风管": (0.40, 0.62, 0.85), "Ducts": (0.40, 0.62, 0.85),
    "结构柱": (0.65, 0.65, 0.68), "Structural Columns": (0.65, 0.65, 0.68),
    "结构框架": (0.60, 0.60, 0.64), "Structural Framing": (0.60, 0.60, 0.64),
    "地形": (0.45, 0.60, 0.38), "Topography": (0.45, 0.60, 0.38),
}
GLASS_WORDS = ("玻璃", "glass", "glazing")
WV_FT = 0.3048   # Revit 内部单位英尺 → 米（自带一份，不依赖引用它的脚本有没有定义 FT）

def hash_color(name):
    """类别名 → 稳定的柔和颜色 (r, g, b)，0~1。"""
    h = 0
    for ch in name:
        h = (h * 131 + ord(ch)) & 0xFFFFFF
    hue = (h % 360) / 360.0
    s, l = 0.38, 0.62
    q = l + s - l * s
    p = 2 * l - q

    def f(t):
        t %= 1.0
        if t < 1 / 6.0:
            return p + (q - p) * 6 * t
        if t < 0.5:
            return q
        if t < 2 / 3.0:
            return p + (q - p) * (2 / 3.0 - t) * 6
        return p
    return (round(f(hue + 1 / 3.0), 3), round(f(hue), 3), round(f(hue - 1 / 3.0), 3))

def cat_color(name):
    return CAT_COLORS.get(name) or hash_color(name)

def rgba_key(rgb, alpha):
    """颜色量化到 1/32，避免材质略有差别就拆出成百上千个绘制批次。"""
    q = lambda v: round(round(max(0.0, min(1.0, v)) * 32) / 32.0, 4)
    return (q(rgb[0]), q(rgb[1]), q(rgb[2]), round(max(0.08, min(1.0, alpha)), 2))

def bounds(groups):
    """groups: {key: (coords 平铺 [x,y,z,...], elems)} → (bmin, bmax)。"""
    lo = [1e30, 1e30, 1e30]
    hi = [-1e30, -1e30, -1e30]
    for coords, _ in groups.values():
        for i in range(0, len(coords), 3):
            for a in range(3):
                v = coords[i + a]
                if v < lo[a]:
                    lo[a] = v
                if v > hi[a]:
                    hi[a] = v
    if lo[0] > hi[0]:
        return [0.0, 0.0, 0.0], [1.0, 1.0, 1.0]
    return lo, hi

def quantize(coords, bmin, bmax):
    """坐标平铺列表 → Uint16 数组（每轴按包围盒量化到 0~65535；100m 的模型精度约 1.5mm）。"""
    span = [max(1e-9, bmax[a] - bmin[a]) for a in range(3)]
    out = array("H", [0]) * len(coords)
    for i, v in enumerate(coords):
        a = i % 3
        q = int((v - bmin[a]) / span[a] * 65535 + 0.5)
        out[i] = 0 if q < 0 else (65535 if q > 65535 else q)
    return out

def _b64(arr):
    return base64.b64encode(arr.tobytes()).decode("ascii")

def pack(groups, cats, elems, title):
    """groups: {(类别序号, r, g, b, a): ([x,y,z]*3*三角形数, [构件序号]*三角形数)}（坐标单位：米）
    → 网页数据 JSON 字符串。"""
    bmin, bmax = bounds(groups)
    batches = []
    for key in sorted(groups):
        coords, es = groups[key]
        if not es:
            continue
        batches.append({"cat": key[0], "c": list(key[1:]), "p": _b64(quantize(coords, bmin, bmax)),
                        "e": _b64(array("I", es))})
    data = {"title": title, "bmin": [round(v, 4) for v in bmin], "bmax": [round(v, 4) for v in bmax],
            "cats": cats, "elems": elems, "batches": batches}
    return json.dumps(data, ensure_ascii=False, separators=(",", ":"))

def human_size(n):
    if n >= 1 << 20:
        return "%.1f MB" % (n / float(1 << 20))
    return "%d KB" % max(1, n // 1024)

SKIP_CATS = set(["OST_Cameras", "OST_Levels", "OST_Grids", "OST_SectionBox", "OST_Lines", "OST_RoomSeparationLines",
                 "OST_Rooms", "OST_MEPSpaces", "OST_Areas", "OST_PointClouds", "OST_RvtLinks", "OST_IOSModelGroups"])

def _cat_skip(cat):
    b = thl_bic(cat)
    return b is not None and str(b) in SKIP_CATS

def _p(e, bip_name):
    b = getattr(DB.BuiltInParameter, bip_name, None)
    p = e.get_Parameter(b) if b is not None else None
    if p is None or not p.HasValue:
        return ""
    try:
        return p.AsString() or p.AsValueString() or ""
    except Exception:
        return ""

def _level_name(doc, e):
    try:
        lv = doc.GetElement(e.LevelId)
        if isinstance(lv, DB.Level):
            return lv.Name
    except Exception:
        pass
    return ""

class Exporter(object):
    def __init__(self, doc, view, budget):
        self.doc = doc
        self.view = view
        self.budget = budget
        self.groups = {}
        self.cats = []
        self.cat_ix = {}
        self.elems = []
        self.ntri = 0
        self.mat_cache = {}
        self.truncated = False
        self.opts = DB.Options()
        self.opts.View = view
        self.opts.ComputeReferences = False
        self.lod = 0.8          # 曲面细分精度 0~1，默认按高精度

    def _cat(self, name):
        i = self.cat_ix.get(name)
        if i is None:
            i = len(self.cats)
            self.cats.append(name)
            self.cat_ix[name] = i
        return i

    def _mat(self, mid, cat):
        k = (thl_eid(mid), cat.Name)
        if k in self.mat_cache:
            return self.mat_cache[k]
        rgb, a = None, 1.0
        m = self.doc.GetElement(mid) if mid is not None and mid != DB.ElementId.InvalidElementId else None
        if m is None:
            try:
                m = cat.Material
            except Exception:
                m = None
        if isinstance(m, DB.Material):
            try:
                c = m.Color
                if c.IsValid:
                    rgb = (c.Red / 255.0, c.Green / 255.0, c.Blue / 255.0)
                a = 1.0 - m.Transparency / 100.0
            except Exception:
                pass
            nm = (m.Name or "").lower()
            if any(w in nm for w in GLASS_WORDS):
                a = min(a, 0.35)
        if rgb is None:
            rgb = cat_color(cat.Name)
        r = rgba_key(rgb, a)
        self.mat_cache[k] = r
        return r

    def _tri(self, ci, rgba, ei, pts):
        g = self.groups.get((ci,) + rgba)
        if g is None:
            g = ([], [])
            self.groups[(ci,) + rgba] = g
        c = g[0]
        for p in pts:
            c.append(p.X * WV_FT)
            c.append(p.Y * WV_FT)
            c.append(p.Z * WV_FT)
        g[1].append(ei)
        self.ntri += 1

    def _mesh(self, mesh, ci, rgba, ei):
        for i in range(mesh.NumTriangles):
            t = mesh.get_Triangle(i)
            self._tri(ci, rgba, ei, (t.get_Vertex(0), t.get_Vertex(1), t.get_Vertex(2)))

    def _walk(self, geo, cat, ci, ei):
        for g in geo:
            if self.ntri >= self.budget:
                self.truncated = True
                return
            if isinstance(g, DB.Solid):
                if g.Faces.Size == 0:
                    continue
                for f in g.Faces:
                    try:
                        m = f.Triangulate(self.lod)
                    except Exception:
                        continue
                    if m is not None:
                        self._mesh(m, ci, self._mat(f.MaterialElementId, cat), ei)
            elif isinstance(g, DB.Mesh):
                self._mesh(g, ci, self._mat(g.MaterialElementId, cat), ei)
            elif isinstance(g, DB.GeometryInstance):
                try:
                    self._walk(g.GetInstanceGeometry(), cat, ci, ei)
                except Exception:
                    pass

    def add(self, e):
        cat = e.Category
        if cat is None or cat.CategoryType != DB.CategoryType.Model or _cat_skip(cat):
            return
        try:
            geo = e.get_Geometry(self.opts)
        except Exception:
            geo = None
        if geo is None:
            return
        ci = self._cat(cat.Name)
        before = self.ntri
        ei = len(self.elems)
        self._walk(geo, cat, ci, ei)
        if self.ntri > before:
            t = self.doc.GetElement(e.GetTypeId())
            fam = ""
            if t is not None:
                fam = (getattr(t, "FamilyName", "") or "")
                tn = revit.query.get_name(t)
                fam = (fam + " : " + tn) if fam and tn else (fam or tn or "")
            self.elems.append([thl_eid(e.Id), ci, fam, _level_name(self.doc, e), _p(e, "ALL_MODEL_MARK")])

# ---- wv_mesh 结束 ------------------------------------------------------------
