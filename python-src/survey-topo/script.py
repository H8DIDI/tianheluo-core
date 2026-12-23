# -*- coding: utf-8 -*-
from __future__ import unicode_literals
__title__ = "测量点\n生成地形"
__author__ = "tianheluo"
__doc__ = ("把测量员给的高程点文件（南方 CASS 的 .dat，或 CSV / TXT）、ESRI 格网高程文件（.asc）直接生成 Revit 地形：\n"
           "2024 及以后生成「地形实体」，更早版本生成「地形表面」。按项目共享坐标落位，也可平移到项目原点附近；\n"
           "点太密可按格子抽稀，重复点、明显错的高程（如 0）可剔除。先预览点数和范围再生成，可撤销。")

# ============================================================
# 纯计算（不碰 Revit，可离线测试）
# ============================================================
import math

FORMATS = [
    ("cass", "南方 CASS .dat：点号,编码,东坐标Y,北坐标X,高程"),
    ("nenz", "点号,东(E),北(N),高程"),
    ("nnez", "点号,北(N),东(E),高程"),
    ("enz", "东(E),北(N),高程（没有点号）"),
    ("nez", "北(N),东(E),高程（没有点号）"),
]


def _num(t):
    t = (t or "").strip().replace("，", "").replace(" ", "")
    return float(t)


def _cells(line):
    for sep in ("\t", ",", ";", "，"):
        if sep in line:
            return [c.strip() for c in line.split(sep)]
    return [c for c in line.split() if c]


def parse_points(text, fmt):
    """返回 (点 [(名, E, N, Z)], 跳过的行号)。表头、空行、注释行自动跳过。"""
    pts, bad = [], []
    k = 0
    for ln, line in enumerate((text or "").splitlines()):
        if not line.strip() or line.strip().startswith("#"):
            continue
        c = _cells(line)
        try:
            if fmt == "cass":
                # CASS：点号,编码,Y(东),X(北),H —— 编码可以空着
                if len(c) < 5:
                    raise ValueError
                name, e, n, z = c[0], _num(c[2]), _num(c[3]), _num(c[4])
            elif fmt in ("nenz", "nnez"):
                if len(c) < 4:
                    raise ValueError
                a, b, z = _num(c[1]), _num(c[2]), _num(c[3])
                name = c[0]
                e, n = (a, b) if fmt == "nenz" else (b, a)
            else:
                if len(c) < 3:
                    raise ValueError
                a, b, z = _num(c[0]), _num(c[1]), _num(c[2])
                k += 1
                name = "P%d" % k
                e, n = (a, b) if fmt == "enz" else (b, a)
        except (ValueError, IndexError):
            bad.append(ln + 1)
            continue
        pts.append((name, e, n, z))
    return pts, bad


def is_asc(text):
    """ESRI ASCII 格网：第一行是 ncols。"""
    return (text or "").lstrip("\ufeff \r\n\t")[:5].lower() == "ncols"


def parse_asc(text, step=1):
    """读 ESRI ASCII 格网，每 step 行列取一个点。返回 (点 [(名, E, N, Z)], 头信息)。
    数据从最北一行开始；没有数据的格子跳过。"""
    head, vals = {}, None
    words = iter((text or "").lstrip("\ufeff").split())
    for w in words:
        k = w.lower()
        if k in ("ncols", "nrows", "xllcorner", "xllcenter", "yllcorner", "yllcenter", "cellsize", "nodata_value"):
            head[k] = float(next(words))
        else:
            vals = w
            break
    for k in ("ncols", "nrows", "cellsize"):
        if head.get(k, 0) <= 0:
            raise ValueError("格网文件头不完整，缺 %s" % k)
    nc, nr, d = int(head["ncols"]), int(head["nrows"]), head["cellsize"]
    x0 = head["xllcenter"] if "xllcenter" in head else head.get("xllcorner", 0.0) + d / 2.0
    y0 = head["yllcenter"] if "yllcenter" in head else head.get("yllcorner", 0.0) + d / 2.0
    nod = head.get("nodata_value", -9999.0)
    pts, k = [], 0
    while vals is not None:
        r, c = divmod(k, nc)
        if r >= nr:
            break
        if r % step == 0 and c % step == 0:
            z = float(vals)
            if abs(z - nod) > 1e-6:
                pts.append(("R%dC%d" % (r + 1, c + 1), x0 + c * d, y0 + (nr - 1 - r) * d, z))
        k += 1
        vals = next(words, None)
    if k < nc * nr:
        raise ValueError("格网文件不完整：应有 %d 个值，只有 %d 个" % (nc * nr, k))
    return pts, head


def asc_step(ncols, nrows, limit=20000):
    """格子太多时隔几个取一个，让点数不超过 limit。"""
    return max(1, int(math.ceil(math.sqrt(float(ncols) * nrows / limit))))


def guess_format(text):
    """按第一条数据行猜格式：5 列且第 2 列可空/非数字 → CASS；4 列首列非数字 → 点号,E,N,Z；3 列全数字 → E,N,Z。"""
    for line in (text or "").splitlines():
        if not line.strip() or line.strip().startswith("#"):
            continue
        c = _cells(line)
        def isnum(x):
            try:
                _num(x)
                return True
            except ValueError:
                return False
        if len(c) >= 5 and isnum(c[2]) and isnum(c[3]) and isnum(c[4]):
            return "cass"
        if len(c) >= 4 and not isnum(c[0]) and isnum(c[1]) and isnum(c[2]) and isnum(c[3]):
            return "nenz"
        if len(c) >= 3 and isnum(c[0]) and isnum(c[1]) and isnum(c[2]):
            return "enz"
    return "nenz"


def clean_points(pts, drop_zero=True, dup_tol=0.001):
    """去掉高程为 0（多半是没测）的点、平面重复的点（保留第一个）。返回 (保留, 去掉的说明列表)。"""
    keep, dropped = [], []
    seen = {}
    for p in pts:
        name, e, n, z = p
        if drop_zero and abs(z) < 1e-9:
            dropped.append("%s 高程为 0" % name)
            continue
        key = (int(round(e / dup_tol)), int(round(n / dup_tol))) if dup_tol > 0 else (e, n)
        if key in seen:
            dropped.append("%s 与 %s 平面重合" % (name, seen[key]))
            continue
        seen[key] = name
        keep.append(p)
    return keep, dropped


def thin_grid(pts, cell):
    """按 cell×cell 的方格抽稀：每格只留一个点（离格子中心最近的）。cell<=0 不抽稀。"""
    if cell <= 0:
        return list(pts)
    best = {}
    for p in pts:
        _, e, n, _ = p
        i, j = int(math.floor(e / cell)), int(math.floor(n / cell))
        cx, cy = (i + 0.5) * cell, (j + 0.5) * cell
        d = (e - cx) ** 2 + (n - cy) ** 2
        if (i, j) not in best or d < best[(i, j)][0]:
            best[(i, j)] = (d, p)
    return [v[1] for k, v in sorted(best.items())]


def bounds(pts):
    es = [p[1] for p in pts]
    ns = [p[2] for p in pts]
    zs = [p[3] for p in pts]
    return (min(es), max(es), min(ns), max(ns), min(zs), max(zs))


def z_outliers(pts, k=3.5):
    """高程离群点（中位数 ± k 倍 MAD），多半是录错。返回点名列表。"""
    if len(pts) < 8:
        return []
    zs = sorted(p[3] for p in pts)
    med = zs[len(zs) // 2]
    mad = sorted(abs(z - med) for z in zs)[len(zs) // 2]
    if mad <= 1e-9:
        return []
    return [p[0] for p in pts if abs(p[3] - med) / (1.4826 * mad) > k]


# ============================================================
# Revit
# ============================================================
import io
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
from System.Collections.Generic import List

# @include _shared/compat.py
# @include _shared/form_fit.py
# @include _shared/ui_kit.py
# @include _shared/rv_kit.py

TITLE = "测量点生成地形"
FT_M = 0.3048
PLACES = ["按项目共享坐标落位（测量坐标原样对上）", "平移到项目原点附近（只保留相对位置）"]


def read_text(path):
    for enc in ("utf-8-sig", "gbk", "utf-16", "latin-1"):
        try:
            with io.open(path, 'r', encoding=enc) as f:
                return f.read()
        except Exception:
            continue
    raise IOError("读不出文件：%s" % path)


def _lowest_level(doc):
    lv = sorted(DB.FilteredElementCollector(doc).OfClass(DB.Level), key=lambda l: l.Elevation)
    return lv[0] if lv else None


def create_topo(doc, xyzs):
    pts = List[DB.XYZ](xyzs)
    if THL_HAS_TOPOSOLID and hasattr(DB, "Toposolid"):
        tt = DB.FilteredElementCollector(doc).OfClass(DB.ToposolidType).FirstElementId()
        lv = _lowest_level(doc)
        if tt == DB.ElementId.InvalidElementId or lv is None:
            raise Exception("项目里没有地形实体类型或标高。")
        return DB.Toposolid.Create(doc, pts, tt, lv.Id), "地形实体"
    return DB.Architecture.TopographySurface.Create(doc, pts), "地形表面"


def ask_points(text):
    """问列顺序和单位，读出点（米）。取消返回 None。"""
    g = guess_format(text)
    labels = [t for k, t in FORMATS]
    keys = [k for k, t in FORMATS]
    order = [labels[keys.index(g)]] + [t for t in labels if t != labels[keys.index(g)]]
    pick = forms.CommandSwitchWindow.show(order, message="文件的列顺序（第一个是按内容猜的）：")
    if not pick:
        return None
    fmt = keys[labels.index(pick)]
    unit = forms.CommandSwitchWindow.show(["米 (m)", "毫米 (mm)"], message="坐标和高程的单位：")
    if not unit:
        return None
    k_unit = 1.0 if unit.startswith("米") else 0.001
    pts, bad = parse_points(text, fmt)
    pts = [(n, e * k_unit, nn * k_unit, z * k_unit) for n, e, nn, z in pts]
    return pts, bad


def main():
    doc = revit.doc
    if doc.IsFamilyDocument:
        forms.alert("请在项目文件里运行。", title=TITLE)
        return
    path = forms.pick_file(file_ext="", title="选测量高程点文件（.dat / .csv / .txt / .asc）")
    if not path:
        return
    try:
        text = read_text(path)
    except Exception as ex:
        forms.alert("%s" % ex, title=TITLE)
        return
    grid = is_asc(text)
    if grid:
        try:
            _, head = parse_asc(text, 10 ** 9)
            step = asc_step(head["ncols"], head["nrows"])
            pts, head = parse_asc(text, step)
        except (ValueError, StopIteration) as ex:
            forms.alert("读不懂这个格网文件：%s" % ex, title=TITLE)
            return
        if len(pts) >= 3 and max(abs(p[1]) for p in pts) <= 360 and max(abs(p[2]) for p in pts) <= 90 and head["cellsize"] < 0.1:
            forms.alert("这个格网是经纬度坐标，要先在 GIS 软件里转成以米为单位的投影坐标（如 CGCS2000 三度带）。", title=TITLE)
            return
        bad, note = [], "格网 %d × %d，格子 %g m%s。" % (head["ncols"], head["nrows"], head["cellsize"], "，隔 %d 格取一个点" % step if step > 1 else "")
    else:
        got = ask_points(text)
        if got is None:
            return
        pts, bad = got
        note = ""
    if len(pts) < 3:
        forms.alert("只读到 %d 个点（至少要 3 个）。请检查文件或列顺序。" % len(pts), title=TITLE)
        return
    pts, dropped = clean_points(pts, drop_zero=not grid)
    outl = z_outliers(pts)
    if outl:
        if forms.alert("有 %d 个点的高程和大多数点差得很远（多半是录错）：%s%s\n\n要把它们剔除吗？" % (
                len(outl), "、".join(outl[:12]), "…" if len(outl) > 12 else ""), title=TITLE, yes=True, no=True):
            s = set(outl)
            pts = [p for p in pts if p[0] not in s]
            dropped += ["%s 高程离群" % n for n in outl]
    c = rk_ask("survey-topo", TITLE, "共 %d 个点。项目还没设共享坐标时，落位选「平移到项目原点附近」，否则地形会离原点几千公里。" % len(pts), [
        ("cell", "抽稀格子（米，0 = 不抽）", "edit", "0", ["0", "1", "2", "5", "10"]), ("place", "怎么放进模型", "combo", PLACES[0], PLACES),
        ("dz", "高程统一加（米，可负）", "text", "0")], {"cell": (0, 10000), "dz": (-10000, 10000)}, "下一步", ("dz",))
    if c is None:
        return
    before = len(pts)
    pts = thin_grid(pts, c["cell"])
    if c["dz"]:
        pts = [(p[0], p[1], p[2], p[3] + c["dz"]) for p in pts]
    place = c["place"]
    e0, e1, n0, n1, z0, z1 = bounds(pts)
    if place.startswith("按项目"):
        inv = doc.ActiveProjectLocation.GetTotalTransform()     # 共享 → 内部
        xyzs = [inv.OfPoint(DB.XYZ(e / FT_M, n / FT_M, z / FT_M)) for _, e, n, z in pts]
        far = max(abs(p.X) + abs(p.Y) for p in xyzs) * FT_M
        how = "按共享坐标"
    else:
        ce, cn = (e0 + e1) / 2.0, (n0 + n1) / 2.0
        xyzs = [DB.XYZ((e - ce) / FT_M, (n - cn) / FT_M, z / FT_M) for _, e, n, z in pts]
        far = 0
        how = "平移：东 %.3f、北 %.3f 放到项目原点" % (ce, cn)
    msg = ("文件：%s\n读到点 %d 个，用 %d 个%s。\n范围：东西 %.1f m × 南北 %.1f m，高程 %.2f ~ %.2f m。\n落位：%s。" % (
        os.path.basename(path), before + len(dropped), len(pts), "（抽稀前 %d）" % before if before != len(pts) else "",
        e1 - e0, n1 - n0, z0, z1, how))
    if note:
        msg += "\n" + note
    if bad:
        msg += "\n跳过表头 / 看不懂的行 %d 行。" % len(bad)
    if dropped:
        msg += "\n剔除 %d 个点（%s%s）。" % (len(dropped), "；".join(dropped[:5]), "…" if len(dropped) > 5 else "")
    if far > 20000:
        msg += "\n\n⚠ 换算后离项目内部原点超过 20 km：多半是项目共享坐标没设好、E/N 顺序或单位不对。建议取消，改选「平移到项目原点附近」。"
    if not forms.alert(msg + "\n\n生成地形吗？（可以 Ctrl+Z 撤销）", title=TITLE, yes=True, no=True):
        return
    try:
        with revit.Transaction(TITLE, doc=doc):
            el, kind = create_topo(doc, xyzs)
            try:
                p = el.get_Parameter(DB.BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)
                if p is not None and not p.IsReadOnly:
                    p.Set("测量点：%s（%d 点）" % (os.path.basename(path), len(pts)))
            except Exception:
                pass
    except Exception as ex:
        forms.alert("生成失败：%s" % ex, title=TITLE)
        return
    forms.alert("已生成%s（ID %s），%d 个点。" % (kind, thl_eid(el.Id), len(pts)), title=TITLE)


if __name__ == "__main__":
    main()
