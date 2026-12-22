"""给 AutoCAD 宿主测试准备一个本地网站目录：线上的 pluginsacad.json 和插件包、线上发布过的 0.1.0 宿主包，加上刚构建的宿主。

用法：python tests/AcadHostTest/fetch_site.py <目录> [dist-acad]
"""
import hashlib
import json
import pathlib
import re
import sys
import urllib.request

RAW = "https://raw.githubusercontent.com/H8DIDI/tianheluo-web/main"
OLD = "/dl/acad/THL-Acad-Host_0.1.0.zip"
OLD_SHA = "ee76cba9c57865279f327a1e7f637613faa6554f0f445ce618e648dfc9d0cb37"
ROOT = pathlib.Path(__file__).resolve().parents[2]


def get(path):
    with urllib.request.urlopen(RAW + path, timeout=60) as r:
        return r.read()


def main():
    site = pathlib.Path(sys.argv[1])
    dist = pathlib.Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "dist-acad"
    (site / "dl" / "acad").mkdir(parents=True, exist_ok=True)
    text = get("/pluginsacad.json")
    (site / "pluginsacad.json").write_bytes(text)
    for p in json.loads(text)["plugins"]:
        (site / p["download"].lstrip("/")).write_bytes(get(p["download"]))
    old = get(OLD)
    if hashlib.sha256(old).hexdigest() != OLD_SHA:
        raise SystemExit("线上的 0.1.0 宿主包变了")
    (site / OLD.lstrip("/")).write_bytes(old)
    ver = re.search(r"<InformationalVersion>([^<]+)<", (ROOT / "THL.Acad" / "THL.Acad.csproj").read_text(encoding="utf-8")).group(1)
    data = (dist / f"THL-Acad-Host_{ver}.zip").read_bytes()
    url = f"/dl/acad/THL-Acad-Host_{ver}.zip"
    (site / url.lstrip("/")).write_bytes(data)
    (site / "hostacad.json").write_text(json.dumps({"version": ver, "released": "", "notes": "测试", "assets": {"acad": {
        "url": url, "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}}}, ensure_ascii=False), encoding="utf-8")
    print("ok", ver)


if __name__ == "__main__":
    main()
