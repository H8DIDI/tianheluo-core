"""给 AutoCAD 宿主测试准备一个本地网站目录：线上的 pluginsacad.json 和插件包、线上发布过的 0.1.0 宿主包，加上刚构建的宿主。

用法：python tests/AcadHostTest/fetch_site.py <目录> [--published <网站仓库的分支>]
加 --published 时不用刚构建的宿主，改为把网站那个分支上的安装包和更新包下载到 dist-acad：发布前后用来验证用户真正下载到的文件。
"""
import hashlib
import io
import json
import pathlib
import re
import shutil
import sys
import urllib.request
import zipfile

RAW = "https://raw.githubusercontent.com/H8DIDI/tianheluo-web/"
OLD = "/dl/acad/THL-Acad-Host_0.1.0.zip"
OLD_SHA = "ee76cba9c57865279f327a1e7f637613faa6554f0f445ce618e648dfc9d0cb37"
ROOT = pathlib.Path(__file__).resolve().parents[2]


DIST = ROOT / "dist-acad"


def get(path, ref="main"):
    with urllib.request.urlopen(RAW + ref + path, timeout=60) as r:
        return r.read()


def use_published(ref):
    """dist-acad 换成网站上的那一份；返回网站的 hostacad.json。"""
    text = get("/hostacad.json", ref)
    rel = json.loads(text)
    asset = rel["assets"]["acad"]
    host, setup = get(asset["file"], ref), get(rel["installer"]["file"], ref)
    if hashlib.sha256(host).hexdigest() != asset["sha256"] or len(host) != asset["size"]:
        raise SystemExit("hostacad.json 里的校验值和更新包对不上")
    shutil.rmtree(DIST, ignore_errors=True)
    DIST.mkdir()
    (DIST / pathlib.PurePosixPath(asset["file"]).name).write_bytes(host)
    (DIST / "THL-AutoCAD-Setup.zip").write_bytes(setup)
    with zipfile.ZipFile(io.BytesIO(host)) as z:
        z.extractall(DIST / "THL.bundle")
    return text


def main():
    site = pathlib.Path(sys.argv[1])
    published = use_published(sys.argv[3]) if sys.argv[2:3] == ["--published"] else None
    (site / "dl" / "acad").mkdir(parents=True, exist_ok=True)
    text = get("/pluginsacad.json")
    (site / "pluginsacad.json").write_bytes(text)
    for p in json.loads(text)["plugins"]:
        (site / p["download"].lstrip("/")).write_bytes(get(p["download"]))
    old = get(OLD)
    if hashlib.sha256(old).hexdigest() != OLD_SHA:
        raise SystemExit("线上的 0.1.0 宿主包变了")
    (site / OLD.lstrip("/")).write_bytes(old)
    if published:
        asset = json.loads(published)["assets"]["acad"]
        shutil.copy(DIST / pathlib.PurePosixPath(asset["file"]).name, site / asset["url"].lstrip("/"))
        (site / "hostacad.json").write_bytes(published)
        print("网站上的", json.loads(published)["version"])
        return
    ver = re.search(r"<InformationalVersion>([^<]+)<", (ROOT / "THL.Acad" / "THL.Acad.csproj").read_text(encoding="utf-8")).group(1)
    data = (DIST / f"THL-Acad-Host_{ver}.zip").read_bytes()
    url = f"/dl/acad/THL-Acad-Host_{ver}.zip"
    (site / url.lstrip("/")).write_bytes(data)
    (site / "hostacad.json").write_text(json.dumps({"version": ver, "released": "", "notes": "测试", "assets": {"acad": {
        "url": url, "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}}}, ensure_ascii=False), encoding="utf-8")
    print("ok", ver)


if __name__ == "__main__":
    main()
