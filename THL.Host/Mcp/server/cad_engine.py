# -*- coding: utf-8 -*-
"""CAD-to-BIM 精确几何解析与高清出图引擎（基于 ezdxf + matplotlib + 可选 ODA File Converter）。"""
import glob
import math
import os
import re
import subprocess
import tempfile
from collections import defaultdict
from typing import Any, Dict, List, Optional, Tuple

import ezdxf
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt


def find_oda_converter() -> Optional[str]:
    """自动搜索本机已安装的 ODA File Converter。"""
    patterns = [
        r"C:\Program Files\ODA\ODAFileConverter*\ODAFileConverter.exe",
        r"C:\Program Files (x86)\ODA\ODAFileConverter*\ODAFileConverter.exe",
    ]
    for pat in patterns:
        hits = glob.glob(pat)
        if hits:
            return hits[0]
    return None


def convert_dwg_to_dxf(dwg_path: str, output_dir: Optional[str] = None, oda_exe: Optional[str] = None) -> Dict[str, Any]:
    if not os.path.exists(dwg_path):
        raise FileNotFoundError(f"找不到 DWG 文件：{dwg_path}")
    exe = oda_exe or find_oda_converter()
    if not exe or not os.path.exists(exe):
        raise RuntimeError(
            "未检测到 ODA File Converter。请安装免费版 ODA File Converter（https://www.opendesign.com/guestfiles/oda_file_converter），"
            "或在 AutoCAD 中将图纸另存为 .dxf 后直接调用 CAD 解析工具。"
        )
    in_dir = os.path.dirname(os.path.abspath(dwg_path))
    fname = os.path.basename(dwg_path)
    out_dir = output_dir or os.path.join(tempfile.gettempdir(), "thl-cad-dxf")
    os.makedirs(out_dir, exist_ok=True)

    # ODA CLI: ODAFileConverter <InputDir> <OutputDir> <Version> <Type> <Recurse> <Audit> [Filter]
    cmd = [exe, in_dir, out_dir, "ACAD2018", "DXF", "0", "1", fname]
    proc = subprocess.run(cmd, capture_output=True, text=True, timeout=180)
    dxf_name = os.path.splitext(fname)[0] + ".dxf"
    dxf_path = os.path.join(out_dir, dxf_name)
    if not os.path.exists(dxf_path):
        raise RuntimeError(f"ODA 转换未生成 DXF（exit={proc.returncode}）：{proc.stderr or proc.stdout}")
    return {"dxfPath": dxf_path, "sourceDwg": dwg_path}


def _iter_msp_lines_and_texts(doc):
    msp = doc.modelspace()
    lines = []
    texts = []
    rects = []

    def _collect(entities, tx=0.0, ty=0.0, sx=1.0, sy=1.0):
        for e in entities:
            etype = e.dxftype()
            layer = getattr(e.dxf, "layer", "0")
            try:
                if etype == "LINE":
                    s = e.dxf.start
                    en = e.dxf.end
                    lines.append((layer, (s.x * sx + tx, s.y * sy + ty), (en.x * sx + tx, en.y * sy + ty)))
                elif etype == "LWPOLYLINE":
                    pts = [(p[0] * sx + tx, p[1] * sy + ty) for p in e.get_points("xy")]
                    closed = bool(e.closed)
                    n = len(pts)
                    for i in range(n if closed else n - 1):
                        lines.append((layer, pts[i], pts[(i + 1) % n]))
                    if closed and n in (4, 5):
                        xs = [p[0] for p in pts]
                        ys = [p[1] for p in pts]
                        w, h = max(xs) - min(xs), max(ys) - min(ys)
                        if w > 50 and h > 50:
                            rects.append((layer, (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5, w, h))
                elif etype in ("TEXT", "MTEXT"):
                    txt = e.dxf.text if etype == "TEXT" else e.plain_text()
                    ins = e.dxf.insert
                    txt = (txt or "").strip()
                    if txt:
                        texts.append((layer, txt, ins.x * sx + tx, ins.y * sy + ty))
                elif etype == "INSERT":
                    # 展开一层常见图块（如门窗块、柱块、轴号块）
                    blk = doc.blocks.get(e.dxf.name)
                    if blk is not None:
                        ins = e.dxf.insert
                        bsx = getattr(e.dxf, "xscale", 1.0)
                        bsy = getattr(e.dxf, "yscale", 1.0)
                        rot = getattr(e.dxf, "rotation", 0.0)
                        if abs(rot) < 1e-3:
                            _collect(blk, tx + ins.x * sx, ty + ins.y * sy, sx * bsx, sy * bsy)
            except Exception:
                continue

    _collect(msp)
    return lines, texts, rects


def _render_lines_png(lines, texts, out_png: str, bbox: Optional[Tuple[float, float, float, float]] = None, width_px: int = 1800):
    fig, ax = plt.subplots(figsize=(width_px / 150.0, width_px * 0.7 / 150.0), dpi=150)
    fig.patch.set_facecolor("#111827")
    ax.set_facecolor("#111827")

    layer_colors = {}
    palette = ["#60A5FA", "#34D399", "#FBBF24", "#F87171", "#A78BFA", "#38BDF8", "#FB923C", "#E2E8F0"]

    for layer, p0, p1 in lines:
        if bbox is not None:
            x0, y0, x1, y1 = bbox
            if max(p0[0], p1[0]) < x0 or min(p0[0], p1[0]) > x1 or max(p0[1], p1[1]) < y0 or min(p0[1], p1[1]) > y1:
                continue
        if layer not in layer_colors:
            layer_colors[layer] = palette[len(layer_colors) % len(palette)]
        ax.plot([p0[0], p1[0]], [p0[1], p1[1]], color=layer_colors[layer], linewidth=0.6, alpha=0.9)

    if bbox is not None:
        ax.set_xlim(bbox[0], bbox[2])
        ax.set_ylim(bbox[1], bbox[3])
    ax.set_aspect("equal", adjustable="box")
    ax.tick_params(colors="#94A3B8", labelsize=7)
    for sp in ax.spines.values():
        sp.set_color("#334155")

    os.makedirs(os.path.dirname(os.path.abspath(out_png)), exist_ok=True)
    plt.tight_layout()
    plt.savefig(out_png, dpi=150, facecolor=fig.get_facecolor())
    plt.close(fig)


def inspect_cad_overview(dxf_path: str, output_png: Optional[str] = None) -> Dict[str, Any]:
    if not os.path.exists(dxf_path):
        raise FileNotFoundError(f"找不到 DXF 文件：{dxf_path}")
    doc = ezdxf.readfile(dxf_path)
    lines, texts, rects = _iter_msp_lines_and_texts(doc)

    layer_counts: Dict[str, int] = defaultdict(int)
    xs, ys = [], []
    for lyr, p0, p1 in lines:
        layer_counts[lyr] += 1
        xs.extend([p0[0], p1[0]])
        ys.extend([p0[1], p1[1]])

    bbox = None
    if xs and ys:
        bbox = [round(min(xs), 2), round(min(ys), 2), round(max(xs), 2), round(max(ys), 2)]

    # 检测大图框（大矩形，宽度 > 5000mm）
    frames = []
    for lyr, cx, cy, w, h in rects:
        if w > 5000 and h > 4000:
            frames.append({
                "layer": lyr,
                "min_x": round(cx - w * 0.5, 1),
                "min_y": round(cy - h * 0.5, 1),
                "max_x": round(cx + w * 0.5, 1),
                "max_y": round(cy + h * 0.5, 1),
                "width": round(w, 1),
                "height": round(h, 1),
            })

    out_png = output_png or os.path.join(tempfile.gettempdir(), "thl-cad-preview", os.path.splitext(os.path.basename(dxf_path))[0] + "_overview.png")
    if lines:
        _render_lines_png(lines[:80000], texts, out_png)

    return {
        "dxfPath": dxf_path,
        "lineCount": len(lines),
        "textCount": len(texts),
        "bbox": bbox,
        "layers": sorted([{"layer": k, "count": v} for k, v in layer_counts.items()], key=lambda x: -x["count"]),
        "detectedFrames": frames[:40],
        "sampleTexts": [{"layer": t[0], "text": t[1], "x": round(t[2], 1), "y": round(t[3], 1)} for t in texts[:120]],
        "overviewPng": out_png if os.path.exists(out_png) else None,
    }


def render_cad_region(
    dxf_path: str,
    bbox: List[float],
    layers: Optional[List[str]] = None,
    output_png: Optional[str] = None,
) -> Dict[str, Any]:
    doc = ezdxf.readfile(dxf_path)
    lines, texts, _ = _iter_msp_lines_and_texts(doc)
    if layers:
        lset = {l.lower() for l in layers}
        lines = [ln for ln in lines if ln[0].lower() in lset]
    out_png = output_png or os.path.join(tempfile.gettempdir(), "thl-cad-preview", "region_crop.png")
    _render_lines_png(lines, texts, out_png, bbox=(bbox[0], bbox[1], bbox[2], bbox[3]), width_px=2000)
    return {"imagePath": out_png, "bbox": bbox, "lineCount": len(lines)}


def extract_grids_and_levels(
    dxf_path: str,
    bbox: Optional[List[float]] = None,
    grid_layers: Optional[List[str]] = None,
) -> Dict[str, Any]:
    doc = ezdxf.readfile(dxf_path)
    lines, texts, _ = _iter_msp_lines_and_texts(doc)

    def _in_box(x, y):
        if not bbox:
            return True
        return bbox[0] <= x <= bbox[2] and bbox[1] <= y <= bbox[3]

    # 1. 提取轴线（按图层名包含 axis/grid/dote/轴 或用户指定）
    gl_set = {l.lower() for l in grid_layers} if grid_layers else None
    horiz_y, vert_x = [], []
    for lyr, p0, p1 in lines:
        if not (_in_box(p0[0], p0[1]) or _in_box(p1[0], p1[1])):
            continue
        low = lyr.lower()
        is_grid_lyr = (low in gl_set) if gl_set else any(k in low for k in ("axis", "grid", "dote", "轴"))
        if not is_grid_lyr:
            continue
        length = math.hypot(p1[0] - p0[0], p1[1] - p0[1])
        if length < 1000:
            continue
        if abs(p1[1] - p0[1]) < 2.0:
            horiz_y.append((round(p0[1], 1), min(p0[0], p1[0]), max(p0[0], p1[0])))
        elif abs(p1[0] - p0[0]) < 2.0:
            vert_x.append((round(p0[0], 1), min(p0[1], p1[1]), max(p0[1], p1[1])))

    # 2. 提取标高文字（如 ±0.000, 4.500, 13.500, -3.600）
    elev_re = re.compile(r"^[±+\-]?\d+\.\d{2,3}$")
    levels = []
    seen_elev = set()
    for lyr, txt, tx, ty in texts:
        if not _in_box(tx, ty):
            continue
        clean = txt.replace(" ", "")
        if elev_re.match(clean):
            val_m = float(clean.replace("±", ""))
            mm = round(val_m * 1000.0, 1)
            if mm not in seen_elev:
                seen_elev.add(mm)
                levels.append({"text": clean, "elevation_mm": mm, "x": round(tx, 1), "y": round(ty, 1), "layer": lyr})
    levels.sort(key=lambda r: r["elevation_mm"])

    return {
        "horizontalGridLines": [{"y": y, "x0": round(a, 1), "x1": round(b, 1)} for y, a, b in sorted(set(horiz_y))[:80]],
        "verticalGridLines": [{"x": x, "y0": round(a, 1), "y1": round(b, 1)} for x, a, b in sorted(set(vert_x))[:80]],
        "detectedLevels": levels[:60],
    }


def extract_plan_elements(
    dxf_path: str,
    bbox: Optional[List[float]] = None,
    wall_layers: Optional[List[str]] = None,
    column_layers: Optional[List[str]] = None,
    min_wall_thick_mm: float = 80.0,
    max_wall_thick_mm: float = 500.0,
) -> Dict[str, Any]:
    """针对指定图框提取双线墙中心线+墙厚、矩形柱截面、门窗编号文字。"""
    doc = ezdxf.readfile(dxf_path)
    lines, texts, rects = _iter_msp_lines_and_texts(doc)

    def _in_box(x, y):
        if not bbox:
            return True
        return bbox[0] <= x <= bbox[2] and bbox[1] <= y <= bbox[3]

    wl_set = {l.lower() for l in wall_layers} if wall_layers else None
    cl_set = {l.lower() for l in column_layers} if column_layers else None

    wall_segs = []
    for lyr, p0, p1 in lines:
        if not (_in_box(p0[0], p0[1]) and _in_box(p1[0], p1[1])):
            continue
        low = lyr.lower()
        is_w = (low in wl_set) if wl_set else any(k in low for k in ("wall", "墙"))
        if not is_w:
            continue
        if math.hypot(p1[0] - p0[0], p1[1] - p0[1]) >= 150.0:
            wall_segs.append((p0, p1))

    # 双平行线配对识别墙中心线与厚度（水平 + 竖直墙）
    walls = []
    used = set()
    h_segs = []
    v_segs = []
    for idx, (p0, p1) in enumerate(wall_segs):
        if abs(p1[1] - p0[1]) < 3.0:
            h_segs.append((idx, min(p0[0], p1[0]), max(p0[0], p1[0]), 0.5 * (p0[1] + p1[1])))
        elif abs(p1[0] - p0[0]) < 3.0:
            v_segs.append((idx, min(p0[1], p1[1]), max(p0[1], p1[1]), 0.5 * (p0[0] + p1[0])))

    for i in range(len(h_segs)):
        id1, a1, b1, y1 = h_segs[i]
        if id1 in used:
            continue
        best = None
        for j in range(i + 1, len(h_segs)):
            id2, a2, b2, y2 = h_segs[j]
            if id2 in used:
                continue
            dy = abs(y2 - y1)
            ov = min(b1, b2) - max(a1, a2)
            if min_wall_thick_mm <= dy <= max_wall_thick_mm and ov >= 200.0:
                if best is None or dy < best[0]:
                    best = (dy, id2, max(a1, a2), min(b1, b2), 0.5 * (y1 + y2))
        if best:
            dy, id2, ox0, ox1, ym = best
            used.add(id1)
            used.add(id2)
            walls.append({"start_mm": [round(ox0, 1), round(ym, 1)], "end_mm": [round(ox1, 1), round(ym, 1)], "thickness_mm": round(dy, 1)})

    for i in range(len(v_segs)):
        id1, a1, b1, x1 = v_segs[i]
        if id1 in used:
            continue
        best = None
        for j in range(i + 1, len(v_segs)):
            id2, a2, b2, x2 = v_segs[j]
            if id2 in used:
                continue
            dx = abs(x2 - x1)
            ov = min(b1, b2) - max(a1, a2)
            if min_wall_thick_mm <= dx <= max_wall_thick_mm and ov >= 200.0:
                if best is None or dx < best[0]:
                    best = (dx, id2, max(a1, a2), min(b1, b2), 0.5 * (x1 + x2))
        if best:
            dx, id2, oy0, oy1, xm = best
            used.add(id1)
            used.add(id2)
            walls.append({"start_mm": [round(xm, 1), round(oy0, 1)], "end_mm": [round(xm, 1), round(oy1, 1)], "thickness_mm": round(dx, 1)})

    # 柱矩形提取
    columns = []
    for lyr, cx, cy, w, h in rects:
        if not _in_box(cx, cy):
            continue
        low = lyr.lower()
        is_c = (low in cl_set) if cl_set else any(k in low for k in ("col", "柱"))
        if is_c and 150.0 <= w <= 2500.0 and 150.0 <= h <= 2500.0:
            columns.append({"center_mm": [round(cx, 1), round(cy, 1)], "width_mm": round(w, 1), "depth_mm": round(h, 1), "layer": lyr})

    # 门窗编号提取（M/C/FM/MC/LC 等）
    opening_re = re.compile(r"^(FM|M|C|MC|LC|GC|TC|TLM|B)[A-Z0-9\-]{1,10}$", re.IGNORECASE)
    openings = []
    for lyr, txt, tx, ty in texts:
        if not _in_box(tx, ty):
            continue
        tok = txt.strip().replace(" ", "")
        if opening_re.match(tok):
            openings.append({"mark": tok, "x_mm": round(tx, 1), "y_mm": round(ty, 1), "layer": lyr})

    return {
        "wallCount": len(walls),
        "walls": walls[:500],
        "columnCount": len(columns),
        "columns": columns[:300],
        "openingTagCount": len(openings),
        "openingTags": openings[:300],
    }
