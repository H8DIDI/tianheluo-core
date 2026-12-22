"""把一批「参考开源项目重写」的 Python 插件登记进仓库（定时监控任务用）。
用法：python tools/new_ref_plugins.py batch.json
前提：python-src/<id>/script.py 已写好（__doc__ 第一行是一句话简介，纯函数放在「# Revit」分隔线前）。
<<<<<<< HEAD
batch.json：{id: {name, glyph, cat, src:[来源网址, 许可证, 借鉴说明, 简称], pitch:{verb,obj,result,how,safe},
             （自己做的、没有参考项目的，src 写 null）seo, problem:[...], steps:[...], modifies, features:[...]}}
=======
batch.json：{id: {name, glyph, cat, src:[来源网址, 许可证, 借鉴说明, 简称]（没有参考项目的自研插件不写 src）, pitch:{verb,obj,result,how,safe},
             seo, problem:[...], steps:[...], modifies, features:[...]}}
>>>>>>> origin/main
会写：python-src/<id>/SOURCE.md、README.md、store.json；登记 tools/pack_2020.py（0.1.0、2018-2026）、
tools/pack_python.py、tools/plugin_map.json（beta）、tools/auto_publish.json。
检查：cat 必须是 plugin_map.json 里现有的分组；pitch.how / pitch.safe 必须在网站 content/lexicon.json 的词表里。"""
import json, pathlib, re, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "python-src"
TOOLS = ROOT / "tools"
HOW = ("一键", "框选", "点选", "先选中", "对话框")
SAFE = ("只读", "先预览", "可撤销", "可还原", "可恢复")


def main(path):
    P = json.loads(pathlib.Path(path).read_text(encoding="utf-8"))
    pmap = json.loads((TOOLS / "plugin_map.json").read_text(encoding="utf-8"))
    groups = [g["name"] for g in pmap["groups"]]
    for pid, d in P.items():
        assert (SRC / pid / "script.py").exists(), pid + "：先写好 script.py"
        assert pid not in pmap["plugins"], pid + "：plugin_map.json 里已经有了"
        assert d["cat"] in groups, "%s：分组「%s」不存在，可选：%s" % (pid, d["cat"], "、".join(groups))
        assert d["pitch"]["how"] in HOW and d["pitch"]["safe"] in SAFE, pid + "：pitch.how/safe 不在词表里"

    for pid, d in P.items():
        folder = SRC / pid
<<<<<<< HEAD
        if d["src"]:
            url, lic, how, short = d["src"]
            origin = "功能思路参考 GitHub 开源项目 %s，代码是天河落独立重写的。" % short
        else:
            url, lic, how = "无（天河落自研）", "不适用", "没有参考或复用第三方代码。"
            origin = ""
        (folder / "SOURCE.md").write_text(
            "# 来源说明 · %s\n\n- 灵感来源：%s\n- 来源许可证：%s\n- 复用代码：否\n- 说明：%s\n- 本插件代码：天河落，MIT。\n"
            % (d["name"], url, lic, how), encoding="utf-8")
=======
        if d.get("src"):
            url, lic, how, short = d["src"]
            source = ("# 来源说明 · %s\n\n- 灵感来源：%s\n- 来源许可证：%s\n- 复用代码：否\n- 说明：%s\n- 本插件代码：天河落，MIT。\n"
                      % (d["name"], url, lic, how))
            credit = ["功能思路参考 GitHub 开源项目 %s，代码是天河落独立重写的。" % short]
        else:
            source = "# 来源说明 · %s\n\n- 天河落自研，没有参考或复用第三方代码。\n- 本插件代码：天河落，MIT。\n" % d["name"]
            credit = []
        (folder / "SOURCE.md").write_text(source, encoding="utf-8")
>>>>>>> origin/main
        s = (folder / "script.py").read_text(encoding="utf-8")
        doc = "".join(eval("(" + re.search(r"__doc__ = \((.*?)\)\n", s, re.S).group(1) + ")"))
        log = "%APPDATA%\\Tianheluo\\logs\\" + pid + ".log"
        (folder / "README.md").write_text(
            "# %s\n\n%s\n\n## 怎么用\n%s\n\n## 会修改什么\n%s\n\n## 已知限制\n"
            "- 尚未在真实 Revit 里实测（状态：试用）。请先在模型副本上试，有问题把弹窗或 `%s` 发回来。\n\n"
            "来源与许可见 [SOURCE.md](SOURCE.md)。\n"
            % (d["name"], doc, "\n".join("%d. %s" % (i + 1, x) for i, x in enumerate(d["steps"])), d["modifies"], log),
            encoding="utf-8")
        steps = list(d["steps"])
        if d["pitch"]["safe"] == "可撤销":
            steps.append("修改模型的操作是一个事务，Ctrl+Z 可撤销。")
        store = {"pitch": d["pitch"], "seoTitle": d["seo"], "summary": doc.split("\n")[0], "features": d["features"],
                 "problem": d["problem"], "steps": steps,
                 "notes": ["试用阶段：还没在真实项目里用过，请先在模型副本上试，有问题把弹窗或 %s 发回来。" % log,
<<<<<<< HEAD
                           d["modifies"]] + d.get("notes", []) + ([origin] if origin else [])}
=======
                           d["modifies"]] + d.get("notes", []) + credit}
>>>>>>> origin/main
        (folder / "store.json").write_text(json.dumps(store, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    B = [(k, v["name"], v["cat"], v["glyph"]) for k, v in P.items()]
    p = TOOLS / "pack_2020.py"
    t = p.read_text(encoding="utf-8")
    i = t.index("PLUGINS = {")
    j = t.index("\n}\n", i)
    t = t[:j + 1] + "".join('    "%s": ("%s", "%s", "0.1.0", "%s", "2018-2026"),\n' % (k, n, c, g) for k, n, c, g in B) + t[j + 1:]
    p.write_text(t, encoding="utf-8")

    p = TOOLS / "pack_python.py"
    s = p.read_text(encoding="utf-8")
    i = s.index('"分层分类工程量汇总"')
    j = s.index("\n}\n", i)
    s = s[:j + 1] + "".join('    "%s": ("%s", "%s", "%s"),\n' % (n, k, c, g) for k, n, c, g in B) + s[j + 1:]
    p.write_text(s, encoding="utf-8")

    p = TOOLS / "plugin_map.json"
    s = p.read_text(encoding="utf-8").rstrip()
    j = s.rindex("}", 0, len(s) - 1)      # plugins 对象的右括号
    s = s[:j].rstrip() + ",\n" + ",\n".join('    "%s": {"group": "%s", "status": "beta"}' % (k, c) for k, n, c, g in B) + "\n  " + s[j:] + "\n"
    json.loads(s)
    p.write_text(s, encoding="utf-8")

    p = TOOLS / "auto_publish.json"
    d = json.loads(p.read_text(encoding="utf-8"))
    d["plugins"] += [k for k, n, c, g in B if k not in d["plugins"]]
    p.write_text(json.dumps(d, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("已登记：" + "、".join(k for k, n, c, g in B))


if __name__ == "__main__":
    main(sys.argv[1])
