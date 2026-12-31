# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "模型网页\n预览漫游"
__author__ = "tianheluo"
__doc__ = ("把当前三维视图里看得见的模型导出成一个网页文件（.html），双击就能在浏览器里转着看、WASD 走进去漫游。\n"
           "可以发给甲方、施工队，用手机微信直接打开；点构件看类别、族类型、楼层，按类别显示隐藏，拖滑块水平剖切。\n"
           "一个文件、不联网、不用装软件。只读，不改模型。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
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



# ============================================================
# Revit
# ============================================================
import io
import os
import datetime
import clr
clr.AddReference('RevitAPI')
clr.AddReference('System.Windows.Forms')
clr.AddReference('System.Drawing')
from pyrevit import revit, DB, forms, script
import System.Windows.Forms as WF
import System.Drawing as SD

# @include _shared/compat.py
# @include _shared/web_viewer.py
# @include _shared/form_fit.py
# @include _shared/look.py

import System

TITLE = "模型网页预览漫游"
FT = 0.3048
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
            c.append(p.X * FT)
            c.append(p.Y * FT)
            c.append(p.Z * FT)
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


SIZES = [("高精度（默认）", 1500000), ("标准：文件小一些，适合发手机", 600000), ("草图：几秒就好", 200000)]


def export(doc, view, budget, path, progress):
    """导出到 path；progress(已做, 总数)。返回结果说明。"""
    proj = ""
    try:
        proj = doc.ProjectInformation.Name or ""
    except Exception:
        pass
    title = (proj or doc.Title) + " · " + view.Name
    els = list(DB.FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType())
    ex = Exporter(doc, view, budget)
    for i, e in enumerate(els):
        if i % 50 == 0:
            progress(i, len(els))
        try:
            ex.add(e)
        except Exception:
            pass
        if ex.truncated:
            break
    if not ex.elems:
        raise ValueError("这个视图里没有可导出的模型构件。")
    html = wv_html(pack(ex.groups, ex.cats, ex.elems, title), title)
    with io.open(path, "w", encoding="utf-8") as f:
        f.write(html)
    msg = "导出完成：%d 个构件，%s。" % (len(ex.elems), human_size(len(html.encode("utf-8"))))
    if ex.truncated:
        msg += "模型太大，只导了一部分，可以用剖面框缩小范围或选「精细」。"
    return msg


def _clip_export(s, t):
    s.Frame(s.Mute, 24, 20, 90, 70)
    s.Box(s.Blue, 40, 46, 24, 34)
    s.Box(s.Gray, 70, 36, 30, 44)
    s.Button(u'导出', 40, 96, 60, 0.3 < t < 0.45)
    s.Mouse(t, 0, 130, 118, 0.3, 70, 108, 1, 130, 112)
    s.Click(t, 0.32, 70, 108)
    k = s.Ease(t, 0.45, 0.75)
    if k > 0:
        s.Pipe(s.Blue, 2, 124, 55, 124 + 36 * k, 55)
        s.Frame(s.Ink, 172, 14, 66, 100)
        s.Box(s.Blue, 184, 54, 16, 30 * k)
        s.Box(s.Gray, 204, 44, 20, 40 * k)
        s.Text(u'手机打开', 205, 100, s.Mute, 10)
    s.Done(t)


def main():
    doc = revit.doc
    views = sorted((x for x in DB.FilteredElementCollector(doc).OfClass(DB.View3D) if not x.IsTemplate),
                   key=lambda x: x.Name)
    if not views:
        forms.alert("工程里还没有三维视图，请先点一下「默认三维视图」再运行。", title=TITLE)
        return
    store = script.get_universal_data_file("web-preview", "json")
    try:
        with io.open(store, "r", encoding="utf-8") as fp:
            st = json.load(fp)
    except Exception:
        st = {}
    folder = [st.get("folder") or ""]
    if not os.path.isdir(folder[0]):
        folder[0] = System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory)
    last = [None]

    f = WF.Form()
    f.Text = TITLE
    f.Font = SD.Font("Microsoft YaHei UI", 9.0)
    f.StartPosition = WF.FormStartPosition.CenterScreen
    f.FormBorderStyle = WF.FormBorderStyle.FixedDialog
    f.MaximizeBox = f.MinimizeBox = False
    f.ClientSize = SD.Size(520, 262)

    def ctl(cls, x, y, w, h, text=None):
        c = cls()
        if text is not None:
            c.Text = text
        c.Location = SD.Point(x, y)
        c.Size = SD.Size(w, h)
        f.Controls.Add(c)
        return c

    ctl(WF.Label, 14, 12, 492, 36, "把三维视图里看得见的模型做成一个网页文件。发给别人，电脑、手机打开就能转着看。")
    ctl(WF.Label, 14, 58, 70, 22, "三维视图")
    cv = ctl(WF.ComboBox, 90, 55, 416, 24)
    cv.DropDownStyle = WF.ComboBoxStyle.DropDownList
    for v in views:
        cv.Items.Add(v.Name)
    act = doc.ActiveView
    cur = [i for i, v in enumerate(views) if v.Id == act.Id]
    cur = cur or [i for i, v in enumerate(views) if v.Name in ("{三维}", "{3D}")]
    cv.SelectedIndex = cur[0] if cur else 0
    ctl(WF.Label, 14, 90, 70, 22, "精细程度")
    cs = ctl(WF.ComboBox, 90, 87, 416, 24)
    cs.DropDownStyle = WF.ComboBoxStyle.DropDownList
    for t, _ in SIZES:
        cs.Items.Add(t)
    size = st.get("quality", 0)
    cs.SelectedIndex = size if size in (0, 1, 2) else 0
    ctl(WF.Label, 14, 122, 70, 22, "保存到")
    tf = ctl(WF.TextBox, 90, 119, 330, 24, folder[0])
    tf.ReadOnly = True
    bf = ctl(WF.Button, 426, 117, 80, 27, "换一个")
    ck = ctl(WF.CheckBox, 90, 150, 300, 24, "导出后直接打开看看")
    ck.Checked = st.get("open", True)
    bar = ctl(WF.ProgressBar, 14, 182, 492, 8)
    msg = ctl(WF.Label, 14, 196, 300, 58, "")
    again = ctl(WF.Button, 326, 214, 84, 30, "打开文件夹")
    again.Visible = False
    ok = ctl(WF.Button, 416, 214, 90, 30, "导出")

    def choose(s, e):
        d = WF.FolderBrowserDialog()
        d.SelectedPath = tf.Text
        if d.ShowDialog() == WF.DialogResult.OK:
            tf.Text = d.SelectedPath

    def progress(i, n):
        bar.Maximum = max(1, n)
        bar.Value = min(i, bar.Maximum)
        msg.Text = "正在导出 %d / %d（模型大要几分钟，进度条会一直走）" % (i, n)
        WF.Application.DoEvents()

    def run(s, e):
        view = views[cv.SelectedIndex]
        name = "".join("_" if ch in '\\/:*?"<>|{}' else ch for ch in "%s_%s" % (doc.Title, view.Name))
        path = os.path.join(tf.Text, "%s_%s.html" % (name, datetime.datetime.now().strftime("%m%d-%H%M")))
        ok.Enabled = False
        again.Visible = False
        try:
            msg.Text = "正在读模型…"
            WF.Application.DoEvents()
            msg.Text = export(doc, view, SIZES[cs.SelectedIndex][1], path, progress)
            bar.Value = bar.Maximum
            last[0] = path
            again.Visible = True
            try:
                with io.open(store, "w", encoding="utf-8") as fp:
                    fp.write("%s" % json.dumps({"folder": tf.Text, "quality": cs.SelectedIndex, "open": bool(ck.Checked)}, ensure_ascii=False))
            except Exception:
                pass
            if ck.Checked:
                System.Diagnostics.Process.Start(path)
        except Exception as ex:
            msg.Text = "没导出成功：%s" % ex
        finally:
            ok.Enabled = True

    lk_help(f, TITLE, [lk_clip(u'做成网页', u'选好视图点「导出」，得到一个网页文件，发给别人用手机也能转着看。', _clip_export)], 428, 150, 78, 24)
    bf.Click += choose
    again.Click += lambda s, e: System.Diagnostics.Process.Start("explorer.exe", "/select,\"%s\"" % last[0])
    ok.Click += run
    f.AcceptButton = ok
    ff_fit(f)
    f.ShowDialog()


if __name__ == "__main__":
    main()
