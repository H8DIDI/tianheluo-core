r"""天河落 AutoCAD 版发布到网站（tianheluo-web）：

  python tools/publish_acad.py              # 编译打包（pack_acad）→ 复制到网站 → 生成清单 → 改「更多」页下载表
  python tools/publish_acad.py --no-build   # 用 dist-acad 里现成的包

网站上的产物（tianheluo-web）：
  dl/acad/THL-Acad-Host_<ver>.zip      宿主（插件中心「检查宿主更新」也下它）
  dl/acad/<id>_<ver>.thlp              插件包（插件中心在线安装 / 更新）
  dl/acad/THL-AutoCAD-Setup.zip        新手全套：解压后双击「双击安装.bat」，宿主 + 全部插件一次装好
  pluginsacad.json                     AutoCAD 插件中心的在线清单（宿主默认读 https://tianheluo.com/pluginsacad.json）
  hostacad.json                        AutoCAD 宿主更新信息
  more.html                            <!-- acad-dl:start --> … <!-- acad-dl:end --> 之间的下载表、安装步骤里的版本号
只改这些文件，不提交 git（发布前看一眼 git diff，再 commit / push）。
"""
import datetime
import hashlib
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tools"))
import detzip  # noqa: E402
import pack_acad  # noqa: E402

WEB = ROOT.parent / "tianheluo-web"
DL = WEB / "dl" / "acad"
TODAY = datetime.date.today().isoformat()

# 插件中心卡片上的一句话（清单 summary）和下载表里的说明
SUMMARY = {
    "acad-sheets": ("图集管理：学图框、批量填图签、建视口、编号目录、合并 PDF；「系统报审」一个窗口出报审包。",
                    "一键出图 · 图集管理 · <b>系统报审</b>（出图美化 → 套底图 → 统一比例 → 图例 → 图签 → 报审包 PDF）"),
    "dwg-underlay": ("把建筑底图 / 管综图按坐标、定位线或两点对位，以外部参照套进当前图。", "套图"),
    "dwg-tidy": ("Revit 导出的 DWG 一键规范：修问号字体、虚线、重复线、浅色加深、底图淡显（尺寸标注不动）。", "出图美化"),
    "dwg-slim": ("Revit 导出的 DWG 瘦身：去 CAD 底图块、连碎线、去碎图形、合并重复块，195 MB → 11 MB。", "DWG 瘦身"),
}
ORDER = ["acad-sheets", "dwg-underlay", "dwg-tidy", "dwg-slim"]

SETUP_BAT = (
    "@echo off\r\n"
    "chcp 65001 >nul\r\n"
    "title Tianheluo AutoCAD setup\r\n"
    "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0install-acad.ps1\" -Bundle \"%~dp0THL.bundle\" -Plugins \"%~dp0plugins\"\r\n"
    "echo.\r\n"
    "pause\r\n"
)
UNINSTALL_BAT = (
    "@echo off\r\n"
    "chcp 65001 >nul\r\n"
    "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0install-acad.ps1\" -Uninstall\r\n"
    "echo.\r\n"
    "pause\r\n"
)
README = """天河落 · AutoCAD 插件（AutoCAD 2018 及以上）

安装（约 10 秒）
  1. 先关掉 AutoCAD。
  2. 双击「双击安装.bat」。看到「宿主已装到…」「插件 … 已装到…」就好了。
  3. 打开 AutoCAD，第一次会弹「安全性 - 未签名的可执行文件（THL.Acad.dll）」，点「始终加载」。
     功能区最右边出现「天河落」选项卡。

以后更新
  「天河落 → 插件中心」里能看到新版本，点一下就更新，不用再下这个包。

卸载
  双击「卸载.bat」（已装插件和设置保留在 %AppData%\\Tianheluo\\AutoCAD）。

遇到问题：https://tianheluo.com/contact
"""


def sha(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()


def size_text(n):
    return f"{n / 1048576:.1f} MB" if n >= 1048576 else f"{max(1, round(n / 1024))} KB"


def main():
    dist = pack_acad.DIST
    if "--no-build" not in sys.argv:
        pack_acad.DIST.mkdir(exist_ok=True)
        pack_acad.pack_host()
        for d in sorted(pack_acad.PLUGINS.iterdir()):
            if (d / "plugin.json").exists():
                pack_acad.pack_plugin(d)
    host_ver = pack_acad.host_version()
    host_zip = dist / f"THL-Acad-Host_{host_ver}.zip"
    DL.mkdir(parents=True, exist_ok=True)

    # 1) 宿主、插件包复制到网站（同 id 的旧版本删掉，网站只留最新）
    def put(src, prefix):
        for old in DL.glob(prefix + "_*"):
            if old.name != src.name:
                old.unlink()
        (DL / src.name).write_bytes(src.read_bytes())
        return DL / src.name

    host_web = put(host_zip, "THL-Acad-Host")
    plugins = []
    for pid in ORDER + sorted(p.name for p in pack_acad.PLUGINS.iterdir() if (p / "plugin.json").exists() and p.name not in ORDER):
        d = pack_acad.PLUGINS / pid
        if not (d / "plugin.json").exists():
            continue
        m = json.loads((d / "plugin.json").read_text(encoding="utf-8"))
        pkg = dist / f'{m["id"]}_{m["version"]}.thlp'
        if not pkg.exists():
            sys.exit(f"缺包：{pkg}（先不带 --no-build 跑一次）")
        plugins.append((m, put(pkg, m["id"])))

    # 2) 新手全套安装包
    setup = DL / "THL-AutoCAD-Setup.zip"
    bundle = dist / "THL.bundle"
    with detzip.create(setup) as zf:
        for f in sorted(p for p in bundle.rglob("*") if p.is_file()):
            detzip.write(zf, f, "THL.bundle/" + f.relative_to(bundle).as_posix())
        for m, pkg in plugins:
            detzip.write(zf, pkg, "plugins/" + pkg.name)
        detzip.write(zf, ROOT / "setup" / "install-acad.ps1", "install-acad.ps1")
        detzip.writestr(zf, "双击安装.bat", SETUP_BAT.encode("utf-8"))
        detzip.writestr(zf, "卸载.bat", UNINSTALL_BAT.encode("utf-8"))
        detzip.writestr(zf, "说明.txt", README.replace("\n", "\r\n").encode("utf-8-sig"))

    # 3) 插件中心在线清单 + 宿主更新信息
    old = {}
    cat_path = WEB / "pluginsacad.json"
    if cat_path.exists():
        old = {p["id"]: p for p in json.loads(cat_path.read_text(encoding="utf-8")).get("plugins", [])}
    items = []
    for m, pkg in plugins:
        prev = old.get(m["id"], {})
        h = sha(pkg)
        items.append({
            "id": m["id"], "name": m["name"], "version": m["version"],
            "summary": SUMMARY.get(m["id"], (m["description"].split("。")[0] + "。", ""))[0],
            "description": m["description"], "category": m.get("category", ""),
            "acad": m.get("acad", "2018+"), "hostApi": m.get("hostApi", 1),
            "status": "beta", "download": f"/dl/acad/{pkg.name}", "file": f"/dl/acad/{pkg.name}",
            "sha256": h, "size": size_text(pkg.stat().st_size),
            "date": prev.get("date", TODAY) if prev.get("sha256") == h else TODAY,
            "glyph": m.get("glyph", ""), "color": m.get("color", ""), "tier": "official", "author": "didi",
        })
    cat_path.write_text(json.dumps({"acad": "2018+", "plugins": items}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    hp = WEB / "hostacad.json"
    prev = json.loads(hp.read_text(encoding="utf-8")) if hp.exists() else {}
    hh = sha(host_web)
    host = {
        "version": host_ver,
        "released": prev.get("released", TODAY) if prev.get("version") == host_ver else TODAY,
        "notes": prev.get("notes", "") if prev.get("version") == host_ver else "",
        "assets": {"acad": {"url": f"/dl/acad/{host_web.name}", "file": f"/dl/acad/{host_web.name}", "sha256": hh, "size": host_web.stat().st_size}},
        "installer": {"file": "/dl/acad/THL-AutoCAD-Setup.zip"},
    }
    hp.write_text(json.dumps(host, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    # 4) 「更多」页下载表
    td = 'style="padding:8px"'
    a = 'style="color:var(--blue)"'
    rows = [f'<tr><td {td}><a href="/dl/acad/THL-AutoCAD-Setup.zip" {a}><b>THL-AutoCAD-Setup.zip</b></a></td><td {td}><b>推荐新手：全套安装包</b>（宿主 {host_ver} + 下面全部插件），解压后双击「双击安装.bat」</td><td {td}>{size_text(setup.stat().st_size)}</td></tr>',
            f'<tr><td {td}><a href="/dl/acad/{host_web.name}" {a}>{host_web.name}</a></td><td {td}>只有宿主 {host_ver}（2018~2024 和 2025+ 两份程序都在里面，AutoCAD 自动挑）</td><td {td}>{size_text(host_web.stat().st_size)}</td></tr>']
    for m, pkg in plugins:
        rows.append(f'<tr><td {td}><a href="/dl/acad/{pkg.name}" {a}>{pkg.name}</a></td><td {td}>{SUMMARY.get(m["id"], ("", m["name"]))[1] or m["name"]}</td><td {td}>{size_text(pkg.stat().st_size)}</td></tr>')
    html_p = WEB / "more.html"
    html = html_p.read_text(encoding="utf-8")
    body = "\n        ".join(rows)
    html, n = re.subn(r"(<!-- acad-dl:start -->).*?(<!-- acad-dl:end -->)", lambda mm: f"{mm.group(1)}\n        {body}\n        {mm.group(2)}", html, flags=re.S)
    if n != 1:
        sys.exit("more.html 里没有 <!-- acad-dl:start --> / <!-- acad-dl:end --> 标记")
    html = re.sub(r"THL-Acad-Host_[\d.]+\.zip", host_web.name, html)
    html_p.write_text(html, encoding="utf-8")

    print(f"宿主 {host_ver}  {host_web.name}  {hh[:12]}")
    for it in items:
        print(f"插件 {it['id']} {it['version']}  {it['size']}  {it['sha256'][:12]}  {it['date']}")
    print(f"全套安装包 {size_text(setup.stat().st_size)}：{setup}")
    print("网站文件已更新（未提交）：dl/acad/、pluginsacad.json、hostacad.json、more.html")


if __name__ == "__main__":
    main()
