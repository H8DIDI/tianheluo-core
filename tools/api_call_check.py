#!/usr/bin/env python3
"""Python 插件的 Revit 接口调用核对（不需要 Revit）：展开 # @include 后逐个调用看——
① DB.类型 / UI.类型、DB.类型.成员 在 2018~2026 里至少有一年存在（拼错名字）；
② 构造函数、静态方法、以及名字只在 Revit 接口里出现的实例方法，参数个数对得上（按各年份重载合并）。
各年份的差异看 tools/api_year_scan.py；这里只抓「哪一年都不对」的写法。

    python tools/api_call_check.py [插件id ...]      # 有问题时退出码 1
"""
import ast
import collections
import re
import sys

import api_year_scan as ys

# .NET / Python 里也有的方法名，实例调用时不核对个数
COMMON = {"Add", "Remove", "Insert", "Clear", "Contains", "Get", "Set", "Create", "Close", "Start", "Dispose", "ToString", "Equals",
          "Append", "Read", "Write", "Show", "Union", "Intersect", "Reverse", "Clone", "Save", "Load", "Print", "Split", "Join",
          "GetType", "GetHashCode", "GetValue", "Erase", "Move", "Reset", "Refresh", "Next", "IndexOf", "Item", "Update", "Delete", "Execute", "Invoke", "ShowDialog", "GetValues", "BeginInvoke"}
NS = {"Structure", "Architecture", "Mechanical", "Plumbing", "Electrical", "Events", "Analysis", "Selection", "IFC", "ExtensibleStorage",
      "Visual", "Fabrication", "Steel", "PointClouds", "DirectContext3D", "Lighting", "Macros", "ExternalService"}


def load():
    types, members = collections.defaultdict(set), collections.defaultdict(set)
    ctor, static, inst, base = collections.defaultdict(set), collections.defaultdict(set), collections.defaultdict(set), {}
    for y in ys.YEARS:
        for ln in ys.ensure_dump(y).read_text(encoding="utf-8").splitlines():
            k, _, r = ln.partition(" ")
            if k == "T":
                types[r.rsplit(".", 1)[-1].split("/")[-1]].add(y)
            elif k == "M":
                t, _, m = r.rpartition(".")
                members[t.rsplit(".", 1)[-1].split("/")[-1]].add(m)
            elif k == "C":
                t, n = r.rsplit("/", 1)
                ctor[t.rsplit(".", 1)[-1].split("/")[-1]].add(int(n))
            elif k == "B":
                a, b = r.split(" ", 1)
                base[a.rsplit(".", 1)[-1].split("/")[-1]] = b.rsplit(".", 1)[-1].split("/")[-1]
            elif k == "S":
                full, n, st, refs = r.rsplit("/", 3)
                t, _, m = full.rpartition(".")
                t = t.rsplit(".", 1)[-1].split("/")[-1]
                ns = set(range(int(n) - int(refs), int(n) + 1))      # out 参数在 IronPython 里可以不传
                (static[(t, m)] if st == "1" else inst[m]).update(ns)
                if st == "0":
                    static[(t, m)].update(x + 1 for x in ns)         # 类名.实例方法(对象, …)
    if not static:
        sys.exit("清单是旧格式：删掉 _apidiff/cache/api_*.txt 再跑")
    return types, members, ctor, static, inst, base


def chain(t, base):
    while t:
        yield t
        t = base.get(t)


def check(src, api):
    types, members, ctor, static, inst, base = api
    out = []

    def is_ns(n):
        return isinstance(n, ast.Name) and n.id in ("DB", "UI")
    for n in ast.walk(ast.parse(src)):
        if isinstance(n, ast.Attribute) and is_ns(n.value) and n.attr not in types and n.attr[0].isupper() and \
                n.attr not in NS:
            out.append((n.lineno, "没有这个类型 %s" % n.attr))
        if isinstance(n, ast.Attribute) and isinstance(n.value, ast.Attribute) and is_ns(n.value.value) and n.value.attr in types and n.value.attr not in NS:
            t = n.value.attr
            if not any(n.attr in members[c] for c in chain(t, base)) and t not in ("SpecTypeId", "BuiltInFailures") and n.attr not in ("ToString", "GetValues"):
                out.append((n.lineno, "%s 没有成员 %s" % (t, n.attr)))
        if isinstance(n, ast.Call) and not n.keywords and not any(isinstance(a, ast.Starred) for a in n.args):
            f, k = n.func, len(n.args)
            if isinstance(f, ast.Attribute):
                if is_ns(f.value) and f.attr in ctor and k not in ctor[f.attr] and k != 0:
                    out.append((n.lineno, "%s(...) 参数 %d 个，接口是 %s" % (f.attr, k, sorted(ctor[f.attr]))))
                elif isinstance(f.value, ast.Attribute) and is_ns(f.value.value):
                    ok = set()
                    for c in chain(f.value.attr, base):
                        ok |= static.get((c, f.attr), set())
                    if ok and k not in ok:
                        out.append((n.lineno, "%s.%s(...) 参数 %d 个，接口是 %s" % (f.value.attr, f.attr, k, sorted(ok))))
                elif f.attr in inst and f.attr not in COMMON and k not in inst[f.attr]:
                    out.append((n.lineno, ".%s(...) 参数 %d 个，接口是 %s" % (f.attr, k, sorted(inst[f.attr]))))
    return sorted(set(out))


def main():
    only = set(sys.argv[1:])
    api, bad = load(), 0
    for d in sorted(ys.SRC.iterdir()):
        f = d / "script.py"
        if not f.exists() or d.name.startswith("_") or (only and d.name not in only):
            continue
        src = re.sub(ys.INCLUDE_RE, lambda m: (ys.SRC / m.group(1)).read_text(encoding="utf-8").rstrip() + "\n", f.read_text(encoding="utf-8"))
        lines = src.splitlines()
        for ln, why in check(src, api):
            bad += 1
            print("%s:%d  %s   | %s" % (d.name, ln, why, lines[ln - 1].strip()[:90]))
    print("%d 处要看" % bad)
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
