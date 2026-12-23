"""喷淋 CAD 翻模：离线测试识别部分（不需要 Revit）。由 test_ref_ports.py 一起跑，也可单独运行。图纸线条是这里自己画的。"""
import math, pathlib, random, re, time

SRC = pathlib.Path(__file__).resolve().parent.parent / "python-src"
fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(extra)))
    fail += not cond


text = (SRC / "sprinkler-cad" / "script.py").read_text(encoding="utf-8")
text = text[:re.search(r"^# =+\n# Revit\n# =+$|\Z", text, re.M).start()]
text = re.sub(r"^# @include (_shared/\w+\.py)$", lambda m: (SRC / m.group(1)).read_text(encoding="utf-8"), text, flags=re.M)
ns = {"__name__": "pure"}
exec(compile(text, "sprinkler-cad", "exec"), ns)
R = ns["recognize"]


def cfg(**k):
    return dict(ns["DEFAULTS"], **k)


def sheet(rows=4, side=3, dx=3600, dy=3000, r=125, block=True, gap=True, ang=0.0, noise=0.0, at=(0, 0)):
    """一片喷淋：主管竖着（x=0，从 y=-2000 往上），每行左右各 side 个喷头；gap=管线在喷头圆处断开。"""
    rnd = random.Random(3)
    ca, sa = math.cos(ang), math.sin(ang)
    j = lambda: rnd.uniform(-noise, noise)
    f = lambda x, y: (x * ca - y * sa + at[0] + j(), x * sa + y * ca + at[1] + j())
    L = lambda a, b: f(*a) + f(*b)
    pipes, groups, loose, texts = [L((0, -2000), (0, (rows - 1) * dy)) + (True,)], [], [], []
    for i in range(rows):
        y = i * dy
        for s in (-1, 1):
            cur = 0
            for k in range(side):
                x = s * dx * (k + 0.5)
                pipes.append(L((cur, y), (x - s * r if gap else x, y)) + (False,))
                cur = x + s * r if gap else x
                c = f(x, y)
                g = [("C", c[0], c[1], r), ("L",) + L((x - r, y), (x + r, y)), ("L",) + L((x, y - r), (x, y + r))]
                if block:
                    groups.append(g)
                else:
                    loose += g
                n = side - k
                c = f(x - s * dx / (2 if k else 4), y + 150)
                texts.append((c[0], c[1], math.degrees(ang), "DN%d" % (25 if n == 1 else 32)))
    return {"groups": groups, "loose": loose, "pipes": pipes}, texts


def dns(net):
    out = {}
    for s in net["segs"]:
        out[s["dn"]] = out.get(s["dn"], 0) + 1
    return out


d, t = sheet()
n = R(d, [], cfg())
check("24 个喷头都认出来并落在管上", len(n["heads"]) == 24 and len(n["at"]) == 24 and not n["off"], (len(n["heads"]), n["off"]))
check("段数：主管 4 段 + 支管 24 段", len(n["segs"]) == 28, len(n["segs"]))
check("一片管网，进水段带 24 个", len(set(s["net"] for s in n["segs"])) == 1 and max(s["n"] for s in n["segs"]) == 24, [s["n"] for s in n["segs"]])
check("按个数定管径", dns(n) == {25: 8, 32: 16, 65: 1, 80: 2, 50: 0 or 1} or dns(n) == {25: 8, 32: 16, 50: 1, 65: 1, 80: 2}, dns(n))
check("没有接不上的地方", ns["check_net"](n) == [], ns["check_net"](n))
n = R(d, t, cfg())
check("用图上的标注", sum(s["src"] == "标注" for s in n["segs"]) == 24, [s["src"] for s in n["segs"]])
n = R(d, [(x, y, a, s[2:]) for x, y, a, s in t], cfg())
check("只写数字的标注也认", sum(s["src"] == "标注" for s in n["segs"]) == 24)
n = R(d, t, cfg(use_label=False))
check("可以不用标注", all(s["src"] != "标注" for s in n["segs"]))
for name, kw in (("转 30° 带误差", dict(ang=0.5236, noise=0.4)), ("图例没做成块", dict(block=False)), ("管线不在喷头处断开", dict(gap=False)), ("离原点远", dict(at=(3.2e6, -1.1e6), ang=0.2))):
    d, t = sheet(**kw)
    n = R(d, t, cfg())
    check(name, len(n["at"]) == 24 and len(n["segs"]) == 28 and max(s["n"] for s in n["segs"]) == 24 and not ns["check_net"](n), (len(n["at"]), len(n["segs"]), ns["check_net"](n)[:3]))
# 图例没做成块、和管线同一图层
d, t = sheet(block=False)
m = {"groups": [], "loose": d["loose"] + [("L",) + p[:4] for p in d["pipes"]], "pipes": [], "mixed": True}
n = R(m, t, cfg())
check("喷头和管线同一图层", len(n["at"]) == 24 and len(n["segs"]) == 28, (len(n["at"]), len(n["segs"])))
# 断线跨过：竖管从横管处断开，不相连
d = {"groups": [], "loose": [], "pipes": [(-5000, 0, 5000, 0, False), (0, -4000, 0, -200, False), (0, 200, 0, 4000, False)]}
n = R(d, [], cfg())
check("断线跨过的管连成一根、不和横管相接", len(n["segs"]) == 2 and len(set(s["net"] for s in n["segs"])) == 2, n["segs"])
d["pipes"] = [(-5000, 0, 5000, 0, False), (0, -4000, 0, 4000, False)]
check("没断开的十字算四通", len(R(d, [], cfg())["segs"]) == 4)
check("也可以设成十字不相连", len(R(d, [], cfg(cross=False))["segs"]) == 2)
# 支管差一点没碰到主管 / 画过头一点
d["pipes"] = [(0, 0, 0, 9000, True), (60, 3000, 4000, 3000, False), (-50, 6000, 4000, 6000, False)]
n = R(d, [], cfg())
check("差一点没碰到或画过头的支管能接上", len(n["segs"]) == 5 and len(set(s["net"] for s in n["segs"])) == 1, n["segs"])
# 离管线远的喷头单列；不同图例分开
d, t = sheet()
d["groups"].append([("C", 9000.0, 1500.0, 125.0)])
d["groups"].append([("C", 1800.0, 1500.0, 60.0), ("L", 1700, 1500, 1900, 1500)])
n = R(d, t, cfg())
check("不在管上的喷头列出来", len(n["off"]) == 2, n["off"])
k = ns["head_kinds"](n["heads"])
check("图例分种类，多的在前", len(k) == 3 and k[0][1] == 24, k)
check("改进水端", max(R(d, [], cfg(root="up"))["segs"], key=lambda s: s["n"])["n"] < 26)
check("图层名猜用途", [ns["guess_role"](x) for x in ("W-FRPT-SPRL-EQPM", "喷淋管", "自喷-喷头", "A-WALL", "喷淋")] == ["不用", "管线", "喷头", "不用", "喷头和管线"], [ns["guess_role"](x) for x in ("W-FRPT-SPRL-EQPM", "喷淋管", "自喷-喷头", "A-WALL", "喷淋")])
try:
    ns["parse_dn"]("3-32")
    check("管径表写错会说明", False)
except ValueError:
    check("管径表写错会说明", True)
big = {"groups": [], "loose": [], "pipes": []}
bt = []
for a in range(4):
    for b in range(4):
        d, t = sheet(rows=8, side=4, at=(a * 40000, b * 40000))
        big["groups"] += d["groups"]
        big["pipes"] += d["pipes"]
        bt += t
t0 = time.time()
n = R(big, bt, cfg())
dt = time.time() - t0
check("1024 个喷头的大图", len(n["at"]) == 1024 and len(set(s["net"] for s in n["segs"])) == 16, len(n["at"]))
check("大图识别够快（%.2f 秒）" % dt, dt < 3)
print("\n全部通过" if not fail else "\n%d 项失败" % fail)
if __name__ == "__main__":
    raise SystemExit(1 if fail else 0)
