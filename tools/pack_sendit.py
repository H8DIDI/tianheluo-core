"""把 Sendit（MIT，作者 lewismconte）的三个工具各打成一个天河落插件包。
每个包都带 sendit/ 公共库、原作者的 MIT 许可和署名。输出 dist/<id>_<ver>.thlp"""
import json, pathlib
import detzip

SRC = pathlib.Path(r"C:\Users\PCB\AppData\Roaming\pyRevit\Extensions\Sendit.extension")
# 仓库里的副本（python-src/sendit）优先：在仓库里改了，就打进插件；没有时才用本机 pyRevit 的原文件。
REPO = pathlib.Path(__file__).resolve().parent.parent / "python-src" / "sendit"
OUT = pathlib.Path(__file__).resolve().parent.parent / "dist"
VERSION = "0.4.2"
# 原工具用的是 Revit 2024 起才有的 ElementId.Value、2022 起才有的 PDF 导出；天河落 0.3.0 起用 sendit/compat.py 的 eidv() 取整数、
# 2021 及更早用 PDF 打印机（sendit/print_core.py，来自 python-src/_shared/print_core.py）出 PDF，所以 2018~2026 通用。
REVIT = "2018-2026"
PRINT_CORE = pathlib.Path(__file__).resolve().parent.parent / "python-src" / "_shared" / "print_core.py"
LOOK = PRINT_CORE.with_name("look.py")   # 「怎么用」动画窗口
NOTICE = ("本插件基于开源项目 Sendit，作者 lewismconte，MIT 许可。\n"
          "原项目：https://github.com/lewismconte/sendit\n"
          "天河落做了运行环境适配和 Revit 2018~2023 兼容（ElementId 取值、2021 及更早用 PDF 打印机出 PDF），0.4.0 起界面改为中文，调整了操作步骤并加了记忆设置。\n")

# 文件夹名 -> (id, 中文名, 分类, 图标字, 简介)
TOOLS = {
    "Sheet Manager": ("sheet-manager", "图纸管理", "图纸与导出", "图",
        "可编辑的图纸表格：批量改图号/图名、查找替换、从 CSV 批量创建、复制、删除、修订管理、图纸集，以及按文件名模板导出 PDF/CSV。"),
    "View Manager": ("view-manager", "视图管理", "视图与显示", "视",
        "批量管理视图：筛选、重命名、套用视图样板、批量设比例/详细程度/专业、查找替换、定位视图、找出没上图纸的视图并清理；视图样板可导出/导入 JSON，在不同项目间复用。"),
    "Issue Manager": ("issue-manager", "图纸签发管理", "图纸与导出", "发",
        "图纸签发与归档：把签发的图纸导出成 PDF 放进带日期的文件夹，可同时导出 DWG，维护签发记录 CSV，显示图纸与签发的对照矩阵，并在 Revit 里生成签发记录明细表。"),
}

PLUGIN_MAP = json.loads((pathlib.Path(__file__).resolve().parent / "plugin_map.json").read_text(encoding="utf-8"))["plugins"]
IDS = {v[0]: k for k, v in TOOLS.items()}


def license_text():
    """原作者的许可。源码在私有仓库 tianheluo-plugins，拼进来之后才有。"""
    return ((REPO if (REPO / "LICENSE").exists() else SRC) / "LICENSE").read_text(encoding="utf-8")


def build(pid, out_dir):
    """打一个 Sendit 工具包，返回 (plugin.json 内容, 包路径)。ci_publish_python.py 也用它。"""
    folder = IDS[pid]
    _pid, name, cat, glyph, desc = TOOLS[folder]
    cat = PLUGIN_MAP.get(pid, {}).get("group", cat)
    repo_tool = REPO / "tools" / folder
    d = repo_tool if (repo_tool / "script.py").exists() else SRC / "Sendit.tab" / "Tools.panel" / f"{folder}.pushbutton"
    mf = {"id": pid, "name": name, "version": VERSION, "description": desc, "category": cat, "revit": REVIT,
          "hostApi": 1, "type": "python", "script": "script.py", "glyph": glyph,
          "author": "lewismconte (Sendit)", "license": "MIT", "homepage": "https://github.com/lewismconte/sendit"}
    pkg = pathlib.Path(out_dir) / f"{pid}_{VERSION}.thlp"
    with detzip.create(pkg) as z:
        detzip.writestr(z, "plugin.json", json.dumps(mf, ensure_ascii=False, indent=2))
        detzip.write(z, d / "script.py", "script.py")
        lib = REPO / "lib" / "sendit" if (REPO / "lib" / "sendit").exists() else SRC / "lib" / "sendit"
        for f in sorted(lib.glob("*.py")):
            detzip.write(z, f, f"sendit/{f.name}")
        detzip.writestr(z, "sendit/print_core.py", "# -*- coding: utf-8 -*-\n# 天河落共用片段 print_core（由 tools/pack_sendit.py 从 python-src/_shared/print_core.py 生成）\n"
                        "from pyrevit import DB\nimport System\n\n" + PRINT_CORE.read_text(encoding="utf-8"))
        detzip.writestr(z, "sendit/look.py", "# -*- coding: utf-8 -*-\n" + LOOK.read_text(encoding="utf-8"))
        if (d / "icon.png").exists():
            detzip.write(z, d / "icon.png", "icon.png")
        detzip.writestr(z, "LICENSE-Sendit.txt", license_text())
        detzip.writestr(z, "NOTICE.txt", NOTICE)
    return mf, pkg


if __name__ == "__main__":
    OUT.mkdir(exist_ok=True)
    for pid, folder in IDS.items():
        mf, pkg = build(pid, OUT)
        print(f"{pkg.name:28} {pkg.stat().st_size/1024:6.1f} KB  {mf['name']}")
