#!/usr/bin/env python3
"""打包「在线运行时包」：把 pyrevit 兼容层做成签名小包，不发新宿主就能更新它（宿主 hostApi 2 起支持）。

用法：python tools/pack_runtime.py <版本号，如 1.0.1>
  1. 取 THL.Host/pyrevit_shim.py（以及 runtime/pylib/ 里的共用库，如果有），打成 dist/thl-runtime_<版本>.thlp 并签名；
  2. 打印要加进网站 plugins.json、plugins2020.json 顶层的 settings.runtime。
撤回：把 settings.runtime 改回旧版本，或整段删掉（宿主就用内置的那份）。插件中心下次刷新清单后生效，已打开过的插件从下次运行起生效。
兼容要求：包要同时能在 IronPython 3.4 + Revit 2018~最新版运行；用到新宿主才有的 PyBridge 接口时，提高 HOST_API。
"""
import hashlib
import json
import pathlib
import re
import sys

import detzip
import thl_sign

ROOT = pathlib.Path(__file__).resolve().parent.parent
HOST_API = 2


def build(version, out_dir=ROOT / "dist"):
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise SystemExit("版本号要写成 1.0.1 这样")
    out_dir.mkdir(exist_ok=True)
    pkg = out_dir / f"thl-runtime_{version}.thlp"
    files = {"pylib/pyrevit/__init__.py": (ROOT / "THL.Host/pyrevit_shim.py").read_bytes()}
    extra = ROOT / "runtime" / "pylib"
    for f in sorted(extra.rglob("*.py")) if extra.exists() else []:
        files["pylib/" + f.relative_to(extra).as_posix()] = f.read_bytes()
    for name, data in files.items():
        compile(data, name, "exec")   # 语法错误不许出包
    manifest = {"id": "thl-runtime", "name": "天河落在线运行时", "version": version, "hostApi": HOST_API, "type": "runtime"}
    tmp = out_dir / "_runtime_src"
    with detzip.create(pkg) as z:
        for name, data in [("plugin.json", json.dumps(manifest, ensure_ascii=False, indent=2).encode("utf-8")), *files.items()]:
            f = tmp / name
            f.parent.mkdir(parents=True, exist_ok=True)
            f.write_bytes(data)
            detzip.write(z, f, name)
    import shutil
    shutil.rmtree(tmp)
    thl_sign.sign_thlp(pkg)
    return pkg


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    v = sys.argv[1]
    p = build(v)
    print(p, p.stat().st_size)
    print(json.dumps({"settings": {"runtime": {"version": v, "hostApi": HOST_API, "download": f"/dl/{p.name}",
                                               "sha256": hashlib.sha256(p.read_bytes()).hexdigest()}}}, ensure_ascii=False, indent=2))
