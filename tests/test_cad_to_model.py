"""CAD 图纸翻模：离线测试识别部分（不需要 Revit）。由 test_ref_ports.py 一起跑，也可单独运行。
图纸数据是这里自己画的线条：一间带门窗的房子、柱、梁、轴网，整体转一个角度、加 0.5 mm 以内的误差。"""
import math, pathlib, random, re

SRC = pathlib.Path(__file__).resolve().parent.parent / "python-src"
SPLIT = re.compile(r"^# =+\n# Revit\n# =+$", re.M)
fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(extra)))
    fail += not cond


text = (SRC / "cad-to-model" / "script.py").read_text(encoding="utf-8")
ns = {"__name__": "pure"}
text = re.sub(r"^# @include (_shared/dxf_text\.py)$", lambda m: (SRC / m.group(1)).read_text(encoding="utf-8"), text, flags=re.M)
exec(compile(text[:SPLIT.search(text).start()], "cad-to-model", "exec"), ns)
CFG = dict(ns["DEFAULTS"])


def box(x0, y0, x1, y1):
    p = [(x0, y0), (x1, y0), (x1, y1), (x0, y1)]
    return [p[i - 1] + p[i] for i in range(4)]


# 房子 9000×6000（外墙中心线），外墙 200；x=5000 处一道 100 的隔墙；南墙一个 1500 窗、一个 900 门；隔墙一个 800 门
def house():
    w = box(-100, -100, 9100, 6100)
    w = [l for l in w if not (l[1] == -100 and l[3] == -100)]      # 南墙外皮换成断开的
    w += [(-100, -100, 1000, -100), (2500, -100, 6000, -100), (6900, -100, 9100, -100)]
    w += [(100, 100, 1000, 100), (2500, 100, 4950, 100), (5050, 100, 6000, 100), (6900, 100, 8900, 100)]
    w += [(x, -100, x, 100) for x in (1000, 2500, 6000, 6900)]     # 洞口侧边
    w += [(100, 100, 100, 5900), (8900, 100, 8900, 5900), (100, 5900, 4950, 5900), (5050, 5900, 8900, 5900)]
    w += [(4950, 100, 4950, 2000), (4950, 2800, 4950, 5900), (5050, 100, 5050, 2000), (5050, 2800, 5050, 5900)]
    w += [(4950, 2000, 5050, 2000), (4950, 2800, 5050, 2800)]
    d = [(1000, y, 2500, y) for y in (-100, -33, 33, 100)]
    c = math.sqrt(0.5)
    arcs = [(6000, 0, 900, 6000 + 900 * c, 900 * c), (5000, 2800, 800, 5000 - 800 * c, 2800 - 800 * c)]
    d += [(6000, 0, 6000, 900), (5000, 2800, 4200, 2800)]
    return w, d, arcs


def turn(data, ang, noise, seed=1):
    r, ca, sa = random.Random(seed), math.cos(ang), math.sin(ang)
    f = lambda x, y: (x * ca - y * sa, x * sa + y * ca)
    j = lambda: r.uniform(-noise, noise)
    out = {}
    for k, d in data.items():
        out[k] = {"lines": [tuple(v + j() for v in f(l[0], l[1]) + f(l[2], l[3])) for l in d.get("lines", [])],
                  "arcs": [f(a[0], a[1]) + (a[2],) + f(a[3], a[4]) for a in d.get("arcs", [])],
                  "circles": [f(c[0], c[1]) + (c[2],) for c in d.get("circles", [])]}
    return out, f


def of(items, k, ok=None):
    return [i for i in items if i["kind"] == k and (ok is None or i["ok"] == ok)]


def dist(a, b):
    return math.hypot(a[0] - b[0], a[1] - b[1])


W, D, A = house()
for ang in (0.0, 0.35, -1.2):
    data, f = turn({"墙": {"lines": W}, "门窗": {"lines": D, "arcs": A}}, ang, 0.5)
    items, tips = ns["recognize"](data, CFG)
    walls, ops = of(items, "墙"), of(items, "门窗")
    tag = "（转 %.2f）" % ang
    truth = [((0, 0), (9000, 0), 200), ((0, 6000), (9000, 6000), 200), ((0, 0), (0, 6000), 200), ((9000, 0), (9000, 6000), 200), ((5000, 0), (5000, 6000), 100)]
    good = [1 for p, q, t in truth if any(w["t"] == t and w["ok"] and min(dist(f(*p), w["p"]) + dist(f(*q), w["q"]), dist(f(*p), w["q"]) + dist(f(*q), w["p"])) < 8 for w in walls)]
    check("cad 五道墙接到中心线" + tag, len(good) == 5 and len(walls) == 5, [ns["describe"](w) for w in walls])
    kinds = sorted((o["type"], o["w"], o["ok"]) for o in ops)
    check("cad 门窗类型和宽" + tag, kinds == [("窗", 1500.0, True), ("门", 800.0, True), ("门", 900.0, True)], kinds)
    d9 = [o for o in ops if o["w"] == 900][0]
    up = (f(0, 1)[0], f(0, 1)[1])
    check("cad 门轴和开向" + tag, dist(d9["hinge"], f(6000, 0)) < 3 and d9["dir"][0] * up[0] + d9["dir"][1] * up[1] > 0.99, (d9["hinge"], d9["dir"]))

# 洞口里没有门窗图形：墙断开、给提示，不自己补
data, f = turn({"墙": {"lines": W}}, 0, 0)
items, tips = ns["recognize"](data, CFG)
check("cad 空洞口不连墙只提示", not of(items, "门窗") and len([t for t in tips if "没有门窗图形" in t[0]]) == 3, tips)
# 墙外 20 有一道面层线，100 墙会量成 120：标成拿不准
items, _ = ns["recognize"]({"墙": {"lines": [(0, 0, 5000, 0), (0, 100, 5000, 100), (0, 120, 9000, 120), (5000, 0, 9000, 0)]}}, CFG)
check("cad 夹着线的墙不自动生成", all(not w["ok"] for w in of(items, "墙") if w["t"] == 120), items)
# 两道墙隔 300：不把中间的空当成墙
items, _ = ns["recognize"]({"墙": {"lines": [(0, y, 6000, y) for y in (0, 200, 500, 700)]}}, CFG)
check("cad 近墙不错配", sorted(w["t"] for w in of(items, "墙")) == [200.0, 200.0], [ns["describe"](i) for i in items])

# 柱：矩形、画叉、缺边、异形、圆
L_shape = [(0, 0), (800, 0), (800, 300), (300, 300), (300, 800), (0, 800)]
cols = box(0, 0, 600, 400) + box(3000, 0, 3500, 500) + [(3000, 0, 3500, 500), (3000, 500, 3500, 0)] + box(6000, 0, 6500, 500)[:3]
cols += [(L_shape[i - 1][0] + 9000, L_shape[i - 1][1], L_shape[i][0] + 9000, L_shape[i][1]) for i in range(6)]
data, f = turn({"柱": {"lines": cols, "circles": [(12000, 0, 300)]}}, 0.2, 0.3)
c = of(ns["recognize"](data, CFG)[0], "柱")
check("cad 柱自动生成的三个", sorted((i["b"], i["h"], i["round"]) for i in c if i["ok"]) == [(500.0, 500.0, False), (600.0, 400.0, False), (600.0, 600.0, True)], c)
check("cad 缺边柱要确认、异形柱不生成", sorted((i["ok"], i["can"]) for i in c if not i["ok"]) == [(False, False), (False, True)], c)
check("cad 柱角度", abs([i for i in c if i["b"] == 600 and i["h"] == 400][0]["a"] - 0.2) < 0.005)

# 梁：过柱断开、次梁搭上来不断开、文字配高度
bl = [(250, -125, 5750, -125), (250, 125, 2900, 125), (3100, 125, 5750, 125), (6250, -125, 11750, -125), (6250, 125, 11750, 125),
      (2900, 125, 2900, 5000), (3100, 125, 3100, 5000)]
co = box(-250, -250, 250, 250) + box(5750, -250, 6250, 250) + box(11750, -250, 12250, 250)
tx = [(1500, 300, 0.0, "KL1(2) 250x600"), (8000, 300, 0.0, "KL1"), (2750, 2500, 90.0, "L3 200×450")]
items, _ = ns["recognize"]({"梁": {"lines": bl}, "柱": {"lines": co}}, CFG, tx)
b = sorted((round(ns["hyp"](i["q"][0] - i["p"][0], i["q"][1] - i["p"][1])), i["t"], i["height"], i["code"], i["ok"]) for i in of(items, "梁"))
check("cad 梁分跨、截面和编号", b == [(5000, 200.0, 450.0, "L3", True), (6000, 250.0, 600.0, "KL1", True), (6000, 250.0, 600.0, "KL1", True)], b)
items, _ = ns["recognize"]({"梁": {"lines": bl}, "柱": {"lines": co}}, CFG)
check("cad 没有梁高就不生成", all(not i["can"] for i in of(items, "梁")))
items, _ = ns["recognize"]({"梁": {"lines": bl}, "柱": {"lines": co}}, dict(CFG, 默认梁高=500.0))
check("cad 填了默认梁高就能生成", all(i["ok"] and i["height"] == 500 for i in of(items, "梁")))

# 轴网：点划线打断、自动编号、文字编号、两头不一致
g = [(x, -2000, x, 8000) for x in (0, 6000)] + [(12000, -2000, 12000, 3000), (12000, 3500, 12000, 8000)] + [(-2000, y, 14000, y) for y in (0, 6000)]
items, _ = ns["recognize"]({"轴网": {"lines": g}}, CFG)
check("cad 轴号按顺序编", sorted((i["name"], round(i["p"][0] if i["name"].isdigit() else i["p"][1])) for i in items) == [("1", 0), ("2", 6000), ("3", 12000), ("A", 0), ("B", 6000)], items)
tx = [(0, -2400, 0, "5"), (0, 8400, 0, "5"), (6000, -2400, 0, "6"), (6000, 8400, 0, "7"), (12000, 8400, 0, "1/6"), (-2400, 0, 0, "C"), (3000, -1500, 0, "6000")]
got = dict((round(i["o"]), (i["name"], i["ok"])) for i in ns["recognize"]({"轴网": {"lines": g[:4]}}, CFG, tx)[0])
check("cad 轴号读文字", got.get(0) == ("5", True) and got.get(-12000) == ("1/6", True) and got.get(-6000, ("", 1))[1] is False, got)

# 门窗编号：宽对得上取高，对不上标出来
data, f = turn({"墙": {"lines": W}, "门窗": {"lines": D, "arcs": A}}, 0, 0)
o = of(ns["recognize"](data, CFG, [(1750, 400, 0, "C1518"), (6450, -400, 0, "FM甲1024"), (4500, 2400, 90, "M0821")])[0], "门窗")
r = dict((i["w"], (i["height"], i["ok"])) for i in o)
check("cad 门窗编号", r == {1500.0: (1800.0, True), 900.0: (2100.0, False), 800.0: (2100.0, True)}, r)

check("cad 猜图层", [ns["guess_layer"](n) for n in ("DOTE", "A-WALL", "S-BEAM", "WINDOW", "COLUMN", "轴线", "S_柱填充", "WINDOW_TEXT", "家具")]
      == ["轴网", "墙", "梁", "门窗", "柱", "轴网", "", "", ""])


# DXF：普通文字、多行文字、图块属性、图块里的文字，再和转过、平移过的线条对齐
def ent(tp, **k):
    return "0\n%s\n" % tp + "".join("%s\n%s\n" % (c[1:], v) for c, v in k.items())


dx = "0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n2\nBUB\n10\n0\n20\n0\n" + ent("TEXT", _8="0", _10=100, _20=50, _1="K") + "0\nENDBLK\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
dx += "".join(ent("LINE", _8="W", _10=l[0], _20=l[1], _11=l[2], _21=l[3]) for l in W + cols)
dx += ent("TEXT", _8="T", _10=0, _20=0, _11=1750, _21=400, _72=1, _1="C1518") + ent("MTEXT", _8="T", _10=10, _20=20, _1="{\\fSimSun|b0;KL1(2)\\P250\\U+00D7600}")
dx += ent("INSERT", _2="BUB", _10=1000, _20=2000, _41=2, _42=2, _50=90) + ent("ATTRIB", _8="A", _10=7, _20=8, _1="3") + "0\nENDSEC\n0\nEOF\n"
tx, dl = ns["read_dxf"](dx)
check("cad DXF 文字", [t[3] for t in tx] == ["C1518", "KL1(2) 250×600", "K", "3"] and dist(tx[0], (1750, 400)) < 1e-6 and dist(tx[2], (900, 2200)) < 1e-6, tx)
data, f = turn({"x": {"lines": W + cols}}, 0.7, 0.2)
tf = ns["align_dxf"](dl, [(l[0] + 5e5, l[1] - 3e5, l[2] + 5e5, l[3] - 3e5) for l in data["x"]["lines"]])
mv = ns["move_texts"](tx, tf) if tf else None
w = f(1750, 400)
check("cad DXF 对齐", tf is not None and tf[5] > 0.95 and dist(mv[0], (w[0] + 5e5, w[1] - 3e5)) < 5, (tf, mv and mv[0]))
tf = ns["align_dxf"]([(l[0] / 1000.0, l[1] / 1000.0, l[2] / 1000.0, l[3] / 1000.0) for l in dl], W + cols)
check("cad DXF 单位是米也能对上", tf is not None and tf[0] == 1000.0, tf)
R = random.Random(3)
other = [(R.uniform(0, 9e4), R.uniform(0, 9e4), R.uniform(0, 9e4), R.uniform(0, 9e4)) for _ in range(80)] + W[:3]
check("cad 不是同一张图就不用", ns["align_dxf"](dl, other) is None)

if __name__ == "__main__":
    raise SystemExit(1 if fail else 0)
