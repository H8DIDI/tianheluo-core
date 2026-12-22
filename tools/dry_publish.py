"""上架演练：用一把临时私钥，把 auto_publish.json 里的插件发布到网站仓库的副本，跑完 check_site。
不碰线上，不需要真正的签名密钥。用法：python tools/dry_publish.py <tianheluo-web 目录>
（需要 pip install cryptography markdown）"""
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
    import thl_sign, ci_publish_python as c
    kid = thl_sign.kid_of(thl_sign.load_private().public_key())
    c.host_kid = lambda *a, **k: kid      # 临时钥匙冒充宿主公钥，只为走通流程
    try:
        c.main()
    finally:
        shutil.rmtree(ROOT / "dist_auto", ignore_errors=True)
    r = subprocess.run([sys.executable, "-W", "ignore", "tools/check_site.py"], cwd=site)
    print("网站副本：" + str(site))
    sys.exit(r.returncode)


if __name__ == "__main__":
    main(sys.argv[1])
