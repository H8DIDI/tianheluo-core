"""自动上架 AutoCAD 插件（给 GitHub Actions 用，也能在本机跑）：只处理 tools/auto_publish.json 里 "acad" 列出的插件。

每个插件 plugins-acad/<id>/ 编两份（见 plugins-acad/Directory.Build.props）：
  net48          → AutoCAD 2018~2024（NuGet AutoCAD.NET 22.0.0）
  net8.0-windows → AutoCAD 2025+（NuGet AutoCAD.NET 25.0.1；本机装了 AutoCAD 2026 则用本机程序集）
打成 <id>_<ver>.thlp（plugin.json + net48/ + net8/，和本机 tools/pack_acad.py 的布局一样），用天河落私钥签名并验签，
线上 pluginsacad.json 里还没有这个版本才上架：复制到 dl/acad/（删掉同 id 旧包）、写进 pluginsacad.json（其它插件条目不动）、
「更多」页 AutoCAD 下载表里已经有这个插件的，把下载链接换成新版本；新插件不往页面上加（用户 2026-12-22：在宿主的插件中心里下载）。版本没变就跳过。
上架前先跑 tests/AcadAuditTest 和 tests/AcadToolTest（不碰 AutoCAD 的计算测试），不过就停止。

注意：本机 tools/publish_acad.py 会按本机 plugins-acad 重写整份 pluginsacad.json；本机没有的插件（比如只在仓库里的 dwg-audit）
会被它从清单里去掉；这里检查的是清单里的版本，清单里没有就会重新上架，所以下一次定时运行会自动补回。

环境变量：THL_SITE_DIR 网站仓库目录（必需）；THL_SIGN_KEY 签名私钥 PEM 文件路径（见 thl_sign.py）。
用法：python tools/ci_publish_acad.py [--dry-run] [--force]"""
import datetime
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys

TOOLS = pathlib.Path(__file__).resolve().parent
ROOT = TOOLS.parent
sys.path.insert(0, str(TOOLS))
import detzip       # noqa: E402
import thl_sign     # noqa: E402

SITE = pathlib.Path(os.environ.get("THL_SITE_DIR", ""))
PLUGINS = ROOT / "plugins-acad"
PMAP = json.loads((TOOLS / "plugin_map.json").read_text(encoding="utf-8"))["plugins"]
FX = {"net48": "net48", "net8": "net8.0-windows"}
TODAY = datetime.date.today().isoformat()


def host_kid():
    m = re.search(r'const string Kid = "([0-9a-f]+)"', (ROOT / "THL.Host" / "PkgSig.cs").read_text(encoding="utf-8"))
    return m.group(1) if m else None


def is_closed(pid):
    """plugin_map.json 里标了 "closed": true：不公开源码的插件。编译出错时不打印细节，因为上架的日志是公开的。"""
    return bool(PMAP.get(pid, {}).get("closed"))


def run(cmd, quiet=False, **kw):
    r = subprocess.run(cmd, capture_output=True, text=True, encoding="utf-8", errors="replace", **kw)
    if r.returncode != 0:
        if quiet:
            raise SystemExit("编译失败")
        print(r.stdout[-6000:], r.stderr[-3000:])
        raise SystemExit("失败：" + " ".join(str(c) for c in cmd))
    return r.stdout


def files_of(out_dir):
    return sorted(p for p in pathlib.Path(out_dir).iterdir()
                  if p.is_file() and p.suffix.lower() in (".dll", ".pdb", ".json") and not p.name.endswith(".runtimeconfig.json"))


def build_pkg(pid, out_dir):
    d = PLUGINS / pid
    m = json.loads((d / "plugin.json").read_text(encoding="utf-8"))
    if m["id"] != pid:
        raise SystemExit(f"{pid}：plugin.json 里的 id 是 {m['id']}")
    proj = next(d.glob("*.csproj"))
    run(["dotnet", "build", str(proj), "-c", "Release", "-nologo", "-v", "q", "-p:EnableWindowsTargeting=true"], quiet=is_closed(pid))
    pkg = out_dir / f'{pid}_{m["version"]}.thlp'
    with detzip.create(pkg) as zf:
        detzip.write(zf, d / "plugin.json", "plugin.json")
        if (d / "icon.png").exists():
            detzip.write(zf, d / "icon.png", "icon.png")
        for f in sorted(d.iterdir()):      # 第三方许可和署名文件
            if f.is_file() and f.name.upper().startswith(("LICENSE", "NOTICE")):
                detzip.write(zf, f, f.name)
        for short, tfm in FX.items():
            out = d / "bin" / "Release" / tfm
            dlls = files_of(out)
            if not any(f.name == m["dll"] for f in dlls):
                raise SystemExit(f"{pid}：{out} 里没有 {m['dll']}")
            for f in dlls:
                detzip.write(zf, f, f"{short}/{f.name}")
    thl_sign.sign_thlp(pkg)
    st, why = thl_sign.verify_thlp(pkg)
    if st != "ok":
        raise SystemExit(f"{pid}：验签失败：{why}")
    return m, pkg


def ver_tuple(v):
    return tuple(int(x) for x in v.split("."))


# 插件中心和功能区里分类的顺序和颜色；没列的分类排在后面
GROUPS = [("出图", "#F97316"), ("审图", "#EF4444"), ("批量处理", "#6366F1"), ("图块与图层", "#8B5CF6"),
          ("标注与坐标", "#0EA5E9"), ("数据提取", "#14B8A6"), ("表格与数据", "#22C55E"),
          ("画图工具", "#2563EB"), ("专业计算与出图", "#DB2777"), ("土方与市政", "#B45309")]


def size_text(n):
    return f"{n / 1048576:.1f} MB" if n >= 1048576 else f"{max(1, round(n / 1024))} KB"


def summary_of(pid, m):
    sf = PLUGINS / pid / "store.json"
    if sf.exists():
        s = json.loads(sf.read_text(encoding="utf-8"))
        return s.get("summary") or "", s.get("table") or m["name"]
    return m["description"].split("。")[0] + "。", m["name"]


def upsert_catalog(m, pkg):
    cat = SITE / "pluginsacad.json"
    data = json.loads(cat.read_text(encoding="utf-8")) if cat.exists() else {"acad": "2018+", "plugins": []}
    summ, _t = summary_of(m["id"], m)
    h = hashlib.sha256(pkg.read_bytes()).hexdigest()
    item = {
        "id": m["id"], "name": m["name"], "version": m["version"], "summary": summ,
        "description": m["description"], "category": m.get("category", ""),
        "acad": m.get("acad", "2018+"), "hostApi": m.get("hostApi", 1),
        "status": "beta", "download": f"/dl/acad/{pkg.name}", "file": f"/dl/acad/{pkg.name}",
        "sha256": h, "size": size_text(pkg.stat().st_size), "date": TODAY,
        "glyph": m.get("glyph", ""), "color": m.get("color", ""), "tier": "official", "author": "didi",
        **({"closed": True} if is_closed(m["id"]) else {}),
    }
    data["groups"] = [{"name": n, "color": c} for n, c in GROUPS]
    ps = data.setdefault("plugins", [])
    for i, p in enumerate(ps):
        if p["id"] == m["id"]:
            ps[i] = item
            break
    else:
        ps.append(item)
    cat.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def upsert_more_html(m, pkg):
    hp = SITE / "more.html"
    if not hp.exists():
        return
    html = hp.read_text(encoding="utf-8")
    mm = re.search(r"(<!-- acad-dl:start -->)(.*?)(<!-- acad-dl:end -->)", html, flags=re.S)
    if not mm:
        print("more.html 没有 acad-dl 标记，跳过下载表")
        return
    _s, table = summary_of(m["id"], m)
    td = 'style="padding:8px"'
    a = 'style="color:var(--blue)"'
    row = (f'<tr><td {td}><a href="/dl/acad/{pkg.name}" {a}>{pkg.name}</a></td><td {td}>{table}</td>'
           f'<td {td}>{size_text(pkg.stat().st_size)}</td></tr>')
    rows = re.findall(r"<tr>.*?</tr>", mm.group(2), flags=re.S)
    if not any(f"/dl/acad/{m['id']}_" in r for r in rows):
        return
    rows = [row if f"/dl/acad/{m['id']}_" in r else r for r in rows]
    body = "\n        ".join(rows)
    html = html[:mm.start()] + f"{mm.group(1)}\n        {body}\n        {mm.group(3)}" + html[mm.end():]
    hp.write_text(html, encoding="utf-8")


def live_version(pid):
    cat = SITE / "pluginsacad.json"
    if not cat.exists():
        return None
    for p in json.loads(cat.read_text(encoding="utf-8")).get("plugins", []):
        if p["id"] == pid:
            return p.get("version")
    return None


def main():
    dry, force = "--dry-run" in sys.argv, "--force" in sys.argv
    ids = json.loads((TOOLS / "auto_publish.json").read_text(encoding="utf-8")).get("acad", [])
    if not ids:
        print("没有要上架的 AutoCAD 插件")
        return
    if not SITE.is_dir():
        raise SystemExit("THL_SITE_DIR 没指向网站仓库")
    kid = host_kid()
    signer = thl_sign.kid_of(thl_sign.load_private().public_key())
    if signer != kid:
        raise SystemExit(f"签名私钥不对：私钥 kid={signer}，宿主内置 kid={kid}。已停止。")
    for test in (ROOT / "tests" / "AcadAuditTest", ROOT / "tests" / "AcadToolTest"):
        if not test.is_dir():
            continue
        print(run(["dotnet", "run", "--project", str(test), "-c", "Release"]).strip().splitlines()[-1])
    tmp = ROOT / "dist_auto_acad"
    tmp.mkdir(exist_ok=True)
    published = []
    for pid in ids:
        # 一个插件编不过只跳过它自己：整步退出会连累同一次运行里的 Revit 插件也推不上去
        try:
            m = json.loads((PLUGINS / pid / "plugin.json").read_text(encoding="utf-8"))
            cur = live_version(pid)
            if cur and ver_tuple(cur) >= ver_tuple(m["version"]) and not force:
                print(f"跳过 {pid} {m['version']}（线上已是 {cur}）")
                continue
            m, pkg = build_pkg(pid, tmp)
        except (SystemExit, OSError, ValueError, KeyError, StopIteration) as ex:
            print(f"::error::AutoCAD 插件 {pid} 没上架：{str(ex) or type(ex).__name__}")
            if dry:
                raise
            continue
        print(f"上架 AutoCAD 插件 {pid} {m['version']}（线上：{cur or '无'}）")
        published.append(f"{pid} {m['version']}")
        if dry:
            continue
        dl = SITE / "dl" / "acad"
        dl.mkdir(parents=True, exist_ok=True)
        for old in dl.glob(f"{pid}_*.thlp"):
            old.unlink()
        (dl / pkg.name).write_bytes(pkg.read_bytes())
        upsert_catalog(m, dl / pkg.name)
        upsert_more_html(m, dl / pkg.name)
    print("本次上架（AutoCAD）：" + ("、".join(published) if published else "无"))
    gh_out = os.environ.get("GITHUB_OUTPUT")
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as f:
            f.write("published=" + "、".join(published) + "\n")


if __name__ == "__main__":
    main()
