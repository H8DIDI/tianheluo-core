"""打包客户用的宿主安装包 dist/THL-Host_<ver>.zip（解压后双击 安装.bat）。
三套：net472（Revit 2018~2024）、net8（Revit 2025.0~2025.4 / 2026.0~2026.4）、net10（Revit 2025.5+ / 2026.5+），安装程序自动选择。"""
import pathlib
import detzip
root = pathlib.Path(__file__).resolve().parent.parent
out = root / "dist/THL-Host.zip"
BUILDS = {"net8": "net8.0-windows", "net10": "net10.0-windows"}
# .NET Framework 版宿主（net472，Revit 2018~2024）在单独的项目里编译
BUILD_DIRS = {"net472": root / "THL.Host2020/bin/Release/net472"}
missing = [str(d / "THL.addin") for d in [root / "THL.Host/bin/Release" / t for t in BUILDS.values()] + list(BUILD_DIRS.values())
           if not (d / "THL.addin").exists()]
if missing:
    raise SystemExit("缺少宿主编译结果，先运行 python tools/build_all.py（会依次编 THL.Egg、THL.Host2020、THL.Host）：\n  " + "\n  ".join(missing))
with detzip.create(out) as z:
    for key, rel in [(k, root / "THL.Host/bin/Release" / t) for k, t in BUILDS.items()] + list(BUILD_DIRS.items()):
        detzip.write(z, rel / "THL.addin", f"{key}/THL.addin")
        for f in sorted(list(rel.glob("*.dll")) + list(rel.glob("THL.Egg.exe")) + list(rel.glob("*.deps.json"))):
            detzip.write(z, f, f"{key}/THL/{f.name}")
        lib = rel / "lib"
        for f in sorted(lib.rglob("*")):
            if f.is_file() and "__pycache__" not in f.parts and "ensurepip" not in f.relative_to(lib).parts:
                detzip.write(z, f, f"{key}/THL/lib/{f.relative_to(lib).as_posix()}")
        # AI 端口（MCP）的 Python 服务端脚本，随宿主一起装到 THL\mcp-server
        srv = rel / "mcp-server"
        for f in sorted(srv.rglob("*")) if srv.exists() else []:
            if f.is_file() and "__pycache__" not in f.parts:
                detzip.write(z, f, f"{key}/THL/mcp-server/{f.relative_to(srv).as_posix()}")
    for n in ("install.bat", "install.ps1", "uninstall.bat", "uninstall.ps1", "README.txt"): detzip.write(z, root / "setup" / n, n)
print(out.name, round(out.stat().st_size / 1024 / 1024, 1), "MB")
