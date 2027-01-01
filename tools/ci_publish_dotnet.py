"""自动上架 C# 插件（给 GitHub Actions 用，也能在本机跑）：只处理 tools/auto_publish.json 里 "dotnet" 列出的插件。

每个插件打两个包，同一个版本号：
  - .NET 8 包（对着 NuGet 上 Revit 2026 的 API 编，和本机发布一样）→ plugin.json 的 revit=2025-2026 → dl/ + plugins.json
  - net472 包（对着 NuGet 上 Revit 2020 的 API 编，-p:RevitCheck=2020）→ revit=2018-2024 → dl/r2020/ + plugins2020.json
不需要本机装 Revit：RevitAPI 只用来编译（引用包里只有接口），运行时用的是用户自己的 Revit。
上架前做二进制核对（tools/check_plugin_years.py 的 refcheck）：net472 DLL 引用的每个 Revit 接口在 2018~2024 都在、
net8 DLL 引用的在 2025 也在；有缺的这个插件就不上架，打印缺什么。
带独立求解进程的插件（duct-route 的 worker/，.NET 8 程序 + 本机库，和 Revit 版本无关）：worker/ 沿用线上包里的那份。
plugin.json 的 version 不比两份清单里的线上版本新，就跳过（不重复上架）。
plugin_map.json 里标了 "closed": true 的插件不公开源码：清单里不写源码链接和许可证、写上 closed，包里不带 .pdb，
编译出错时日志里不打印细节（上架的日志是公开的）。插件目录里的 LICENSE*、NOTICE* 会一起打进包，用来保留第三方署名。

环境变量：THL_SITE_DIR 网站仓库目录（必需）；THL_SIGN_KEY 签名私钥 PEM 文件路径（见 thl_sign.py）。
用法：python tools/ci_publish_dotnet.py [--dry-run]"""
import hashlib
import json
import os
import pathlib
import subprocess
import sys
import zipfile

TOOLS = pathlib.Path(__file__).resolve().parent
ROOT = TOOLS.parent
sys.path.insert(0, str(TOOLS))
import detzip                 # noqa: E402
import thl_sign               # noqa: E402
import check_plugin_years     # noqa: E402
from ci_publish_python import SITE, TODAY, CONTENT_KEYS, host_kid, upsert, find, live_version, ver_tuple   # noqa: E402

PMAP = json.loads((TOOLS / "plugin_map.json").read_text(encoding="utf-8"))["plugins"]
FLAVORS = (
    # (网站子目录, 清单, 适用 Revit, RevitCheck 年份 / None=正式 .NET 8 编译, 输出子路径, 二进制核对年份)
    ("dl", "plugins.json", "2025-2026", None, ("bin", "Release", "net8.0-windows"), [2025, 2026]),
    ("dl/r2020", "plugins2020.json", "2018-2024", 2020, ("bin_check", "2020", "Release", "net472"), list(range(2018, 2025))),
)


class BuildError(Exception):
    """这一个插件编不过：跳过它，不影响其他插件上架。"""


def is_closed(pid):
    return bool(PMAP.get(pid, {}).get("closed"))


def notices(d):
    """插件目录里的第三方许可和署名文件。"""
    return sorted(f for f in d.iterdir() if f.is_file() and f.name.upper().startswith(("LICENSE", "NOTICE")))


def build(d, check_year, quiet=False):
    cmd = ["dotnet", "build", "-c", "Release", "-v:q", "-nologo", "-p:EnableWindowsTargeting=true"]
    if check_year:
        cmd.append(f"-p:RevitCheck={check_year}")
    r = subprocess.run(cmd, cwd=d, capture_output=True, text=True, encoding="utf-8", errors="replace")
    if r.returncode != 0:
        if not quiet and not is_closed(d.name):
            print(r.stdout[-3000:])
        raise BuildError("编译失败")


def live_worker(pid):
    """线上包里的 worker/ 文件（任一份清单里的都行，内容相同）。"""
    for cat, sub in (("plugins.json", ""), ("plugins2020.json", "")):
        for p in json.loads((SITE / cat).read_text(encoding="utf-8"))["plugins"]:
            if p["id"] == pid and p.get("file"):
                f = SITE / p["file"].lstrip("/")
                if f.exists():
                    z = zipfile.ZipFile(f)
                    files = [(n, z.read(n)) for n in sorted(z.namelist()) if n.startswith("worker/") and not n.endswith("/")]
                    if files:
                        return files
    return []


def pack(d, m, dll, revit, out_dir, worker):
    mf = dict(m, revit=revit)
    pkg = out_dir / f'{m["id"]}_{m["version"]}.thlp'
    with detzip.create(pkg) as z:
        detzip.writestr(z, "plugin.json", json.dumps(mf, ensure_ascii=False, indent=2))
        detzip.write(z, dll, m["dll"])
        pdb = dll.with_suffix(".pdb")
        if pdb.exists() and not is_closed(m["id"]):
            detzip.write(z, pdb, pdb.name)
        for f in notices(d):
            detzip.write(z, f, f.name)
        for name, data in worker:
            detzip.writestr(z, name, data)
    thl_sign.sign_thlp(pkg)
    st, why = thl_sign.verify_thlp(pkg)
    if st != "ok":
        raise SystemExit(f'{m["id"]}: 验签失败：{why}')
    return mf, pkg


def entry(mf, pkg, r2020, store=None):
    store = store or {}
    pid, size = mf["id"], pkg.stat().st_size
    maturity = PMAP.get(pid, {}).get("status", "beta")
    first = [l.strip() for l in mf.get("description", mf["name"]).splitlines() if l.strip()][0]
    closed = is_closed(pid)
    return {
        "id": pid, "name": mf["name"], "en": pid, "category": PMAP.get(pid, {}).get("group", mf.get("category", "")),
        "summary": store.get("summary") or first, "description": mf.get("description", ""), "version": mf["version"], "revit": mf["revit"],
        "size": f"{max(1, round(size / 1024))} KB", "status": maturity,
        "sha256": hashlib.sha256(pkg.read_bytes()).hexdigest(), "hostApi": mf.get("hostApi", 1), "date": TODAY,
        "maturity": maturity, "glyph": mf.get("glyph", ""), "color": mf.get("color", ""), "tier": mf.get("tier", "official"),
        "author": mf.get("author", ""), "license": "" if closed else mf.get("license", ""),
        **({"closed": True} if closed else {"source": f"https://github.com/H8DIDI/tianheluo-core/tree/main/plugins/{pid}"}),
        "download": f"/api/dl/r2020-{pid}" if r2020 else f"/api/dl/{pid}",
        "file": f"/dl/r2020/{pkg.name}" if r2020 else f"/dl/{pkg.name}",
        **{k: store[k] for k in ("pitch", "features") if store.get(k)},
    }


def main():
    dry = "--dry-run" in sys.argv
    if not SITE.is_dir() or not (SITE / "plugins.json").exists():
        raise SystemExit("THL_SITE_DIR 没指向网站仓库（找不到 plugins.json）")
    if not dry:
        kid = host_kid()
        signer = thl_sign.kid_of(thl_sign.load_private().public_key())
        if signer != kid:
            raise SystemExit(f"签名私钥不对：私钥 kid={signer}，宿主内置 kid={kid}。用户装不上这样签的包，已停止。")
    ids = json.loads((TOOLS / "auto_publish.json").read_text(encoding="utf-8")).get("dotnet", [])
    tmp = ROOT / "dist_auto" / "dotnet"
    tmp.mkdir(parents=True, exist_ok=True)
    published, failed = [], []
    for pid in ids:
        d = ROOT / "plugins" / pid
        m = json.loads((d / "plugin.json").read_text(encoding="utf-8-sig"))
        cur = [live_version(SITE / c, pid) for c in ("plugins.json", "plugins2020.json")]
        if all(v and ver_tuple(v) >= ver_tuple(m["version"]) for v in cur):
            print(f"跳过 {pid} {m['version']}（线上已是这个版本）")
            continue
        print(f"上架 {pid} {m['version']}（线上：{cur}）")
        worker = live_worker(pid) if (d / "worker").is_dir() else []
        if (d / "worker").is_dir() and not worker:
            failed.append(f"{pid}（线上包里没有 worker/，要在本机打包）")
            continue
        built = []
        ok = True
        for sub, cat, revit, check_year, out_sub, years in FLAVORS:
            try:
                build(d, check_year)
            except BuildError as ex:
                print(f"::error::C# 插件 {pid} 没上架：{ex}")
                ok = False
                break
            dll = d.joinpath(*out_sub) / m["dll"]
            for y in years:
                if y == (check_year or 2026):
                    continue
                miss = check_plugin_years.refcheck(dll, y)
                if miss:
                    print(f"  {y} 缺接口：", *miss[:8], sep="\n    ")
                    ok = False
            built.append((sub, cat, revit, dll))
        if not ok:
            failed.append(f"{pid}（编译或接口核对没过）")
            continue
        if dry:
            published.append(f"{pid} {m['version']}")
            continue
        sf = d / "store.json"
        store = json.loads(sf.read_text(encoding="utf-8")) if sf.exists() else {}
        fresh = store.get("textVersion") == m["version"]      # 功能变了、文案跟着重写（和 Python 那边一样）
        for sub, cat, revit, dll in built:
            out = tmp / sub.replace("/", "_")
            out.mkdir(parents=True, exist_ok=True)
            mf, pkg = pack(d, m, dll, revit, out, worker)
            site_dir = SITE / sub
            site_dir.mkdir(parents=True, exist_ok=True)
            for old in site_dir.glob(f"{pid}_*.thlp"):
                old.unlink()
            (site_dir / pkg.name).write_bytes(pkg.read_bytes())
            other = find(SITE / ("plugins.json" if cat == "plugins2020.json" else "plugins2020.json"), pid)
            upsert(SITE / cat, entry(mf, site_dir / pkg.name, cat == "plugins2020.json", store if fresh else None), other, fresh)
        # plugins/<id>/store.json 有商店文案就生成 content/plugins/<id>.json（已有的不覆盖，除非 textVersion 等于本次版本）
        cf = SITE / "content" / "plugins" / f"{pid}.json"
        if store and (fresh or not cf.exists()):
            content = {k: store[k] for k in CONTENT_KEYS if k in store}
            if content:
                cf.parent.mkdir(parents=True, exist_ok=True)
                cf.write_text(json.dumps(content, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        published.append(f"{pid} {m['version']}")
    if published and not dry:
        for t in ("build_seo.py", "check_site.py"):
            r = subprocess.run([sys.executable, str(SITE / "tools" / t)], cwd=SITE)
            if r.returncode != 0:
                raise SystemExit(f"网站 {t} 未通过")
    print("本次上架（C#）：" + ("、".join(published) if published else "无"))
    if failed:
        print("没上架：" + "；".join(failed))
    gh_out = os.environ.get("GITHUB_OUTPUT")
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as f:
            f.write("published=" + "、".join(published) + "\n")


if __name__ == "__main__":
    main()
