"""参考开源项目重写的 Python 插件：离线测试它们的纯计算部分（不需要 Revit）。
每个脚本在「# Revit」分隔线之前只放纯 Python 函数，这里只执行那一段。用法：python tests/test_ref_ports.py"""
import pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "python-src"
SPLIT = re.compile(r"^# =+\n# Revit\n# =+$", re.M)
fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(extra)))
    fail += not cond


def load(pid):
    text = (SRC / pid / "script.py").read_text(encoding="utf-8")
    m = SPLIT.search(text)
    assert m, pid + " 缺少 Revit 分隔线"
    ns = {"__name__": "pure"}
    exec(compile(text[:m.start()], pid, "exec"), ns)
    return ns


# 标记对齐
ns = load("tag-align")
items = [("a", 0.0, 0.0), ("b", 3.0, 1.0), ("c", 1.0, 5.0)]
mv = ns["plan_moves"](items, "左对齐")
check("tag-align 左对齐", mv == {"b": (-3.0, 0.0), "c": (-1.0, 0.0)}, mv)
mv = ns["plan_moves"](items, "水平等间距")
check("tag-align 水平等间距", abs(mv["c"][0] - 0.5) < 1e-9 and "a" not in mv and "b" not in mv, mv)
mv = ns["plan_moves"](items, "上对齐")
check("tag-align 上对齐", mv == {"a": (0.0, 5.0), "b": (0.0, 4.0)}, mv)
pairs = ns["overlap_pairs"]([("x", (0, 0, 2, 1)), ("y", (1, 0.5, 3, 2)), ("z", (5, 5, 6, 6))])
check("tag-align 重叠", pairs == [("x", "y")], pairs)
check("tag-align 只碰边不算重叠", not ns["rects_overlap"]((0, 0, 1, 1), (1, 0, 2, 1)))

# 贴面
ns = load("snap-to-face")
check("snap 向上贴", abs(ns["plan_dz"]("up", 0.0, 1.0, 2.0, 1.01) - 2.01) < 1e-9)
check("snap 向下落", abs(ns["plan_dz"]("down", 3.0, 4.0, 1.5, 2.99) - (-1.51)) < 1e-9)
check("snap 留缝", abs(ns["plan_dz"]("down", 3.0, 4.0, 1.0, 3.0, gap=0.1) - (-0.9)) < 1e-9)
check("snap 汇总", ns["summary"]([1.0 / 304.8, -3.0 / 304.8])[1:] == (2.0, 3.0))

# 改名
ns = load("family-rename")
check("rename 非法字符", ns["name_problem"]("A:B") is not None and ns["name_problem"]("门-M1021") is None)
check("rename 前缀不重复加", ns["apply_rule"]("THL_门", "加前缀", "THL_") == "THL_门")
rows = [dict(cat="门", fam_id=1, fam="门A", type_id=11, typ="M1", new_fam="门B", new_typ=""),
        dict(cat="门", fam_id=1, fam="门A", type_id=12, typ="M2", new_fam="门B", new_typ="M1"),
        dict(cat="门", fam_id=2, fam="门C", type_id=21, typ="M1", new_fam="", new_typ="")]
fc, tc, errs = ns["check_plan"](rows)
check("rename 同族类型重名报错", any("类型名重复" in e for e in errs), errs)
rows[1]["new_typ"] = "M3"
fc, tc, errs = ns["check_plan"](rows)
check("rename 正常计划", not errs and fc == {1: "门B"} and tc == {12: "M3"}, (fc, tc, errs))
rows[2]["new_fam"] = "门B"
fc, tc, errs = ns["check_plan"](rows)
check("rename 同类别族重名报错", any("族名重复" in e for e in errs), errs)
r = ns["rows_from_csv"]([ns["HEAD"], ["门", "门A", "M1", "门B", "", "1", "11"]])
check("rename CSV 读取", r[0]["fam_id"] == 1 and r[0]["new_fam"] == "门B", r)

# 质检
ns = load("model-lint")
check("lint 同名参数", ns["duplicate_names"](["标记", "标记 ", "编号"]) == {"标记": 2})
check("lint 未使用", ns["unused"]([1, 2, 3], [2]) == [1, 3])
f = ns["Finding"]("X1", "warn", "测试")
f.add(5, "说明")
check("lint CSV 行", ns["csv_rows"]([f])[1] == ["X1", "警告", "测试", "5", "说明"])

# 马凳
ns = load("slab-chairs")
sq = [(0, 0), (3000, 0), (3000, 3000), (0, 3000)]
pts = ns["chair_points"](sq, [], 1000, 1000, 250, 250, stagger=False)
check("chairs 3x3 网格", len(pts) == 9, len(pts))
hole = [(1100, 1100), (1900, 1100), (1900, 1900), (1100, 1900)]
pts2 = ns["chair_points"](sq, [hole], 1000, 1000, 250, 250, stagger=False)
check("chairs 避开洞口", len(pts2) == 8 and all(not (x == 1250 and y == 1250) for x, y, a in pts2), pts2)
L = [(0, 0), (4000, 0), (4000, 1000), (1000, 1000), (1000, 4000), (0, 4000)]
pts3 = ns["chair_points"](L, [], 500, 500, 250, 250, stagger=False)
check("chairs L 形不出界", all(ns["point_in_poly"](x, y, L) for x, y, a in pts3) and len(pts3) > 0)
sz = ns["chair_size"](120, 15, 15, 10, 8, 10, 8, 12)
check("chairs 高度", sz["height"] == 120 - 15 - 18 - 15 - 18, sz)
try:
    ns["chair_size"](80, 15, 15, 12, 12, 12, 12, 12)
    check("chairs 板太薄报错", False)
except ValueError:
    check("chairs 板太薄报错", True)

# 连接
ns = load("join-batch")
check("join 去重", ns["unique_pairs"]([(1, 2), (2, 1), (3, 3), (2, 4)]) == [(1, 2), (2, 4)])

# 重复类型
ns = load("dup-types")
g = ns["group_duplicates"]([(1, "墙", ("a", 1)), (2, "墙", ("a", 1)), (3, "墙", ("a", 2)), (4, "板", ("a", 1))])
check("dup 分组", g == [[1, 2]], g)
check("dup 保留实例多的", ns["pick_keeper"]([1, 2], {2: 5, 1: 1}) == 2)

# 管道合并
ns = load("pipe-merge")
segs = [(1, (0, 0, 0), (10, 0, 0), 0.5), (2, (10.1, 0, 0), (20, 0, 0), 0.5),
        (3, (0, 5, 0), (10, 5, 0), 0.5), (4, (20, 0, 0), (20, 10, 0), 0.5)]
g = ns["collinear_groups"](segs)
check("merge 只合并共线的", g == [[1, 2]], g)
a, b = ns["extremes"](segs[:2])
check("merge 两端点", a == (0, 0, 0) and b == (20, 0, 0), (a, b))
check("merge 空缺", abs(ns["max_gap"](segs[:2]) - 0.1) < 1e-9)
sloped = [(1, (0, 0, 0), (10, 0, -0.1), 0.5), (2, (10, 0, -0.1), (20, 0, -0.2), 0.5)]
check("merge 带坡度", ns["collinear_groups"](sloped) == [[1, 2]])

# 工程量
ns = load("qty-summary")
t = {}
ns["add_row"](t, ("1F", "墙", "W200"), 10.0, 30.0, 6.0)
ns["add_row"](t, ("1F", "墙", "W200"), 5.0, 15.0, 3.0)
rows = ns["to_rows"](t)
check("qty 汇总", rows[0][3] == 2 and abs(rows[0][4] - 15 * 0.3048) < 1e-3, rows)
d = ns["diff"]({"a": 1, "b": 2}, {"b": 5, "c": 1})
check("qty 对比", d == [("b", 2, 5), ("a", 1, 0), ("c", 0, 1)], d)

# ---- 第二批 ----
ns = load("color-by-param")
c = ns["assign_colors"](["b", "", "a", "b"])
check("color 空值灰色、值稳定", c[""] == (190, 190, 190) and c["a"] == ns["PALETTE"][0] and c["b"] == ns["PALETTE"][1], c)
c = ns["assign_colors"]([str(i) for i in range(30)])
check("color 超出调色板也不重复", len(set(c.values())) == 30)
rows = ns["legend_rows"]({"a": [1], "": [2, 3]}, {"a": (255, 0, 0), "": (190, 190, 190)})
check("color 图例", rows[0] == ("<空>", 2, "#BEBEBE") and rows[1] == ("a", 1, "#FF0000"), rows)

ns = load("model-diff")
old = {"1": {"type": "A", "loc": [0, 0, 0], "p": {"标记": "1"}}, "2": {"type": "A", "loc": [0, 0, 0], "p": {}}}
new = {"1": {"type": "B", "loc": [1, 0, 0], "p": {"标记": "2"}}, "3": {"type": "A", "loc": [0, 0, 0], "p": {}}}
a, r, ch = ns["diff_snapshots"](old, new)
check("diff 增删", a == ["3"] and r == ["2"], (a, r))
check("diff 修改说明", len(ch["1"]) == 3 and ch["1"][0] == "类型：A → B" and "305 mm" in ch["1"][1], ch)
check("diff 微小移动不算", not ns["moved"]([0, 0, 0], [0.0001, 0, 0]))

ns = load("param-combine")
check("combine 字段", ns["fields_of"]("{标高}-{标记:03}") == ["标高", "标记"])
check("combine 补零", ns["render"]("{标高}-{标记:03}", {"标高": "1F", "标记": "7"}) == "1F-007")
check("combine 空值跳过", ns["render"]("{a}{b}", {"a": "x", "b": ""}) is None)
check("combine 空值保留", ns["render"]("{a}-{b}", {"a": "x"}, False) == "x-")

ns = load("param-lookup")
t = ns["parse_table"](['"类型","编码",数量', '"W200","Q-01",3', 'W100,,2', '"a,b","x"'])
check("lookup 读表", t == {"W200": "Q-01", "a,b": "x"}, t)
pl = ns["plan_writes"]([(1, "W200", ""), (2, "W200", "Q-01"), (3, "W100", "")], t)
check("lookup 只写需要改的", pl == [(1, "Q-01")], pl)

ns = load("select-by-value")
m = ns["match"]
check("select 包含忽略大小写", m("Fire Pipe", "包含", "fire"))
check("select 数字大于", m("2400 mm", ">", "2000") and not m("1800 mm", ">", "2000"))
check("select 数字相等", m("2400.0", "=", "2400") and m("1F", "=", "1F") and not m("1F", "=", "2F"))
check("select 为空", m("  ", "为空", "") and m("x", "不为空", ""))
check("select 非数字比较为假", not m("abc", ">", "1"))

ns = load("dup-instances")
k1 = ns["geo_key"](5, [(0, 0, 0), (10, 0, 0)])
k2 = ns["geo_key"](5, [(10, 0.0005 / 304.8, 0), (0, 0, 0)])
k3 = ns["geo_key"](5, [(0, 0, 0), (10, 1, 0)])
check("dup 端点顺序无关", k1 == k2 and k1 != k3)
d = ns["find_dups"]([(7, k1), (3, k2), (9, k3), (4, k1)])
check("dup 保留最小 id", d == [(3, [4, 7])], d)

ns = load("room-tag-place")
tx = ns["target_xy"]
check("room 中心", tx("房间中心", (0, 0), (10, 4), (1, 1), 1) == (5.0, 2.0))
check("room 左上角", tx("左上角", (0, 0), (10, 4), (1, 1), 1) == (1, 3))
check("room 小房间边距收缩", tx("右下角", (0, 0), (1, 1), (0, 0), 5) == (0.5, 0.5))

ns = load("crop-fit")
b = ns["union_box"]([((0, 0), (1, 1)), ((-2, 3), (0, 4))])
check("crop 合并", b == ((-2, 0), (1, 4)), b)
check("crop 外扩", ns["grow"](b, 1) == ((-3, -1), (2, 5)))
boxes = [((i, i), (i + 1, i + 1)) for i in range(99)] + [((1000, 1000), (1001, 1001))]
check("crop 剔除离群", ns["union_box"](ns["trim_outliers"](boxes))[1][0] < 1000)
check("crop 少量不剔除", len(ns["trim_outliers"](boxes[:10])) == 10)

print("\n全部通过" if not fail else "\n%d 项失败" % fail)
sys.exit(1 if fail else 0)
