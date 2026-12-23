"""上架演练：用一把临时私钥，把 auto_publish.json 里的插件发布到网站仓库的副本，跑完 check_site。
不碰线上，不需要真正的签名密钥。用法：python tools/dry_publish.py <tianheluo-web 目录>
三类插件（Python、C#、AutoCAD）都走一遍，版本没变的会跳过。
（需要 pip install cryptography markdown 和 .NET SDK 8）"""
import os, pathlib, shutil, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent


def main(web):
    tmp = pathlib.Path(tempfile.mkdtemp(prefix="thl-dry-"))
    site = tmp / "site"
    shutil.copytree(web, site, ignore=shutil.ignore_patterns(".git"))
    from cryptography.hazmat.primitives import serialization
    from cryptography.hazmat.primitives.asymmetric import ec
    key = ec.generate_private_key(ec.SECP256R1())
    pem = tmp / "dry.pem"
    pem.write_bytes(key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))
    os.environ["THL_SIGN_KEY"] = str(pem)
    os.environ["THL_SITE_DIR"] = str(site)
    sys.path.insert(0, str(ROOT / "tools"))
    os.chdir(ROOT)
    import thl_sign, ci_publish_python, ci_publish_dotnet, ci_publish_acad
    kid = thl_sign.kid_of(thl_sign.load_private().public_key())
    try:
        for c in (ci_publish_python, ci_publish_dotnet, ci_publish_acad):
            c.host_kid = lambda *a, **k: kid      # 临时钥匙冒充宿主公钥，只为走通流程
            c.main()
    finally:
        for d in ("dist_auto", "dist_auto_acad"):
            shutil.rmtree(ROOT / d, ignore_errors=True)
    r = subprocess.run([sys.executable, "-W", "ignore", "tools/check_site.py"], cwd=site)
    print("网站副本：" + str(site))
    sys.exit(r.returncode)


if __name__ == "__main__":
    main(sys.argv[1])
