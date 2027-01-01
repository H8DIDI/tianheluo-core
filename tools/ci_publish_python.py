"""自动上架 Python 插件（给 GitHub Actions 用，也能在本机跑）：不编译 C#、不动宿主，只处理 tools/auto_publish.json 里列出的插件。

对每个插件：
  python-src/<id>/script.py 展开 `# @include` → 打成 .thlp（plugin.json + script.py，可复现）→ 用天河落私钥签名并验签
  → 网站上还没有这个版本才上架：复制到 dl/ 和 dl/r2020/（删掉同 id 的旧版本文件），写进 plugins.json 和 plugins2020.json，
    python-src/<id>/store.json 里有商店文案就生成 content/plugins/<id>.json（已有的不覆盖，手改过的文案保留）。
  → 版本没变就跳过（不会重复上架，也不会因为重新签名改掉线上包）。
最后运行网站的 tools/build_seo.py 和 tools/check_site.py。

环境变量：THL_SITE_DIR 网站仓库目录（必需）；THL_SIGN_KEY 签名私钥 PEM 文件路径（见 thl_sign.py）。
签名用的密钥必须和宿主内置的公钥一致（THL.Host/PkgSig.cs 的 Kid），否则直接停止，防止上架用户装不上的包。
用法：python tools/ci_publish_python.py [--dry-run]"""
import datetime
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

TOOLS = pathlib.Path(__file__).resolve().parent
ROOT = TOOLS.parent
sys.path.insert(0, str(TOOLS))
import detzip       # noqa: E402
import thl_sign     # noqa: E402
import pack_2020    # noqa: E402  (只用它的 PLUGINS 表和 expand/doc_of，不执行打包)
import pack_sendit  # noqa: E402  (Sendit 三个工具：多文件包，按它自己的打法)

SITE = pathlib.Path(os.environ.get("THL_SITE_DIR", ""))
PMAP = json.loads((TOOLS / "plugin_map.json").read_text(encoding="utf-8"))["plugins"]
TODAY = datetime.date.today().isoformat()
CONTENT_KEYS = ("pitch", "seoTitle", "summary", "problem", "steps", "notes", "image")


def host_kid():
    m = re.search(r'const string Kid = "([0-9a-f]+)"', (ROOT / "THL.Host" / "PkgSig.cs").read_text(encoding="utf-8"))
    return m.group(1) if m else None


def native_dir(pid):
    """python-src/<id>/native/：脚本要用的 C# 库（一个 csproj）。有它的插件两份清单各打一个包，lib/ 里放各自的编译产物。"""
    d = ROOT / "python-src" / pid / "native"
    return d if d.is_dir() else None


def build_native(pid):
    """编译 native/，返回 [(网站子目录, 适用 Revit, {包内路径: 文件})]；编译或接口核对没过就停（不打印源码细节）。"""
    import check_plugin_years
    import ci_publish_dotnet as net
    d = native_dir(pid)
    main_dll = ET.parse(next(d.glob("*.csproj"))).findtext(".//AssemblyName") + ".dll"
    out = []
    for sub, _cat, revit, check_year, out_sub, years in net.FLAVORS:
        try:
            net.build(d, check_year, quiet=bool(PMAP.get(pid, {}).get("closed")))
        except net.BuildError as ex:
            raise SystemExit(f"{pid}: native {revit} {ex}")
        dll = d.joinpath(*out_sub) / main_dll
        for y in years:
            if y != (check_year or 2026) and (miss := check_plugin_years.refcheck(dll, y)):
                raise SystemExit(f"{pid}: native 在 Revit {y} 上缺 {len(miss)} 个接口：" + "；".join(miss[:5]))
        files = {"lib/" + f.name: f for f in sorted(dll.parent.glob("*.dll"))}
        files.update({f.name: f for f in net.notices(d)})
        out.append((sub, revit, files))
    return out


def build_pkg(pid, out_dir, revit_only=None, extra=None):
    if pid in pack_sendit.IDS:
        mf, pkg = pack_sendit.build(pid, out_dir)
        thl_sign.sign_thlp(pkg)
        st, why = thl_sign.verify_thlp(pkg)
        if st != "ok":
            raise SystemExit(f"{pid}: 验签失败：{why}")
        return mf, pkg
    name, cat, ver, glyph, revit = pack_2020.PLUGINS[pid]
    revit = revit_only or revit
    text = pack_2020.expand((ROOT / "python-src" / pid / "script.py").read_text(encoding="utf-8"))
    compile(text, pid, "exec")
    sf0 = ROOT / "python-src" / pid / "store.json"
    store0 = json.loads(sf0.read_text(encoding="utf-8")) if sf0.exists() else {}
    desc = pack_2020.doc_of(text) or store0.get("description") or name
    mf = {"id": pid, "name": name, "version": ver, "description": desc, "category": cat,
          "revit": revit, "hostApi": 1, "type": "python", "script": "script.py", "glyph": glyph}
    for k in ("author", "license", "homepage", "tier"):
        if store0.get(k):
            mf[k] = store0[k]
    if store0.get("startup"):
        mf["startup"] = True     # 支持随 Revit 启动（用户在插件中心自己打开），见 docs/ai_spec.md
    sf = sf0
    if sf.exists() and json.loads(sf.read_text(encoding="utf-8")).get("network"):
        mf["network"] = True     # 要联网的插件在 plugin.json 里如实声明（见 docs/ai_spec.md 第 9 节）
    pkg = out_dir / f"{pid}_{ver}.thlp"
    with detzip.create(pkg) as z:
        detzip.writestr(z, "plugin.json", json.dumps(mf, ensure_ascii=False, indent=2))
        detzip.writestr(z, "script.py", text)
        icon = ROOT / "python-src" / pid / "icon.png"      # 有自带按钮图标就一起打进去（没有的宿主按 glyph 自动生成）
        if icon.exists():
            detzip.write(z, icon, "icon.png")
        for rel, f in (extra or {}).items():
            detzip.write(z, f, rel)
    thl_sign.sign_thlp(pkg)
    st, why = thl_sign.verify_thlp(pkg)
    if st != "ok":
        raise SystemExit(f"{pid}: 验签失败：{why}")
    return mf, pkg


def ver_tuple(v):
    return tuple(int(x) for x in v.split("."))


def entry(mf, pkg, store, r2020):
    pid, size = mf["id"], pkg.stat().st_size
    maturity = PMAP.get(pid, {}).get("status", "beta")
    first = [l.strip() for l in mf["description"].splitlines() if l.strip()][0]
    return {
        "id": pid, "name": mf["name"], "en": pid, "category": PMAP.get(pid, {}).get("group", mf["category"]),
        "summary": store.get("summary") or first, "description": mf["description"],
        "features": store.get("features", []), "version": mf["version"], "revit": mf["revit"],
        "size": f"{max(1, round(size / 1024))} KB", "status": maturity,
        "sha256": hashlib.sha256(pkg.read_bytes()).hexdigest(), "hostApi": 1, "date": TODAY,
        "maturity": maturity, "glyph": mf["glyph"], "color": "", "tier": mf.get("tier", "official"),
        "author": mf.get("author", ""), "license": mf.get("license", ""), "homepage": mf.get("homepage", ""),
        "download": f"/api/dl/r2020-{pid}" if r2020 else f"/api/dl/{pid}",
        "file": f"/dl/r2020/{pkg.name}" if r2020 else f"/dl/{pkg.name}",
        **({"pitch": store["pitch"]} if store.get("pitch") else {}),
    }


# 商店里手工调过的展示字段：线上已有就保留，不被打包脚本的默认值（空串 / 空列表 / 首行描述）盖掉
KEEP_IF_SET = ("name", "summary", "features", "color", "author", "license", "homepage", "pitch", "en", "source", "status", "maturity")
FRESH_KEYS = ("name", "summary", "features", "pitch")


def merge_entry(old, new, fresh=False):
    """新条目以 new 为准（版本、包、哈希、适用 Revit 等），展示字段线上有就沿用 old 的。
    fresh：store.json 写了 "textVersion" 且等于本次版本（功能变了、文案跟着重写），名字和文案用新的。"""
    if not old:
        return new
    out = dict(old)
    out.update({k: v for k, v in new.items() if v not in ("", [], None)})
    for k in KEEP_IF_SET:
        if fresh and k in FRESH_KEYS and new.get(k):
            continue
        if old.get(k) not in (None, "", []):
            out[k] = old[k]
    if new.get("closed"):        # 改为不公开源码的老插件：不再带源码链接；许可证只留第三方代码（如 Sendit）自己的
        out.pop("source", None)
        out["license"] = new.get("license", "")
    return out


def upsert(catalog_path, new_entry, fallback=None, fresh=False):
    """写进商店清单。这份清单里还没有这个插件时，展示字段从 fallback（另一份清单里的同 id 条目）沿用。"""
    raw = catalog_path.read_text(encoding="utf-8")
    data = json.loads(raw)
    ps = data["plugins"]
    for i, p in enumerate(ps):
        if p["id"] == new_entry["id"]:
            ps[i] = merge_entry(p, new_entry, fresh)
            break
    else:
        ps.append(merge_entry(fallback, new_entry, fresh) if fallback else new_entry)
    catalog_path.write_text(json.dumps(data, ensure_ascii=False, indent=2) + ("\n" if raw.endswith("\n") else ""), encoding="utf-8")


def find(catalog_path, pid):
    for p in json.loads(catalog_path.read_text(encoding="utf-8"))["plugins"]:
        if p["id"] == pid:
            p = dict(p)
            for k in ("download", "file", "sha256", "size", "version", "revit", "date"):
                p.pop(k, None)
            return p
    return None


def live_version(catalog_path, pid):
    for p in json.loads(catalog_path.read_text(encoding="utf-8"))["plugins"]:
        if p["id"] == pid:
            return p["version"]
    return None


def main():
    dry = "--dry-run" in sys.argv
    if not SITE.is_dir() or not (SITE / "plugins.json").exists():
        raise SystemExit("THL_SITE_DIR 没指向网站仓库（找不到 plugins.json）")
    kid = host_kid()
    signer = thl_sign.kid_of(thl_sign.load_private().public_key())
    if signer != kid:
        raise SystemExit(f"签名私钥不对：私钥 kid={signer}，宿主内置 kid={kid}。用户装不上这样签的包，已停止。")
    ids = json.loads((TOOLS / "auto_publish.json").read_text(encoding="utf-8"))["plugins"]
    tmp = ROOT / "dist_auto"
    tmp.mkdir(exist_ok=True)
    published = []
    for pid in ids:
        if pid not in pack_2020.PLUGINS and pid not in pack_sendit.IDS:
            raise SystemExit(f"{pid} 不在 tools/pack_2020.py 的 PLUGINS 表里")
        built = {}
        if native_dir(pid):
            ver = pack_2020.PLUGINS[pid][2]
            if all(v and ver_tuple(v) >= ver_tuple(ver) for v in (live_version(SITE / c, pid) for c in ("plugins.json", "plugins2020.json"))):
                print(f"跳过 {pid} {ver}（线上已是这个版本）")
                continue
            for sub, revit, files in build_native(pid):
                o = tmp / sub.replace("/", "_")
                o.mkdir(exist_ok=True)
                built[sub] = build_pkg(pid, o, revit, files)
            mf, pkg = built["dl"]
        else:
            mf, pkg = build_pkg(pid, tmp)
        cur = [v for v in (live_version(SITE / "plugins.json", pid), live_version(SITE / "plugins2020.json", pid)) if v]
        if cur and all(ver_tuple(v) >= ver_tuple(mf["version"]) for v in cur) and len(cur) == 2:
            print(f"跳过 {pid} {mf['version']}（线上已是这个版本）")
            continue
        print(f"上架 {pid} {mf['version']}（线上：{cur or '无'}）")
        published.append(f"{pid} {mf['version']}")
        if dry:
            continue
        sf = ROOT / "python-src" / pid / "store.json"
        store = json.loads(sf.read_text(encoding="utf-8")) if sf.exists() else {}
        fresh = store.get("textVersion") == mf["version"]
        for sub, r2020 in (("dl", False), ("dl/r2020", True)):
            mf, pkg = built.get(sub, (mf, pkg))
            d = SITE / sub
            d.mkdir(parents=True, exist_ok=True)
            for old in d.glob(f"{pid}_*.thlp"):
                old.unlink()
            (d / pkg.name).write_bytes(pkg.read_bytes())
            other = find(SITE / ("plugins.json" if r2020 else "plugins2020.json"), pid)
            upsert(SITE / ("plugins2020.json" if r2020 else "plugins.json"), entry(mf, d / pkg.name, store, r2020), other, fresh)
        cf = SITE / "content" / "plugins" / f"{pid}.json"
        content = {k: store[k] for k in CONTENT_KEYS if k in store}
        if content and (fresh or not cf.exists()):
            cf.parent.mkdir(parents=True, exist_ok=True)
            cf.write_text(json.dumps(content, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    if published and not dry:
        for t in ("build_seo.py", "check_site.py"):
            r = subprocess.run([sys.executable, str(SITE / "tools" / t)], cwd=SITE)
            if r.returncode != 0:
                raise SystemExit(f"网站 {t} 未通过")
    print("本次上架：" + ("、".join(published) if published else "无"))
    gh_out = os.environ.get("GITHUB_OUTPUT")
    if gh_out:
        with open(gh_out, "a", encoding="utf-8") as f:
            f.write("published=" + "、".join(published) + "\n")


if __name__ == "__main__":
    main()
