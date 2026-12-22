"""把构建好的 AutoCAD 宿主写进网站目录（只写文件，不提交、不推送）。

用法：python tools/release_acad_host.py <网站仓库目录> [放两个 zip 的目录，默认 dist-acad]
两个 zip 取自 GitHub Release（标签 acad-host-v*，由 .github/workflows/build-acad-host.yml 生成），或本机 tools/pack_acad.py --host-only。
写入：
  dl/acad/THL-Acad-Host_<ver>.zip            宿主自更新包（旧版本的包保留，出问题时可以手动装回）
  dl/acad/THL-AutoCAD-Setup_<ver>.zip        第一次安装用；文件名带版本号，避免 CDN 缓存旧文件
  dl/acad/THL-AutoCAD-Setup.zip              同上，保住以前发出去的链接
  hostacad.json                              插件中心「检查更新」读它
  more.html                                  只更新已有的两行宿主下载链接，不增加内容
AutoCAD 插件的上架由 tools/ci_publish_acad.py 负责，这里不碰 pluginsacad.json。
版本号取自更新包里的 PackageContents.xml，必须和 THL.Acad.csproj 一致；更新说明是 docs/acad_host_notes.txt 第一段。
"""
import datetime
import hashlib
import json
import pathlib
import re
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent


def size_text(n):
    return f"{n / 1048576:.1f} MB" if n >= 1048576 else f"{max(1, round(n / 1024))} KB"


def main():
    if len(sys.argv) not in (2, 3):
        raise SystemExit(__doc__)
    site = pathlib.Path(sys.argv[1])
    src = pathlib.Path(sys.argv[2]) if len(sys.argv) == 3 else ROOT / "dist-acad"
    ver = re.search(r"<InformationalVersion>([^<]+)<", (ROOT / "THL.Acad" / "THL.Acad.csproj").read_text(encoding="utf-8")).group(1)
    host, setup = src / f"THL-Acad-Host_{ver}.zip", src / "THL-AutoCAD-Setup.zip"
    need = {"PackageContents.xml", "Contents/net48/THL.Acad.dll", "Contents/net8/THL.Acad.dll"}
    with zipfile.ZipFile(host) as z, zipfile.ZipFile(setup) as s:
        if not need <= set(z.namelist()):
            raise SystemExit(f"{host.name} 内容不完整：缺 {need - set(z.namelist())}")
        if f'AppVersion="{ver}"' not in z.read("PackageContents.xml").decode("utf-8"):
            raise SystemExit(f"{host.name} 里的版本不是 {ver}")
        for n in z.namelist():
            if z.read(n) != s.read("THL.bundle/" + n):
                raise SystemExit(f"安装包和更新包不是同一次构建：{n}")
    notes = (ROOT / "docs" / "acad_host_notes.txt").read_text(encoding="utf-8").replace("\r", "").strip().split("\n\n")[0].replace("\n", " ")
    if ver not in notes:
        raise SystemExit("docs/acad_host_notes.txt 第一段不是这个版本的说明")

    dl = site / "dl" / "acad"
    data = host.read_bytes()
    setup_name = f"THL-AutoCAD-Setup_{ver}.zip"
    (dl / host.name).write_bytes(data)
    for old in dl.glob("THL-AutoCAD-Setup_*.zip"):
        old.unlink()
    for name in (setup_name, "THL-AutoCAD-Setup.zip"):
        (dl / name).write_bytes(setup.read_bytes())
    url = f"/dl/acad/{host.name}"
    (site / "hostacad.json").write_text(json.dumps({
        "version": ver, "released": datetime.date.today().isoformat(), "notes": notes,
        "assets": {"acad": {"url": url, "file": url, "sha256": hashlib.sha256(data).hexdigest(), "size": len(data)}},
        "installer": {"file": f"/dl/acad/{setup_name}"},
    }, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    page = site / "more.html"
    html = page.read_bytes().decode("utf-8")
    td, a = 'style="padding:8px"', 'style="color:var(--blue)"'
    rows = {
        r"THL-AutoCAD-Setup": f'<tr><td {td}><a href="/dl/acad/{setup_name}" {a}><b>{setup_name}</b></a></td><td {td}><b>第一次安装用</b>（宿主 {ver}），解压后双击「双击安装.bat」，插件在插件中心里下载</td><td {td}>{size_text(setup.stat().st_size)}</td></tr>',
        r"THL-Acad-Host_": f'<tr><td {td}><a href="{url}" {a}>{host.name}</a></td><td {td}>宿主更新包 {ver}（插件中心自动下载，一般不用手动下）</td><td {td}>{size_text(len(data))}</td></tr>',
    }
    for key, row in rows.items():
        html, n = re.subn(r'<tr><td [^>]*><a href="/dl/acad/' + key + r'(?:(?!</tr>).)*</tr>', lambda _m: row, html, flags=re.S)
        if n != 1:
            raise SystemExit(f"more.html 里没找到 {key} 那一行")
    page.write_bytes(html.encode("utf-8"))
    print(f"AutoCAD 宿主 {ver} 已写入 {site}：{host.name} {size_text(len(data))}，{setup_name} {size_text(setup.stat().st_size)}")


if __name__ == "__main__":
    main()
