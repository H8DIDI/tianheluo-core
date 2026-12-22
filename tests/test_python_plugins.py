"""Python 插件的离线检查（不需要 Revit），发布前自动运行。用法：python tests/test_python_plugins.py
① 每个 python-src/<id>/script.py 展开 `# @include` 后语法正确；被引用的共用片段都存在。
② 井大样项目配置：配置 → 设置窗口里的文本 → 配置，往返一致；格式不对的行要报错。
③ 共用设置窗口的多行字段（lines）在显示时用 \\r\\n 连接（曾被误写成真换行，导致所有引用它的插件语法错误）。
⑧ 展开 include 后没有「用了却没定义」的名字（pyflakes；没装就跳过）——只跑纯函数的测试查不到 Revit 那一半的这类错。"""
import io, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "python-src"
INC = re.compile(r"^# @include (\S+)\s*$", re.M)
fail = 0


def check(name, cond, extra=""):
    global fail
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "  " + extra))
    fail += not cond


def expand(text):
    def rep(m):
        f = SRC / m.group(1)
        if not f.exists():
            raise FileNotFoundError(m.group(1))
        return f.read_text(encoding="utf-8").rstrip() + "\n"
    return INC.sub(rep, text)


# ① 语法
for script in sorted(SRC.glob("*/script.py")):
    pid = script.parent.name
    try:
        src = expand(script.read_text(encoding="utf-8"))
        compile(src, pid, "exec", dont_inherit=True)
        ok, why = True, ""
    except SyntaxError as ex:
        ok, why = False, "%s 行 %s" % (ex.msg, ex.lineno)
    except FileNotFoundError as ex:
        ok, why = False, "找不到共用片段 %s" % ex
    check("语法 " + pid, ok, why)

# ② 井大样项目配置往返
src = (SRC / "_shared" / "well_config.py").read_text(encoding="utf-8") + "\n" + \
      (SRC / "_shared" / "well_config_ui.py").read_text(encoding="utf-8")
src = src.replace("__import__('System').Environment.GetFolderPath(__import__('System').Environment.SpecialFolder.MyDocuments)", "'.'")
ns = {}
exec(compile(src, "well_config", "exec"), ns)
cfg = ns["_wcfg_merge"](ns["WCFG_DEFAULTS"], {})
flat = ns["_wcfg_to_flat"](cfg)
back = ns["_wcfg_lines_to_series"](flat["series"])
key = lambda s: (s["prefix"], s["system"], s["code"], s["label"])
check("井号系列往返一致", [key(s) for s in back] == [key(s) for s in cfg["series"]])
check("图名模板往返一致", ns["_wcfg_lines_to_map"](flat["sheet_name_templates"], "x") == cfg["sheet_name_templates"])
check("图纸集合往返一致", ns["_wcfg_lines_to_map"](flat["sheet_collection_by_prefix"], "x") == cfg["sheet_collection_by_prefix"])
for bad, fn in ((["AA 强电"], "_wcfg_lines_to_series"), (["AA 没有等号"], "_wcfg_lines_to_map")):
    try:
        ns[fn](bad, "x") if fn == "_wcfg_lines_to_map" else ns[fn](bad)
        check("格式错误要报错 " + fn, False, "没有报错")
    except ValueError:
        check("格式错误要报错 " + fn, True)

# ③ lines 字段的连接符
su = (SRC / "_shared" / "settings_ui.py").read_text(encoding="utf-8")
check("settings_ui 的 lines 用 \\r\\n 连接", 'return u"\\r\\n".join(u"%s" % x for x in (val or []))' in su)
# 列表里是数字时（如候选比例 25, 30）也要能转成文字，曾经直接 join 报错
check("settings_ui 的 list 能连接数字", 'return u", ".join(u"%s" % x for x in (val or []))' in su)
# ④ 带窗口的插件都要接 form_fit（高分屏不截字、能拖动）
for d in sorted(SRC.iterdir()):
    f = d / "script.py"
    if d.name.startswith("_") or not f.exists():
        continue
    t = f.read_text(encoding="utf-8")
    uses_form = "ShowDialog(" in t.replace("FolderBrowserDialog", "").replace("SaveFileDialog", "").replace("OpenFileDialog", "") \
        and ("WF.Form()" in t or "Form()" in t)
    if uses_form or "@include _shared/settings_ui.py" in t:
        check("接了 form_fit：" + d.name, "@include _shared/form_fit.py" in t)

# ⑤ 多版本兼容（Revit 2020–2026）：脚本里不再直接写 .Id.Value（2024 起才有）；用了 thl_eid / 用了依赖它的公共片段的，必须内联 compat
import re as _re
_SHARED_USING = [c.name for c in (SRC / "_shared").glob("*.py") if c.name != "compat.py" and "thl_eid(" in c.read_text(encoding="utf-8")]
for d in sorted(SRC.iterdir()):
    f = d / "script.py"
    if d.name.startswith("_") or d.name == "sendit" or not f.exists():
        continue
    t = f.read_text(encoding="utf-8")
    check("没有直接 .Id.Value：" + d.name, not _re.search(r"\.Id\.Value\b", t))
    needs = "thl_eid(" in t or any(("@include _shared/" + n) in t for n in _SHARED_USING)
    if needs:
        check("接了 compat：" + d.name, "@include _shared/compat.py" in t)

# ⑥ 自动上架到 2020 + 2026 两个商店的插件（tools/auto_publish.json）：展开公共片段后再查一遍，
#    ElementId 的整数一律走 thl_eid / thl_make_eid；标记取被标构件要兼容 2020/2021（只有 TaggedLocalElementId）。
import json as _json
_AUTO = _json.loads((ROOT / "tools" / "auto_publish.json").read_text(encoding="utf-8"))["plugins"]
_EXP_BAD = [("ElementId 的 .Value / .IntegerValue", _re.compile(r"\.(Id|GetTypeId\(\)|ElementId|TaggedLocalElementId)\.(Value|IntegerValue)\b")),
            ("DB.ElementId(整数)", _re.compile(r"DB\.ElementId\((?!\s*\))(?!\s*(getattr\()?DB\.BuiltIn)"))]
sys.path.insert(0, str(ROOT / "tools"))
import pack_sendit as _ps   # Sendit 的几个工具单独打包（2024-2026），源码在 python-src/sendit
for pid in _AUTO:
    if pid in _ps.IDS:
        check("auto_publish 里的 Sendit 工具有源码：" + pid, (SRC / "sendit").is_dir())
        continue
    f = SRC / pid / "script.py"
    check("auto_publish 里的插件有源码：" + pid, f.exists())
    if not f.exists():
        continue
    t = expand(f.read_text(encoding="utf-8").replace("# @include _shared/compat.py", ""))
    for name, rx in _EXP_BAD:
        m = rx.search(t)
        check("2020 兼容（%s）：%s" % (name, pid), not m, m.group(0) if m else "")
    if "GetTaggedLocalElementIds" in t:
        check("2020 兼容（标记取构件有 TaggedLocalElementId 兜底）：" + pid, "TaggedLocalElementId" in t.replace("GetTaggedLocalElementIds", ""))

# ⑦ 分类：自动上架的插件（Python + C#）都要落在 plugin_map.json 的分组里——宿主插件中心和商店按这些分组筛选。
#    新插件（含社区投稿）：在 plugin_map.json 的 plugins 里写 group，或让包里的 category 就是某个分组名。
import pack_2020 as _p20
_PMAP = _json.loads((ROOT / "tools" / "plugin_map.json").read_text(encoding="utf-8"))
_GROUPS = [g["name"] for g in _PMAP["groups"]]
_ALL_AUTO = _json.loads((ROOT / "tools" / "auto_publish.json").read_text(encoding="utf-8"))
for pid in list(_ALL_AUTO.get("plugins", [])) + list(_ALL_AUTO.get("dotnet", [])):
    cat = _PMAP["plugins"].get(pid, {}).get("group")
    if not cat:
        if pid in _p20.PLUGINS:
            cat = _p20.PLUGINS[pid][1]
        else:
            mf = ROOT / "plugins" / pid / "plugin.json"
            cat = _json.loads(mf.read_text(encoding="utf-8-sig")).get("category", "") if mf.exists() else ""
    check("分类在分组里：%s（%s）" % (pid, cat or "未填"), cat in _GROUPS, "可选：" + "、".join(_GROUPS))

# ⑧ 未定义的名字：插件 Revit 那一半不会在离线测试里执行，拼错变量名、漏 include 共用片段只能靠静态检查发现。
try:
    from pyflakes import checker as _pfc, messages as _pfm
    import ast as _ast
except ImportError:
    _pfc = None
    print("SKIP 未定义名字检查（pip install pyflakes 后才会跑）")
if _pfc is not None:
    _ALLOW = set(["__revit__", "__file__", "__shiftclick__", "__forceddebugmode__", "__context__", "unicode", "basestring", "long", "unichr", "xrange", "raw_input", "execfile", "reload"])
    for script in sorted(list(SRC.glob("*/script.py")) + list(SRC.glob("*/tools/*/script.py"))):
        pid = str(script.parent.relative_to(SRC))
        try:
            tree = _ast.parse(expand(script.read_text(encoding="utf-8")))
        except Exception:
            continue   # 语法错误在 ① 里已经报了
        bad = sorted(set("%s（行 %s）" % (m.message_args[0], m.lineno) for m in _pfc.Checker(tree, pid).messages
                         if isinstance(m, _pfm.UndefinedName) and m.message_args[0] not in _ALLOW))
        check("没有未定义的名字：" + pid, not bad, "、".join(bad[:8]))

print("\n%s" % ("全部通过" if not fail else "%d 项失败" % fail))
sys.exit(1 if fail else 0)
