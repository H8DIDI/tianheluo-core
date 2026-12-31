"""一键构建：编译彩蛋程序、宿主（.NET Framework 4.7.2 + .NET 8 + .NET 10）与 C# 插件 → 签名 → 打包全部插件 → 宿主安装包 → 网站商店清单。
用法：python tools/build_all.py [--deploy] [--sign]
  --deploy  把 .NET 10 版宿主复制到本机 Revit（需先关闭 Revit）
  --sign    用 didi 证书（颁发者 tianheluo.com）给 DLL 签名。
            注意：自签名证书不被 Windows/Revit 信任，Revit 会提示"签名无效"，所以默认不签名；
            只有该证书已加入受信任的根证书和受信任的发布者，或换成正规机构颁发的证书时才使用。"""
import os, pathlib, shutil, subprocess, sys

root = pathlib.Path(__file__).resolve().parent.parent
env = dict(os.environ, PYTHONIOENCODING="utf-8")


def run(cmd, cwd=root, **kw):
    print("\n>>", " ".join(str(c) for c in cmd))
    r = subprocess.run(cmd, cwd=cwd, env=env, **kw)
    if r.returncode != 0:
        sys.exit(f"失败（退出码 {r.returncode}）")


# 1) 编译（先清掉上次的输出，避免残留已签名的 DLL）
for d in [root / "THL.Egg", root / "THL.Host2020", root / "THL.Host", *(root / "plugins").glob("*")]:
    for sub in ("bin", "obj"):
        shutil.rmtree(d / sub, ignore_errors=True)
shutil.rmtree(root / "_deploytest", ignore_errors=True)
# 顺序和 .github/workflows/build-host.yml 一致：彩蛋程序先编（两套宿主编译时会把它拷进输出目录），
# 再编 Revit 2018~2024 的 net472 宿主（make_installer.py 要打进安装包，以前漏编会报找不到 THL.Host2020\...\THL.addin），
# 最后编 Revit 2025/2026 的 net8 + net10 宿主。
run(["dotnet", "build", "THL.Egg.csproj", "-c", "Release", "-nologo"], cwd=root / "THL.Egg")
run(["dotnet", "build", "THL.Host2020.csproj", "-c", "Release", "-nologo"], cwd=root / "THL.Host2020")
run(["dotnet", "build", "-c", "Release", "-p:RevitAddinsDir=" + str(root / "_deploytest")], cwd=root / "THL.Host")
for proj in ("well-depth", "schedule-excel", "plan-batch", "tag-check", "duct-snap", "duct-route", "mep-hop", "mep-detour", "mep-bundle", "mep-outline", "mep-corridor", "mep-break", "mep-restore", "mep-clash", "mep-continuity", "bank-hop", "bank-detour", "bank-break", "bank-restore", "bank-clash", "mep-opening", "batch-upgrade", "dim-split-merge", "auto-save", "line-build", "grid-tools", "wall-kit", "elem-split", "place-batch", "stair-quick", "elem-locate", "mat-paint", "pattern-maker", "conc-face", "model-cleanup", "clash-any", "family-rename", "stud-frame", "sweep-build", "curtain-sort", "text-3d", "room-unfold", "slab-slope", "size-types", "weight-cg", "mep-align", "mep-end", "fitting-insert", "mep-net", "insul-batch", "mep-iso", "bank-build", "cable-3d", "circuit-kit", "panel-sld", "coverage", "rebar-list", "stair-rebar", "truss-build", "steel-detail", "cut-list", "pit-earth", "boq-code", "topo-fit", "cloud-tools", "geo-import", "strata-model", "pipe-hydraulic", "duct-size", "hvac-load", "lux-calc", "elec-calc", "sprinkler-calc", "struct-check", "joint-calc", "wall-thermal", "sun-study", "egress-check", "room-acoustic", "fire-kit", "mep-optimize", "scaffold", "form-shore", "tower-crane", "site-layout", "form-panel", "precast-split", "precast-rate", "panel-nest", "truck-load", "pingfa-mark", "sim-4d", "quota-price", "door-win-maker", "cabinet-maker", "profile-maker", "sel-to-family", "plan-gen", "parking-gen", "arch-maker", "plant-list", "unit-plan", "curtain-elev", "lowvolt-diagram", "asset-list", "mesh-export", "pdf-place", "ppt-export", "view-anim", "pano-360", "struct-link", "param-formula", "class-code", "sheet-track", "text-check", "anno-clash", "dim-3d", "line-text", "anno-size", "schedule-print", "live-watch", "central-kit", "view-hud", "option-views", "view-boxes", "outline-fill", "ui-kit", "schema-scan", "journal-read", "model-shell", "fab-kit", "ai-kit"):
    run(["dotnet", "build", "-c", "Release"], cwd=root / "plugins" / proj)

# 2) 签名（可选，默认不签：见上面的说明）
if "--sign" in sys.argv:
    run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(root / "tools" / "sign.ps1")])
else:
    print("(unsigned build: publisher info stays in file properties and the .addin manifest)")

# 3) 打包
for f in (root / "dist").glob("*.thlp"):
    f.unlink()
for script in ("pack.py", "pack_python.py", "pack_sendit.py", "pack_community.py", "export_sources.py", "make_installer.py", "make_host_release.py", "build_site.py", "build_ai.py"):
    run([sys.executable, str(root / "tools" / script)])

# 4) 部署签名后的 .NET 10 版到本机 Revit（可选）
if "--deploy" in sys.argv:
    src = root / "THL.Host/bin/Release/net10.0-windows"
    addins = pathlib.Path(os.environ["APPDATA"]) / "Autodesk/Revit/Addins/2026"
    dest = addins / "THL"
    if dest.exists():
        shutil.rmtree(dest)
    dest.mkdir(parents=True)
    shutil.copy(src / "THL.addin", addins / "THL.addin")
    for f in list(src.glob("*.dll")) + list(src.glob("*.deps.json")) + list(src.glob("*.pdb")):
        shutil.copy(f, dest / f.name)
    shutil.copytree(src / "lib", dest / "lib")
    print("\n已部署到", dest)
print("\n全部完成")
