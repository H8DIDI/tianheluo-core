#!/usr/bin/env python3
"""宿主多版本编译核对：对着本机每个 Revit 年份的 RevitAPI 各编一遍宿主，确认用到的接口在每个年份都在。

    python tools/check_host_years.py              # 2018~2024（net472 那套）+ 2025/2026（net8/net10 那套）
    python tools/check_host_years.py 2019 2023    # 只核对指定年份

发布用的产物不变：net472 对着 2018 编（THL.Host2020/bin/Release/net472），net8 对着 2025（NuGet 包），net10 对着本机 2025（2025.5，.NET 10）。
这里的核对产物输出到 _hostcheck/<年份>，不影响发布产物。本机没装的年份跳过。
"""
import pathlib, subprocess, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "_hostcheck"
FX_YEARS = list(range(2018, 2025))


def dotnet10(year: int) -> bool:
    """本机这个年份的 Revit 跑的是不是 .NET 10（2025.5+ / 2026.5+）。"""
    cfg = pathlib.Path(rf"C:\Program Files\Autodesk\Revit {year}\AddInJournalEngine.runtimeconfig.json")
    return cfg.exists() and '"net10' in cfg.read_text(encoding="utf-8", errors="ignore")


def build(year: int) -> bool:
    api = pathlib.Path(rf"C:\Program Files\Autodesk\Revit {year}\RevitAPI.dll")
    if not api.exists():
        print(f"  {year}: 本机没装，跳过")
        return True
    if year <= 2024:
        cmd = ["dotnet", "build", str(ROOT / "THL.Host2020/THL.Host2020.csproj"), "-c", "Release", "-nologo",
               f"-p:RevitVersion={year}"] + (["-p:ResolveAssemblyReferenceIgnoreTargetFrameworkAttributeVersionMismatch=true"] if year >= 2021 else []) + ["-o", str(OUT / str(year)),
               f"-p:IntermediateOutputPath={OUT / ('obj' + str(year))}\\"]
    else:
        # net8 / net10 那套：对着本机这个年份的 RevitAPI 编（.NET 10 的 Revit 编 net10，否则 net8；只为核对接口）
        cmd = ["dotnet", "build", str(ROOT / "THL.Host/THL.Host.csproj"), "-c", "Release", "-nologo", "-f", "net10.0-windows" if dotnet10(year) else "net8.0-windows",
               f"-p:RevitInstallDir=C:\\Program Files\\Autodesk\\Revit {year}", "-p:THLCheckLocalApi=1",
               "-o", str(OUT / str(year)), f"-p:IntermediateOutputPath={OUT / ('obj' + str(year))}\\"]
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace")
    errs = [l for l in r.stdout.splitlines() if " error " in l]
    ok = r.returncode == 0
    print(f"  {year}: {'通过' if ok else '失败'}" + ("" if ok else "\n    " + "\n    ".join(sorted(set(errs))[:20])))
    return ok


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    years = [int(a) for a in sys.argv[1:]] or FX_YEARS + [2025, 2026]
    print("宿主多版本编译核对：")
    bad = [y for y in years if not build(y)]
    print("全部通过" if not bad else f"失败：{bad}")
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
