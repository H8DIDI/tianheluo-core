# -*- coding: utf-8 -*-
"""脚本小工作台：不碰 Revit 的部分。python3 tests/test_script_pad.py"""
import pathlib
import sys

src = (pathlib.Path(__file__).resolve().parents[1] / "python-src/script-pad/script.py").read_text(encoding="utf-8")
ns = {"__name__": "pad"}
exec(compile(src.split("# Revit\n# ====")[0], "script.py", "exec"), ns)
bad = 0


def check(name, ok, got=""):
    global bad
    print(("PASS " if ok else "FAIL ") + name + ("" if ok else "  得到：%r" % (got,)))
    bad += not ok


def run(code, **env):
    o = ns["Out"]()
    r = ns["run_code"](code, env, o)
    return r[0], r[1], o.text()


check("print 多个值", run("print('长', 3)\r\nprint(x)", x="中") == (True, "", "长 3\n中\n"), run("print('长', 3)\r\nprint(x)", x="中"))
check("print 输出恢复", sys.stdout is sys.__stdout__)
r = run("a = 1\nb = 2\nc = a / 0")
check("出错指到第 3 行", not r[0] and r[1].startswith("第 3 行"), r)
r = run("a = 1\nif a\n  b = 2")
check("语法错指到第 2 行", not r[0] and r[1].startswith("第 2 行"), r)
r = run("def f():\n    return 1 / 0\n\nf()")
check("函数里出错指到函数里那行", r[1].startswith("第 2 行"), r)
check("开头写编码声明也能跑", run("# -*- coding: utf-8 -*-\nprint('好')")[0])
check("制表符和空格混用", run("if True:\n\tprint(1)\n    \n")[0])
check("函数能用外面的变量", run("n = 5\ndef f():\n    return n + k\nprint(f())", k=1) == (True, "", "6\n"))
o = ns["Out"](10)
[o.write("一二三四五六") for _ in range(9)]
check("输出太长会截断", len(o.text()) < 40 and "太长" in o.text())
check("认得出会改模型", ns["writes"]("doc.Delete(x)") and not ns["writes"]("print(1)"))
check("文件名去掉不能用的字符", ns["safe_name"]("a/b:c*?. ") == "a_b_c__", ns["safe_name"]("a/b:c*?. "))
for n, c in ns["SAMPLES"]:
    compile("from __future__ import print_function, unicode_literals\n" + ns["norm"](c), n, "exec")
check("自带例子都能编译", True)
print("失败 %d" % bad)
sys.exit(bool(bad))
