"""把 dist/THL-Host.zip（含 net8 / net10 / net472 三套）解开到 setup/inno/payload/builds，供 Inno Setup 打包。
用法：先 python tools/make_installer.py，再 python tools/stage_inno_payload.py，最后 iscc setup/inno/THL-Setup.iss"""
import pathlib
import shutil
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
src = ROOT / "dist" / "THL-Host.zip"
dst = ROOT / "setup" / "inno" / "payload" / "builds"
if dst.parent.exists():
    shutil.rmtree(dst.parent)
dst.mkdir(parents=True)
with zipfile.ZipFile(src) as z:
    for n in z.namelist():
        top = n.split("/")[0]
        if top in ("net8", "net10", "net472"):
            z.extract(n, dst)
for b in ("net8", "net10", "net472"):
    assert (dst / b / "THL" / "THL.Host.dll").exists(), f"{b} 缺 THL.Host.dll"
    assert (dst / b / "THL.addin").exists(), f"{b} 缺 THL.addin"
print("payload ->", dst)
