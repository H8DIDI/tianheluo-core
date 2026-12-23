# ---- dxf_text（天河落共用片段，打包时内联进脚本）------------------------------
# 从文本格式的 DXF 里读文字和直线，再和 Revit 里那张图纸对齐（Revit 读不到 CAD 里的文字）。纯计算，能离线测试。
import math as _dx_math
import re as _dx_re


def _dx_hyp(x, y):
    return _dx_math.sqrt(x * x + y * y)


def dxf_pairs(text):
    ls = text.replace("\r\n", "\n").replace("\r", "\n").split("\n")
    out = []
    for i in range(0, len(ls) - 1, 2):
        try:
            out.append((int(ls[i]), ls[i + 1].strip("\r")))
        except ValueError:
            raise ValueError("不是文本格式的 DXF（第 %d 行）" % (i + 1))
    return out


def clean_text(s):
    """去掉 MTEXT 的格式代码，只留文字。"""
    s = _dx_re.sub("\\\\U\\+([0-9A-Fa-f]{4})", lambda m: chr(int(m.group(1), 16)), s)
    s = s.replace("\\P", " ").replace("\\~", " ").replace("¡Á", "×")
    s = _dx_re.sub("\\\\[ACcFfHQTWp][^;\\\\{}]*;", "", s)
    s = _dx_re.sub("\\\\[LlOoKk]", "", s)
    return s.replace("{", "").replace("}", "").replace("%%c", "").replace("%%C", "").strip()


def read_dxf(text):
    """返回 (文字 [(x, y, 角度, 内容)], 直线 [(x0,y0,x1,y1)])，都是 DXF 里的模型空间坐标；图块里的文字已展开。"""
    ents, blocks = [], {}
    sec, block, cur = None, None, None
    pairs = dxf_pairs(text)
    i = 0
    while i < len(pairs):
        c, v = pairs[i]
        if c == 0:
            v = v.strip()
            cur = None
            if v == "SECTION":
                sec = pairs[i + 1][1].strip() if i + 1 < len(pairs) else None
            elif v == "ENDSEC":
                sec = None
            elif sec == "BLOCKS" and v == "BLOCK":
                block = {"ents": [], "10": 0.0, "20": 0.0}
                cur = ("BLOCK", [])
                head = {}
                j = i + 1
                while j < len(pairs) and pairs[j][0] != 0:
                    head.setdefault(pairs[j][0], pairs[j][1])
                    j += 1
                block["10"], block["20"] = float(head.get(10, 0)), float(head.get(20, 0))
                blocks[head.get(2, "").strip()] = block
            elif sec == "BLOCKS" and v == "ENDBLK":
                block = None
            elif sec in ("ENTITIES", "BLOCKS"):
                cur = (v, [])
                if sec == "ENTITIES":
                    ents.append(cur)
                elif block is not None:
                    block["ents"].append(cur)
        elif cur is not None:
            cur[1].append((c, v))
        i += 1
    texts, lines = [], []

    def walk(es, f, rot, depth, top):
        for tp, ps in es:
            if tp not in ("TEXT", "MTEXT", "ATTRIB", "LINE", "LWPOLYLINE", "INSERT"):
                continue
            d = {}
            for c, v in ps:
                d.setdefault(c, v)
            if d.get(67, "0").strip() == "1":       # 布局里的东西
                continue

            def num(c, z=0.0):
                return float(d[c]) if c in d else z
            if tp in ("TEXT", "ATTRIB", "MTEXT"):
                if tp == "MTEXT":
                    s = "".join(v for c, v in ps if c in (3, 1))
                    if 11 in d:
                        r = _dx_math.degrees(_dx_math.atan2(num(21), num(11)))
                    else:
                        r = num(50)
                    p = f(num(10), num(20))
                else:
                    s, r = d.get(1, ""), num(50)
                    al = 11 in d and (int(num(72)) or int(num(74 if tp == "ATTRIB" else 73)))
                    p = f(num(11), num(21)) if al else f(num(10), num(20))
                s = clean_text(s)
                if s:
                    texts.append((p[0], p[1], (r + rot) % 360.0, s))
            elif tp == "LINE" and top:
                lines.append((num(10), num(20), num(11), num(21)))
            elif tp == "LWPOLYLINE" and top:
                xs = [float(v) for c, v in ps if c == 10]
                ys = [float(v) for c, v in ps if c == 20]
                pts = list(zip(xs, ys))
                if int(num(70)) & 1 and len(pts) > 2:
                    pts.append(pts[0])
                lines.extend(a + b for a, b in zip(pts, pts[1:]))
            elif tp == "INSERT" and depth < 6:
                b = blocks.get(d.get(2, "").strip())
                if b is None:
                    continue
                an, sx, sy = _dx_math.radians(num(50)), num(41, 1.0), num(42, 1.0)
                ca, sa, ix, iy, bx, by = _dx_math.cos(an), _dx_math.sin(an), num(10), num(20), b["10"], b["20"]

                def g(x, y, f=f, ca=ca, sa=sa, ix=ix, iy=iy, bx=bx, by=by, sx=sx, sy=sy):
                    u, v = (x - bx) * sx, (y - by) * sy
                    return f(ix + u * ca - v * sa, iy + u * sa + v * ca)
                walk(b["ents"], g, rot + num(50), depth + 1, False)
    walk(ents, lambda x, y: (x, y), 0.0, 0, True)
    return texts, lines


def align_dxf(dxf, rvt):
    """求 DXF 坐标 → 图纸坐标（毫米）的变换：拿长度一样的长线试配，再看其它线端点能不能落上。
    返回 (比例, cos, sin, dx, dy, 吻合率)；吻合不到一半返回 None，宁可不用文字也不张冠李戴。"""
    def ln(s):
        return _dx_hyp(s[2] - s[0], s[3] - s[1])
    if len(dxf) < 4 or len(rvt) < 4:
        return None
    D = sorted(dxf, key=ln, reverse=True)
    R = sorted(rvt, key=ln, reverse=True)[:60]
    cell = 25.0
    ends = set()
    for s in rvt:
        for x, y in ((s[0], s[1]), (s[2], s[3])):
            cx, cy = int(_dx_math.floor(x / cell)), int(_dx_math.floor(y / cell))
            ends.add((cx, cy))

    def near_end(x, y):
        cx, cy = int(_dx_math.floor(x / cell)), int(_dx_math.floor(y / cell))
        return any((cx + gx, cy + gy) in ends for gx in (0, -1, 1) for gy in (0, -1, 1))
    step = max(1, len(D) // 120)
    sample = D[::step][:120]
    best = None
    for k in (1.0, 25.4, 10.0, 1000.0, 304.8):
        for d in D[:12]:
            L = ln(d) * k
            for r in R:
                if abs(ln(r) - L) > max(2.0, L * 1e-4) or L < 100:
                    continue
                for flip in (0, 1):
                    q = (r[2], r[3], r[0], r[1]) if flip else r
                    an = _dx_math.atan2(q[3] - q[1], q[2] - q[0]) - _dx_math.atan2(d[3] - d[1], d[2] - d[0])
                    ca, sa = _dx_math.cos(an), _dx_math.sin(an)
                    dx = q[0] - k * (d[0] * ca - d[1] * sa)
                    dy = q[1] - k * (d[0] * sa + d[1] * ca)
                    hit = miss = 0
                    for s in sample:
                        if all(near_end(k * (x * ca - y * sa) + dx, k * (x * sa + y * ca) + dy) for x, y in ((s[0], s[1]), (s[2], s[3]))):
                            hit += 1
                        else:
                            miss += 1
                            if miss * 2 > len(sample):
                                break
                    rate = hit / float(len(sample))
                    if best is None or rate > best[5] + 1e-9:
                        best = (k, ca, sa, dx, dy, rate)
                    if rate > 0.97:
                        return best
    return best if best and best[5] >= 0.5 else None


def move_texts(texts, tf):
    k, ca, sa, dx, dy, _ = tf
    r = _dx_math.degrees(_dx_math.atan2(sa, ca))
    return [(k * (x * ca - y * sa) + dx, k * (x * sa + y * ca) + dy, (a + r) % 360.0, s) for x, y, a, s in texts]
# ---- dxf_text 结束 ----------------------------------------------------------------
