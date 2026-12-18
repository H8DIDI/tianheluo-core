#!/usr/bin/env python3
"""Python 插件多版本接口扫描：脚本（展开 # @include 后）用到的 Revit 类型 / 成员，在 Revit 2018~2026 哪些年份里没有。

    python tools/api_year_scan.py                 # 扫 python-src 下全部插件
    python tools/api_year_scan.py well-sheets     # 只扫指定插件

API 清单：从 NuGet 下载各年份的 RevitAPI / RevitAPIUI 引用包（Nice3point.Revit.Api.*，每年取最早的小版本），
用 tools/refcheck --dump 导出成 _apidiff/cache/api_<年份>.txt（缓存，不进仓库；版本同 plugins/Directory.Build.props）。不需要本机装 Revit。

报出来的不一定都是问题：很多是已经用 hasattr / try 按「接口在不在」降级的写法（比如 _shared/compat.py 里的），
要逐条看上下文；没有降级、又在插件适用年份里缺的，才要改（改法见 _shared/compat.py 的 thl_* 帮手）。
这是字面匹配：.Value 这种到处都有的成员名查不出来（ElementId.Value 2024 才有），统一用 thl_eid(x)，
tests/test_python_plugins.py 会拦直接写 .Id.Value 的。
"""
import collections
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "python-src"
CACHE = ROOT / "_apidiff" / "cache"
YEARS = list(range(2018, 2027))
sys.path.insert(0, str(ROOT / "tools"))
import check_plugin_years   # noqa: E402  （按 plugins/Directory.Build.props 里的版本取各年份 RevitAPI）
# 和 Revit 无关、只是同名的常见 .NET / WinForms 成员，不报
NOISE = {"BuiltInCategory", "ShowDialog", "MinimumWidth", "FileName", "Combine", "Frame", "Graphics", "Dimension", "YesNo"}
INCLUDE_RE = re.compile(r"^# @include (\S+)\s*$", re.M)


def ensure_dump(year):
    out = CACHE / f"api_{year}.txt"
    if not out.exists():
        dlls = check_plugin_years.api_dlls(year)
        subprocess.run(["dotnet", "run", "--project", str(ROOT / "tools" / "refcheck"), "-c", "Release", "--", "--dump", str(out), *dlls], check=True)
    return out


def load():
    mem, typ, by_type = {}, {}, {}
    for y in YEARS:
        ms, ts, bt = set(), set(), collections.defaultdict(set)
        for ln in ensure_dump(y).read_text(encoding="utf-8").splitlines():
            k, _, r = ln.partition(" ")
            if k == "T":
                ts.add(r.rsplit(".", 1)[-1].split("/")[-1])
            elif k == "M":
                t, _, m = r.rpartition(".")
                ms.add(m)
                bt[t.rsplit(".", 1)[-1].split("/")[-1]].add(m)
        mem[y], typ[y], by_type[y] = ms, ts, bt
    return mem, typ, by_type


def span(ys):
    return f"{ys[0]}-{ys[-1]}" if ys == list(range(ys[0], ys[-1] + 1)) else ",".join(map(str, ys))


def main():
    only = set(sys.argv[1:])
    mem, typ, by_type = load()
    all_m, all_t = set().union(*mem.values()), set().union(*typ.values())
    for d in sorted(SRC.iterdir()):
        f = d / "script.py"
        if not f.exists() or (only and d.name not in only):
            continue
        text = INCLUDE_RE.sub(lambda m: (SRC / m.group(1)).read_text(encoding="utf-8").rstrip() + "\n", f.read_text(encoding="utf-8"))
        hits = collections.defaultdict(list)
        for i, line in enumerate(text.splitlines(), 1):
            code = "" if line.lstrip().startswith("#") else line.split(" #")[0]
            for t, m in re.findall(r"(?=\b([A-Z]\w+)\.([A-Za-z_]\w*))", code):
                if t in all_t:
                    miss = [y for y in YEARS if t not in typ[y]]
                    if miss:
                        hits[(t, tuple(miss))].append(i)
                    elif any(m in by_type[y][t] for y in YEARS):
                        miss = [y for y in YEARS if m not in by_type[y][t]]
                        if miss:
                            hits[(f"{t}.{m}", tuple(miss))].append(i)
            for m in re.findall(r"\.([A-Za-z_]\w*)\s*[\(\[=,\)\s:.]", code + " "):
                if m in all_m and m not in NOISE:
                    miss = [y for y in YEARS if m not in mem[y]]
                    if miss:
                        hits[(m, tuple(miss))].append(i)
        print(f"## {d.name}" + ("" if hits else "  （没有缺接口的写法）"))
        for (name, miss), lines in sorted(hits.items()):
            print(f"   {name:45} 缺 {span(list(miss)):10} 行 {','.join(map(str, lines[:10]))}")


if __name__ == "__main__":
    main()
