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

if __name__ == "__main__":
    sys.exit(1 if test_arch_plugins.fail else 0)
