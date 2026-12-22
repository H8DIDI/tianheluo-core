"""把本次构建好的宿主发布到网站目录（只写文件，不提交、不推送）。

用法：python tools/release_host.py <网站仓库目录> [--from-zip dist/THL-Host.zip]
  --from-zip：更新包直接取自安装包 zip 里的三套文件（让网站上的更新包与 GitHub Release 里的安装包完全一致，用 CI 构建的 zip 时使用）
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
args = [a for a in sys.argv[1:]]
FROM_ZIP = None
if "--from-zip" in args:
    i = args.index("--from-zip")
    FROM_ZIP = pathlib.Path(args[i + 1])
    del args[i:i + 2]
if len(args) != 1:
    raise SystemExit(__doc__)
SITE = pathlib.Path(args[0])
if FROM_ZIP:
    import tempfile
    import zipfile
    _tmp = pathlib.Path(tempfile.mkdtemp(prefix="thl-release-"))
    zipfile.ZipFile(FROM_ZIP).extractall(_tmp)

version = re.search(r"<InformationalVersion>([\d.]+)</InformationalVersion>",
                    (ROOT / "THL.Host/THL.Host.csproj").read_text(encoding="utf-8")).group(1)
notes = (ROOT / "docs/host_notes.txt").read_text(encoding="utf-8").strip().split("\n\n")[0].replace("\r", "").replace("\n", " ")
today = datetime.date.today().isoformat()


def src_dirs(key: str, local_rel: pathlib.Path):
    """返回 (放 dll 和 lib 的目录, THL.addin 路径)：来自本机编译输出，或来自安装包 zip"""
    if FROM_ZIP:
        return _tmp / key / "THL", _tmp / key / "THL.addin"
    return local_rel, local_rel / "THL.addin"


def update_pkg(rel: pathlib.Path, dest: pathlib.Path, addin: pathlib.Path):
    with detzip.create(dest) as z:
        detzip.write(z, addin, "THL.addin")
        for f in sorted(list(rel.glob("*.dll")) + list(rel.glob("THL.Egg.exe")) + list(rel.glob("*.deps.json"))):
            detzip.write(z, f, f"THL/{f.name}")
        lib = rel / "lib"
        for f in sorted(lib.rglob("*")):
            if f.is_file() and "__pycache__" not in f.parts and "ensurepip" not in f.relative_to(lib).parts:
                detzip.write(z, f, f"THL/lib/{f.relative_to(lib).as_posix()}")
        # AI 端口（MCP）的 Python 服务端脚本，随宿主一起装到 THL\mcp-server
        srv = rel / "mcp-server"
        for f in sorted(srv.rglob("*")) if srv.exists() else []:
            if f.is_file() and "__pycache__" not in f.parts:
                detzip.write(z, f, f"THL/mcp-server/{f.relative_to(srv).as_posix()}")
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
    rel, addin = src_dirs(key, ROOT / "THL.Host/bin/Release" / tfm)
    sha, size = update_pkg(rel, d / name, addin)
    assets[key] = {"url": f"/api/dl/host-{key}", "file": f"/dl/host/{name}", "sha256": sha, "size": size}
    print(name, size, sha[:16])

# ---- Revit 2018~2024（net472）----
d2 = SITE / "dl" / "host2020"
fresh(d2)
name2 = f"THL-Host-net472_{version}.zip"
rel2, addin2 = src_dirs("net472", ROOT / "THL.Host2020/bin/Release/net472")
sha2, size2 = update_pkg(rel2, d2 / name2, addin2)
print(name2, size2, sha2[:16])

# ---- 安装包 ----
# 留着网站上现在这一版的安装程序，新版有问题时用户能装回去（install.html「怎么退回上一版」指向它，发版后把链接改成这个文件名）
setup_name = f"THL-Setup_{version}.exe"
prev = pathlib.Path(json.loads((SITE / "host.json").read_text(encoding="utf-8")).get("setup", {}).get("file", "")).name
for old in (SITE / "dl").glob("THL-Setup*.exe"):
    if old.name != prev or prev == setup_name:
        old.unlink()
shutil.copy(ROOT / "dist/THL-Setup.exe", SITE / "dl" / setup_name)
shutil.copy(ROOT / "dist/THL-Host.zip", SITE / "dl" / "THL-Host.zip")

common = {"version": version, "released": today, "notes": notes}
host = dict(common, assets=assets, installer={"file": "/dl/THL-Host.zip"}, setup={"file": f"/dl/{setup_name}"})
host2020 = dict(common, assets={"net472": {"url": "/api/dl/host2020-net472", "file": f"/dl/host2020/{name2}", "sha256": sha2, "size": size2}},
                installer={"file": "/dl/THL-Host.zip"}, setup={"file": f"/dl/{setup_name}"})
(SITE / "host.json").write_text(json.dumps(host, ensure_ascii=False, indent=2), encoding="utf-8")
(SITE / "host2020.json").write_text(json.dumps(host2020, ensure_ascii=False, indent=2), encoding="utf-8")
print("host.json / host2020.json ->", version, "; setup", setup_name)
