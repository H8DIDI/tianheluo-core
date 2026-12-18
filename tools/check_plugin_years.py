#!/usr/bin/env python3
"""C# 插件多版本编译核对：用 NuGet 上 Revit 2018~2026 各年份的 RevitAPI，把 plugins/ 下每个插件各编一遍。

    python tools/check_plugin_years.py                   # 全部插件 × 2018~2026
    python tools/check_plugin_years.py bank-break 2019   # 只核对指定插件 / 年份（参数里 4 位数字当年份，其余当插件 id）

2018~2024 按 .NET Framework 4.7.2 编（与发布给 2020 宿主的那套同源码、同条件编译），2025/2026 按 .NET 8 编。
不需要本机装 Revit（云端 / CI 也能跑）；产物在 plugins/<id>/bin_check、obj_check，不影响发布产物。
某个年份编不过 = 这份源码在那个年份的 Revit 里会缺接口（运行时会 MissingMethodException），要先补兼容写法再标这个年份。
第二步「二进制核对」（tools/refcheck）：发布用的是 net472 一个 DLL 跑 2018~2024、net8 一个 DLL 跑 2025/2026，
光源码能编过还不够（同一行代码对着不同年份可能绑到不同的重载）。所以再拿「对着 2020 编出的 net472 DLL」逐条核对它引用的
Revit 类型/成员（名字 + 签名）在 2018~2024 每个年份里都在，「对着 2026 编出的 net8 DLL」在 2025 里都在。
结果写到 _apidiff/plugin_years.json。
"""
import json
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
YEARS = list(range(2018, 2027))


def build(d: pathlib.Path, year: int):
    r = subprocess.run(["dotnet", "build", "-c", "Release", f"-p:RevitCheck={year}", "-v:q", "-nologo"],
                       cwd=d, capture_output=True, text=True, encoding="utf-8", errors="replace")
    errs = sorted({re.sub(r"\s*\[[^\]]*\]$", "", ln.strip()).replace(str(ROOT) + "/", "").replace(str(ROOT) + "\\", "")
                   for ln in r.stdout.splitlines() if ": error " in ln})
    return r.returncode == 0, errs


REFCHECK = ROOT / "tools" / "refcheck"
NUGET = pathlib.Path.home() / ".nuget" / "packages"


def nice_ver(year: int) -> str:
    """plugins/Directory.Build.props 里该年份用的 NuGet RevitAPI 版本（每年取最早的小版本）。"""
    props = (ROOT / "plugins" / "Directory.Build.props").read_text(encoding="utf-8")
    return re.search(rf"'=='{year}'\">([\d.]+)<", props).group(1)


def api_dlls(year: int):
    """该年份 RevitAPI / RevitAPIUI 的路径：先找 NuGet 缓存，没有就从 nuget.org 下载到 _apidiff/cache/<年份>/。"""
    ver = nice_ver(year)
    out = []
    for name in ("RevitAPI", "RevitAPIUI"):
        hits = sorted((NUGET / f"nice3point.revit.api.{name.lower()}" / ver / "ref").glob(f"*/{name}.dll"))
        if not hits:
            dst = ROOT / "_apidiff" / "cache" / ver / f"{name}.dll"
            if not dst.exists():
                import io, urllib.request, zipfile
                url = f"https://api.nuget.org/v3-flatcontainer/nice3point.revit.api.{name.lower()}/{ver}/nice3point.revit.api.{name.lower()}.{ver}.nupkg"
                z = zipfile.ZipFile(io.BytesIO(urllib.request.urlopen(url, timeout=120).read()))
                member = next(n for n in z.namelist() if n.startswith("ref/") and n.endswith(f"/{name}.dll"))
                dst.parent.mkdir(parents=True, exist_ok=True)
                dst.write_bytes(z.read(member))
            hits = [dst]
        out.append(str(hits[0]))
    return out


def refcheck(dll: pathlib.Path, year: int):
    apis = api_dlls(year)
    if apis is None or not dll.exists():
        return ["（没找到 %s 或 %d 的 API，跳过二进制核对）" % (dll.name, year)]
    r = subprocess.run(["dotnet", "run", "--project", str(REFCHECK), "-c", "Release", "--", str(dll), *apis],
                       capture_output=True, text=True, encoding="utf-8", errors="replace")
    return [ln for ln in r.stdout.splitlines() if ln.startswith("缺")] or ([] if r.returncode == 0 else [r.stdout[-500:] + r.stderr[-500:]])


def main():
    args = sys.argv[1:]
    years = [int(a) for a in args if re.fullmatch(r"20\d\d", a)] or YEARS
    ids = [a for a in args if not re.fullmatch(r"20\d\d", a)]
    dirs = [mf.parent for mf in sorted((ROOT / "plugins").glob("*/plugin.json")) if not ids or mf.parent.name in ids]
    res = {}
    for d in dirs:
        res[d.name] = {}
        for y in years:
            ok, errs = build(d, y)
            res[d.name][y] = errs
            print(f"{d.name:16} {y} {'OK' if ok else '编译失败 %d 条' % len(errs)}")
            for e in errs[:8]:
                print("    ", e)
    # 第二步：二进制核对（只在两种发布产物都编出来时做）
    if set(years) >= {2020, 2026}:
        for d in dirs:
            m = json.loads((d / "plugin.json").read_text(encoding="utf-8-sig"))
            fx = d / "bin_check" / "2020" / "Release" / "net472" / m["dll"]
            n8 = d / "bin_check" / "2026" / "Release" / "net8.0-windows" / m["dll"]
            for dll, ys in ((fx, [y for y in years if y <= 2024 and y != 2020]), (n8, [y for y in years if y == 2025])):
                for y in ys:
                    miss = refcheck(dll, y)
                    if miss:
                        res[d.name][y] = res[d.name].get(y, []) + ["[二进制] " + x for x in miss]
                    print(f"{d.name:16} {y} 二进制核对 {'OK' if not miss else '缺 %d 项' % len(miss)}")
                    for e in miss[:8]:
                        print("    ", e)
    out = ROOT / "_apidiff" / "plugin_years.json"
    out.write_text(json.dumps(res, ensure_ascii=False, indent=1), encoding="utf-8")
    bad = {k: [y for y, e in v.items() if e] for k, v in res.items()}
    bad = {k: v for k, v in bad.items() if v}
    print("\n全部通过" if not bad else "\n有年份编不过：" + json.dumps(bad, ensure_ascii=False))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
