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


def scene():
    """三维预览的场景类（scene3d.py 是纯 Python）。"""
    ns = {"__name__": "pure"}
    exec(compile((SRC / "_shared" / "scene3d.py").read_text(encoding="utf-8"), "scene3d", "exec"), ns)
    return ns["S3Scene"]()


# 土建与装修类插件的测试单独放在 test_arch_plugins.py，这里一起跑（CI 只调用本文件）
import test_arch_plugins, test_manage_plugins
fail += test_arch_plugins.fail
import test_cad_to_model
fail += test_cad_to_model.fail
import test_sprinkler_cad
fail += test_sprinkler_cad.fail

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
ar = ns["apply_rule"]
check("rename 去字", ar("THL_门", "去掉前几个字", "4") == "门" and ar("门_旧", "去掉后几个字", "2") == "门" and ar("门", "去掉前几个字", "3") == "门" and ar(" 门 ", "去掉首尾空格") == "门")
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

cfg = dict(sx=1000.0, sy=1000.0, edge=250.0, hole=250.0, stagger=False, ct=15.0, cb=15.0, top=(12.0, 12.0), bot=(12.0, 12.0), bar=12.0)
sc = scene()
size, n = ns["chairs_scene"](sc, [(x + 5000, y - 700) for x, y in sq], [], 150.0, cfg)
check("chairs 预览", n == 9 and len(sc.items if hasattr(sc, "items") else [1]) > 0 and "9 个" in sc.note, sc.note)
check("chairs 自定横筋和底脚", ns["chair_size"](150, 15, 15, 12, 12, 12, 12, 12, True, 300, 200)["shelf"] == 300 and ns["chair_size"](150, 15, 15, 12, 12, 12, 12, 12)["shelf"] == 240)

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

# ---- 工位小工具（常驻面板）----
import datetime as _dt
ns = load("desk-pulse")
st = ns["default_settings"]()
check("pulse 默认全开", all(v["on"] for v in st["items"].values()))
last = {r[0]: 0.0 for r in ns["REMINDERS"]}
check("pulse 20 分钟只到护眼", ns["due_ids"](last, st, 20 * 60) == ["eyes"], ns["due_ids"](last, st, 20 * 60))
st["items"]["eyes"]["on"] = False
check("pulse 关掉不提醒", ns["due_ids"](last, st, 20 * 60) == [])
q = ns["parse_quiet"]("12:00-13:30，23:00-1:00, 乱写")
check("pulse 解析不打扰", q == [(720, 810), (1380, 60)], q)
check("pulse 午休内", ns["in_quiet"](750, q) and not ns["in_quiet"](900, q))
check("pulse 跨午夜", ns["in_quiet"](30, q) and ns["in_quiet"](1400, q))
check("pulse 提肛 20 步", len(ns["steps_for"]("kegel")) == 20)
check("pulse mmss", ns["mmss"](125) == "2:05" and ns["mmss"](-3) == "0:00")

ns = load("desk-cat")
dx, dy = ns["pupil_offset"](0, 0, 400, 0)
check("cat 瞳孔最多 3", abs(dx - 3.0) < 1e-9 and dy == 0)
check("cat 按住只算一次", ns["edges"]({1, 2}, {1, 2, 3}) == 1 and ns["edges"]({1}, {1}) == 0)
check("cat 睡觉", ns["mood"](0, 0, 31 * 60) == "sleep" and ns["mood"](10, 0, 5) == "awake")
check("cat 里程碑", ns["milestone_hit"](99, 101) == 100 and ns["milestone_hit"](101, 102) is None)

ns = load("task-hud")
td = _dt.date(2026, 12, 18)   # 周五
check("hud 剩几天", ns["due_status"]("2026-12-21", td) == ("剩 3 天", "ok"))
check("hud 今天", ns["due_status"]("2026-12-18", td)[1] == "today")
check("hud 逾期", ns["due_status"]("2026-12-15", td) == ("逾期 3 天", "late"))
tasks = [{"due": "2026-12-15"}, {"due": "2026-12-10", "done": True}, {"due": "2026-12-17"}]
check("hud 拖延债", ns["debt_days"](tasks, td) == 4)
check("hud 周五是今天", ns["quick_due"]("周五", td) == "2026-12-18")
check("hud 下周一", ns["quick_due"]("下周一", td) == "2026-12-21")
check("hud 久未处理", len(ns["stale_tasks"]([{"due": "2026-12-01"}, {"due": "2026-12-17"}], td)) == 1)
check("hud 静音无台词", ns["pick_line"]("静音", "add", 3) == "")
check("hud 台词填数", "5" in ns["pick_line"]("毒舌监理", "overdue", 0, n=5))

ns = load("news-nook")
h = "<p>你好&nbsp;世界</p><script>x</script><br/>第二行 &amp; &#26631;"
check("news 去 HTML", ns["strip_html"](h) == "你好 世界\n\n第二行 & 标", repr(ns["strip_html"](h)))
check("news 摘要到句号", ns["summarize"]("一句话。" * 60, 30).endswith("。"))
check("news RSS 时间", ns["parse_time"]("Fri, 18 Dec 2026 08:05:00 +0800") == "2026-12-18 08:05")
check("news Atom 时间", ns["parse_time"]("2026-12-18T08:05:00Z") == "2026-12-18 08:05")
m = ns["merge_items"]([{"link": "a", "time": "1"}], [{"link": "a", "time": "3"}, {"link": "b", "time": "2"}])
check("news 去重排序", [x["link"] for x in m] == ["a", "b"] and m[0]["time"] == "3", m)
check("news 地址校验", ns["valid_feed_url"]("https://sspai.com/feed") and not ns["valid_feed_url"]("ftp://x"))
check("news 默认订阅地址都合法", all(ns["valid_feed_url"](u) for g, n, u in ns["DEFAULT_FEEDS"] + ns["EXTRA_FEEDS"]))
_all = [u for g, n, u in ns["DEFAULT_FEEDS"] + ns["EXTRA_FEEDS"]]
check("news 内置源不重复", len(_all) == len(set(_all)))
cfg = {}
check("news 首次装默认源", ns["sync_default_feeds"](cfg, ns["DEFAULT_FEEDS"]) == len(ns["DEFAULT_FEEDS"]))
cfg["feeds"] = cfg["feeds"][1:]   # 用户删掉第一个
check("news 删过的默认源不加回", ns["sync_default_feeds"](cfg, ns["DEFAULT_FEEDS"]) == 0)
old = {"feeds": [{"group": "科技", "name": "少数派", "url": "https://sspai.com/feed"}]}
check("news 老配置补上新默认源", ns["sync_default_feeds"](old, [("科技", "少数派", "https://sspai.com/feed"), ("x", "新", "https://a.b/c")]) == 1)
ch = ns["catalog_choices"](old["feeds"], [("科技", "少数派", "https://sspai.com/feed"), ("x", "y", "https://y.z/f")])
check("news 添加列表只列未订阅", [c[1][2] for c in ch] == ["https://y.z/f"], ch)

ns = load("view-snap")
pts = ns["arrow_head"](0, 0, 10, 0, 2)
check("snap 箭头尖在终点", pts[0] == (10, 0) and all(p[0] < 10 for p in pts[1:]))
check("snap 线宽", ns["stroke_for"](1920) == 4.0 and ns["stroke_for"](100) == 2.0)
check("snap 矩形", ns["rect_norm"](5, 6, 1, 2) == (1, 2, 4, 4))
check("snap 文件名", ns["safe_filename"]('项目:A/B*1') == "项目_A_B_1")
check("snap 裁到屏幕", ns["clamp_rect"](-10, -10, 100, 100, 0, 0, 50, 50) == (0, 0, 50, 50))
check("snap 屏幕外为空", ns["clamp_rect"](100, 100, 200, 200, 0, 0, 50, 50) is None)

ns = load("word-float")
c = ns["review"]({}, True, td)
check("word 答对进一盒", c["box"] == 1 and c["due"] == "2026-12-19")
c = ns["review"]({"box": 4}, False, td)
check("word 答错回零", c["box"] == 0 and c["due"] == "2026-12-18")
ws = [("a", "甲"), ("b", "乙"), ("c", "丙")]
cards = {"B|b": {"box": 2, "due": "2026-12-17"}}
check("word 先复习到期", ns["pick_next"](ws, cards, td, "B") == ("b", "乙"))
check("word 再学新词", ns["pick_next"](ws, {}, td, "B", avoid="a") == ("b", "乙"))
check("word 新词限量", ns["pick_next"](ws, {}, td, "B", new_today=20) is None)
check("word 词表解析", ns["parse_wordlist"]("# 注释\nbeam,梁\ncolumn\t柱\n\nbad") == [("beam", "梁"), ("column", "柱")])
check("word 进度", ns["progress"](ws, {"B|a": {"box": 5}, "B|b": {"box": 1}}, "B") == (2, 1, 3))
check("word 词书各 40 个且不重复", all(len(v) == 40 and len(set(w for w, m in v)) == 40 for v in ns["BOOKS"].values()))

ns = load("clip-hub")
hh = ns["add_history"](["a", "b"], "b")
check("clip 重复挪前", hh == ["b", "a"])
check("clip 空白忽略", ns["add_history"](["a"], "  ") == ["a"])
check("clip 上限", len(ns["add_history"]([str(i) for i in range(100)], "x")) == 100)
check("clip 变量", ns["expand_vars"]("{date} {date_cn}", _dt.datetime(2026, 12, 18, 9, 5)) == "2026-12-18 2026年12月18日")
check("clip 搜索", ns["matches"]("图纸 说明 A", "说明 图") and not ns["matches"]("abc", "x"))

# ---- 借鉴热门 BIM/AI 项目（2026-12）----
ns = load("sheet-qr")
check("qr 版本选择", ns["qr_pick_version"](1) == 1 and ns["qr_pick_version"](15) == 2 and ns["qr_pick_version"](10000) is None)
check("qr RS 纠错码", ns["rs_ecc"]([32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17], 10)
      == [196, 35, 39, 119, 235, 215, 231, 226, 93, 23])
mq = ns["qr_matrix"]("https://tianheluo.com/verify?s=A-101&r=3")
n = len(mq)
check("qr 尺寸", n in (25, 29, 33) and all(len(r) == n for r in mq), n)
check("qr 定位图形", mq[0][:7] == [True] * 7 and mq[1][1:6] == [False] * 5 and mq[3][2:5] == [True] * 3)
check("qr 暗模块", mq[n - 8][8] is True)
runs = ns["row_runs"]([[True, True, False, True], [False, False, False, False]])
check("qr 行区段", runs == [(0, 0, 1), (0, 3, 3)], runs)
u = ns["build_url"]("https://tianheluo.com/verify", "A-101", "3", "2026-12-18", "一期", "https://x.cn/a.csv?o=1")
check("qr 网址", u == "https://tianheluo.com/verify?s=A-101&r=3&d=2026-12-18&p=%E4%B8%80%E6%9C%9F&src=https%3A%2F%2Fx.cn%2Fa.csv%3Fo%3D1", u)
check("qr 标记往返", ns["parse_tag"](ns["stamp_tag"]("A-1", "2")) == ("A-1", "2") and ns["parse_tag"]("abc") is None)
check("qr 过期", ns["outdated"]({"A": "1", "B": "2"}, {"A": "1", "B": "3", "C": "1"}) == [("B", "2", "3")])
check("qr 右下角", ns["corner_origin"]((0, 0, 100, 50), 10, 5, "右下") == (85, 5))
check("qr 左上角", ns["corner_origin"]((0, 0, 100, 50), 10, 5, "左上") == (5, 35))
check("qr 清单表头", ns["csv_rows"]([("B", "b", "", ""), ("A", "a", "2", "d")])[1] == ["A", "2", "d", "a"])
try:
    ns["qr_matrix"]("x" * 500)
    check("qr 太长报错", False)
except ValueError:
    check("qr 太长报错", True)

ns = load("web-preview")
check("网页 类别配色稳定", ns["hash_color"]("管件") == ns["hash_color"]("管件") and all(0 <= v <= 1 for v in ns["hash_color"]("x")))
check("网页 颜色量化", ns["rgba_key"]((0.5, 0.51, 1.2), 0.0) == (0.5, 0.5, 1.0, 0.08))
q = ns["quantize"]([0.0, 0.0, 0.0, 10.0, 5.0, 2.0], [0.0, 0.0, 0.0], [10.0, 5.0, 2.0])
check("网页 坐标量化", list(q) == [0, 0, 0, 65535, 65535, 65535], list(q))
g = {(0, 1.0, 1.0, 1.0, 1.0): ([0, 0, 0, 1, 0, 0, 0, 1, 0], [0])}
d = __import__("json").loads(ns["pack"](g, ["墙"], [[1, 0, "", "", ""]], "t"))
check("网页 打包", d["bmax"] == [1, 1, 0] and len(d["batches"]) == 1 and d["batches"][0]["cat"] == 0)
check("网页 大小", ns["human_size"](3 << 20) == "3.0 MB" and ns["human_size"](10) == "1 KB")

ns = load("energy-score")
check("能耗 朝向", [ns["orient_of"](0, 1), ns["orient_of"](1, 0), ns["orient_of"](0, -1), ns["orient_of"](-1, 0)] == ["N", "E", "S", "W"])
check("能耗 正北偏角", ns["orient_of"](0, 1, 90) == "E")
parts = [{"kind": "wall", "area": 60.0, "u": None, "orient": "S"}, {"kind": "win", "area": 40.0, "u": None, "orient": "S"},
         {"kind": "wall", "area": 100.0, "u": None, "orient": "N"}, {"kind": "roof", "area": 100.0, "u": None, "orient": None}]
w, _, _ = ns["wwr_by_orient"](parts)
check("能耗 窗墙比", abs(w["S"] - 0.4) < 1e-9 and w["N"] == 0.0, w)
r = ns["evaluate"](parts, 100.0, 300.0, "寒冷（北京）")
check("能耗 限值建筑约 60 分", r["score"] == 60 and r["grade"] == "C", (r["score"], r["eui"], r["ref_eui"]))
bad = [dict(p) for p in parts]
bad[1]["area"] = 100.0
bad[1]["u"] = 5.0
r2 = ns["evaluate"](bad, 100.0, 300.0, "寒冷（北京）")
check("能耗 大窗单玻扣分", r2["score"] < r["score"] and any("窗墙比" in t for t in r2["tips"]), (r2["score"], r2["tips"]))
good = [dict(p, u=0.2) for p in parts]
r3 = ns["evaluate"](good, 100.0, 300.0, "寒冷（北京）")
check("能耗 好保温加分", r3["score"] > 80, r3["score"])
check("能耗 报表", ns["report_rows"](r)[2][1] == r["score"])

ns = load("model-patrol")
lv = [(0.0, "F1"), (10.0, "F2")]
check("巡检 楼层", ns["level_of"](-3, lv) == "F1" and ns["level_of"](9.8, lv) == "F2" and ns["level_of"](5, lv) == "F1")
iss = [{"kind": "警告", "pt": (1, 1, 1), "level": "F1", "ids": [1]}, {"kind": "警告", "pt": (2, 2, 1), "level": "F1", "ids": [1, 2]},
       {"kind": "开口端", "pt": (16, 1, 1), "level": "F1", "ids": [3]}, {"kind": "警告", "pt": (100, 100, 1), "level": "F2", "ids": [4]}]
st = ns["plan_stops"](iss, 15.0, 1.0, 10)
check("巡检 零散并邻格", len(st) == 2 and len(st[0]["items"]) == 3, [len(s["items"]) for s in st])
check("巡检 范围", st[0]["box"] == (0, 0, 0, 17, 3, 2), st[0]["box"])
check("巡检 名字", ns["stop_name"](0, st[0], "机房").startswith("THL巡检 01 · F1 机房 · 3 项（警告）"))
check("巡检 视图名去非法字", ns["safe_view_name"]("a{b}:c") == "a b  c")
check("巡检 构件去重", ns["dedupe_ids"](iss[:2]) == [1, 2])

# ---- 协同联结（2026-12）----
ns = load("bi-feed")
check("BI CSV 转义", ns["csv_text"]([["a,b", 'x"y', 1.50, None, True]]) == '"a,b","x""y",1.5,,1\r\n')
check("BI 浮点", ns["csv_cell"](0.0) == "0" and ns["csv_cell"](2.123456) == "2.1235")
sm = ns["summarize"]([{"类别": "墙", "体积m3": 1.0, "面积m2": None, "长度m": 2.0}, {"类别": "墙", "体积m3": 2.0},
                      {"类别": "门"}])
check("BI 类别汇总", sm == [["墙", 2, 3.0, 0.0, 2.0], ["门", 1, 0.0, 0.0, 0.0]], sm)
mq = ns["m_query"]("D:\\数据\\构件.csv", ["体积m3"])
check("BI M 公式", 'File.Contents("D:\\数据\\构件.csv")' in mq and '{"体积m3", type number}' in mq and mq.endswith("    Typed"), mq)
check("BI 无数字列", ns["m_query"]("a.csv", []).endswith("    Promoted"))
pb = __import__("json").loads(ns["pbids"]("D:\\x"))
check("BI pbids", pb["connections"][0]["details"] == {"protocol": "folder", "address": {"path": "D:\\x"}})
h, cr = ns["history_rows"]("t", "m", {"构件数": 5, "警告数": 2}, [("墙", 3)])
check("BI 历史", h[:4] == ["t", "m", 5, 0] and h[4] == 2 and cr == [["t", "m", "墙", 3]], h)
check("BI 文件名", ns["safe_name"]("a/b:c") == "a_b_c")

ns = load("clash-back")
XML = b"""<?xml version="1.0" encoding="UTF-8"?>
<exchange><batchtest name="b" units="m"><clashtests>
<clashtest name="\xe7\xbb\x99\xe6\xb0\xb4 vs \xe7\xbb\x93\xe6\x9e\x84"><clashresults>
<clashresult name="Clash1" guid="g1" status="new" distance="-0.120"><description>Hard</description>
<clashpoint><pos3f x="1" y="2" z="3"/></clashpoint><gridlocation>A-1 : F1</gridlocation>
<clashobjects>
<clashobject><objectattribute><name>Element ID</name><value>12345</value></objectattribute><layer>F1</layer>
<pathlink><node>File</node><node>Proj_MEP.nwc</node><node>F1</node></pathlink>
<smarttags><smarttag><name>Item Name</name><value>Pipe</value></smarttag></smarttags></clashobject>
<clashobject><objectattribute><name>\xe5\x85\x83\xe7\xb4\xa0 ID</name><value>678</value></objectattribute>
<pathlink><node>Other.nwc</node></pathlink></clashobject>
</clashobjects></clashresult>
<clashgroup name="g"><clashresults><clashresult name="Clash2" status="resolved" distance="-0.01"><clashobjects/></clashresult></clashresults></clashgroup>
</clashresults></clashtest></clashtests></batchtest></exchange>"""
cl = ns["parse_report"](XML)
check("碰撞 解析数量", len(cl) == 2, len(cl))
c0 = cl[0]
check("碰撞 字段", c0["test"] == "给水 vs 结构" and c0["status"] == "新建" and c0["distance"] == -0.12 and c0["point"] == (1.0, 2.0, 3.0)
      and c0["grid"] == "A-1 : F1", c0)
check("碰撞 构件", [o["id"] for o in c0["objs"]] == [12345, 678] and c0["objs"][0]["file"] == "Proj_MEP.nwc"
      and c0["objs"][0]["name"] == "Pipe", c0["objs"])
check("碰撞 分组里的结果", cl[1]["name"] == "Clash2" and cl[1]["status"] == "已解决")
check("碰撞 同模型判断", ns["same_model"]("Proj_MEP_F1.nwc", "Proj_MEP") and ns["same_model"]("Proj_MEP.rvt", "Proj_MEP")
      and not ns["same_model"]("Other.nwc", "Proj_MEP") and ns["same_model"]("", "x"))
check("碰撞 汇总", ns["summary"](cl) == {"给水 vs 结构": {"新建": 1, "已解决": 1}})
check("碰撞 视图名", ns["view_name"](c0) == "THL碰撞 给水 vs 结构 · Clash1 · A-1   F1", ns["view_name"](c0))
check("碰撞 范围", ns["union_box"]([(0, 0, 0, 1, 1, 1), None, (2, -1, 0, 3, 0, 5)], 1) == (-1, -2, -1, 4, 2, 6))

ns = load("lan-view")
tk = ns["make_token"]()
check("局域网 访问码", len(tk) == 6 and all(c in "abcdefghjkmnpqrstuvwxyz23456789" for c in tk), tk)
check("局域网 URL 往返", ns["url_unquote"](ns["url_quote"]("图纸/A 1.pdf")) == "图纸/A 1.pdf" and ns["url_quote"]("a b") == "a%20b")
check("局域网 坏转义", ns["url_unquote"]("%zz%4") == "%zz%4")
r = ns["parse_request"]("GET /f/%E5%9B%BE.pdf?k=abc&x=1 HTTP/1.1\r\nHost: x\r\n\r\n")
check("局域网 请求解析", r == ("GET", "/f/图.pdf", {"k": "abc", "x": "1"}), r)
check("局域网 坏请求", ns["parse_request"]("") is None)
check("局域网 路径越界", ns["safe_parts"]("a/../b") is None and ns["safe_parts"]("C:/x") is None and ns["safe_parts"]("a//b/") == ["a", "b"])
check("局域网 MIME", ns["mime_of"]("A.PDF") == "application/pdf" and ns["mime_of"]("x.dwg") == "application/octet-stream")
check("局域网 选 IP", ns["pick_ip"](["169.254.1.1", "10.0.0.5", "192.168.1.9", "127.0.0.1"]) == "192.168.1.9"
      and ns["pick_ip"](["172.20.1.1", "8.8.8.8"]) == "172.20.1.1" and ns["pick_ip"](["127.0.0.1"]) is None)
pg = ns["render_page"]("项目<1>", True, ["图纸"], [("A.pdf", False, 2048), ("子", True, 0)], "tk")
check("局域网 页面", "项目&lt;1&gt;" in pg and "/f/%E5%9B%BE%E7%BA%B8/%E5%AD%90/?k=tk" in pg and "2 KB" in pg and "上一级" in pg
      and "/model" not in pg, pg)
check("局域网 首页有模型", "/model?k=tk" in ns["render_page"]("t", True, [], None, "tk"))
hd = ns["http_head"](404, "text/plain", 3)
check("局域网 响应头", hd.startswith(b"HTTP/1.1 404 Not Found\r\n") and b"Content-Length: 3" in hd and hd.endswith(b"\r\n\r\n"))

ns = load("proj-vault")
check("文件柜 模板清理", ns["clean_template"](["a\\b", "a/b", "", "../x", "C:/y/z", " c "]) == ["a/b", "x", "y/z", "c"])
check("文件柜 缺的目录", ns["missing_dirs"](["01/A", "02"], {"01/a"}) == ["02"])
check("文件柜 归档目录", ns["archive_folder"](ns["DEFAULT_TEMPLATE"]) == "07_成果归档" and ns["archive_folder"](["x"]) == "07_成果归档")
check("文件柜 归档名", ns["archive_name"]("20261218", "施工图/第1版") == "20261218_施工图_第1版")
pi = ns["path_issue"]
check("文件柜 路径问题", pi("", False, None) == "没有路径" and pi("D:\\p\\a.dwg", False, "D:\\p") == "文件找不到"
      and "桌面" in pi("C:\\Users\\yu\\Desktop\\a.dwg", True, "D:\\p") and pi("D:\\p\\a.dwg", True, "D:\\P\\") == ""
      and pi("D:\\q\\a.dwg", True, "D:\\p") == "不在项目文件夹里" and "共享盘" in pi("\\\\nas\\a.dwg", True, "D:\\p")
      and pi("D:\\q\\a.dwg", True, None) == "")
mr = ns["manifest_rows"]([("a.pdf", 10, "ff", "D:\\a.pdf")], "m", "u", "t")
check("文件柜 清单", mr[1] == ["a.pdf", 10, "ff", "D:\\a.pdf", "m", "u", "t"])

ns = load("submit-log")
check("报审 批次号", ns["next_batch_id"]([]) == "B001" and ns["next_batch_id"]([{"id": "B009"}, {"id": "x"}]) == "B010")
rows = [["某某项目审查意见"], ["序号", "图 号", "审查意见", "设计回复", "状态"], [1, "A-101", "梁高不足", "", ""],
        [2, "A-102", "补充说明", "已补", "已关闭"], ["", "", "", "", ""]]
cs = ns["parse_comments"](rows)
check("报审 意见解析", len(cs) == 2 and cs[0] == {"no": "1", "sheet": "A-101", "text": "梁高不足", "reply": "", "state": "待回复"}
      and cs[1]["state"] == "已关闭", cs)
check("报审 认不出表头", ns["parse_comments"]([["a", "b"]]) is None)
check("报审 未关闭", ns["is_open"]({"state": "待回复"}) and not ns["is_open"]({"state": "已关闭"}) and ns["is_open"]({}))
bs = [{"id": "B001", "name": "一次", "date": "2026-11-01", "status": "已通过", "sheets": [{"no": "A-101", "rev": "1"}], "comments": []},
      {"id": "B002", "name": "二次", "date": "2026-12-01", "status": "有意见待回复", "sheets": [{"no": "A-101", "rev": "2"}],
       "comments": [{"sheet": "A-101", "state": "待回复"}]}]
ov = ns["sheet_overview"](bs, [("A-101", "平面", "2"), ("A-102", "立面", "")])
check("报审 总览", ov[0] == ["A-101", "平面", "2", 2, "二次", "2026-12-01", "有意见待回复", 1] and ov[1][6] == "从未报审", ov)
check("报审 升版提示", ns["rev_changed"](bs[0], {"A-101": "2"}) == [("A-101", "1", "2")] and ns["rev_changed"](bs[1], {"A-101": "2"}) == [])
check("报审 目录", ns["catalog_rows"](bs[0])[1] == [1, "A-101", "", "1", "2026-11-01"])
check("报审 空意见表", len(ns["comment_rows"](bs[0], 3)) == 4)
al = dict(ns["acad_ledger"](bs[1]))
check("报审 AutoCAD 台账", al["图纸"][0] == ["系统", "出", "布局", "图号", "图名", "新版本"] and al["图纸"][1][:4] == ["二次", 1, "A-101", "A-101"]
      and al["系统"][1][0] == "二次" and al["系统"][1][4] == "B002", al)
# 规范校核 / 模型体检共用纯计算（_shared/code_rules.py）
import xml.etree.ElementTree as _ET, zipfile as _zf, tempfile as _tf, os as _os
ns = {"__name__": "pure"}
exec(compile((SRC / "_shared" / "code_rules.py").read_text(encoding="utf-8"), "code_rules", "exec"), ns)
check("规范 防火门等级", ns["cr_fire_grade"]("FM甲1221") == "a" and ns["cr_fire_grade"]("乙级防火门 1021") == "b" and ns["cr_fire_grade"]("M1021") is None)
G = {"a": 1.5, "b": 1.0, "c": 0.5}
check("规范 耐火极限解析", ns["cr_parse_hours"]("1.5h") == 1.5 and ns["cr_parse_hours"]("90min") == 1.5
      and ns["cr_parse_hours"]("1.00 小时") == 1.0 and ns["cr_parse_hours"]("甲级", G) == 1.5 and ns["cr_parse_hours"]("") is None)
check("规范 判定", ns["cr_fails"](">=", 1.0, 1.5) and not ns["cr_fails"](">=", 1.5, 1.5) and ns["cr_fails"]("<=", 0.18, 0.175))
r = ns["cr_row"]("防火门耐火极限", 102, "防火门 FM-102", 1.0, ">=", 1.5, "h", "GB 50016 第6.5.1条")
check("规范 输出形态", r["text"] == "防火门 FM-102，防火门耐火极限 1.0h，规范要求 ≥1.5h（GB 50016 第6.5.1条）" and r["eid"] == 102, r["text"])
cfg = ns["cr_cfg"]({"room-height.living_m": 2.5, "clause_room-height": ""}, "room-height")
check("规范 设置合并", cfg["living_m"] == 2.5 and cfg["wet_m"] == 2.2 and cfg["clause"].startswith("GB 50096"))
check("规范 房间分类", ns["cr_room_class"]("主卧室", cfg) == "living" and ns["cr_room_class"]("公共卫生间", cfg) == "wet"
      and ns["cr_room_class"]("走道", cfg) == "other")
check("规范 楼梯类别", ns["cr_stair_profile"]("busy")[2:] == (0.28, 0.165) and ns["cr_stair_profile"]("??")[0] == "other")
ids_xml = """<ids:ids xmlns:ids="http://standards.buildingsmart.org/IDS" xmlns:xs="http://www.w3.org/2001/XMLSchema">
<ids:info><ids:title>t</ids:title></ids:info><ids:specifications>
<ids:specification name="门要有耐火等级" ifcVersion="IFC4" instructions="防火门交付要求">
 <ids:applicability minOccurs="0"><ids:entity><ids:name><ids:simpleValue>IFCDOOR</ids:simpleValue></ids:name></ids:entity></ids:applicability>
 <ids:requirements>
  <ids:property cardinality="required"><ids:propertySet><ids:simpleValue>Pset_DoorCommon</ids:simpleValue></ids:propertySet>
   <ids:baseName><ids:simpleValue>FireRating</ids:simpleValue></ids:baseName>
   <ids:value><xs:restriction base="xs:string"><xs:enumeration value="1.5h"/><xs:enumeration value="1.0h"/></xs:restriction></ids:value></ids:property>
  <ids:attribute><ids:name><ids:simpleValue>Name</ids:simpleValue></ids:name><ids:value><xs:restriction base="xs:string"><xs:pattern value="FM.*"/></xs:restriction></ids:value></ids:attribute>
  <ids:material><ids:value><ids:simpleValue>x</ids:simpleValue></ids:value></ids:material>
 </ids:requirements></ids:specification>
<ids:specification name="墙厚" ifcVersion="IFC4"><ids:applicability><ids:entity><ids:name><ids:simpleValue>IFCWALL</ids:simpleValue></ids:name></ids:entity></ids:applicability>
 <ids:requirements><ids:property cardinality="optional"><ids:propertySet><ids:simpleValue>P</ids:simpleValue></ids:propertySet><ids:baseName><ids:simpleValue>Width</ids:simpleValue></ids:baseName>
 <ids:value><xs:restriction base="xs:double"><xs:minInclusive value="200"/><xs:maxExclusive value="400"/></xs:restriction></ids:value></ids:property></ids:requirements></ids:specification>
</ids:specifications></ids:ids>"""
specs = ns["cr_ids_parse"](_ET.fromstring(ids_xml))
check("IDS 解析", len(specs) == 2 and specs[0]["entities"] == ["IFCDOOR"] and specs[0]["reqs"][0]["name"] == "FireRating"
      and specs[0]["reqs"][0]["value"]["eq"] == ["1.5h", "1.0h"] and specs[0]["unsupported"] == ["要求 material"], specs[0])
f0, f1, w = specs[0]["reqs"][0], specs[0]["reqs"][1], specs[1]["reqs"][0]
check("IDS 判定", ns["cr_ids_eval"](f0, True, "1.5h") is None and ns["cr_ids_eval"](f0, True, "0.5h") is not None
      and ns["cr_ids_eval"](f0, False, None)[2] == "缺参数或为空" and ns["cr_ids_eval"](f1, True, "FM甲1221") is None
      and ns["cr_ids_eval"](f1, True, "M1021") is not None)
check("IDS 数值范围", ns["cr_ids_eval"](w, True, "240 mm") is None and ns["cr_ids_eval"](w, True, "400") is not None
      and ns["cr_ids_eval"](w, False, None) is None)
check("IFC GUID", ns["cr_ifc_guid"]("00000000000000000000000000000000") == "0" * 22
      and ns["cr_ifc_guid_expand"](ns["cr_ifc_guid"]("1d2e3f40aa11bb22cc33dd44ee55ff66")) == "1d2e3f40aa11bb22cc33dd44ee55ff66"
      and ns["cr_ifc_guid"]("ffffffffffffffffffffffffffffffff") == "3" + "$" * 21)
r["guid"] = ns["cr_ifc_guid"]("1d2e3f40aa11bb22cc33dd44ee55ff66")
r["camera"] = ns["cr_bcf_camera"]((0, 0, 0), (1, 1, 3))
hint = ns["cr_row"]("低窗台防护", 7, "窗 C1", level="hint", note="x")
topics = ns["cr_rows_to_topics"]([r, hint])
_p = _os.path.join(_tf.mkdtemp(), "t.bcfzip")
ns["cr_bcf_write"](_p, topics, project="测试")
_z = _zf.ZipFile(_p)
_names = _z.namelist()
_mk = [n for n in _names if n.endswith("markup.bcf")]
_vp = _ET.fromstring(_z.read([n for n in _names if n.endswith(".bcfv")][0]))
check("BCF 包", "bcf.version" in _names and len(_mk) == 1 and len(topics) == 1
      and _vp.find("Components/Selection/Component").get("IfcGuid") == r["guid"]
      and _ET.fromstring(_z.read(_mk[0])).find("Topic/Title").text.startswith("[防火门耐火极限]"), _names)
s, ded = ns["cr_health_score"]({"warnings": 1000, "code_error": 3})
check("体检打分封顶", s == 100 - 15 - 3 and ded[2] == ("Revit 警告", 1000, 15), (s, ded))
check("体检等级", ns["cr_grade"](95)[0] == "优" and ns["cr_grade"](10)[0] == "差")
html = ns["cr_html_report"]("体检<x>", [("模型", "a&b")], s, ded, [("墙", 10), ("门", 3)], [r, hint], [("防火门", 1)])
check("体检报告转义", "体检&lt;x&gt;" in html and "a&amp;b" in html and "<script" not in html and r["guid"] in html)
check("JSON 结果", '"eid": 102' in ns["cr_json_dump"]([r], [("model", "m")]) and "camera" not in ns["cr_json_dump"]([r], []))
# 净高与覆土检查
ns = load("clearance-check")
rules, d = ns["parse_rules"](["道路=1200; 路面＝1200mm", "其他=700"], 600)
check("净高覆土 规则解析", rules == [("道路", 1200.0), ("路面", 1200.0)] and d == 700.0, (rules, d))
check("净高覆土 按名取要求", ns["required_for"]("城市道路 300厚", rules, d) == 1200.0 and ns["required_for"]("绿地", rules, d) == 700.0)
try:
    ns["parse_rules"](["道路 1200"], 700)
    check("净高覆土 规则格式错要报错", False)
except ValueError:
    check("净高覆土 规则格式错要报错", True)
ts = ns["sample_ts"](10.0, 3.0)
check("净高覆土 测点", len(ts) == 4 and abs(ts[0] - 0.05) < 1e-9 and abs(ts[-1] - 0.95) < 1e-9, ts)
check("净高覆土 测点上限", len(ns["sample_ts"](1000.0, 1.0)) == 25)
check("净高覆土 判定", ns["judge"](2100, 2200) == ("不满足", -100) and ns["judge"](2200, 2200)[0] == "满足" and ns["judge"](None, 2200)[0] == "没测到")
check("净高覆土 立管", ns["is_mostly_vertical"]((0, 0, 0), (0.1, 0, 5)) and not ns["is_mostly_vertical"]((0, 0, 0), (5, 0, 0.3)))
rows = [{"cat": "水管", "verdict": "不满足", "gap": -100}, {"cat": "水管", "verdict": "满足", "gap": 50}, {"cat": "风管", "verdict": "没测到", "gap": None}]
check("净高覆土 汇总", ns["summarize"](rows) == [("水管", 2, 1, 0, -100), ("风管", 1, 0, 1, None)] or ns["summarize"](rows) == [("风管", 1, 0, 1, None), ("水管", 2, 1, 0, -100)])
check("净高覆土 排序", [r["verdict"] for r in ns["sort_rows"](rows)] == ["不满足", "没测到", "满足"])

# 常用族库
ns = load("family-lib")
check("族库 认族文件", ns["is_family_file"]("门.rfa") and not ns["is_family_file"]("门.0003.rfa") and not ns["is_family_file"]("a.rvt"))
check("族库 关键字", ns["keyword_match"]("机电 / 消火栓 DN65", "消火栓 65") and not ns["keyword_match"]("机电 / 喷头", "消火栓"))
check("族库 显示名", ns["label_of"]("/lib/机电/给排水/阀门.rfa", "/lib") == "机电 / 给排水 / 阀门", ns["label_of"]("/lib/机电/给排水/阀门.rfa", "/lib"))
check("族库 最近", ns["push_recent"](["a", "b", "c"], ["c", "d"], cap=3) == ["c", "d", "a"])
check("族库 文件名", ns["safe_file_name"]('a/b:c') == "a_b_c")

# 共享参数批量添加
ns = load("param-bind")
rows = ns["parse_param_lines"]("# 注释\n井号,文字,井\n井深，长度\n是否报审|是否\n井号,整数")
check("共享参数 清单解析", rows == [("井号", "Text", "井"), ("井深", "Length", "天河落"), ("是否报审", "YesNo", "天河落")], rows)
for bad in ("a,不知道", "a[1],文字"):
    try:
        ns["parse_param_lines"](bad)
        check("共享参数 清单错要报错 " + bad, False)
    except ValueError:
        check("共享参数 清单错要报错 " + bad, True)
plan = ns["plan_bindings"](["A", "B", "C", "D"], {"B": (True, set(["门"])), "C": (True, set(["门", "窗"])), "D": (False, set(["门"]))}, ["门", "窗"], True)
check("共享参数 绑定计划", [a for _, a, _ in plan] == ["new", "add", "skip", "clash"], plan)

# 管网纵断面图
ns = load("pipe-profile")
segs = [("s2", (10, 0, 0), (20, 0, -0.1)), ("s1", (0, 0, 0.1), (9, 0, 0)), ("s3", (30, 0, -0.3), (21, 0, -0.2))]
ch = ns["order_chain"](segs)
check("纵断面 排序", [c[0] for c in ch] == ["s1", "s2", "s3"] and ch[2][1] == (21, 0, -0.2), ch)
st = ns["chain_stations"](ch)
check("纵断面 桩号", st == [(0.0, 9.0), (10.0, 20.0), (21.0, 30.0)], st)
check("纵断面 反向", ns["order_chain"](segs, reverse=True)[0][0] == "s3")
s, off = ns["project_station"](ch, st, (9.5, 0.4))
check("纵断面 井投到空档", abs(s - 9.5) < 1e-9 and abs(off - 0.4) < 1e-9, (s, off))
p = ns["point_at"](ch, st, 9.5)
check("纵断面 空档插值", abs(p[0] - 9.5) < 1e-9 and abs(p[2] - 0.0) < 1e-9, p)
check("纵断面 坡度", abs(ns["slope_permil"](1.0, 0.95, 20.0) + 2.5) < 1e-9)
check("纵断面 桩号格式", ns["fmt_station"](1012.345) == "K1+012.35" and ns["fmt_station"](5) == "K0+005.00", ns["fmt_station"](1012.345))
check("纵断面 桩号去重", ns["merge_stations"]([0, 5, 5.01, 10], 0.05) == [0, 5, 10])
check("纵断面 基准", ns["datum_of"]([3.2, 5.0]) == 2.0)

# 测量点生成地形
ns = load("survey-topo")
txt = "点号,编码,Y,X,H\n1,,500100.123,3300200.456,12.3\n2,JD,500110,3300210,0\n3,,500120,3300220,13.1\n"
check("地形 猜 CASS", ns["guess_format"](txt) == "cass")
pts, bad = ns["parse_points"](txt, "cass")
check("地形 读 CASS", len(pts) == 3 and pts[0] == ("1", 500100.123, 3300200.456, 12.3) and bad == [1], (pts, bad))
keep, drop = ns["clean_points"](pts + [("4", 500100.1234, 3300200.4561, 12.0)])
check("地形 剔除 0 高程和重复点", [p[0] for p in keep] == ["1", "3"] and len(drop) == 2, drop)
pts2, _ = ns["parse_points"]("1 2 3\n4 5 6", "nez")
check("地形 N,E,Z 无点号", pts2 == [("P1", 2.0, 1.0, 3.0), ("P2", 5.0, 4.0, 6.0)], pts2)
check("地形 猜 E,N,Z", ns["guess_format"]("100,200,3") == "enz")
grid = [("a", 0.1, 0.1, 1), ("b", 0.5, 0.5, 1), ("c", 1.5, 0.5, 1)]
check("地形 抽稀", sorted(p[0] for p in ns["thin_grid"](grid, 1.0)) == ["b", "c"])
many = [("p%d" % i, i, i, 10.0 + 0.1 * (i % 3)) for i in range(20)] + [("bad", 50, 50, 99.0)]
check("地形 高程离群", ns["z_outliers"](many) == ["bad"], ns["z_outliers"](many))
check("地形 范围", ns["bounds"](grid) == (0.1, 1.5, 0.1, 0.5, 1, 1))

# ---- 第三批 ----
ns = load("text-replace")
r = ns["replace_text"]
check("text 不区分大小写", r("Project ABC abc", "abc", "XYZ") == ("Project XYZ XYZ", 2))
check("text 区分大小写", r("abc ABC", "abc", "x", case=True) == ("x ABC", 1))
check("text 整段", r("1F", "1f", "一层", whole=True) == ("一层", 1) and r("1F 2F", "1F", "x", whole=True)[1] == 0)
check("text 特殊字符按字面", r("a.b+c", ".b+", "-") == ("a-c", 1))
check("text 替换文本里的反斜杠不转义", r("a", "a", "\\1") == ("\\1", 1))

ns = load("filter-copy")
check("filter 覆盖", ns["plan_copy"]([1, 2, 3], {2}, True) == ([1, 3], [2], []))
check("filter 跳过", ns["plan_copy"]([1, 2, 3], {2}, False) == ([1, 3], [], [2]))

ns = load("vt-transfer")
check("vt 不占用原名", ns["free_name"]("A", {"B"}) == "A")
check("vt 依次加后缀", ns["free_name"]("A", {"A", "A_旧"}) == "A_旧2")

ns = load("unhide-all")
check("unhide 统计", ns["count_by"]([(1, "墙"), (2, "门"), (3, "墙")]) == [("墙", 2), ("门", 1)])

ns = load("pipe-slope")
dz, run, s = ns["slope_of"]((0, 0, 0), (3, 4, -0.05))
check("slope 计算", abs(run - 5) < 1e-9 and abs(s - 0.01) < 1e-9)
check("slope 立管", ns["slope_of"]((0, 0, 0), (0, 0, 3))[2] is None)
c = ns["classify"]
check("slope 分类", c(0.003, 0.5, 0) == "偏小" and c(0.005, 0.5, 0) == "" and c(0.06, 0.5, 5) == "偏大" and c(None, 0.5, 0) == "立管")
check("slope 格式", ns["fmt_slope"](0.01).startswith("1.00% / 10.0‰"))

ns = load("cost-estimate")
u = ns["unit_for"]
check("cost 单位", u("墙") == "m2" and u("管道") == "m" and u("门") == "个" and u("结构柱", True) == "m3" and u("结构柱") == "个")
pr = ns["price_index"]([["类别", "族类型", "单位", "工程量", "单价"], ["墙", "W200", "m2", "10", "1,200"], ["门", "M1", "个", "2", ""]])
check("cost 读单价", pr == {("墙", "W200", "m2"): 1200.0}, pr)
rows, tot, miss = ns["estimate"]({("墙", "W200", "m2"): 10.0, ("门", "M1", "个"): 2.0}, pr)
check("cost 合计", abs(tot - 12000) < 1e-6 and miss == [("门", "M1", "个")] and rows[1][4] is None, (rows, tot, miss))

# ---- 第四批 ----
ns = load("level-change")
check("level 偏移换算", abs(ns["new_offset"](0.0, 10.0, 13.0) - (-3.0)) < 1e-9)
pp = ns["pick_pairs"]
check("level 墙", pp({"WALL_BASE_CONSTRAINT", "WALL_BASE_OFFSET", "LEVEL_PARAM"}, False) == [("WALL_BASE_CONSTRAINT", "WALL_BASE_OFFSET")])
col = {"FAMILY_BASE_LEVEL_PARAM", "FAMILY_BASE_LEVEL_OFFSET_PARAM", "FAMILY_TOP_LEVEL_PARAM", "FAMILY_TOP_LEVEL_OFFSET_PARAM"}
check("level 柱只换底", pp(col, False) == [("FAMILY_BASE_LEVEL_PARAM", "FAMILY_BASE_LEVEL_OFFSET_PARAM")])
check("level 柱底顶都换", len(pp(col, True)) == 2)
check("level 族实例用第二种偏移", pp({"FAMILY_LEVEL_PARAM", "INSTANCE_FREE_HOST_OFFSET_PARAM"}, False) == [("FAMILY_LEVEL_PARAM", "INSTANCE_FREE_HOST_OFFSET_PARAM")])
check("level 缺偏移参数不改", pp({"LEVEL_PARAM"}, False) == [])

ns = load("where-visible")
rows = ns["group_rows"]([("平面1", 1), ("剖面A", 2), ("三维", 3)], {1: ("A-102", "二层平面"), 2: ("A-101", "剖面")})
check("where 按图号排序，未上图在后", [r[0] for r in rows] == ["A-101", "A-102", ""] and rows[2][2] == "三维", rows)

ns = load("section-box-fit")
lo, hi = ns["fit_box"]([((0, 0, 0), (2, 2, 2)), ((5, 1, 1), (6, 3, 1))], 1.0)
check("sbox 合并外扩", lo == (-1, -1, -1) and hi == (7, 4, 3), (lo, hi))
lo, hi = ns["fit_box"]([((0, 0, 0), (0, 0, 0))], 0.0, 2.0)
check("sbox 最小尺寸", lo == (-1, -1, -1) and hi == (1, 1, 1), (lo, hi))

ns = load("crop-copy")
check("crop-copy 方向比较", ns["same_direction"]((0, 0, 1), (0, 0, 1.0000000001)) and not ns["same_direction"]((0, 0, 1), (0, 0, -1)))

ns = load("filter-audit")
use, unused = ns["usage_table"]({1: "乙", 2: "甲", 3: "丙"}, [("平面", False, [1]), ("机电样板", True, [1, 9])])
check("faudit 使用情况", use[1] == ["平面", "[样板] 机电样板"] and unused == [3, 2], (use, unused))


# ---- 第五批 ----
ns = load("room-mass")
check("rmass 面积", ns["polygon_area"]([(0, 0), (2, 0), (2, 1), (0, 1)]) == 2.0)
check("rmass 外轮廓", ns["outer_loop_index"]([1.0, -5.0, 2.0]) == 1)
pal = {"map": {}, "colors": [(1, 1, 1), (2, 2, 2)]}
check("rmass 同名同色", ns["color_for"]("办公", pal) == ns["color_for"]("办公", pal) and ns["color_for"]("会议", pal) == (2, 2, 2))

ns = load("lpd-calc")
rules, d = ns["parse_limits"]("办公=8, 走廊=3.5；默认=9")
check("lpd 解析", rules == {"办公": 8.0, "走廊": 3.5} and d == 9.0, (rules, d))
check("lpd 统一限值", ns["parse_limits"]("7") == ({}, 7.0))
check("lpd 最长关键字", ns["limit_for"]("开放办公区", {"办公": 8, "开放办公": 9}, None) == 9 and ns["limit_for"]("楼梯", {"办公": 8}, 9) == 9)
check("lpd 计算", ns["lpd"](160, 20) == 8 and ns["lpd"](10, 0) is None)

ns = load("workset-check")
check("ws 猜默认", ns["guess_workset"](["建筑", "共享标高和轴网"], ["轴网"]) == "共享标高和轴网")
iss = ns["find_issues"]([(1, "cad", "建筑"), (2, "cad", "链接"), (3, "model", "链接"), (4, "datum", "建筑")],
                        {"cad": "链接", "datum": None}, {"链接"})
check("ws 问题", iss == [(1, "cad", "建筑", "链接", True), (3, "model", "链接", None, False)], iss)

ns = load("space-from-rooms")
check("space 标高匹配", ns["match_level"](10.0, [("a", 0.0), ("b", 10.005)]) == "b" and ns["match_level"](5.0, [("a", 0.0)]) is None)
check("space 参数映射", ns["parse_map"]("部门>部门，面积 > 备注, 坏") == [("部门", "部门"), ("面积", "备注")])

ns = load("door-swing")
sw = ns["swing"]
check("door 翻转", sw(False, False) == "left" and sw(True, False) == "right" and sw(True, True) == "left" and sw(False, False, False) == "right")


# ---- 第六批 ----
ns = load("datum-tidy")
check("datum 换端", ns["flip_bubbles"](True, False) == (False, True) and ns["flip_bubbles"](True, True) == (True, True))

ns = load("graphics-reset")
te, tc, lines = ns["summarize"]({"平面1": (3, 1), "平面2": (0, 0)})
check("greset 统计", te == 3 and tc == 1 and lines == ["平面1：构件 3，类别 1"], lines)

ns = load("filter-by-value")
check("fbv 命名去非法字符", ns["filter_name"]("管道_", "系统", "给水[1]:A") == "管道_系统=给水_1__A")
check("fbv 空值", ns["filter_name"]("", "p", "") == "p=（空）")
check("fbv 长度", len(ns["filter_name"]("", "p", "x" * 200)) == 100)
check("fbv 颜色循环", ns["color_i"](0) == ns["color_i"](12))

ns = load("match-elevation")
td = ns["target_dz"]
check("melev 中心", td("中心", 10, 1, 8, 0.5) == 2)
check("melev 顶平", td("顶", 10, 1, 8, 0.5) == 2.5)
check("melev 底平", td("底", 10, 1, 8, 0.5) == 1.5)
check("melev 水平判断", ns["is_level"](1.0, 1.001) and not ns["is_level"](1.0, 1.1))

ns = load("views-by-workset")
check("vbw 命名", ns["view_name"]("工作集-", "A:B") == "工作集-A_B")

ns = load("highlight-sel")
check("hl 拆分", ns["split_ids"]([3, 1, 2], [2]) == ([2], [1, 3]))
check("hl 状态往返", ns["loads_state"](ns["dumps_state"](55, [1, -2, 3])) == (55, [1, -2, 3]))
check("hl 坏状态", ns["loads_state"]("") == (None, []))


# ---- 第七批 ----
ns = load("sel-sum")
acc = {}
ns["add"](acc, "管道", 1, 2.0, 0, 0); ns["add"](acc, "管道", 1, 3.0, 0, 0); ns["add"](acc, "墙", 1, 5.0, 10.0, 2.0)
lines, tot = ns["report"](acc)
check("selsum 合计", tot == [3, 10.0, 10.0, 2.0] and lines[0] == "管道：2 个，长 5.00 m", (lines, tot))

ns = load("element-inspect")
md = ns["to_markdown"]([{"id": 1, "category": "墙", "type": "基本墙 : W200", "info": {"标高": "1F"},
                         "inst": [("注释", "a|b", False, "String")], "type_params": []}])
check("inspect md", "## 墙 · 基本墙 : W200（ID 1）" in md and "| 注释 | a\\|b |  | String |" in md, md)

# ---- 第八批 ----
ns = load("finish-base")
t = ns["touching"]
fin = ((0, 0.6), (10, 0.6)); base = ((2, 0), (8, 0))
check("finish 贴合", t(fin, base, 0.1, 0.5, 0.05))
check("finish 有缝不算", not t(((0, 1.0), (10, 1.0)), base, 0.1, 0.5, 0.05))
check("finish 不平行不算", not t(((0, 0.6), (0, 10)), base, 0.1, 0.5, 0.05))
check("finish 不重叠不算", not t(((20, 0.6), (30, 0.6)), base, 0.1, 0.5, 0.05))
check("finish 关键字", ns["is_finish"]("内墙-抹灰20", ["抹灰"]) and not ns["is_finish"]("砖墙200", ["抹灰"]))

ns = load("qty-fill")
r = ns["rule_for"]
check("qty 规则", r("管道") == "len" and r("管道隔热层") == "area" and r("机械设备") == "one" and r("墙", "体积") == "vol" and r("楼板") == "area")
v = ns["value_for"]
check("qty 数值", v("len", 10, 0, 0) == 3.048 and v("one", 0, 0, 0) == 1.0 and v("area", 0, 10.7639104, 0) == 1.0)

ns = load("fill-blank")
check("blank 判断", ns["needs"]("  ", "fill", "—") and not ns["needs"]("x", "fill", "—") and ns["needs"]("—", "clear", "—") and ns["needs"](None, "fill", "—"))

# 模型清理瘦身：警告分类、标记改名、偏离轴、线段包含
ns = load("model-cleanup")
c = ns["classify"]
check("cleanup 分类", c("高亮显示的图元已连接，但不相交。") == "unjoin" and c("Highlighted elements are joined but do not intersect.") == "unjoin"
      and c("线稍微偏离轴，可能导致不准确。") == "offaxis" and c("Elements have duplicate \"Mark\" values.") == "mark"
      and c("Elements have duplicate \"Type Mark\" values.") == "other" and c("Highlighted lines overlap. One of them may be ignored when Revit finds room boundaries.") == "lines"
      and c("Multiple Rooms are in the same enclosed region. The correct area and perimeter will be assigned to one Room and the others will display \"Redundant Room.\"") == "room_multi"
      and c("Room is not in a properly enclosed region") == "room_open" and c("Room Tag is outside of its Room. Enable Leader or move Room Tag within its Room.") == "tag_out"
      and c("随便什么") == "other" and c("", True) == "dup")
used = {"A1", "A1-2"}
check("cleanup 标记后缀", ns["next_mark"]("A1", used) == "A1-3" and ns["next_mark"]("A1", used) == "A1-4")
import math
sa = ns["snap_angle"]
check("cleanup 偏离轴", abs(sa(1, math.tan(math.radians(0.5))) - math.radians(0.5)) < 1e-9 and sa(1, 0) == 0.0 and sa(1, 1) == 0.0
      and abs(sa(math.tan(math.radians(-0.3)), 1) - math.radians(0.3)) < 1e-9)
ct = ns["contained"]
check("cleanup 线包含", ct((0, 0), (10, 0), (2, 0), (5, 0)) and not ct((0, 0), (10, 0), (2, 0.1), (5, 0)) and not ct((0, 0), (10, 0), (8, 0), (12, 0)))
check("cleanup 删较新", ns["newest_to_delete"]([5, 3, 9]) == 9 and ns["newest_to_delete"]([5]) is None)
tries = []
def _attempt(batch):
    tries.append(list(batch))
    return "删不掉" if 6 in batch else None
bad = ns["bisect_run"](list(range(10)), _attempt)
ok = sorted(x for b in tries if 6 not in b for x in b)
check("cleanup 对半定位", bad == [(6, "删不掉")] and ok == [0, 1, 2, 3, 4, 5, 7, 8, 9] and ns["bisect_run"]([], _attempt) == [], (bad, ok))
check("cleanup 原因首行", ns["short_reason"]("甲\n  at X") == "甲" and len(ns["short_reason"]("x" * 200)) == 79)
fl = ns["failure_lines"]([("a%d" % i, "原因1") for i in range(10)] + [("b", "原因2")], 8)
check("cleanup 失败清单", len(fl) == 2 and "等 10 项" in fl[0] and fl[1] == "· 另有 1 项", fl)

# 打印：纸张识别与匹配（_shared/print_core.py 的纯函数部分）
_pc = (SRC / "_shared" / "print_core.py").read_text(encoding="utf-8").split("# ------------------------------------------------------------------ Revit 部分")[0]
ns = {}
exec(compile(_pc, "print_core", "exec"), ns)
d = ns["pc_paper_dims"]
check("print 纸张名", d("ISO A1") == (594.0, 841.0) and d("A0 (841 x 1189 mm)") == (841.0, 1189.0) and d("A3") == (297.0, 420.0)
      and abs(d("11x17")[1] - 431.8) < 0.01 and d("Letter") is None and d("A2加长 420x743") == (420.0, 743.0))
m = ns["pc_match_paper"]
names = ["A4", "A3", "ISO A2", "ISO A1", "A0 (841 x 1189 mm)", "Letter"]
check("print 配纸", m(841, 594, names) == ("ISO A1", True) and m(420, 297, names) == ("A3", True) and m(1051, 594, names) == ("A0 (841 x 1189 mm)", False)
      and m(2000, 1000, names) == ("A0 (841 x 1189 mm)", False))
check("print PDF 打印机", ns["pc_pick_pdf_printer"](["HP LaserJet", "Adobe PDF", "Microsoft Print to PDF"]) == "Microsoft Print to PDF"
      and ns["pc_pick_pdf_printer"](["HP"]) is None)
check("print 文件名", ns["pc_safe_name"]("A-01:平面/图") == "A-01_平面_图")

# 风口贴吊顶：选吊顶
ns = load("diffuser-ceiling")
cc = ns["choose_ceiling"]
C = [("a", 0, 0, 10, 10, 9.0), ("b", 0, 0, 10, 10, 12.0), ("c", 20, 0, 30, 10, 9.0)]
k, z, note = cc((5, 5, 8.0), C, 10)
check("ceiling 取最近", k == "a" and z == 9.0 and "重叠" in note)
k, z, note = cc((25, 5, 8.0), C, 10)
check("ceiling 单个", k == "c" and note == "")
k, z, note = cc((15, 5, 8.0), C, 10)
check("ceiling 找不到", k is None and "找不到" in note)
k, z, note = cc((5, 5, 8.0), C, 2)
check("ceiling 高差限制", k == "a" and note == "")
check("ceiling 外包框", ns["box_xy"]([(1, 5), (-2, 3), (4, -1)]) == (-2, -1, 4, 5))

# 门两侧房间写入
ns = load("door-rooms")
rt = ns["room_text"]
check("door 编号名称", rt("101", "办公室", "both", "室外") == "101 办公室" and rt("101", "办公室", "number", "室外") == "101"
      and rt("101", "办公室", "name", "室外") == "办公室")
check("door 空房间", rt(None, None, "both", "室外") == "室外" and rt("", "走廊", "number", "室外") == "走廊")
check("door 合写", ns["pair_text"]("101 办公室", "室外", " → ") == "101 办公室 → 室外")

# 范围框使用情况
ns = load("scope-box-audit")
t = ns["tally"]({1: "A区", 2: "B区", 3: "C区"}, [(1, "view", "一层平面"), (1, "datum", "轴网 1"), (2, "view", "二层平面"), (9, "view", "X")])
check("scope 统计", t[1]["views"] == ["一层平面"] and t[1]["datums"] == ["轴网 1"] and t[3]["views"] == [] and 9 not in t)
check("scope 未用", ns["unused"](t) == [3])
check("scope 行", "没有用到" in ns["line"](t[3]) and "1 个视图" in ns["line"](t[2]))
# 管线自动连接：连接方式判断、多根配对
ns = load("pipe-connect")
pj = ns["plan_job"]
j = pj((0, 0, 0), (10, 0, 0), (12, 2, 0), (12, 10, 0), end_tol=3)
check("connect 弯头", j["kind"] == "elbow" and j["ea"] == "end" and j["eb"] == "start" and j["p"] == (12.0, 0.0, 0.0), j)
j = pj((0, 0, 0), (10, 0, 0), (5, 1, 0), (5, 8, 0), end_tol=0.5)
check("connect 三通", j["kind"] == "tee" and j["branch"] == "b" and j["eb"] == "start", j)
check("connect 直通", pj((0, 0, 0), (10, 0, 0), (11, 0, 0), (20, 0, 0))["kind"] == "union")
j = pj((0, 0, 0), (10, 0, 0), (10.5, -5, 3), (10.5, 5, 3), end_tol=1)
check("connect 翻弯立管", j["kind"] == "riser" and j["ea"] == "end" and j["eb"] is None and j["pb"] == (10.5, 0.0, 3.0), j)
check("connect 平行错开", pj((0, 0, 0), (10, 0, 0), (11, 1, 0), (20, 1, 0))["kind"] == "bridge")
check("connect 十字不处理", pj((0, 0, 0), (10, 0, 0), (5, -5, 0), (5, 5, 0), end_tol=1)["kind"] == "cross")
items = [(1, (0, 0, 0), (10, 0, 0), True, True), (2, (11, 0, 0), (20, 0, 0), True, True), (3, (25, 0, 0), (30, 0, 0), True, True)]
check("connect 配对", ns["pair_up"](items, 3) == [(1, 2)] and len(ns["pair_up"](items, 6)) == 2)

# 管件选择设置：规则组匹配、按族名自动挑
ns = load("fitting-prefs")
f = ns["fits_group"]
check("fittings 组匹配", f("Transitions", "Transition", "矩形变径管") and not f("Transitions", "Transition", "天圆地方")
      and f("TransitionsRectangularToRound", "Transition", "天圆地方") and not f("Elbows", "Tee", "三通") and f("Elbows", "", "矩形弯头")
      and f("Junctions", "TapAdjustable", "矩形接头"))
a = ns["auto_pick"]
check("fittings 自动挑", a("Elbows", [("矩形弯头 - 弧形 : 标准", "矩形弯头 - 弧形"), ("Elbow - Mitered : x", "Elbow - Mitered")]) == "矩形弯头 - 弧形 : 标准"
      and a("Unions", [("x", "foo")]) == "x" and a("Unions", [("x", "foo"), ("y", "bar")]) is None)
check("fittings 水管规则组", len(ns["groups_for"]("pipe")) == 6 and len(ns["groups_for"]("duct")) == 9)

ns = load("rule-report")
rules, errs = ns["rr_parse_rules"](ns["RR_SAMPLE"])
check("细则 示例表全部能解析", len(rules) == len(ns["RR_SAMPLE"]) - 1 and not errs)
bad = [["说明行"], ["编号", "检查项", "检查类型", "对象", "参数", "条件", "值", "级别"],
       ["1", "x", "命名", "族", "", "正则", "([", "违规"], ["2", "y", "瞎写", "族", "", "", "", ""],
       ["3", "z", "参数", "门", "防火等级", "≥", "1.5", "提示"], ["4", "空图纸", "模图一致", "", "", "", "", ""],
       ["", "", "", "", "", "", "", ""]]
r2, e2 = ns["rr_parse_rules"](bad)
check("细则 表头不在第一行/坏行报错", len(r2) == 2 and len(e2) == 2 and r2[0]["cond"] == "大于等于" and r2[0]["level"] == "hint"
      and r2[1]["draw"] == "sheet_empty")
ev = ns["rr_eval"]
check("细则 条件判定", ev("非空", "", "a") and not ev("非空", "", "?") and ev("等于", "150", "150 mm") and not ev("等于", "150", "160")
      and ev("包含", "污水/雨水", "W-污水") and ev("不匹配", "副本", "门") and not ev("正则", "^[A-Z]", "1A")
      and ev("大于等于", "0.3%", "0.5%") and ev("介于", "2~3", "2.5") and ev("属于", "甲/乙", "乙") and ev("小于", "1", "abc") is None)
check("细则 手写数值", ns["rr_text_numbers"]("排水管 DN150 i=0.005，管底 -1.250") == ["DN150", "i=0.005", "-1.250"])
check("细则 CSV", ns["rr_read_csv_text"]("检查类型,对象\n命名,族\n")[1] == ["命名", "族"])

ns = load("assembly-auto")
check("部件 连通分组", ns["group_connected"](5, [(0, 1), (3, 4), (1, 0)]) == [[0, 1], [2], [3, 4]])
check("部件 按值分组", ns["group_by_value"](["A", None, "A", " B "]) == [("A", [0, 2]), ("（空）", [1]), ("B", [3])])
t, c = ns["dim_sets"]([(0.0, "a"), (0.001, "a2"), (1.0, "b"), (2.0, "c")], 0.01)
check("部件 尺寸去重", [x[1] for x in t] == ["a", "c"] and [x[1] for x in c] == ["a", "b", "c"]
      and ns["dim_sets"]([(1.0, "x")], 0.01) == ([], []))
pos, over = ns["layout_rows"]([(4, 2), (4, 3), (4, 1)], 9, 10, 1)
check("部件 视口排版", pos == [(2.0, 1.0), (7.0, 1.5), (2.0, 4.5)] and not over and ns["layout_rows"]([(20, 2)], 9, 10, 1)[1])
check("部件 命名去重", ns["unique_names"]("P-", ["A", "", "A"], ["P-A"]) == ["P-A-2", "P-02", "P-A-3"])

ns = load("mep-arrange")
check("管综 线段求交", ns["seg_cross"]((0, 0), (10, 0), (5, -1), (5, 1)) == (0.5, 0.5) and ns["seg_cross"]((0, 0), (1, 0), (0, 1), (1, 1)) is None
      and ns["seg_cross"]((0, 0), (1, 0), (2, -1), (2, 1)) is None)
c = ns["classify"]
check("管综 分组", c("CableTray") == "tray" and c("Duct") == "duct" and c("Pipe", "W-1 污水") == "gravity" and c("Pipe", "J 给水") == "press")
items = [{"id": 1, "group": "press", "x": 500, "w": 100, "h": 100, "z": 3000},
         {"id": 2, "group": "duct", "x": 500, "w": 800, "h": 400, "z": 2500},
         {"id": 3, "group": "tray", "x": 1500, "w": 300, "h": 100, "z": 2000},
         {"id": 4, "group": "gravity", "x": 1500, "w": 160, "h": 160, "z": 2600}]
r = ns["arrange"](items, 3300, 2400, 100, strict=True)
check("管综 严格分层", r[3]["top"] == 3300 and r[2]["top"] == 3100 and r[1]["top"] == 2600 and r[4]["delta"] == 0 and all(v["ok"] for v in r.values()))
r2 = ns["arrange"](items, 3300, 2400, 100, strict=False)
check("管综 能上就上+绕开重力管", r2[2]["top"] == 3300 and r2[1]["top"] == 2800 and r2[3]["top"] == 3300)
r3 = ns["arrange"](items, 3300, 2900, 100, strict=True)
check("管综 净空不足", not r3[1]["ok"] and not r3[2]["ok"] and r3[3]["ok"] and not r3[4]["ok"])

ns = load("well-round")
check("圆井 方向去重", ns["merge_dirs"]([0, 185, 92, 5], 10, axis=True) == [0.0, 92.0] and ns["merge_dirs"]([0, 185, 92], 10) == [0.0, 185.0, 92.0])
cs = ns["classify_shape"]
check("圆井 认井形", cs(0.5, [], 0.55, 0.55) == "round" and cs(0, [0, 90, 180, 270], 1, 1) == "rect"
      and cs(0, [0, 60, 120, 180, 240, 300], 1, 1) == "poly" and cs(0.1, [0, 90, 180, 270], 1, 1) == "rect")
fs = [(0, 1, 0, 1, 0, 2), (180, -1, 0, -1, 0, 2), (0, 1, 0, 0.8, 0, 1.6), (90, 0, 1, 0, 1, 2)]
vs = [(1, 1), (-1, -1), (1, -1), (-1, 1)]
check("圆井 外边", [f[0] for f in ns["outer_edges"](fs, vs)] == [0, 90, 180])
az = ns["azimuth_text"]
check("圆井 方位", az(0) == "正东" and az(30) == "东偏北 30°" and az(60) == "北偏东 30°" and az(225) == "西偏南 45°" and az(-90) == "正南")
check("圆井 进出水", ns["flow_of"](1.0, 1.2) == "进水" and ns["flow_of"](1.0, 0.8) == "出水")
check("圆井 图号", ns["next_sheet_no"]("AG-", ["AG-001", "AG-002"]) == "AG-003")
check("圆井 管道表", "P1" in ns["pipe_table"]([("正东", 300, -2.35, "进水")]) and "没找到" in ns["pipe_table"]([]))

ns = load("gim-family")
check("GIM 找数据包", ns["find_payload"](b"GIMPKGS" + b"\0" * 100 + b"7z\xbc\xaf\x27\x1c...") == ("7z", 107)
      and ns["find_payload"](b"GIMPKGT..PK\x03\x04") == ("zip", 9) and ns["find_payload"](b"xx")[0] is None)
T = "1,0,0,0,0,1,0,0,0,0,1,0,%d,0,0,1"
files = {
    "CBM/project.cbm": "SUBSYSTEM=s1.cbm",
    "CBM/s1.cbm": "ENTITYNAME=F4System\nSYSTEMNAME1=主变\nTRANSFORMMATRIX=" + (T % 1000) + "\nOBJECTMODELPOINTER=d1.dev\nSUBSYSTEMS.NUM=0",
    "DEV/d1.dev": "DEVICENAME=主变压器\nSOLIDMODELS.NUM=1\nSOLIDMODEL0=p1.phm\nTRANSFORMMATRIX0=" + (T % 10) + "\nSUBDEVICES.NUM=1\nSUBDEVICE0=d2.dev\nTRANSFORMMATRIX0=" + (T % 20),
    "DEV/d2.dev": "SOLIDMODELS.NUM=1\nSOLIDMODEL0=m2.mod",
    "PHM/p1.phm": "SOLIDMODELS.NUM=2\nSOLIDMODEL0=m1.mod\nTRANSFORMMATRIX0=" + (T % 1) + "\nCOLOR0=255,0,0\nSOLIDMODEL1=/",
    "MOD/m1.mod": "x", "MOD/M2.MOD": "x",
}
ix = ns["Index"]([(k, k) for k in files])
g = ns["Graph"](ix, lambda p: files[p])
devs = g.devices()
check("GIM 设备放置", len(devs) == 1 and devs[0]["dev"] == "d1.dev" and devs[0]["label"] == "主变" and devs[0]["matrix"][12] == 1000)
lv = g.leaves("d1.dev")
check("GIM 矩阵累乘", sorted((p, m[12], c) for p, m, c in lv) == [("MOD/M2.MOD", 20.0, ""), ("MOD/m1.mod", 11.0, "255,0,0")] and not g.missing)
check("GIM 设备名", g.dev_name("d1.dev") == "主变压器" and g.dev_name("d2.dev") == "d2")
xml = """<Device><Entities>
<Entity ID="1" Visible="true"><TransformMatrix Value="1,0,0,0,0,1,0,0,0,0,1,0,5,6,7,1"/><Color R="10" G="20" B="30" A="255"/><Cuboid L="100" W="50" H="20"/></Entity>
<Entity ID="2" Visible="false"><Cylinder R="10" H="30"/></Entity>
<Entity ID="3"><Boolean Type="Difference" Entity1="1" Entity2="2"/></Entity>
<Entity ID="4"><StretchedBody Array="0,0,0;10,0,0;10,10,0;0,0,0" Normal="0,0,2" L="5"/></Entity>
<Entity ID="5"><Insulator N="3"/></Entity>
</Entities></Device>"""
ents, unk = ns["parse_mod_xml"](xml)
check("GIM MOD 解析", len(ents) == 5 and ents[0]["spec"] == {"kind": "box", "l": 100.0, "w": 50.0, "h": 20.0} and ents[0]["matrix"][12] == 5
      and ents[0]["color"] == (10, 20, 30) and not ents[1]["visible"] and ents[2]["bool"] == ("difference", "1", "2")
      and ents[3]["spec"]["dir"] == (0, 0, 1.0) and len(ents[3]["spec"]["pts"]) == 3 and unk == {"Insulator"})
import struct as _st
stl = b"h" * 80 + _st.pack("<I", 1) + _st.pack("<12f", 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0) + b"\0\0"
check("GIM STL", ns["parse_stl"](stl) == [((0, 0, 0), (1, 0, 0), (0, 1, 0))]
      and len(ns["parse_stl"](b"solid a\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\nendsolid")) == 1)
check("GIM 颜色/文件名", ns["parse_color"]("255,0,0") == (255, 0, 0) and ns["parse_color"]("#00FF00") == (0, 255, 0)
      and ns["parse_color"]("0.5,0.5,0.5") == (128, 128, 128) and ns["safe_file"]("a/b:c") == "a_b_c")
check("GIM 矩阵乘", ns["mat_point"](ns["mat_mul"](ns["parse_matrix"](T % 3), ns["parse_matrix"](T % 4)), (1, 0, 0)) == (8, 0, 0))

# 回路负荷名称生成
ns = load("circuit-name")
check("circuit 模板", ns["render"]("{房间编号}_{标记}", {"房间编号": "101", "标记": "插座3"}) == "101_插座3")
check("circuit 空值", ns["render"]("{房间编号}_{标记}_{备注}", {"房间编号": "", "标记": "插座3"}) == "插座3"
      and ns["render"]("{a}_{b}_{c}", {"a": "1", "c": "3"}) == "1_3")
check("circuit 合并", ns["merge"](["101", "102", "101", "", None]) == "101/102" and ns["tokens"]("{a}-{b c}") == ["a", "b c"])

# 明细表表头批量改
ns = load("schedule-headers")
mp = ns["parse_map"]("\ufeffLength=长度\n# 注释\nArea,面积\nCount\t数量\n\n类型，型号")
check("headers 对照表", mp == {"Length": "长度", "Area": "面积", "Count": "数量", "类型": "型号"}, mp)
nh = ns["new_heading"]
check("headers 规则", nh("Length", "长度", "map", mp) == "长度" and nh("长度", "长度", "reset", None) is None
      and nh("管道 Length", "x", "replace", [("Length", "长度"), ("管道 ", "管")]) == "管长度" and nh("宽", "x", "affix", ("", "(mm)")) == "宽(mm)"
      and nh("宽(mm)", "x", "affix", ("", "(mm)")) is None and nh("宽", "x", "map", mp) is None)

# CAD 导入链接清点
ns = load("cad-audit")
check("cad 行", ns["row"]("a.dwg", False, "一层", True) == "导入  a.dwg  ·  一层  · 已锁定" and "三维" in ns["row"]("b.dwg", True, "", False))
check("cad 线型", ns["is_imported_pattern"]("IMPORT-DASH") and ns["is_imported_pattern"]("import_x") and not ns["is_imported_pattern"]("划线"))
check("cad 统计", ns["summary"]([True, False, False]) == (2, 1))



# 道路生成：2026-12-21 起换成 C# 社区版（plugins/road-builder），Python 版测试已移除

# 视图样板使用情况
ns = load("vt-usage")
t = ns["tally"]({1: "平面样板", 2: "立面样板", 3: "旧样板"}, [(1, "一层", False), (2, "楼层平面", True), (7, "x", False)])
check("vt 统计", t[1]["views"] == ["一层"] and t[2]["defaults"] == ["楼层平面"] and 7 not in t)
check("vt 未用", ns["unused"](t) == [3] and "没有用到" in ns["line"](t[3]) and "默认" in ns["line"](t[2]))

# 房间清单批量创建
ns = load("room-batch")
rows, bad = ns["parse_rooms"]("\ufeff编号,名称,部门\n101,办公室,行政\n102\t会议室\n103，茶水间\n101,重复\n# 注释\n\n104\n,无编号")
check("room 解析", rows == [("101", "办公室", "行政"), ("102", "会议室", ""), ("103", "茶水间", "")], rows)
check("room 坏行", [b[0] for b in bad] == [8, 9], bad)

# 空立面符号清理
ns = load("elev-marker-clean")
cl = ns["classify"]
check("elev 分类", cl(0, 4) == "empty" and cl(2, 4) == "partial" and cl(4, 4) == "full" and cl(1, 1) == "full")
check("elev 报告", ns["report"](["empty", "full", "partial", "empty"]) == "共 4 个立面符号：空的 2 个，部分立面 1 个，完整 1 个。")

# 尺寸文字复制
ns = load("dim-text-copy")
v = ns["pick_values"]({"Prefix": "EQ", "Suffix": None, "Above": "净", "Below": "", "ValueOverride": "x"}, ["前缀", "后缀", "上方文字"])
check("dimtext 取值", v == {"Prefix": "EQ", "Suffix": "", "Above": "净"}, v)
check("dimtext 描述", ns["describe"](v) == "前缀「EQ」，后缀（清空），上方文字「净」", ns["describe"](v))

# 按构件画云线
ns = load("rev-cloud-elements")
r1 = ns["rect"]([(0, 0), (2, 1), (1, 3)], 0.5)
check("cloud 外扩", r1 == (-0.5, -0.5, 2.5, 3.5))
check("cloud 合并", ns["union"]([r1, (3, -2, 4, 0)]) == (-0.5, -2, 4, 3.5))
check("cloud 角点", ns["corners"]((0, 0, 2, 1)) == [(0, 0), (2, 0), (2, 1), (0, 1)])

# 图形替换格式刷
ns = load("graphics-match")
check("match 目标", ns["targets"](5, [3, 5, 4, 3]) == [3, 4] and ns["targets"](5, [5]) == [])

# 项目族一键上传
ns = load("zu-cloud")
check("famup 备份跳过", ns["is_family_file"]("门.rfa") and not ns["is_family_file"]("门.0003.rfa") and not ns["is_family_file"]("x.rvt"))
check("famup 文件名", ns["fam_filename"]('a/b:c*?.') == "a_b_c__")
check("famup 汇总", ns["summary_text"](2, 1, ["x（HTTP 500）"]).startswith("新上传 2 个，族库里已有（跳过）1 个，失败 1 个。"))

# 云族库搜索载入
ns = load("zu-cloud")
lab = ns["item_label"]({"id": 12, "name": "感烟探测器", "discipline": "电气", "revit_category": "照明设备", "revit_version": 2020, "type_count": 2})
check("zu 列表行", lab == "电气 ｜ 感烟探测器（照明设备 · 2020 版 · 2 个类型） #12", lab)
check("zu 反查 id", ns["label_id"](lab) == 12 and ns["label_id"]("x") is None)

# SU/犀牛转族
ns = load("zu-cloud")
m = ns["parse_obj"]("mtllib a.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nusemtl 红\nf 1/1/1 2/2/2 3/3/3 4/4/4\nusemtl 空\nf -1 -2 -3\n")
check("m2f OBJ 四边形拆三角", m["groups"]["红"] == [(0, 1, 2), (0, 2, 3)], m)
check("m2f OBJ 负索引", m["groups"]["空"] == [(3, 2, 1)] and m["mtllib"] == ["a.mtl"])
mt = ns["parse_mtl"]("newmtl 红\nKd 1 0 0\nd 0.5\n")
check("m2f MTL", mt["红"]["rgb"] == (255, 0, 0) and abs(mt["红"]["alpha"] - 0.5) < 1e-9, mt)
import struct as _st
stl = b"\0" * 80 + _st.pack("<I", 1) + _st.pack("<12fH", 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0)
tris = ns["parse_stl"](stl)
check("m2f STL 二进制", tris == [((0, 0, 0), (1, 0, 0), (0, 1, 0))], tris)
check("m2f STL 文字", len(ns["parse_stl"](b"solid a\nfacet normal 0 0 1\nouter loop\nvertex 0 0 0\nvertex 1 0 0\nvertex 0 1 0\nendloop\nendfacet\n")) == 1)
check("m2f 猜单位", ns["guess_unit"]([(0, 0, 0), (2, 1, 0.8)]) == "m" and ns["guess_unit"]([(0, 0, 0), (2000, 0, 0)]) == "mm")
tv = ns["transform_verts"]([(0, 0, 0), (2, 1, 3)], 1000.0, True, True)
check("m2f Y 朝上转 Z 朝上并落到原点", tv == [(-1000.0, 1500.0, 0.0), (1000.0, -1500.0, 1000.0)], tv)
vw, gw = ns["weld"]([(0, 0, 0), (1, 0, 0), (0, 1, 0), (1.004, 0, 0), (0, 1, 0)], {"a": [(0, 1, 2), (3, 4, 0), (1, 3, 2)]})
check("m2f 合并顶点", len(vw) == 3 and gw == {"a": [(0, 1, 2), (1, 2, 0)]}, (vw, gw))
comps = ns["split_components"]([(0, 1, 2), (2, 3, 4), (5, 6, 7)])
check("m2f 分块", [len(c) for c in comps] == [2, 1], comps)
check("m2f 参数名清洗", ns["clean_param_name"]("长度[mm]: a|b") == "长度_mm__ a_b")
cp = ns["clean_params"]({"_lenx_units": "INCHES", "宽": 600.0, "可见": True, "x": None, "lst": [1, 2]})
check("m2f 参数值", cp == {"宽": "600", "可见": "是", "x": "", "lst": "[1, 2]"}, cp)
items, info = ns["read_manifest"]('{"format":"thl-model-pack","unit":"mm","origin":"component","source":"sketchup","items":[{"name":"椅子","obj":"椅子.obj","params":{"材料":"木"},"types":[{"name":"A","params":{"高":"450 mm"}}]},{"name":"无文件"}]}')
check("m2f 导出包", len(items) == 1 and items[0]["types"][0]["params"] == {"高": "450 mm"} and info["origin"] == "component", (items, info))
try:
    ns["read_manifest"]('{"format":"x"}')
    check("m2f 导出包格式检查", False)
except ValueError:
    check("m2f 导出包格式检查", True)
used = set()
check("m2f 重名", [ns["unique_name"]("a", used), ns["unique_name"]("A", used)] == ["a", "A (2)"])
back = ns["parse_obj"](ns["obj_text"]([(0, 0, 0), (1, 0, 0), (0, 1, 0)], {"木": [(0, 1, 2)]}))
check("m2f OBJ 写回读", back["groups"] == {"木": [(0, 1, 2)]} and len(back["v"]) == 3, back)
check("m2f MTL 写", "Kd 1.0000 0.0000 0.0000" in ns["mtl_text"]({"红": (255, 0, 0, 1.0)}))

# SU/犀牛导出脚本嵌入插件的副本要和 exporters/ 一致
sys.path.insert(0, str(ROOT / "tools"))
import gen_model_exporters as _gme
check("m2f 导出脚本已同步（改了 exporters/ 要跑 tools/gen_model_exporters.py）",
      (SRC / "_shared" / "model_exporters.py").read_text(encoding="utf-8") == _gme.build())

# 房间室内立面一键生成
ns = load("int-elevs")
f = ns["facing"]
check("intelev 朝向", f(0, 1) == "北" and f(1, 0.2) == "东" and f(0, -1) == "南" and f(-1, 0) == "西")
taken = set(["101 办公室-北"])
check("intelev 重名", ns["unique_name"]("101 办公室-北", taken) == "101 办公室-北(2)" and ns["unique_name"]("101 办公室-北", taken) == "101 办公室-北(3)")
check("intelev 范围", ns["extent"]([(0, 0), (4, 3)], 1) == (-1, -1, 5, 4))

# 未使用线样式清理
ns = load("line-style-purge")
check("linestyle 未用", ns["unused_styles"]({5: "虚线-红", 6: "A", 7: "B"}, set([6])) == [(7, "B"), (5, "虚线-红")])

# 文字编号递增
ns = load("text-increment")
b = ns["bump"]
check("textinc 递增", b("A-09", 1) == "A-10" and b("3F", 1) == "4F" and b("1#", 2) == "3#" and b("第3层-005", 1) == "第3层-006")
check("textinc 边界", b("无数字", 1) is None and b("A1", -2) is None and b("10", -1) == "9" and b("010", -1) == "009")
check("textinc 改第一个", b("A-09-第3层", 1, True) == "A-10-第3层" and b("无", 1, True) is None)
check("textinc 顺序", ns["reading_order"]([(5, 0), (0, 10), (3, 10.1), (0, 0)], 0.5) == [1, 2, 3, 0])

# DWG 图层批量开关
ns = load("dwg-layers")
L = {1: ("墙", False), 2: ("轴线", True), 3: ("墙", False), 4: ("文字", False)}
check("dwg 隐藏", ns["plan"](L, set(["墙"]), "hide") == {1: True, 3: True})
check("dwg 显示", ns["plan"](L, set(["轴线"]), "show") == {2: False})
check("dwg 只显示", ns["plan"](L, set(["墙"]), "only") == {4: True})
check("dwg 标签", ns["label"]("墙", 2, True) == "墙（2 个文件）  · 已隐藏" and ns["label"]("文字", 1, False) == "文字")

# 所选构件半色调透明
ns = load("halftone-sel")
pp = ns["parse_percent"]
check("halftone 透明度", pp("50") == 50 and pp(" 30% ") == 30 and pp("150") == 100 and pp("-5") == 0 and pp("abc") is None and pp(None) is None)

# 房间放大平面批量建
ns = load("room-callouts")
check("callout 外扩", ns["callout_box"](0, 0, 10, 5, 1) == (-1, -1, 11, 6))
t = set(["A-放大平面"])
check("callout 重名", ns["unique_name"]("A-放大平面", t) == "A-放大平面(2)")

# 命令搜索
ns = load("cmd-search")
exec(compile((SRC / "_shared" / "pinyin_lite.py").read_text(encoding="utf-8"), "pinyin_lite", "exec"), ns)
its = [{"key": "revit:" + k, "kind": "revit", "name": v[0], "alias": v[1], "en": ns["split_camel"](k), "keys": "AL" if k == "Align" else ""}
       for k, v in ns["parse_names"](ns["NAMES"]).items()]
its.append({"key": "thl:road", "kind": "thl", "name": "道路生成", "alias": "", "en": "road-builder", "keys": ""})
for it in its:
    it["idx"] = ns["build_index"](it)
top = lambda q, h={}: ([x["name"] for x in ns["search"](its, q, h)] + [""])[0]
check("cmd 中文/拼音/首字母/快捷键/英文", [top(q) for q in ("对齐", "duiqi", "dq", "al", "align")] == ["对齐"] * 5, [top(q) for q in ("对齐", "duiqi", "dq", "al", "align")])
check("cmd 别名和词序", top("撤销") == "放弃" and top("导出cad") == "导出 DWG" and top("生成道路") == "道路生成" and top("kejianxing") == "可见性/图形")
h = ns["record_use"](ns["record_use"]({}, "revit:Align"), "thl:road")
check("cmd 最近使用", h == {"count": {"revit:Align": 1, "thl:road": 1}, "recent": ["thl:road", "revit:Align"]} and top("", h) == "道路生成", h)
check("cmd 槽位", ns["slot_of_ribbon_id"]("CustomCtrl_%CustomCtrl_%天河落%已装插件%THL_Slot05") == 5 and ns["slot_of_ribbon_id"]("ID_ALIGN") is None)
pn = ns["plugin_note"]
check("cmd 能否直接运行", [pn(True, True, False), pn(True, False, True)] == ["", ""] and "插件中心运行" in pn(True, False, False) and "停用" in pn(False, False, True) and "停用" in pn(False, True, True))
check("cmd 文字整理", ns["clean_text"]("对齐\r\n标注") == "对齐标注" and ns["clean_text"]("Trim\nEnd") == "Trim End")
# ---------------------------------------------------------------- 补齐「部分有」的方向（2026-12-22）
def raises(fn, *a):
    try:
        fn(*a)
    except ValueError as ex:
        return "%s" % ex
    return ""


# 链接批量载入管理
ns = load("link-batch")
pl = ns["plan_new"](["D:\\p\\结构.rvt", "D:\\p\\机电.rvt", "D:/q/机电.rvt", "D:\\p\\主.rvt", "D:\\p\\结构.0003.rvt", "D:\\p\\暖通.rvt"],
                    ["E:\\旧\\暖通.RVT"], "D:/p/主.rvt")
check("link 新链接计划", [a for _, a, _ in pl] == ["link", "link", "skip", "skip", "skip", "skip"], pl)
rp = ns["plan_repath"]([(0, "D:\\a\\x.rvt"), (1, "D:\\a\\y.rvt"), (2, "D:\\a\\z.rvt"), (3, "E:\\n\\w.rvt")],
                       ["E:\\n\\X.rvt", "E:\\n\\1\\y.rvt", "E:\\n\\2\\y.rvt", "E:/n/w.rvt"])
check("link 换路径", [r[2] for r in rp] == ["E:\\n\\X.rvt", "", "", ""] and "2 个" in rp[1][3] and "没变" in rp[3][3], rp)

# IFC 与三维格式批量导出：一个单位立方体的两个面 + 另一个构件
import json as _j, struct as _st
ns = load("model-export")
check("export 文件名", ns["out_names"]("A/1", ["三维:1", "三维?1", ""]) == ["A_1_三维_1", "A_1_三维_1(2)", "A_1"], ns["out_names"]("A/1", ["三维:1", "三维?1", ""]))
G = {(0, 0.5, 0.5, 0.5, 1.0): ([0, 0, 0, 1, 0, 0, 1, 1, 0, 0, 0, 0, 1, 1, 0, 0, 1, 0, 5, 0, 0, 6, 0, 0, 6, 1, 0], [0, 0, 1]),
     (1, 0.2, 0.4, 0.8, 0.35): ([0, 0, 1, 1, 0, 1, 1, 1, 1], [2])}
E = [[101, 0, "墙 : 200", "1F", "W1"], [102, 0, "墙 : 300", "1F", ""], [103, 1, "", "", ""]]
b = ns["glb_bytes"](G, ["墙", "窗"], E, True)
jl = _st.unpack("<I", b[12:16])[0]
g = _j.loads(b[20:20 + jl].decode("utf-8"))
check("export glb 头", b[:4] == b"glTF" and _st.unpack("<I", b[8:12])[0] == len(b) and jl % 4 == 0)
check("export glb 构件节点", len(g["nodes"]) == 4 and g["nodes"][1]["extras"]["id"] == 101 and g["nodes"][3]["name"] == "窗 103", g["nodes"])
check("export glb 透明", [m.get("alphaMode") for m in g["materials"]] == [None, "BLEND"] and g["accessors"][0]["count"] == 6 and g["accessors"][0]["max"] == [1, 1, 0])
g2b = ns["glb_bytes"](G, ["墙", "窗"], E, False)
check("export glb 按类别", len(_j.loads(g2b[20:20 + _st.unpack("<I", g2b[12:16])[0]].decode("utf-8"))["meshes"]) == 2)
s = ns["stl_bytes"](G, 1000.0)
check("export stl", len(s) == 84 + 50 * 4 and _st.unpack("<I", s[80:84])[0] == 4 and _st.unpack("<3f", s[84:96]) == (0, 0, 1))
o, m = ns["obj_text"](G, ["墙", "窗"], E, "a.mtl", 1.0, False)
check("export obj 顶点合并", o.count("\nv ") == 10 and o.count("\nf ") == 4 and "g 墙_102" in o and m.count("newmtl") == 2, o)

# 共享参数改名替换
ns = load("param-swap")
pp = ns["parse_pairs"]
check("swap 配对", pp(["井号 = 井编号", "井深->深度", "# 注", "不变 = 不变", "空 = "]) == [("井号", "井编号"), ("井深", "深度")])
check("swap 报错", "两次" in raises(pp, ["a = b", "a = c"]) and "同一个" in raises(pp, ["a = c", "b = c"]) and "不允许" in raises(pp, ["a = b:c"])
      and "既是" in raises(pp, ["a = b", "b = c"]) and "第 1 行" in raises(pp, ["只有一个"]))
check("swap 明细表", ns["field_plan"](["", "井号", "井深"], set([2]), [("井号", "X"), ("井深", "Y")]) == [(1, "井号", "X", True), (2, "井深", "Y", False)])

# 嵌套族参数批量关联
ns = load("nested-params")
r = ns["plan_links"]([(1, "宽", "len", True), (2, "宽", "len", False), (3, "高", "len", False), (4, "名", "txt", True), (5, "厚", "len", False), (6, "新", "len", True), (7, "新", "txt", True)],
                     {"宽": ("len", True, True), "高": ("len", False, True), "名": ("len", True, True), "厚": ("len", False, False)}, "", True)
check("nested 计划", [x[2] for x in r] == ["use", "skip", "use", "skip", "skip", "new", "skip"], r)
r = ns["plan_links"]([(1, "宽", "len", True), (2, "宽", "len", True)], {}, "门_", False)
check("nested 共用新参数", [(x[1], x[2]) for x in r] == [("门_宽", "new"), ("门_宽", "share")] and "类型参数" in r[0][3], r)

# 族库目录网页
ns = load("family-lib")
h = ns["catalog_html"]("族库目录", [dict(name="门<1>", folder="建筑", category="门", version="2020", size="300 KB", png64="QUJD"), dict(name="窗", folder="", category="", version="", size="1 KB")])
check("familylib 目录", "门&lt;1&gt;" in h and "base64,QUJD" in h and "没有预览图" in h and "/\\s+/" in h and h.count('class="c"') == 2 and "@T@" not in h)

# 读 .rfa 预览图的共用片段和云族库服务端是同一份解析代码，改了一边要同步另一边
_a = (SRC / "_shared" / "rfa_preview.py").read_text(encoding="utf-8")
_b = (ROOT / "services" / "zu" / "rfa_info.py").read_text(encoding="utf-8")
_cls = lambda t: t[t.index("class Cfb(object):"):t.index("    def names(self):")]
check("rfa_preview 和服务端解析一致", _cls(_a) == _cls(_b))

# 梁板墙批量配筋
ns = load("rebar-bsw")
pb, pd = ns["parse_bars"], ns["parse_dist"]
check("rebar 纵筋写法", pb("6C25 4/2")["rows"] == [4, 2] and pb("g4c12")["n"] == 4 and pb("2Φ20")["grade"] == "C" and pb("") is None)
check("rebar 写错报错", raises(pb, "6C25 4/1") and raises(pb, "C25") and raises(pd, "C8") and raises(pd, "C8@10"))
d = pd("C8@100/200（4）")
check("rebar 箍筋写法", (d["s"], d["s2"], d["legs"], d["d"]) == (100, 200, 4, 8) and pd("a6@600")["s2"] == 600)
z = ns["stirrup_zones"](6000, 50, 900, 100, 200)
pos = [a + i * s for a, n, s in z for i in range(n)]
gaps = [round(pos[i + 1] - pos[i], 6) for i in range(len(pos) - 1)]
check("rebar 箍筋分区", abs(pos[0] - 50) < 1e-6 and abs(pos[-1] - 5950) < 1e-6 and max(gaps) <= 200 and min(gaps) > 0 and gaps[0] == 100 and gaps[-1] == 100, z)
P = dict(top=pb("6C25 4/2"), bot=pb("4C25"), waist=pb("G4C12"), tie=pd("C6@400"), stirrup=pd("C8@100/200(4)"), dense=900, cover=25, anchor=0, bend=0)
gs = ns["beam_layout"](6000, 300, 700, P)
kinds = [g["kind"] for g in gs]
check("rebar 梁组成", kinds.count("上部筋") == 2 and kinds.count("腰筋") == 2 and kinds.count("箍筋") == 6 and kinds.count("拉筋") == 2, kinds)


def inside(gs, X, Y, Z, tol=0.01):
    for g in gs:
        k = "xyz".index(g["dir"])
        r = g["spec"]["d"] / 2.0
        for q in g["pts"]:
            for i in (0, g["n"] - 1):
                v = list(q)
                v[k] += i * g["step"]
                for a, (lo, hi) in enumerate((X, Y, Z)):
                    if not (lo - tol <= v[a] <= hi + tol):
                        return (g["kind"], v)
    return None


check("rebar 梁钢筋都在保护层内", inside(gs, (25, 5975), (25, 275), (25, 675)) is None, inside(gs, (25, 5975), (25, 275), (25, 675)))
top1 = [g for g in gs if g["kind"] == "上部筋"][0]
check("rebar 梁上部外排", abs(top1["pts"][0][2] - (700 - 25 - 8 - 12.5)) < 1e-6 and top1["n"] == 4 and abs(top1["pts"][0][1] - 45.5) < 1e-6, top1)
sc = scene()
all_n = sum(g["n"] for g in gs)
check("rebar 梁预览全画", ns["bars_scene"](sc, "beam", (6000, 300, 700), gs) == all_n and "%d 根" % all_n in sc.note, sc.note)
check("rebar 预览太多时抽着画", ns["bars_scene"](scene(), "beam", (6000, 300, 700), gs, 30) < all_n)
check("rebar 梁放不下报错", "净距" in raises(ns["beam_layout"], 6000, 200, 500, dict(P, top=pb("8C25"))))
b2 = ns["beam_layout"](6000, 300, 700, dict(P, anchor=600, bend=300, waist=None))
q = [g for g in b2 if g["kind"] == "上部筋"][0]["pts"]
check("rebar 梁伸入支座弯折", len(q) == 4 and q[1][0] == -600 and q[0][2] == q[1][2] - 300 and q[2][0] == 6600, q)
sq = [[(0, 0), (4000, 0), (4000, 3000), (0, 3000)], [(1000, 1000), (2000, 1000), (2000, 2000), (1000, 2000)]]
ls = ns["line_sets"](sq, 200, 15)
tot = sum(g["n"] for g in ls)
check("rebar 板筋避开洞口", len(ls) == 4 and all(g["x1"] <= 985.01 or g["x0"] >= 2014.99 or not (1000 < g["y"] + k * g["step"] < 2000) for g in ls for k in range(g["n"])), ls)
S = dict(bx=pd("C10@200"), by=pd("C10@200"), tx=pd("C10@200"), ty=None, bend=80, cover=15)
sg = ns["slab_layout"](sq, 120, S)
check("rebar 板钢筋在板内", inside(sg, (15, 3985), (15, 2985), (15, 105)) is None, inside(sg, (15, 3985), (15, 2985), (15, 105)))
zs = sorted(set((g["kind"], round(g["pts"][-1][2] if len(g["pts"]) == 2 else g["pts"][1][2], 1)) for g in sg))
check("rebar 板上下层次", zs == sorted([("底筋主向", 20.0), ("底筋次向", 30.0), ("面筋主向", 100.0)]), zs)
W = dict(h=pd("C10@200"), v=pd("C12@200"), tie=pd("C6@600"), ext=500, cover=15)
wl = [[(0, 0), (5000, 0), (5000, 3000), (0, 3000)], [(1000, 0.0), (2000, 0.0), (2000, 2100), (1000, 2100)]]
wg = ns["wall_layout"](wl, 200, W)
check("rebar 墙顶伸出", max(q[1] for g in wg if "竖向" in g["kind"] for q in g["pts"]) == 3500 and max(q[1] for g in wg if "水平" in g["kind"] for q in g["pts"]) < 3000)
bad = [g for g in wg if g["kind"] == "拉筋" for i in range(g["n"]) if 1000 < g["pts"][0][0] + i * g["step"] < 2000 and g["pts"][0][1] < 2100]
check("rebar 墙拉筋避洞", not bad and any(g["kind"] == "拉筋" for g in wg), bad)
check("rebar 墙太薄报错", "放不下" in raises(ns["wall_layout"], wl, 80, W))
import math as _m
check("rebar 主方向", abs(ns["longest_angle"]([(0, 0), (5000 * _m.cos(0.3), 5000 * _m.sin(0.3)), (0, 100)]) - 0.3) < 1e-9)
n, k, kg = ns["totals"]([dict(n=10, pts=[(0, 0, 0), (1000, 0, 0)], closed=False, spec=dict(d=10.0))])
check("rebar 重量", (n, k) == (10, 1) and abs(kg - 6.17) < 1e-6)

# 管段预制切分下料
ns = load("pipe-spool")
cp = ns["cut_plan"]
check("spool 切分", cp(5000, 6000, 300) == [5000] and cp(12000, 6000, 300) == [6000, 6000] and cp(13000, 6000, 300) == [6000, 6000, 1000])
check("spool 短尾匀料", cp(12100, 6000, 300) == [6000, 5800, 300] and abs(sum(cp(6050, 6000, 300)) - 6050) < 1e-9, cp(12100, 6000, 300))
check("spool 走向排序", ns["walk_order"](5, [(3, 1), (1, 4), (4, 0)], [("a", i) for i in range(5)]) == [0, 4, 1, 3, 2], ns["walk_order"](5, [(3, 1), (1, 4), (4, 0)], [("a", i) for i in range(5)]))
sp = [("A", 6000.2), ("A", 5999.9), ("B", 6000), ("A", 100)]
check("spool 编号", ns["assign_numbers"](sp, "G", 2, True) == ["G01", "G01", "G02", "G03"] and ns["assign_numbers"](sp, "G", 2, False) == ["G01", "G02", "G03", "G04"])
bars, over = ns["nest"]([("a", 3000), ("b", 3000), ("c", 2900), ("d", 6100), ("e", 2900)], 6000, 3)
check("spool 套裁", len(bars) == 2 and over == [("d", 6100)] and all(sum(x[1] for x in b) + 3 * (len(b) - 1) <= 6000.5 for b in bars), bars)
sr = ns["summary_rows"]([dict(no="1", typ="t", size="100", cut=6000.0), dict(no="1", typ="t", size="100", cut=6000.3), dict(no="2", typ="t", size="100", cut=50.0)])
check("spool 汇总", sr == [["t", "100", 6000, 2, 12.0, "1"], ["t", "100", 50, 1, 0.05, "2"]], sr)

# 电缆占孔与长度
ns = load("bank-cable")
check("cable 孔数孔径", [ns["holes_of"](x) for x in ("2层6孔排管", "3x4排管", "ELE-3×3", "梁")] == [6, 12, 9, None]
      and [ns["bore_of"](x) for x in ("6孔Φ150", "DN100", "排管")] == [150.0, 100.0, None])
rows = [["工程", ""], ["电缆编号", "外径（mm）", "根数", "起点井", "终点", "途经", "每孔根数"], ["W1", "90", "1", "A-01", "A-03", "", ""],
        ["W2", "40", "3", "a-01", "A-03", "A-04", "3"], ["", "", "", "", "", "", ""], ["W3", "90", "2", "A-01", "", "", ""], ["W4", "90", "4", "A-01", "A-03", "", ""]]
cs, bad = ns["parse_cables"](rows)
check("cable 读清单", [c["no"] for c in cs] == ["W1", "W2", "W4"] and cs[1]["via"] == ["A-04"] and len(bad) == 1 and "第 6 行" in bad[0], (cs, bad))
box = lambda x, y: (x - 1000, y - 1000, -3000, x + 1000, y + 1000, 0)
wells = [{"name": n, "box": box(x, y)} for n, x, y in (("A-01", 0, 0), ("A-02", 20000, 0), ("A-03", 40000, 0), ("A-04", 20000, 30000))]
bank = lambda a, b, h: {"id": 0, "a": a, "b": b, "kind": "hole", "holes": h, "bore": 150}
z = -1500
segs = [bank((1000, 0, z), (19000, 0, z), 4), bank((21000, 0, z), (39000, 0, z), 4), bank((0, 1100, z), (19000, 30000, z), 6), bank((21000, 30000, z), (40000, 1100, z), 6)]
net = ns["Net"](segs, wells, [])
res, use = ns["route_all"](net, cs, 2000.0, 3000.0, 1.0)
check("cable 最短路和长度", res[0]["ok"] and res[0]["route"] == "A-01 → A-02 → A-03" and abs(res[0]["len"] - 36000) < 1 and abs(res[0]["total"] - 44000) < 1, res[0])
check("cable 途经", res[1]["route"] == "A-01 → A-04 → A-03", res[1]["route"])
check("cable 占孔", use[0]["holes"] == 5 and use[2]["holes"] == 1 and ns["seg_state"](segs[0], use[0])[1:] == ("孔不够，差 1 孔", 2), use)
res, use = ns["route_all"](net, cs, avoid_full=True)
check("cable 满了绕行", res[2]["detour"] and use[0]["holes"] == 1 and use[2]["holes"] == 5, (res[2], use))
# 一根排管从井中间穿过、支线接在中间、断开的不通、设备接桥架
segs = [bank((-9000, 0, z), (30000, 0, z), 4), bank((10000, 50, z), (10000, 9000, z), 2), bank((0, 90000, z), (9000, 90000, z), 2)]
net = ns["Net"](segs, [{"name": "P1", "box": box(-9000, 0)}, {"name": "P2", "box": box(0, 0)}, {"name": "P3", "box": box(10000, 9500)}, {"name": "P4", "box": box(0, 90000)}], [])
one = lambda a, b: dict(cs[0], a=a, b=b)
res, use = ns["route_all"](net, [one("P1", "P2"), one("P2", "P3"), one("P1", "P4"), one("P1", "X")])
check("cable 穿井/支线", abs(res[0]["len"] - 9000) < 1 and res[1]["ok"] and abs(res[1]["len"] - 18950) < 60 and res[1]["segs"] == [0, 1], res[:2])
check("cable 不通要说明", not res[2]["ok"] and "不连通" in res[2]["why"] and "X" in res[3]["why"], res[2:])
tray = {"id": 0, "a": (0, 0, 3000), "b": (10000, 0, 3000), "kind": "tray", "w": 200, "h": 100, "extra": (0, 150)}
tr2 = dict(tray, a=(10300, 0, 3000), b=(10300, 5000, 3000), extra=(150, 0))
net = ns["Net"]([tray, tr2], [], [((0, 1), (1, 0))], equips=[{"name": "AP1", "p": (2000, 500, 1000)}, {"name": "AP2", "p": (10300, 5000, 3000)}, {"name": "AP9", "p": (0, 99999, 0)}])
res, use = ns["route_all"](net, [dict(one("AP1", "AP2"), od=80.0, n=2)])
check("cable 桥架设备", abs(res[0]["len"] - (2500 + 8000 + 150 + 5150)) < 1 and net.lonely == ["AP9"], res)
pct, why, lv = ns["seg_state"](tray, use[0])
check("cable 填充率", abs(pct - 50.27) < 0.05 and lv == 2, (pct, why))
con = [dict(bank((1000, i * 200, z), (19000, i * 200, z), 1), conduit=True) for i in range(3)]
check("cable 线管束", ns["bundle_conduits"](con + [segs[0]], [(0, 1), (1, 0), (0, 1), (0, 1)]) == [[0, 1, 2], [3]])
# 挨着的两口井不能连成一口
net = ns["Net"]([bank((1000, 0, z), (9000, 0, z), 2)], [{"name": "B1", "box": box(0, 0)}, {"name": "B2", "box": box(2200, 0)}], [])
check("cable 相邻井分开", net.nodes_of("B1") != net.nodes_of("B2"))

# 喷淋布点与连管
import math as _math
ns = load("sprinkler-layout")
check("spk 均匀摆点", [round(v) for v in ns["spread"](10000, 3600, 1800)] == [1667, 5000, 8333] and ns["spread"](3000, 3600, 1800) == [1500.0]
      and ns["spread"](3700, 3600, 1800) == [925.0, 2775.0], (ns["spread"](10000, 3600, 1800), ns["spread"](3700, 3600, 1800)))
ok = True
for L in range(500, 40000, 370):          # 任意长度都要满足间距和离墙
    for sm, wm in ((3600, 1800), (4400, 2200), (3000, 1000)):
        v = ns["spread"](L, sm, wm)
        ok = ok and v[0] <= wm + 1e-6 and L - v[-1] <= wm + 1e-6 and all(b - a <= sm + 1e-6 for a, b in zip(v, v[1:]))
check("spk 间距离墙不超", ok)
rect = lambda w, h: [(0, 0), (w, 0), (w, h), (0, h)]
Lr = [(0, 0), (15000, 0), (15000, 6000), (5000, 6000), (5000, 14000), (0, 14000)]
Ur = [(0, 0), (14000, 0), (14000, 10000), (10000, 10000), (10000, 4000), (4000, 4000), (4000, 10000), (0, 10000)]
Nr = [(0, 0), (4000, 0), (4000, 400), (4600, 400), (4600, 0), (12000, 0), (12000, 8000), (0, 8000)]
res = {}
for nm, lps in (("矩形", [rect(10000, 7200)]), ("L形", [Lr]), ("U形", [Ur]), ("壁柱", [Nr]), ("柱子", [rect(16000, 9000), [(7700, 4200), (8300, 4200), (8300, 4800), (7700, 4800)]]),
                ("井道", [rect(16000, 12000), [(6000, 4000), (10000, 4000), (10000, 8000), (6000, 8000)]])):
    for deg in (0, 30):
        a = ns["main_angle"]([ns["rot"](p, _math.radians(deg)) for p in lps[0]])
        rows, fl = ns["layout"]([[ns["rot"](p, _math.radians(deg)) for p in l] for l in lps], a, 3600, 3600, 1800, 100)
        c = ns["check_layout"](rows, fl, 3600, 3600, 100, 1800)
        res[nm, deg] = (round(_math.degrees(a), 1), [len(r) for r in rows], c)
        inn = all(ns["inside"](fl, p) for r in rows for p in r)
        check("spk 布满 %s %d°" % (nm, deg), inn and c == {"gap": 0.0, "wall": 0, "close": 0}, res[nm, deg])
check("spk 转角后数量不变", all(res[k, 0][1] == res[k, 30][1] for k in ("矩形", "L形", "柱子")) and res["矩形", 30][0] == 30.0, res)
rows, fl = ns["layout"]([Lr], 0.0, 3600, 3600, 1800, 100)
xm, lk = ns["pick_main"](rows, "mid", 400.0)
check("spk 主管每行都接上", lk == list(range(len(rows))) and min(abs(p[0] - xm) for r in rows for p in r) >= 400, (xm, lk))
tb = ns["parse_dn"]("1=25, 3=DN32；4=40,8=50")
check("spk 管径表", tb == [(1, 25), (3, 32), (4, 40), (8, 50)] and [ns["dn_for"](n, tb) for n in (1, 2, 4, 5, 99)] == [25, 32, 40, 50, 50])
try:
    ns["parse_dn"]("3-32")
    check("spk 管径表格式", False)
except ValueError:
    check("spk 管径表格式", True)
for fd in ("low", "high"):
    pl = ns["plan_pipes"](rows, xm, lk, tb, fd)
    mains = [s for s in pl["segs"] if s[4] == "main"]
    n = sum(len(r) for r in rows)
    js = ns["joints"](pl)
    check("spk 管网 " + fd, max(s[3] for s in mains) == n and len(mains) == len(rows) and len(js) == n + len(rows)
          and len(pl["segs"]) == n + len(rows) and max(len(j[1]) for j in js) == 4, (n, len(pl["segs"]), len(js)))
check("spk 直通和支路", ns["run_and_branch"]([(1, 0, 0), (0, 0, -1), (-1, 0, 0)]) == ((0, 2), [1]) and ns["run_and_branch"]([(1, 0, 0), (0, 0, 1)])[0] is None)
pts = [ns["rot"]((x * 3000, y * 3000), 0.5) for y in range(2) for x in range(5)]
check("spk 认已有喷头方向", len(ns["group_rows"]([ns["rot"](p, -ns["heads_angle"](pts)) for p in pts])) == 2)

# 图例构件批量标注
ns = load("legend-labels")
lt = ns["label_text"]
check("legend 类型标记", lt("类型标记", "M1021", "门-1000x2100", "单扇门", 5) == "M1021")
check("legend 无标记用类型名", lt("类型标记", "", "门-1000x2100", "单扇门", 5) == "门-1000x2100")
check("legend 标记+数量", lt("类型标记 + 数量", "C1515", "窗", "", 12) == "C1515  12 个")
check("legend 族名类型名", lt("族名：类型名", "", "800x600", "风机盘管", 0) == "风机盘管：800x600")
check("legend 只写数量", lt("只写数量", "x", "y", "z", 0) == "0 个")
box = (0.0, 10.0, 20.0, 30.0)
check("legend 插入点", ns["label_point"](box, 3.0) == (10.0, 7.0))
fl = ns["find_label"]
check("legend 找到下方文字", fl(box, [(50.0, 5.0), (11.0, 6.0), (9.0, 2.0)], 12.0, 2.0) == 1)
check("legend 上方和太远不算", fl(box, [(10.0, 40.0), (10.0, -5.0), (30.0, 6.0)], 12.0, 2.0) is None)

# 尺寸标注冻结
ns = load("dim-freeze")
wp = ns["witness_positions"]
check("freeze 单段", wp([(5.0, 10.0)]) == [0.0, 10.0])
check("freeze 多段", wp([(5.0, 10.0), (12.0, 4.0)]) == [0.0, 10.0, 14.0])
check("freeze 多段反向", wp([(12.0, 4.0), (5.0, 10.0)]) == [14.0, 10.0, 0.0])
fp = ns["free_positions"]
check("freeze 保留轴网后补线", fp([0.0, 2.0, 5.0, 10.0], [0.0, 10.0], 0.01) == [2.0, 5.0])
check("freeze 全部补线", fp([0.0, 5.0], [], 0.01) == [0.0, 5.0])
check("freeze 轴网对不上", fp([0.0, 3.0], [0.0, 7.0], 0.01) is None)
check("freeze 保留端点太多", fp([0.0], [0.0, 1.0], 0.01) is None)

# ───────── 2026-12 升级的五个 ─────────
ns = load("join-batch")
o = dict(ns["RULES"])["柱 > 梁 > 板 > 墙"]
check("连接次序", ns["should_cut"]("柱", "梁", o) is True and ns["should_cut"]("墙", "板", o) is False and ns["should_cut"]("梁", "梁", o) is None and ns["should_cut"](None, "梁", o) is None)
ns = load("level-change")
nl = ns["nearest_level"]
check("最近标高", nl(9.0, [0.0, 10.0, 20.0]) == 1 and nl(5.0, [0.0, 10.0]) == 0 and nl(1.0, []) is None)
check("下面最近的标高（低一点仍算本层）", nl(9.5, [0.0, 10.0, 20.0], True) == 1 and nl(8.0, [0.0, 10.0, 20.0], True) == 0 and nl(-50.0, [0.0, 10.0], True) == 0)
ns = load("qty-summary")
check("房间名去掉重复编号", ns["room_label"]("101", "办公室 101") == "101 办公室" and ns["room_label"]("", "") == "（未命名房间）" and ns["room_label"]("5", "会议") == "5 会议")
ns = load("room-batch")
check("看图顺序", ns["reading_order"]([("a", 10, 0), ("b", 0, 0.5), ("c", 5, 20), ("d", 0, 19)], 2) == ["d", "c", "b", "a"])
used = set(["302"])
check("流水号跳过已用的", ns["make_numbers"]("3", 3, used) == ["301", "303", "304"] and "304" in used)
ns = load("survey-topo")
asc = "ncols 3\nnrows 2\nxllcorner 100\nyllcorner 200\ncellsize 10\nNODATA_value -9999\n1 2 3\n4 -9999 0\n"
ap, ah = ns["parse_asc"](asc)
check("ESRI 格网", ns["is_asc"](asc) and not ns["is_asc"]("1,2,3") and len(ap) == 5 and ap[0][1:] == (105.0, 215.0, 1.0) and ap[3][1:] == (105.0, 205.0, 4.0) and ap[4][3] == 0.0)
check("格网隔行取点", len(ns["parse_asc"](asc, 2)[0]) == 2 and ns["asc_step"](1000, 1000) == 8 and ns["asc_step"](10, 10) == 1)
check("格网不完整报错", raises(lambda: ns["parse_asc"](asc[:-6])))

# 改名顺序（互换名字要先借临时名）
ns = load("family-rename")
ps = ns["plan_steps"]
st = ps([(1, "F", "A", "B"), (2, "F", "B", "A"), (3, "F", "C", "C")])
fin = {}
for i, n in st:
    fin[i] = n
check("rename 互换名字能完成", fin == {1: "B", 2: "A"} and len(st) == 3, st)
seq = {1: "A", 2: "B", 3: "C"}
okseq = True
for i, n in st:
    if any(j != i and v.lower() == n.lower() for j, v in seq.items()):
        okseq = False
    seq[i] = n
check("rename 每一步都不撞名", okseq, st)
st = ps([(1, "F", "A", "B"), (2, "F", "B", "C")])
check("rename 链式先让开", st == [(2, "C"), (1, "B")], st)
check("rename 不同族不冲突", ps([(1, "F1", "A", "B"), (2, "F2", "B", "X")]) == [(1, "B"), (2, "X")])

print("\n全部通过" if not fail else "\n%d 项失败" % fail)
sys.exit(1 if fail else 0)
