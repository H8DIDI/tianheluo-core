"""土建与装修类插件：离线测试纯计算部分（不需要 Revit）。由 test_ref_ports.py 一起跑，也可单独运行。"""
import pathlib, re, sys

SRC = pathlib.Path(__file__).resolve().parent.parent / "python-src"
SPLIT = re.compile(r"^# =+\n# Revit\n# =+$", re.M)
INC = re.compile(r"^# @include (\S+)\s*$", re.M)
fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(extra)))
    fail += not cond


def load(pid):
    text = (SRC / pid / "script.py").read_text(encoding="utf-8")
    text = INC.sub(lambda m: (SRC / m.group(1)).read_text(encoding="utf-8").rstrip() + "\n", text[:SPLIT.search(text).start()])
    ns = {"__name__": "pure"}
    exec(compile(text, pid, "exec"), ns)
    return ns


def scene():
    """三维预览的场景类（scene3d.py 是纯 Python）。"""
    ns = {"__name__": "pure"}
    exec(compile((SRC / "_shared" / "scene3d.py").read_text(encoding="utf-8"), "scene3d", "exec"), ns)
    return ns["S3Scene"]()


def near(a, b, tol=0.01):
    if isinstance(a, (int, float)):
        return abs(a - b) <= tol
    return len(a) == len(b) and all(near(x, y, tol) for x, y in zip(a, b))


def rect(x0, y0, x1, y1):
    return [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]


# 共用几何 + 房间装修面层
ns = load("room-finish")
sq = rect(0, 0, 4000, 3000)
segs = [(sq[i], sq[(i + 1) % 4]) for i in range(4)]
r = ns["ag_offset_loop"](segs, [10] * 4)
check("arch 内偏移斜接", near(r[0], ((10, 10), (3990, 10))) and near(r[1], ((3990, 10), (3990, 2990))), r)
cut = [((0, 0), (1500, 0)), ((1500, 0), (4000, 0))] + segs[1:]
r = ns["ag_offset_loop"](cut, [10] * 5)
check("arch 共线边接头不动", near(r[0], ((10, 10), (1500, 10))) and near(r[1], ((1500, 10), (3990, 10))), r)
r = ns["ag_offset_loop"](segs, [10] * 4, set([1]))
check("arch 弧线旁不延长", r[1] is None and near(r[0], ((10, 10), (4000, 10))), r)
check("arch 区间扣减", ns["ag_subtract"](0, 100, [(20, 30), (90, 120), (-5, 0)]) == [(0, 20), (30, 90)])
hs = ns["heights"]
check("finish 高度", hs(3000, 0, 0, 1200, 100, 2600, {"墙面": 1, "墙裙": 1, "踢脚线": 1, "天花板": 1})
      == {"墙裙": (0.0, 1200.0), "墙面": (1200.0, 1400.0), "踢脚线": (0.0, 100)})
check("finish 面层抬高", hs(3000, 50, 0, 0, 100, 0, {"楼地面": 1, "墙面": 1}) == {"墙面": (50, 2950)})
check("finish 新建类型", ns["preset"]("新建：THL 墙砖面层 25mm") == ("THL 墙砖面层 25mm", 25.0) and ns["preset"]("内墙") is None)
m = ns["merge_runs"]([((0, 0), (10, 0)), ((10, 0), (30, 0)), ((30, 0), (30, 5))], [1, 1, 1])
check("finish 合并碎段", [x[0] for x in m] == [((0, 0), (30, 0)), ((30, 0), (30, 5))], m)
check("finish 不同墙不合并", len(ns["merge_runs"]([((0, 0), (10, 0)), ((10, 0), (30, 0))], [1, 2])) == 2)
c = ns["door_cuts"](((0, 0), (4000, 0)), [((1000, 100), 900)])
check("finish 踢脚遇门断开", near(c, [((0, 0), (550, 0)), ((1450, 0), (4000, 0))]), c)

# 立面缺口：门（贴底）、窗（中间）、梁（顶部缺口）
wall = [(0, 0), (1000, 0), (1000, 2100), (1900, 2100), (1900, 0), (8000, 0), (8000, 3600), (6000, 3600), (6000, 3100), (5000, 3100), (5000, 3600), (0, 3600)]
win = rect(3000, 900, 4500, 2400)
v = ns["ag_voids"]([wall, win])
check("arch 缺口识别", v == [(1000, 0, 1900, 2100), (3000, 900, 4500, 2400), (5000, 3100, 6000, 3600)], v)
fr = ns["ag_free"]([wall, win], 2000, 2250)
check("arch 一皮的可砌范围", fr == [(0, 1000, 2000, 2250), (1000, 1900, 2100, 2250), (1900, 3000, 2000, 2250), (4500, 8000, 2000, 2250)], fr)
check("arch 矩形裁剪", near(abs(ns["ag_area"](ns["ag_clip_rect"]([(0, 0), (10, 0), (0, 10)], 0, 0, 5, 5))), 25.0))

# 二次结构
ns = load("infill-frame")
opt = dict(ns["DEFAULTS"])
opt["_表"] = ns["parse_table"](opt["过梁表"])
base = dict(x0=0.0, x1=8000.0, H=3600.0, ends=["col", "free"], join_at=(0, 8000), tees=[], supports=[], voids=v)
P, notes = ns["plan_wall"](base, opt)
gz = [p for p in P if p[0] == "GZ"]
gl = [p for p in P if p[0] == "GL"]
check("infill 自由端有柱", any(near(p[1:3], (7800, 8000)) for p in gz), gz)
check("infill 中间柱避开窗", len(gz) == 2 and not any(p[2] > 3001 and p[1] < 4499 for p in gz), gz)
check("infill 过梁搁置和高度", any(near(p[1:], (750, 2150, 2100, 2220)) for p in gl) and len(gl) == 2, gl)
check("infill 梁缺口不当洞口", not any(abs(p[3] - 3600) < 1 for p in gl))
P, notes = ns["plan_wall"](dict(base, H=5000.0, voids=[(1000, 0, 1900, 2100)]), opt)
ql = [p for p in P if p[0] == "QL"]
check("infill 高墙圈梁落在洞顶兼过梁", ql and all(p[3] == 2100 for p in ql) and not [p for p in P if p[0] == "GL"], P)
check("infill 圈梁被柱断开", all(not (a[1] < b[2] - 1 and a[2] > b[1] + 1) for a in ql for b in P if b[0] == "GZ"))
P, notes = ns["plan_wall"](dict(base, voids=[(2000, 0, 5000, 2400)]), opt)
check("infill 大洞口两侧加柱", {(1800, 2000), (5000, 5200)} <= set((p[1], p[2]) for p in P if p[0] == "GZ"), P)
check("infill 过梁不穿柱", all(near(p[1:3], (2000, 5000)) for p in P if p[0] == "GL"), P)
P, notes = ns["plan_wall"](dict(base, voids=[], supports=[4000.0], ends=["col", "col"]), opt)
check("infill 已有结构柱不重复", P == [], P)
P, notes = ns["plan_wall"](dict(base, voids=[(1000, 0, 1900, 3550)]), opt)
check("infill 放不下过梁要提醒", any("放不下" in n for n in notes), notes)
check("infill 过梁表", ns["lintel_h"](1200, opt["_表"]) == (120, True) and ns["lintel_h"](5000, opt["_表"]) == (300, False))
check("infill 体积", near(ns["volume"]([("GZ", 0, 200, 0, 3000)], 200)["GZ"], 0.12, 1e-9))

# 砌体排砖
ns = load("brick-layout")
c = ns["courses"](3000, 240, 15, 200, 120, 200)
check("brick 分皮从导墙到顶", c[0] == (0.0, 200, "base") and c[-1][1:] == (3000, "top") and 120 <= c[-1][1] - c[-1][0] <= 200, c)
check("brick 皮间留灰缝", all(near(b[0] - a[1], 15) for a, b in zip(c, c[1:]) if b[2] != "top"), c)
c = ns["courses"](2990, 240, 15, 0, 0, 0)
check("brick 不斜砌砌到顶", c[-1][2] == "cut" and c[-1][1] == 2990, c)
for H_ in range(2700, 3700, 45):
    c = ns["courses"](H_, 240, 15, 200, 120, 200)
    ok = min(b - a for a, b, k in c if k != "top") >= 79 and near(c[-1][1], H_) and 119 <= c[-1][1] - c[-1][0] <= 200.5
    check("brick 分皮没有薄皮 %d" % H_, ok and all(near(b[0] - a[1], 15) for a, b in zip(c, c[1:]) if b[2] != "top"), c)
for w_ in (450, 700, 1230, 1830, 3333, 6000, 6010, 6100):
    for first in (600, 300, 400, 200):
        ps = ns["lay"](w_, 600, 15, first, 200)
        check("brick 铺满 %d/%d" % (w_, first), near(sum(ps) + 15 * (len(ps) - 1), w_) and min(ps) >= min(w_, 199) and max(ps) <= 600.5, ps)
o = dict(ns["DEFAULTS"])
r = ns["layout"]([rect(0, 0, 6000, 3000)], o)
check("brick 整墙错缝", r["short_lap"] == 0 and r["rows"] >= 9, (r["short_lap"], r["rows"]))
r = ns["layout"]([wall, win], o)
hit = [b for b in r["bricks"] if b[1] > 3001 and b[0] < 4499 and b[3] > 901 and b[2] < 2399]
check("brick 避开门窗", not hit and not [b for b in r["bricks"] if b[1] > 1001 and b[0] < 1899 and b[2] < 2099], hit)
sp = ns["specs"](r["bricks"])
check("brick 切砖编号", sorted(v[0] for v in sp.values()) == list(range(1, len(sp) + 1)) and sum(v[1] for v in sp.values()) == len([b for b in r["bricks"] if not b[4]]))
n = ns["need_full"](r["bricks"], 600, 240)
check("brick 折合整块不超过总块数", len([b for b in r["bricks"] if b[4]]) < n <= len(r["bricks"]), n)
check("brick 余料再用", ns["ag_pack"]([300, 290, 200, 200, 190], 600, 5) == 2 and ns["ag_pack"]([300, 300], 600, 5) == 2)

sc = scene()
ns["bricks_scene"](sc, [{"t": 200.0, "lay": r, "L": 6000.0}] * 2)
check("brick 预览", "橙" in sc.note and "只画" not in sc.note, sc.note)
ns["bricks_scene"](sc, [{"t": 200.0, "lay": r, "L": 6000.0}] * 2, 20)
check("brick 预览太多会说明", "只画前 20" in sc.note, sc.note)

# 墙地砖铺贴
ns = load("tile-layout")
o = dict(ns["DEFAULTS"], 缝宽=0.0, 横向="起边整砖", 竖向="起边整砖")
T, V, HH = ns["layout"]([rect(0, 0, 1800, 1200)], o)
check("tile 整除", len(T) == 6 and all(t[7] for t in T) and len(V) == 4 and HH == [(600.0, 0, 1800)], (len(T), V, HH))
T, V, HH = ns["layout"]([rect(100, 50, 2000, 1250), rect(700, 650, 1300, 1250)], o)
net = sum(t[6] for t in T) / 1e6
check("tile 面积守恒", near(net, 1.9 * 1.2 - 0.36, 1e-6), net)
check("tile 洞口处切砖", len([t for t in T if not t[7]]) == 2 and ns["need_full"](T, 600, 600) == len([t for t in T if t[7]]) + 1, ns["specs"](T))
a = ns["axis_start"]
check("tile 起末边", a(1900, 600, 0, "起边整砖") == 0 and near(a(1900, 600, 0, "末边整砖"), -500))
check("tile 居中两边相等", near(*ns["edge_pieces"](1900, 600, 2, a(1900, 600, 2, "居中"))), a(1900, 600, 2, "居中"))
check("tile 自动避免窄条", min(ns["edge_pieces"](1900, 600, 0, a(1900, 600, 0, ns["MODES"][0]))) >= 200)
check("tile 自动保留整砖", a(2200, 600, 0, ns["MODES"][0]) in (0.0, -200.0), a(2200, 600, 0, ns["MODES"][0]))
for W in range(610, 3000, 37):
    for m_ in ns["MODES"]:
        of = a(W, 600, 2, m_)
        if not (-602 < of <= 0):
            check("tile 起点范围", False, (W, m_, of))
T, V, HH = ns["layout"]([rect(0, 0, 5200, 2400)], dict(o, 横向=ns["MODES"][0]), 2)
check("tile 错缝也避免窄条", min(t[4] for t in T) >= 200, min(t[4] for t in T))
T, V, HH = ns["layout"]([rect(0, 0, 3000, 2400)], dict(o, 缝宽=2.0), 2)
cov = sum(t[6] for t in T) / 1e6
check("tile 错缝铺满", 7.1 < cov < 7.2, cov)

sc = scene()
ns["tiles_scene"](sc, [{"loops": [rect(0, 0, 3000, 2400)], "tiles": T, "flat": f} for f in (True, False)], 600, 600)
check("tile 预览", sc.view == "iso" and "红" in sc.note, (sc.view, sc.note))

# 汽车坡道
import math
ns = load("car-ramp")
check("ramp 连线排序", ns["order_chain"]([((10, 0), (20, 0)), ((10, 0), (0, 0)), ((30, 5), (20, 0))]) == [(1, True), (0, False), (2, True)]
      or ns["order_chain"]([((10, 0), (20, 0)), ((10, 0), (0, 0)), ((30, 5), (20, 0))]) == [(2, False), (0, True), (1, False)])
for bad in ([((0, 0), (1000, 0)), ((2000, 0), (3000, 0))], [((0, 0), (1000, 0)), ((1000, 0), (2000, 0)), ((1000, 0), (1000, 900))]):
    try:
        ns["order_chain"](bad)
        check("ramp 断开或分叉要报错", False)
    except ValueError:
        check("ramp 断开或分叉要报错", True)
pf = ns["profile"](30000.0, 0.0, -3600.0, 3600.0, 3600.0)
k = [(b[1] - a[1]) / (b[0] - a[0]) for a, b in zip(pf, pf[1:])]
check("ramp 缓坡坡度减半", near(k[0], k[1] / 2, 1e-9) and near(k[2], k[1] / 2, 1e-9) and near(k[1], -3600.0 / 26400.0, 1e-9), k)
check("ramp 缓坡不加缓坡", len(ns["profile"](40000.0, 0, 3600.0, 3600, 3600)) == 2)
path = [("L", (0.0, 0.0), (10000.0, 0.0)), ("A", (10000.0, 9000.0), 9000.0, -math.pi / 2, math.pi / 2), ("L", (19000.0, 9000.0), (19000.0, 20000.0))]
sp = ns["spans"](path)
L = sp[-1][1]
p, n = ns["at"](sp, 10000.0 + 9000 * math.pi / 4)
check("ramp 弧上取点", near(p, (10000 + 9000 * math.sin(math.pi / 4), 9000 - 9000 * math.cos(math.pi / 4))) and near(n, (-math.sqrt(.5), math.sqrt(.5))), (p, n))
rp = ns["reverse_path"](path)
q, m = ns["at"](ns["spans"](rp), L - 10000.0 - 9000 * math.pi / 4)
check("ramp 反向后同一点、法向相反", near(p, q) and near(n, (-m[0], -m[1])), (q, m))
o = dict(ns["DEFAULTS"], 超高=4.0)
pf = ns["profile"](L, 0.0, -3000.0, 3600.0, 3600.0)
S = ns["sections"](path, pf, o)
mid = min(S, key=lambda s: abs(s["s"] - (10000 + 9000 * math.pi / 4)))
check("ramp 弯道加宽", near(mid["w"], 5000) and near(S[0]["w"], 4000))
check("ramp 左转外侧（右）高", near(mid["right"][2] - mid["left"][2], 0.04 * 5000), mid)
check("ramp 首尾标高", near(S[0]["z"], 0) and near(S[-1]["z"], -3000))
check("ramp 里程递增不过密", all(b["s"] - a["s"] > 29 for a, b in zip(S, S[1:])))
rows, warn = ns["report"](path, pf, o)
check("ramp 不超限没提醒", not warn, warn)
rows, warn = ns["report"](path, ns["profile"](L, 0.0, -5000.0, 3600.0, 3600.0), o)
check("ramp 超限要提醒", any("超过" in w for w in warn), warn)
sc = scene()
ns["ramp_scene"](sc, S, rows, 1000.0)
check("ramp 预览标出超限", "红" in sc.note, sc.note)
helix = [("A", (0.0, 0.0), 8000.0, 0.0, 3 * math.pi)]
ss = [s["s"] for s in ns["sections"](helix, [(0, 0), (8000 * 3 * math.pi, -6000)], o)]
ch = ns["chunks"](helix, ss)
check("ramp 螺旋分块且首尾相接", len(ch) >= 4 and ch[0][0] == 0 and ch[-1][1] == len(ss) - 1 and all(a[1] == b[0] for a, b in zip(ch, ch[1:])), ch)
check("ramp 变坡点", ns["parse_points"]("0=0, 3.6=-0.27，30=-3.6", 30000.0) == [(0.0, 0.0), (3600.0, -270.0), (30000.0, -3600.0)])

# 门窗大样
ns = load("opening-detail")
ed = [(0, 1500), (50, 1400), (725, 1400), (750, 1400), (775, 1400), (1450, 1400), (1500, 1500), (400, 120)]
check("opening 竖向分格", ns["divisions"](ed, 1500, 1500) == [0.0, 750.0, 1500.0], ns["divisions"](ed, 1500, 1500))
check("opening 单扇没有分格", ns["divisions"]([(0, 2100), (45, 2100), (855, 2100), (900, 2100)], 900, 2100) == [0.0, 900.0])
check("opening 换行", ns["flow"]([(400, 100), (400, 300), (400, 100)], 900, 50) == [(0.0, 0.0), (450.0, 0.0), (0.0, -350.0)])
tb = ns["table"]([dict(cat="门", no="M1", type="M0921", W=900.2, H=2100, by={"1F": 2, "3F": 1}, note="")], ["1F", "2F", "3F"])
check("opening 门窗表", tb[0][5:] == ["1F", "3F", "合计", "备注"] and tb[1][3:] == [900, 2100, 2, 1, 3, ""], tb)
check("opening 窗台高", ns["one_value"]([900, 900.4]) == 900 and ns["one_value"]([900, 1200]) is None and ns["one_value"]([]) is None)

if __name__ == "__main__":
    print("\n全部通过" if not fail else "\n%d 项失败" % fail)
    sys.exit(1 if fail else 0)
