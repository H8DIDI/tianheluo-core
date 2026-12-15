"""把本次构建好的宿主发布到网站目录（只写文件，不提交、不推送）。

用法：python tools/release_host.py <网站仓库目录>
前提：已编译 THL.Egg / THL.Host2020 / THL.Host（Release），并跑过 tools/make_installer.py 与 tools/make_setup_exe.py --local。
生成：
  dl/host/THL-Host-net8_<v>.zip、THL-Host-net10_<v>.zip   （Revit 2025/2026 自更新包）
  dl/host2020/THL-Host-net472_<v>.zip                      （Revit 2018~2024 自更新包）
  host.json、host2020.json                                  （版本、说明、SHA256；host.json 里 setup 指向安装程序）
  dl/THL-Host.zip、dl/THL-Setup_<v>.exe                    （安装包；文件名带版本号，避免 CDN 缓存旧文件）
版本号唯一来源：THL.Host/THL.Host.csproj 的 <InformationalVersion>；更新说明：docs/host_notes.txt 第一段。
"""
import datetime
import hashlib
import json
import pathlib
import re
import shutil
import sys

import detzip

ROOT = pathlib.Path(__file__).resolve().parent.parent
if len(sys.argv) != 2:
    raise SystemExit(__doc__)
SITE = pathlib.Path(sys.argv[1])

version = re.search(r"<InformationalVersion>([\d.]+)</InformationalVersion>",
                    (ROOT / "THL.Host/THL.Host.csproj").read_text(encoding="utf-8")).group(1)
notes = (ROOT / "docs/host_notes.txt").read_text(encoding="utf-8").strip().split("\n\n")[0].replace("\r", "").replace("\n", " ")
today = datetime.date.today().isoformat()


def update_pkg(rel: pathlib.Path, dest: pathlib.Path):
    with detzip.create(dest) as z:
        detzip.write(z, rel / "THL.addin", "THL.addin")
        for f in sorted(list(rel.glob("*.dll")) + list(rel.glob("THL.Egg.exe")) + list(rel.glob("*.deps.json"))):
            detzip.write(z, f, f"THL/{f.name}")
        lib = rel / "lib"
        for f in sorted(lib.rglob("*")):
            if f.is_file() and "__pycache__" not in f.parts:
                detzip.write(z, f, f"THL/lib/{f.relative_to(lib).as_posix()}")
    data = dest.read_bytes()
    return hashlib.sha256(data).hexdigest(), len(data)


def fresh(d: pathlib.Path):
    if d.exists():
        shutil.rmtree(d)
    d.mkdir(parents=True)


# ---- Revit 2025 / 2026（net8 + net10）----
d = SITE / "dl" / "host"
fresh(d)
assets = {}
for key, tfm in {"net8": "net8.0-windows", "net10": "net10.0-windows"}.items():
    name = f"THL-Host-{key}_{version}.zip"
    sha, size = update_pkg(ROOT / "THL.Host/bin/Release" / tfm, d / name)
    assets[key] = {"url": f"/api/dl/host-{key}", "file": f"/dl/host/{name}", "sha256": sha, "size": size}
    print(name, size, sha[:16])

# ---- Revit 2018~2024（net472）----
d2 = SITE / "dl" / "host2020"
fresh(d2)
name2 = f"THL-Host-net472_{version}.zip"
sha2, size2 = update_pkg(ROOT / "THL.Host2020/bin/Release/net472", d2 / name2)
print(name2, size2, sha2[:16])

# ---- 安装包 ----
for old in (SITE / "dl").glob("THL-Setup*.exe"):
    old.unlink()
setup_name = f"THL-Setup_{version}.exe"
shutil.copy(ROOT / "dist/THL-Setup.exe", SITE / "dl" / setup_name)
shutil.copy(ROOT / "dist/THL-Host.zip", SITE / "dl" / "THL-Host.zip")

common = {"version": version, "released": today, "notes": notes}
host = dict(common, assets=assets, installer={"file": "/dl/THL-Host.zip"}, setup={"file": f"/dl/{setup_name}"})
host2020 = dict(common, assets={"net472": {"url": "/api/dl/host2020-net472", "file": f"/dl/host2020/{name2}", "sha256": sha2, "size": size2}},
                installer={"file": "/dl/THL-Host.zip"}, setup={"file": f"/dl/{setup_name}"})
(SITE / "host.json").write_text(json.dumps(host, ensure_ascii=False, indent=2), encoding="utf-8")
(SITE / "host2020.json").write_text(json.dumps(host2020, ensure_ascii=False, indent=2), encoding="utf-8")
print("host.json / host2020.json ->", version, "; setup", setup_name)
