"""把 exporters/ 里的 SketchUp / 犀牛导出脚本嵌进 python-src/_shared/model_exporters.py（「SU/犀牛转族」插件用它把脚本另存给用户）。
改了 exporters/ 里的文件后运行：python tools/gen_model_exporters.py（tests/test_ref_ports.py 会检查两边一致）。"""
import pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
HELP = (
    "SketchUp：把 thl_su_export.rb 放进 SketchUp 的 Plugins 文件夹（一般是 %APPDATA%\\\\SketchUp\\\\SketchUp 20xx\\\\SketchUp\\\\Plugins），"
    "重启后选中组件 → 扩展程序 →「天河落：导出到 Revit 族」。\\n"
    "犀牛 7/8：命令 RunPythonScript → 选 thl_rhino_export.py → 选物体和文件夹。\\n"
    "导出后在 Revit 里运行本插件 →「选 SU/犀牛导出包文件夹」。组件属性、动态组件尺寸、犀牛属性用户文字都会变成族参数。"
)


def build():
    rb = (ROOT / "exporters" / "thl_su_export.rb").read_text(encoding="utf-8")
    py = (ROOT / "exporters" / "thl_rhino_export.py").read_text(encoding="utf-8")
    return ("# ---- model_exporters（由 tools/gen_model_exporters.py 从 exporters/ 生成，别手改）----\n"
            "SU_EXPORTER_RB = %r\n\nRHINO_EXPORTER_PY = %r\n\nEXPORTER_HELP = \"%s\"\n" % (rb, py, HELP))


if __name__ == "__main__":
    (ROOT / "python-src" / "_shared" / "model_exporters.py").write_text(build(), encoding="utf-8", newline="\n")
    print("已生成 python-src/_shared/model_exporters.py")
