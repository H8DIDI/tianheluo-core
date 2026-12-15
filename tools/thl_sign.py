#!/usr/bin/env python3
"""天河落插件包签名（.thlp）。

签名后包里多一个 signature.json：
  {"v": 1, "alg": "ES256", "kid": "<公钥指纹前 16 位>",
   "files": [["plugin.json", "<sha256>"], ["script.py", "<sha256>"], ...],   # 包里除 signature.json 外的全部文件，按路径排序
   "sig": "<base64，ECDSA P-256 + SHA-256，r||s 共 64 字节>"}
被签名的内容是 "THL-SIG-1\\n" 再接每个文件的 "路径\\n sha256\\n"（按 files 的顺序）。
用 RFC 6979 确定性签名：同一个包每次签出来逐字节相同，发布脚本不会误以为内容变了。

宿主（THL.Host/PkgSig.cs）内置公钥验签：
  商店安装必须签名有效；本地 .thlp 没签名也能装（提示「未经天河落审核」）；签名对不上一律拒绝。

私钥只在本机：默认 %USERPROFILE%\\.tianheluo\\plugin-signing-key.pem（可用环境变量 THL_SIGN_KEY 指定）。
绝不能提交到任何仓库。务必另外备份（U 盘 / 密码管理器）：丢了只能换新密钥并发布新宿主，旧宿主将不认新包。

用法：
  python tools/thl_sign.py keygen               生成密钥（已存在则不覆盖），打印要写进宿主的公钥
  python tools/thl_sign.py pubkey               打印公钥（C# 常量）
  python tools/thl_sign.py sign  a.thlp [...]   签名（原地改写；已签过的会重签，结果不变）
  python tools/thl_sign.py verify a.thlp [...]  验签
"""
import base64
import hashlib
import io
import json
import os
import pathlib
import sys
import zipfile

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import detzip  # noqa: E402

SIG_NAME = "signature.json"
MAGIC = "THL-SIG-1\n"


def key_path():
    p = os.environ.get("THL_SIGN_KEY")
    return pathlib.Path(p) if p else pathlib.Path.home() / ".tianheluo" / "plugin-signing-key.pem"


def _ec():
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec
    from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature, encode_dss_signature
    return hashes, serialization, ec, decode_dss_signature, encode_dss_signature


def load_private():
    hashes, serialization, ec, *_ = _ec()
    p = key_path()
    if not p.exists():
        raise SystemExit(f"找不到签名私钥：{p}\n先运行 python tools/thl_sign.py keygen（只在第一次），或把备份的私钥放回这个位置。")
    return serialization.load_pem_private_key(p.read_bytes(), password=None)


def pub_xy(pub):
    n = pub.public_numbers()
    return n.x.to_bytes(32, "big"), n.y.to_bytes(32, "big")


def kid_of(pub):
    x, y = pub_xy(pub)
    return hashlib.sha256(b"\x04" + x + y).hexdigest()[:16]


def canonical(files):
    return (MAGIC + "".join(f"{p}\n{h}\n" for p, h in files)).encode("utf-8")


def _read_entries(path):
    with zipfile.ZipFile(path) as z:
        return [(i.filename, z.read(i)) for i in z.infolist() if not i.filename.endswith("/") and i.filename != SIG_NAME]


def sign_thlp(path):
    """给一个 .thlp 签名（原地改写）。返回 kid。"""
    hashes, _, ec, decode_dss_signature, _ = _ec()
    key = load_private()
    entries = _read_entries(path)
    files = sorted((n, hashlib.sha256(d).hexdigest()) for n, d in entries)
    r, s = decode_dss_signature(key.sign(canonical(files), ec.ECDSA(hashes.SHA256(), deterministic_signing=True)))
    sig = {"v": 1, "alg": "ES256", "kid": kid_of(key.public_key()), "files": [list(f) for f in files],
           "sig": base64.b64encode(r.to_bytes(32, "big") + s.to_bytes(32, "big")).decode()}
    buf = io.BytesIO()
    with detzip.create(buf) as z:
        for n, d in entries:                    # 保持原有条目顺序
            detzip.writestr(z, n, d)
        detzip.writestr(z, SIG_NAME, json.dumps(sig, ensure_ascii=False, indent=1))
    pathlib.Path(path).write_bytes(buf.getvalue())
    return sig["kid"]


def verify_thlp(path, pub=None):
    """返回 (状态, 说明)：状态是 'ok' / 'unsigned' / 'bad'。"""
    hashes, _, ec, _, encode_dss_signature = _ec()
    pub = pub or load_private().public_key()
    with zipfile.ZipFile(path) as z:
        if SIG_NAME not in z.namelist():
            return "unsigned", "没有签名"
        sig = json.loads(z.read(SIG_NAME))
        raw = base64.b64decode(sig["sig"])
        try:
            pub.verify(encode_dss_signature(int.from_bytes(raw[:32], "big"), int.from_bytes(raw[32:], "big")),
                       canonical([tuple(f) for f in sig["files"]]), ec.ECDSA(hashes.SHA256()))
        except Exception:
            return "bad", "签名不对（不是这把密钥签的，或 signature.json 被改过）"
        listed = {p: h for p, h in sig["files"]}
        actual = {i.filename: hashlib.sha256(z.read(i)).hexdigest() for i in z.infolist()
                  if not i.filename.endswith("/") and i.filename != SIG_NAME}
        if listed != actual:
            diff = sorted(set(listed.items()) ^ set(actual.items()))
            return "bad", "文件与签名清单不符：" + ", ".join(sorted({p for p, _ in diff}))
    return "ok", "签名有效 kid=" + sig["kid"]


def keygen():
    _, serialization, ec, *_ = _ec()
    p = key_path()
    if p.exists():
        print("私钥已存在，不覆盖：", p)
    else:
        p.parent.mkdir(parents=True, exist_ok=True)
        k = ec.generate_private_key(ec.SECP256R1())
        p.write_bytes(k.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))
        print("已生成私钥：", p)
        print("！！请马上备份这个文件（U 盘 / 密码管理器），并且绝不要放进任何仓库。")
    pubkey()


def pubkey():
    pub = load_private().public_key()
    x, y = pub_xy(pub)
    print("写进 THL.Host/PkgSig.cs：")
    print(f'    const string Kid = "{kid_of(pub)}";')
    print(f'    const string PubX = "{base64.b64encode(x).decode()}";')
    print(f'    const string PubY = "{base64.b64encode(y).decode()}";')


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(2)
    cmd, args = sys.argv[1], sys.argv[2:]
    if cmd == "keygen":
        keygen()
    elif cmd == "pubkey":
        pubkey()
    elif cmd == "sign":
        for a in args:
            print(a, "→ 已签名 kid=" + sign_thlp(a))
    elif cmd == "verify":
        bad = 0
        for a in args:
            st, msg = verify_thlp(a)
            bad += st != "ok"
            print(f"{'✓' if st == 'ok' else '✗'} {a}  {msg}")
        sys.exit(1 if bad else 0)
    else:
        print(__doc__)
        sys.exit(2)


if __name__ == "__main__":
    main()
