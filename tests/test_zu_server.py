"""族库服务端 services/zu 的离线测试：自动分类、PartAtom/BasicFileInfo 解析、multipart 解析，以及起一个本地服务端走一遍上传/查询/后台。
用法：python tests/test_zu_server.py（只用标准库）"""
import io
import json
import os
import pathlib
import socket
import subprocess
import sys
import tempfile
import time
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
ZU = ROOT / "services" / "zu"
sys.path.insert(0, str(ZU))
import classify as C        # noqa: E402
import multipart as MP      # noqa: E402
import rfa_info             # noqa: E402

fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + str(extra)))
    fail += not cond


# ---------------- 分类
check("分类 照明设备→电气", C.classify("感烟探测器", "照明设备")[0] == "电气")
check("分类 机械设备看名字", C.classify("XX水泵", "机械设备")[0] == "给排水" and C.classify("排风机", "机械设备")[0] == "暖通")
check("分类 常规模型+井→市政", C.classify("雨水检查井", "常规模型")[0] == "市政")
check("分类 认不出→通用族", C.classify("abc", "")[0] == "通用族")
check("分类 源模型", C.classify("椅子", "", ".skp")[0] == "源模型")
check("分类 上传者选择优先", C.classify("abc", "门", ".rfa", "结构")[0] == "结构")
check("分类 自定义规则", C.classify("阀门井A", "", ".rfa", "", [("给排水", ["阀门井"])])[0] == "给排水")

# ---------------- PartAtom / BasicFileInfo
atom = ('<?xml version="1.0" encoding="UTF-8"?><entry xmlns="http://www.w3.org/2005/Atom" xmlns:A="urn:schemas-autodesk-com:partatom">'
        '<title>感烟探测器</title><category><term>23.80.70.00</term><scheme>std:oc1</scheme></category>'
        '<category><term>照明设备</term><scheme>adsk:revit:grouping</scheme></category>'
        '<link><A:design-file><A:product-version>2020</A:product-version></A:design-file></link>'
        '<A:features><A:feature><A:title>Family Parameters</A:title><A:group><A:title>标识数据</A:title>'
        '<OmniClass_编号 displayName="OmniClass 编号">23.80.70.00</OmniClass_编号></A:group></A:feature></A:features>'
        '<A:family type="user"><A:variationCount>2</A:variationCount>'
        '<A:part type="user"><title>小</title><直径 units="mm">150</直径></A:part>'
        '<A:part type="user"><title>大</title><直径 units="mm">220</直径></A:part></A:family></entry>').encode("utf-8")
pa = rfa_info.parse_part_atom(atom)
check("PartAtom 类别", pa["category"] == "照明设备" and pa["omniclass"] == "23.80.70.00" and pa["title"] == "感烟探测器", pa)
check("PartAtom 类型参数", [t["name"] for t in pa["types"]] == ["小", "大"] and pa["types"][1]["params"] == {"直径": "220 mm"}, pa)
check("PartAtom 族参数分组", pa["groups"] == {"标识数据": {"OmniClass 编号": "23.80.70.00"}}, pa["groups"])
check("PartAtom 版本", pa["product_version"] == "2020")
bfi = ("\r\nWorksharing: Not enabled\r\nFormat: 2024\r\nBuild: 20230308_1635(x64)\r\n").encode("utf-16-le")
check("BasicFileInfo 版本", rfa_info.parse_basic_info(bfi) == "2024")
check("BasicFileInfo 旧写法", rfa_info.parse_basic_info("Autodesk Revit 2019 (Build: x)".encode("utf-16-le")) == "2019")
try:
    rfa_info.Cfb(b"not a revit file" * 64)
    check("CFB 拒绝非 OLE 文件", False)
except rfa_info.CfbError:
    check("CFB 拒绝非 OLE 文件", True)
check("预览图 PNG 提取", rfa_info.extract_png(b"xx" + rfa_info.PNG_SIG + b"abcIEND1234zz") == rfa_info.PNG_SIG + b"abcIEND1234")

# ---------------- multipart
body = (b"--XyZ\r\nContent-Disposition: form-data; name=\"author\"\r\n\r\n\xe5\xbc\xa0\xe4\xb8\x89\r\n"
        b"--XyZ\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.obj\"\r\n\r\n" + b"v 0 0 0\r\n" * 20000 +
        b"\r\n--XyZ\r\nContent-Disposition: form-data; name=\"file\"; filename*=UTF-8''%E6%A1%8C.obj\r\n\r\nv 1 1 1\r\n--XyZ--\r\n")
parts = MP.parse(io.BytesIO(body), "multipart/form-data; boundary=XyZ", len(body), 1 << 24)
files = parts["_files"]
check("multipart 文字字段", MP.text(parts, "author") == "张三")
check("multipart 多文件 + 大文件不丢字节", len(files) == 2 and files[0].size == 9 * 20000 and files[1].filename == "桌.obj",
      [(f.filename, f.size) for f in files])
MP.cleanup(parts)
check("multipart 清理临时文件", not any(os.path.exists(f.path) for f in files if f.path))
try:
    MP.parse(io.BytesIO(body), "multipart/form-data; boundary=XyZ", len(body), 100)
    check("multipart 超限", False)
except MP.MultipartError:
    check("multipart 超限", True)


# ---------------- 起服务端走一遍
def free_port():
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    p = s.getsockname()[1]
    s.close()
    return p


def post_file(url, name, data, fields=None, cookie=None):
    b = "----t"
    out = io.BytesIO()
    for k, v in (fields or {}).items():
        out.write(("--%s\r\nContent-Disposition: form-data; name=\"%s\"\r\n\r\n%s\r\n" % (b, k, v)).encode("utf-8"))
    out.write(("--%s\r\nContent-Disposition: form-data; name=\"file\"; filename=\"%s\"\r\n\r\n" % (b, name)).encode("utf-8"))
    out.write(data + ("\r\n--%s--\r\n" % b).encode())
    req = urllib.request.Request(url, out.getvalue(), {"Content-Type": "multipart/form-data; boundary=" + b, "Accept": "application/json"})
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, json.loads(r.read())
    except urllib.error.HTTPError as e:
        return e.code, json.loads(e.read())


tmp = tempfile.mkdtemp(prefix="zu_test_")
port = free_port()
env = dict(os.environ, ZU_DATA=tmp, ZU_PORT=str(port), ZU_ADMIN_PASSWORD="pw", ZU_UPLOADS_PER_HOUR="5")
proc = subprocess.Popen([sys.executable, "-I", str(ZU / "app.py"), "serve"], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
base = "http://127.0.0.1:%d" % port
try:
    for _ in range(50):
        try:
            urllib.request.urlopen(base + "/healthz").read()
            break
        except Exception:
            time.sleep(0.1)
    st, d = post_file(base + "/upload", "椅子.obj", b"v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n", {"author": "测试"})
    check("服务 上传 OBJ", st == 200 and d["new"] and d["item"]["discipline"] == "源模型", d)
    st, d2 = post_file(base + "/upload", "椅子2.obj", b"v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")
    check("服务 同文件去重", st == 200 and not d2["new"] and d2["id"] == d["id"], d2)
    st, d3 = post_file(base + "/upload", "坏.rfa", b"not ole")
    check("服务 坏 rfa 也能入库（读不出信息）", st == 200 and d3["item"]["revit_version"] is None, d3)
    st, d4 = post_file(base + "/upload", "x.exe", b"MZ")
    check("服务 拒绝 exe", st == 400 and "不支持" in d4["error"], d4)
    lst = json.loads(urllib.request.urlopen(base + "/api/families?kind=source").read())
    check("服务 列表筛选", lst["total"] == 1 and lst["items"][0]["name"] == "椅子", lst)
    one = json.loads(urllib.request.urlopen(base + "/api/families/%d" % d["id"]).read())
    check("服务 详情", one["author"] == "测试" and one["discipline"] == "源模型")
    dl = urllib.request.urlopen(base + "/f/%d/download" % d["id"])
    check("服务 下载", dl.read().startswith(b"v 0 0 0") and "UTF-8''" in dl.headers["Content-Disposition"])
    html = urllib.request.urlopen(base + "/?q=%E6%A4%85").read().decode("utf-8")
    check("服务 首页搜索", "椅子" in html and "<script" not in html.lower())
    st, d5 = post_file(base + "/upload", "<img src=x onerror=1>.obj", b"v 9 9 9\nv 1 0 0\nv 0 1 0\nf 1 2 3\n")
    page = urllib.request.urlopen(base + "/f/%d" % d5["id"]).read().decode("utf-8")
    check("服务 名称转义", "<img src=x" not in page, d5)
    st, d6 = post_file(base + "/upload", "a.obj", b"v 5 5 5\n")
    check("服务 限流", st == 429, d6)
    # 后台
    req = urllib.request.Request(base + "/admin/login", b"password=pw")
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor())

    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, *a, **k):
            return None

    try:
        urllib.request.build_opener(NoRedirect).open(req)
        tok = None
    except urllib.error.HTTPError as e:
        tok = e.headers["Set-Cookie"].split(";")[0]
    check("后台 登录", tok and tok.startswith("zu_admin="), tok)
    data = ("ids=%d&act=set&disc=%s" % (d["id"], urllib.request.quote("建筑"))).encode()
    try:
        urllib.request.build_opener(NoRedirect).open(urllib.request.Request(base + "/admin/batch", data, {"Cookie": tok}))
    except urllib.error.HTTPError:
        pass
    one = json.loads(urllib.request.urlopen(base + "/api/families/%d" % d["id"]).read())
    check("后台 批量改专业", one["discipline"] == "建筑" and one["class_reason"] == "管理员设置", one)
    bad = urllib.request.Request(base + "/admin/batch", data)
    try:
        urllib.request.build_opener(NoRedirect).open(bad)
        check("后台 未登录拒绝", False)
    except urllib.error.HTTPError as e:
        check("后台 未登录拒绝", e.code == 403)
finally:
    proc.terminate()
    proc.wait(5)

print("\n全部通过" if not fail else "\n%d 项失败" % fail)
sys.exit(1 if fail else 0)
