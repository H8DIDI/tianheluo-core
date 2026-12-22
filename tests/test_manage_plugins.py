"""出图与管理类插件：离线测试纯计算部分（不需要 Revit）。由 test_ref_ports.py 一起跑，也可单独运行。"""
import os, sys, tempfile

import test_arch_plugins
from test_arch_plugins import check, load      # 失败数也记在那边


# 图纸布局
ns = load("sheet-layout")
r = ns["match_viewports"]([("a", "平面", 0, 0), ("b", "平面", 100, 0), ("c", "三维", 0, 0)], [("x", "平面", 90, 0), ("y", "平面", 10, 0), ("z", "剖面", 0, 0)])
check("layout 视口配对", sorted(r) == [("a", "y"), ("b", "x")], r)
f = ns["next_number"]
check("layout 图号递增", (f("A-09", {"A-10"}), f("JS01a", set()), f("封面", {"封面-2"})) == ("A-11", "JS02a", "封面-3"))
check("layout 阅读顺序", ns["reading_order"]([(1, 0, 0), (2, 50, 101), (3, 0, 100), (4, 50, 0)], 10) == [3, 2, 1, 4])

# 修订矩阵
h, rows = load("rev-manager")["matrix_rows"]([(1, "A01", "平面"), (2, "A02", "立面")], [(7, "一版"), (8, "二版")], {(1, 7), (1, 8)})
check("rev 矩阵", rows == [["A01", "平面", "●", "●", 2], ["A02", "立面", "", "", 0]] and h[-1] == "修订次数", rows)

# Excel 表格
ns = load("excel-table")
check("xls 区域", ns["parse_range"]("$b$2:AA10") == (1, 1, 9, 26) and ns["parse_range"](" ") is None and ns["parse_range"]("C3") == (2, 2, 2, 2))
f = ns["fmt_number"]
got = [f("1234567.891", "#,##0.00"), f("0.256", "0.0%"), f("45000", "yyyy-mm-dd"), f("3.10", "General"), f("5", "0.##"), f("12", '0"个"'), f("0.5", "h:mm"), f("-1234", "#,##0")]
check("xls 数字格式", got == ["1,234,567.89", "25.6%", "2023-03-15", "3.1", "5", "12个", "12:00", "-1,234"], got)
try:
    import openpyxl
    from openpyxl.styles import Alignment, Border, Font, Side
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.title = "材料表"
    ws.append(["材料表", None, None])
    ws.append(["编号", "名称", "数量"])
    ws.append([1, "钢管", 12.5])
    ws.merge_cells("A1:C1")
    ws["A1"].font = Font(size=16, bold=True)
    ws["A1"].alignment = Alignment(horizontal="center")
    ws["B3"].border = Border(*[Side(style="thin")] * 4)
    ws.column_dimensions["B"].width = 30
    p = os.path.join(tempfile.mkdtemp(), "t.xlsx")
    wb.save(p)
    tb = ns["read_table"](p, "材料表")
    c = dict(((x["r"], x["c"]), x) for x in tb["cells"])
    check("xls 读表", ns["sheet_names"](p) == ["材料表"] and len(tb["rows"]) == 3 and len(tb["cols"]) == 3 and tb["cols"][1] > tb["cols"][0]
          and c[0, 0]["cs"] == 3 and c[0, 0]["size"] == 16 and c[0, 0]["bold"] and c[0, 0]["h"] == "center" and c[2, 2]["text"] == "12.5", c[0, 0])
    check("xls 边框线", len(ns["grid_lines"](tb)) == 4 and len(ns["grid_lines"](tb, True)) == 4 + 4, ns["grid_lines"](tb, True))
except ImportError:
    print("SKIP xls 读表（没装 openpyxl）")

# 图纸检查
ns = load("sheet-qa")
check("qa 压图", ns["overlap"]((0, 0, 10, 10), (8, 8, 20, 20), 1) == (2, 2) and ns["overlap"]((0, 0, 10, 10), (9.5, 0, 20, 20), 1) is None)
check("qa 超框", ns["outside"]((-5, 0, 10, 10), (0, 0, 20, 20), 2) == 5 and ns["outside"]((-1, 0, 10, 10), (0, 0, 20, 20), 2) == 0)
g = ns["number_gaps"](["A-01", "A-02", "A-05", "B-01", "C100", "C200"])
check("qa 断号", g == [("A-02", "A-05", 2)], g)
check("qa 名字", ns["is_default_name"]("未命名") and ns["is_copy_name"]("一层 副本 1") and not ns["is_copy_name"]("copyright"))

# 批量改名
ns = load("bulk-rename")
r = ns["apply_rule"]("墙 200", {"tpl": "{族}-{名称}-{序号:03}", "find": " ", "repl": "_", "pre": "A{序号}_"}, {"族": "基本墙"}.get, 4)
check("rename 规则", r == ("A5_基本墙-墙_200-005", []), r)
check("rename 取不到", ns["apply_rule"]("a", {"tpl": "{没有}"}, lambda k: None)[1] == ["没有"])
b = ns["check"]([(1, "g", "a", "b"), (2, "g", "b", "c"), (3, "g", "x", "d"), (4, "g", "y", "d"), (5, "g", "z", "k"), (6, "g", "w", "p:q")], {"g": {"a", "b", "x", "y", "z", "w", "k"}})
check("rename 重名检查", sorted(b) == [4, 5, 6], b)

# 参数表格
ns = load("param-grid")
r = ns["parse_tsv"]('a\tb\r\n"x\ny"\t"1""2"\r\n\t\r\n')
check("grid 粘贴解析", r == [["a", "b"], ["x\ny", '1"2'], ["", ""]], r)
check("grid 粘贴铺开", ns["paste_cells"]([["1", "2"], ["3", "4"]], 1, 2, 3, 3, []) == [(1, 2, "1"), (2, 2, "3")] and ns["paste_cells"]([["9"]], 0, 0, 5, 5, [(0, 1), (3, 1)]) == [(0, 1, "9"), (3, 1, "9")])

# 参数搬运
ns = load("param-flow")
f = ns["text_op"]
got = [f("ＡＢ１２（一）", "全角转半角"), f("a-b-c", "按分隔符取第几段", "-", "-1"), f("a-b", "按分隔符取第几段", "-", "5"), f("DN150 管", "只留数字"), f(" a  b ", "去掉首尾和多余空格"), f("abcdef", "取后几个字", "2")]
check("flow 文字处理", got == ["AB12(一)", "c", "a-b", "150", "a b", "ef"], got)
check("flow 参数检查", ns["op_error"]("取前几个字", "x", "") and not ns["op_error"]("取前几个字", "3", "") and ns["op_error"]("按分隔符取第几段", "-", "0"))
check("flow 实例到类型", ns["merge_up"]([(1, "a"), (1, ""), (2, "x"), (2, "y"), (3, "")]) == ({1: "a"}, {2: ["x", "y"]}))

check("match 沿用勾选", load("match-props")["default_picks"](["注释", "标记", "长度"], ["标记", "注释"], ("标记",)) == ["注释"])

# 明细表
ns = load("schedule-kit")
t = ns["sheet_titles"](["门/窗", "门_窗", "x" * 40, ""])
check("sched 工作表名", t[:2] == ["门_窗", "门_窗(2)"] and len(t[2]) == 31 and t[3] == "明细表", t)
check("sched 数字", [ns["to_num"](s) for s in ("1,200", "0.50", "007", "12.0", "a", "nan", "0")] == [1200, 0.5, "007", 12.0, "a", "nan", 0])
check("sched 搜索", ns["find_rows"]([["门", "M1"], ["窗", "C1"]], "m") == [(0, "M1")])

# 构造做法
f = load("layer-text")["layer_text"]
ls = [(20.0, "水泥砂浆", "面层1", False), (0, "防水", "涂膜", False), (200.0, "", "结构", True)]
check("layer 文字", f(ls, "{序号}. {厚度}厚{材质}", "；") == "1. 20厚水泥砂浆；2. 200厚未指定材质" and f(ls, "{材质}", "/", True, False) == "未指定材质/防水/水泥砂浆")
f = load("param-audit")["advise"]
check("audit 建议", "可以删" in f(0, 10, [], 1) and "同名" in f(3, 10, [], 2) and f(3, 10, [], 1) == "")

# 注释记号
ns = load("keynote-edit")
h, rows = ns["parse"]("# 说明\nA\t墙体\r\nA1\t砖墙\tA\nB1\t孤儿\tB\n\n")
check("key 解析往返", h == ["# 说明"] and ns["parse"](ns["dump"](h, rows)) == (h, rows) and rows[1] == ["A1", "砖墙", "A"], rows)
check("key 查错", ns["problems"](rows) == ["B1 的上级 B 不存在"] and "圈" in ns["problems"]([["a", "", "b"], ["b", "", "a"]])[0] and "重复" in ns["problems"]([["a", "", ""], ["a", "", ""]])[0])
check("key 分级", [(d, r[0]) for d, r in ns["tree"](rows)] == [(0, "A"), (1, "A1"), (0, "B1")] and len(ns["tree"]([["a", "", "b"], ["b", "", "a"]])) == 2)
ns["rename"](rows, "A", "Z")
check("key 改编号带下级", [r[0] + r[2] for r in rows] == ["Z", "A1Z", "B1B"])

# 沿线标尺寸
ns = load("dim-line")
check("line 相交", abs(ns["cross_t"]((0, 0), (10, 0), (4, -1), (4, 1)) - 0.4) < 1e-9 and ns["cross_t"]((0, 0), (10, 0), (4, 1), (4, 2)) is None and ns["cross_t"]((0, 0), (10, 0), (0, 1), (10, 1)) is None)
check("line 穿过矩形", ns["hits_box"]((0, 0), (10, 10), (4, 4, 6, 6)) and not ns["hits_box"]((0, 0), (10, 0), (4, 1, 6, 2)))
u, idx = ns["main_dir"]((0, 0), (10, 0.5), [(1, 0), (-1, 0), (0, 1), (0.8, 0.6)])
check("line 主方向", u == (1, 0) and idx == [0, 1], (u, idx))

ns = load("dim-tidy")
check("tidy 等距", ns["spread"]([10, 25, 18], 8) == [0, 1, 0], ns["spread"]([10, 25, 18], 8))
check("tidy 错开", ns["stagger"]([(100, 10), (5, 10), (5, 10), (5, 10), (50, 10), (5, 10)]) == [0, 1, 2, 1, 0, 1])

ns = load("spot-batch")
check("spot 引线", ns["lead"]((0, 0), -5, 5, 3) == ((-5, 5), (-8, 5)))
check("spot 重心取最大三角形", ns["centroid"]([((0, 0, 0), (1, 0, 0), (0, 1, 0)), ((0, 0, 3), (30, 0, 3), (0, 30, 3))]) == (10, 10, 3))
check("anno 汇总", load("anno-copy")["summary"]({"文字": 3, "尺寸": 5}) == "尺寸 5、文字 3")
check("style 分组", load("style-merge")["same_groups"]([(1, "a"), (2, "b"), (3, "a")]) == [[1, 3]])
ns = load("note-kit")
check("note 模板", ns["fill"]("管径 {直径} {没有}", {"直径": "DN50"}.get) == "管径 DN50 ？" and ns["fields"]("{a}-{b}") == ["a", "b"])
ns = load("text-io")
check("text 双语", ns["combine"]("平面\r", "PLAN", True) == "平面\nPLAN" and ns["combine"]("平面\nPLAN", "PLAN", True) == "平面\nPLAN" and ns["combine"]("a", "b", False) == "b")
check("text 归并", ns["group"]([("文字", "a", 1), ("文字", "a\r", 2), ("图名", "a", 3), ("文字", " ", 4)]) == [("文字", "a", [1, 2]), ("图名", "a", [3])])

# 视图类
ns = load("section-box-fit")
check("sbox 楼层范围", ns["floor_range"]([0, 10, 20], 0, 1) == (0, 20) and ns["floor_range"]([0, 10, 20], 2, 2, 12) == (20, 32))
ns = load("quick-section")
m, u, half = ns["cut_line"]((0, 0), (10, 0), True, 2)
check("sec 横剖线", m == (5, 0) and u == (0, 1) and half == 2 and ns["look_up"]((-1, 0)) == (1, 0) and ns["look_up"]((0, -1)) == (0, 1))
check("vis 归并说明", load("vis-across")["chunk_views"]([("A", "x"), ("B", "x"), ("C", "y")]) == ["x：A、B", "y：C"])
ns = load("why-hidden")
z = ns["z_reason"]
check("why 视图范围", "以上" in z(20, 21, 4, 10, 0, 0) and "以下" in z(-9, -8, 4, 10, 0, -4) and "以上" in z(6, 7, 4, 10, 0, 0) and z(0, 10, 4, 10, 0, 0) == "" and z(-3, -2, 4, 10, 0, None) != "" and z(-50, 1, 4, None, None, None) == "")
check("why 裁剪外", ns["off_box"]((0, 0, 1, 1), (2, 0, 5, 5)) and not ns["off_box"]((0, 0, 3, 1), (2, 0, 5, 5)))
f = load("view-marks")["should_hide"]
check("marks 规则", f("", "A1", "没放到图纸上的") and not f("A2", "A1", "没放到图纸上的") and f("A2", "A1", "不在同一张图纸上的") and not f("A1", "A1", "不在同一张图纸上的"))
ns = load("view-batch")
check("batch 名字", ns["names_for"]("一层", "{名称}-提资", 2) == ["一层-提资 1", "一层-提资 2"] and ns["names_for"]("一层", "{名称}-提资", 1) == ["一层-提资"])
check("batch 视图范围", ns["range_ok"](100, 200, None, None) and not ns["range_ok"](2300, 1200, 0, 0) and ns["range_ok"](None, None, 0, 100))
check("sync 变化", load("view-sync")["moved"]({1: (0, 0, 1, 1), 2: (0, 0, 1, 1)}, {1: (0, 0, 1, 1.5), 2: (0, 0, 1, 1), 3: (0, 0, 1, 1)}, 0.1) == [1])

# 第三批：复制、清理、族、选择、编号
check("copy 重名", load("doc-copy")["taken"](["a", "b"], {"b"}) == (["a"], ["b"]))
f = load("warn-center")["trend"]
check("warn 趋势", f({"a": 5, "b": 1, "c": 2}, {"a": 3, "c": 2}) == {"a": "+2", "b": "新增", "c": ""} and f({"a": 5}, {}) == {"a": ""})
check("purge 影响", load("bulk-purge")["impact"](["门", "尺寸", "尺寸", None]) == "尺寸 2、其他 1、门 1")
check("owner 统计", load("owner-check")["tally"]([("张", "李", ""), ("张", "张", "李")]) == [("张", 2, 1, 0), ("李", 0, 1, 1)])
check("slim 排行", [k for k, _, _ in load("family-slim")["rank"]([("a", 5, 3), ("b", 9, 1), ("c", 5, 0)])] == ["b", "c", "a"])
ns = load("family-batch")
check("fbatch 改名表", ns["parse_pairs"]("宽=宽度\n\n坏行\r\n高＝高度") == ([("宽", "宽度"), ("高", "高度")], ["坏行"]))
check("fbatch 路径", ns["out_path"]("C:\\族\\门\\a.rfa", "C:\\族", "D:\\新\\") == "D:\\新/门/a.rfa")
ns = load("family-catalog")
n, j, w = ns["plan"]([["类型名", "宽", "面积 [公式]", "没有"], ["A", "100", "9", "1"], ["B", "200", "", ""], ["A", "1", "", ""], ["", "5"]], {"A": {"宽": "90"}}, {"宽"})
check("catalog 计划", n == ["B"] and j == [("A", "宽", "90", "100"), ("B", "宽", "", "200")] and len(w) == 3, (n, j, w))
check("catalog csv", ns["csv_line"](["a", 'b"c', "d,e"]) == 'a,"b""c","d,e"')
check("palette 收藏在前", [k for k, _ in load("family-palette")["order"]([("a", 1), ("b", 1), ("c", 1)], ["c", "x", "b"])] == ["c", "b", "a"])
ns = load("material-kit")
check("mat 去尾巴", ns["base_name"]("混凝土 (2)") == ns["base_name"]("混凝土 副本") == "混凝土" and ns["base_name"]("C30") == "c30")
g = ns["twin_groups"]([(1, "砼", 0), (2, "砼(1)", 0), (3, "砼 (2)", 9)])
check("mat 重复组", g == {1: 1, 2: 1} and ns["split_paths"]("a.jpg| b.png|") == ["a.jpg", "b.png"], g)
ns = load("select-kit")
sq = lambda a, b: [(a, a), (b, a), (b, b), (a, b)]
check("sel 带洞范围", ns["inside"]((1, 1), [sq(0, 10), sq(3, 6)]) and not ns["inside"]((4, 4), [sq(0, 10), sq(3, 6)]) and not ns["inside"]((11, 1), [sq(0, 10)]))
ns = load("align-kit")
b = [(0, 0, 2, 2), (5, 1, 9, 3), (20, 0, 22, 2)]
check("align 对齐", ns["align_moves"](b, "右对齐")[1] == (-7, 0.0) and ns["align_moves"](b, "上对齐")[1] == (0.0, -1) and ns["align_moves"](b, "左右居中")[1] == (-6.0, 0.0))
check("align 等距", ns["align_moves"](b, "水平等距") == [(0.0, 0.0), (4.0, 0.0), (0.0, 0.0)], ns["align_moves"](b, "水平等距"))
check("align 沿线", ns["stations"](10, 3, "固定间距") == [0, 3, 6, 9] and ns["stations"](10, 3, "等分")[-1] == 10 and len(ns["stations"](10, 3, "等分")) == 4)
check("align 转角", abs(ns["turn"](6.2, 0.1) - (0.1 - 6.2 + 2 * 3.141592653589793)) < 1e-9 and ns["turn"](1, 0.5) == -0.5 or abs(ns["turn"](1, 0.5) + 0.5) < 1e-9)
f = load("find-all")["match"]
check("find 多词", f(["门", "标记 = M-01", "一层"], ["m-01", "门"]) == "标记 = M-01" and f(["门"], ["门", "窗"]) is None)
ns = load("pick-number")
check("num 起始", ns["start_of"]("A-005") == ("A-", 5, 3, "") and ns["start_of"]("B1-车位5号") == ("B1-车位", 5, 0, "号") and ns["start_of"]("ABC") is None)
check("num 编号", ns["code"]("A-", 12, 3, "x") == "A-012x" and ns["code"]("", 7, 0, "") == "7" and [ns["letter"](i) for i in (0, 25, 26, 51, 52)] == ["A", "Z", "AA", "AZ", "BA"])
check("num 沿线", ns["along"]([(1, 9, 5), (2, 1, 1), (3, 10, 8), (4, 5, -1)], [(0, 0), (10, 0), (10, 10)]) == [2, 4, 1, 3])
ns = load("room-dept")
check("dept 交叉", ns["cross"]([("A", "1F", 2), ("B", "2F", 3), ("A", "2F", 1)]) == (["1F", "2F"], [("A", [2, 1], 3), ("B", [0.0, 3], 3)]))
r = ns["compare"]([("办公", 20, 2), ("机房", 10, 1), ("库房", 5, 1)], {"办公": [20, 18], "库房": [5.1], "厕所": [3]}, 4)
check("dept 任务书", [x[6] for x in r] == ["面积偏小 5.0%", "缺这个房间", "符合", "任务书里没有"], r)
check("quick 大小", load("quick-tools")["size_text"](3 * 1048576) == "3.0 MB")

# 第四批：碰撞、问题、链接、文件、测量
ns = load("clash-any")
A = [(0, 0, 0, 10, 1, 1), (100, 0, 0, 101, 1, 1)]
B = [(5, 0.5, 0.5, 6, 5, 5), (5, 1.5, 0, 6, 2, 1), (-40, -40, 0, -39, -39, 1)]
check("clash 粗筛", sorted(ns["grid_pairs"](A, B, 0, 15.0)) == [(0, 0)] and sorted(ns["grid_pairs"](A, B, 0.6, 15.0)) == [(0, 0), (0, 1)])
check("clash 盒子", ns["overlap_box"](A[0], B[0]) == [5, 0.5, 0.5, 6, 1, 1] and ns["overlap_box"](A[0], B[1]) == [5, 1, 0, 6, 1.5, 1] and ns["pair_key"]("b", "a") == ns["pair_key"]("a", "b"))

ns = load("issue-board")
MK = '''<?xml version="1.0"?><Markup><Header/><Topic Guid="g1" TopicType="Issue" TopicStatus="In Progress"><Title>梁 &lt;碰&gt; 管</Title><CreationDate>2026-01-02T03:04:05Z</CreationDate>
<CreationAuthor>a@b</CreationAuthor><DueDate>2026-02-01T00:00:00Z</DueDate><AssignedTo>张</AssignedTo><Description>说明</Description></Topic>
<Comment Guid="c1"><Date>2026-01-03T01:00:00Z</Date><Author>李</Author><Comment>改高</Comment><Viewpoint Guid="v"/></Comment>
<Comment Guid="c2"><Date>2026-01-04T01:00:00Z</Date><Author>王</Author><Comment>已改</Comment></Comment><Viewpoints Guid="v"/></Markup>'''
q = ns["parse_markup"](MK)
check("bcf 主题", (q["guid"], q["title"], q["state"], q["who"], q["due"], q["at"]) == ("g1", "梁 <碰> 管", "处理中", "张", "2026-02-01", "2026-01-02 03:04"), q)
check("bcf 意见", q["notes"] == [["李", "2026-01-03 01:00", "改高"], ["王", "2026-01-04 01:00", "已改"]], q["notes"])
import tempfile, zipfile
ns2 = {}
exec(compile(open(os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "python-src", "_shared", "code_rules.py"), encoding="utf-8").read(), "code_rules", "exec"), ns2)
f = os.path.join(tempfile.mkdtemp(), "a.bcfzip")
ns2["cr_bcf_write"](f, [{"guid": "G", "title": "甲&乙", "desc": "d", "components": [("0abc", "1")], "camera": ns2["cr_bcf_camera"]([0, 0, 0], [2, 2, 2])}])
z = zipfile.ZipFile(f)
gs, cam = ns["parse_view"](z.read("G/viewpoint.bcfv").decode("utf-8"))
check("bcf 写了能读回", ns["parse_markup"](z.read("G/markup.bcf").decode("utf-8"))["title"] == "甲&乙" and gs == ["0abc"] and cam[0] == [-2.0, -2.0, 4.0], (gs, cam))
z.close()
check("bcf 状态逾期", ns["state_of"]("Closed") == "已关闭" and ns["state_of"](None) == "待处理" and ns["overdue"]("2026-01-01", "2026-01-02", "待处理") and not ns["overdue"]("2026-01-01", "2026-01-02", "已关闭"))

ns = load("link-datum")
r = ns["match_levels"]([(1, "1F", 0), (2, "2F", 4000), (3, "屋面", 8000), (4, "夹层", 2000)], [(11, "1F", 0), (12, "2F", 4050), (13, "RF", 8000), (14, "3F", 12000)], 1)
check("datum 标高", [(a, b, c) for a, b, c, _ in r] == [("标高不同", 2, 12), ("名字不同", 3, 13), ("链接里没有", 4, None), ("本项目缺", None, 14)] and "差 -50" in r[0][3], r)
a, d = ns["line_off"](((0, 0), (100, 0)), ((0, 5), (100, 5)))
check("datum 轴线", a == 0 and abs(d - 5) < 1e-9)
check("link 路径", load("link-elements")["short_path"]("a" * 100, 60).count("…") == 1 and len(load("link-elements")["short_path"]("a" * 100, 60)) == 60)
ns = load("file-keeper")
check("file 备份名", ns["is_backup"]("楼.0012.rvt") and not ns["is_backup"]("楼.rvt") and not ns["is_backup"]("楼.2024.dwg") and ns["year_of"]("Autodesk Revit 2020 (Build: 2019)") == "2020")
ns = load("time-track")
check("time 标题", [ns["project_of"](t) for t in ("Autodesk Revit 2024.2 - [办公楼.rvt - 楼层平面: 一层]", "Autodesk Revit 2024 - [主页]", "Autodesk Revit 2020", "Autodesk Revit 2018 - 甲.rvt - 三维视图")] == ["办公楼", "", "", "甲"])
log = {}
ns["add"](log, "d1", "甲", 3600); ns["add"](log, "d1", "甲", 60); ns["add"](log, "d2", "乙", 99999)
check("time 汇总", ns["table"](log, ["d1"]) == [("甲", 3660)] and ns["hm"](3660) == "1:01" and ns["table"](log, ["d1", "d2"])[0][0] == "乙")
ns = load("batch-files")
u = {"a_提资"}
check("bfile 名字", ns["out_name"]("A", "", "_提资", u) == "A_提资_2" and ns["level_split"]([(1, "1F"), (2, "2F"), (3, "")], "1F", {"1F", "2F"}) == ([1, 3], [2]))
ns = load("workset-kit")
check("wset 规则", ns["parse_rules"]("轴网、标高=共享\n墙，门＝建筑\n坏行") == ({"轴网": "共享", "标高": "共享", "墙": "建筑", "门": "建筑"}, ["坏行"]) and ns["fresh"](["A", "a ", "", "B"], ["b"]) == ["A"])
ns = load("cad-detail")
check("cad 去重", ns["seg_key"]((0, 0, 0), (1, 1, 0)) == ns["seg_key"]((1, 1.001, 0), (0, 0, 0)) and ns["style_name"]("A:B|C") == "A-B-C")

ns = load("mesh-import")
vs, fs, lib = ns["parse_obj"]("mtllib a b.mtl\no 箱\nv 0 0 0\nv 1 0 0\nv 1 0 1\nv 0 0 1\nusemtl 红\nf 1/1/1 2//2 3 -1\n")
check("obj 解析", lib == "a b.mtl" and fs == [("箱", "红", [0, 1, 2, 3])] and ns["fan"](fs[0][2]) == [(0, 1, 2), (0, 2, 3)])
check("mtl 解析", ns["parse_mtl"]("newmtl 红\nKd 1 0 0.5\nd 0.25\n") == {"红": ((255, 0, 128), 75)})
import struct
tri = [((0, 0, 0), (1, 0, 0), (0, 1, 0)), ((1, 0, 0), (1, 1, 0), (0, 1, 0))]
data = b"\0" * 80 + struct.pack("<I", 2) + b"".join(struct.pack("<12fH", 0, 0, 1, *([float(c) for p in t for c in p] + [0])) for t in tri)
v1, f1 = ns["parse_stl"](data)
v2, f2 = ns["parse_stl"](("solid x\n" + "".join("facet normal 0 0 1\nouter loop\n" + "".join("vertex %f %f %f\n" % p for p in t) + "endloop\nendfacet\n" for t in tri) + "endsolid").encode())
check("stl 两种格式一致", len(v1) == 4 and v1 == v2 and f1 == f2 and len(f1) == 2)
p, box = ns["place"](vs, 2.0, True)
check("mesh 摆放", box == [2.0, 2.0, 0.0] and min(q[2] for q in p) == 0 and ns["flat_tri"]((0, 0, 0), (1, 0, 0), (2, 0, 0), 1e-4) and not ns["flat_tri"]((0, 0, 0), (1, 0, 0), (0, 1, 0), 1e-4), (p, box))

ns = load("measure-kit")
r = dict(ns["two_points"]((0, 0, 0), (3000, 4000, 500)))
check("meas 两点", r["水平距离"] == "5000.0 mm" and r["坡度"] == "10.00%（1:10.0）" and "坡度" not in dict(ns["two_points"]((0, 0, 0), (1, 0, 0))), r)
check("meas 面积", abs(ns["area3"]([(0, 0, 5), (2, 0, 5), (2, 3, 5), (0, 3, 5)]) - 6) < 1e-9 and ns["path_len"]([(0, 0, 0), (3, 4, 0), (3, 4, 5)]) == 10)
check("vstate 切换", load("view-state")["toggle"](["a"], "a") == [] and load("view-state")["toggle"](["a"], "b") == ["a", "b"])
ns = load("carbon-calc")
check("carbon 猜因子", ns["guess"]("现浇混凝土 C50")[0] == 385 and ns["guess"]("Q355 钢材")[1] == "t" and ns["guess"]("默认") is None and abs(ns["carbon"](2, 2050, "t", 7.85) - 32185) < 1e-6)
check("carbon 表", ns["read_table"]([["h"], ["甲", "1", "300", "m³", ""], ["乙", "1", "", ""], ["丙", "1", "5", "吨", ""], ["丁", "1", "5", "t", "2"]]) == ({"甲": [300.0, "m3", 0.0], "丁": [5.0, "t", 2.0]}, ["丙"]))

check("purge 重线", load("bulk-purge")["dup_lines"]([(1, "v", (0, 0, 0), (1, 0, 0), (.5, 0, 0)), (2, "v", (1, 0, 0), (0, 0, 0), (.5, 0, 0)), (3, "w", (0, 0, 0), (1, 0, 0), (.5, 0, 0)), (4, "v", (0, 0, 0), (1, 0, 0), (.5, .5, 0))]) == [2])

if __name__ == "__main__":
    sys.exit(1 if test_arch_plugins.fail else 0)
