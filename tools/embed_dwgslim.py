"""编译 dwgslim（AutoCAD 后台瘦身命令 THLSLIM），把两份 DLL 以 base64 写进 python-src/_shared/dwgslim_bin.py，
供「一键导出图纸 DWG」（export-dwg）用 `# @include _shared/dwgslim_bin.py` 内联（Python 插件包只有一个 script.py）。
  DWGSLIM_B64   = net8.0-windows（AutoCAD 2025 及以上）
  DWGSLIM48_B64 = net48（AutoCAD 2018~2024）
用法：python tools/embed_dwgslim.py   （改了 dwgslim/*.cs 之后运行，再打包）"""
import base64
import hashlib
import pathlib
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
PROJ = ROOT / "dwgslim"
OUT = ROOT / "python-src" / "_shared" / "dwgslim_bin.py"
DLLS = {"": PROJ / "bin" / "Release" / "net8.0-windows" / "ThlDwgSlim.dll",
        "48": PROJ / "bin" / "Release" / "net48" / "ThlDwgSlim.dll"}

r = subprocess.run(["dotnet", "build", str(PROJ), "-c", "Release", "-v", "q"], capture_output=True, text=True, encoding="utf-8", errors="replace")
if r.returncode != 0:
    sys.exit("dwgslim build failed:\n" + r.stdout[-3000:] + r.stderr[-2000:])
parts = ["# -*- coding: utf-8 -*-\n",
         "# 由 tools/embed_dwgslim.py 生成，不要手改。源码：dwgslim/Slim.cs（命令 THLSLIM）\n",
         "# DWGSLIM_*：AutoCAD 2025+（.NET 8）；DWGSLIM48_*：AutoCAD 2018~2024（.NET Framework 4.8）\n"]
for suffix, dll in DLLS.items():
    data = dll.read_bytes()
    b64 = base64.b64encode(data).decode("ascii")
    body = "\n".join('    "%s"' % b64[i:i + 100] for i in range(0, len(b64), 100))
    parts.append("DWGSLIM%s_SHA = '%s'\n" % (suffix, hashlib.sha256(data).hexdigest()[:16]))
    parts.append("DWGSLIM%s_B64 = (\n%s\n)\n" % (suffix, body))
    print("%s %d bytes" % (dll.parent.name, len(data)))
OUT.write_text("".join(parts), encoding="utf-8", newline="\n")
print("->", OUT)
