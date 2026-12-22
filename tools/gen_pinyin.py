"""生成插件搜索用的拼音表（GB2312 全部 6763 个汉字，多音字收前 3 个读音，不带声调，ü 写作 v）。

一份表两处用：
  - THL.Host/PinyinData.cs           Revit 宿主「插件中心」搜索（FuzzySearch.cs）
  - tianheluo-web/search.js 里的 RAW  官网商店 / 顶部搜索框

用法（需要 pip install pypinyin）：
  python tools/gen_pinyin.py                              只写 PinyinData.cs
  python tools/gen_pinyin.py --web ../tianheluo-web/search.js   顺带写官网那份
表的格式：读音后面跟着这个读音的所有字，如 "a阿啊ai爱埃…"。
"""
import argparse
import collections
import os
import re

from pypinyin import Style, pinyin

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def build():
    by = collections.defaultdict(list)
    for hi in range(0xB0, 0xF8):
        for lo in range(0xA1, 0xFF):
            try:
                c = bytes([hi, lo]).decode("gb2312")
            except UnicodeDecodeError:
                continue
            seen = []
            for r in pinyin(c, style=Style.NORMAL, heteronym=True)[0]:
                r = r.replace("ü", "v")
                if re.fullmatch(r"[a-z]+", r) and r not in seen:
                    seen.append(r)
            for r in seen[:3]:
                by[r].append(c)
    return "".join(k + "".join(v) for k, v in sorted(by.items()))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--web", help="官网 search.js 的路径")
    a = ap.parse_args()
    raw = build()
    cs = os.path.join(ROOT, "THL.Host", "PinyinData.cs")
    with open(cs, "w", encoding="utf-8", newline="\n") as f:
        f.write("// 由 tools/gen_pinyin.py 生成，不要手改。格式见那个脚本的说明。\n")
        f.write("namespace THL.Host;\n\ninternal static class PinyinData\n{\n")
        f.write('    internal const string Raw = "' + raw + '";\n}\n')
    print("写入", cs, len(raw), "字")
    if a.web:
        with open(a.web, encoding="utf-8") as f:
            js = f.read()
        js2, n = re.subn(r'const RAW = "[^"]*";', lambda m: 'const RAW = "' + raw + '";', js)
        if n != 1:
            raise SystemExit("search.js 里没找到 const RAW 那一行")
        with open(a.web, "w", encoding="utf-8", newline="\n") as f:
            f.write(js2)
        print("写入", a.web)


if __name__ == "__main__":
    main()
